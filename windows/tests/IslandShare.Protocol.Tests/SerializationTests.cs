using System.Text.Json;
using IslandShare.Protocol;
using Xunit;

namespace IslandShare.Protocol.Tests;

public sealed class SerializationTests
{
    [Fact]
    public void DeviceInfo_RoundTrips_WithCamelCase()
    {
        var info = new DeviceInfo
        {
            Alias = "Acer Nitro", Version = "2.0", DeviceModel = "Windows",
            DeviceType = "desktop", Fingerprint = "abc123", Port = 53317,
            Protocol = "https", Download = true,
        };
        var json = info.ToJson();
        Assert.Contains("\"alias\":\"Acer Nitro\"", json);
        Assert.Contains("\"deviceType\":\"desktop\"", json);
        var back = DeviceInfo.FromJson(json)!;
        Assert.Equal("Acer Nitro", back.Alias);
        Assert.Equal("abc123", back.Fingerprint);
        Assert.Equal(53317, back.Port);
    }

    [Fact]
    public void DeviceInfo_InvalidJson_ReturnsNull() => Assert.Null(DeviceInfo.FromJson("{não json"));

    [Fact]
    public void Multicast_AnnounceTrue_RoundTrips()
    {
        var msg = new MulticastMessage { Alias = "Celular", Fingerprint = "f1", Announce = true };
        var back = MulticastMessage.FromJson(msg.ToJson())!;
        Assert.True(back.Announce);
        Assert.Equal("Celular", back.Alias);
        Assert.Equal("desktop", back.ToDeviceInfo().DeviceType); // DeviceType null -> desktop
    }

    [Fact]
    public void Multicast_Response_HasAnnounceFalse()
    {
        var msg = new MulticastMessage { Alias = "PC", Fingerprint = "f2", Announce = false };
        Assert.False(MulticastMessage.FromJson(msg.ToJson())!.Announce);
    }

    [Fact]
    public void PrepareUpload_Serializes_FilesMap_ById()
    {
        var req = new PrepareUploadRequest
        {
            Info = new DeviceInfo { Alias = "Celular", Fingerprint = "f" },
            Files = new Dictionary<string, FileMetadata>
            {
                ["id1"] = new FileMetadata { Id = "id1", FileName = "foto.jpg", Size = 1234, FileType = "image/jpeg" },
            },
        };
        var json = JsonSerializer.Serialize(req, ProtocolConstants.Json);
        Assert.Contains("\"fileName\":\"foto.jpg\"", json);
        Assert.Contains("\"size\":1234", json);
        var back = JsonSerializer.Deserialize<PrepareUploadRequest>(json, ProtocolConstants.Json)!;
        Assert.Equal("foto.jpg", back.Files["id1"].FileName);
    }

    [Fact]
    public void PrepareUploadResponse_TokenMap_Parses()
    {
        var json = """{"sessionId":"s1","files":{"id1":"tok-abc","id2":"tok-def"}}""";
        var resp = JsonSerializer.Deserialize<PrepareUploadResponse>(json, ProtocolConstants.Json)!;
        Assert.Equal("s1", resp.SessionId);
        Assert.Equal("tok-abc", resp.Files["id1"]);
    }

    [Fact]
    public void DeviceType_Unknown_FallsBackToDesktop()
    {
        Assert.Equal("desktop", DeviceTypes.Normalize("banana"));
        Assert.Equal("desktop", DeviceTypes.Normalize(null));
        Assert.Equal("mobile", DeviceTypes.Normalize("mobile"));
    }

    [Fact]
    public void Constants_Match_Protocol_v22_Docs()
    {
        Assert.Equal(53317, ProtocolConstants.DefaultPort);
        Assert.Equal("224.0.0.167", ProtocolConstants.MulticastAddress);
        Assert.Equal("/api/localsend/v2/register", ProtocolConstants.RegisterPath);
        Assert.Equal("/api/localsend/v2/prepare-upload", ProtocolConstants.PrepareUploadPath);
        Assert.Equal("/api/localsend/v2/upload", ProtocolConstants.UploadPath);
        Assert.Equal("/api/localsend/v2/info", ProtocolConstants.InfoPath);
        Assert.Equal("/api/localsend/v2/cancel", ProtocolConstants.CancelPath);
    }
}
