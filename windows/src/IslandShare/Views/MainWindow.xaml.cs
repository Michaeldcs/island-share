using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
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
    private const int HOTKEY_TAB_BASE = 9100; // Ctrl+Shift+1..6 -> 9101..9106
    private const int MOD_CONTROL = 0x0002;
    private const int MOD_ALT = 0x0001;
    private const int MOD_SHIFT = 0x0004;

    // Aba de cada atalho Ctrl+Shift+N (1=Tocando, 2=Prateleira, 3=Notas,
    // 4=Tarefas, 5=Pomodoro, 6=Clima) — índices do TabControl.
    private static readonly int[] TabHotkeyTargets = { 0, 5, 1, 2, 3, 4 };

    private static readonly HttpClient _http = new()
    {
        Timeout = TimeSpan.FromSeconds(10),
    };

    private readonly System.Windows.Forms.Screen _screen;
    private readonly bool _isPrimary;
    private readonly PomodoroTimer _pomodoro = new();
    private readonly DispatcherTimer _pomodoroTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly DispatcherTimer _mixerTimer = new() { Interval = TimeSpan.FromSeconds(3) };
    private readonly Dictionary<string, (IReadOnlyList<LrcLyrics.LyricLine> Synced, string Plain)> _lyricsCache = new();
    private IReadOnlyList<LrcLyrics.LyricLine> _lyricsLines = Array.Empty<LrcLyrics.LyricLine>();
    private string _lyricsFor = "";
    private string _mixerSignature = "";
    private Guid? _selectedNoteId;
    private string? _lastAgentNote;
    private DateTimeOffset _lastAgentNoteAt;
    private bool _showingTransfer;
    private bool _hotkeysRegistered;
    private bool _loadingUi; // true enquanto LoadSettingsIntoUi sincroniza os controles

    static MainWindow()
    {
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("IslandShare/2.0");
    }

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
    private readonly DispatcherTimer _diPulseTimer = new() { Interval = TimeSpan.FromSeconds(3) }; // Dynamic Island: volta sozinha
    private LiveActivityPill.Kind _lastDiKind = LiveActivityPill.Kind.None;
    private string _transferFileName = "";
    private double _transferProgress;
    private readonly DispatcherTimer _pollTimer = new() { Interval = TimeSpan.FromSeconds(2) };
    private readonly DispatcherTimer _mediaTimer = new() { Interval = TimeSpan.FromSeconds(2) };
    private GameStripWindow? _gameStrip;
    private bool _expanded;
    private bool _isFullscreen;
    private bool _suppressVolumeSlider;

    public MainWindow() : this(System.Windows.Forms.Screen.PrimaryScreen!, isPrimary: true)
    {
    }

    public MainWindow(System.Windows.Forms.Screen screen, bool isPrimary)
    {
        _screen = screen ?? System.Windows.Forms.Screen.PrimaryScreen!;
        _isPrimary = isPrimary;
        InitializeComponent();
        Loaded += OnLoaded;
        Closed += (_, _) => Cleanup();
        _collapseTimer.Tick += (_, _) => { _collapseTimer.Stop(); Collapse(); };
        _diPulseTimer.Tick += (_, _) => { _diPulseTimer.Stop(); if (!_expanded && CurrentModel.PulseOnActivity) AnimatePillWidth(CurrentModel.PillWidth); };
        _pollTimer.Tick += (_, _) => PollFullscreen();
        _mediaTimer.Tick += async (_, _) => { await _media.RefreshAsync(); UpdateLyricsDisplay(); };
        _pomodoroTimer.Tick += (_, _) => PomodoroTick();
        _mixerTimer.Tick += (_, _) => RefreshMixer();
        _pomodoro.Finished += () => Dispatcher.Invoke(() =>
        {
            var msg = _pomodoro.IsBreak ? "Foco terminado — pausa de descanso." : "Pausa terminada — de volta ao foco.";
            NotificationService.ShowToast("Island Share — Pomodoro", msg);
            PomodoroState.Text = msg;
            PomodoroStartButton.Content = "Start";
            UpdatePillSubtitle();
        });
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
        App.Notes.Changed += () => Dispatcher.Invoke(RefreshNotes); // v2
        App.Tasks.Changed += () => Dispatcher.Invoke(RefreshTasks); // v2
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        // v2.0.2: cada passo de inicialização é guardado — um serviço que
        // falha (áudio, brilho, clima, agentes...) não pode matar a ilha.
        // No vídeo do Michael o app abria e "nada acontecia": sem essa guarda,
        // uma exceção aqui desligava tudo em silêncio.
        try { await OnLoadedCoreAsync(); }
        catch (Exception ex)
        {
            App.WriteStartupError(ex);
            PillSubtitle.Text = "Falha ao iniciar um recurso — a ilha continua aberta.";
        }
    }

    /// <summary>Um passo de inicialização que falha é registrado e ignorado.</summary>
    private void SafeInit(Action action, string step)
    {
        try { action(); }
        catch (Exception ex) { App.WriteStartupError(new Exception("init step failed: " + step, ex)); }
    }

    private async Task OnLoadedCoreAsync()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        var source = HwndSource.FromHwnd(hwnd);
        source?.AddHook(WndProc);
        if (_isPrimary)
        {
            // Atalhos globais só na janela principal (as demais brigariam pelo mesmo).
            _hotkeysRegistered = RegisterHotKey(hwnd, HOTKEY_MIC, MOD_CONTROL | MOD_ALT, 0x4D); // Ctrl+Alt+M
            for (var i = 0; i < TabHotkeyTargets.Length; i++)
            {
                if (!RegisterHotKey(hwnd, HOTKEY_TAB_BASE + i + 1, MOD_CONTROL | MOD_SHIFT, (uint)(0x31 + i)))
                    _hotkeysRegistered = false; // Ctrl+Shift+1..6
            }
            if (!_hotkeysRegistered)
                HotkeyStatus.Text = "Alguns atalhos globais não puderam ser registrados (outro app já usa). A ilha continua funcionando sem eles.";
            AddClipboardFormatListener(hwnd);
        }
        ApplyTheme();
        LoadSettingsIntoUi();
        BuildFixedColorButtons();
        ApplyModel();
        CenterTop();
        SafeInit(() => _perf.Initialize(), "perf");
        SafeInit(() => _fps.Start(), "fps");
        _ = _media.InitializeAsync();
        _ = TryEnableNotificationMirroringAsync();
        SafeInit(RefreshDevices, "devices");
        SafeInit(RefreshShelf, "shelf");
        SafeInit(RefreshClipboard, "clipboard");
        SafeInit(RefreshReminders, "reminders");
        SafeInit(RefreshNotes, "notes");
        SafeInit(RefreshTasks, "tasks");
        SafeInit(RefreshAgents, "agents");
        SafeInit(UpdatePomodoroUi, "pomodoro");
        _ = RefreshWeatherAsync();
        _pollTimer.Start();
        _mediaTimer.Start();
        _pomodoroTimer.Start();
        _mixerTimer.Start();
        SafeInit(RefreshMixer, "mixer");
        SafeInit(UpdateVolumeSlider, "volume");
        SafeInit(() =>
        {
            var brightness = QuickControlsService.GetBrightness();
            if (brightness is not null) { _suppressVolumeSlider = true; BrightnessSlider.Value = brightness.Value; _suppressVolumeSlider = false; }
        }, "brightness");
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
        else if (msg == WM_HOTKEY)
        {
            var id = wParam.ToInt32() - HOTKEY_TAB_BASE; // 1..6
            if (id >= 1 && id <= TabHotkeyTargets.Length)
            {
                Expand();
                MainTabs.SelectedIndex = TabHotkeyTargets[id - 1];
                handled = true;
            }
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
        if (_isPrimary)
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            UnregisterHotKey(hwnd, HOTKEY_MIC);
            for (var i = 1; i <= TabHotkeyTargets.Length; i++)
                UnregisterHotKey(hwnd, HOTKEY_TAB_BASE + i);
            RemoveClipboardFormatListener(hwnd);
        }
        _pomodoroTimer.Stop();
        _mixerTimer.Stop();
        _perf.Dispose();
        _fps.Dispose();
        _calls.Dispose();
        _gameStrip?.Close();
    }

    // ---------- Ilha: expandir / recolher ----------

    private void CenterTop()
    {
        // Coordenadas do monitor desta janela (WPF usa unidades independentes
        // de DPI; a escala vem da relação do monitor principal).
        var scale = DpiScale();
        var bounds = _screen.Bounds;
        (Left, Top) = IslandGeometry.ComputeLeftTop(
            bounds.Left, bounds.Top, bounds.Width, Width, App.Settings.NotchDocked, scale);
    }

    /// <summary>Escala DPI; numa sessão sem monitor real o valor pode ser
    /// Infinito/NaN — nesse caso usa 1.0 em vez de jogar a ilha para fora da tela.</summary>
    private static double DpiScale()
    {
        var scale = System.Windows.Forms.Screen.PrimaryScreen is { } primary && primary.Bounds.Width > 0
            ? SystemParameters.PrimaryScreenWidth / primary.Bounds.Width
            : 1.0;
        return double.IsFinite(scale) && scale > 0 ? scale : 1.0;
    }

    // ---------- Modelo da ilha (v2.0.2) ----------

    private IslandModel CurrentModel => IslandModels.Get(App.Settings.IslandModel);

    /// <summary>
    /// Aplica o modelo escolhido: tamanho da pílula, raio, layout compacto
    /// (clássico ou Dynamic Island) e fundo. As funções são as mesmas.
    /// </summary>
    private void ApplyModel()
    {
        var model = CurrentModel;
        Width = model.PillWidth;
        if (!_expanded) Height = model.PillHeight;
        var di = model.CompactLayout == "di-split";
        ClassicPill.Visibility = di ? Visibility.Collapsed : Visibility.Visible;
        DiPill.Visibility = di ? Visibility.Visible : Visibility.Collapsed;
        IslandBorder.Padding = di ? new Thickness(8, 2, 8, 2) : new Thickness(10, 6, 10, 6);
        PillGrid.Height = model.PillHeight - (di ? 4 : 12);
        try { Resources["IslandCornerRadius"] = new CornerRadius(model.CornerRadius); } catch { }
        if (di)
        {
            try { IslandBorder.Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0, 0, 0)); } catch { }
        }
        else ApplyTheme(); // volta o fundo da skin escolhida
        UpdateDiPill();
        CenterTop();
    }

    private void ModelBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingUi) return;
        if (ModelBox.SelectedItem is not ComboBoxItem item) return;
        App.Settings.IslandModel = item.Tag as string ?? "notchnook";
        App.Settings.Save();
        ApplyModel();
        ThemeStatus.Text = "Modelo aplicado: " + CurrentModel.Name + " — " + CurrentModel.Description;
    }

    private System.Windows.Media.Animation.IEasingFunction EasingForModel() => CurrentModel.Easing switch
    {
        "spring" => new ElasticEase { EasingMode = EasingMode.EaseOut, Oscillations = 1, Springiness = 4 },
        "smooth" => new CubicEase { EasingMode = EasingMode.EaseOut },
        _ => new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.4 },
    };

    /// <summary>Anima a largura mantendo a ilha centrada no monitor.</summary>
    private void AnimatePillWidth(double to)
    {
        var dur = TimeSpan.FromMilliseconds(CurrentModel.ExpandMs);
        var easing = EasingForModel();
        BeginAnimation(WidthProperty, new DoubleAnimation(Width, to, dur) { EasingFunction = easing });
        var (left, _) = IslandGeometry.ComputeLeftTop(_screen.Bounds.Left, _screen.Bounds.Top, _screen.Bounds.Width, to, App.Settings.NotchDocked,
            DpiScale());
        BeginAnimation(LeftProperty, new DoubleAnimation(Left, left, dur) { EasingFunction = easing });
    }

    /// <summary>Dynamic Island: quando uma Live Activity começa, a pílula
    /// cresce sozinha para mostrá-la e volta sozinha depois de 3 s.</summary>
    private void MaybeDiPulse()
    {
        if (!CurrentModel.PulseOnActivity || _expanded) return;
        AnimatePillWidth(460);
        _diPulseTimer.Stop();
        _diPulseTimer.Start();
    }

    private LiveActivityPill.Kind CurrentDiKind(out string title, out string detail, out double progress)
    {
        title = ""; detail = ""; progress = double.NaN;
        if (_showingTransfer)
        {
            title = Path.GetFileName(_transferFileName); detail = "Recebendo";
            progress = _transferProgress; return LiveActivityPill.Kind.Transfer;
        }
        if (_calls.InCall) { title = "Em chamada"; detail = "Ctrl+Alt+M silencia"; return LiveActivityPill.Kind.Call; }
        if (_pomodoro.Running)
        {
            title = _pomodoro.IsBreak ? "Pausa" : "Foco";
            detail = LiveActivityPill.TimerText(_pomodoro.Remaining); return LiveActivityPill.Kind.Timer;
        }
        if (_media.IsPlaying) { title = _media.Title; detail = _media.Artist; return LiveActivityPill.Kind.Music; }
        if (_lastAgentNote is not null && DateTimeOffset.Now - _lastAgentNoteAt < TimeSpan.FromMinutes(30))
        { title = _lastAgentNote; return LiveActivityPill.Kind.AgentDone; }
        return LiveActivityPill.Kind.None;
    }

    private void UpdateDiPill()
    {
        var kind = CurrentDiKind(out var title, out var detail, out var progress);
        var (leading, trailing) = LiveActivityPill.For(kind, title, detail, progress);
        DiLeading.Text = leading;
        DiTrailing.Text = trailing;
        if (kind != _lastDiKind)
        {
            if (kind != LiveActivityPill.Kind.None) MaybeDiPulse();
            _lastDiKind = kind;
        }
    }

    private void Expand()
    {
        if (_expanded || _isFullscreen) return;
        _expanded = true;
        _collapseTimer.Stop();
        MainTabs.Visibility = Visibility.Visible;
        if (CurrentModel.CompactLayout == "di-split") AnimatePillWidth(440);
        AnimateHeight(CurrentModel.PillHeight, 480);
    }

    private void Collapse()
    {
        if (!_expanded) return;
        _expanded = false;
        MainTabs.Visibility = Visibility.Collapsed;
        if (CurrentModel.CompactLayout == "di-split") AnimatePillWidth(CurrentModel.PillWidth);
        AnimateHeight(Height, _isFullscreen ? 8 : CurrentModel.PillHeight);
    }

    private void AnimateHeight(double from, double to)
    {
        var anim = new DoubleAnimation(from, to, TimeSpan.FromMilliseconds(CurrentModel.ExpandMs))
        {
            EasingFunction = EasingForModel(),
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
        MainTabs.SelectedIndex = 10; // Controles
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
            if (!_expanded) Height = CurrentModel.PillHeight;
            _gameStrip?.Hide();
        }
        if (_gameStrip?.IsVisible == true) UpdateGameStrip();
    }

    private void ShowGameStrip()
    {
        _gameStrip ??= new GameStripWindow();
        // v2.0.1: a faixa não tinha Left — o Windows a colocava onde queria.
        // Centraliza no topo do monitor principal, como a ilha.
        _gameStrip.Left = (SystemParameters.PrimaryScreenWidth - _gameStrip.Width) / 2;
        _gameStrip.Top = 6;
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
        if (!_expanded) PillTitle.Text = _media.IsPlaying ? $"▶ {_media.Title}" : "Island Share v2.0.2";
        _ = FetchLyricsAsync();
        UpdatePillSubtitle();
    }

    /// <summary>Live Activities na pílula: só o que está acontecendo de verdade —
    /// transferência, chamada, Pomodoro, música ou agente que terminou há pouco.</summary>
    private void UpdatePillSubtitle()
    {
        UpdateDiPill(); // Dynamic Island: Live Activity dos dois lados
        if (_showingTransfer) return; // a transferência manda no subtítulo
        if (_calls.InCall)
        {
            PillSubtitle.Text = "Em chamada — Ctrl+Alt+M silencia o mic";
            return;
        }
        if (_pomodoro.Running)
        {
            PillSubtitle.Text = $"🍅 Pomodoro {(_pomodoro.IsBreak ? "pausa" : "foco")} — {_pomodoro.Remaining:mm\\:ss} restantes";
            return;
        }
        if (_media.IsPlaying)
        {
            PillSubtitle.Text = $"▶ {_media.Title} — {_media.Artist}";
            return;
        }
        if (_lastAgentNote is not null && DateTimeOffset.Now - _lastAgentNoteAt < TimeSpan.FromMinutes(30))
        {
            PillSubtitle.Text = _lastAgentNote;
            return;
        }
        PillSubtitle.Text = "Acer Nitro · pronto para receber";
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
            MainTabs.SelectedIndex = 5; // Prateleira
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
        _showingTransfer = progress < 1;
        _transferFileName = fileName;
        _transferProgress = progress;
        TransferBar.Visibility = Visibility.Visible;
        TransferBar.Value = progress;
        PillSubtitle.Text = $"Recebendo {Path.GetFileName(fileName)}… {(int)(progress * 100)}%";
        UpdateDiPill();
        if (!_expanded && Height < CurrentModel.PillHeight) Height = CurrentModel.PillHeight;
        if (progress >= 1)
        {
            TransferBar.Visibility = Visibility.Collapsed;
            UpdatePillSubtitle();
        }
    }

    public void ShowReceived(TransferCompletedEventArgs args)
    {
        _showingTransfer = false;
        PillSubtitle.Text = $"Recebido ✓ {args.Files.Count} arquivo(s) de {args.Sender.Alias}";
        TransferBar.Visibility = Visibility.Collapsed;
        Expand();
        MainTabs.SelectedIndex = 7; // Dispositivos
    }

    // ---------- Controles / configurações ----------

    private void LoadSettingsIntoUi()
    {
        _loadingUi = true;
        var s = App.Settings;
        ModelBox.SelectedIndex = s.IslandModel switch { "dynamic-island" => 1, "ios" => 2, _ => 0 };
        ThemeBox.SelectedIndex = s.ThemeSkin switch { "glass" => 1, "acrylic" => 2, "notch" => 3, "neon" => 4, _ => 0 };
        AutoWallpaperBox.IsChecked = s.AutoWallpaperColor;
        AllMonitorsBox.IsChecked = s.ShowOnAllMonitors;
        StartWithWindowsBox.IsChecked = StartupService.IsEnabled();
        WeatherLatBox.Text = s.WeatherLatitude.ToString(CultureInfo.InvariantCulture);
        WeatherLonBox.Text = s.WeatherLongitude.ToString(CultureInfo.InvariantCulture);
        WeatherCity.Text = s.WeatherCity;
        NotchDockedBox.IsChecked = s.NotchDocked;
        HideFullscreenBox.IsChecked = s.HideOnFullscreen;
        GameStripBox.IsChecked = s.ShowGameStrip;
        DeviceNameBox.Text = s.DeviceName;
        ReceiveFolderBox.Text = s.ReceiveFolder;
        AutoAcceptBox.IsChecked = s.AutoAcceptTrustedOnly;
        AutoOpenBox.IsChecked = s.AutoOpenReceiveFolder;
        _loadingUi = false;
    }

    /// <summary>Aplica a skin + destaque atuais (ThemeService) e o blur acrílico
    /// quando a skin é Liquid Glass ou Acrílico.</summary>
    private void ApplyTheme()
    {
        ThemeService.Apply(App.Settings);
        var hwnd = new WindowInteropHelper(this).Handle;
        if (App.Settings.ThemeSkin is "glass" or "acrylic")
            AcrylicHelper.EnableAcrylic(hwnd);
    }

    private void ApplyTheme(string theme)
    {
        // Compat: o nome antigo do tema vira skin (dark|glass|acrylic).
        App.Settings.ThemeSkin = theme is "glass" or "acrylic" or "notch" or "neon" ? theme : "dark";
        ApplyTheme();
    }

    private void ThemeBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ThemeBox.SelectedItem is not ComboBoxItem item) return;
        var skin = item.Tag as string ?? "dark";
        App.Settings.ThemeSkin = skin;
        App.Settings.Theme = skin is "dark" or "glass" or "acrylic" ? skin : "dark";
        App.Settings.Save();
        ApplyTheme();
    }

    private void ThemeSetting_Changed(object sender, RoutedEventArgs e)
    {
        if (_loadingUi) return;
        App.Settings.AutoWallpaperColor = AutoWallpaperBox.IsChecked == true;
        App.Settings.Save();
        ApplyTheme();
        ThemeStatus.Text = App.Settings.AutoWallpaperColor
            ? "Cor automática do wallpaper ligada."
            : "Cor automática desligada — escolha uma cor fixa abaixo.";
    }

    private void BuildFixedColorButtons()
    {
        FixedColorsPanel.Children.Clear();
        foreach (var hex in ThemeService.FixedPalette)
        {
            var brush = new SolidColorBrush((System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(hex)!);
            var btn = new System.Windows.Controls.Button
            {
                Width = 28, Height = 28, Margin = new Thickness(2),
                Background = brush, BorderBrush = brush, Tag = hex,
                ToolTip = "Usar esta cor fixa: " + hex,
            };
            btn.Click += (_, _) =>
            {
                App.Settings.FixedAccentColor = hex;
                App.Settings.AutoWallpaperColor = false;
                AutoWallpaperBox.IsChecked = false;
                App.Settings.Save();
                ApplyTheme();
                ThemeStatus.Text = "Cor fixa aplicada: " + hex + " (automático desligado).";
            };
            FixedColorsPanel.Children.Add(btn);
        }
    }

    private void StartWithWindows_Changed(object sender, RoutedEventArgs e)
    {
        if (_loadingUi) return;
        var on = StartWithWindowsBox.IsChecked == true;
        App.Settings.StartWithWindows = on;
        App.Settings.Save();
        if (!StartupService.SetEnabled(on))
            HotkeyStatus.Text = "Não foi possível " + (on ? "ativar" : "desativar") + " o início com o Windows (registro).";
    }

    private void IslandMode_Changed(object sender, RoutedEventArgs e)
    {
        App.Settings.NotchDocked = NotchDockedBox.IsChecked == true;
        App.Settings.HideOnFullscreen = HideFullscreenBox.IsChecked == true;
        App.Settings.ShowGameStrip = GameStripBox.IsChecked == true;
        App.Settings.ShowOnAllMonitors = AllMonitorsBox.IsChecked == true;
        App.Settings.Save();
        CenterTop();
        if (!_loadingUi && AllMonitorsBox.IsChecked == true)
            HotkeyStatus.Text = "Mostrar em todos os monitores: vale a partir da próxima abertura do app.";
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

    // ============================== v2 ==============================

    // ---------- Notas ----------

    private void RefreshNotes()
    {
        NotesList.Items.Clear();
        foreach (var n in App.Notes.Items)
            NotesList.Items.Add($"{n.Title} — {n.Updated:dd/MM HH:mm}");
    }

    private void SaveNote_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(NoteTitleBox.Text) && string.IsNullOrWhiteSpace(NoteBodyBox.Text)) return;
        var note = App.Notes.AddOrUpdate(_selectedNoteId,
            string.IsNullOrWhiteSpace(NoteTitleBox.Text) ? "Sem título" : NoteTitleBox.Text,
            NoteBodyBox.Text);
        _selectedNoteId = note.Id;
        RefreshNotes();
    }

    private void NewNote_Click(object sender, RoutedEventArgs e)
    {
        _selectedNoteId = null;
        NoteTitleBox.Text = "";
        NoteBodyBox.Text = "";
        NotesList.SelectedIndex = -1;
    }

    private void DeleteNote_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedNoteId is null) return;
        App.Notes.Remove(_selectedNoteId.Value);
        NewNote_Click(sender, e);
        RefreshNotes();
    }

    private void NotesList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (NotesList.SelectedIndex < 0) return;
        var note = App.Notes.Items[NotesList.SelectedIndex];
        _selectedNoteId = note.Id;
        NoteTitleBox.Text = note.Title;
        NoteBodyBox.Text = note.Body;
    }

    // ---------- Tarefas ----------

    private void RefreshTasks()
    {
        TasksPanel.Children.Clear();
        foreach (var t in App.Tasks.Items)
        {
            var row = new StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 2) };
            var check = new System.Windows.Controls.CheckBox { IsChecked = t.Done, Tag = t.Id, VerticalAlignment = VerticalAlignment.Center };
            check.Checked += (s, _) => App.Tasks.Toggle((Guid)((System.Windows.Controls.CheckBox)s).Tag);
            check.Unchecked += (s, _) => App.Tasks.Toggle((Guid)((System.Windows.Controls.CheckBox)s).Tag);
            var label = new TextBlock
            {
                Text = t.Text, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0),
                TextDecorations = t.Done ? TextDecorations.Strikethrough : null,
                Foreground = (System.Windows.Media.Brush)FindResource("IslandForeground"),
            };
            var del = new System.Windows.Controls.Button { Content = "✕", Width = 26, Margin = new Thickness(8, 0, 0, 0), Tag = t.Id };
            del.Click += (s, _) => { App.Tasks.Remove((Guid)((System.Windows.Controls.Button)s).Tag); RefreshTasks(); };
            row.Children.Add(check);
            row.Children.Add(label);
            row.Children.Add(del);
            TasksPanel.Children.Add(row);
        }
    }

    private void AddTask_Click(object sender, RoutedEventArgs e)
    {
        if (App.Tasks.Add(TaskTextBox.Text) is null) return;
        TaskTextBox.Text = "";
        RefreshTasks();
    }

    // ---------- Pomodoro ----------

    private void PomodoroTick()
    {
        if (!_pomodoro.Running) return;
        _pomodoro.Tick();
        UpdatePomodoroUi();
        UpdatePillSubtitle();
    }

    private void UpdatePomodoroUi()
    {
        PomodoroTime.Text = _pomodoro.Remaining.ToString(@"mm\:ss");
        PomodoroState.Text = (_pomodoro.IsBreak ? "Pausa" : "Foco") + " — " + _pomodoro.ModeLabel;
        PomodoroStartButton.Content = _pomodoro.Running ? "Pausa" : "Start";
    }

    private void PomodoroStart_Click(object sender, RoutedEventArgs e)
    {
        if (_pomodoro.Running) _pomodoro.Pause(); else _pomodoro.Start();
        UpdatePomodoroUi();
        UpdatePillSubtitle();
    }

    private void PomodoroReset_Click(object sender, RoutedEventArgs e)
    {
        _pomodoro.Reset();
        UpdatePomodoroUi();
        UpdatePillSubtitle();
    }

    private void PomodoroMode_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (PomodoroModeBox.SelectedItem is not ComboBoxItem item) return;
        _pomodoro.SetMode(item.Tag as string ?? "25/5");
        UpdatePomodoroUi();
    }

    // ---------- Clima (Open-Meteo, sem chave) ----------

    private async void RefreshWeather_Click(object sender, RoutedEventArgs e) => await RefreshWeatherAsync();

    private async Task RefreshWeatherAsync()
    {
        var lat = App.Settings.WeatherLatitude;
        var lon = App.Settings.WeatherLongitude;
        if (double.TryParse(WeatherLatBox.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var la)) lat = la;
        if (double.TryParse(WeatherLonBox.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var lo)) lon = lo;
        App.Settings.WeatherLatitude = lat;
        App.Settings.WeatherLongitude = lon;
        App.Settings.Save();
        try
        {
            var url = "https://api.open-meteo.com/v1/forecast?latitude="
                + lat.ToString(CultureInfo.InvariantCulture) + "&longitude="
                + lon.ToString(CultureInfo.InvariantCulture)
                + "&current=temperature_2m,relative_humidity_2m,weather_code,wind_speed_10m";
            var json = await _http.GetStringAsync(url);
            var w = WeatherParser.ParseOpenMeteoJson(json);
            if (w is null) { WeatherCondition.Text = "sem conexão"; return; }
            WeatherTemp.Text = $"{w.TemperatureC:F1}°C";
            WeatherCondition.Text = w.Condition;
            WeatherDetails.Text = double.IsNaN(w.Humidity)
                ? $"Vento {w.WindKmh:F0} km/h"
                : $"Umidade {w.Humidity:F0}% · Vento {w.WindKmh:F0} km/h";
        }
        catch
        {
            // Sem internet: honesto, sem inventar dado.
            WeatherCondition.Text = "sem conexão";
            WeatherDetails.Text = "Verifique a internet e toque em Atualizar.";
        }
    }

    // ---------- Agentes (leitura LOCAL de JSONL; nunca credenciais, nunca nuvem) ----------

    private static string ClaudeHome =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude", "projects");
    private static string CodexHome =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".codex", "sessions");

    private void RefreshAgents_Click(object sender, RoutedEventArgs e) => RefreshAgents();

    private void RefreshAgents()
    {
        AgentsList.Items.Clear();
        var found = false;
        var now = DateTimeOffset.Now;
        foreach (var (agent, home) in new[] { ("Claude Code", ClaudeHome), ("Codex", CodexHome) })
        {
            if (!Directory.Exists(home)) continue;
            IEnumerable<string> files;
            try { files = Directory.EnumerateFiles(home, "*.jsonl", SearchOption.AllDirectories); }
            catch { continue; }
            foreach (var file in files
                .Select(f => new FileInfo(f))
                .OrderByDescending(f => f.LastWriteTimeUtc)
                .Take(3)
                .Select(f => f.FullName))
            {
                found = true;
                try
                {
                    var text = ReadTail(file, 256 * 1024);
                    var session = AgentSessionParser.ParseJsonl(agent, file, text, now,
                        new FileInfo(file).LastWriteTimeUtc);
                    if (session is null) continue;
                    var last = session.LastMessage.Replace('\n', ' ');
                    if (last.Length > 90) last = last[..90] + "…";
                    AgentsList.Items.Add(
                        $"{agent} · {session.LastActivity:dd/MM HH:mm} · {(session.IsActive ? "ativo" : "recente")} — {last}");
                    if (!session.IsActive
                        && now - session.LastActivity < TimeSpan.FromMinutes(30)
                        && (_lastAgentNote is null || session.LastActivity > _lastAgentNoteAt))
                    {
                        _lastAgentNote = $"Agente {agent} terminou às {session.LastActivity:HH:mm}";
                        _lastAgentNoteAt = session.LastActivity;
                    }
                }
                catch { /* sessão ilegível: pula */ }
            }
        }
        if (!found || AgentsList.Items.Count == 0)
            AgentsList.Items.Add("nenhum agente encontrado");
        UpdatePillSubtitle();
    }

    private static string ReadTail(string path, int maxBytes)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        if (fs.Length <= maxBytes)
        {
            using var sr = new StreamReader(fs);
            return sr.ReadToEnd();
        }
        fs.Seek(-maxBytes, SeekOrigin.End);
        using var tail = new StreamReader(fs);
        var text = tail.ReadToEnd();
        var firstNewline = text.IndexOf('\n');
        return firstNewline >= 0 ? text[(firstNewline + 1)..] : text;
    }

    private void OpenClaudeFolder_Click(object sender, RoutedEventArgs e) => OpenFolder(ClaudeHome);
    private void OpenCodexFolder_Click(object sender, RoutedEventArgs e) => OpenFolder(CodexHome);

    private void OpenFolder(string path)
    {
        try
        {
            if (!Directory.Exists(path))
            {
                AgentsList.Items.Clear();
                AgentsList.Items.Add("nenhum agente encontrado");
                return;
            }
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = path, UseShellExecute = true,
            });
        }
        catch { }
    }

    // ---------- Letra (LRCLIB, sem chave, em background) ----------

    private async Task FetchLyricsAsync()
    {
        var artist = _media.Artist ?? "";
        var title = _media.Title ?? "";
        if (string.IsNullOrWhiteSpace(title) || title == "Nada tocando") return;
        var key = artist + "\n" + title;
        if (key == _lyricsFor) return;
        _lyricsFor = key;
        if (_lyricsCache.TryGetValue(key, out var cached))
        {
            _lyricsLines = cached.Synced;
            UpdateLyricsDisplay();
            return;
        }
        try
        {
            var url = "https://lrclib.net/api/get?artist_name=" + Uri.EscapeDataString(artist)
                + "&track_name=" + Uri.EscapeDataString(title);
            var json = await _http.GetStringAsync(url);
            var parsed = LrcLyrics.ParseLrclibJson(json);
            _lyricsCache[key] = parsed;
            if (_lyricsFor != key) return; // outra música começou no meio
            _lyricsLines = parsed.Synced;
            UpdateLyricsDisplay();
        }
        catch
        {
            _lyricsLines = Array.Empty<LrcLyrics.LyricLine>();
            if (_lyricsFor == key) LyricsText.Text = "letra não encontrada.";
        }
    }

    private void UpdateLyricsDisplay()
    {
        if (_lyricsLines.Count == 0)
        {
            if (_lyricsCache.TryGetValue(_lyricsFor, out var cached) && !string.IsNullOrWhiteSpace(cached.Plain))
                LyricsText.Text = cached.Plain;
            else if (!string.IsNullOrWhiteSpace(_media.Title) && _media.Title != "Nada tocando")
                LyricsText.Text = "letra não encontrada.";
            return;
        }
        var current = LrcLyrics.LineAt(_lyricsLines, _media.Position);
        LyricsText.Text = string.Join("\n", _lyricsLines.Select(l =>
            l == current ? "▶ " + l.Text : l.Text));
    }

    // ---------- Mixer por app ----------

    private void RefreshMixer()
    {
        IReadOnlyList<CoreAudio.AudioSessionInfo> sessions;
        try { sessions = CoreAudio.GetAudioSessions(); }
        catch { sessions = Array.Empty<CoreAudio.AudioSessionInfo>(); }
        if (sessions.Count == 0)
        {
            MixerStatus.Text = "nenhum app tocando";
            if (_mixerSignature != "")
            {
                MixerPanel.Children.Clear();
                _mixerSignature = "";
            }
            return;
        }
        MixerStatus.Text = $"{sessions.Count} app(s) com áudio";
        var signature = string.Join("|", sessions.Select(s => s.InstanceId));
        if (signature == _mixerSignature) return; // mesmas sessões: não reconstrói
        _mixerSignature = signature;
        MixerPanel.Children.Clear();
        foreach (var s in sessions)
        {
            var row = new Grid { Margin = new Thickness(0, 2, 0, 2) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(120) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(34) });
            var name = new TextBlock
            {
                Text = s.Name, VerticalAlignment = VerticalAlignment.Center,
                Foreground = (System.Windows.Media.Brush)FindResource("IslandForeground"),
                TextTrimming = TextTrimming.CharacterEllipsis,
            };
            var slider = new Slider
            {
                Minimum = 0, Maximum = 100, Value = s.Volume * 100,
                VerticalAlignment = VerticalAlignment.Center, Tag = s.InstanceId,
            };
            slider.ValueChanged += (s, e) =>
            {
                if (((Slider)s).Tag is string id)
                    CoreAudio.SetSessionVolume(id, (float)(e.NewValue / 100));
            };
            var peak = new TextBlock
            {
                Text = PeakBars(s.Peak), VerticalAlignment = VerticalAlignment.Center,
                Foreground = (System.Windows.Media.Brush)FindResource("IslandAccentGreen"),
                FontFamily = new System.Windows.Media.FontFamily("Consolas"),
            };
            Grid.SetColumn(name, 0);
            Grid.SetColumn(slider, 1);
            Grid.SetColumn(peak, 2);
            row.Children.Add(name);
            row.Children.Add(slider);
            row.Children.Add(peak);
            MixerPanel.Children.Add(row);
        }
    }

    private static string PeakBars(float peak) => peak switch
    {
        <= 0.01f => "·",
        <= 0.25f => "▁",
        <= 0.5f => "▃",
        <= 0.75f => "▅",
        _ => "█",
    };

    // ---------- Controles rápidos / WhatsApp (honestos) ----------

    private static void OpenSettingsPage(string uri)
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = uri, UseShellExecute = true,
            });
        }
        catch { }
    }

    private void OpenWifiSettings_Click(object sender, RoutedEventArgs e) => OpenSettingsPage("ms-settings:network-wifi");
    private void OpenBluetoothSettings_Click(object sender, RoutedEventArgs e) => OpenSettingsPage("ms-settings:bluetooth");
    private void OpenAirplaneSettings_Click(object sender, RoutedEventArgs e) => OpenSettingsPage("ms-settings:network-airplanemode");
    private void OpenBatterySettings_Click(object sender, RoutedEventArgs e) => OpenSettingsPage("ms-settings:batterysaver");

    private void OpenWhatsAppWeb_Click(object sender, RoutedEventArgs e)
    {
        // Só abre o WhatsApp Web no navegador. Sem cliente não oficial, sem ler mensagens.
        OpenSettingsPage("https://web.whatsapp.com");
    }
}
