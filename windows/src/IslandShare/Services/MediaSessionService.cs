using System.IO;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Windows.Media.Imaging;
using Windows.Media.Control;

namespace IslandShare.Services;

/// <summary>Tocando agora via SMTC do Windows (Spotify, YouTube no navegador, VLC...).
/// Sem letra (fora do v1 — exige fonte online).</summary>
public sealed class MediaSessionService : IDisposable
{
    private GlobalSystemMediaTransportControlsSessionManager? _manager;
    private GlobalSystemMediaTransportControlsSession? _session;
    public event Action? Changed;

    public string Title { get; private set; } = "Nada tocando";
    public string Artist { get; private set; } = "";
    public BitmapImage? Cover { get; private set; }
    public bool IsPlaying { get; private set; }
    public TimeSpan Position { get; private set; }
    public TimeSpan Duration { get; private set; }

    public async Task InitializeAsync()
    {
        try
        {
            _manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            _manager.SessionsChanged += (_, _) => _ = RefreshAsync();
            _manager.CurrentSessionChanged += (_, _) => _ = RefreshAsync();
            await RefreshAsync();
        }
        catch { /* SMTC indisponível: aba mostra "Nada tocando" */ }
    }

    public async Task RefreshAsync()
    {
        try
        {
            var session = _manager?.GetCurrentSession();
            if (session is null) { SetEmpty(); return; }
            // Anexa os handlers só quando a sessão muda (senão acumulam a cada poll).
            if (!ReferenceEquals(session, _session))
            {
                _session = session;
                session.MediaPropertiesChanged += (_, _) => _ = RefreshAsync();
                session.PlaybackInfoChanged += (_, _) => _ = RefreshAsync();
                session.TimelinePropertiesChanged += (_, _) => _ = RefreshAsync();
            }

            var props = await session.TryGetMediaPropertiesAsync();
            Title = string.IsNullOrWhiteSpace(props.Title) ? "Mídia sem título" : props.Title;
            Artist = props.Artist ?? "";
            var playback = session.GetPlaybackInfo();
            IsPlaying = playback?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
            var timeline = session.GetTimelineProperties();
            Position = timeline.Position;
            Duration = timeline.EndTime - timeline.StartTime;
            Cover = await LoadCoverAsync(props);
        }
        catch { SetEmpty(); }
        Changed?.Invoke();
    }

    private static async Task<BitmapImage?> LoadCoverAsync(GlobalSystemMediaTransportControlsSessionMediaProperties props)
    {
        try
        {
            if (props.Thumbnail is null) return null;
            using var stream = await props.Thumbnail.OpenReadAsync();
            using var net = stream.AsStreamForRead();
            using var ms = new MemoryStream();
            await net.CopyToAsync(ms);
            ms.Position = 0;
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.StreamSource = ms;
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch { return null; }
    }

    private void SetEmpty()
    {
        Title = "Nada tocando"; Artist = ""; Cover = null; IsPlaying = false;
        Position = TimeSpan.Zero; Duration = TimeSpan.Zero;
        Changed?.Invoke();
    }

    public async Task TogglePlayPauseAsync()
    {
        try
        {
            var s = _manager?.GetCurrentSession();
            if (s is not null) await s.TryTogglePlayPauseAsync();
        }
        catch { }
    }
    public async Task NextAsync()
    {
        try
        {
            var s = _manager?.GetCurrentSession();
            if (s is not null) await s.TrySkipNextAsync();
        }
        catch { }
    }
    public async Task PreviousAsync()
    {
        try
        {
            var s = _manager?.GetCurrentSession();
            if (s is not null) await s.TrySkipPreviousAsync();
        }
        catch { }
    }

    public void Dispose() { }
}

/// <summary>Volume: rolagem sobre a ilha ajusta o volume; popup fino ao mudar por tecla.</summary>
public static class VolumeService
{
    public static float? Level => CoreAudio.GetMasterVolume();
    public static void StepUp() => CoreAudio.VolumeStepUp();
    public static void StepDown() => CoreAudio.VolumeStepDown();
    public static void Set(float level) => CoreAudio.SetMasterVolume(level);
}
