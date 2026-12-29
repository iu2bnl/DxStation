using System.IO.Ports;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace DxStation.Core.Digital;

/// <summary>Uscita audio: riproduce un segnale mono che inizia a un'ora UTC precisa (secondi Unix).</summary>
public interface IAudioSink : IDisposable
{
    int Rate { get; }
    event Action<string>? Failed;
    /// <summary>gain viene riletto di continuo: il livello si regola anche durante la trasmissione.</summary>
    void Play(float[] mono, double at, Func<float> gain);
}

/// <summary>Scheda audio di Windows, scelta sempre in modo esplicito: mai l'uscita predefinita.</summary>
public sealed class WasapiSink : IAudioSink
{
    private readonly MMDevice _dev; private WasapiOut? _out; private volatile bool _closing;
    public int Rate { get; }
    public event Action<string>? Failed;

    private readonly string _ch;
    /// <param name="channel">left, right oppure both (mono su entrambi i canali).</param>
    public WasapiSink(string id, string channel = "both")
    {
        _ch = channel;
        try
        {
            using var e = new MMDeviceEnumerator(); _dev = e.GetDevice(id);
            if (_dev.State != DeviceState.Active || _dev.DataFlow != DataFlow.Render) throw new InvalidOperationException();
        }
        catch { throw new Exception("L'uscita audio scelta per trasmettere non è collegata"); }
        Rate = _dev.AudioClient.MixFormat.SampleRate;
    }

    public void Play(float[] mono, double at, Func<float> gain)
    {
        var o = _out = new WasapiOut(_dev, AudioClientShareMode.Shared, false, 100);
        o.PlaybackStopped += (_, a) => { if (!_closing && a.Exception != null) Failed?.Invoke(a.Exception.Message); };
        o.Init(new Provider(mono, at, gain, Rate, _ch != "right", _ch != "left")); o.Play();
    }

    public void Dispose() { _closing = true; try { _out?.Dispose(); } catch { } try { _dev.Dispose(); } catch { } }

    private sealed class Provider(float[] mono, double at, Func<float> gain, int rate, bool left, bool right) : IWaveProvider
    {
        private long _pos = long.MinValue; private float _g;
        public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(rate, 2);
        public int Read(byte[] buffer, int offset, int count)
        {
            // la prima lettura precede di pochi ms l'inizio della riproduzione: il silenzio mancante mette il segnale all'ora giusta
            if (_pos == long.MinValue) { _g = gain(); _pos = -(long)(Math.Max(0, at - TxEngine.Now() - 0.03) * rate); }
            int n = count / 8;
            if (_pos >= mono.Length + rate / 4) return 0; // un po' di silenzio in coda, per non tagliare la fine
            for (int i = 0; i < n; i++, _pos++)
            {
                _g += (gain() - _g) * 0.001f; // niente scatti quando si muove il livello
                float v = _pos >= 0 && _pos < mono.Length ? mono[_pos] * _g : 0;
                BitConverter.TryWriteBytes(buffer.AsSpan(offset + i * 8), left ? v : 0f); BitConverter.TryWriteBytes(buffer.AsSpan(offset + i * 8 + 4), right ? v : 0f);
            }
            return n * 8;
        }
    }
}

/// <summary>Comando di trasmissione della radio.</summary>
public interface IPtt : IDisposable { void Set(bool on); }

/// <summary>La radio passa in trasmissione da sola quando sente l'audio.</summary>
public sealed class VoxPtt : IPtt { public void Set(bool on) { } public void Dispose() { } }

/// <summary>Contatto RTS o DTR di una porta seriale. Se il programma si chiude, Windows rilascia la linea.</summary>
public sealed class SerialPtt : IPtt
{
    private readonly SerialPort _p; private readonly bool _dtr;
    public SerialPtt(string port, bool dtr)
    {
        if (port.Length == 0) throw new Exception("Scegli la porta COM del PTT");
        _dtr = dtr; _p = new SerialPort(port) { DtrEnable = false, RtsEnable = false, Handshake = Handshake.None };
        try { _p.Open(); Set(false); } catch (Exception ex) { _p.Dispose(); throw new Exception($"La porta {port} del PTT non si apre: {ex.Message}"); }
    }
    public void Set(bool on) { if (_dtr) _p.DtrEnable = on; else _p.RtsEnable = on; }
    public void Dispose() { try { if (_p.IsOpen) Set(false); } catch { } try { _p.Dispose(); } catch { } }
}

/// <summary>Trasmissione comandata dal CAT (rigctld o OmniRig).</summary>
public sealed class RigPtt : IPtt
{
    private readonly RigClient _r; private readonly string _src;
    /// <param name="source">Ingresso audio della radio, solo con rigctld: «data» (posteriore), «mic» o vuoto.</param>
    public RigPtt(RigClient r, string source = "") { _r = r; _src = source; if (!r.Connected) throw new Exception("La radio non è collegata via CAT: controlla Impostazioni → Radio"); }
    public void Set(bool on) => _r.SetPtt(on, _src).GetAwaiter().GetResult();
    public void Dispose() { }
}

/// <summary>Linea RTS o DTR della stessa porta COM già aperta per il CAT.</summary>
public sealed class SharedLinePtt : IPtt
{
    private readonly RigClient _r; private readonly bool _dtr;
    public SharedLinePtt(RigClient r, bool dtr) { _r = r; _dtr = dtr; if (!r.Connected) throw new Exception("La radio non è collegata via CAT: controlla Impostazioni → Radio"); }
    public void Set(bool on) => _r.Line(_dtr, on);
    public void Dispose() { }
}

/// <summary>Nominativo in telegrafia, in coda a un messaggio.</summary>
public static class CwId
{
    /// <summary>Punti (1) e silenzi (0), un elemento per unità di tempo.</summary>
    public static List<bool> Units(string call)
    {
        var u = new List<bool>();
        foreach (var c in call.ToUpperInvariant())
        {
            if (!CwCode.Table.TryGetValue(c, out var m)) continue;
            if (u.Count > 0) u.AddRange([false, false]);
            foreach (var e in m) { u.AddRange(Enumerable.Repeat(true, e == '-' ? 3 : 1)); u.Add(false); }
        }
        return u;
    }
    public static float[] Audio(string call, double hz, int rate, int wpm = 25)
    {
        var u = Units(call); int n = (int)(rate * 1.2 / wpm); var x = new float[u.Count * n]; double env = 0, k = 1.0 / (rate * 0.005);
        for (int i = 0; i < x.Length; i++) { env = Math.Clamp(env + (u[i / n] ? k : -k), 0, 1); x[i] = (float)(Math.Sin(2 * Math.PI * hz * i / rate) * (0.5 - 0.5 * Math.Cos(Math.PI * env))); }
        return x;
    }
}

public sealed record TxLine(DateTime Time, bool Tx, string Message, int Snr, double Freq)
{
    /// <summary>Messaggio interrotto prima della fine.</summary>
    public bool Partial { get; set; }
}

/// <summary>
/// Trasmette negli intervalli giusti i messaggi scelti dalla sequenza. Il PTT viene sempre rilasciato: alla fine di ogni
/// messaggio, quando si preme «Ferma», in caso di errore e, se tutto il resto fallisce, da un temporizzatore indipendente.
/// </summary>
public sealed class TxEngine : IDisposable
{
    private readonly Receiver _rx;
    private readonly object _st = new(), _io = new();
    private readonly Timer _tick, _kill; private int _inTick;
    private IPtt? _ptt; private IAudioSink? _sink;
    private volatile bool _armed, _keyed, _abort, _starting; private bool _tune; // _starting: turno già preso, audio e PTT in apertura
    private double _end, _watch; private long _done = long.MinValue, _heardSlot = long.MinValue, _lateSlot = long.MinValue; private TxStep _stepOnAir;
    private double _lastFrom, _lastTo;
    private readonly List<TxLine> _lines = new();
    private float _gain = 0.3f; private bool _prepared; private TxLine? _lineOnAir;

    public Sequencer Seq { get; }
    /// <summary>Modo Fox: se c'è, al posto della sequenza normale si trasmettono i messaggi del Fox (fino a 5 insieme).</summary>
    public FoxEngine? Fox { get; set; }
    /// <summary>Modo Hound: per la risposta al rapporto ci si sposta sulla frequenza del Fox (sotto 1000 Hz), poi si torna dove si chiamava.</summary>
    public bool Hound { get => Seq.Hound; set { Seq.Hound = value; if (!value) RestoreHound(); } }
    /// <summary>SuperFox: la Hound non cambia frequenza.</summary>
    public bool HoundStays { get; set; }
    private double? _houndCall;
    private void RestoreHound() { if (_houndCall is { } f) { Freq = f; _houndCall = null; } }    public Func<IAudioSink> OpenSink { get; set; } = () => throw new Exception("Scegli l'uscita audio verso la radio");
    public Func<IPtt> OpenPtt { get; set; } = () => new VoxPtt();
    /// <summary>Ultimo controllo prima di trasmettere: restituisce il motivo per cui non si può, oppure null.</summary>
    public Func<string?>? Forbid { get; set; }

    public double Freq { get; set; } = 1500;
    public float Gain { get => _gain; set => _gain = Math.Clamp(value, 0, 1); }
    /// <summary>Livello durante l'accordo; se nullo vale quello normale.</summary>
    public float? TuneGain { get; set; }
    public double TuneSeconds { get; set; } = 10;
    /// <summary>Nota audio da generare per la frequenza voluta (split: la differenza la fa il dial della radio).</summary>
    public Func<double, double>? Tone { get; set; }
    /// <summary>Prepara la radio subito prima del PTT (modo, split) e la rimette a posto dopo.</summary>
    public Action? BeforeTx { get; set; }
    public Action? AfterTx { get; set; }
    /// <summary>Dice se questo messaggio va seguito dal nominativo in CW.</summary>
    public Func<TxStep, bool>? WantId { get; set; }
    public double PttDelay { get; set; } = 0.2;
    public double WatchdogMinutes { get; set; } = 6;
    /// <summary>0 = intervalli pari (inizio al secondo 00 in FT8), 1 = dispari.</summary>
    public int Parity { get; set; }
    /// <summary>Inizio e fine previsti dell'ultimo audio trasmesso.</summary>
    public (double From, double To) Air => (_lastFrom, _lastTo);
    public bool Armed => _armed;
    public bool Transmitting => _keyed;
    public bool Tuning => _keyed && _tune;
    public string OnAir { get; private set; } = "";
    public List<TxLine> Lines { get { lock (_lines) return [.. _lines]; } }

    public event Action? Changed;
    /// <summary>Avviso per l'utente: (tipo, testo).</summary>
    public event Action<string, string>? Notice;

    public TxEngine(Receiver rx)
    {
        _rx = rx; Seq = new Sequencer(rx.Hashes);
        _tick = new Timer(_ => Tick()); _kill = new Timer(_ => Kill());
        Seq.Ended += why => { _armed = false; RestoreHound(); if (why.Length > 0) Notice?.Invoke("warn", why); };
        rx.SkipWindow = (a, b) => Math.Min(b, _lastTo) - Math.Max(a, _lastFrom) > 0.5 * (b - a); // non si ascolta sé stessi
        rx.Decoded += OnDecoded;
    }

    public static double Now() => (DateTime.UtcNow - DateTime.UnixEpoch).TotalSeconds;
    private static double MaxLate(FtxMode m) => m.Name == "FT8" ? 1.5 : m.Name == "FT4" ? 0.8 : 0.3;

    /// <summary>Secondi dall'inizio dell'intervallo oltre i quali è tardi per cominciare.</summary>
    public static double LastStart(FtxMode m, double pttDelay) => 0.5 + MaxLate(m) - pttDelay;
    /// <summary>Fin quando aspettare la decodifica in corso: sempre prima di LastStart, altrimenti con il PC occupato il turno salterebbe.</summary>
    public static double HoldUntil(FtxMode m, double pttDelay) => Math.Min(0.5 + MaxLate(m) * 0.5, LastStart(m, pttDelay) - 0.12);

    /// <summary>Parte del messaggio che si può perdere all'inizio restando decodificabili (misurata con «ftx late»).</summary>
    private const double MaxLost = 0.35;
    /// <summary>Secondi dall'inizio dell'intervallo entro cui una chiamata a mano parte subito, saltando la parte già passata.</summary>
    public static double LateStart(FtxMode m, double pttDelay) => 0.5 + MaxLost * m.Duration - pttDelay;

    /// <summary>Secondi che mancano alla prossima trasmissione; 0 se si sta trasmettendo o si parte adesso.</summary>
    public double NextIn()
    {
        if (!_armed || _keyed || _starting) return 0;
        var m = _rx.Mode; double now = Now(); long slot = (long)Math.Floor(now / m.Slot); double el = now - slot * m.Slot;
        if (slot % 2 == Parity) { if (slot != _done && el <= (slot == _lateSlot ? LateStart(m, PttDelay) : LastStart(m, PttDelay))) return 0; return 2 * m.Slot - el; }
        return m.Slot - el;
    }

    // ================= comandi =================
    public void CallCq() => Arm(() => Seq.Cq());

    /// <summary>Avvia il Fox: trasmette sempre nel primo intervallo (pari).</summary>
    public void StartFox()
    {
        if (Fox == null) throw new Exception("Il modo Fox non è attivo");
        Arm(() => { Seq.Reset(); Parity = 0; _lateSlot = long.MinValue; });
    }

    /// <summary>Chiama la stazione sentita nell'intervallo che inizia a slotStart (ora di inizio, secondi).</summary>
    public void Call(string message, string call, int snr, double slotStart)
    {
        if (!_keyed) _done = long.MinValue; // fermata e richiamata nello stesso turno: si può ripartire
        bool other = _keyed && !_tune && Seq.DxCall != call.Trim('<', '>');
        Arm(() =>
        {
            Seq.Call(message, call, snr, DateTime.UtcNow);
            Parity = 1 - (int)(Math.Round(slotStart / _rx.Mode.Slot) % 2);
            _lateSlot = (long)Math.Floor(Now() / _rx.Mode.Slot); // chiesta adesso: si parte anche a intervallo iniziato
        });
        // era in onda altro (per esempio un CQ): lo si interrompe per chiamare subito
        if (other) { lock (_io) Unkey(); _done = long.MinValue; Changed?.Invoke(); }
    }

    public void SetStep(TxStep s) => Arm(() => Seq.SetStep(s));

    private void Arm(Action prepare)
    {
        if (!_rx.Running) throw new Exception("Avvia prima la ricezione: senza ascoltare non si può fare un QSO");
        if (Forbid?.Invoke() is { } no) throw new Exception(no);
        if (Tuning) StopNow();
        // uscita e PTT si provano subito: un errore deve comparire adesso, non a metà QSO
        OpenSink().Dispose();
        lock (_io) _ptt ??= OpenPtt();
        try { lock (_st) { prepare(); _watch = Now(); _armed = true; _abort = false; _rx.Early = true; } }
        catch { if (!_armed) lock (_io) { _ptt?.Dispose(); _ptt = null; } throw; }
        _tick.Change(0, 20); Changed?.Invoke();
    }

    /// <summary>La trasmissione che sta per partire è la prova del PTT, senza audio: potenza e ALC non dicono nulla sul livello.</summary>
    public bool SilentTest { get; set; }

    /// <summary>Portante fissa per regolare il livello; si ferma da sola dopo TuneSeconds. Con silent la radio trasmette senza audio (prova del PTT).</summary>
    public void Tune(bool silent = false)
    {
        if (Tuning) { StopNow(); return; }
        if (Forbid?.Invoke() is { } no) throw new Exception(no);
        StopNow();
        lock (_io) _ptt ??= OpenPtt();
        _abort = false; SilentTest = silent;
        Key((r, f) => { var x = new float[(int)(r * (silent ? 3 : TuneSeconds))]; if (!silent) for (int i = 0; i < x.Length; i++) x[i] = (float)(Math.Sin(2 * Math.PI * f * i / r) * Math.Min(1, Math.Min(i, x.Length - 1 - i) / (r * 0.01))); return x; }, Now(), double.MaxValue, "", true);
        _tick.Change(0, 20); Changed?.Invoke();
    }

    /// <summary>Ferma tutto adesso, anche a metà messaggio.</summary>
    public void StopNow()
    {
        bool was = _armed || _keyed || _ptt != null; _armed = false; _abort = true; Fox?.Dropped(); RestoreHound();
        try { _sink?.Dispose(); } catch { }
        lock (_io) { Unkey(); try { _ptt?.Dispose(); } catch { } _ptt = null; }
        _rx.Early = false; _tick.Change(Timeout.Infinite, Timeout.Infinite); if (was) Changed?.Invoke();
    }

    /// <summary>Dimentica la stazione chiamata, se non c'è un QSO in corso.</summary>
    public void ClearDx() { if (_armed) return; lock (_st) Seq.Reset(); Changed?.Invoke(); }

    /// <summary>Nominativo, locatore e rapporto scritti a mano: prepara i messaggi ma non trasmette.</summary>
    public void Prepare(string call, string grid, int report)
    {
        lock (_st) { if (_armed && Seq.DxCall != call.Trim().ToUpperInvariant()) throw new Exception("Ferma prima la trasmissione"); Seq.Prepare(call, grid, report); }
        Changed?.Invoke();
    }

    public void Touch() => _watch = Now();
    /// <summary>Trasmissioni partite dall'avvio, e turno dell'ultima: servono alla chiamata automatica per contare i tentativi veri.</summary>
    public int Sent { get; private set; }
    public long LastTxSlot { get; private set; } = long.MinValue;

    // ================= ricezione =================
    private void OnDecoded(FtxDecode d, DateTime slot, FtxMode m)
    {
        if (Fox is { } fox)
        {
            // il Fox ascolta chi lo chiama anche prima di partire, così l'elenco è già pronto
            if (fox.OnDecode(d.Message, d.Snr, d.Freq, DateTime.UtcNow)) { _watch = Now(); Add(new TxLine(slot, false, d.Message, d.Snr, d.Freq)); Changed?.Invoke(); }
            return;
        }
        if (!_armed) return;
        bool moved, mine;
        lock (_st)
        {
            var dx = Seq.DxCall; moved = Seq.OnDecode(d.Message, d.Snr, DateTime.UtcNow);
            mine = Sequencer.Parse(d.Message).Any(p => Sequencer.BaseCall(p.To) == Sequencer.BaseCall(Seq.MyCall) || (Seq.DxCall.Length > 0 && Sequencer.BaseCall(p.From) == Sequencer.BaseCall(Seq.DxCall)));
            if (moved) { _watch = Now(); _heardSlot = (long)Math.Round((slot - DateTime.UnixEpoch).TotalSeconds / m.Slot); if (dx.Length == 0 && Seq.DxCall.Length > 0) Parity = 1 - (int)(_heardSlot % 2); }
            // Hound: il Fox ci ha dato il rapporto, la risposta va sulla sua frequenza
            if (moved && Hound && !HoundStays && Seq.Step == TxStep.RReport && d.Freq < 1000 && Math.Abs(d.Freq - Freq) > 1) { _houndCall ??= Freq; Freq = Math.Max(200, d.Freq); }
        }
        if (mine) Add(new TxLine(slot, false, d.Message, d.Snr, d.Freq));
        if (moved || mine) Changed?.Invoke();
    }

    private void Add(TxLine l) { lock (_lines) { _lines.Add(l); if (_lines.Count > 60) _lines.RemoveAt(0); } }
    public void ClearLines() { lock (_lines) _lines.Clear(); }

    // ================= trasmissione =================
    private void Tick()
    {
        if (Interlocked.Exchange(ref _inTick, 1) == 1) return;
        try
        {
            double now = Now();
            if (_keyed)
            {
                if (now < _end) return;
                var s = _stepOnAir; bool tune = _tune;
                lock (_io) Unkey();
                if (tune) StopNow(); else if (_armed && !_abort) { if (Fox != null) Fox.Sent(); else lock (_st) Seq.Sent(s, DateTime.UtcNow); }
                Changed?.Invoke(); return;
            }
            if (!_armed)
            {
                // sequenza finita: si libera la porta del PTT
                lock (_io) { if (_keyed || _armed) return; try { _ptt?.Dispose(); } catch { } _ptt = null; }
                _rx.Early = false; _tick.Change(Timeout.Infinite, Timeout.Infinite); if (_armed) _tick.Change(0, 20); Changed?.Invoke(); return;
            }
            if (!_rx.Running) { Fail("La ricezione si è fermata: trasmissione interrotta"); return; }
            if (now - _watch > WatchdogMinutes * 60) { Fail($"Nessuna risposta in {WatchdogMinutes:0} minuti: trasmissione fermata"); return; }
            var m = _rx.Mode; long slot = (long)Math.Floor(now / m.Slot); double s0 = slot * m.Slot, el = now - s0;
            if (slot % 2 != Parity || slot == _done || el < 0.5 - PttDelay - 0.1 || el > (slot == _lateSlot ? LateStart(m, PttDelay) : LastStart(m, PttDelay))) return;
            // la decodifica dell'intervallo appena finito può portare la risposta: se serve la si aspetta un attimo
            if (slot != _lateSlot && _rx.Busy && _heardSlot != slot - 1 && el < HoldUntil(m, PttDelay)) return;
            if (Forbid?.Invoke() is { } no) { Fail(no); return; }
            if (Fox is { } fox) { FoxTurn(fox, m, slot, s0); return; }
            string? msg; TxStep step;
            lock (_st) { msg = Seq.Next(); step = Seq.Step; }
            if (msg == null) return;
            // fra il turno preso e il PTT premuto passano alcuni millisecondi: intanto NextIn deve dire «si parte adesso», non «il turno dopo»
            _starting = true; _done = slot; _stepOnAir = step; Sent++; LastTxSlot = slot;
            try
            {
                if (Key((r, f) => Compose(m, msg, step, f, r), s0 + 0.5 - m.Lead, s0 + 0.5 + (slot == _lateSlot ? (MaxLost + 0.05) * m.Duration : MaxLate(m) + 0.2), msg, false))
                    Add(_lineOnAir = new TxLine(DateTime.UnixEpoch.AddSeconds(s0), true, msg, 0, Freq));
            }
            finally { _starting = false; }
            Changed?.Invoke();
        }
        catch (Exception ex) { Fail(ex.Message); }
        finally { Interlocked.Exchange(ref _inTick, 0); }
    }

    private void Fail(string why) { StopNow(); Notice?.Invoke("error", why); }

    /// <summary>Turno del Fox: i messaggi del piano, ognuno alla sua frequenza, sommati in un solo audio.</summary>
    private void FoxTurn(FoxEngine fox, FtxMode m, long slot, double s0)
    {
        var plan = fox.Plan(DateTime.UtcNow);
        if (plan.Count == 0) { _done = slot; return; }
        _starting = true; _done = slot; _stepOnAir = TxStep.None; Sent++; LastTxSlot = slot;
        var text = string.Join(" · ", plan.Select(p => p.Msg));
        try
        {
            // la frequenza del trasmettitore è quella del primo messaggio: lo spostamento dello split vale per tutti
            bool ok = Key((r, f) =>
            {
                double off = f - Freq; float[]? sum = null;
                foreach (var (msg, hz) in plan)
                {
                    var x = m.Audio(m.Encode(Message77.Pack(msg)), hz + off, r);
                    sum ??= new float[x.Length];
                    for (int i = 0; i < Math.Min(x.Length, sum.Length); i++) sum[i] += x[i] / plan.Count;
                }
                return sum!;
            }, s0 + 0.5 - m.Lead, s0 + 0.5 + MaxLate(m) + 0.2, text, false);
            if (ok) foreach (var (msg, hz) in plan) Add(new TxLine(DateTime.UnixEpoch.AddSeconds(s0), true, msg, 0, hz));
            else fox.Dropped();
        }
        catch { fox.Dropped(); throw; }
        finally { _starting = false; }
        Changed?.Invoke();
    }

    private float[] Compose(FtxMode m, string msg, TxStep step, double f, int rate)
    {
        var x = m.Audio(m.Encode(Message77.Pack(msg)), f, rate);
        if (WantId?.Invoke(step) != true) return x;
        return [.. x, .. new float[rate / 5], .. CwId.Audio(Seq.MyCall, f, rate)];
    }

    private bool Key(Func<int, double, float[]> make, double at, double latest, string msg, bool tune)
    {
        lock (_io)
        {
            var sink = OpenSink();
            try
            {
                var x = make(sink.Rate, Tone?.Invoke(Freq) ?? Freq); double dur = (double)x.Length / sink.Rate;
                sink.Failed += e => Task.Run(() => Fail("Uscita audio: " + e));
                if (_abort) { sink.Dispose(); return false; }
                // da qui in poi la radio può essere in trasmissione: ogni uscita passa da Unkey
                _sink = sink; _tune = tune; _keyed = true; _lineOnAir = null; _kill.Change((int)((dur + PttDelay + 2.5) * 1000), Timeout.Infinite);
                if (BeforeTx != null) { _prepared = true; BeforeTx(); }
                if (_abort || Now() > latest) { Unkey(); return false; }
                _ptt!.Set(true);
                double due = at; at = Math.Max(at, Now() + PttDelay);
                if (_abort || at > latest) { Unkey(); return false; }
                if (!tune && at - due > MaxLate(_rx.Mode) + 0.2)
                {
                    // troppo tardi per spostare tutto il messaggio: si salta la parte già passata e il resto resta al suo posto
                    x = x[Math.Min(x.Length, (int)((at - due) * sink.Rate))..]; dur = (double)x.Length / sink.Rate; int ramp = Math.Min(x.Length, sink.Rate / 100);
                    for (int i = 0; i < ramp; i++) x[i] *= (float)i / ramp;
                }
                _end = at + dur + 0.08; OnAir = msg;
                _lastFrom = at; _lastTo = _end; sink.Play(x, at, () => tune ? TuneGain ?? _gain : _gain);
                return true;
            }
            catch { _sink = sink; _keyed = true; Unkey(); throw; }
        }
    }

    /// <summary>Toglie l'audio e rilascia il PTT, insistendo se la radio non risponde. Da chiamare con _io bloccato.</summary>
    private void Unkey()
    {
        if (!_keyed) return;
        try { _sink?.Dispose(); } catch { }
        _sink = null; OnAir = ""; if (_lineOnAir != null && Now() < _end - 0.3) _lineOnAir.Partial = true; _lastTo = Math.Min(_lastTo, Now());
        Exception? err = null;
        for (int i = 0; i < 4; i++)
        {
            try { _ptt?.Set(false); err = null; break; } catch (Exception ex) { err = ex; Thread.Sleep(250); }
        }
        _keyed = false; _kill.Change(Timeout.Infinite, Timeout.Infinite);
        if (_prepared)
        {
            _prepared = false;
            try { AfterTx?.Invoke(); } catch (Exception ex) { _armed = false; Notice?.Invoke("error", "La frequenza della radio non è tornata quella di ricezione, controllala (" + ex.Message + ")"); }
        }
        if (err != null) { _armed = false; Notice?.Invoke("error", "ATTENZIONE: la radio non conferma la fine della trasmissione, controllala subito (" + err.Message + ")"); }
    }

    /// <summary>Rilascio del PTT senza aspettare nessuno: solo se il programma sta per essere terminato perché bloccato.</summary>
    public void Emergency() { var p = _ptt; if (p != null) try { p.Set(false); } catch { } }

    /// <summary>Ultima difesa, indipendente dal resto: la trasmissione dura troppo.</summary>
    private void Kill()
    {
        if (!_keyed) return;
        _armed = false; _abort = true;
        try { _sink?.Dispose(); } catch { }
        try { _ptt?.Set(false); } catch { }
        Notice?.Invoke("error", "Trasmissione troppo lunga: fermata");
        Task.Run(StopNow);
    }

    public void Dispose() { StopNow(); _tick.Dispose(); _kill.Dispose(); }
}
