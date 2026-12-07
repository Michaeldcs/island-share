using System.IO;
using System.Text.Json;

namespace IslandShare.Services;

/// <summary>Histórico da área de transferência — só local, nada sai do PC.</summary>
public sealed class ClipboardService
{
    public sealed class Item
    {
        public Guid Id { get; set; } = Guid.NewGuid();
        public string Kind { get; set; } = "text"; // text | link | image | files
        public string Text { get; set; } = "";
        public List<string> Files { get; set; } = new();
        public bool Pinned { get; set; }
        public DateTimeOffset When { get; set; } = DateTimeOffset.Now;
    }

    private readonly List<Item> _items = new();
    private string _path = "";
    public IReadOnlyList<Item> Items => _items.OrderByDescending(i => i.Pinned).ThenByDescending(i => i.When).ToList();
    public event Action? Changed;

    public void Load(string path)
    {
        _path = path;
        try
        {
            if (File.Exists(path))
                _items.AddRange(JsonSerializer.Deserialize<List<Item>>(File.ReadAllText(path)) ?? new());
        }
        catch { }
    }

    public void Save(string? path = null)
    {
        try { File.WriteAllText(path ?? _path, JsonSerializer.Serialize(_items.Take(100).ToList())); } catch { }
    }

    public void AddText(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        var kind = Uri.TryCreate(text.Trim(), UriKind.Absolute, out var u)
            && (u.Scheme == Uri.UriSchemeHttp || u.Scheme == Uri.UriSchemeHttps) ? "link" : "text";
        if (_items.FirstOrDefault(i => i.Kind == kind && i.Text == text) is { } dup)
        { _items.Remove(dup); }
        _items.Insert(0, new Item { Kind = kind, Text = text });
        Trim();
        Changed?.Invoke();
    }

    public void AddFiles(IEnumerable<string> files)
    {
        var list = files.ToList();
        if (list.Count == 0) return;
        _items.Insert(0, new Item { Kind = "files", Text = string.Join(", ", list.Select(Path.GetFileName)), Files = list });
        Trim();
        Changed?.Invoke();
    }

    public void AddImage() // imagem fica só na sessão (não persistida em disco)
    {
        _items.Insert(0, new Item { Kind = "image", Text = "[imagem da área de transferência]" });
        Trim();
        Changed?.Invoke();
    }

    public void TogglePin(Guid id)
    {
        var item = _items.FirstOrDefault(i => i.Id == id);
        if (item is not null) { item.Pinned = !item.Pinned; Changed?.Invoke(); }
    }

    public void Remove(Guid id)
    {
        _items.RemoveAll(i => i.Id == id);
        Changed?.Invoke();
    }

    private void Trim()
    {
        while (_items.Count(i => !i.Pinned) > 50)
        {
            var last = _items.Last(i => !i.Pinned);
            _items.Remove(last);
        }
    }
}

/// <summary>Prateleira: arquivos estacionados (só o caminho — nada é copiado nem enviado).</summary>
public sealed class ShelfService
{
    private readonly List<string> _items = new();
    public IReadOnlyList<string> Items => _items.ToList();
    public event Action? Changed;

    public void Add(IEnumerable<string> paths)
    {
        foreach (var p in paths)
            if (File.Exists(p) && !_items.Contains(p, StringComparer.OrdinalIgnoreCase))
                _items.Add(p);
        Changed?.Invoke();
    }

    public void Remove(string path)
    {
        _items.RemoveAll(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase));
        Changed?.Invoke();
    }

    public void Clear() { _items.Clear(); Changed?.Invoke(); }
}

/// <summary>Lembretes rápidos; o popup aparece sobre qualquer janela, inclusive jogos.</summary>
public sealed class ReminderService : IDisposable
{
    public sealed class Reminder
    {
        public Guid Id { get; set; } = Guid.NewGuid();
        public string Text { get; set; } = "";
        public DateTimeOffset DueUtc { get; set; }
        public bool Done { get; set; }
    }

    private readonly List<Reminder> _items = new();
    private readonly System.Timers.Timer _timer = new(TimeSpan.FromSeconds(15));
    private string _path = "";
    public IReadOnlyList<Reminder> Items => _items.OrderBy(r => r.DueUtc).ToList();
    public event Action<Reminder>? ReminderDue;
    public event Action? Changed;

    public ReminderService()
    {
        _timer.Elapsed += (_, _) => CheckDue();
        _timer.Start();
    }

    public void Load(string path)
    {
        _path = path;
        try
        {
            if (File.Exists(path))
                _items.AddRange(JsonSerializer.Deserialize<List<Reminder>>(File.ReadAllText(path)) ?? new());
        }
        catch { }
    }

    public void Save(string? path = null)
    {
        try { File.WriteAllText(path ?? _path, JsonSerializer.Serialize(_items)); } catch { }
    }

    public Reminder Add(string text, TimeSpan inHowLong)
    {
        var r = new Reminder { Text = text, DueUtc = DateTimeOffset.UtcNow.Add(inHowLong) };
        _items.Add(r);
        Changed?.Invoke();
        return r;
    }

    public void Remove(Guid id) { _items.RemoveAll(r => r.Id == id); Changed?.Invoke(); }

    private void CheckDue()
    {
        var now = DateTimeOffset.UtcNow;
        foreach (var r in _items.Where(r => !r.Done && r.DueUtc <= now).ToList())
        {
            r.Done = true;
            ReminderDue?.Invoke(r);
        }
        Changed?.Invoke();
    }

    public void Dispose() => _timer.Dispose();
}
