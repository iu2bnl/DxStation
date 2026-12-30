namespace DxStation.Core.Digital;

/// <summary>Alfabeto Baudot (ITA2, cifre come nelle telescriventi americane), quello dell'RTTY radioamatoriale.</summary>
public static class Baudot
{
    public const int Ltrs = 0x1F, Figs = 0x1B;
    // indice = codice a 5 bit (il primo bit trasmesso è il meno significativo); '\0' = nessun carattere, '\a' = campanello
    public static readonly char[] Letters = ['\0', 'E', '\n', 'A', ' ', 'S', 'I', 'U', '\r', 'D', 'R', 'J', 'N', 'F', 'C', 'K', 'T', 'Z', 'L', 'W', 'H', 'Y', 'P', 'Q', 'O', 'B', 'G', '\0', 'M', 'X', 'V', '\0'];
    public static readonly char[] Figures = ['\0', '3', '\n', '-', ' ', '\a', '8', '7', '\r', '$', '4', '\'', ',', '!', ':', '(', '5', '"', ')', '2', '#', '6', '0', '1', '9', '?', '&', '\0', '.', '/', ';', '\0'];

    /// <summary>Codici da trasmettere per un testo, con i cambi lettere/cifre, e cosa mostra ognuno. Dopo uno spazio il ricevitore torna alle lettere (USOS).</summary>
    public static List<(int Code, string Show)> Encode(string text, bool usos = true)
    {
        var o = new List<(int, string)>(); bool figs = false;
        foreach (char raw in text.ToUpperInvariant())
        {
            char c = raw switch { '\t' => ' ', '=' => ';', '+' => '"', _ => raw };
            if (c is '\r' or '\n' or ' ') { o.Add((Array.IndexOf(Letters, c), c == '\r' ? "" : c.ToString())); if (c == ' ' && usos) figs = false; continue; }
            int l = Array.IndexOf(Letters, c), f = Array.IndexOf(Figures, c);
            if (l > 0) { if (figs) { o.Add((Ltrs, "")); figs = false; } o.Add((l, c.ToString())); }
            else if (f > 0 && c != '\a') { if (!figs) { o.Add((Figs, "")); figs = true; } o.Add((f, c.ToString())); }
        }
        return o;
    }

    /// <summary>Il testo che il corrispondente leggerà.</summary>
    public static string Clean(string text) => string.Concat(Encode(text).Select(x => x.Show));
}
/// <summary>Generatore AFSK: fase continua, bit di partenza in space, 5 bit, stop di 1,5 bit in mark.</summary>
public static class RttyModem
{
    public const double Baud = 45.45, Shift = 170, Stop = 1.5;

    /// <summary>Audio da trasmettere e, per ogni carattere del testo, il secondo in cui finisce (per mostrare il testo mentre parte).</summary>
    public static (float[] Audio, List<(double At, string Text)> Marks) Audio(string text, double centerHz, bool markHigh, int rate, double lead = 0.25, double tail = 0.15, double baud = Baud, double shift = Shift)
    {
        double mark = centerHz + (markHigh ? 1 : -1) * shift / 2, space = centerHz - (markHigh ? 1 : -1) * shift / 2;
        var bits = new List<(bool Mark, double Len)> { (true, lead * baud) };
        var marks = new List<(double, string)>(); double t = lead;
        void Ch(int code, string show)
        {
            bits.Add((false, 1)); for (int i = 0; i < 5; i++) bits.Add(((code >> i & 1) == 1, 1)); bits.Add((true, Stop));
            t += (6 + Stop) / baud; if (show.Length > 0) marks.Add((t, show));
        }
        Ch(Baudot.Ltrs, ""); Ch(Baudot.Ltrs, "");
        foreach (var (code, show) in Baudot.Encode(text)) Ch(code, show);
        bits.Add((true, tail * baud));
        double total = bits.Sum(b => b.Len) / baud; var x = new float[(int)Math.Ceiling(total * rate)];
        double ph = 0, pos = 0; int n = 0; double ramp = rate * 0.005;
        foreach (var (m, len) in bits)
        {
            pos += len / baud; int end = Math.Min(x.Length, (int)Math.Round(pos * rate)); double w = 2 * Math.PI * (m ? mark : space) / rate;
            for (; n < end; n++) { ph += w; if (ph > Math.PI * 2) ph -= Math.PI * 2; double g = Math.Min(1, Math.Min(n / ramp, (x.Length - 1 - n) / ramp)); x[n] = (float)(Math.Sin(ph) * Math.Max(0, g)); }
        }
        return (x, marks);
    }
}

/// <summary>
/// Lettore RTTY a 12 kHz: mark e space filtrati sulla durata di un bit, discriminatore normalizzato (regge l'evanescenza),
/// UART con controllo del bit di stop. Lo squelch confronta i toni con il rumore poco fuori dal segnale.
/// </summary>
public sealed class RttyDecoder
{
    public const int Rate = 12000;
    private const int Ring = Rate; // un secondo di audio per sintonizzare
    private readonly float[] _ring = new float[Ring]; private int _rp; private long _n;
    private readonly Chan[] _ch = [new(), new(), new(), new()]; // mark, space, rumore sotto, rumore sopra
    private int _len = (int)Math.Round(Rate / RttyModem.Baud); private double _baud = RttyModem.Baud, _shift = RttyModem.Shift;
    private double _center = 1500; private bool _markHigh = true;
    private double _lev, _noise = 1e-12, _envM, _envS; private bool _figs, _lastCr;
    private int _state = -1, _t, _markRun, _cnt; private double _acc, _qual; private bool _openAtStart; private int _val; private long _afcAt;

    public double CenterHz { get => _center; set { _center = Math.Clamp(value, 300, 3200); Tuned(); } }
    /// <summary>Mark sopra lo space in frequenza audio: vero in USB/DATA-U, falso in LSB.</summary>
    public bool MarkHigh { get => _markHigh; set { _markHigh = value; Tuned(); } }
    /// <summary>Velocità in baud: 45,45 per i radioamatori, 50 per il DWD, 75 e 100 per altri servizi.</summary>
    public double Baud { get => _baud; set { _baud = Math.Clamp(value, 20, 300); _len = (int)Math.Round(Rate / _baud); _state = -1; Tuned(); } }
    /// <summary>Distanza fra mark e space in Hz: 170 per i radioamatori, 425, 450 o 850 per altri servizi.</summary>
    public double Shift { get => _shift; set { _shift = Math.Clamp(value, 50, 1200); Tuned(); } }
    public bool Afc { get; set; } = true;
    public bool Usos { get; set; } = true;
    public double SquelchDb { get; set; } = 3;
    public double MarkHz => _center + (_markHigh ? 1 : -1) * _shift / 2;
    public double SpaceHz => _center - (_markHigh ? 1 : -1) * _shift / 2;
    /// <summary>Rapporto segnale/rumore nella banda di un bit (circa 45 Hz), in dB; vicino a 0 senza segnale.</summary>
    public double Snr => Math.Max(-10, 10 * Math.Log10(_lev / _noise) - 4.8);
    public bool Open => Snr >= SquelchDb;
    /// <summary>Testo letto: lettere, cifre, spazi e "\n" a fine riga.</summary>
    public event Action<string>? Text;

    public RttyDecoder() => Tuned();

    private void Tuned()
    {
        double off = _shift / 2 + 170;
        _ch[0].Set(MarkHz, _len); _ch[1].Set(SpaceHz, _len); _ch[2].Set(_center - off, _len); _ch[3].Set(_center + off, _len);
    }

    public void Reset() { foreach (var c in _ch) c.Clear(); _state = -1; _markRun = 0; _figs = false; _lev = 0; _noise = 1e-12; _envM = _envS = 0; Array.Clear(_ring); }

    public void Push(ReadOnlySpan<float> x)
    {
        double a = 1.0 / (Rate * 0.25);
        foreach (float s in x)
        {
            _ring[_rp] = s; _rp = (_rp + 1) % Ring; _n++;
            double em = _ch[0].Step(s), es = _ch[1].Step(s), nl = _ch[2].Step(s), nh = _ch[3].Step(s);
            _lev += (Math.Max(em, es) - _lev) * a; _noise += (Math.Max(1e-12, Math.Max(Math.Min(nl, nh), Math.Min(em, es))) - _noise) * a; // il tono spento dice il rumore anche dietro il filtro stretto dei modi RTTY della radio
            // livello di ciascun tono seguito a parte: il filtro della radio spesso ne attenua uno e i fronti dei bit si sposterebbero
            double am = Math.Sqrt(em), asp = Math.Sqrt(es);
            _envM += (am - _envM) * (am > _envM ? 4.0 / _len : 1.0 / Rate); _envS += (asp - _envS) * (asp > _envS ? 4.0 / _len : 1.0 / Rate);
            double sum = _envM + _envS + 1e-12, nm = am / Math.Max(_envM, sum * 0.2), ns = asp / Math.Max(_envS, sum * 0.2), d = (nm - ns) / (nm + ns + 1e-9);
            Uart(d);
            if (Afc && _n - _afcAt >= Rate / 2) { _afcAt = _n; if (Open && _state < 0) Follow(); }
        }
    }

    private void Uart(double d)
    {
        if (_state < 0)
        {
            if (d > 0) { _markRun++; return; }
            if (_markRun < _len / 2) { _markRun = 0; return; }
            _state = 0; _t = 0; _acc = 0; _cnt = 0; _qual = 1; _val = 0; _markRun = 0; _openAtStart = Open; return;
        }
        _t++;
        int k = _t / _len, r = _t % _len; // bit in corso e posizione dentro il bit; il fronte è a _t = 0
        if (r >= _len / 5 && r < _len * 4 / 5) { _acc += d; _cnt++; }
        if (r != _len * 4 / 5) return;
        bool one = _acc > 0; _qual = Math.Min(_qual, Math.Abs(_acc) / Math.Max(1, _cnt)); _acc = 0; _cnt = 0;
        if (k == 0) { if (one) _state = -1; return; }                     // falsa partenza
        if (k <= 5) { if (one) _val |= 1 << (k - 1); return; }
        _state = -1;
        if (!one) { _markRun = 0; return; }                               // manca lo stop: carattere scartato
        _markRun = _len; if (_qual >= 0.15) Char(_val, _openAtStart);   // un bit quasi nullo: rumore, non un carattere
    }

    private void Char(int c, bool open)
    {
        if (c == Baudot.Ltrs) { _figs = false; return; }
        if (c == Baudot.Figs) { _figs = true; return; }
        char ch = (_figs ? Baudot.Figures : Baudot.Letters)[c];
        if (ch == ' ' && Usos) _figs = false;
        if (!open || !Open || ch is '\0' or '\a') { if (ch == '\r') _lastCr = true; return; }
        string? o = ch switch { '\r' => "\n", '\n' => _lastCr ? null : "\n", _ => ch.ToString() };
        _lastCr = ch == '\r';
        if (o != null) Text?.Invoke(o);
    }

    /// <summary>Corregge piano piano la sintonia sul segnale che si sta leggendo.</summary>
    private void Follow()
    {
        double best = Score(_center, Rate / 2), at = _center;
        for (double f = _center - 12; f <= _center + 12; f += 1.5) { double s = Score(f, Rate / 2); if (s > best) { best = s; at = f; } }
        if (Math.Abs(at - _center) >= 1.5) CenterHz = _center + (at - _center) * 0.5;
    }

    /// <summary>Sintonia dopo un clic: cerca intorno al punto la coppia mark/space più forte; senza segnale resta dove si è cliccato.</summary>
    public double Tune(double hz)
    {
        double best = 0, at = hz, sum = 0; int n = 0;
        for (double r = Math.Max(110, _shift / 2 + 40), f = hz - r; f <= hz + r; f += 2) { double s = Score(f, Ring); sum += s; n++; if (s > best) { best = s; at = f; } }
        if (best < 4 * sum / Math.Max(1, n)) at = hz;
        else for (double f = at - 2, top = at; f <= top + 2; f += 0.5) { double s = Score(f, Ring); if (s > best) { best = s; at = f; } }
        CenterHz = at; _state = -1; return _center;
    }

    private double Score(double center, int len) => Power(center - _shift / 2, len) + Power(center + _shift / 2, len);

    private double Power(double hz, int len)
    {
        double w = 2 * Math.PI * hz / Rate, c = 2 * Math.Cos(w), s1 = 0, s2 = 0;
        for (int i = 0; i < len; i++) { double s0 = _ring[(_rp - len + i + Ring) % Ring] + c * s1 - s2; s2 = s1; s1 = s0; }
        return s1 * s1 + s2 * s2 - c * s1 * s2;
    }

    /// <summary>Un tono: mescolato a zero e sommato sulla durata di un bit.</summary>
    private sealed class Chan
    {
        private double _re = 1, _im, _wr = 1, _wi; private double[] _br = [], _bi = []; private double _sr, _si; private int _p, _k;
        public void Set(double hz, int len) { double w = -2 * Math.PI * hz / Rate; _wr = Math.Cos(w); _wi = Math.Sin(w); if (_br.Length != len) { _br = new double[len]; _bi = new double[len]; Clear(); } }
        public void Clear() { Array.Clear(_br); Array.Clear(_bi); _sr = _si = 0; _p = 0; }
        public double Step(float x)
        {
            double r = _re * _wr - _im * _wi, i = _re * _wi + _im * _wr; _re = r; _im = i;
            if (++_k == 4096) { _k = 0; double m = Math.Sqrt(_re * _re + _im * _im); _re /= m; _im /= m; }
            double vr = x * _re, vi = x * _im; _sr += vr - _br[_p]; _si += vi - _bi[_p]; _br[_p] = vr; _bi[_p] = vi; if (++_p == _br.Length) _p = 0;
            return _sr * _sr + _si * _si;
        }
    }
}
