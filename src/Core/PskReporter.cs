using System.Buffers.Binary;
using System.Net.Sockets;
using System.Text;

namespace DxStation.Core;

/// <summary>Stazione ricevuta da segnalare: frequenza reale in Hz e ora di inizio della trasmissione.</summary>
public sealed record PskSpot(string Call, string Grid, long Hz, int Snr, string Mode, DateTime Start);

/// <summary>
/// Invia a PSK Reporter le stazioni ricevute (UDP, formato IPFIX), secondo le regole del servizio: un pacchetto ogni cinque minuti
/// circa, con un ritardo casuale; ogni stazione al massimo una volta all'ora per banda; sempre dalla stessa porta.
/// </summary>
public sealed class PskReporter : IDisposable
{
    public const string Host = "report.pskreporter.info"; public const int Port = 4739;
    private const int MaxBytes = 1300;
    private readonly object _sync = new(); private readonly List<PskSpot> _queue = new(); private readonly Dictionary<string, (string Band, DateTime At)> _sent = new();
    private readonly string _host; private readonly int _port; private readonly Random _rnd = new(); private readonly uint _id;
    private readonly Timer _timer; private UdpClient? _udp; private uint _seq; private int _packets; private DateTime _lastTemplates; private volatile bool _closed;
    private string _call = "", _grid = "", _antenna = "";

    public int Sent { get; private set; }
    public DateTime? LastSent { get; private set; }
    public string Error { get; private set; } = "";
    public int Queued { get { lock (_sync) return _queue.Count; } }
    public event Action? Changed;

    /// <param name="interval">Secondi fra due invii (solo le prove lo cambiano).</param>
    public PskReporter(string host = Host, int port = Port, double interval = 300)
    {
        _host = host; _port = port; _id = (uint)_rnd.NextInt64(1, uint.MaxValue);
        TimeSpan Next() => TimeSpan.FromSeconds(interval * (1 + 0.1 * _rnd.NextDouble()));
        _timer = new Timer(_ => { Flush(); if (!_closed) try { _timer!.Change(Next(), Timeout.InfiniteTimeSpan); } catch (ObjectDisposedException) { } });
        _timer.Change(Next(), Timeout.InfiniteTimeSpan);
    }

    public void SetStation(string call, string grid, string antenna)
    {
        call = call.Trim().ToUpperInvariant();
        lock (_sync) { if (call != _call || grid != _grid) { _queue.Clear(); _sent.Clear(); } (_call, _grid, _antenna) = (call, grid.Trim(), antenna.Trim()); }
    }

    /// <summary>Accoda una stazione. Falso se è già stata segnalata da poco.</summary>
    public bool Add(PskSpot s)
    {
        bool full;
        lock (_sync)
        {
            if (_call.Length == 0 || _grid.Length < 4 || s.Call.Length == 0 || s.Call == _call) return false;
            var band = Geo.BandFromMHz(s.Hz / 1e6); if (band.Length == 0) return false;
            if (_sent.TryGetValue(s.Call, out var o) && (s.Start - o.At).TotalMinutes < (o.Band == band ? 60 : 5)) return false;
            _sent[s.Call] = (band, s.Start); _queue.Add(s);
            if (_sent.Count > 5000) foreach (var k in _sent.Where(x => (s.Start - x.Value.At).TotalHours > 1).Select(x => x.Key).ToList()) _sent.Remove(k);
            full = _queue.Count >= 45;
        }
        if (full) Task.Run(Flush); // pacchetto pieno: si può inviare subito
        Changed?.Invoke(); return true;
    }

    /// <summary>Invia ciò che è in coda.</summary>
    public void Flush()
    {
        lock (_sync)
        {
            if (_queue.Count == 0 || _closed) return;
            try
            {
                _udp ??= new UdpClient(_host, _port);
                while (_queue.Count > 0)
                {
                    var now = DateTime.UtcNow; bool tpl = _packets < 3 || (now - _lastTemplates).TotalMinutes >= 60; var data = Array.Empty<byte>(); int n = Math.Min(_queue.Count, 60);
                    while ((data = Build(_queue.GetRange(0, n), tpl, now)).Length > MaxBytes) n--;
                    _udp.Send(data, data.Length); _queue.RemoveRange(0, n);
                    _packets++; if (tpl) _lastTemplates = now; _seq += (uint)n; Sent += n; LastSent = now;
                }
                Error = "";
            }
            catch (Exception ex) { Error = ex.Message; try { _udp?.Dispose(); } catch { } _udp = null; _packets = 0; if (_queue.Count > 500) _queue.RemoveRange(0, 200); }
        }
        Changed?.Invoke();
    }

    private static readonly byte[] Templates = Convert.FromHexString((
        "0003002C 99920004 0001 8002FFFF0000768F 8004FFFF0000768F 8008FFFF0000768F 8009FFFF0000768F 0000" +
        "00020044 99930008 8001FFFF0000768F 800500040000768F 800600010000768F 800700010000768F 800AFFFF0000768F 800B00010000768F 8003FFFF0000768F 00960004").Replace(" ", ""));

    private byte[] Build(List<PskSpot> spots, bool templates, DateTime now)
    {
        var body = new MemoryStream();
        if (templates) body.Write(Templates);
        var rx = new MemoryStream(); Str(rx, _call); Str(rx, _grid); Str(rx, "DxStation " + AppInfo.Version); Str(rx, _antenna); Set(body, 0x9992, rx);
        var tx = new MemoryStream();
        foreach (var s in spots)
        {
            Str(tx, s.Call); U32(tx, (uint)s.Hz); tx.WriteByte((byte)(sbyte)Math.Clamp(s.Snr, -128, 127)); tx.WriteByte(0); Str(tx, s.Mode); tx.WriteByte(1); Str(tx, s.Grid); U32(tx, Unix(s.Start));
        }
        Set(body, 0x9993, tx);
        var o = new MemoryStream(); U16(o, 10); U16(o, (ushort)(16 + body.Length)); U32(o, Unix(now)); U32(o, _seq); U32(o, _id); body.WriteTo(o);
        return o.ToArray();
    }

    private static uint Unix(DateTime t) => (uint)Math.Round((t - DateTime.UnixEpoch).TotalSeconds);
    private static void U16(Stream s, ushort v) { Span<byte> b = stackalloc byte[2]; BinaryPrimitives.WriteUInt16BigEndian(b, v); s.Write(b); }
    private static void U32(Stream s, uint v) { Span<byte> b = stackalloc byte[4]; BinaryPrimitives.WriteUInt32BigEndian(b, v); s.Write(b); }
    private static void Str(Stream s, string v) { var b = Encoding.UTF8.GetBytes(v.Length > 80 ? v[..80] : v); s.WriteByte((byte)Math.Min(b.Length, 254)); s.Write(b, 0, Math.Min(b.Length, 254)); }
    private static void Set(Stream s, ushort id, MemoryStream data) { while (data.Length % 4 != 0) data.WriteByte(0); U16(s, id); U16(s, (ushort)(data.Length + 4)); data.WriteTo(s); }

    public void Dispose() { Flush(); _closed = true; _timer.Dispose(); lock (_sync) { try { _udp?.Dispose(); } catch { } _udp = null; } }
}
