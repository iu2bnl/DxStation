namespace DxStation.Core;

/// <summary>Uno o più nodi DX cluster collegati insieme, con nuovo tentativo automatico quando un nodo cade.</summary>
public sealed class ClusterHub : IDisposable
{
    private sealed class Node(string host, int port) { public string Host = host; public int Port = port; public ClusterClient Client = new(); public int Delay = 5; public string Text = ""; }
    private readonly List<Node> _nodes = new();
    private CancellationTokenSource? _cts;
    private string _login = "";
    public event Action<Spot>? SpotReceived;
    public event Action<string>? Line;
    public event Action<bool, string>? StatusChanged;
    /// <summary>L'utente vuole restare collegato (anche mentre si ritenta).</summary>
    public bool Wanted => _cts != null;
    public bool Connected { get { lock (_nodes) return _nodes.Any(n => n.Client.Connected); } }
    public string Message { get; private set; } = "";
    /// <summary>Secondi del primo nuovo tentativo; le prove lo accorciano.</summary>
    public int FirstDelay { get; set; } = 5;

    /// <summary>"host:porta" o "host porta"; senza porta vale 7300.</summary>
    public static (string Host, int Port)? ParseNode(string text)
    {
        var p = text.Trim().Split(new[] { ':', ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries); int port = 7300;
        if (p.Length is 0 or > 2 || Uri.CheckHostName(p[0]) == UriHostNameType.Unknown) return null;
        return p.Length == 1 || (int.TryParse(p[1], out port) && port is >= 1 and <= 65535) ? (p[0], port) : null;
    }

    public void Connect(IEnumerable<(string Host, int Port)> nodes, string login)
    {
        Stop(); _login = login; var cts = _cts = new CancellationTokenSource();
        lock (_nodes) _nodes.AddRange(nodes.DistinctBy(n => $"{n.Host}:{n.Port}".ToLowerInvariant()).Select(n => new Node(n.Host, n.Port)));
        foreach (var n in _nodes.ToList())
        {
            n.Delay = FirstDelay;
            n.Client.SpotReceived += s => { n.Delay = FirstDelay; if (!cts.IsCancellationRequested) SpotReceived?.Invoke(s); };
            n.Client.Line += l => { if (!cts.IsCancellationRequested) Line?.Invoke(l); };
            n.Client.StatusChanged += (ok, msg) =>
            {
                if (cts.IsCancellationRequested) return;
                n.Text = msg; Report();
                if (ok) return;
                int wait = n.Delay; n.Delay = Math.Min(n.Delay * 2, 300);
                _ = Task.Run(async () => { try { await Task.Delay(wait * 1000, cts.Token); n.Client.Connect(n.Host, n.Port, _login); } catch (OperationCanceledException) { } });
            };
            n.Client.Connect(n.Host, n.Port, login);
        }
    }

    private void Report()
    {
        List<Node> l; lock (_nodes) l = _nodes.ToList(); var up = l.Where(n => n.Client.Connected).ToList();
        Message = l.Count == 1 ? l[0].Text : $"{up.Count} di {l.Count} nodi collegati" + (up.Count > 0 ? $" ({string.Join(", ", up.Select(n => n.Host))})" : "");
        StatusChanged?.Invoke(up.Count > 0, Message);
    }

    public Task Send(string line)
    {
        ClusterClient? c; lock (_nodes) c = _nodes.FirstOrDefault(n => n.Client.Connected)?.Client;
        return c?.Send(line) ?? throw new Exception("Il DX cluster non è collegato");
    }

    private void Stop()
    {
        _cts?.Cancel(); _cts = null; List<Node> l; lock (_nodes) { l = _nodes.ToList(); _nodes.Clear(); }
        foreach (var n in l) n.Client.Dispose();
    }
    public void Disconnect() { bool was = Wanted; Stop(); Message = "Scollegato"; if (was) StatusChanged?.Invoke(false, Message); }
    public void Dispose() => Stop();
}
