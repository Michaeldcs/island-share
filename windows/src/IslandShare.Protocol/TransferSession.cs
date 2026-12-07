namespace IslandShare.Protocol;

/// <summary>Sessão de recebimento (lado servidor): criada no /prepare-upload,
/// um token por arquivo; expira se nenhum upload chegar em 10 minutos.
/// O LocalSend v2.2 NÃO define retomada: upload interrompido recomeça do zero.</summary>
public sealed class TransferSession
{
    public string SessionId { get; } = Guid.NewGuid().ToString("N");
    public DeviceInfo Sender { get; }
    public IReadOnlyDictionary<string, FileMetadata> Files { get; }
    public Dictionary<string, string> Tokens { get; } = new();
    public DateTimeOffset CreatedUtc { get; } = DateTimeOffset.UtcNow;
    public DateTimeOffset ExpiresUtc => CreatedUtc.AddMinutes(10);
    public bool IsExpired => DateTimeOffset.UtcNow > ExpiresUtc;

    /// <summary>fileId -> caminho de destino já resolvido (único, sem sobrescrever).</summary>
    public Dictionary<string, string> DestinationPaths { get; } = new();
    /// <summary>fileId -> bytes já recebidos (para progresso).</summary>
    public Dictionary<string, long> ReceivedBytes { get; } = new();
    public HashSet<string> CompletedFileIds { get; } = new();

    public TransferSession(DeviceInfo sender, IEnumerable<FileMetadata> files, string receiveFolder)
    {
        Sender = sender;
        Files = files.ToDictionary(f => f.Id);
        var assigned = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in Files.Values)
        {
            Tokens[f.Id] = Guid.NewGuid().ToString("N");
            DestinationPaths[f.Id] = ReceiveFolder.UniquePath(receiveFolder, f.FileName, assigned);
            ReceivedBytes[f.Id] = 0;
        }
    }

    public bool ValidateToken(string fileId, string token) =>
        Tokens.TryGetValue(fileId, out var t) && t == token && !IsExpired;

    public double Progress => Files.Count == 0 ? 1
        : Files.Values.Sum(f => ReceivedBytes.TryGetValue(f.Id, out var r) ? r : 0)
          / (double)Math.Max(1, Files.Values.Sum(f => f.Size));

    public bool AllCompleted => Files.Count > 0 && Files.Keys.All(id => CompletedFileIds.Contains(id));
}

/// <summary>Registro de sessões ativas do servidor (uma por vez: 409 se outra estiver ativa).</summary>
public sealed class SessionRegistry
{
    private readonly object _lock = new();
    private TransferSession? _active;

    public TransferSession? Active { get { lock (_lock) return _active; } }

    /// <summary>Cria uma sessão; retorna null (409) se já houver outra ativa e não expirada.</summary>
    public TransferSession? TryCreate(DeviceInfo sender, IEnumerable<FileMetadata> files, string receiveFolder)
    {
        lock (_lock)
        {
            if (_active is not null && !_active.IsExpired && !_active.AllCompleted) return null;
            _active = new TransferSession(sender, files, receiveFolder);
            return _active;
        }
    }

    public TransferSession? Get(string sessionId)
    {
        lock (_lock) return _active?.SessionId == sessionId ? _active : null;
    }

    public void Clear(string sessionId)
    {
        lock (_lock) { if (_active?.SessionId == sessionId) _active = null; }
    }
}
