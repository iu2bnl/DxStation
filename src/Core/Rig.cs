using System.Collections.Concurrent;
using System.Globalization;
using System.IO.Ports;
using System.Net.Sockets;
using System.Text;

namespace DxStation.Core;

/// <summary>Misuratori della radio. S in dB rispetto a S9, potenza in watt, ALC da 0 a 1.</summary>
public sealed record RigMeters(double? S = null, double? Watt = null, double? Swr = null, double? Alc = null, int? PowerSet = null);

/// <summary>Parametri della porta seriale del CAT. Baud 0 = cercato da solo.</summary>
public sealed record SerialOptions(string Port, int Baud = 0, int DataBits = 8, int StopBits = 1, string Handshake = "none", string Dtr = "", string Rts = "");

/// <summary>Porta su cui parla il CAT: di norma una COM, nelle prove una radio simulata.</summary>
public interface ICatPort : IDisposable
{
    void Write(string s);
    /// <summary>Una risposta, compreso il «;» finale. TimeoutException se la radio tace.</summary>
    string Read(int timeoutMs);
    void Flush();
    void Line(bool dtr, bool on);
}

public sealed class SerialCatPort : ICatPort
{
    private readonly SerialPort _p;
    public SerialCatPort(SerialOptions o, int baud)
    {
        if (o.Port.Length == 0) throw new Exception("Scegli la porta COM della radio");
        _p = new SerialPort(o.Port, baud, Parity.None, o.DataBits is 7 ? 7 : 8, o.StopBits is 2 ? StopBits.Two : StopBits.One)
        {
            Encoding = Encoding.ASCII, WriteTimeout = 500, ReadTimeout = 400, DtrEnable = o.Dtr == "high",
            Handshake = o.Handshake switch { "rts" => Handshake.RequestToSend, "xon" => Handshake.XOnXOff, _ => Handshake.None },
        };
        if (_p.Handshake != Handshake.RequestToSend) _p.RtsEnable = o.Rts == "high";
        try { _p.Open(); } catch (Exception ex) { _p.Dispose(); throw new Exception($"La porta {o.Port} non si apre: {ex.Message}"); }
    }
    public void Write(string s) => _p.Write(s);
    public string Read(int timeoutMs) { _p.ReadTimeout = timeoutMs; return _p.ReadTo(";") + ";"; }
    public void Flush() => _p.DiscardInBuffer();
    public void Line(bool dtr, bool on) { if (dtr) _p.DtrEnable = on; else _p.RtsEnable = on; }
    public void Dispose() { try { _p.Dispose(); } catch { } }
}

/// <summary>
/// Yaesu collegato direttamente via USB o seriale: FT-710 e gli altri modelli con lo stesso protocollo a 9 cifre
/// (FTDX10, FTDX101, FT-991A, FT-891). Ogni comando viene riletto: se la radio non l'ha eseguito si ottiene un errore.
/// </summary>
public sealed partial class YaesuCat : IDisposable
{
    public static readonly int[] Bauds = [38400, 4800, 115200, 19200, 9600];
    private static readonly Dictionary<string, string> Models = new()
    {
        ["0800"] = "FT-710", ["0761"] = "FTDX10", ["0681"] = "FTDX101D", ["0682"] = "FTDX101MP", ["0670"] = "FT-991A", ["0570"] = "FT-991", ["0135"] = "FT-891", ["0650"] = "FT-891",
    };
    private static readonly Dictionary<char, string> Modes = new()
    {
        ['1'] = "LSB", ['2'] = "USB", ['3'] = "CW", ['4'] = "FM", ['5'] = "AM", ['6'] = "RTTY", ['7'] = "CWR", ['8'] = "PKTLSB", ['9'] = "RTTYR",
        ['A'] = "PKTFM", ['B'] = "FMN", ['C'] = "PKTUSB", ['D'] = "AMN", ['E'] = "PSK", ['F'] = "PKTFMN",
    };
    // corrispondenza fra il valore letto (0-255) e la misura, per FT-710
    private static readonly (int, double)[] CalS = [(0, -54), (12, -48), (27, -42), (40, -36), (55, -30), (65, -24), (80, -18), (95, -12), (112, -6), (130, 0), (150, 10), (172, 20), (190, 30), (220, 40), (240, 50), (255, 60)];
    private static readonly (int, double)[] CalW = [(0, 0), (27, 5), (94, 25), (147, 50), (176, 75), (205, 100)];
    private static readonly (int, double)[] CalSwr = [(0, 1), (26, 1.2), (52, 1.5), (89, 2), (126, 3), (173, 4), (236, 5), (255, 25)];

    private readonly Func<int, ICatPort> _open; private readonly int _baud, _poll;
    private readonly object _io = new(); private readonly ManualResetEvent _stop = new(false);
    private ICatPort? _port; private int _lastBaud, _misses, _round; private char _vfo = '0'; private bool _hasVs = true, _tx, _offByUs;

    public double FreqMHz { get; private set; }
    public string Mode { get; private set; } = "";
    public bool Connected { get; private set; }
    public bool Split { get; private set; }
    public string Model { get; private set; } = "";
    public string Error { get; private set; } = "";
    public RigMeters Meters { get; private set; } = new();
    public int Baud => _lastBaud;
    public event Action? Changed;

    public YaesuCat(Func<int, ICatPort> open, int baud, double pollSeconds)
    {
        _open = open; _baud = baud; _poll = (int)(Math.Clamp(pollSeconds, 0.3, 99) * 1000);
        new Thread(Loop) { IsBackground = true, Name = "CAT Yaesu" }.Start();
    }

    /// <summary>Prova le velocità usuali e dice quale radio risponde, o null.</summary>
    public static (string Model, int Baud)? Probe(Func<int, ICatPort> open)
    {
        foreach (var b in Bauds)
        {
            using var p = open(b);
            if (Identify(p) is { } id) return (Models.GetValueOrDefault(id, "Yaesu " + id), b);
        }
        return null;
    }

    private static string? Identify(ICatPort p)
    {
        for (int i = 0; i < 2; i++)
            try
            {
                p.Flush(); p.Write("ID;"); var r = p.Read(300); int k = r.IndexOf("ID", StringComparison.Ordinal);
                if (k >= 0 && r.Length == k + 7 && r.Substring(k + 2, 4).All(char.IsDigit)) return r.Substring(k + 2, 4);
            }
            catch (TimeoutException) { }
        return null;
    }

    // ---------- collegamento e lettura ----------
    private void Loop()
    {
        do
        {
            bool ok = false;
            try { if (_port == null) Connect(); Poll(); ok = true; _misses = 0; }
            catch (Exception ex)
            {
                // un disturbo durante la trasmissione può far perdere una risposta: si chiude solo dopo tre di fila o se la porta è sparita
                if (_port != null && ex is TimeoutException && ++_misses < 3) ok = true;
                else Drop(ex is TimeoutException ? "La radio non risponde più" : ex.Message);
            }
            if (WaitHandle.WaitAny([_stop, _wake], ok ? (_tx || Watched ? Math.Min(_poll, 250) : _poll) : 3000) == 0) break;
        } while (true);
        lock (_io) { _port?.Dispose(); _port = null; }
    }

    private void Connect()
    {
        foreach (var b in _baud > 0 ? [_baud] : _lastBaud > 0 ? Bauds.OrderByDescending(x => x == _lastBaud).ToArray() : Bauds)
            lock (_io)
            {
                if (_stop.WaitOne(0)) return;
                var p = _open(b);
                if (Identify(p) is not { } id) { p.Dispose(); continue; }
                _port = p; _lastBaud = b; Model = Models.GetValueOrDefault(id, "Yaesu " + id); Error = ""; _round = 0; _hasVs = true; _offByUs = false; ForgetPanel(); return;
            }
        throw new Exception(_offByUs ? "Radio spenta" : "La radio non risponde: controlla che sia accesa, la porta (Enhanced COM Port) e la velocità CAT-1 nel menu");
    }

    private void Drop(string why)
    {
        if (_offByUs) why = "Radio spenta"; // spenta da qui: il silenzio non è un guasto
        lock (_io) { try { _port?.Dispose(); } catch { } _port = null; }
        bool was = Connected || Error != why; Connected = false; Error = why; Meters = new(); _misses = 0;
        if (was) Changed?.Invoke();
    }

    private void Poll()
    {
        var old = (FreqMHz, Mode, Connected, Split, Meters, Model);
        // un comando per volta: in mezzo può sempre passare il PTT
        if (_round % 4 == 0)
        {
            if (_hasVs && !_tx) try { _vfo = Ask("VS")[2] == '1' ? '1' : '0'; } catch (Exception ex) when (ex is RefusedException or TimeoutException) { _hasVs = false; _vfo = '0'; }
            try { Split = Ask("ST")[2] != '0'; } catch (RefusedException) { }
            try { Meters = Meters with { PowerSet = int.Parse(Ask("PC")[2..^1]) }; } catch (Exception ex) when (ex is RefusedException or FormatException) { }
        }
        _round++;
        lock (_io) FreqMHz = Hz(Ask(Vfo)) / 1e6;
        lock (_io) Mode = Modes.GetValueOrDefault(Ask("MD" + _vfo)[3], "");
        if (_tx) Meters = Meters with { S = null, Watt = Meter("RM5", CalW), Swr = Meter("RM6", CalSwr), Alc = Meter("RM4", [(0, 0), (255, 1)]) };
        else Meters = Meters with { S = Meter("SM0", CalS), Watt = null, Swr = null, Alc = null };
        Connected = FreqMHz > 0; Error = ""; PollPanel();
        if (old != (FreqMHz, Mode, Connected, Split, Meters, Model)) Changed?.Invoke();
    }

    private string Vfo => _vfo == '1' ? "FB" : "FA";
    private string OtherVfo => _vfo == '1' ? "FA" : "FB";
    private static long Hz(string r) => long.Parse(r[2..^1], CultureInfo.InvariantCulture);

    private double? Meter(string cmd, (int X, double Y)[] cal)
    {
        try
        {
            int v = int.Parse(Ask(cmd).Substring(3, 3));
            for (int i = 1; i < cal.Length; i++) if (v <= cal[i].X) return Math.Round(cal[i - 1].Y + (cal[i].Y - cal[i - 1].Y) * (v - cal[i - 1].X) / (cal[i].X - cal[i - 1].X), 2);
            return cal[^1].Y;
        }
        catch (Exception ex) when (ex is RefusedException or FormatException or ArgumentOutOfRangeException) { return null; }
    }

    private sealed class RefusedException(string cmd) : Exception($"la radio ha rifiutato il comando {cmd}");

    private string Ask(string cmd)
    {
        lock (_io)
            for (int i = 0; ; i++)
            {
                var p = _port ?? throw new Exception(Error.Length > 0 ? Error : "La radio non è collegata");
                try
                {
                    p.Flush(); p.Write(cmd + ";");
                    for (int k = 0; k < 6; k++)
                    {
                        var r = p.Read(400);
                        if (r.StartsWith(cmd[..2], StringComparison.Ordinal) && r.Length > cmd.Length + 1) return r;
                        if (r.EndsWith("?;")) throw new RefusedException(cmd);
                    }
                    throw new TimeoutException();
                }
                catch (TimeoutException) when (i == 0) { }
                catch (RefusedException) when (i == 0) { Thread.Sleep(30); }
            }
    }

    /// <summary>Invia un comando e rilegge finché la radio conferma.</summary>
    private string Do(string set, string ask, Func<string, bool> done, string what, int tries = 5)
    {
        lock (_io)
        {
            string r = "";
            for (int i = 0; i < tries; i++)
            {
                (_port ?? throw new Exception(Error.Length > 0 ? Error : "La radio non è collegata")).Write(set + ";");
                for (int k = 0; k < 3; k++) { r = Ask(ask); if (done(r)) return r; Thread.Sleep(20); }
            }
            throw new Exception($"la radio non ha {what}");
        }
    }

    // ---------- comandi ----------
    public void SetFreq(long hz)
    {
        lock (_io) { Do($"{Vfo}{hz:000000000}", Vfo, r => Hz(r) == hz, "accettato la frequenza"); FreqMHz = hz / 1e6; }
    }

    public void SetMode(string mode)
    {
        var c = Modes.FirstOrDefault(m => m.Value == mode).Key; if (c == 0) throw new Exception("Modo non gestito: " + mode);
        lock (_io) { Do($"MD{_vfo}{c}", "MD" + _vfo, r => r[3] == c, "cambiato modo"); Mode = mode; }
    }

    /// <summary>Frequenza e modo insieme. Al cambio di banda la radio richiama, anche con un attimo di ritardo, il modo usato l'ultima volta lì: si controlla e si corregge finché restano quelli chiesti.</summary>
    public void Tune(long hz, string mode)
    {
        var c = Modes.FirstOrDefault(m => m.Value == mode).Key; if (c == 0) throw new Exception("Modo non gestito: " + mode);
        for (int i = 0; i < 5; i++)
        {
            lock (_io) { SetFreq(hz); SetMode(mode); if (Hz(Ask(Vfo)) != hz) SetFreq(hz); }
            Thread.Sleep(250);
            lock (_io) if (Hz(Ask(Vfo)) == hz && Ask("MD" + _vfo)[3] == c) { FreqMHz = hz / 1e6; Mode = mode; return; }
        }
        throw new Exception("la radio non resta sulla frequenza e nel modo richiesti");
    }

    /// <summary>Trasmissione su un'altra frequenza con il VFO B, oppure null per tornare in simplex.</summary>
    public void SetSplit(long? txHz)
    {
        lock (_io)
        {
            if (txHz is { } hz)
            {
                Do($"{OtherVfo}{hz:000000000}", OtherVfo, r => Hz(r) == hz, "accettato la frequenza del VFO B");
                char o = _vfo == '1' ? '0' : '1', c = Ask("MD" + _vfo)[3];
                Do($"MD{o}{c}", "MD" + o, r => r[3] == c, "cambiato il modo del VFO B: usa lo split «Fake It»");
                if (!Split) Do("ST1", "ST", r => r[2] != '0', "attivato lo split");
                Split = true;
            }
            else { Do("ST0", "ST", r => r[2] == '0', "disattivato lo split"); Split = false; }
        }
    }

    public void SetPtt(bool on)
    {
        lock (_io)
        {
            if (on) { _tx = true; try { Do("TX1", "TX", r => r[2] != '0', "avviato la trasmissione", 2); } catch { try { _port?.Write("TX0;"); } catch { } _tx = false; throw; } }
            else { Do("TX0", "TX", r => r[2] == '0', "smesso di trasmettere"); _tx = false; }
        }
    }

    /// <summary>Linea RTS o DTR della stessa porta del CAT.</summary>
    public void Line(bool dtr, bool on) { lock (_io) { (_port ?? throw new Exception("La radio non è collegata")).Line(dtr, on); _tx = on; } }

    /// <summary>Tasto CW sulla porta del CAT: non aspetta le risposte della radio, o i segni verrebbero storti.</summary>
    public void KeyLine(bool dtr, bool on) => (_port ?? throw new Exception("La radio non è collegata")).Line(dtr, on);

    /// <summary>Dice che si sta trasmettendo anche se il PTT passa da un'altra porta: serve a leggere i misuratori giusti.</summary>
    public void NoteTx(bool on) => _tx = on;

    /// <summary>Accende o spegne la radio. Per l'accensione Yaesu chiede il comando due volte, a più di un secondo di distanza.</summary>
    public void Power(bool on)
    {
        if (!on) { lock (_io) { (_port ?? throw new Exception("La radio non è collegata")).Write("PS0;"); _offByUs = true; Thread.Sleep(100); Drop("Radio spenta"); } return; }
        if (Connected) return;
        lock (_io)
        {
            int b = _baud > 0 ? _baud : _lastBaud > 0 ? _lastBaud : Bauds[0];
            using var p = _port ?? _open(b); _port = null; _offByUs = false;
            p.Write("PS1;"); Thread.Sleep(1200); p.Write("PS1;"); Thread.Sleep(100);
        }
    }

    public void Dispose() { _stop.Set(); lock (_io) { try { _port?.Dispose(); } catch { } _port = null; } Connected = false; }
}

/// <summary>Controllo della radio: Yaesu diretto, Hamlib rigctld (rete) oppure OmniRig.</summary>
public sealed partial class RigClient : IDisposable
{
    private CancellationTokenSource? _cts; private YaesuCat? _y; private bool _omni; private string _serial = "";
    private string _host = "127.0.0.1"; private int _port = 4532; private volatile int _gen; private volatile bool _tx; private bool _noMeters;
    private double _freq; private string _mode = "", _error = ""; private bool _conn, _split; private RigMeters _meters = new();

    public double FreqMHz => _y?.FreqMHz ?? _freq;
    public string Mode => _y?.Mode ?? _mode;
    public bool Connected => _y?.Connected ?? _conn;
    public bool Split => _y?.Split ?? _split;
    public string Error => _y?.Error ?? _error;
    public string Model => _y?.Model ?? (_omni ? "OmniRig" : "rigctld");
    public int Baud => _y?.Baud ?? 0;
    public RigMeters Meters => _y?.Meters ?? _meters;
    /// <summary>Porta COM in uso dal CAT, vuota se non ce n'è una.</summary>
    public string SerialPort => _y != null ? _serial : "";
    public event Action? Changed;

    // ---------- Yaesu ----------
    public void StartYaesu(Func<int, ICatPort> open, string portName, int baud, double poll)
    {
        Stop(); _serial = portName;
        _y = new YaesuCat(open, baud, poll); _y.Changed += () => Changed?.Invoke();
    }

    // ---------- rigctld ----------
    public void Start(string host, int port, double poll = 2)
    {
        Stop(); _omni = false; _noMeters = false; _host = host; _port = port;
        var cts = _cts = new CancellationTokenSource();
        _ = Task.Run(async () =>
        {
            while (!cts.IsCancellationRequested)
            {
                try
                {
                    int gen = _gen;
                    var f = await Command("f"); var m = await Command("m");
                    var freq = Geo.ParseDouble(f.Split('\n')[0]) / 1e6; var mode = m.Split('\n')[0].Trim();
                    var met = await ReadMeters();
                    if (gen == _gen) // altrimenti la frequenza è appena stata cambiata da noi e la lettura è vecchia
                    {
                        bool changed = !_conn || Math.Abs(freq - _freq) > 1e-7 || mode != _mode || met != _meters;
                        _conn = freq > 0; _freq = freq; _mode = mode; _meters = met; _error = "";
                        if (changed) Changed?.Invoke();
                    }
                }
                catch (Exception ex) { _error = "rigctld non risponde: " + ex.Message; if (_conn) { _conn = false; _meters = new(); Changed?.Invoke(); } }
                try { await Task.Delay((int)(Math.Clamp(poll, 0.3, 99) * 1000), cts.Token); } catch { break; }
            }
        });
    }

    private async Task<RigMeters> ReadMeters()
    {
        if (_noMeters) return new();
        async Task<double?> L(string n) { var r = (await Command("l " + n)).Split('\n')[0].Trim(); return r.StartsWith("RPRT") || !double.TryParse(r, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? null : Math.Round(v, 2); }
        try
        {
            if (_tx) return new(null, await L("RFPOWER_METER_WATTS"), await L("SWR"), await L("ALC"));
            var s = await L("STRENGTH"); if (s == null) _noMeters = true; return new(s);
        }
        catch { return new(); }
    }

    private async Task<string> Command(string cmd)
    {
        using var tcp = new TcpClient();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        await tcp.ConnectAsync(_host, _port, cts.Token);
        var s = tcp.GetStream();
        await s.WriteAsync(Encoding.ASCII.GetBytes(cmd + "\n"), cts.Token);
        var buf = new byte[256];
        int n = await s.ReadAsync(buf, cts.Token);
        return Encoding.ASCII.GetString(buf, 0, n);
    }

    private async Task Set(string cmd, string what)
    {
        var r = await Command(cmd); _gen++;
        if (!r.Contains("RPRT 0")) throw new Exception($"la radio ha rifiutato {what} ({r.Trim()})");
    }

    // ---------- comandi ----------
    public async Task SetFreq(double mhz)
    {
        long hz = (long)Math.Round(mhz * 1e6);
        if (_y is { } y) { await Task.Run(() => y.SetFreq(hz)); return; }
        if (_omni) await Omni(r => r.SetSimplexMode((int)hz), false); else await Set("F " + hz.ToString(CultureInfo.InvariantCulture), "la frequenza");
        _gen++; _freq = hz / 1e6;
    }

    /// <summary>Modo con i nomi di Hamlib: USB oppure PKTUSB (dati).</summary>
    public async Task SetMode(string mode)
    {
        if (_y is { } y) { await Task.Run(() => y.SetMode(mode)); return; }
        if (_omni) await Omni(r => r.Mode = mode == "USB" ? 0x02000000 : 0x08000000, false); else await Set($"M {mode} 0", "il modo");
        _gen++; _mode = _omni ? (mode == "USB" ? "USB" : "DATA") : mode;
    }

    /// <summary>Frequenza e, se indicato, modo. Il modo si manda sempre: quello letto prima vale per la banda di prima.</summary>
    public async Task Tune(double mhz, string mode)
    {
        if (mode.Length == 0) { await SetFreq(mhz); return; }
        if (_y is { } y) { await Task.Run(() => y.Tune((long)Math.Round(mhz * 1e6), mode)); return; }
        await SetFreq(mhz); await SetMode(mode); await SetFreq(mhz); // cambiando modo certe radio spostano la frequenza
    }

    /// <summary>Split con il secondo VFO (frequenza di trasmissione in MHz), oppure null per toglierlo.</summary>
    public async Task SetSplit(double? txMHz)
    {
        long? hz = txMHz is { } m ? (long)Math.Round(m * 1e6) : null;
        if (_y is { } y) { await Task.Run(() => y.SetSplit(hz)); return; }
        long rx = (long)Math.Round(_freq * 1e6);
        if (_omni) await Omni(r => { if (hz is { } t) r.SetSplitMode((int)rx, (int)t); else r.SetSimplexMode((int)rx); }, false);
        else if (hz is { } t) { if (!_split) await Set("S 1 VFOB", "lo split"); await Set("I " + t.ToString(CultureInfo.InvariantCulture), "la frequenza di trasmissione"); }
        else await Set("S 0 VFOA", "la fine dello split");
        _split = hz != null;
    }

    /// <summary>Trasmissione (vero) o ricezione (falso). Dà errore se la radio non conferma. source: «data», «mic» o vuoto, solo per rigctld.</summary>
    public async Task SetPtt(bool on, string source = "")
    {
        if (_y is { } y) { await Task.Run(() => y.SetPtt(on)); return; }
        _tx = on;
        if (_omni) { await Omni(r => r.Tx = on ? 0x00400000 : 0x00200000, on); return; }
        var res = await Command(on ? source switch { "data" => "T 3", "mic" => "T 2", _ => "T 1" } : "T 0");
        if (!res.Contains("RPRT 0")) throw new Exception("la radio ha rifiutato il comando di trasmissione (" + res.Trim() + ")");
    }

    public void NoteTx(bool on) { _tx = on; _y?.NoteTx(on); }
    public void KeyLine(bool dtr, bool on) => (_y ?? throw new Exception("La radio non è collegata")).KeyLine(dtr, on);
    public void Line(bool dtr, bool on) => (_y ?? throw new Exception("La radio non è collegata")).Line(dtr, on);

    public async Task Power(bool on)
    {
        if (_y is { } y) { await Task.Run(() => y.Power(on)); return; }
        if (_omni) throw new Exception("OmniRig non può accendere o spegnere la radio");
        await Set("\\set_powerstat " + (on ? 1 : 0), on ? "l'accensione" : "lo spegnimento");
    }

    // ---------- OmniRig (automazione COM) ----------
    private sealed record Job(Action<dynamic> Act, bool Perishable, TaskCompletionSource Done);
    private readonly ConcurrentQueue<Job> _jobs = new();
    private readonly AutoResetEvent _wake = new(false);

    private async Task Omni(Action<dynamic> act, bool perishable)
    {
        var j = new Job(act, perishable, new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously));
        _jobs.Enqueue(j); _wake.Set();
        try { await j.Done.Task.WaitAsync(TimeSpan.FromSeconds(3)); } catch (TimeoutException) { j.Done.TrySetCanceled(); throw new Exception("OmniRig non risponde"); }
    }

    public static string OmniRigMode(int mode) => mode switch
    {
        0x00800000 or 0x01000000 => "CW", 0x02000000 => "USB", 0x04000000 => "LSB",
        0x08000000 or 0x10000000 => "DATA", 0x20000000 => "AM", 0x40000000 => "FM", _ => "",
    };

    /// <summary>Legge frequenza e modo da OmniRig (Rig1 o Rig2). OmniRig deve essere installato e configurato.</summary>
    public void StartOmniRig(int rigNo, double poll = 1.5)
    {
        Stop(); _omni = true;
        var cts = _cts = new CancellationTokenSource();
        var th = new Thread(() =>
        {
            dynamic? omni = null;
            while (!cts.IsCancellationRequested)
            {
                try
                {
                    if (omni == null)
                    {
                        var t = Type.GetTypeFromProgID("OmniRig.OmniRigX") ?? throw new InvalidOperationException("OmniRig non installato");
                        omni = Activator.CreateInstance(t);
                    }
                    dynamic rig = rigNo == 2 ? omni!.Rig2 : omni!.Rig1;
                    while (_jobs.TryDequeue(out var j))
                    {
                        // un comando «trasmetti» scaduto non va più eseguito; gli altri sempre
                        if (j.Perishable && j.Done.Task.IsCompleted) continue;
                        try { j.Act(rig); j.Done.TrySetResult(); } catch (Exception ex) { j.Done.TrySetException(new Exception(ex.Message)); throw; }
                    }
                    int gen = _gen, status = (int)rig.Status; // 4 = ST_ONLINE
                    long hz = Convert.ToInt64(rig.Freq);
                    if (hz == 0) hz = Convert.ToInt64(rig.FreqA);
                    var mode = OmniRigMode((int)rig.Mode); double freq = hz / 1e6; bool online = status == 4 && hz > 0;
                    if (gen == _gen)
                    {
                        bool changed = online != _conn || Math.Abs(freq - _freq) > 1e-7 || mode != _mode;
                        _conn = online; _freq = freq; _mode = mode; _error = online ? "" : "OmniRig non vede la radio: controlla le sue impostazioni";
                        if (changed) Changed?.Invoke();
                    }
                }
                catch (Exception ex)
                {
                    omni = null; _error = ex.Message;
                    if (_conn) { _conn = false; Changed?.Invoke(); }
                }
                WaitHandle.WaitAny([cts.Token.WaitHandle, _wake], omni == null ? 5000 : (int)(Math.Clamp(poll, 0.3, 99) * 1000));
            }
        }) { IsBackground = true, Name = "OmniRig" };
        if (OperatingSystem.IsWindows()) th.SetApartmentState(ApartmentState.STA);
        th.Start();
    }

    public void Stop()
    {
        try { _cts?.Cancel(); } catch { }
        _cts = null; _y?.Dispose(); _y = null; _conn = false; _split = false; _tx = false; _error = ""; _meters = new(); _serial = "";
    }
    public void Dispose() => Stop();
}
