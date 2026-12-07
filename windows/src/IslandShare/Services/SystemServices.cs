using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using IslandShare.Protocol;

namespace IslandShare.Services;

/// <summary>Captura de tela (tela cheia) via GDI BitBlt — implementação completa.</summary>
public static class ScreenshotService
{
    [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr hDC);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleBitmap(IntPtr hDC, int width, int height);
    [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr hDC, IntPtr hObject);
    [DllImport("gdi32.dll")] private static extern bool BitBlt(IntPtr hDestDC, int x, int y, int width, int height,
        IntPtr hSrcDC, int xSrc, int ySrc, int rop);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr hObject);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr hDC);
    private const int SRCCOPY = 0x00CC0020;

    /// <summary>Captura todos os monitores e salva PNG em Imagens\Island Share. Devolve o caminho.</summary>
    public static string CaptureFullScreen()
    {
        var bounds = System.Windows.Forms.SystemInformation.VirtualScreen;
        var folder = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Island Share");
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder,
            $"captura-{DateTime.Now:yyyy-MM-dd-HHmmss}.png");

        var hdcSrc = GetDC(IntPtr.Zero);
        var hdcDest = CreateCompatibleDC(hdcSrc);
        var hBitmap = CreateCompatibleBitmap(hdcSrc, bounds.Width, bounds.Height);
        var hOld = SelectObject(hdcDest, hBitmap);
        try
        {
            BitBlt(hdcDest, 0, 0, bounds.Width, bounds.Height, hdcSrc, bounds.X, bounds.Y, SRCCOPY);
            using var bmp = Image.FromHbitmap(hBitmap);
            bmp.Save(path, ImageFormat.Png);
        }
        finally
        {
            SelectObject(hdcDest, hOld);
            DeleteObject(hBitmap);
            DeleteDC(hdcDest);
            ReleaseDC(IntPtr.Zero, hdcSrc);
        }
        return path;
    }
}

/// <summary>
/// Gravação de tela — PARCIAL (honesto): usa Windows.Media.AppRecording
/// (gravador do Windows/Game Bar). Exige que a gravação de jogos esteja
/// habilitada no Windows; em PCs sem suporte, StartAsync devolve false e a
/// ilha informa "gravação indisponível neste PC". Captura de tela (acima) é completa.
/// </summary>
public sealed class RecordingService
{
    private Windows.Media.AppRecording.AppRecordingManager? _manager;
    // A operação devolvida por StartRecordingToFileAsync: parar a gravação
    // é CANCELAR essa operação (a API WinRT não tem StopRecordingAsync).
    private Windows.Foundation.IAsyncOperation<Windows.Media.AppRecording.AppRecordingResult>? _recordOperation;
    private string? _recordedPath;
    public bool IsRecording { get; private set; }

    public async Task<(bool Ok, string? FilePath, string? Error)> StartAsync()
    {
        try
        {
            _manager = Windows.Media.AppRecording.AppRecordingManager.GetDefault();
            if (_manager is null) return (false, null, "AppRecording indisponível.");
            var status = _manager.GetStatus();
            if (!status.CanRecord) return (false, null, "A gravação está desativada nas configurações do Windows (Jogos > Capturas).");

            var folder = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "Island Share");
            Directory.CreateDirectory(folder);
            var fileName = $"gravacao-{DateTime.Now:yyyy-MM-dd-HHmmss}.mp4";
            var folderObj = await Windows.Storage.StorageFolder.GetFolderFromPathAsync(folder);
            var file = await folderObj.CreateFileAsync(
                fileName, Windows.Storage.CreationCollisionOption.GenerateUniqueName);
            _recordedPath = file.Path;
            _recordOperation = _manager.StartRecordingToFileAsync(file);
            var result = await _recordOperation;
            if (!result.Succeeded) return (false, null, result.ExtendedError?.Message ?? "Falha ao iniciar a gravação.");
            IsRecording = true;
            return (true, file.Path, null);
        }
        catch (Exception ex) { return (false, null, ex.Message); }
    }

    public async Task<string?> StopAsync()
    {
        try
        {
            if (_manager is null || !IsRecording) return null;
            // Parar = cancelar a operação de gravação (Microsoft Learn:
            // "Manually start and stop recording your app to a file").
            // O cancelamento finaliza o arquivo no disco.
            _recordOperation?.Cancel();
            try { if (_recordOperation is not null) await _recordOperation; }
            catch (TaskCanceledException) { /* esperado: o cancelamento parou a gravação */ }
            IsRecording = false;
            _recordOperation = null;
            return _recordedPath;
        }
        catch { IsRecording = false; return null; }
    }
}

/// <summary>Toast do Windows + tentativa de espelhar notificações na ilha.</summary>
public static class NotificationService
{
    public static void ShowToast(string title, string message)
    {
        try
        {
            var xml = new Windows.Data.Xml.Dom.XmlDocument();
            xml.LoadXml($"""
                <toast><visual><binding template="ToastGeneric">
                <text>{System.Security.SecurityElement.Escape(title)}</text>
                <text>{System.Security.SecurityElement.Escape(message)}</text>
                </binding></visual></toast>
                """);
            var toast = new Windows.UI.Notifications.ToastNotification(xml);
            Windows.UI.Notifications.ToastNotificationManager.CreateToastNotifier().Show(toast);
        }
        catch { /* toast exige AppUserModelID; falha silenciosa é aceitável */ }
    }

    /// <summary>
    /// Espelhamento de notificações (UserNotificationListener) — BEST-EFFORT:
    /// exige permissão do usuário em Configurações &gt; Sistema &gt; Notificações.
    /// Devolve false quando o acesso não foi concedido; as notificações de
    /// transferência (toast acima) funcionam independentemente.
    /// </summary>
    public static async Task<(bool Granted, string? Error)> TryEnableMirroringAsync(
        Action<string, string> onNotification)
    {
        try
        {
            var listener = Windows.UI.Notifications.Management.UserNotificationListener.Current;
            var status = await listener.RequestAccessAsync();
            if (status != Windows.UI.Notifications.Management.UserNotificationListenerAccessStatus.Allowed)
                return (false, "Permissão de notificações não concedida em Configurações > Sistema > Notificações.");
            listener.NotificationChanged += (_, e) =>
            {
                try
                {
                    var n = listener.GetNotification(e.UserNotificationId);
                    var text = n?.Notification?.Visual?.GetBinding(Windows.UI.Notifications.KnownNotificationBindings.ToastGeneric)
                        ?.GetTextElements().FirstOrDefault()?.Text ?? "";
                    onNotification(n?.AppInfo?.DisplayInfo?.DisplayName ?? "App", text);
                }
                catch { }
            };
            return (true, null);
        }
        catch (Exception ex) { return (false, ex.Message); }
    }
}

/// <summary>Controles rápidos: Wi-Fi/Bluetooth via WinRT Radios, brilho via WMI, modo noturno = tema escuro.</summary>
public static class QuickControlsService
{
    public static async Task<IReadOnlyList<(string Name, bool IsOn, Func<Task> Toggle)>> GetRadiosAsync()
    {
        var result = new List<(string, bool, Func<Task>)>();
        try
        {
            var radios = await Windows.Devices.Radios.Radio.GetRadiosAsync();
            foreach (var radio in radios)
            {
                var r = radio;
                result.Add((r.Name, r.State == Windows.Devices.Radios.RadioState.On, async () =>
                {
                    await r.SetStateAsync(r.State == Windows.Devices.Radios.RadioState.On
                        ? Windows.Devices.Radios.RadioState.Off
                        : Windows.Devices.Radios.RadioState.On);
                }));
            }
        }
        catch { /* rádios indisponíveis sem permissão */ }
        return result;
    }

    /// <summary>Brilho (0–100) via WMI WmiMonitorBrightnessMethods. null = não suportado.</summary>
    public static int? GetBrightness()
    {
        try
        {
            using var searcher = new System.Management.ManagementObjectSearcher(
                @"root\WMI", "SELECT CurrentBrightness FROM WmiMonitorBrightness");
            foreach (System.Management.ManagementObject o in searcher.Get())
                return Convert.ToInt32(o["CurrentBrightness"]);
        }
        catch { }
        return null;
    }

    public static void SetBrightness(int level)
    {
        try
        {
            using var searcher = new System.Management.ManagementObjectSearcher(
                @"root\WMI", "SELECT * FROM WmiMonitorBrightnessMethods");
            foreach (System.Management.ManagementObject o in searcher.Get())
            {
                o.InvokeMethod("WmiSetBrightness", new object[] { 0, Math.Clamp(level, 0, 100) });
                break;
            }
        }
        catch { }
    }

    /// <summary>Modo noturno: alterna o tema escuro de apps do Windows (registro AppsUseLightTheme).</summary>
    public static bool IsNightModeOn()
    {
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is int v && v == 0;
        }
        catch { return false; }
    }

    public static void SetNightMode(bool on)
    {
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            key.SetValue("AppsUseLightTheme", on ? 0 : 1, Microsoft.Win32.RegistryValueKind.DWord);
            key.SetValue("SystemUsesLightTheme", on ? 0 : 1, Microsoft.Win32.RegistryValueKind.DWord);
        }
        catch { }
    }
}

/// <summary>Firewall: tenta liberar a porta 53317 (TCP+UDP) via netsh com elevação (UAC).
/// Falha graciosa: devolve false e a UI explica o passo manual.</summary>
public static class FirewallService
{
    public static async Task<bool> TryAddRuleAsync()
    {
        try
        {
            foreach (var proto in new[] { "TCP", "UDP" })
            {
                var psi = new System.Diagnostics.ProcessStartInfo
                {
                    FileName = "netsh",
                    Arguments = $"advfirewall firewall add rule name=\"Island Share\" dir=in action=allow protocol={proto} localport=53317",
                    Verb = "runas",
                    UseShellExecute = true,
                    CreateNoWindow = true,
                    WindowStyle = System.Diagnostics.ProcessWindowStyle.Hidden,
                };
                using var p = System.Diagnostics.Process.Start(psi);
                if (p is not null) await p.WaitForExitAsync();
            }
            return true;
        }
        catch
        {
            // Sem elevação / UAC recusado: o usuário libera manualmente.
            return false;
        }
    }

    public const string ManualInstructions =
        "Libere a porta 53317 no Firewall do Windows (netsh advfirewall firewall add rule " +
        "name=\"Island Share\" dir=in action=allow protocol=TCP localport=53317) e marque a rede Wi-Fi como Privada.";
}

/// <summary>Detecta janela em tela cheia (jogo/vídeo) no monitor principal.</summary>
public static class FullscreenDetector
{
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr hWnd, uint flags);
    [DllImport("user32.dll")] private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO info);
    [DllImport("user32.dll", CharSet = CharSet.Auto)] private static extern int GetClassName(IntPtr hWnd, System.Text.StringBuilder lpClassName, int nMaxCount);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [StructLayout(LayoutKind.Sequential)] private struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private struct MONITORINFO
    {
        public uint cbSize; public RECT rcMonitor; public RECT rcWork; public uint dwFlags;
    }

    public static bool IsForegroundFullscreen()
    {
        try
        {
            var hwnd = GetForegroundWindow();
            if (hwnd == IntPtr.Zero) return false;
            // v2.0.1: a nossa própria janela nunca é "tela cheia" — sem isso,
            // a ilha podia se esconder de si mesma.
            GetWindowThreadProcessId(hwnd, out var pid);
            if (pid == (uint)System.Diagnostics.Process.GetCurrentProcess().Id) return false;
            // v2.0.1: a área de trabalho nua (Progman/WorkerW) cobre o monitor
            // inteiro, mas não é jogo/vídeo — não pode esconder a ilha.
            var name = new System.Text.StringBuilder(256);
            if (GetClassName(hwnd, name, name.Capacity) > 0
                && FullscreenMath.IsShellWindowClass(name.ToString()))
                return false;
            if (!GetWindowRect(hwnd, out var rect)) return false;
            var monitor = MonitorFromWindow(hwnd, 2);
            var info = new MONITORINFO { cbSize = (uint)Marshal.SizeOf<MONITORINFO>() };
            if (!GetMonitorInfo(monitor, ref info)) return false;
            return FullscreenMath.IsCovering(rect.Left, rect.Top, rect.Right, rect.Bottom,
                info.rcMonitor.Left, info.rcMonitor.Top, info.rcMonitor.Right, info.rcMonitor.Bottom);
        }
        catch { return false; }
    }
}

/// <summary>Acrílico real via SetWindowCompositionAttribute (AccentPolicy).</summary>
public static class AcrylicHelper
{
    [DllImport("user32.dll")] private static extern int SetWindowCompositionAttribute(IntPtr hwnd, ref WindowCompositionAttributeData data);

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowCompositionAttributeData
    {
        public WindowCompositionAttribute Attribute;
        public IntPtr Data;
        public int SizeOfData;
    }

    private enum WindowCompositionAttribute { WCA_ACCENT_POLICY = 19 }

    [StructLayout(LayoutKind.Sequential)]
    private struct AccentPolicy
    {
        public int AccentState;
        public int AccentFlags;
        public int GradientColor;
        public int AnimationId;
    }

    /// <summary>Aplica blur/acrílico na janela. accentState 3 = acrylic, 4 = blur-behind.</summary>
    public static void EnableAcrylic(IntPtr hwnd, int tintRgb = 0x1A1A1E, byte alpha = 0xCC)
    {
        try
        {
            var policy = new AccentPolicy
            {
                AccentState = 3,
                AccentFlags = 2,
                GradientColor = (int)((uint)alpha << 24 | (uint)tintRgb),
            };
            var size = Marshal.SizeOf(policy);
            var ptr = Marshal.AllocHGlobal(size);
            Marshal.StructureToPtr(policy, ptr, false);
            var data = new WindowCompositionAttributeData
            {
                Attribute = WindowCompositionAttribute.WCA_ACCENT_POLICY,
                Data = ptr, SizeOfData = size,
            };
            SetWindowCompositionAttribute(hwnd, ref data);
            Marshal.FreeHGlobal(ptr);
        }
        catch { }
    }
}

/// <summary>Monitor de chamada: pico do microfone &gt; limiar = app capturando áudio.</summary>
public sealed class CallMonitorService : IDisposable
{
    private readonly System.Timers.Timer _timer = new(TimeSpan.FromSeconds(1));
    private DateTimeOffset? _callStart;
    public bool InCall { get; private set; }
    public TimeSpan CallDuration => _callStart is null ? TimeSpan.Zero : DateTimeOffset.Now - _callStart.Value;
    public event Action<bool, TimeSpan>? CallStateChanged;

    public CallMonitorService()
    {
        _timer.Elapsed += (_, _) => Poll();
        _timer.Start();
    }

    private void Poll()
    {
        var peak = CoreAudio.GetMicPeak();
        var active = peak is > 0.01f;
        if (active && !InCall)
        {
            InCall = true; _callStart = DateTimeOffset.Now;
            CallStateChanged?.Invoke(true, TimeSpan.Zero);
        }
        else if (!active && InCall)
        {
            InCall = false; _callStart = null;
            CallStateChanged?.Invoke(false, TimeSpan.Zero);
        }
        else if (active)
        {
            CallStateChanged?.Invoke(true, CallDuration);
        }
    }

    public void Dispose() => _timer.Dispose();
}
