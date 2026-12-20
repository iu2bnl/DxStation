using System.Net;
using System.Net.Sockets;

namespace DxStation.Core;

/// <summary>Invia ad altri programmi (GridTracker, JTAlert…) i dati di DxStation con il protocollo UDP di WSJT-X e, se permesso, ne accetta le richieste.</summary>
public sealed class WsjtxOut : IDisposable
{
    private readonly UdpClient _udp; private readonly IPEndPoint _to; private readonly CancellationTokenSource _cts = new(); private readonly Timer _beat;
    /// <summary>Richiesta ricevuta: 4 = rispondi a una decodifica, 8 = ferma la trasmissione.</summary>
    public event Action<WsjtxMessage>? Request;

    public WsjtxOut(string host, int port)
    {
        var ip = IPAddress.TryParse(host.Trim(), out var a) ? a : Dns.GetHostAddresses(host.Trim(), AddressFamily.InterNetwork).FirstOrDefault() ?? throw new Exception("Indirizzo UDP non valido: " + host);
        _to = new IPEndPoint(ip, port); _udp = new UdpClient(0, AddressFamily.InterNetwork);
        try { _udp.Client.IOControl(unchecked((int)0x9800000C), [0, 0, 0, 0], null); } catch { } // se dall'altra parte non c'è nessuno non è un errore
        _beat = new Timer(_ => Send(WsjtxProtocol.BuildHeartbeat(Backend.OwnId, AppInfo.Version)), null, 0, 15000);
        _ = Task.Run(Listen);
    }

    public void Send(byte[] data) { try { _udp.Send(data, data.Length, _to); } catch { } }

    private async Task Listen()
    {
        bool multicast = _to.Address.GetAddressBytes()[0] is >= 224 and <= 239;
        while (!_cts.IsCancellationRequested)
            try
            {
                var r = await _udp.ReceiveAsync(_cts.Token);
                // si ascolta solo il programma a cui si inviano i dati (o questo PC)
                if (!multicast && !r.RemoteEndPoint.Address.Equals(_to.Address) && !IPAddress.IsLoopback(r.RemoteEndPoint.Address)) continue;
                if (WsjtxProtocol.Parse(r.Buffer) is { Type: 4 or 8 } m && m.Id == Backend.OwnId) Request?.Invoke(m);
            }
            catch (OperationCanceledException) { break; }
            catch (ObjectDisposedException) { break; }
            catch { await Task.Delay(200); }
    }

    public void Dispose() { _cts.Cancel(); _beat.Dispose(); Send(new WsjtxProtocol.Writer(6, Backend.OwnId).ToArray()); _udp.Dispose(); }
}
