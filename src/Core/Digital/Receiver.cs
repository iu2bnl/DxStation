using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace DxStation.Core.Digital;

public sealed record AudioDevice(string Id, string Name, bool Output);

/// <summary>Sorgente di audio mono. Data consegna i campioni (-1..1) alla frequenza Rate.</summary>
public interface IAudioSource : IDisposable
{
    int Rate { get; }
    /// <summary>La sorgente tace del tutto quando non c'è audio (riascolto del PC): le pause vanno misurate con precisione.</summary>
    bool Pauses => false;
    event Action<float[]>? Data;
    event Action<string>? Failed;
    void Start();
}

/// <summary>Scheda audio di Windows: un ingresso, oppure ciò che il PC sta riproducendo ("loopback").</summary>
public sealed class WasapiSource : IAudioSource
{
    private readonly WasapiCapture _cap;
    private readonly int _channel; // 0 sinistro, 1 destro, 2 media
    private volatile bool _closing;
    public int Rate { get; }
    public bool Pauses => _cap is WasapiLoopbackCapture;
    public event Action<float[]>? Data;
    public event Action<string>? Failed;

    public static List<AudioDevice> Devices()
    {
        var l = new List<AudioDevice>();
        using var e = new MMDeviceEnumerator();
        foreach (var (flow, output) in new[] { (DataFlow.Capture, false), (DataFlow.Render, true) })
            foreach (var d in e.EnumerateAudioEndPoints(flow, DeviceState.Active)) using (d) l.Add(new AudioDevice(d.ID, d.FriendlyName, output));
        return l;
    }

    // la definizione di NAudio non ripete i metodi di IAudioClient e chiamerebbe quelli sbagliati
    [System.Runtime.InteropServices.ComImport, System.Runtime.InteropServices.Guid("726778CD-F60A-4EDA-82DE-E47610CD78AA"), System.Runtime.InteropServices.InterfaceType(System.Runtime.InteropServices.ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioClient2
    {
        void Initialize(); void GetBufferSize(); void GetStreamLatency(); void GetCurrentPadding(); void IsFormatSupported(); void GetMixFormat(); void GetDevicePeriod(); void Start(); void Stop(); void Reset(); void SetEventHandle(); void GetService();
        void IsOffloadCapable();
        [System.Runtime.InteropServices.PreserveSig] int SetClientProperties(IntPtr properties);
    }

    /// <summary>L'audio arriva senza gli effetti di Windows.</summary>
    public bool Raw { get; }

    /// <summary>
    /// Chiede l'audio senza elaborazioni. Windows tratta la scheda della radio come un microfono e può agganciarle la «pulizia della voce»,
    /// che spegne il fruscio e con lui i segnali deboli. Se la scheda non lo permette si resta all'audio normale.
    /// </summary>
    private static bool AskRaw(WasapiCapture cap)
    {
        const System.Reflection.BindingFlags F = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
        var mem = System.Runtime.InteropServices.Marshal.AllocHGlobal(16);
        try
        {
            var client = typeof(WasapiCapture).GetField("audioClient", F)?.GetValue(cap);
            if (client?.GetType().GetField("audioClientInterface", F)?.GetValue(client) is not IAudioClient2 c2) return false;
            // AudioClientProperties: dimensione, niente offload, categoria «altro», opzione RAW
            int[] v = [16, 0, 0, 1]; System.Runtime.InteropServices.Marshal.Copy(v, 0, mem, 4); return c2.SetClientProperties(mem) >= 0;
        }
        catch { return false; }
        finally { System.Runtime.InteropServices.Marshal.FreeHGlobal(mem); }
    }

    public WasapiSource(string id, string channel, bool raw = true)
    {
        using var e = new MMDeviceEnumerator();
        MMDevice d;
        try
        {
            d = id.Length > 0 ? e.GetDevice(id) : e.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Console);
            if (d.State != DeviceState.Active) throw new InvalidOperationException();
        }
        catch { throw new Exception(id.Length > 0 ? "L'ingresso audio scelto non è collegato: scegline un altro" : "Nessun ingresso audio collegato al PC"); }
        _cap = d.DataFlow == DataFlow.Render ? new WasapiLoopbackCapture(d) : new WasapiCapture(d, false, 60);
        Raw = raw && d.DataFlow == DataFlow.Capture && AskRaw(_cap);
        Rate = _cap.WaveFormat.SampleRate; _channel = channel switch { "right" => 1, "both" => 2, _ => 0 };
        _cap.DataAvailable += OnData;
        _cap.RecordingStopped += (_, a) => { if (!_closing) Failed?.Invoke(a.Exception?.Message ?? "la scheda audio si è fermata"); };
    }

    private void OnData(object? s, WaveInEventArgs a)
    {
        var f = _cap.WaveFormat; int ch = f.Channels, size = f.BlockAlign, bytes = f.BitsPerSample / 8, n = a.BytesRecorded / size;
        if (n == 0) return;
        bool flt = f.Encoding == WaveFormatEncoding.IeeeFloat || (f is WaveFormatExtensible x && x.SubFormat == NAudio.Dmo.AudioMediaSubtypes.MEDIASUBTYPE_IEEE_FLOAT);
        float Read(int o) => flt ? BitConverter.ToSingle(a.Buffer, o) : bytes switch
        {
            2 => BitConverter.ToInt16(a.Buffer, o) / 32768f,
            3 => (a.Buffer[o] << 8 | a.Buffer[o + 1] << 16 | a.Buffer[o + 2] << 24) / 2147483648f,
            _ => BitConverter.ToInt32(a.Buffer, o) / 2147483648f,
        };
        var r = new float[n]; int c = Math.Min(_channel, ch - 1);
        for (int i = 0; i < n; i++) r[i] = _channel == 2 && ch > 1 ? (Read(i * size) + Read(i * size + bytes)) / 2 : Read(i * size + c * bytes);
        Data?.Invoke(r);
    }

    public void Start() => _cap.StartRecording();
    public void Dispose() { _closing = true; try { _cap.StopRecording(); } catch { } try { _cap.Dispose(); } catch { } }
}

/// <summary>Porta l'audio a 12 kHz con un filtro passa-basso a 5 kHz, per qualsiasi frequenza di partenza.</summary>
public sealed class Resampler
{
    private const int Half = 24; // mezza lunghezza del filtro, in campioni a 12 kHz
    private readonly double _step; private readonly int _taps; private readonly float[] _h; private const int Phases = 256;
    private float[] _buf = []; private double _pos;

    public Resampler(int rate)
    {
        _step = rate / 12000.0; double r = Math.Max(1, _step); _taps = (int)(2 * Half * r) + 1; _h = new float[(Phases + 1) * _taps];
        double fc = 5400 / (double)rate; if (rate < 12000) fc = 0.45;
        for (int p = 0; p <= Phases; p++)
        {
            double sum = 0;
            for (int i = 0; i < _taps; i++)
            {
                double t = i - (_taps - 1) / 2.0 - (double)p / Phases, u = t / ((_taps + 1) / 2.0);
                double v = Math.Abs(u) >= 1 ? 0 : (Math.Abs(t) < 1e-9 ? 2 * fc : Math.Sin(2 * Math.PI * fc * t) / (Math.PI * t)) * (0.42 + 0.5 * Math.Cos(Math.PI * u) + 0.08 * Math.Cos(2 * Math.PI * u));
                _h[p * _taps + i] = (float)v; sum += v;
            }
            for (int i = 0; i < _taps; i++) _h[p * _taps + i] /= (float)sum;
        }
    }

    public float[] Run(float[] x)
    {
        var b = new float[_buf.Length + x.Length]; _buf.CopyTo(b, 0); x.CopyTo(b, _buf.Length);
        var o = new List<float>((int)(x.Length / _step) + 2);
        while ((int)_pos + _taps <= b.Length)
        {
            int i = (int)_pos, p = (int)((_pos - i) * Phases + 0.5); float s = 0;
            for (int k = 0; k < _taps; k++) s += b[i + k] * _h[p * _taps + k];
            o.Add(s); _pos += _step;
        }
        int used = Math.Min((int)_pos, b.Length); _buf = b[used..]; _pos -= used;
        return o.ToArray();
    }
}

/// <summary>Riceve l'audio, lo allinea all'ora UTC, calcola il waterfall e decodifica ogni intervallo di trasmissione.</summary>
public sealed class Receiver : IDisposable
{
    public const int WfBins = 2048;            // punti del waterfall, da 0 a WfMaxHz
    public const double WfMaxHz = 4000;
    private const int RingLen = 12000 * 40, WfWin = 4096, WfFft = 8192, WfHop = 1440;

    private IAudioSource? _src; private Resampler _rs = new(48000);
    private readonly float[] _ring = new float[RingLen];
    private long _count;                        // campioni a 12 kHz ricevuti finora
    private readonly Queue<(long N, double T)> _clock = new();
    private double _t0;                         // ora UTC (secondi) del campione 0
    private readonly object _sync = new();
    private Timer? _timer; private long _lastSlot = long.MinValue, _partSlot = long.MinValue, _seenSlot = long.MinValue; private int _part, _partMs;
    private readonly Dictionary<string, double> _seen = new(); // messaggi già mostrati nell'intervallo in corso
    private int _busy; private long _wfNext;
    /// <summary>Vero se la radio ha un filtro stretto (modi RTTY e CW): il waterfall prende il fondo dentro il filtro.</summary>
    public bool Narrow { get; set; }
    private readonly float[] _floor = new float[16]; private float _floorMed; private double _rms, _peak; private DateTime _lastData;
    private readonly CallHashes _hashes = new();
    private readonly Dictionary<string, double> _recent = new();
    private CancellationTokenSource? _cts;

    public FtxMode Mode { get; private set; } = FtxMode.Ft8;
    public double MinFreq { get; set; } = 200;
    public double MaxFreq { get; set; } = 3500;
    public Func<string, bool>? KnownCall { get; set; }
    internal CallHashes Hashes => _hashes;
    /// <summary>Durante un QSO si decodifica appena i segnali finiscono, per poter rispondere nell'intervallo seguente.</summary>
    public bool Early { get; set; }
    public bool Busy => _busy != 0;
    /// <summary>Finestre da non decodificare (inizio, fine): quelle in cui si sta trasmettendo.</summary>
    public Func<double, double, bool>? SkipWindow { get; set; }
    public bool Running => _src != null;
    /// <summary>Falso: solo livello e waterfall, senza cercare messaggi (ascolto dalla pagina Radio).</summary>
    public bool Decode { get; init; } = true;
    public double LevelDb { get; private set; } = -120;
    public bool Clipping { get; private set; }
    public int LastMs { get; private set; }
    public int LastCount { get; private set; }
    /// <summary>Inizio (secondi Unix) dell'intervallo decodificato per ultimo: con il PC lento resta indietro rispetto all'orologio.</summary>
    public double LastStart { get; private set; }
    /// <summary>L'audio arriva davvero (falso se la scheda tace da più di 2 secondi).</summary>
    public bool HasAudio => Running && (DateTime.UtcNow - _lastData).TotalSeconds < 2;

    /// <summary>Tutto l'audio ricevuto, a 12 kHz.</summary>
    public event Action<float[]>? Audio;
    /// <summary>Una riga di waterfall: un byte per punto (0 = rumore di fondo).</summary>
    public event Action<byte[]>? Line;
    /// <summary>Messaggio decodificato, con l'ora UTC di inizio dell'intervallo.</summary>
    public event Action<FtxDecode, DateTime, FtxMode>? Decoded;
    public event Action<string>? Failed;
    /// <summary>Audio a 12 kHz di un intervallo appena decodificato, con l'ora di inizio e il numero di messaggi.</summary>
    public event Action<float[], DateTime, FtxMode, int>? SlotAudio;
    /// <summary>Fine di un intervallo: numero di messaggi e millisecondi impiegati.</summary>
    public event Action? SlotDone;

    public void Start(IAudioSource src, FtxMode mode)
    {
        Stop();
        lock (_sync) { _count = 0; _clock.Clear(); _t0 = 0; _wfNext = WfWin; _floor[0] = float.NaN; Array.Clear(_ring); _recent.Clear(); _seen.Clear(); _lastSlot = _partSlot = _seenSlot = long.MinValue; _part = _partMs = 0; }
        Mode = mode; _rs = new Resampler(src.Rate); _cts = new CancellationTokenSource();
        src.Data += OnData; src.Failed += m => { Stop(); Failed?.Invoke(m); };
        _src = src; _lastData = DateTime.UtcNow;
        try { src.Start(); } catch { Stop(); throw; }
        if (Decode) _timer = new Timer(_ => Tick(), null, 100, 50);
    }

    public void SetMode(FtxMode m) { lock (_sync) { Mode = m; _lastSlot = _partSlot = _seenSlot = long.MinValue; _partMs = 0; _recent.Clear(); _seen.Clear(); } }

    public void Stop()
    {
        _timer?.Dispose(); _timer = null; _cts?.Cancel();
        var s = _src; _src = null;
        if (s != null) { s.Data -= OnData; s.Dispose(); }
        LevelDb = -120;
    }

    private int SeenIn(double start, FtxMode m) { lock (_seen) return _seenSlot == (long)Math.Round(start / m.Slot) ? _seen.Count : 0; }

    private static double Now() => (DateTime.UtcNow - DateTime.UnixEpoch).TotalSeconds;

    private void OnData(float[] raw)
    {
        double arrival = Now(), e = 0, pk = 0;
        foreach (var v in raw) { e += v * (double)v; pk = Math.Max(pk, Math.Abs(v)); }
        var x = _rs.Run(raw); _lastData = DateTime.UtcNow;
        List<byte[]>? lines = null;
        lock (_sync)
        {
            _rms = 0.9 * _rms + 0.1 * e / raw.Length; _peak = Math.Max(pk, _peak * 0.97); Clipping = _peak > 0.98; LevelDb = 10 * Math.Log10(_rms + 1e-12);
            // Buco nell'audio (loopback in silenzio, scheda in pausa): si riempie di zeri per restare allineati all'ora
            if (_clock.Count > 0)
            {
                double gap = arrival - (_t0 + (_count + x.Length) / 12000.0);
                if (gap > (_src?.Pauses == true ? 0.12 : 0.6)) { int fill = (int)Math.Min(gap * 12000, RingLen); for (int i = 0; i < fill; i++) _ring[_count++ % RingLen] = 0; _clock.Clear(); }
            }
            foreach (var v in x) _ring[_count++ % RingLen] = v;
            // i pacchetti arrivano sempre in ritardo, mai in anticipo: l'ora giusta è quella del pacchetto più puntuale
            _clock.Enqueue((_count, arrival)); while (_clock.Count > 200) _clock.Dequeue();
            _t0 = _clock.Min(c => c.T - c.N / 12000.0);
            while (_wfNext <= _count) { (lines ??= []).Add(Spectrum(_wfNext)); _wfNext += WfHop; }
        }
        if (lines != null) foreach (var l in lines) Line?.Invoke(l);
        Audio?.Invoke(x);
    }

    private static readonly float[] Hann = Enumerable.Range(0, WfWin).Select(i => (float)(0.5 - 0.5 * Math.Cos(2 * Math.PI * i / WfWin))).ToArray();
    private readonly Cpx[] _wa = new Cpx[WfFft], _wo = new Cpx[WfFft];

    private byte[] Spectrum(long end)
    {
        Array.Clear(_wa);
        for (int i = 0; i < WfWin; i++) _wa[i] = new Cpx(_ring[(end - WfWin + i) % RingLen] * Hann[i], 0);
        Fft.Get(WfFft).Run(_wa, _wo);
        var db = new float[WfBins]; double per = WfMaxHz / WfBins / (12000.0 / WfFft);
        for (int i = 0; i < WfBins; i++) { int a = (int)(i * per), b = Math.Max(a + 1, (int)((i + 1) * per)); float m = 0; for (int k = a; k < b; k++) m = Math.Max(m, _wo[k].Mag2); db[i] = 10 * MathF.Log10(m + 1e-14f); }
        // fondo stimato a tratti di 250 Hz e seguito lentamente: resta uniforme anche con la curva del filtro della radio
        const int N = 16, W = WfBins / N; var now = new float[N]; var part = new float[W];
        for (int s = 0; s < N; s++) { Array.Copy(db, s * W, part, 0, W); Array.Sort(part); now[s] = part[W * 3 / 10]; }
        var mid = now[1..11]; Array.Sort(mid); float med = mid[5];
        // filtro stretto della radio (RTTY, CW): fuori filtro c'è solo silenzio, il fondo è il rumore dentro il filtro
        if (Narrow) { var hi = now[1..15]; Array.Sort(hi); med = hi[^2]; } bool fresh = float.IsNaN(_floor[0]) || Math.Abs(med - _floorMed) > 20; _floorMed = fresh ? med : _floorMed + 0.06f * (med - _floorMed);
        for (int s = 0; s < N; s++) { float v = Math.Clamp(now[s], med - 25, med + 12); _floor[s] = fresh ? v : _floor[s] + 0.06f * (v - _floor[s]); }
        var o = new byte[WfBins];
        for (int i = 0; i < WfBins; i++)
        {
            float p = Math.Clamp((i + 0.5f) / W - 0.5f, 0, N - 1.001f); int s = (int)p; float f = _floor[s] + (_floor[s + 1] - _floor[s]) * (p - s);
            o[i] = (byte)Math.Clamp((db[i] - f + 4) * 6, 0, 255);
        }
        return o;
    }

    private float[] Read(double from, int n)
    {
        var x = new float[n];
        lock (_sync)
        {
            long s = (long)Math.Round((from - _t0) * 12000);
            for (int i = 0; i < n; i++) { long k = s + i; if (k >= 0 && k < _count && k >= _count - RingLen) x[i] = _ring[k % RingLen]; }
        }
        return x;
    }

    /// <summary>Secondi dell'intervallo a cui si decodifica già l'audio arrivato fin lì: la maggior parte dei nomi compare prima della fine (misurato con «ftx stage»).</summary>
    private static double[] Partials(FtxMode m) => m == FtxMode.Ft8 ? [10.5, 13.0] : m == FtxMode.Ft4 ? [4.9, 6.0] : [];

    /// <summary>Vero se è ora di una decodifica anticipata. Da chiamare con _sync bloccato.</summary>
    private bool PartialDue(FtxMode m, double have, out double start)
    {
        long cur = (long)Math.Floor(have / m.Slot); start = cur * m.Slot; var at = Partials(m);
        if (cur != _partSlot) { _partSlot = cur; _part = 0; }
        if (_part >= at.Length || have - start < at[_part]) return false;
        while (_part < at.Length && have - start >= at[_part]) _part++;
        if (_t0 > start + 0.3 || cur <= _lastSlot) return false; // ricezione cominciata a metà, oppure intervallo già concluso
        // con un PC lento, o quando la decodifica completa è imminente, si lascia il posto a quella
        if (_partMs > 2500 || _part == at.Length && (Early || _partMs > 900)) return false;
        return SkipWindow?.Invoke(start, start + m.Slot) != true && Interlocked.CompareExchange(ref _busy, 1, 0) == 0;
    }

    private void Tick()
    {
        FtxMode m; double hop, start, have; long slot; bool partial;
        lock (_sync)
        {
            if (_src == null || _count == 0) return;
            m = Mode; have = _t0 + _count / 12000.0;
            if (Now() - have > 0.7) have = Now() - 0.5; // l'audio si è interrotto: l'intervallo va comunque concluso
            partial = PartialDue(m, have, out start);
            if (partial) goto decode;
            // FT2 può trasmettere anche fuori dagli intervalli: finestre che si sovrappongono ogni 1,25 s
            hop = m == FtxMode.Ft2 ? 1.25 : m.Slot;
            double ready = Early ? Math.Min(m.Slot * 0.965, 0.5 + m.Duration + 0.4) : m.Slot * 0.965;
            slot = (long)Math.Floor((have - ready) / hop); start = slot * hop;
            if (slot == _lastSlot) return;
            bool first = _lastSlot == long.MinValue;
            if (!first && slot == _lastSlot - 1) return; // si è appena passati dalla decodifica anticipata a quella normale
            if (!first && slot < _lastSlot) { _lastSlot = slot; return; } // orologio del PC tornato indietro
            if (first && have - ready - start > 0.5) { _lastSlot = slot; return; } // appena avviato: si aspetta il prossimo intervallo intero
            if (SkipWindow?.Invoke(start, start + m.Slot) == true) { _lastSlot = slot; return; }
            if (Interlocked.CompareExchange(ref _busy, 1, 0) != 0) return;
            _lastSlot = slot;
            decode:;
        }
        var ct = _cts?.Token ?? default;
        Task.Factory.StartNew(() =>
        {
            try
            {
                Thread.CurrentThread.Priority = ThreadPriority.BelowNormal;
                var sw = System.Diagnostics.Stopwatch.StartNew(); int n = 0; var audio = Read(start, (int)(m.Slot * 12000));
                new FtxDecoder(m, _hashes) { MinFreq = MinFreq, MaxFreq = MaxFreq, KnownCall = KnownCall, Passes = partial ? 2 : 3 }.Decode(audio, d =>
                {
                    if (ct.IsCancellationRequested || m != Mode) return;
                    double at = start + 0.5 + d.Dt; // inizio reale della trasmissione
                    if (m == FtxMode.Ft2)
                    {
                        lock (_recent)
                        {
                            foreach (var k in _recent.Where(r => r.Value < at - 10).Select(r => r.Key).ToList()) _recent.Remove(k);
                            if (_recent.TryGetValue(d.Message, out var t) && Math.Abs(t - at) < 0.6) return; // già visto nella finestra prima
                            _recent[d.Message] = at;
                        }
                    }
                    double nominal = Math.Floor((at + m.Slot / 2 - 0.5) / m.Slot) * m.Slot;
                    if (m != FtxMode.Ft2)
                        lock (_seen)
                        {
                            long sl = (long)Math.Round(start / m.Slot); if (sl != _seenSlot) { _seenSlot = sl; _seen.Clear(); }
                            if (_seen.TryGetValue(d.Message, out var f) && Math.Abs(f - d.Freq) < m.Bandwidth) return; // già mostrato dalla decodifica anticipata
                            _seen[d.Message] = d.Freq;
                        }
                    n++; Decoded?.Invoke(d with { Dt = Math.Round(at - nominal - 0.5, 2) }, DateTime.UnixEpoch.AddSeconds(nominal), m);
                }, ct);
                if (partial) { _partMs = (int)sw.ElapsedMilliseconds; return; }
                LastMs = (int)sw.ElapsedMilliseconds; LastCount = m == FtxMode.Ft2 ? n : SeenIn(start, m); LastStart = start;
                if (!ct.IsCancellationRequested) { SlotDone?.Invoke(); if (start % m.Slot < 0.01) SlotAudio?.Invoke(audio, DateTime.UnixEpoch.AddSeconds(start), m, LastCount); }
            }
            catch (Exception ex) { Failed?.Invoke("errore del decodificatore: " + ex.Message); }
            finally { Interlocked.Exchange(ref _busy, 0); }
        }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
    }

    public void Dispose() => Stop();
}
