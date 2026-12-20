using DxStation.Core.Digital;

/// <summary>Etere simulato: ogni stazione sente il rumore e le altre stazioni, ma solo mentre il loro PTT è premuto.</summary>
sealed class Air(double snr, double delay = 0)
{
    public sealed class Station(string name) { public string Name = name; public volatile bool Ptt; public int Keys; public double OnAt, OffAt, MaxOn; public bool FailOn, FailOff; }
    private sealed record Burst(Station From, float[] X, int Rate, double At) { public volatile bool Cut; public double CutAt = double.MaxValue; public Func<float> Gain = () => 1; }
    private readonly List<Burst> _b = new();

    public IAudioSource Source(Station me) => new Src(this, me);
    public IAudioSink Sink(Station me) => new Snk(this, me);
    public IPtt Ptt(Station me) => new P(me);

    private sealed class P(Station s) : IPtt
    {
        public void Set(bool on)
        {
            if (on && s.FailOn || !on && s.FailOff) throw new Exception("radio muta");
            if (on && !s.Ptt) { s.Keys++; s.OnAt = TxEngine.Now(); } else if (!on && s.Ptt) { s.OffAt = TxEngine.Now(); s.MaxOn = Math.Max(s.MaxOn, s.OffAt - s.OnAt); }
            s.Ptt = on;
        }
        public void Dispose() { }
    }

    private sealed class Snk(Air air, Station me) : IAudioSink
    {
        private Burst? _mine; public int Rate => 48000; public event Action<string>? Failed { add { } remove { } }
        public void Play(float[] mono, double at, Func<float> gain) { _mine = new Burst(me, mono, Rate, at) { Gain = gain }; lock (air._b) { air._b.RemoveAll(b => b.At < at - 40); air._b.Add(_mine); } }
        public void Dispose() { if (_mine != null) { _mine.CutAt = Math.Min(_mine.CutAt, TxEngine.Now()); _mine = null; } }
    }

    private sealed class Src(Air air, Station me) : IAudioSource
    {
        private Timer? _t; private double _t0; private long _n; private readonly Random _r = new(me.Name.GetHashCode());
        private readonly double _amp = Math.Sqrt(2 * Math.Pow(10, air.Snr / 10) * 2500 / 6000);
        public int Rate => 12000; public event Action<float[]>? Data; public event Action<string>? Failed { add { } remove { } }
        public void Start() { _t0 = TxEngine.Now(); _t = new Timer(_ => Pump(), null, 40, 40); }
        private void Pump()
        {
            lock (_r)
            {
                int n = (int)((TxEngine.Now() - _t0) * 12000 - _n); if (n <= 0) return;
                var x = new float[n]; Burst[] bs; lock (air._b) bs = air._b.Where(b => b.From != me && b.From.Ptt).ToArray();
                for (int i = 0; i < n; i++)
                {
                    double t = _t0 + (_n + i) / 12000.0 - air.Delay, v = Math.Sqrt(-2 * Math.Log(1 - _r.NextDouble())) * Math.Cos(2 * Math.PI * _r.NextDouble());
                    foreach (var b in bs) { long k = (long)((t - b.At) * b.Rate); if (k >= 0 && k < b.X.Length && t < b.CutAt) v += _amp * b.X[k]; }
                    x[i] = (float)(0.02 * v);
                }
                _n += n; Data?.Invoke(x);
            }
        }
        public void Dispose() => _t?.Dispose();
    }
    private double Snr => snr; private double Delay => delay;
}

/// <summary>Stazione completa (ricevitore, sequenza, trasmettitore) collegata all'etere simulato.</summary>
sealed class AirStation : IDisposable
{
    public readonly Air.Station Radio; public readonly Receiver Rx = new(); public readonly TxEngine Tx; public readonly List<FtxQso> Log = new(); public readonly List<string> Notes = new();
    public AirStation(Air air, string call, string grid, FtxMode m, double freq)
    {
        Radio = new Air.Station(call); Tx = new TxEngine(Rx) { OpenSink = () => air.Sink(Radio), OpenPtt = () => air.Ptt(Radio), Freq = freq, Gain = 1 };
        Tx.Seq.SetStation(call, grid); Tx.Seq.Completed += q => { lock (Log) Log.Add(q); }; Tx.Notice += (k, t) => { lock (Notes) Notes.Add(t); };
        Rx.Start(air.Source(Radio), m);
    }
    public void Dispose() { Tx.Dispose(); Rx.Dispose(); }
}

static class QsoCheck
{
    /// <summary>Stazione di prova che chiama CQ su un'uscita audio di Windows e la riascolta: l'altra stazione è l'app vera. Dura al massimo 50 secondi.</summary>
    public static int Live(FtxMode m, string device)
    {
        var d = WasapiSource.Devices().First(x => x.Output && x.Name.Contains(device, StringComparison.OrdinalIgnoreCase)); using var rx = new Receiver(); bool done = false;
        using var tx = new TxEngine(rx) { OpenSink = () => new WasapiSink(d.Id), Freq = 1700, Gain = 0.01f }; tx.Seq.SetStation("K1XYZ", "FN42");
        tx.Seq.Completed += q => { done = true; Console.WriteLine("a log: " + q); }; tx.Notice += (k, t) => Console.WriteLine(t); rx.Decoded += (x, t, _) => Console.WriteLine($"{t:HH:mm:ss} {x.Snr} dB DT {x.Dt:0.00} {x.Freq} Hz {x.Message}");
        rx.Start(new WasapiSource(d.Id, "left"), m); tx.CallCq(); double t0 = TxEngine.Now(); while (TxEngine.Now() - t0 < 50 && !(done && !tx.Armed)) Thread.Sleep(50);
        return done ? 0 : 1;
    }

    /// <summary>Due stazioni complete fanno un QSO in tempo reale: una chiama CQ, l'altra risponde.</summary>
    public static int Run(FtxMode m, double snr)
    {
        Console.WriteLine($"QSO {m.Name} simulato, segnali a {snr} dB");
        var air = new Air(snr, 0.05); using var a = new AirStation(air, "IK1ABC", "JN45", m, 1200); using var b = new AirStation(air, "K1XYZ", "FN42", m, 1700);
        bool called = false; double t0 = TxEngine.Now();
        b.Rx.Decoded += (d, t, _) => { if (!called && d.Message.StartsWith("CQ IK1ABC")) { called = true; b.Tx.Call(d.Message, "IK1ABC", d.Snr, (t - DateTime.UnixEpoch).TotalSeconds); } };
        a.Rx.Decoded += (d, t, _) => Console.WriteLine($"  {t:HH:mm:ss} A riceve {d.Snr,3} dB DT {d.Dt:0.00} {d.Freq:0} Hz  {d.Message}");
        b.Rx.Decoded += (d, t, _) => Console.WriteLine($"  {t:HH:mm:ss} B riceve {d.Snr,3} dB DT {d.Dt:0.00} {d.Freq:0} Hz  {d.Message}");
        a.Tx.Parity = (int)(Math.Floor(TxEngine.Now() / m.Slot) + 1) % 2; a.Tx.CallCq();
        while (TxEngine.Now() - t0 < m.Slot * 14 && (a.Tx.Armed || b.Tx.Armed || !called)) Thread.Sleep(50);
        Thread.Sleep(200); int bad = 0;
        void Want(bool ok, string s) { Console.WriteLine((ok ? "  ok   " : "  NO   ") + s); if (!ok) bad++; }
        Want(a.Log.Count == 1 && a.Log[0].Call == "K1XYZ" && a.Log[0].Grid == "FN42", "A ha a log K1XYZ FN42"); Want(b.Log.Count == 1 && b.Log[0].Call == "IK1ABC", "B ha a log IK1ABC");
        Want(a.Log.Count == 1 && b.Log.Count == 1 && a.Log[0].Sent == b.Log[0].Rcvd && a.Log[0].Rcvd == b.Log[0].Sent, "rapporti uguali dalle due parti");
        Want(!a.Tx.Armed && !b.Tx.Armed && !a.Radio.Ptt && !b.Radio.Ptt, "trasmissione finita e PTT rilasciati"); Want(Math.Max(a.Radio.MaxOn, b.Radio.MaxOn) < m.Duration + 0.8, $"PTT premuto al massimo {Math.Max(a.Radio.MaxOn, b.Radio.MaxOn):0.00} s");
        Console.WriteLine($"  durata {TxEngine.Now() - t0:0} s, trasmissioni {a.Radio.Keys}+{b.Radio.Keys}; avvisi: {string.Join(" | ", a.Notes.Concat(b.Notes))}");
        return bad;
    }
}
