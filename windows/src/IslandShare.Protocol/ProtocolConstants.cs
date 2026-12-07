using System.Text.Json;
using System.Text.Json.Serialization;

namespace IslandShare.Protocol;

/// <summary>Constantes do LocalSend Protocol v2.2 (docs: github.com/localsend/protocol).</summary>
public static class ProtocolConstants
{
    public const int DefaultPort = 53317;
    public const string MulticastAddress = "224.0.0.167";
    public const int MulticastPort = 53317;
    /// <summary>Versão de protocolo anunciada ("major.minor", conforme os exemplos da doc v2.2).</summary>
    public const string ProtocolVersion = "2.0";
    public const string ApiBase = "/api/localsend/v2";
    public const string RegisterPath = "/api/localsend/v2/register";
    public const string PrepareUploadPath = "/api/localsend/v2/prepare-upload";
    public const string UploadPath = "/api/localsend/v2/upload";
    public const string CancelPath = "/api/localsend/v2/cancel";
    public const string PrepareDownloadPath = "/api/localsend/v2/prepare-download";
    public const string DownloadPath = "/api/localsend/v2/download";
    public const string InfoPath = "/api/localsend/v2/info";

    public static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = false,
    };
}

/// <summary>Tipos de aparelho (enum §7.1 da doc). Valores desconhecidos caem em Desktop.</summary>
public static class DeviceTypes
{
    public const string Mobile = "mobile";
    public const string Desktop = "desktop";
    public const string Web = "web";
    public const string Headless = "headless";
    public const string Server = "server";

    public static string Normalize(string? value) => value switch
    {
        Mobile or Desktop or Web or Headless or Server => value,
        _ => Desktop,
    };
}

/// <summary>Info de um aparelho, usada em anúncio multicast, /register, /info e /prepare-upload.</summary>
public sealed class DeviceInfo
{
    public string Alias { get; set; } = "";
    public string Version { get; set; } = ProtocolConstants.ProtocolVersion;
    public string? DeviceModel { get; set; }
    public string? DeviceType { get; set; }
    /// <summary>Em HTTPS a fingerprint do corpo é IGNORADA (doc §2/§3.1): vale o SHA-256 do certificado TLS.</summary>
    public string Fingerprint { get; set; } = "";
    public int Port { get; set; } = ProtocolConstants.DefaultPort;
    public string Protocol { get; set; } = "https";
    public bool Download { get; set; } = true;

    public string ToJson() => JsonSerializer.Serialize(this, ProtocolConstants.Json);
    public static DeviceInfo? FromJson(string json)
    {
        try { return JsonSerializer.Deserialize<DeviceInfo>(json, ProtocolConstants.Json); }
        catch { return null; }
    }
}

/// <summary>Mensagem de anúncio multicast UDP (§3.1). Igual ao DeviceInfo + "announce".</summary>
public sealed class MulticastMessage
{
    public string Alias { get; set; } = "";
    public string Version { get; set; } = ProtocolConstants.ProtocolVersion;
    public string? DeviceModel { get; set; }
    public string? DeviceType { get; set; }
    public string Fingerprint { get; set; } = "";
    public int Port { get; set; } = ProtocolConstants.DefaultPort;
    public string Protocol { get; set; } = "https";
    public bool Download { get; set; } = true;
    /// <summary>true = anúncio (quem ouve responde); false = resposta a um anúncio.</summary>
    public bool Announce { get; set; } = true;

    public DeviceInfo ToDeviceInfo() => new()
    {
        Alias = Alias, Version = Version, DeviceModel = DeviceModel,
        DeviceType = DeviceTypes.Normalize(DeviceType), Fingerprint = Fingerprint,
        Port = Port, Protocol = Protocol, Download = Download,
    };

    public string ToJson() => JsonSerializer.Serialize(this, ProtocolConstants.Json);
    public static MulticastMessage? FromJson(string json)
    {
        try { return JsonSerializer.Deserialize<MulticastMessage>(json, ProtocolConstants.Json); }
        catch { return null; }
    }
}

public sealed class FileMetadata
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string FileName { get; set; } = "";
    public long Size { get; set; }
    public string FileType { get; set; } = "application/octet-stream";
    public string? Sha256 { get; set; }
    public string? Preview { get; set; }
    public FileTimestamps? Metadata { get; set; }
}

public sealed class FileTimestamps
{
    public DateTimeOffset? Modified { get; set; }
    public DateTimeOffset? Accessed { get; set; }
}

public sealed class PrepareUploadRequest
{
    public DeviceInfo Info { get; set; } = new();
    public Dictionary<string, FileMetadata> Files { get; set; } = new();
}

public sealed class PrepareUploadResponse
{
    public string SessionId { get; set; } = "";
    /// <summary>fileId -> token (um token por arquivo).</summary>
    public Dictionary<string, string> Files { get; set; } = new();
}

public sealed class PrepareDownloadResponse
{
    public DeviceInfo Info { get; set; } = new();
    public string SessionId { get; set; } = "";
    public Dictionary<string, FileMetadata> Files { get; set; } = new();
}
