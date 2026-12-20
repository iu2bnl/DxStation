using System.Globalization;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;

namespace DxStation.Core;

public sealed record Spot(string Spotter, double FreqKHz, string Call, string Comment, string Time);

/// <summary>Client telnet per DX cluster.</summary>
public sealed partial class ClusterClient : IDisposable
{
    private TcpClient? _tcp;
    private CancellationTokenSource? _cts;
    public event Action<Spot>? SpotReceived;
    public event Action<string>? Line;
    public event Action<bool, string>? StatusChanged;
    public bool Connected { get; private set; }

    [GeneratedRegex(@"^DX de\s+([A-Z0-9/\-#]+):?\s+(\d+(?:\.\d+)?)\s+([A-Z0-9/]+)\s+(.*?)\s*(\d{4})Z", RegexOptions.IgnoreCase)]
    private static partial Regex SpotRx();

    private NetworkStream? _stream;
    /// <summary>Invia una riga al nodo, per esempio uno spot.</summary>
    public async Task Send(string line)
    {
        if (!Connected || _stream is not { } s) throw new Exception("Il DX cluster non è collegato");
        await s.WriteAsync(Encoding.ASCII.GetBytes(new string(line.Where(ch => ch is >= ' ' and <= '~').ToArray()) + "\r\n"));
    }

    public static Spot? ParseSpot(string line)
    {
        var m = SpotRx().Match(line.Trim());
        if (!m.Success) return null;
        return new Spot(m.Groups[1].Value.TrimEnd('-', '#').ToUpperInvariant(),
            double.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture), m.Groups[3].Value.ToUpperInvariant(),
            m.Groups[4].Value.Trim(), m.Groups[5].Value);
    }

    public void Connect(string host, int port, string login)
    {
        Disconnect();
        var cts = _cts = new CancellationTokenSource();
        _ = Task.Run(async () =>
        {
            try
            {
                var tcp = new TcpClient();
                _tcp = tcp;
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cts.Token);
                timeout.CancelAfter(TimeSpan.FromSeconds(15));
                await tcp.ConnectAsync(host, port, timeout.Token);
                Connected = true;
                StatusChanged?.Invoke(true, $"Collegato a {host}:{port}");
                var stream = _stream = tcp.GetStream();
                bool logged = false;
                var buf = new byte[4096];
                var sb = new StringBuilder();
                async Task Send(string s) => await stream.WriteAsync(Encoding.ASCII.GetBytes(s + "\r\n"), cts.Token);
                while (!cts.IsCancellationRequested)
                {
                    int n = await stream.ReadAsync(buf, cts.Token);
                    if (n == 0) break;
                    sb.Append(Encoding.Latin1.GetString(buf, 0, n).Replace("\a", ""));
                    var text = sb.ToString();
                    if (!logged && Regex.IsMatch(text, @"(login|call(sign)?)\s*:\s*$", RegexOptions.IgnoreCase))
                    {
                        await Send(login); logged = true; sb.Clear(); continue;
                    }
                    int nl;
                    while ((nl = text.IndexOf('\n')) >= 0)
                    {
                        var line = text[..nl].Trim('\r', ' ');
                        text = text[(nl + 1)..];
                        if (line.Length == 0) continue;
                        var spot = ParseSpot(line);
                        if (spot != null) SpotReceived?.Invoke(spot); else Line?.Invoke(line);
                    }
                    sb.Clear(); sb.Append(text);
                }
                if (!cts.IsCancellationRequested) StatusChanged?.Invoke(false, "Il cluster ha chiuso la connessione");
            }
            catch (OperationCanceledException) when (cts.IsCancellationRequested) { }
            catch (OperationCanceledException) { StatusChanged?.Invoke(false, $"Nessuna risposta da {host}:{port}"); }
            catch (Exception ex) { StatusChanged?.Invoke(false, "Errore cluster: " + ex.Message); }
            finally { Connected = false; }
        });
    }

    public void Disconnect()
    {
        bool was = Connected;
        try { _cts?.Cancel(); _tcp?.Dispose(); } catch { }
        _tcp = null; _cts = null; Connected = false;
        if (was) StatusChanged?.Invoke(false, "Scollegato");
    }

    public void Dispose() => Disconnect();
}
