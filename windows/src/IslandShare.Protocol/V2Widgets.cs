using System.Globalization;
using System.Text.Json;

namespace IslandShare.Protocol;

/// <summary>Cor RGB simples, sem dependência de WPF/System.Drawing (testável).</summary>
public readonly record struct Rgb(byte R, byte G, byte B)
{
    public string ToHex() => $"#{R:X2}{G:X2}{B:X2}";
}

/// <summary>
/// Núcleo puro dos temas da v2: skins, cor dominante de pixels e paleta a partir
/// de uma cor de destaque. Nada aqui toca em registro, arquivo de imagem ou WPF —
/// a leitura do wallpaper vive em Services/ThemeService.cs (app).
/// </summary>
public static class ThemeCore
{
    public sealed record Skin(
        string Id, string Name,
        string Background, string Foreground, string Muted, string Accent,
        string Card, string Border, double CornerRadius, double Opacity);

    public static readonly IReadOnlyList<Skin> Skins = new[]
    {
        new Skin("dark", "Escuro",
            "#CC1A1A1E", "#FFF5F5F7", "#FF9A9AA0", "#FF0A84FF",
            "#FF2C2C30", "#FF3A3A3E", 28, 0.80),
        new Skin("glass", "Liquid Glass",
            "#991A1A1E", "#FFF5F5F7", "#FFB0B0B8", "#FF5AC8FA",
            "#402C2C30", "#FF4A4A52", 32, 0.60),
        new Skin("acrylic", "Acrílico",
            "#B31A1A1E", "#FFF5F5F7", "#FF9A9AA0", "#FF0A84FF",
            "#FF2C2C30", "#FF3A3A3E", 24, 0.70),
        new Skin("notch", "Notch",
            "#FF000000", "#FFF5F5F7", "#FF8E8E93", "#FFE5E5E5",
            "#FF1C1C1E", "#FF2C2C2E", 16, 1.00),
        new Skin("neon", "Neon",
            "#CC0D0D1A", "#FFF5F5F7", "#FF8A8AA0", "#FF00FF9D",
            "#FF1A1A2E", "#FF00FF9D", 20, 0.85),
    };

    public static Skin GetSkin(string? id) =>
        Skins.FirstOrDefault(s => s.Id == id) ?? Skins[0];

    /// <summary>Cor dominante: histograma em baldes de 4 bits por canal, média do
    /// balde vencedor, com saturação mínima para não virar cinza/preto.</summary>
    public static Rgb DominantColor(IEnumerable<Rgb> pixels)
    {
        var buckets = new Dictionary<int, (long R, long G, long B, int Count)>();
        foreach (var p in pixels)
        {
            // Ignora quase-preto e quase-branco puros (não servem como destaque).
            if (p.R < 12 && p.G < 12 && p.B < 12) continue;
            if (p.R > 243 && p.G > 243 && p.B > 243) continue;
            var key = ((p.R >> 4) << 8) | ((p.G >> 4) << 4) | (p.B >> 4);
            if (!buckets.TryGetValue(key, out var b)) b = (0, 0, 0, 0);
            buckets[key] = (b.R + p.R, b.G + p.G, b.B + p.B, b.Count + 1);
        }
        if (buckets.Count == 0) return new Rgb(0x0A, 0x84, 0xFF); // azul padrão
        var best = buckets.Values.MaxBy(b => b.Count);
        var avg = new Rgb((byte)(best.R / best.Count), (byte)(best.G / best.Count), (byte)(best.B / best.Count));
        return Saturate(avg, 0.45);
    }

    /// <summary>Aumenta a saturação (HSL) até o mínimo dado, sem mudar matiz/luz.</summary>
    public static Rgb Saturate(Rgb c, double minSaturation)
    {
        var (h, s, l) = ToHsl(c);
        if (s >= minSaturation) return c;
        return FromHsl(h, minSaturation, Math.Clamp(l, 0.15, 0.85));
    }

    /// <summary>Paleta derivada de uma cor de destaque: fundo escuro tingido,
    /// cartão e borda com a mesma matiz. Accent volta como #RRGGBB.</summary>
    public static (string Accent, string Background, string Border, string Card) PaletteFromAccent(Rgb accent)
    {
        var bg = Mix(accent, new Rgb(0x1A, 0x1A, 0x1E), 0.15);
        var card = Mix(accent, new Rgb(0x2C, 0x2C, 0x30), 0.25);
        var border = Mix(accent, new Rgb(0x3A, 0x3A, 0x3E), 0.45);
        return ("#FF" + accent.ToHex()[1..], "#CC" + bg.ToHex()[1..],
            "#FF" + border.ToHex()[1..], "#FF" + card.ToHex()[1..]);
    }

    public static Rgb Mix(Rgb a, Rgb b, double amountA) =>
        new((byte)(a.R * amountA + b.R * (1 - amountA)),
            (byte)(a.G * amountA + b.G * (1 - amountA)),
            (byte)(a.B * amountA + b.B * (1 - amountA)));

    public static Rgb ParseHex(string hex)
    {
        hex = hex.Trim().TrimStart('#');
        if (hex.Length == 8) hex = hex[2..]; // #AARRGGBB -> RRGGBB
        if (hex.Length != 6) throw new FormatException("Cor esperada no formato #RRGGBB.");
        return new Rgb(
            byte.Parse(hex[..2], NumberStyles.HexNumber),
            byte.Parse(hex[2..4], NumberStyles.HexNumber),
            byte.Parse(hex[4..6], NumberStyles.HexNumber));
    }

    private static (double H, double S, double L) ToHsl(Rgb c)
    {
        double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0;
        var max = Math.Max(r, Math.Max(g, b));
        var min = Math.Min(r, Math.Min(g, b));
        var l = (max + min) / 2;
        if (Math.Abs(max - min) < 0.0001) return (0, 0, l);
        var d = max - min;
        var s = l > 0.5 ? d / (2 - max - min) : d / (max + min);
        double h = max == r ? (g - b) / d + (g < b ? 6 : 0)
            : max == g ? (b - r) / d + 2 : (r - g) / d + 4;
        return (h * 60, s, l);
    }

    private static Rgb FromHsl(double h, double s, double l)
    {
        double c = (1 - Math.Abs(2 * l - 1)) * s;
        double x = c * (1 - Math.Abs((h / 60 % 2) - 1));
        double m = l - c / 2;
        var (r, g, b) = h switch
        {
            < 60 => (c, x, 0.0), < 120 => (x, c, 0.0), < 180 => (0.0, c, x),
            < 240 => (0.0, x, c), < 300 => (x, 0.0, c), _ => (c, 0.0, x),
        };
        return new Rgb((byte)Math.Round((r + m) * 255), (byte)Math.Round((g + m) * 255), (byte)Math.Round((b + m) * 255));
    }
}

/// <summary>Letra sincronizada via LRCLIB (API pública, sem chave). Parsing puro.</summary>
public static class LrcLyrics
{
    public sealed record LyricLine(TimeSpan At, string Text);

    public static (IReadOnlyList<LyricLine> Synced, string Plain) ParseLrclibJson(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var plain = root.TryGetProperty("plainLyrics", out var p) ? p.GetString() ?? "" : "";
        var syncedRaw = root.TryGetProperty("syncedLyrics", out var s) ? s.GetString() : null;
        return (ParseSynced(syncedRaw), plain);
    }

    /// <summary>Parse de texto LRC: "[mm:ss.xx] frase". Linhas sem tempo são ignoradas.</summary>
    public static IReadOnlyList<LyricLine> ParseSynced(string? lrc)
    {
        var lines = new List<LyricLine>();
        if (string.IsNullOrWhiteSpace(lrc)) return lines;
        foreach (var raw in lrc.Split('\n'))
        {
            var line = raw.Trim('\r', ' ');
            if (line.Length < 10 || line[0] != '[') continue;
            var close = line.IndexOf(']');
            if (close < 0) continue;
            var timePart = line[1..close];
            if (!TimeSpan.TryParseExact(timePart, @"mm\:ss\.ff", CultureInfo.InvariantCulture, out var at)
                && !TimeSpan.TryParseExact(timePart, @"mm\:ss", CultureInfo.InvariantCulture, out at))
                continue;
            var text = line[(close + 1)..].Trim();
            if (text.Length > 0) lines.Add(new LyricLine(at, text));
        }
        return lines.OrderBy(l => l.At).ToList();
    }

    /// <summary>Linha que deve estar destacada num dado instante (última com At &lt;= posição).</summary>
    public static LyricLine? LineAt(IReadOnlyList<LyricLine> lines, TimeSpan position)
    {
        LyricLine? current = null;
        foreach (var l in lines)
        {
            if (l.At <= position) current = l;
            else break;
        }
        return current;
    }
}

/// <summary>Clima via Open-Meteo (grátis, sem chave). Parsing puro + texto da condição (códigos WMO).</summary>
public static class WeatherParser
{
    public sealed record WeatherNow(double TemperatureC, double Humidity, double WindKmh, int Code, string Condition);

    public static WeatherNow? ParseOpenMeteoJson(string json)
    {
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("current", out var cur)) return null;
        var temp = cur.TryGetProperty("temperature_2m", out var t) ? t.GetDouble() : double.NaN;
        if (double.IsNaN(temp)) return null;
        var humidity = cur.TryGetProperty("relative_humidity_2m", out var h) ? h.GetDouble() : double.NaN;
        var wind = cur.TryGetProperty("wind_speed_10m", out var w) ? w.GetDouble() : double.NaN;
        var code = cur.TryGetProperty("weather_code", out var c) ? c.GetInt32() : -1;
        return new WeatherNow(temp, humidity, wind, code, ConditionForCode(code));
    }

    public static string ConditionForCode(int code) => code switch
    {
        0 => "Céu limpo",
        1 or 2 => "Parcialmente nublado",
        3 => "Nublado",
        45 or 48 => "Nevoeiro",
        51 or 53 or 55 => "Garoa",
        56 or 57 => "Garoa congelante",
        61 or 63 or 65 => "Chuva",
        66 or 67 => "Chuva congelante",
        71 or 73 or 75 => "Neve",
        77 => "Granizo fino",
        80 or 81 or 82 => "Pancadas de chuva",
        85 or 86 => "Pancadas de neve",
        95 => "Tempestade",
        96 or 99 => "Tempestade com granizo",
        _ => "Condição desconhecida",
    };
}

/// <summary>
/// Sessões de agentes de código (Claude Code / Codex): leitura LOCAL de arquivos
/// JSONL de sessão. NUNCA lê credenciais, NUNCA envia nada. Parsing puro e tolerante:
/// cada linha é um evento; a última mensagem de texto e o último timestamp vencem.
/// </summary>
public static class AgentSessionParser
{
    public sealed record AgentSession(
        string Agent, string Id, string ProjectPath,
        string LastMessage, DateTimeOffset LastActivity, bool IsActive);

    public static AgentSession? ParseJsonl(
        string agent, string projectPath, string jsonlText,
        DateTimeOffset now, DateTimeOffset fallbackTime)
    {
        string lastMessage = "";
        var lastActivity = fallbackTime;
        var id = Path.GetFileNameWithoutExtension(projectPath);
        var anyLine = false;
        foreach (var raw in jsonlText.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0) continue;
            JsonDocument doc;
            try { doc = JsonDocument.Parse(line); }
            catch { continue; }
            using (doc)
            {
                anyLine = true;
                var root = doc.RootElement;
                if (root.TryGetProperty("timestamp", out var ts)
                    && DateTimeOffset.TryParse(ts.GetString(), CultureInfo.InvariantCulture,
                        DateTimeStyles.AssumeUniversal, out var parsed))
                    lastActivity = parsed;
                if (root.TryGetProperty("sessionId", out var sid) && sid.GetString() is { } s && s.Length > 0)
                    id = s;
                if (ExtractText(root) is { } text && text.Length > 0)
                    lastMessage = text;
            }
        }
        if (!anyLine) return null;
        var isActive = (now - lastActivity) <= TimeSpan.FromMinutes(10);
        return new AgentSession(agent, id, projectPath, lastMessage, lastActivity, isActive);
    }

    /// <summary>Extrai o texto de uma linha de evento, nos formatos do Claude Code
    /// (message.content[] com type=text) e do Codex (payload.text / text / content).</summary>
    public static string? ExtractText(JsonElement root)
    {
        if (root.TryGetProperty("message", out var msg))
        {
            if (msg.TryGetProperty("content", out var content))
            {
                if (content.ValueKind == JsonValueKind.String) return content.GetString();
                if (content.ValueKind == JsonValueKind.Array)
                {
                    foreach (var part in content.EnumerateArray())
                    {
                        if (part.TryGetProperty("type", out var t) && t.GetString() == "text"
                            && part.TryGetProperty("text", out var txt))
                            return txt.GetString();
                    }
                }
            }
        }
        if (root.TryGetProperty("payload", out var payload))
        {
            if (payload.TryGetProperty("text", out var t)) return t.GetString();
            if (payload.TryGetProperty("input", out var i) && i.ValueKind == JsonValueKind.String)
                return i.GetString();
        }
        if (root.TryGetProperty("text", out var text)) return text.GetString();
        if (root.TryGetProperty("content", out var c) && c.ValueKind == JsonValueKind.String)
            return c.GetString();
        return null;
    }
}

/// <summary>Notas locais (notas.json no %AppData%\IslandShare). Só local.</summary>
public sealed class NotesService
{
    public sealed class Note
    {
        public Guid Id { get; set; } = Guid.NewGuid();
        public string Title { get; set; } = "";
        public string Body { get; set; } = "";
        public DateTimeOffset Updated { get; set; } = DateTimeOffset.Now;
    }

    private readonly List<Note> _items = new();
    private string _path = "";
    public IReadOnlyList<Note> Items => _items.OrderByDescending(n => n.Updated).ToList();
    public event Action? Changed;

    public void Load(string path)
    {
        _path = path;
        try
        {
            if (File.Exists(path))
                _items.AddRange(JsonSerializer.Deserialize<List<Note>>(File.ReadAllText(path)) ?? new());
        }
        catch { }
    }

    public void Save(string? path = null)
    {
        try
        {
            path ??= _path;
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
            File.WriteAllText(path, JsonSerializer.Serialize(_items));
        }
        catch { }
    }

    public Note AddOrUpdate(Guid? id, string title, string body)
    {
        var note = id is not null ? _items.FirstOrDefault(n => n.Id == id) : null;
        if (note is null) { note = new Note(); _items.Add(note); }
        note.Title = title.Trim();
        note.Body = body;
        note.Updated = DateTimeOffset.Now;
        Save();
        Changed?.Invoke();
        return note;
    }

    public void Remove(Guid id)
    {
        _items.RemoveAll(n => n.Id == id);
        Save();
        Changed?.Invoke();
    }
}

/// <summary>Tarefas locais (tasks.json). Só local.</summary>
public sealed class TaskService
{
    public sealed class TaskItem
    {
        public Guid Id { get; set; } = Guid.NewGuid();
        public string Text { get; set; } = "";
        public bool Done { get; set; }
        public DateTimeOffset Created { get; set; } = DateTimeOffset.Now;
    }

    private readonly List<TaskItem> _items = new();
    private string _path = "";
    public IReadOnlyList<TaskItem> Items => _items.OrderBy(t => t.Done).ThenBy(t => t.Created).ToList();
    public event Action? Changed;

    public void Load(string path)
    {
        _path = path;
        try
        {
            if (File.Exists(path))
                _items.AddRange(JsonSerializer.Deserialize<List<TaskItem>>(File.ReadAllText(path)) ?? new());
        }
        catch { }
    }

    public void Save(string? path = null)
    {
        try
        {
            path ??= _path;
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
            File.WriteAllText(path, JsonSerializer.Serialize(_items));
        }
        catch { }
    }

    public TaskItem? Add(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var item = new TaskItem { Text = text.Trim() };
        _items.Add(item);
        Save();
        Changed?.Invoke();
        return item;
    }

    public void Toggle(Guid id)
    {
        var item = _items.FirstOrDefault(t => t.Id == id);
        if (item is not null) { item.Done = !item.Done; Save(); Changed?.Invoke(); }
    }

    public void Remove(Guid id)
    {
        _items.RemoveAll(t => t.Id == id);
        Save();
        Changed?.Invoke();
    }
}

/// <summary>Pomodoro puro (sem DispatcherTimer aqui): a UI chama Tick() 1x/segundo.
/// Foco 25/5 ou 50/10. Finished dispara quando o período termina.</summary>
public sealed class PomodoroTimer
{
    public static readonly (string Label, TimeSpan Focus, TimeSpan Break) Mode25_5 =
        ("25/5", TimeSpan.FromMinutes(25), TimeSpan.FromMinutes(5));
    public static readonly (string Label, TimeSpan Focus, TimeSpan Break) Mode50_10 =
        ("50/10", TimeSpan.FromMinutes(50), TimeSpan.FromMinutes(10));

    public TimeSpan FocusDuration { get; private set; } = Mode25_5.Focus;
    public TimeSpan BreakDuration { get; private set; } = Mode25_5.Break;
    public string ModeLabel { get; private set; } = Mode25_5.Label;
    public bool IsBreak { get; private set; }
    public bool Running { get; private set; }
    public TimeSpan Remaining { get; private set; } = Mode25_5.Focus;
    public event Action? Finished;

    public void SetMode(string label)
    {
        var m = label == Mode50_10.Label ? Mode50_10 : Mode25_5;
        ModeLabel = m.Label;
        FocusDuration = m.Focus;
        BreakDuration = m.Break;
        Reset();
    }

    public void Start() => Running = true;
    public void Pause() => Running = false;

    public void Reset()
    {
        Running = false;
        IsBreak = false;
        Remaining = FocusDuration;
    }

    /// <summary>Avança 1 segundo. Devolve true quando o período terminou.</summary>
    public bool Tick()
    {
        if (!Running) return false;
        Remaining -= TimeSpan.FromSeconds(1);
        if (Remaining > TimeSpan.Zero) return false;
        Running = false;
        IsBreak = !IsBreak;
        Remaining = IsBreak ? BreakDuration : FocusDuration;
        Finished?.Invoke();
        return true;
    }
}
