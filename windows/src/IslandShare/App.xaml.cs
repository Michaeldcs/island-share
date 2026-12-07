using System.IO;
using System.Net.Http;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using System.Windows;
using IslandShare.Protocol;
using IslandShare.Services;
using IslandShare.Views;

namespace IslandShare;

public partial class App : System.Windows.Application
{
    public static AppSettings Settings { get; private set; } = new();
    public static DeviceCache DeviceCache { get; private set; } = null!;
    public static DeviceInfo SelfInfo { get; private set; } = new();
    public static string Fingerprint { get; private set; } = "";
    public static LocalSendServer Server { get; private set; } = null!;
    public static MulticastDiscovery Discovery { get; private set; } = null!;
    public static ClipboardService Clipboard { get; } = new();
    public static ShelfService Shelf { get; } = new();
    public static ReminderService Reminders { get; } = new();
    public static NotesService Notes { get; } = new(); // v2
    public static TaskService Tasks { get; } = new(); // v2
    public static string AppDataFolder { get; private set; } = "";

    private System.Threading.Mutex? _mutex;
    private System.Windows.Forms.NotifyIcon? _tray;
    private bool _smokeTest;
    private string _smokeOut = "";
    private string? _smokeModel;

    protected override async void OnStartup(StartupEventArgs e)
    {
        // v2.0.1: erro na inicialização nunca mais pode ser silencioso.
        AppDomain.CurrentDomain.UnhandledException += (_, args) => WriteStartupError(args.ExceptionObject as Exception);
        DispatcherUnhandledException += (_, args) =>
        {
            // v2.0.2: uma exceção num widget nunca mais pode matar a ilha em
            // silêncio. Registra, avisa (sem travar o smoke-test com pop-up)
            // e a ilha continua aberta.
            WriteStartupError(args.Exception);
            if (!_smokeTest)
            {
                System.Windows.MessageBox.Show("Um recurso do Island Share falhou, mas a ilha continua aberta:\n\n" + args.Exception.Message +
                    "\n\nDetalhes em %AppData%\\IslandShare\\startup-error.log", "Island Share",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                if (MainWindow is Views.MainWindow w)
                    w.Dispatcher.Invoke(() => w.PillSubtitle.Text = "Falha num recurso — a ilha continua aberta.");
            }
            args.Handled = true;
        };

        // Modo smoke-test (CI): abre a ilha de verdade no runner Windows e
        // prova posição/visibilidade, sem servidor, sem bandeja, sem firewall.
        _smokeTest = e.Args.Contains("--smoke-test", StringComparer.OrdinalIgnoreCase);
        _smokeOut = e.Args.FirstOrDefault(a => a.StartsWith("--smoke-out=", StringComparison.OrdinalIgnoreCase))?["--smoke-out=".Length..]
            ?? Path.Combine(Path.GetTempPath(), "islandshare-smoke.json");
        // --model=<id> (só smoke-test): testa outro modelo sem tocar no
        // settings.json do usuário.
        _smokeModel = e.Args.FirstOrDefault(a => a.StartsWith("--model=", StringComparison.OrdinalIgnoreCase))?["--model=".Length..];

        // Uma única instância.
        _mutex = new System.Threading.Mutex(true, "IslandShare-v1", out var isNew);
        if (!isNew)
        {
            // v2.0.1: antes fechava em silêncio — o usuário clicava e "nada
            // acontecia". Agora avisa o que fazer (no smoke-test, só registra).
            if (_smokeTest) { WriteSmokeResult(false, "another instance already running"); Shutdown(1); return; }
            System.Windows.MessageBox.Show(StartupMessages.AlreadyRunning, "Island Share",
                MessageBoxButton.OK, MessageBoxImage.Information);
            Shutdown(); return;
        }

        AppDataFolder = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "IslandShare");
        Directory.CreateDirectory(AppDataFolder);

        Settings = AppSettings.Load();
        if (_smokeModel is not null && IslandModels.Get(_smokeModel).Id == _smokeModel)
            Settings.IslandModel = _smokeModel; // só em memória, não salva
        DeviceCache = new DeviceCache(Path.Combine(AppDataFolder, "devices.json"));

        // Certificado autoassinado persistido; fingerprint = SHA-256 dele (§2 do protocolo).
        // (Qualificado: a propriedade App.Fingerprint esconde o tipo Fingerprint.)
        var certPath = Path.Combine(AppDataFolder, "cert.pem");
        X509Certificate2 cert = IslandShare.Protocol.Fingerprint.GetOrCreate(certPath, Settings.DeviceName);
        Fingerprint = IslandShare.Protocol.Fingerprint.OfCertificate(cert);

        SelfInfo = new DeviceInfo
        {
            Alias = Settings.DeviceName,
            Version = ProtocolConstants.ProtocolVersion,
            DeviceModel = Settings.DeviceModel,
            DeviceType = DeviceTypes.Desktop,
            Fingerprint = Fingerprint,
            Port = Settings.Port,
            Protocol = "https",
            Download = true,
        };

        Reminders.Load(Path.Combine(AppDataFolder, "reminders.json"));
        Clipboard.Load(Path.Combine(AppDataFolder, "clipboard.json"));
        Notes.Load(Path.Combine(AppDataFolder, "notes.json")); // v2
        Tasks.Load(Path.Combine(AppDataFolder, "tasks.json")); // v2

        base.OnStartup(e);

        // v2.0.1 (smoke-test): prova a ilha aberta no Windows real e sai.
        // Sem servidor LocalSend, sem descoberta, sem firewall, sem bandeja.
        if (_smokeTest) { _ = RunSmokeTestAsync(); return; }

        // v2: 1 pílula por monitor (a principal é a do StartupUri; as demais
        // são janelas secundárias, sem atalhos globais nem listener de clipboard).
        if (Settings.ShowOnAllMonitors)
        {
            try
            {
                foreach (var screen in System.Windows.Forms.Screen.AllScreens.Skip(1))
                {
                    var w = new Views.MainWindow(screen, isPrimary: false);
                    w.Show();
                }
            }
            catch { /* 1 monitor só: nada a fazer */ }
        }

        // Servidor LocalSend embutido (sempre ligado enquanto a ilha estiver aberta).
        Server = new LocalSendServer(SelfInfo, Settings, DeviceCache, cert);
        Server.IncomingTransfer += OnIncomingTransfer;
        Server.TransferProgress += (s, p) =>
        {
            if (MainWindow is Views.MainWindow w)
                w.Dispatcher.Invoke(() => w.ShowTransferProgress(p.FileName, p.Progress));
        };
        Server.TransferCompleted += OnTransferCompleted;
        Server.DeviceSeen += info => DeviceCache.Upsert(info, null);
        _ = Server.StartAsync();

        // Descoberta multicast + varredura de sub-rede como fallback.
        Discovery = new MulticastDiscovery(SelfInfo);
        Discovery.DeviceFound += (info, ip) =>
        {
            DeviceCache.Upsert(info, ip);
            Dispatcher.Invoke(() =>
            {
                if (MainWindow is MainWindow w) w.RefreshDevices();
            });
        };
        Discovery.Start();
        _ = Discovery.AnnounceAsync();
        _ = Task.Run(async () =>
        {
            await Task.Delay(TimeSpan.FromSeconds(5));
            await ScanSubnetsAsync();
        });

        // Firewall: tenta liberar a porta 53317 (pede elevação; falha graciosa).
        _ = Task.Run(() => FirewallService.TryAddRuleAsync());

        // Ícone na bandeja.
        _tray = new System.Windows.Forms.NotifyIcon
        {
            Text = "Island Share",
            Visible = true,
            Icon = System.Drawing.SystemIcons.Application,
            ContextMenuStrip = new System.Windows.Forms.ContextMenuStrip(),
        };
        _tray.ContextMenuStrip.Items.Add("Mostrar ilha", null, (_, _) => MainWindow?.Show());
        _tray.ContextMenuStrip.Items.Add("Sair", null, (_, _) => Shutdown());
        _tray.DoubleClick += (_, _) => MainWindow?.Show();

        // Lembretes: dispara popup sobre qualquer janela, inclusive jogos.
        Reminders.ReminderDue += r => Dispatcher.Invoke(() => new ReminderPopup(r).Show());
    }

    /// <summary>Registra erro de inicialização num arquivo — nunca some em silêncio.</summary>
    internal static void WriteStartupError(Exception? ex)
    {
        try
        {
            var folder = string.IsNullOrWhiteSpace(AppDataFolder)
                ? Path.GetTempPath() : AppDataFolder;
            Directory.CreateDirectory(folder);
            File.AppendAllText(Path.Combine(folder, "startup-error.log"),
                $"[{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss}] {ex}\n");
        }
        catch { /* log nunca pode derrubar o app */ }
    }

    private void WriteSmokeResult(bool ok, string detail, double? left = null, double? top = null,
        double? width = null, double? height = null, double? opacity = null, bool fullscreen = false)
    {
        try
        {
            // v2.0.2: os valores eram double.NaN por padrão e o System.Text.Json
            // rejeita NaN — o arquivo nunca era escrito e o CI falhava sem dizer
            // por quê. Agora são nullable: sem valor, sai null no JSON.
            // v2.0.2b: numa sessão sem monitor real (runner), PrimaryScreenWidth
            // pode ser ±Infinity — também rejeitado pelo JSON. Só usa se finito.
            // v2.0.2c: Left/Top/Width de uma janela que nunca carregou são NaN —
            // sanitiza TODOS os números (a mensagem de erro do .NET fala em
            // "infinity" para NaN também).
            static double? Fin(double? v) => v is { } d && double.IsFinite(d) ? d : null;
            double? sw = Fin(SystemParameters.PrimaryScreenWidth);
            double? sh = Fin(SystemParameters.PrimaryScreenHeight);
            var json = JsonSerializer.Serialize(new
            {
                ok, detail, left = Fin(left), top = Fin(top), width = Fin(width), height = Fin(height), opacity = Fin(opacity), fullscreen,
                version = "2.0.2",
                model = Settings.IslandModel,
                smokeArgModel = _smokeModel,
                screenWidth = sw,
                screenHeight = sh,
            }, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(_smokeOut, json);
        }
        catch (Exception ex)
        {
            // Último recurso: se nem o JSON sai, deixa um texto simples.
            try { File.WriteAllText(_smokeOut, $"{{\"ok\":false,\"detail\":\"write failed: {ex.Message}\"}}"); } catch { }
        }
    }

    /// <summary>
    /// Smoke-test (CI, runner Windows): espera a ilha carregar e um tick do
    /// detector de tela cheia (2 s), depois prova que a ilha está visível no
    /// topo-centro — e que a área de trabalho nua do runner NÃO a escondeu
    /// (o bug da v2.0.0). Sai com 0 se tudo confere, 1 se algo falhar.
    /// </summary>
    private async Task RunSmokeTestAsync()
    {
        // v2.0.2: registra "started" na hora — se o app morrer antes dos
        // 4 s, o arquivo existe e o log diz onde parou (antes, não havia nada).
        WriteSmokeResult(false, "started");
        // v2.0.2d: na sessão do runner, o Application.Run nem sempre mostra a
        // janela principal sozinho (IsVisible ficava false e o Loaded nunca
        // disparava). Mostra explicitamente — no PC real o Show() é no-op.
        await Dispatcher.InvokeAsync(() =>
        {
            if (MainWindow is System.Windows.Window w && !w.IsVisible)
            {
                try { w.Show(); } catch (Exception ex) { WriteStartupError(ex); }
            }
        });
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(4));
            var ok = true;
            var problems = new List<string>();
            double? left = null, top = null, width = null, height = null, opacity = null;
            var fullscreen = false;
            var model = IslandModels.Get(Settings.IslandModel);
            // Largura real do monitor: SystemParameters pode ser Infinito numa
            // sessão sem monitor (runner); WinForms devolve o valor real.
            var screenW = System.Windows.Forms.Screen.PrimaryScreen?.Bounds.Width is int bw && bw > 0
                ? (double)bw : 1920;
            await Dispatcher.InvokeAsync(() =>
            {
                if (MainWindow is not Views.MainWindow w)
                {
                    ok = false; problems.Add("MainWindow is null"); return;
                }
                left = w.Left; top = w.Top; width = w.Width; height = w.Height; opacity = w.Opacity;
                if (!w.IsLoaded) { ok = false; problems.Add("window not loaded"); }
                if (!w.IsVisible) { ok = false; problems.Add("window not visible"); }
                if (width is null || Math.Abs(width.Value - model.PillWidth) > 1) { ok = false; problems.Add($"width={width}, expected {model.PillWidth} (model {model.Id})"); }
                if (height is null || Math.Abs(height.Value - model.PillHeight) > 1) { ok = false; problems.Add($"height={height}, expected {model.PillHeight} (fullscreen bug?)"); }
                if (top < 0 || top > 20) { ok = false; problems.Add($"top={top}, expected 0..20"); }
                if (left is null || !double.IsFinite(left.Value) || left < -1 || left > screenW - model.PillWidth + 1)
                { ok = false; problems.Add($"left={left}, expected 0..{screenW - model.PillWidth}"); }
                if (opacity < 0.9) { ok = false; problems.Add($"opacity={opacity}, expected 1"); }
                fullscreen = FullscreenDetector.IsForegroundFullscreen();
                if (fullscreen) { ok = false; problems.Add("foreground wrongly detected as fullscreen on bare desktop"); }
            });
            WriteSmokeResult(ok, problems.Count == 0 ? $"island visible at top-center (model {model.Id})" : string.Join("; ", problems),
                left, top, width, height, opacity, fullscreen);
            Shutdown(ok ? 0 : 1);
        }
        catch (Exception ex)
        {
            WriteStartupError(ex);
            WriteSmokeResult(false, "smoke test crashed: " + ex.Message);
            Shutdown(1);
        }
    }

    private async Task ScanSubnetsAsync()
    {
        try
        {
            using var client = new LocalSendClient();
            using var http = new HttpClient(new HttpClientHandler
            {
                ServerCertificateCustomValidationCallback = (_, _, _, _) => true,
            });
            foreach (var (ip, mask) in HttpDiscovery.LocalSubnets())
            {
                var found = await HttpDiscovery.ScanSubnetAsync(SelfInfo, http, ip, mask);
                foreach (var (info, host) in found)
                {
                    DeviceCache.Upsert(info, host);
                    Dispatcher.Invoke(() =>
                    {
                        if (MainWindow is MainWindow w) w.RefreshDevices();
                    });
                }
            }
        }
        catch { /* descoberta é best-effort */ }
    }

    private void OnIncomingTransfer(object? sender, IncomingTransferEventArgs args)
    {
        Dispatcher.Invoke(() =>
        {
            var dlg = new AcceptDialog(args);
            var accepted = dlg.ShowDialog() == true;
            args.Decide(accepted, dlg.TrustDevice);
        });
    }

    private void OnTransferCompleted(object? sender, TransferCompletedEventArgs args)
    {
        Dispatcher.Invoke(() =>
        {
            if (MainWindow is MainWindow w) w.ShowReceived(args);
            NotificationService.ShowToast("Island Share",
                $"Recebido de {args.Sender.Alias}: {args.Files.Count} arquivo(s).");
            if (Settings.AutoOpenReceiveFolder)
            {
                try
                {
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                    {
                        FileName = ReceiveFolder.ResolveReceiveFolder(Settings),
                        UseShellExecute = true,
                    });
                }
                catch { }
            }
        });
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _tray?.Dispose();
        Discovery?.Dispose();
        _ = Server?.StopAsync();
        Clipboard.Save(Path.Combine(AppDataFolder, "clipboard.json"));
        Reminders.Save(Path.Combine(AppDataFolder, "reminders.json"));
        Notes.Save(Path.Combine(AppDataFolder, "notes.json")); // v2
        Tasks.Save(Path.Combine(AppDataFolder, "tasks.json")); // v2
        base.OnExit(e);
    }
}
