using IslandShare.Protocol;
using Xunit;

namespace IslandShare.Protocol.Tests;

public sealed class FingerprintTests
{
    [Fact]
    public void Sha256Hex_IsLowercaseHex_64Chars()
    {
        var hex = Fingerprint.Sha256Hex(new byte[] { 1, 2, 3 });
        Assert.Equal(64, hex.Length);
        Assert.Matches("^[0-9a-f]{64}$", hex);
    }

    [Fact]
    public void Sha256Hex_KnownVector()
    {
        // SHA-256("abc") — vetor conhecido.
        var hex = Fingerprint.Sha256Hex(System.Text.Encoding.ASCII.GetBytes("abc"));
        Assert.Equal("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad", hex);
    }

    [Fact]
    public void Random_IsUnique()
    {
        Assert.NotEqual(Fingerprint.Random(), Fingerprint.Random());
    }

    [Fact]
    public void GetOrCreate_Persists_And_KeepsSameFingerprint()
    {
        var dir = Path.Combine(Path.GetTempPath(), "islandshare-test-" + Guid.NewGuid().ToString("N"));
        var certPath = Path.Combine(dir, "cert.pem");
        var c1 = Fingerprint.GetOrCreate(certPath, "Acer Nitro");
        var c2 = Fingerprint.GetOrCreate(certPath, "Acer Nitro");
        Assert.Equal(Fingerprint.OfCertificate(c1), Fingerprint.OfCertificate(c2));
        Assert.True(File.Exists(certPath));
        Assert.True(File.Exists(certPath + ".key"));
        Assert.Equal(64, Fingerprint.OfCertificate(c1).Length);
        Directory.Delete(dir, recursive: true);
    }
}

public sealed class DeviceCacheTests
{
    private static (DeviceCache Cache, string Dir) NewCache()
    {
        var dir = Path.Combine(Path.GetTempPath(), "islandshare-test-" + Guid.NewGuid().ToString("N"));
        return (new DeviceCache(Path.Combine(dir, "devices.json")), dir);
    }

    [Fact]
    public void NewDevice_IsNotTrusted_ByDefault()
    {
        var (cache, dir) = NewCache();
        var d = cache.Upsert(new DeviceInfo { Alias = "Celular", Fingerprint = "fp1", DeviceType = "mobile" }, "192.168.1.5");
        Assert.False(d.TrustedAutoAccept);
        Assert.False(cache.IsTrusted("fp1"));
        Directory.Delete(dir, recursive: true);
    }

    [Fact]
    public void SetTrusted_EnablesAutoAccept_AndPersists()
    {
        var (cache, dir) = NewCache();
        var path = Path.Combine(dir, "devices.json");
        cache.Upsert(new DeviceInfo { Alias = "Celular", Fingerprint = "fp1" }, "192.168.1.5");
        cache.SetTrusted("fp1", true);
        Assert.True(cache.IsTrusted("fp1"));
        var reloaded = new DeviceCache(path);
        Assert.True(reloaded.IsTrusted("fp1"));
        Directory.Delete(dir, recursive: true);
    }

    [Fact]
    public void Upsert_UpdatesIpAndLastSeen_WithoutResettingTrust()
    {
        var (cache, dir) = NewCache();
        cache.Upsert(new DeviceInfo { Alias = "Celular", Fingerprint = "fp1" }, "192.168.1.5");
        cache.SetTrusted("fp1", true);
        var d = cache.Upsert(new DeviceInfo { Alias = "Celular Novo", Fingerprint = "fp1" }, "192.168.1.9");
        Assert.Equal("192.168.1.9", d.IpAddress);
        Assert.Equal("Celular Novo", d.Alias);
        Assert.True(d.TrustedAutoAccept);
        Directory.Delete(dir, recursive: true);
    }
}

public sealed class SettingsTests
{
    [Fact]
    public void Defaults_AutoAccept_IsOff_AndDeviceName_IsAcerNitro()
    {
        var s = new AppSettings();
        Assert.False(s.AutoAcceptTrustedOnly);
        Assert.Equal("Acer Nitro", s.DeviceName);
        Assert.Equal(53317, s.Port);
        Assert.True(s.AutoOpenReceiveFolder);
    }

    [Fact]
    public void DefaultReceiveFolder_IsDownloadsIslandShare()
    {
        Assert.EndsWith(Path.Combine("Downloads", "Island Share"), AppSettings.DefaultReceiveFolder());
    }

    [Fact]
    public void SaveAndLoad_RoundTrips()
    {
        var dir = Path.Combine(Path.GetTempPath(), "islandshare-test-" + Guid.NewGuid().ToString("N"));
        var path = Path.Combine(dir, "settings.json");
        var s = new AppSettings { DeviceName = "Meu PC", Theme = "glass", ReceiveFolder = @"C:\Recebidos" };
        s.Save(path);
        var back = AppSettings.Load(path);
        Assert.Equal("Meu PC", back.DeviceName);
        Assert.Equal("glass", back.Theme);
        Assert.Equal(@"C:\Recebidos", back.ReceiveFolder);
        Directory.Delete(dir, recursive: true);
    }
}

public sealed class ReceiveFolderTests
{
    [Fact]
    public void Sanitize_RemovesDirectoryTraversal()
    {
        Assert.Equal("foto.jpg", ReceiveFolder.SanitizeFileName("../../foto.jpg"));
        Assert.Equal("foto.jpg", ReceiveFolder.SanitizeFileName(@"C:\temp\foto.jpg"));
        Assert.Equal("arquivo", ReceiveFolder.SanitizeFileName(".."));
    }

    [Fact]
    public void UniquePath_NeverOverwrites()
    {
        var dir = Path.Combine(Path.GetTempPath(), "islandshare-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "a.txt"), "1");
        var p1 = ReceiveFolder.UniquePath(dir, "a.txt");
        Assert.Equal(Path.Combine(dir, "a (2).txt"), p1);
        File.WriteAllText(p1, "2");
        Assert.Equal(Path.Combine(dir, "a (3).txt"), ReceiveFolder.UniquePath(dir, "a.txt"));
        Directory.Delete(dir, recursive: true);
    }

    [Fact]
    public void BuildUrl_UsesDeviceProtocolAndPort()
    {
        var d = new DeviceInfo { Protocol = "https", Port = 53317 };
        Assert.Equal("https://192.168.1.10:53317", ReceiveFolder.BuildUrl(d, "192.168.1.10"));
        Assert.Equal("https://192.168.1.10:53317/api/localsend/v2/register",
            ReceiveFolder.BuildRegisterUrl(d, "192.168.1.10"));
    }
}

public sealed class TransferSessionTests
{
    [Fact]
    public void Session_CreatesOneTokenPerFile_AndUniquePaths()
    {
        var dir = Path.Combine(Path.GetTempPath(), "islandshare-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var files = new[]
        {
            new FileMetadata { Id = "f1", FileName = "a.jpg", Size = 100 },
            new FileMetadata { Id = "f2", FileName = "a.jpg", Size = 200 },
        };
        var s = new TransferSession(new DeviceInfo { Alias = "Celular" }, files, dir);
        Assert.NotEqual(s.Tokens["f1"], s.Tokens["f2"]);
        Assert.NotEqual(s.DestinationPaths["f1"], s.DestinationPaths["f2"]); // sem sobrescrever
        Assert.True(s.ValidateToken("f1", s.Tokens["f1"]));
        Assert.False(s.ValidateToken("f1", "token-errado"));
        Assert.False(s.AllCompleted);
        Directory.Delete(dir, recursive: true);
    }

    [Fact]
    public void SessionRegistry_BlocksSecondConcurrentSession()
    {
        var dir = Path.Combine(Path.GetTempPath(), "islandshare-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var reg = new SessionRegistry();
        var files = new[] { new FileMetadata { Id = "f1", FileName = "a.jpg", Size = 10 } };
        Assert.NotNull(reg.TryCreate(new DeviceInfo { Alias = "A" }, files, dir));
        Assert.Null(reg.TryCreate(new DeviceInfo { Alias = "B" }, files, dir)); // 409
        Directory.Delete(dir, recursive: true);
    }

    [Fact]
    public void Session_Progress_IsWeightedByBytes()
    {
        var dir = Path.Combine(Path.GetTempPath(), "islandshare-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var s = new TransferSession(new DeviceInfo(), new[]
        {
            new FileMetadata { Id = "f1", FileName = "a", Size = 100 },
            new FileMetadata { Id = "f2", FileName = "b", Size = 300 },
        }, dir);
        s.ReceivedBytes["f1"] = 100;
        Assert.Equal(0.25, s.Progress, precision: 5);
        Directory.Delete(dir, recursive: true);
    }
}

public sealed class DiscoveryTests
{
    [Fact]
    public void SubnetHosts_Covers254Hosts_ExcludesSelf()
    {
        var hosts = HttpDiscovery.SubnetHosts("192.168.1.10", "255.255.255.0").ToList();
        Assert.Equal(253, hosts.Count); // 254 do /24 menos o próprio IP
        Assert.DoesNotContain("192.168.1.10", hosts);
        Assert.Contains("192.168.1.1", hosts);
        Assert.Contains("192.168.1.254", hosts);
    }

    [Fact]
    public void MimeFromExtension_MapsCommonTypes()
    {
        Assert.Equal("image/jpeg", LocalSendClient.MimeFromExtension(".jpg"));
        Assert.Equal("video/mp4", LocalSendClient.MimeFromExtension(".mp4"));
        Assert.Equal("application/octet-stream", LocalSendClient.MimeFromExtension(".xyz"));
    }
}
