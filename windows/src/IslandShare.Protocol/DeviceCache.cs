using System.Text.Json;

namespace IslandShare.Protocol;

/// <summary>Aparelho conhecido: cache de descoberta + confiança (auto-aceitar).</summary>
public sealed class KnownDevice
{
    public string Alias { get; set; } = "";
    public string Fingerprint { get; set; } = "";
    public string? DeviceModel { get; set; }
    public string? DeviceType { get; set; }
    public string? IpAddress { get; set; }
    public int Port { get; set; } = ProtocolConstants.DefaultPort;
    public string Protocol { get; set; } = "https";
    public DateTimeOffset LastSeenUtc { get; set; } = DateTimeOffset.UtcNow;
    /// <summary>Confiança na primeira vez: só vira true quando o usuário marca
    /// "aceitar sempre deste aparelho". Padrão: false (sempre pedir).</summary>
    public bool TrustedAutoAccept { get; set; } = false;
}

/// <summary>Cache persistido de aparelhos conhecidos (%APPDATA%\IslandShare\devices.json).</summary>
public sealed class DeviceCache
{
    private readonly string _path;
    private readonly Dictionary<string, KnownDevice> _byFingerprint = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _lock = new();

    public DeviceCache(string path) { _path = path; Load(); }

    public IReadOnlyList<KnownDevice> All
    {
        get { lock (_lock) return _byFingerprint.Values.OrderByDescending(d => d.LastSeenUtc).ToList(); }
    }

    public KnownDevice? Get(string fingerprint)
    {
        lock (_lock) return _byFingerprint.TryGetValue(fingerprint, out var d) ? d : null;
    }

    public bool IsTrusted(string fingerprint)
    {
        var d = Get(fingerprint);
        return d is not null && d.TrustedAutoAccept;
    }

    public KnownDevice Upsert(DeviceInfo info, string? ipAddress)
    {
        lock (_lock)
        {
            if (!_byFingerprint.TryGetValue(info.Fingerprint, out var d))
            {
                d = new KnownDevice { Fingerprint = info.Fingerprint };
                _byFingerprint[info.Fingerprint] = d;
            }
            d.Alias = info.Alias;
            d.DeviceModel = info.DeviceModel;
            d.DeviceType = DeviceTypes.Normalize(info.DeviceType);
            d.Port = info.Port;
            d.Protocol = info.Protocol;
            if (ipAddress is not null) d.IpAddress = ipAddress;
            d.LastSeenUtc = DateTimeOffset.UtcNow;
            SaveLocked();
            return d;
        }
    }

    /// <summary>Troca a fingerprint de um aparelho conhecido pela observada no
    /// certificado TLS (em HTTPS, a verdadeira é a do certificado, não a do JSON).
    /// Preserva alias, confiança e demais dados. Sem efeito se não existir.</summary>
    public void UpdateFingerprint(string oldFingerprint, string newFingerprint)
    {
        if (string.IsNullOrEmpty(oldFingerprint) || string.IsNullOrEmpty(newFingerprint)) return;
        if (string.Equals(oldFingerprint, newFingerprint, StringComparison.OrdinalIgnoreCase)) return;
        lock (_lock)
        {
            if (!_byFingerprint.TryGetValue(oldFingerprint, out var d)) return;
            _byFingerprint.Remove(oldFingerprint);
            if (_byFingerprint.ContainsKey(newFingerprint)) { SaveLocked(); return; }
            d.Fingerprint = newFingerprint;
            _byFingerprint[newFingerprint] = d;
            SaveLocked();
        }
    }

    public void SetTrusted(string fingerprint, bool trusted)
    {
        lock (_lock)
        {
            if (_byFingerprint.TryGetValue(fingerprint, out var d))
            {
                d.TrustedAutoAccept = trusted;
                SaveLocked();
            }
        }
    }

    public void Remove(string fingerprint)
    {
        lock (_lock) { _byFingerprint.Remove(fingerprint); SaveLocked(); }
    }

    private void Load()
    {
        try
        {
            if (!File.Exists(_path)) return;
            var list = JsonSerializer.Deserialize<List<KnownDevice>>(File.ReadAllText(_path));
            if (list is null) return;
            foreach (var d in list) _byFingerprint[d.Fingerprint] = d;
        }
        catch { /* cache corrompido: começa vazio */ }
    }

    private void SaveLocked()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(_path))!);
            File.WriteAllText(_path, JsonSerializer.Serialize(_byFingerprint.Values.ToList()));
        }
        catch { /* cache é best-effort */ }
    }
}
