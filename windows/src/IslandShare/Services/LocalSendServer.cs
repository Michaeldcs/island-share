using System.IO;
using System.Net;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using IslandShare.Protocol;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Hosting;

namespace IslandShare.Services;

/// <summary>Pedido de recebimento aguardando decisão do usuário (Aceitar / Recusar).</summary>
public sealed class IncomingTransferEventArgs : EventArgs
{
    public DeviceInfo Sender { get; }
    public IReadOnlyList<FileMetadata> Files { get; }
    public bool IsKnownDevice { get; }
    private readonly TaskCompletionSource<(bool Accepted, bool Trust)> _tcs = new();

    public IncomingTransferEventArgs(DeviceInfo sender, IReadOnlyList<FileMetadata> files, bool known)
    { Sender = sender; Files = files; IsKnownDevice = known; }

    public Task<(bool Accepted, bool Trust)> Decision => _tcs.Task;
    public void Decide(bool accepted, bool trust) => _tcs.TrySetResult((accepted, trust));
}

public sealed class TransferCompletedEventArgs : EventArgs
{
    public DeviceInfo Sender { get; }
    public IReadOnlyList<string> Files { get; }
    public TransferCompletedEventArgs(DeviceInfo sender, IReadOnlyList<string> files)
    { Sender = sender; Files = files; }
}

/// <summary>
/// Servidor LocalSend v2.2 embutido (Kestrel HTTPS, porta 53317).
/// Endpoints: /register, /prepare-upload, /upload, /cancel, /prepare-download,
/// /download, /info (+ página / para navegador). Código próprio a partir da
/// documentação pública do protocolo — nada copiado do LocalSend.
/// </summary>
public sealed class LocalSendServer
{
    private readonly DeviceInfo _self;
    private readonly AppSettings _settings;
    private readonly DeviceCache _cache;
    private readonly X509Certificate2 _cert;
    private readonly SessionRegistry _sessions = new();
    private WebApplication? _app;

    public event EventHandler<IncomingTransferEventArgs>? IncomingTransfer;
    public event EventHandler<(string FileName, double Progress)>? TransferProgress;
    public event EventHandler<TransferCompletedEventArgs>? TransferCompleted;
    public event Action<DeviceInfo>? DeviceSeen;

    public LocalSendServer(DeviceInfo self, AppSettings settings, DeviceCache cache, X509Certificate2 cert)
    { _self = self; _settings = settings; _cache = cache; _cert = cert; }

    public async Task StartAsync()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.ConfigureKestrel(o =>
        {
            o.Listen(IPAddress.Any, _settings.Port, lo => lo.UseHttps(_cert));
        });
        var app = builder.Build();
        _app = app;

        app.MapGet("/", () => Results.Content(BrowserPageHtml(), "text/html; charset=utf-8"));

        app.MapGet(ProtocolConstants.InfoPath, () => Results.Json(_self, ProtocolConstants.Json));

        app.MapPost(ProtocolConstants.RegisterPath, async (HttpRequest req) =>
        {
            var info = await ReadJsonAsync<DeviceInfo>(req);
            if (info is null) return Results.BadRequest();
            if (info.Fingerprint == _self.Fingerprint) return Results.Json(_self, ProtocolConstants.Json);
            var ip = req.HttpContext.Connection.RemoteIpAddress?.ToString();
            _cache.Upsert(info, ip);
            DeviceSeen?.Invoke(info);
            return Results.Json(_self, ProtocolConstants.Json);
        });

        app.MapPost(ProtocolConstants.PrepareUploadPath, async (HttpRequest req) =>
        {
            var body = await ReadJsonAsync<PrepareUploadRequest>(req);
            if (body is null || body.Files.Count == 0) return Results.BadRequest();
            var ip = req.HttpContext.Connection.RemoteIpAddress?.ToString();
            var known = _cache.Get(body.Info.Fingerprint);
            _cache.Upsert(body.Info, ip);

            var folder = ReceiveFolder.ResolveReceiveFolder(_settings);
            var session = _sessions.TryCreate(body.Info, body.Files.Values, folder);
            if (session is null) return Results.StatusCode(StatusCodes.Status409Conflict);

            // Confiança na primeira vez: aparelho confiável + auto-aceitar ligado = entra direto.
            // Padrão: sempre pedir (AutoAcceptTrustedOnly = false).
            bool accepted;
            if (known?.TrustedAutoAccept == true && _settings.AutoAcceptTrustedOnly)
            {
                accepted = true;
            }
            else
            {
                var args = new IncomingTransferEventArgs(body.Info, body.Files.Values.ToList(), known is not null);
                IncomingTransfer?.Invoke(this, args);
                using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
                try
                {
                    var (ok, trust) = await args.Decision.WaitAsync(timeout.Token);
                    accepted = ok;
                    if (ok && trust) _cache.SetTrusted(body.Info.Fingerprint, true);
                }
                catch (OperationCanceledException)
                {
                    accepted = false;
                }
            }

            if (!accepted)
            {
                _sessions.Clear(session.SessionId);
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            }

            return Results.Json(new PrepareUploadResponse
            {
                SessionId = session.SessionId,
                Files = session.Tokens,
            }, ProtocolConstants.Json);
        });

        app.MapPost(ProtocolConstants.UploadPath, async (HttpRequest req) =>
        {
            var sessionId = req.Query["sessionId"].ToString();
            var fileId = req.Query["fileId"].ToString();
            var token = req.Query["token"].ToString();
            if (string.IsNullOrEmpty(sessionId) || string.IsNullOrEmpty(fileId) || string.IsNullOrEmpty(token))
                return Results.BadRequest();
            var session = _sessions.Get(sessionId);
            if (session is null) return Results.StatusCode(StatusCodes.Status409Conflict);
            if (!session.ValidateToken(fileId, token)) return Results.StatusCode(StatusCodes.Status403Forbidden);
            if (!session.Files.TryGetValue(fileId, out var meta)) return Results.BadRequest();

            var dest = session.DestinationPaths[fileId];
            try
            {
                await using var file = File.Create(dest);
                var buffer = new byte[81920];
                int read;
                long total = 0;
                while ((read = await req.Body.ReadAsync(buffer)) > 0)
                {
                    await file.WriteAsync(buffer.AsMemory(0, read));
                    total += read;
                    session.ReceivedBytes[fileId] = total;
                    TransferProgress?.Invoke(this, (meta.FileName, session.Progress));
                }
            }
            catch
            {
                try { File.Delete(dest); } catch { }
                return Results.StatusCode(StatusCodes.Status500InternalServerError);
            }

            // Verificação SHA-256 quando o remetente informou (doc §4.2 -> 422).
            if (!string.IsNullOrEmpty(meta.Sha256))
            {
                var actual = LocalSendClient.Sha256OfFile(dest);
                if (!string.Equals(actual, meta.Sha256, StringComparison.OrdinalIgnoreCase))
                {
                    try { File.Delete(dest); } catch { }
                    return Results.StatusCode(StatusCodes.Status422UnprocessableEntity);
                }
            }
            session.CompletedFileIds.Add(fileId);
            if (session.AllCompleted)
            {
                var files = session.Files.Values
                    .Select(f => session.DestinationPaths[f.Id]).ToList();
                _sessions.Clear(session.SessionId);
                TransferCompleted?.Invoke(this, new TransferCompletedEventArgs(session.Sender, files));
            }
            return Results.Ok();
        });

        app.MapPost(ProtocolConstants.CancelPath, (HttpRequest req) =>
        {
            var sessionId = req.Query["sessionId"].ToString();
            if (!string.IsNullOrEmpty(sessionId)) _sessions.Clear(sessionId);
            return Results.Ok();
        });

        // API reversa (§5): a prateleira é o que o PC oferece para baixar sem app.
        app.MapPost(ProtocolConstants.PrepareDownloadPath, () =>
        {
            var files = App.Shelf.Items.Select((path, i) =>
            {
                var fi = new FileInfo(path);
                return new FileMetadata
                {
                    Id = "shelf-" + i, FileName = fi.Name, Size = fi.Length,
                    FileType = LocalSendClient.MimeFromExtension(fi.Extension),
                };
            }).ToList();
            return Results.Json(new PrepareDownloadResponse
            {
                Info = _self,
                SessionId = Guid.NewGuid().ToString("N"),
                Files = files.ToDictionary(f => f.Id),
            }, ProtocolConstants.Json);
        });

        app.MapGet(ProtocolConstants.DownloadPath, (HttpRequest req) =>
        {
            var fileId = req.Query["fileId"].ToString();
            if (!fileId.StartsWith("shelf-", StringComparison.Ordinal)) return Results.BadRequest();
            if (!int.TryParse(fileId["shelf-".Length..], out var idx)) return Results.BadRequest();
            var items = App.Shelf.Items;
            if (idx < 0 || idx >= items.Count) return Results.NotFound();
            return Results.File(items[idx], LocalSendClient.MimeFromExtension(Path.GetExtension(items[idx])));
        });

        await app.StartAsync();
    }

    public async Task StopAsync()
    {
        if (_app is not null) await _app.StopAsync();
    }

    private static async Task<T?> ReadJsonAsync<T>(HttpRequest req) where T : class
    {
        try
        {
            using var reader = new StreamReader(req.Body, Encoding.UTF8);
            var json = await reader.ReadToEndAsync();
            return JsonSerializer.Deserialize<T>(json, ProtocolConstants.Json);
        }
        catch { return null; }
    }

    private string BrowserPageHtml()
    {
        var sb = new StringBuilder();
        sb.Append("<!DOCTYPE html><html lang=\"pt-BR\"><head><meta charset=\"utf-8\"><title>Island Share — ")
          .Append(WebUtility.HtmlEncode(_self.Alias))
          .Append("</title></head><body style=\"font-family:sans-serif;max-width:640px;margin:40px auto\">")
          .Append("<h1>Island Share — ").Append(WebUtility.HtmlEncode(_self.Alias)).Append("</h1>")
          .Append("<p>Arquivos na prateleira do PC (baixar sem instalar nada):</p><ul>");
        foreach (var (path, i) in App.Shelf.Items.Select((p, i) => (p, i)))
            sb.Append("<li><a href=\"/api/localsend/v2/download?fileId=shelf-").Append(i).Append("\">")
              .Append(WebUtility.HtmlEncode(Path.GetFileName(path))).Append("</a></li>");
        sb.Append("</ul><p>Para enviar arquivos <b>para</b> o PC, use o app Island Share no celular.</p></body></html>");
        return sb.ToString();
    }
}
