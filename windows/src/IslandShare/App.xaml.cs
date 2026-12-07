using System.IO;
using System.Net.Http;
using System.Security.Cryptography.X509Certificates;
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

    protected override async void OnStartup(StartupEventArgs e)
    {
        // Uma única instância.
        _mutex = new System.Threading.Mutex(true, "IslandShare-v1", out var isNew);
        if (!isNew) { Shutdown(); return; }

        AppDataFolder = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "IslandShare");
        Directory.CreateDirectory(AppDataFolder);

        Settings = AppSettings.Load();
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
