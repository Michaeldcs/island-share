using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using IslandShare.Protocol;
using IslandShare.Services;

namespace IslandShare.Views;

public partial class MainWindow : Window
{
    private const int WM_HOTKEY = 0x0312;
    private const int WM_CLIPBOARDUPDATE = 0x031D;
    private const int HOTKEY_MIC = 9001;
    private const int MOD_CONTROL = 0x0002;
    private const int MOD_ALT = 0x0001;

    [DllImport("user32.dll")] private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
    [DllImport("user32.dll")] private static extern bool AddClipboardFormatListener(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool RemoveClipboardFormatListener(IntPtr hwnd);

    private readonly MediaSessionService _media = new();
    private readonly PerfService _perf = new();
    private readonly FpsMonitor _fps = new();
    private readonly CallMonitorService _calls = new();
    private readonly RecordingService _recording = new();
    private readonly DispatcherTimer _collapseTimer = new() { Interval = TimeSpan.FromMilliseconds(900) };
    private readonly DispatcherTimer _pollTimer = new() { Interval = TimeSpan.FromSeconds(2) };
    private readonly DispatcherTimer _mediaTimer = new() { Interval = TimeSpan.FromSeconds(2) };
    private GameStripWindow? _gameStrip;
    private bool _expanded;
    private bool _isFullscreen;
    private bool _suppressVolumeSlider;

    public MainWindow()
    {
        InitializeComponent();
        Loaded += OnLoaded;
        Closed += (_, _) => Cleanup();
        _collapseTimer.Tick += (_, _) => { _collapseTimer.Stop(); Collapse(); };
        _pollTimer.Tick += (_, _) => PollFullscreen();
        _mediaTimer.Tick += async (_, _) => await _media.RefreshAsync();
        _calls.CallStateChanged += (inCall, dur) => Dispatcher.Invoke(() =>
        {
            CallTimer.Visibility = inCall ? Visibility.Visible : Visibility.Collapsed;
            CallTimer.Text = inCall ? $"📞 {dur:mm\\:ss}" : "";
            PillSubtitle.Text = inCall ? "Em chamada — Ctrl+Alt+M silencia o mic" : "Acer Nitro · pronto para receber";
        });
        _media.Changed += () => Dispatcher.Invoke(UpdateMediaUi);
        App.Clipboard.Changed += () => Dispatcher.Invoke(RefreshClipboard);
        App.Shelf.Changed += () => Dispatcher.Invoke(RefreshShelf);
        App.Reminders.Changed += () => Dispatcher.Invoke(RefreshReminders);
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        var source = HwndSource.FromHwnd(hwnd);
        source.AddHook(WndProc);
        RegisterHotKey(hwnd, HOTKEY_MIC, MOD_CONTROL | MOD_ALT, 0x4D); // Ctrl+Alt+M
        AddClipboardFormatListener(hwnd);
        ApplyTheme(App.Settings.Theme);
        LoadSettingsIntoUi();
        CenterTop();
        _perf.Initialize();
        _fps.Start();
        _ = _media.InitializeAsync();
        _ = TryEnableNotificationMirroringAsync();
        RefreshDevices();
        RefreshShelf();
        RefreshClipboard();
        RefreshReminders();
        _pollTimer.Start();
        _mediaTimer.Start();
        UpdateVolumeSlider();
        var brightness = QuickControlsService.GetBrightness();
        if (brightness is not null) { _suppressVolumeSlider = true; BrightnessSlider.Value = brightness.Value; _suppressVolumeSlider = false; }
        await Task.CompletedTask;
    }

    private async Task TryEnableNotificationMirroringAsync()
    {
        if (!App.Settings.MirrorNotifications) return;
        var (granted, error) = await NotificationService.TryEnableMirroringAsync((app, text) =>
            Dispatcher.Invoke(() => PillSubtitle.Text = $"{app}: {text}"));
        if (!granted)
            Dispatcher.Invoke(() => PillSubtitle.Text = "Espelhamento de notificações: " + (error ?? "sem permissão"));
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_HOTKEY && wParam.ToInt32() == HOTKEY_MIC)
        {
            var muted = CoreAudio.ToggleMicMute();
            PillSubtitle.Text = muted == true ? "Microfone silenciado (Ctrl+Alt+M)" : "Microfone ativo (Ctrl+Alt+M)";
            handled = true;
        }
        else if (msg == WM_CLIPBOARDUPDATE)
        {
            ReadClipboard();
        }
        return IntPtr.Zero;
    }

    private void ReadClipboard()
    {
        try
        {
            if (System.Windows.Clipboard.ContainsText())
                App.Clipboard.AddText(System.Windows.Clipboard.GetText());
            else if (System.Windows.Clipboard.ContainsFileDropList())
                App.Clipboard.AddFiles(System.Windows.Clipboard.GetFileDropList().Cast<string>());
            else if (System.Windows.Clipboard.ContainsImage())
                App.Clipboard.AddImage();
        }
        catch { /* área de transferência ocupada por outro app */ }
    }

    private void Cleanup()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        UnregisterHotKey(hwnd, HOTKEY_MIC);
        RemoveClipboardFormatListener(hwnd);
        _perf.Dispose();
        _fps.Dispose();
        _calls.Dispose();
        _gameStrip?.Close();
    }

    // ---------- Ilha: expandir / recolher ----------

    private void CenterTop()
    {
        Left = (SystemParameters.PrimaryScreenWidth - Width) / 2;
        Top = App.Settings.NotchDocked ? 0 : 6;
    }

    private void Expand()
    {
        if (_expanded || _isFullscreen) return;
        _expanded = true;
        _collapseTimer.Stop();
        MainTabs.Visibility = Visibility.Visible;
        AnimateHeight(64, 480);
    }

    private void Collapse()
    {
        if (!_expanded) return;
        _expanded = false;
        MainTabs.Visibility = Visibility.Collapsed;
        AnimateHeight(Height, _isFullscreen ? 8 : 64);
    }

    private void AnimateHeight(double from, double to)
    {
        var anim = new DoubleAnimation(from, to, TimeSpan.FromMilliseconds(320))
        {
            EasingFunction = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.4 },
        };
        BeginAnimation(HeightProperty, anim);
    }

    private void Window_MouseEnter(object sender, System.Windows.Input.MouseEventArgs e) { _collapseTimer.Stop(); Expand(); }
    private void Window_MouseLeave(object sender, System.Windows.Input.MouseEventArgs e) { _collapseTimer.Start(); }
    private void Pill_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2) { Collapse(); return; }
        if (_expanded) Collapse(); else Expand();
        try { DragMove(); } catch { /* arrastar é opcional */ }
    }

    private void Window_MouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (e.Delta > 0) VolumeService.StepUp(); else VolumeService.StepDown();
        UpdateVolumeSlider();
        PillSubtitle.Text = $"Volume {(VolumeService.Level is float v ? (int)(v * 100) : 0)}%";
    }

    private void SettingsButton_Click(object sender, RoutedEventArgs e)
    {
        Expand();
        MainTabs.SelectedIndex = 5;
    }

    // ---------- Tela cheia / faixa de jogos ----------

    private void PollFullscreen()
    {
        _isFullscreen = FullscreenDetector.IsForegroundFullscreen();
        if (_isFullscreen && App.Settings.HideOnFullscreen)
        {
            if (!_expanded) { Height = 8; Opacity = 0.35; }
            if (App.Settings.ShowGameStrip) ShowGameStrip();
        }
        else
        {
            Opacity = 1;
            if (!_expanded) Height = 64;
            _gameStrip?.Hide();
        }
        if (_gameStrip?.IsVisible == true) UpdateGameStrip();
    }

    private void ShowGameStrip()
    {
        _gameStrip ??= new GameStripWindow();
        if (!_gameStrip.IsVisible) _gameStrip.Show();
        UpdateGameStrip();
    }

    private void UpdateGameStrip()
    {
        _perf.Refresh();
        _gameStrip?.Update(_fps.Fps, _perf.CpuPercent, _perf.GpuPercent, _perf.RamUsedPercent,
            _fps.Error is not null ? "FPS indisponível (ETW)" : null);
    }

    // ---------- Mídia ----------

    private void UpdateMediaUi()
    {
        MediaTitle.Text = _media.Title;
        MediaArtist.Text = _media.Artist;
        CoverImage.Source = _media.Cover;
        PlayPauseButton.Content = _media.IsPlaying ? "⏸" : "▶";
        MediaPosition.Text = _media.Duration > TimeSpan.Zero
            ? $"{_media.Position:mm\\:ss} / {_media.Duration:mm\\:ss}" : "";
        if (!_expanded) PillTitle.Text = _media.IsPlaying ? $"▶ {_media.Title}" : "Island Share";
    }

    private async void PlayPause_Click(object sender, RoutedEventArgs e) => await _media.TogglePlayPauseAsync();
    private async void Next_Click(object sender, RoutedEventArgs e) => await _media.NextAsync();
    private async void Prev_Click(object sender, RoutedEventArgs e) => await _media.PreviousAsync();

    // ---------- Prateleira ----------

    private void Window_DragEnter(object sender, System.Windows.DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(System.Windows.DataFormats.FileDrop) ? System.Windows.DragDropEffects.Copy : System.Windows.DragDropEffects.None;
        e.Handled = true;
    }

    private void Window_Drop(object sender, System.Windows.DragEventArgs e)
    {
        if (e.Data.GetData(System.Windows.DataFormats.FileDrop) is string[] files)
        {
            App.Shelf.Add(files);
            Expand();
            MainTabs.SelectedIndex = 1;
        }
    }

    private void RefreshShelf()
    {
        ShelfList.Items.Clear();
        foreach (var p in App.Shelf.Items) ShelfList.Items.Add(p);
    }

    private void ShelfList_PreviewMouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || ShelfList.SelectedItem is not string path) return;
        var data = new System.Windows.DataObject(System.Windows.DataFormats.FileDrop, new[] { path });
        DragDrop.DoDragDrop(ShelfList, data, System.Windows.DragDropEffects.Copy | System.Windows.DragDropEffects.Move);
    }

    private void ClearShelf_Click(object sender, RoutedEventArgs e) => App.Shelf.Clear();

    private async void SendShelf_Click(object sender, RoutedEventArgs e)
    {
        var target = App.DeviceCache.All.FirstOrDefault(d => d.DeviceType == "mobile")
                     ?? App.DeviceCache.All.FirstOrDefault();
        if (target is null || target.IpAddress is null)
        {
            SendStatus.Text = "Nenhum celular encontrado ainda. Verifique se está na mesma Wi-Fi.";
            return;
        }
        await SendToDeviceAsync(target);
    }

    private async void SendToSelected_Click(object sender, RoutedEventArgs e)
    {
        if (DevicesList.SelectedItem is not string line) return;
        var fp = line.Split('|').LastOrDefault()?.Trim();
        var target = App.DeviceCache.All.FirstOrDefault(d => d.Fingerprint == fp);
        if (target?.IpAddress is null) return;
        await SendToDeviceAsync(target);
    }

    private async Task SendToDeviceAsync(KnownDevice target)
    {
        try
        {
            SendStatus.Text = $"Enviando {App.Shelf.Items.Count} arquivo(s) para {target.Alias}…";
            using var client = new LocalSendClient();
            await client.SendFilesAsync(App.SelfInfo,
                new DeviceInfo { Alias = target.Alias, Fingerprint = target.Fingerprint, Port = target.Port, Protocol = target.Protocol },
                target.IpAddress!, App.Shelf.Items,
                (sent, total) => Dispatcher.Invoke(() => ShowTransferProgress(
                    App.Shelf.Items.FirstOrDefault() ?? "", total == 0 ? 0 : (double)sent / total)));
            // Em HTTPS, a fingerprint verdadeira é a do certificado apresentado.
            // Se ela diferir da que o cache aprendeu pelo JSON, corrige o cache.
            if (!string.IsNullOrEmpty(client.LastSeenFingerprint) &&
                !string.Equals(client.LastSeenFingerprint, target.Fingerprint, StringComparison.OrdinalIgnoreCase))
            {
                App.DeviceCache.UpdateFingerprint(target.Fingerprint, client.LastSeenFingerprint);
                RefreshDevices();
            }
            SendStatus.Text = $"Enviado para {target.Alias}.";
            NotificationService.ShowToast("Island Share", $"Enviado para {target.Alias}.");
        }
        catch (Exception ex) { SendStatus.Text = "Falha ao enviar: " + ex.Message; }
    }

    // ---------- Área de transferência ----------

    private void RefreshClipboard()
    {
        ClipboardList.Items.Clear();
        foreach (var item in App.Clipboard.Items)
            ClipboardList.Items.Add($"{(item.Pinned ? "📌 " : "")}[{item.Kind}] {item.Text}");
    }

    private void ClipboardList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ClipboardList.SelectedIndex < 0) return;
        var item = App.Clipboard.Items[ClipboardList.SelectedIndex];
        try
        {
            if (item.Kind == "files")
            {
                var coll = new System.Collections.Specialized.StringCollection();
                coll.AddRange(item.Files.ToArray());
                System.Windows.Clipboard.SetFileDropList(coll);
            }
            if (item.Kind is "text" or "link") System.Windows.Clipboard.SetText(item.Text);
            PillSubtitle.Text = "Restaurado da área de transferência.";
        }
        catch { }
        ClipboardList.SelectedIndex = -1;
    }

    // ---------- Dispositivos ----------

    public void RefreshDevices()
    {
        DevicesList.Items.Clear();
        foreach (var d in App.DeviceCache.All)
            DevicesList.Items.Add($"{d.Alias} · {d.DeviceModel} · {d.IpAddress ?? "?"} · {(d.TrustedAutoAccept ? "confiável" : "novo")} | {d.Fingerprint}");
    }

    private async void RefreshDevices_Click(object sender, RoutedEventArgs e)
    {
        await App.Discovery.AnnounceAsync();
        RefreshDevices();
    }

    // ---------- Lembretes ----------

    private void AddReminder_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(ReminderText.Text)) return;
        var minutes = (ReminderMinutes.SelectedItem as ComboBoxItem)?.Tag is string t && int.TryParse(t, out var m) ? m : 15;
        App.Reminders.Add(ReminderText.Text.Trim(), TimeSpan.FromMinutes(minutes));
        ReminderText.Text = "";
    }

    private void RefreshReminders()
    {
        RemindersList.Items.Clear();
        foreach (var r in App.Reminders.Items)
            RemindersList.Items.Add($"{r.DueUtc.LocalDateTime:HH:mm} — {r.Text}{(r.Done ? " ✓" : "")}");
    }

    // ---------- Transferências (ilha cresce) ----------

    public void ShowTransferProgress(string fileName, double progress)
    {
        TransferBar.Visibility = Visibility.Visible;
        TransferBar.Value = progress;
        PillSubtitle.Text = $"Recebendo {Path.GetFileName(fileName)}… {(int)(progress * 100)}%";
        if (!_expanded && Height < 64) Height = 64;
        if (progress >= 1) TransferBar.Visibility = Visibility.Collapsed;
    }

    public void ShowReceived(TransferCompletedEventArgs args)
    {
        PillSubtitle.Text = $"Recebido ✓ {args.Files.Count} arquivo(s) de {args.Sender.Alias}";
        TransferBar.Visibility = Visibility.Collapsed;
        Expand();
        MainTabs.SelectedIndex = 3;
    }

    // ---------- Controles / configurações ----------

    private void LoadSettingsIntoUi()
    {
        var s = App.Settings;
        ThemeBox.SelectedIndex = s.Theme switch { "glass" => 1, "acrylic" => 2, _ => 0 };
        NotchDockedBox.IsChecked = s.NotchDocked;
        HideFullscreenBox.IsChecked = s.HideOnFullscreen;
        GameStripBox.IsChecked = s.ShowGameStrip;
        DeviceNameBox.Text = s.DeviceName;
        ReceiveFolderBox.Text = s.ReceiveFolder;
        AutoAcceptBox.IsChecked = s.AutoAcceptTrustedOnly;
        AutoOpenBox.IsChecked = s.AutoOpenReceiveFolder;
    }

    private void ApplyTheme(string theme)
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (theme == "glass" || theme == "acrylic")
        {
            IslandBorder.Background = new System.Windows.Media.SolidColorBrush(
                System.Windows.Media.Color.FromArgb(0xB3, 0x1A, 0x1A, 0x1E));
            AcrylicHelper.EnableAcrylic(hwnd);
        }
        else
        {
            IslandBorder.Background = (System.Windows.Media.Brush)FindResource("IslandBackground");
        }
    }

    private void ThemeBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ThemeBox.SelectedItem is not ComboBoxItem item) return;
        var theme = item.Tag as string ?? "dark";
        App.Settings.Theme = theme;
        App.Settings.Save();
        ApplyTheme(theme);
    }

    private void IslandMode_Changed(object sender, RoutedEventArgs e)
    {
        App.Settings.NotchDocked = NotchDockedBox.IsChecked == true;
        App.Settings.HideOnFullscreen = HideFullscreenBox.IsChecked == true;
        App.Settings.ShowGameStrip = GameStripBox.IsChecked == true;
        App.Settings.Save();
        CenterTop();
    }

    private void SharingSetting_Changed(object sender, RoutedEventArgs e)
    {
        App.Settings.AutoAcceptTrustedOnly = AutoAcceptBox.IsChecked == true;
        App.Settings.AutoOpenReceiveFolder = AutoOpenBox.IsChecked == true;
        App.Settings.Save();
    }

    private void SaveDeviceName_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(DeviceNameBox.Text)) return;
        App.Settings.DeviceName = DeviceNameBox.Text.Trim();
        App.Settings.ReceiveFolder = ReceiveFolderBox.Text.Trim();
        App.Settings.Save();
        PillSubtitle.Text = "Nome salvo — reinicie a ilha para aplicar o novo nome na rede.";
    }

    private void UpdateVolumeSlider()
    {
        var level = VolumeService.Level;
        if (level is null) return;
        _suppressVolumeSlider = true;
        VolumeSlider.Value = level.Value * 100;
        _suppressVolumeSlider = false;
    }

    private void VolumeSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_suppressVolumeSlider) return;
        VolumeService.Set((float)(VolumeSlider.Value / 100));
    }

    private void BrightnessSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_suppressVolumeSlider) return;
        QuickControlsService.SetBrightness((int)BrightnessSlider.Value);
    }

    private async void Radios_Click(object sender, RoutedEventArgs e)
    {
        var radios = await QuickControlsService.GetRadiosAsync();
        RadiosStatus.Text = radios.Count == 0
            ? "Wi-Fi/Bluetooth: sem acesso via API (use as configurações do Windows)."
            : string.Join("\n", radios.Select(r => $"{r.Name}: {(r.IsOn ? "ligado" : "desligado")}"));
    }

    private void NightMode_Click(object sender, RoutedEventArgs e)
    {
        var on = !QuickControlsService.IsNightModeOn();
        QuickControlsService.SetNightMode(on);
        RadiosStatus.Text = on ? "Modo noturno ligado (tema escuro do Windows)." : "Modo noturno desligado.";
    }

    private void Screenshot_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var path = ScreenshotService.CaptureFullScreen();
            CaptureStatus.Text = "Captura salva em: " + path;
        }
        catch (Exception ex) { CaptureStatus.Text = "Falha na captura: " + ex.Message; }
    }

    private async void Record_Click(object sender, RoutedEventArgs e)
    {
        if (_recording.IsRecording)
        {
            var path = await _recording.StopAsync();
            RecordButton.Content = "● Gravar tela";
            CaptureStatus.Text = path is null ? "Gravação parada (arquivo não salvo)." : "Gravação salva em: " + path;
            return;
        }
        var (ok, file, error) = await _recording.StartAsync();
        if (ok) { RecordButton.Content = "■ Parar gravação"; CaptureStatus.Text = "Gravando…"; }
        else CaptureStatus.Text = "Gravação indisponível: " + error;
    }
}
