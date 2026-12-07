using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;

namespace IslandShare.Protocol;

/// <summary>Descoberta LocalSend v2.2 §3: multicast UDP 224.0.0.167:53317 + varredura HTTP.</summary>
public sealed class MulticastDiscovery : IDisposable
{
    private readonly DeviceInfo _self;
    private UdpClient? _udp;
    private CancellationTokenSource? _cts;

    public event Action<DeviceInfo, string>? DeviceFound; // (info, ip de origem)
    public event Action<string>? Error;

    public MulticastDiscovery(DeviceInfo self) { _self = self; }

    public void Start()
    {
        try
        {
            _udp = new UdpClient();
            _udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            _udp.Client.Bind(new IPEndPoint(IPAddress.Any, ProtocolConstants.MulticastPort));
            _udp.JoinMulticastGroup(IPAddress.Parse(ProtocolConstants.MulticastAddress));
            _cts = new CancellationTokenSource();
            _ = ListenLoopAsync(_cts.Token);
        }
        catch (Exception ex) { Error?.Invoke($"Multicast indisponível: {ex.Message}"); }
    }

    /// <summary>Anuncia este PC na rede (announce: true). Quem ouve responde via /register ou multicast.</summary>
    public async Task AnnounceAsync()
    {
        try
        {
            using var sender = new UdpClient();
            var msg = new MulticastMessage
            {
                Alias = _self.Alias, Version = _self.Version, DeviceModel = _self.DeviceModel,
                DeviceType = _self.DeviceType, Fingerprint = _self.Fingerprint,
                Port = _self.Port, Protocol = _self.Protocol, Download = _self.Download,
                Announce = true,
            };
            var bytes = Encoding.UTF8.GetBytes(msg.ToJson());
            await sender.SendAsync(bytes, bytes.Length,
                new IPEndPoint(IPAddress.Parse(ProtocolConstants.MulticastAddress), ProtocolConstants.MulticastPort));
        }
        catch (Exception ex) { Error?.Invoke($"Falha ao anunciar: {ex.Message}"); }
    }

    private async Task ListenLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested && _udp is not null)
        {
            try
            {
                var result = await _udp.ReceiveAsync(ct);
                var json = Encoding.UTF8.GetString(result.Buffer);
                var msg = MulticastMessage.FromJson(json);
                if (msg is null) continue;
                if (msg.Fingerprint == _self.Fingerprint) continue; // ignora a si mesmo
                var info = msg.ToDeviceInfo();
                DeviceFound?.Invoke(info, result.RemoteEndPoint.Address.ToString());
                // Responde a anúncios (announce: true) com a nossa info via multicast (announce: false).
                if (msg.Announce) await ReplyAsync(result.RemoteEndPoint.Address.ToString());
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex) { Error?.Invoke(ex.Message); }
        }
    }

    private async Task ReplyAsync(string _originIp)
    {
        try
        {
            if (_udp is null) return;
            var msg = new MulticastMessage
            {
                Alias = _self.Alias, Version = _self.Version, DeviceModel = _self.DeviceModel,
                DeviceType = _self.DeviceType, Fingerprint = _self.Fingerprint,
                Port = _self.Port, Protocol = _self.Protocol, Download = _self.Download,
                Announce = false,
            };
            var bytes = Encoding.UTF8.GetBytes(msg.ToJson());
            await _udp.SendAsync(bytes, bytes.Length,
                new IPEndPoint(IPAddress.Parse(ProtocolConstants.MulticastAddress), ProtocolConstants.MulticastPort));
        }
        catch { /* resposta é best-effort; o /register cobre o resto */ }
    }

    public void Dispose()
    {
        _cts?.Cancel();
        _udp?.Close();
        _udp?.Dispose();
    }
}

/// <summary>Varredura HTTP da sub-rede (modo legado §3.2): POST /register em cada IP.</summary>
public static class HttpDiscovery
{
    /// <summary>Lista os endereços IPv4 das interfaces locais ativas (exclui loopback).</summary>
    public static List<(string Ip, string Subnet)> LocalSubnets()
    {
        var result = new List<(string, string)>();
        foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (ni.OperationalStatus != OperationalStatus.Up) continue;
            foreach (var ua in ni.GetIPProperties().UnicastAddresses)
            {
                if (ua.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                if (IPAddress.IsLoopback(ua.Address)) continue;
                result.Add((ua.Address.ToString(), ua.IPv4Mask?.ToString() ?? "255.255.255.0"));
            }
        }
        return result;
    }

    /// <summary>Gera os IPs da sub-rede /24 (ou da máscara informada, limitada a /24).</summary>
    public static IEnumerable<string> SubnetHosts(string ip, string mask)
    {
        var ipBytes = IPAddress.Parse(ip).GetAddressBytes();
        var maskBytes = IPAddress.Parse(mask).GetAddressBytes();
        var network = new byte[4];
        for (var i = 0; i < 4; i++) network[i] = (byte)(ipBytes[i] & maskBytes[i]);
        // Varre só o último octeto (redes /24 típicas de casa); evita varrer /16 inteiras.
        for (var host = 1; host <= 254; host++)
        {
            var candidate = (byte[])network.Clone();
            candidate[3] = (byte)((network[3] & maskBytes[3]) | (host & ~maskBytes[3]));
            var s = new IPAddress(candidate).ToString();
            if (s != ip) yield return s;
        }
    }

    /// <summary>POST /register em cada host da sub-rede; retorna os aparelhos que responderem.</summary>
    public static async Task<List<(DeviceInfo Info, string Ip)>> ScanSubnetAsync(
        DeviceInfo self, HttpClient http, string ip, string mask,
        CancellationToken ct = default)
    {
        var found = new List<(DeviceInfo, string)>();
        var selfJson = System.Text.Json.JsonSerializer.Serialize(self, ProtocolConstants.Json);
        var tasks = SubnetHosts(ip, mask).Select(async host =>
        {
            try
            {
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                cts.CancelAfter(TimeSpan.FromMilliseconds(800));
                var url = $"https://{host}:{self.Port}{ProtocolConstants.RegisterPath}";
                using var content = new StringContent(selfJson, Encoding.UTF8, "application/json");
                using var resp = await http.PostAsync(url, content, cts.Token);
                if (!resp.IsSuccessStatusCode) return;
                var body = await resp.Content.ReadAsStringAsync(cts.Token);
                var info = DeviceInfo.FromJson(body);
                if (info is not null && info.Fingerprint != self.Fingerprint)
                    lock (found) found.Add((info, host));
            }
            catch { /* host sem LocalSend: silêncio */ }
        });
        await Task.WhenAll(tasks);
        return found;
    }
}
