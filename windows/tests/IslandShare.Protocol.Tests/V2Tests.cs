using IslandShare.Protocol;
using Xunit;

namespace IslandShare.Protocol.Tests;

/// <summary>Testes v2 — só lógica pura, sem rede, sem Windows real, sem credencial.</summary>
public sealed class ThemeCoreTests
{
    [Fact]
    public void Skins_HasFive_WithDistinctIds()
    {
        Assert.Equal(5, ThemeCore.Skins.Count);
        Assert.Equal(5, ThemeCore.Skins.Select(s => s.Id).Distinct().Count());
        Assert.Contains(ThemeCore.Skins, s => s.Id == "neon");
        Assert.Contains(ThemeCore.Skins, s => s.Id == "notch");
    }

    [Fact]
    public void GetSkin_Unknown_FallsBackToDark()
    {
        Assert.Equal("dark", ThemeCore.GetSkin("inexistente").Id);
        Assert.Equal("glass", ThemeCore.GetSkin("glass").Id);
    }

    [Fact]
    public void DominantColor_MostlyRedPixels_ReturnsReddish()
    {
        var pixels = new List<Rgb>();
        for (var i = 0; i < 100; i++) pixels.Add(new Rgb(200, 30, 30));
        for (var i = 0; i < 10; i++) pixels.Add(new Rgb(30, 30, 200));
        var dominant = ThemeCore.DominantColor(pixels);
        Assert.True(dominant.R > 150, $"R={dominant.R}");
        Assert.True(dominant.R > dominant.B, "vermelho deve dominar sobre azul");
    }

    [Fact]
    public void DominantColor_Empty_ReturnsDefaultBlue()
    {
        Assert.Equal(new Rgb(0x0A, 0x84, 0xFF), ThemeCore.DominantColor(Array.Empty<Rgb>()));
    }

    [Fact]
    public void PaletteFromAccent_KeepsAccent_AndDarkensBackground()
    {
        var (accent, background, _, _) = ThemeCore.PaletteFromAccent(new Rgb(0x0A, 0x84, 0xFF));
        Assert.Equal("#FF0A84FF", accent);
        Assert.StartsWith("#CC", background); // fundo semi-transparente escuro
    }

    [Fact]
    public void ParseHex_RoundTrips()
    {
        var c = ThemeCore.ParseHex("#FF0A84FF"); // com alfa
        Assert.Equal(new Rgb(0x0A, 0x84, 0xFF), c);
        Assert.Equal("#0A84FF", c.ToHex());
        Assert.Equal(new Rgb(0x00, 0xFF, 0x9D), ThemeCore.ParseHex("#00FF9D"));
    }
}

public sealed class LrcLyricsTests
{
    private const string SampleJson = """
        {"id": 123, "trackName": "Teste", "artistName": "Artista",
         "plainLyrics": "Hello\nWorld",
         "syncedLyrics": "[00:01.00] Hello\n[00:05.50] World\n[00:10.00] Fim"}
        """;

    [Fact]
    public void ParseLrclibJson_ParsesSyncedLines_InOrder()
    {
        var (synced, plain) = LrcLyrics.ParseLrclibJson(SampleJson);
        Assert.Equal(3, synced.Count);
        Assert.Equal("Hello", synced[0].Text);
        Assert.Equal(TimeSpan.FromSeconds(1), synced[0].At);
        Assert.Equal(TimeSpan.FromSeconds(5.5), synced[1].At);
        Assert.Contains("Hello", plain);
    }

    [Fact]
    public void ParseLrclibJson_NoSynced_ReturnsEmptySynced()
    {
        var (synced, plain) = LrcLyrics.ParseLrclibJson("""{"plainLyrics": "só texto"}""");
        Assert.Empty(synced);
        Assert.Equal("só texto", plain);
    }

    [Fact]
    public void LineAt_ReturnsLastLineAtOrBeforePosition()
    {
        var lines = LrcLyrics.ParseSynced("[00:01.00] Um\n[00:05.00] Dois\n[00:09.00] Três");
        Assert.Null(LrcLyrics.LineAt(lines, TimeSpan.FromMilliseconds(500)));
        Assert.Equal("Um", LrcLyrics.LineAt(lines, TimeSpan.FromSeconds(3))?.Text);
        Assert.Equal("Dois", LrcLyrics.LineAt(lines, TimeSpan.FromSeconds(8))?.Text);
        Assert.Equal("Três", LrcLyrics.LineAt(lines, TimeSpan.FromSeconds(20))?.Text);
    }
}

public sealed class WeatherParserTests
{
    private const string SampleJson = """
        {"latitude": 42.707, "longitude": -71.163,
         "current": {"temperature_2m": -2.5, "relative_humidity_2m": 68,
                     "weather_code": 3, "wind_speed_10m": 14.2}}
        """;

    [Fact]
    public void ParseOpenMeteoJson_ParsesCurrent()
    {
        var w = WeatherParser.ParseOpenMeteoJson(SampleJson);
        Assert.NotNull(w);
        Assert.Equal(-2.5, w!.TemperatureC);
        Assert.Equal(68, w.Humidity);
        Assert.Equal(14.2, w.WindKmh);
        Assert.Equal(3, w.Code);
        Assert.Equal("Nublado", w.Condition);
    }

    [Fact]
    public void ParseOpenMeteoJson_NoCurrent_ReturnsNull()
    {
        Assert.Null(WeatherParser.ParseOpenMeteoJson("""{"latitude": 1}"""));
    }

    [Theory]
    [InlineData(0, "Céu limpo")]
    [InlineData(61, "Chuva")]
    [InlineData(95, "Tempestade")]
    [InlineData(999, "Condição desconhecida")]
    public void ConditionForCode_MapsWmoCodes(int code, string expected)
    {
        Assert.Equal(expected, WeatherParser.ConditionForCode(code));
    }
}

public sealed class AgentSessionParserTests
{
    private const string ClaudeJsonl = """
        {"type":"user","timestamp":"2026-12-07T14:00:00Z","sessionId":"abc","message":{"role":"user","content":[{"type":"text","text":"oi, faz o build"}]}}
        {"type":"assistant","timestamp":"2026-12-07T14:02:00Z","sessionId":"abc","message":{"role":"assistant","content":[{"type":"text","text":"Build pronto."}]}}
        """;

    private const string CodexJsonl = """
        {"timestamp":"2026-12-07T13:00:00Z","payload":{"type":"response","text":"analisando o repo"}}
        """;

    [Fact]
    public void ParseJsonl_Claude_ExtractsLastMessageAndTime()
    {
        var now = new DateTimeOffset(2026, 12, 7, 14, 5, 0, TimeSpan.Zero);
        var s = AgentSessionParser.ParseJsonl("Claude Code", @"C:\proj\abc.jsonl", ClaudeJsonl,
            now, now);
        Assert.NotNull(s);
        Assert.Equal("Build pronto.", s!.LastMessage);
        Assert.Equal("abc", s.Id);
        Assert.True(s.IsActive); // última atividade há 3 min
        Assert.Equal("Claude Code", s.Agent);
    }

    [Fact]
    public void ParseJsonl_Codex_ExtractsPayloadText()
    {
        var now = new DateTimeOffset(2026, 12, 7, 14, 5, 0, TimeSpan.Zero);
        var s = AgentSessionParser.ParseJsonl("Codex", @"C:\proj\x.jsonl", CodexJsonl, now, now);
        Assert.NotNull(s);
        Assert.Equal("analisando o repo", s!.LastMessage);
        Assert.False(s.IsActive); // última atividade há 65 min
    }

    [Fact]
    public void ParseJsonl_Empty_ReturnsNull()
    {
        var now = DateTimeOffset.UtcNow;
        Assert.Null(AgentSessionParser.ParseJsonl("Claude Code", "p", "", now, now));
        Assert.Null(AgentSessionParser.ParseJsonl("Claude Code", "p", "não é json\n", now, now));
    }
}

public sealed class NotesTasksPomodoroTests
{
    [Fact]
    public void Notes_AddUpdateRemove_Persists()
    {
        var dir = Path.Combine(Path.GetTempPath(), "islandshare-test-" + Guid.NewGuid().ToString("N"));
        var path = Path.Combine(dir, "notes.json");
        var svc = new NotesService();
        svc.Load(path);
        var n = svc.AddOrUpdate(null, "Lista", "leite");
        Assert.Single(svc.Items);
        svc.AddOrUpdate(n.Id, "Lista", "leite e pão");
        Assert.Equal("leite e pão", svc.Items[0].Body);
        var reloaded = new NotesService();
        reloaded.Load(path);
        Assert.Equal("leite e pão", reloaded.Items[0].Body);
        svc.Remove(n.Id);
        Assert.Empty(svc.Items);
        Directory.Delete(dir, recursive: true);
    }

    [Fact]
    public void Tasks_AddToggleRemove_Persists()
    {
        var dir = Path.Combine(Path.GetTempPath(), "islandshare-test-" + Guid.NewGuid().ToString("N"));
        var path = Path.Combine(dir, "tasks.json");
        var svc = new TaskService();
        svc.Load(path);
        Assert.Null(svc.Add("   "));
        var t = svc.Add("Comprar pão")!;
        Assert.False(t.Done);
        svc.Toggle(t.Id);
        Assert.True(svc.Items[0].Done);
        var reloaded = new TaskService();
        reloaded.Load(path);
        Assert.True(reloaded.Items[0].Done);
        svc.Remove(t.Id);
        Assert.Empty(svc.Items);
        Directory.Delete(dir, recursive: true);
    }

    [Fact]
    public void Pomodoro_SetMode50_10_ResetsTo50Min()
    {
        var p = new PomodoroTimer();
        p.SetMode("50/10");
        Assert.Equal(TimeSpan.FromMinutes(50), p.Remaining);
        Assert.Equal("50/10", p.ModeLabel);
    }

    [Fact]
    public void Pomodoro_Tick_Finishes_AndSwitchesToBreak()
    {
        var p = new PomodoroTimer();
        p.SetMode("25/5");
        // Acelera: simula 25 min de ticks.
        p.Start();
        var finished = false;
        p.Finished += () => finished = true;
        for (var i = 0; i < 25 * 60; i++) p.Tick();
        Assert.True(finished);
        Assert.True(p.IsBreak);
        Assert.Equal(TimeSpan.FromMinutes(5), p.Remaining);
        Assert.False(p.Running);
    }
}

public sealed class SettingsV2Tests
{
    [Fact]
    public void Defaults_V2Fields()
    {
        var s = new AppSettings();
        Assert.Equal("dark", s.ThemeSkin);
        Assert.True(s.AutoWallpaperColor);
        Assert.Equal("#FF0A84FF", s.FixedAccentColor);
        Assert.True(s.ShowOnAllMonitors);
        Assert.False(s.StartWithWindows); // padrão DESLIGADO na v2
        Assert.Equal(42.707, s.WeatherLatitude);
        Assert.Equal(-71.163, s.WeatherLongitude);
        Assert.Equal("Lawrence, MA", s.WeatherCity);
    }

    [Fact]
    public void SaveAndLoad_RoundTrips_V2Fields()
    {
        var dir = Path.Combine(Path.GetTempPath(), "islandshare-test-" + Guid.NewGuid().ToString("N"));
        var path = Path.Combine(dir, "settings.json");
        var s = new AppSettings
        {
            ThemeSkin = "neon", AutoWallpaperColor = false,
            FixedAccentColor = "#FF00FF9D", ShowOnAllMonitors = false,
            WeatherLatitude = 42.36, WeatherLongitude = -71.05, WeatherCity = "Boston, MA",
        };
        s.Save(path);
        var back = AppSettings.Load(path);
        Assert.Equal("neon", back.ThemeSkin);
        Assert.False(back.AutoWallpaperColor);
        Assert.Equal("#FF00FF9D", back.FixedAccentColor);
        Assert.False(back.ShowOnAllMonitors);
        Assert.Equal("Boston, MA", back.WeatherCity);
        Directory.Delete(dir, recursive: true);
    }
}
