using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace IslandShare.Protocol;

/// <summary>
/// Cliente LocalSend (lado envio): prepare-upload -> upload por arquivo, com progresso.
/// Aceita certificados autoassinados, mas CONFERE a fingerprint conhecida quando
/// o aparelho já está no cache (proteção contra MITM na rede local).
/// </summary>
public sealed class LocalSendClient : IDisposable
{
    private readonly HttpClient _http;

    /// <summary>Fingerprint SHA-256 do certificado apresentado na última conexão TLS
    /// (equivalente ao PinnedTrustManager do app Android). Quem chama usa para
    /// atualizar o cache: em HTTPS, a fingerprint verdadeira é a do certificado,
    /// não a do JSON (a do JSON é ignorada, doc §2).</summary>
    public string? LastSeenFingerprint { get; private set; }

    /// <summary>Fingerprint esperada do destino (do cache de descoberta). Nula na
    /// descoberta (trust-on-first-use): aceita e registra a observada.</summary>
    private string? _expectedFingerprint;

    public LocalSendClient()
    {
        var handler = new HttpClientHandler
        {
            // Certificados LocalSend são autoassinados por aparelho; a confiança vem
            // da fingerprint (primeira vez mostrada ao usuário), não de uma CA.
            // Quando a fingerprint do destino é conhecida (cache), o certificado
            // apresentado TEM que bater com ela — senão é outro aparelho se passando
            // pelo destino (rejeita). Na descoberta, aceita e registra a observada.
            ServerCertificateCustomValidationCallback = (_, certificate, _, _) =>
            {
                if (certificate is null) return false;
                var observed = Fingerprint.Sha256Hex(certificate.GetRawCertData());
                LastSeenFingerprint = observed;
                return string.IsNullOrEmpty(_expectedFingerprint) ||
                       string.Equals(observed, _expectedFingerprint, StringComparison.OrdinalIgnoreCase);
            },
        };
        _http = new HttpClient(handler) { Timeout = TimeSpan.FromMinutes(30) };
    }

    /// <summary>POST /register no aparelho (descoberta HTTP); devolve a info dele.</summary>
    public async Task<DeviceInfo?> RegisterAsync(DeviceInfo self, string ipAddress, CancellationToken ct = default)
    {
        var url = ReceiveFolder.BuildRegisterUrl(new DeviceInfo { Protocol = "https", Port = self.Port }, ipAddress);
        using var content = new StringContent(
            JsonSerializer.Serialize(self, ProtocolConstants.Json), Encoding.UTF8, "application/json");
        using var resp = await _http.PostAsync(url, content, ct);
        if (!resp.IsSuccessStatusCode) return null;
        return DeviceInfo.FromJson(await resp.Content.ReadAsStringAsync(ct));
    }

    /// <summary>Envia arquivos para o aparelho. onProgress: (bytesEnviados, bytesTotais).</summary>
    public async Task SendFilesAsync(
        DeviceInfo self, DeviceInfo target, string targetIp,
        IReadOnlyList<string> filePaths,
        Action<long, long>? onProgress = null,
        CancellationToken ct = default)
    {
        _expectedFingerprint = target.Fingerprint;
        var files = new Dictionary<string, FileMetadata>();
        var byId = new Dictionary<string, string>();
        foreach (var path in filePaths)
        {
            var fi = new FileInfo(path);
            var meta = new FileMetadata
            {
                FileName = fi.Name,
                Size = fi.Length,
                FileType = MimeFromExtension(fi.Extension),
                Metadata = new FileTimestamps { Modified = fi.LastWriteTimeUtc, Accessed = fi.LastAccessTimeUtc },
            };
            files[meta.Id] = meta;
            byId[meta.Id] = path;
        }

        var baseUrl = ReceiveFolder.BuildUrl(target, targetIp);
        var prepare = new PrepareUploadRequest { Info = self, Files = files };
        using var prepareContent = new StringContent(
            JsonSerializer.Serialize(prepare, ProtocolConstants.Json), Encoding.UTF8, "application/json");
        using var prepareResp = await _http.PostAsync(baseUrl + ProtocolConstants.PrepareUploadPath, prepareContent, ct);
        if ((int)prepareResp.StatusCode == 204) return; // receptor não precisa dos arquivos
        if (!prepareResp.IsSuccessStatusCode)
            throw new HttpRequestException($"prepare-upload recusado: {(int)prepareResp.StatusCode} {prepareResp.StatusCode}");
        var session = JsonSerializer.Deserialize<PrepareUploadResponse>(
            await prepareResp.Content.ReadAsStringAsync(ct), ProtocolConstants.Json)
            ?? throw new InvalidDataException("Resposta prepare-upload inválida.");

        var total = files.Values.Sum(f => f.Size);
        long sent = 0;
        foreach (var (fileId, token) in session.Files)
        {
            if (!byId.TryGetValue(fileId, out var path)) continue;
            var url = $"{baseUrl}{ProtocolConstants.UploadPath}" +
                      $"?sessionId={Uri.EscapeDataString(session.SessionId)}" +
                      $"&fileId={Uri.EscapeDataString(fileId)}" +
                      $"&token={Uri.EscapeDataString(token)}";
            await using var stream = File.OpenRead(path);
            using var content = new ProgressStreamContent(stream, 81920, delta =>
            {
                sent += delta;
                onProgress?.Invoke(sent, total);
            });
            content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
            using var resp = await _http.PostAsync(url, content, ct);
            if (!resp.IsSuccessStatusCode)
                throw new HttpRequestException($"upload de {Path.GetFileName(path)} falhou: {(int)resp.StatusCode}");
        }
    }

    public async Task CancelAsync(DeviceInfo target, string targetIp, string sessionId, CancellationToken ct = default)
    {
        _expectedFingerprint = target.Fingerprint;
        var url = $"{ReceiveFolder.BuildUrl(target, targetIp)}{ProtocolConstants.CancelPath}" +
                  $"?sessionId={Uri.EscapeDataString(sessionId)}";
        using var resp = await _http.PostAsync(url, null, ct);
    }

    public static string MimeFromExtension(string ext) => ext.ToLowerInvariant() switch
    {
        ".jpg" or ".jpeg" => "image/jpeg",
        ".png" => "image/png",
        ".gif" => "image/gif",
        ".webp" => "image/webp",
        ".heic" => "image/heic",
        ".mp4" => "video/mp4",
        ".mov" => "video/quicktime",
        ".mp3" => "audio/mpeg",
        ".wav" => "audio/wav",
        ".pdf" => "application/pdf",
        ".zip" => "application/zip",
        ".txt" => "text/plain",
        _ => "application/octet-stream",
    };

    public static string Sha256OfFile(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
    }

    public void Dispose() => _http.Dispose();

    private sealed class ProgressStreamContent : HttpContent
    {
        private readonly Stream _stream;
        private readonly int _bufferSize;
        private readonly Action<long> _onDelta;

        public ProgressStreamContent(Stream stream, int bufferSize, Action<long> onDelta)
        {
            _stream = stream; _bufferSize = bufferSize; _onDelta = onDelta;
        }

        protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context)
        {
            var buffer = new byte[_bufferSize];
            int read;
            while ((read = await _stream.ReadAsync(buffer)) > 0)
            {
                await stream.WriteAsync(buffer.AsMemory(0, read));
                _onDelta(read);
            }
        }

        protected override bool TryComputeLength(out long length)
        {
            length = _stream.Length - _stream.Position;
            return true;
        }
    }
}
