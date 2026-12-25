namespace DxStation.Core.Digital;

/// <summary>Alfabeto Morse usato per ricevere e per trasmettere.</summary>
public static class CwCode
{
    public static readonly Dictionary<char, string> Table = new()
    {
        ['A'] = ".-", ['B'] = "-...", ['C'] = "-.-.", ['D'] = "-..", ['E'] = ".", ['F'] = "..-.", ['G'] = "--.", ['H'] = "....", ['I'] = "..", ['J'] = ".---", ['K'] = "-.-", ['L'] = ".-..", ['M'] = "--",
        ['N'] = "-.", ['O'] = "---", ['P'] = ".--.", ['Q'] = "--.-", ['R'] = ".-.", ['S'] = "...", ['T'] = "-", ['U'] = "..-", ['V'] = "...-", ['W'] = ".--", ['X'] = "-..-", ['Y'] = "-.--", ['Z'] = "--..",
        ['0'] = "-----", ['1'] = ".----", ['2'] = "..---", ['3'] = "...--", ['4'] = "....-", ['5'] = ".....", ['6'] = "-....", ['7'] = "--...", ['8'] = "---..", ['9'] = "----.",
        ['/'] = "-..-.", ['?'] = "..--..", ['.'] = ".-.-.-", [','] = "--..--", ['='] = "-...-", ['+'] = ".-.-.", ['-'] = "-....-", ['@'] = ".--.-.", ['('] = "-.--.", [':'] = "---...", ['\''] = ".----.",
        ['*'] = "...-.-", ['&'] = ".-...", // SK e AS
    };
    /// <summary>Come si legge un segno: i segnali di procedura per esteso.</summary>
    public static string Show(char c) => c switch { '*' => "<SK>", '&' => "<AS>", '(' => "<KN>", _ => c.ToString() };
}

/// <summary>Un pezzo di testo ricevuto. Station: 'A', 'B'… New: comincia un passaggio nuovo.</summary>
public sealed record CwText(string Text, char Station, bool New);

/// <summary>
/// Decodifica CW dall'audio. Segue la nota più forte, stima la velocità e cerca la sequenza di segni più probabile (Viterbi su punti, linee, pause e
/// alfabeto Morse), rileggendo ogni volta gli ultimi secondi: per questo le ultime lettere possono ancora cambiare.
/// </summary>
public sealed class CwDecoder
{
    private const int Rate = 12000, Dec = 24, Every = 3600, RingLen = Rate * 40; // inviluppo a 500 Hz
    private readonly float[] _ring = new float[RingLen];
    private long _n, _from, _due; private bool _idle = true, _open; private string _last = "";
    private double _dot = 60, _tone; private bool _locked; private int _toneVotes; private double _toneNew; private bool _toneOk; private int _toneRun;
    private readonly List<(char Id, double Tone, double Dot)> _stations = []; private char _station = 'A';

    public double MinHz { get; set; } = 300;
    public double MaxHz { get; set; } = 1100;
    /// <summary>Nota scelta a mano (Hz); 0 = automatica.</summary>
    public double FixedHz { get; set; }
    /// <summary>Lettere lette dalla rete neurale (motore AI) invece che dal motore classico, se la rete c'è.</summary>
    public bool UseNet { get; set; } = true;
    public bool NetActive => UseNet && CwNet.Shared != null;
    public double ToneHz => FixedHz > 0 ? FixedHz : _tone;
    public double Wpm => 1200 / _dot;
    /// <summary>Rapporto segnale/rumore nella banda di 500 Hz, in dB.</summary>
    public double Snr { get; private set; } = double.NaN;
    public bool Signal { get; private set; }
    /// <summary>Lettere che possono ancora cambiare.</summary>
    public string Tail { get; private set; } = "";
    /// <summary>Tasto giù (1) o su (0) negli ultimi tre decimi di secondo, un valore ogni 10 ms.</summary>
    public string Keying { get; private set; } = Rest;
    private static readonly string Rest = new('0', Every / Dec / 5);
    /// <summary>Un passaggio è in corso: le lettere in arrivo sono la sua continuazione.</summary>
    public bool Open => _open;
    public char Station => _station;
    public event Action<CwText>? Text;
    /// <summary>Dopo ogni lettura (circa tre al secondo).</summary>
    public event Action? Updated;

    // ---- alfabeto come albero: figlio col punto, figlio con la linea ----
    private static readonly int[] Dot, Dash; private static readonly char[] Sign; private static readonly double[] Prior; private static readonly int Nodes;
    static CwDecoder()
    {
        var dot = new List<int> { -1 }; var dash = new List<int> { -1 }; var sign = new List<char> { '\0' };
        foreach (var (c, code) in CwCode.Table)
        {
            int k = 0;
            foreach (var e in code) { var t = e == '.' ? dot : dash; if (t[k] < 0) { t[k] = dot.Count; dot.Add(-1); dash.Add(-1); sign.Add('\0'); } k = t[k]; }
            sign[k] = c;
        }
        Dot = [.. dot]; Dash = [.. dash]; Sign = [.. sign]; Nodes = Dot.Length; Prior = new double[Nodes];
        const string freq = "E11 T8 A7 O6 I6 N7 S6 R7 H4 L3 D4 C5 U3 M3 F2.5 P2 G2 W2 Y2 B2 V2 K3 X1 J1 Q2.5 Z1 01 11.2 21.2 31.2 41 52 61 71.2 81 92 /0.6 ?0.7 =0.6 +0.4 .0.3 ,0.3 -0.1 @0.05 (0.3 :0.03 '0.03 *0.3 &0.05";
        var w = freq.Split(' ').ToDictionary(x => x[0], x => double.Parse(x[1..], System.Globalization.CultureInfo.InvariantCulture));
        for (int i = 0; i < Nodes; i++) Prior[i] = Sign[i] == '\0' ? double.NegativeInfinity : 0.7 * Math.Log(w[Sign[i]] / 11);
    }

    public void Reset() { Commit(); _n = _from = _due = 0; Array.Clear(_ring); _idle = true; _open = false; _tone = 0; _toneVotes = 0; _locked = false; Tail = _last = ""; Signal = false; Snr = double.NaN; }

    /// <summary>Chiude quello che c'è: le lettere ancora in dubbio diventano definitive.</summary>
    public void Commit()
    {
        if (Tail.Length > 0) Emit(Tail);
        Tail = _last = ""; _from = _n; _idle = true; if (_open) { _open = false; }
    }

    /// <summary>Audio a 12 kHz.</summary>
    public void Push(ReadOnlySpan<float> x)
    {
        foreach (var v in x)
        {
            _ring[_n++ % RingLen] = v;
            if (_n >= _due) { _due = _n + Every; if (_n > Rate) Step(); }
        }
    }

    private void Emit(string text) { if (text.Length == 0) return; Text?.Invoke(new CwText(text, _station, !_open)); _open = true; }

    private void Step()
    {
        Keying = Rest; FindTone(); _toneRun = _toneOk ? _toneRun + 1 : 0;
        if (ToneHz <= 0) { Signal = false; Tail = ""; _from = Math.Max(_from, _n - 2 * Rate); _idle = true; Updated?.Invoke(); return; }
        if (_n - _from > 14 * Rate) { _from = _n - 8 * Rate; _idle = true; _last = ""; } // non dovrebbe succedere: si riparte dagli ultimi secondi
        long a = Math.Max(Math.Max(0, _n - RingLen + Rate), _from - 3 * Rate); a -= a % Dec;
        var env = Envelope(a, ToneHz, Math.Clamp(_dot, 18, 90)); int skip = (int)((_from - a) / Dec); if (env.Length < 200) return;
        var llr = Llr(env, skip, out bool signal, out double dotW); Signal = signal;
        if (signal && (_open || _toneOk)) { var k = new char[Rest.Length]; for (int i = 0; i < k.Length; i++) k[i] = llr[env.Length - 40 - 5 * (k.Length - i)] > 0 ? '1' : '0'; Keying = new string(k); }
        if (!signal && Tail.Length == 0) { _from = Math.Max(_from, _n - 2 * Rate); _idle = true; _open = false; Updated?.Invoke(); return; }

        if (!_open && _toneRun < 2) { Tail = _last = ""; _from = Math.Max(_from, _n - 2 * Rate); _idle = true; _locked = false; Updated?.Invoke(); return; } // la nota deve restare chiara per due letture di fila: niente lettere a caso. Gli ultimi due secondi si rileggono, quindi non si perde l'inizio

        // velocità: intorno a quella attuale, oppure tutte quando il passaggio è appena cominciato
        Path? best = null; double bestDot = _dot;
        IEnumerable<double> tries = _locked ? [_dot, _dot * 0.94, _dot * 1.06, _dot * 0.88, _dot * 1.13] : Enumerable.Range(0, 17).Select(i => 25 * Math.Pow(1.115, i));
        foreach (var d in tries)
        {
            var p = Viterbi(llr, skip, d); double pen = _locked ? Math.Pow(Math.Log(d / _dot) / 0.1, 2) / 2 : Math.Pow(Math.Log(d / 55) / 0.6, 2) / 2;
            p.Score -= pen; if (best == null || p.Score > best.Score) { best = p; bestDot = d; }
        }
        if (!_locked) foreach (var d in new[] { bestDot * 0.95, bestDot * 1.05 }) { var p = Viterbi(llr, skip, d); p.Score -= Math.Pow(Math.Log(d / 55) / 0.6, 2) / 2; if (p.Score > best!.Score) { best = p; bestDot = d; } }
        var chars = best!.Chars; int end = env.Length; if (chars.Count > 0) _dot = _locked ? _dot * 0.7 + bestDot * 0.3 : bestDot;
        if (_locked && chars.Count > 0 && best.MarkDot > 0) _dot = _dot * 0.9 + 0.1 * Math.Clamp(best.MarkDot, _dot * 0.8, _dot * 1.25);
        if (NetActive) chars = NetChars(a, skip, end);

        // definitive: lettere abbastanza vecchie e lette uguali due volte di fila; dopo una pausa lunga, tutte
        string all = string.Concat(chars.Select(c => (c.Space ? " " : "") + CwCode.Show(c.C))); double guard = Math.Max(1100, 13 * _dot), quiet = chars.Count > 0 ? (end - chars[^1].End) * 2 : 0;
        bool over = chars.Count > 0 && best.Ended && quiet > Math.Max(600, 11 * _dot); int take = 0; string text = "";
        for (int i = 0; i < chars.Count; i++)
        {
            string t = text + (chars[i].Space ? " " : "") + CwCode.Show(chars[i].C);
            if (!over && ((end - chars[i].End) * 2 < guard || !_last.StartsWith(t, StringComparison.Ordinal))) break;
            text = t; take = i + 1;
        }
        if (over && !_open && chars.Count == 1 && (chars[0].C is 'E' or 'T' or 'I')) { _from = a + (long)chars[0].End * Dec; _idle = true; _last = Tail = ""; Updated?.Invoke(); return; } // un colpo isolato: disturbo
        if (take > 0)
        {
            if (!_open) { Recognize(); text = text.TrimStart(); }
            Emit(text); _from = a + (long)(chars[take - 1].End) * Dec; _idle = false; _locked = true; if (_open && take > 0 && text.Length >= 0) all = string.Concat(chars.Skip(take).Select(c => (c.Space ? " " : "") + CwCode.Show(c.C)));
        }
        _last = Tail = over ? "" : all;
        // silenzio: fine del passaggio, la prossima stazione può avere un'altra velocità
        double silent = chars.Count > 0 ? quiet : (end - skip) * 2.0;
        if (Tail.Length == 0 && best.Ended && silent > Math.Max(1300, 18 * _dot)) { _open = false; _locked = false; _idle = true; _from = Math.Max(_from, _n - (long)(Rate * 0.5)); }
        Updated?.Invoke();
    }

    /// <summary>Lettere della rete neurale nello stesso formato del motore classico (fine in campioni a 500 Hz da a).</summary>
    private List<(char C, bool Space, int End)> NetChars(long a, int skip, int end)
    {
        int m = (int)(_n - a); var x = new float[m]; for (int i = 0; i < m; i++) x[i] = _ring[(a + i) % RingLen];
        var em = CwNet.Greedy(CwNet.Shared!.Run(CwNet.Features(x, ToneHz))); var o = new List<(char, bool, int)>();
        // le lettere già date per definitive si rileggono come contesto e si scartano
        double cut = _idle ? skip : skip + Math.Max(10, _dot); bool space = false; // due punti (in campioni a 500 Hz sono _dot); dopo un cambio di nota o una pausa non c'è niente da scartare
        const int Per = CwNet.Down * CwNet.Hop / Dec, Mid = CwNet.Win / 2 / Dec;
        foreach (var (c, f, _) in em)
        {
            int e = Math.Min(end, f * Per + Mid);
            if (c == ' ') { space = true; continue; }
            if (e <= cut) { space = false; continue; }
            o.Add((c, space, e)); space = false;
        }
        return o;
    }

    /// <summary>Stessa nota e stessa velocità: stessa stazione. Altrimenti una lettera nuova.</summary>
    private void Recognize()
    {
        int k = _stations.FindIndex(s => Math.Abs(s.Tone - ToneHz) < 14 && Math.Abs(Math.Log(s.Dot / _dot)) < 0.17);
        if (k < 0) { if (_stations.Count >= 26) _stations.RemoveAt(0); char id = 'A'; while (_stations.Any(s => s.Id == id)) id++; _stations.Add((id, ToneHz, _dot)); k = _stations.Count - 1; }
        else _stations[k] = (_stations[k].Id, _stations[k].Tone * 0.7 + ToneHz * 0.3, _stations[k].Dot * 0.7 + _dot * 0.3);
        _station = _stations[k].Id;
    }
    public void ForgetStations() { _stations.Clear(); _station = 'A'; _open = false; }

    // ---------------- nota ----------------
    private static readonly float[] Win = Enumerable.Range(0, 1024).Select(i => (float)(0.5 - 0.5 * Math.Cos(2 * Math.PI * i / 1024))).ToArray();
    private readonly Cpx[] _fa = new Cpx[2048], _fo = new Cpx[2048];

    private void FindTone()
    {
        const int N = 2048, Hop = 768; double hz = (double)Rate / N; int lo = (int)(MinHz / hz), hi = (int)(MaxHz / hz) + 1, w = hi - lo + 1; int frames = (int)Math.Min(_open ? 56 : 24, (_n - 1024) / Hop); if (frames < 6) return;
        var p = new float[w][]; for (int i = 0; i < w; i++) p[i] = new float[frames];
        for (int f = 0; f < frames; f++)
        {
            long e = _n - f * (long)Hop; Array.Clear(_fa); for (int i = 0; i < 1024; i++) _fa[i] = new Cpx(_ring[(e - 1024 + i) % RingLen] * Win[i], 0);
            Fft.Get(N).Run(_fa, _fo); for (int i = 0; i < w; i++) p[i][f] = _fo[lo + i].Mag2;
        }
        // un segnale manipolato: molto forte quando il tasto è giù. Il rumore si misura su tutta la banda cercata
        var top = new double[w]; var low = new double[w];
        for (int i = 0; i < w; i++) { Array.Sort(p[i]); int a = frames * 3 / 4; double s = 0; for (int f = a; f < frames; f++) s += p[i][f]; top[i] = s / (frames - a); low[i] = p[i][frames / 3]; }
        // il filtro della radio può essere più stretto della banda cercata: fuori c'è silenzio e non conta come rumore, altrimenti il fruscio nel filtro sembrerebbe una nota
        double full = low.Order().ElementAt(w * 92 / 100); var inside = Enumerable.Range(0, w).Where(i => low[i] >= full / 10).Select(i => top[i]).Order().ToArray();
        var med = inside[inside.Length / 3]; int b = 0; for (int i = 1; i < w; i++) if (top[i] > top[b]) b = i;
        double ratio = top[b] / Math.Max(med, 1e-20); 
        double Peak(int i) { if (i <= 0 || i >= w - 1) return (lo + i) * hz; double l = Math.Log(top[i - 1] + 1e-20), c = Math.Log(top[i] + 1e-20), r = Math.Log(top[i + 1] + 1e-20), d = l - 2 * c + r; return (lo + i + (d < 0 ? 0.5 * (l - r) / d : 0)) * hz; }
        double t = Peak(b); bool near = Math.Abs(t - (FixedHz > 0 ? FixedHz : _tone)) < 14; _toneOk = ratio >= 4 && (near || _tone <= 0); if (FixedHz > 0) { _tone = FixedHz; if (!_toneOk) { int c = (int)Math.Round(FixedHz / hz) - lo; _toneOk = c < 1 || c >= w - 1 || Math.Max(top[c], Math.Max(top[c - 1], top[c + 1])) > 4 * med; } return; }
        if (ratio < 4) return; // niente di chiaro: resta la nota di prima
        int cur = (int)Math.Round(_tone / hz) - lo;
        if (_tone <= 0) { _tone = t; return; }
        if (near) { _tone += 0.3 * (t - _tone); _toneVotes = 0; return; }
        double have = cur >= 1 && cur < w - 1 ? Math.Max(top[cur], Math.Max(top[cur - 1], top[cur + 1])) : 0;
        if (Math.Abs(t - _toneNew) > 12) { _toneNew = t; _toneVotes = 0; }
        // a passaggio finito basta poco; a metà di un passaggio la nota nuova deve essere ben più forte
        if (top[b] > have * (_open ? 4 : 1.4) && ++_toneVotes >= (_open ? 3 : 1)) { if (_open) Commit(); Tail = _last = ""; _tone = t; _locked = false; _toneVotes = 0; _from = Math.Max(0, _n - (NetActive ? Rate * 3 : Rate * 3 / 2)); _idle = true; }
    }

    // ---------------- inviluppo ----------------
    private float[] Envelope(long a, double hz, double ms)
    {
        int m = (int)((_n - a) / Dec); var re = new float[m]; var im = new float[m]; double w = 2 * Math.PI * hz / Rate; double cr = Math.Cos(w), ci = -Math.Sin(w), r = Math.Cos(w * (a % Rate)), q = -Math.Sin(w * (a % Rate));
        for (int i = 0; i < m; i++)
        {
            double sr = 0, si = 0; long k = (a + (long)i * Dec) % RingLen;
            for (int j = 0; j < Dec; j++) { float v = _ring[k]; if (++k == RingLen) k = 0; sr += v * r; si += v * q; double t = r * cr - q * ci; q = r * ci + q * cr; r = t; }
            re[i] = (float)sr; im[i] = (float)si; if ((i & 63) == 0) { double g = 1 / Math.Sqrt(r * r + q * q); r *= g; q *= g; }
        }
        int h = Math.Max(2, (int)Math.Round(ms / 4)); var win = new float[2 * h + 1]; float sum = 0; for (int i = -h; i <= h; i++) sum += win[i + h] = (float)(0.5 + 0.5 * Math.Cos(Math.PI * i / (h + 1)));
        var e = new float[m];
        for (int i = 0; i < m; i++) { float x = 0, y = 0; int f = Math.Max(-h, -i), t = Math.Min(h, m - 1 - i); for (int j = f; j <= t; j++) { x += re[i + j] * win[j + h]; y += im[i + j] * win[j + h]; } e[i] = MathF.Sqrt(x * x + y * y) / sum; }
        return e;
    }

    /// <summary>Per ogni campione, quanto è più probabile il tasto giù del tasto su. Il livello segue l'evanescenza.</summary>
    private double[] Llr(float[] e, int skip, out bool signal, out double weight)
    {
        int m = e.Length; const int Blk = 125, Half = 400; // livello ogni 0,25 s su 1,6 s
        var sorted = (float[])e.Clone(); Array.Sort(sorted); double sigma = sorted[m / 10] / 0.55, g = sorted[(int)(m * 0.93)]; sigma = Math.Max(sigma, g * 0.05) + 1e-9;
        double Level(double p) { p /= sigma; return Math.Sqrt(Math.Max(0, p * p - 1)); }
        double sg = Level(g); int nb = m / Blk + 2; var lv = new double[nb];
        for (int b = 0; b < nb; b++) { int c = Math.Min(m - 1, b * Blk), f = Math.Max(0, c - Half), t = Math.Min(m, c + Half); if (t - f < 300) f = Math.Max(0, t - 300); var part = e[f..t]; Array.Sort(part); lv[b] = Math.Max(Level(part[(int)(part.Length * 0.88)]), 0.4 * sg); }
        signal = sg > 3.4; double band = 1000 / Math.Clamp(_dot, 18, 90) * 1.5; Snr = signal ? 20 * Math.Log10(sg) - 3 - 10 * Math.Log10(500 / band) : double.NaN;
        weight = 2 / (0.65 * Math.Clamp(_dot, 18, 90)); var o = new double[m];
        for (int i = 0; i < m; i++)
        {
            double b = (double)i / Blk; int k = (int)b; double s = Math.Max(3.6, lv[k] + (lv[k + 1] - lv[k]) * (b - k)), x = e[i] / sigma, a = x * s;
            o[i] = Math.Clamp(a - 0.5 * Math.Log(1 + 2 * Math.PI * a) - s * s / 2, -5, 5) * weight;
        }
        return o;
    }

    // ---------------- sequenza più probabile ----------------
    private sealed class Path { public double Score, MarkDot; public bool Ended; public List<(char C, bool Space, int End)> Chars = []; }

    private const int Q = 4, DotLo = 2, DotHi = 7, DashLo = 7, DashHi = 21, GapLo = 2, GapHi = 8, ChLo = 7, ChHi = 21, WdLo = 18, WdHi = 27; // durate in quarti di punto
    private static double[] Pen(int lo, int hi, double nominal, double sd, double bias = 0) { var p = new double[hi + 1]; for (int d = lo; d <= hi; d++) p[d] = -Math.Pow(Math.Log(d / (nominal * Q)) / sd, 2) / 2 + bias; return p; }
    private static readonly double[] PDot = Pen(DotLo, DotHi, 1, 0.24), PDash = Pen(DashLo, DashHi, 3, 0.2), PGap = Pen(GapLo, GapHi, 1, 0.3), PCh = Pen(ChLo, ChHi, 3, 0.28, -0.6), PWd = Pen(WdLo, WdHi, 6.5, 0.28, -1.6);

    private Path Viterbi(double[] llr, int skip, double dotMs)
    {
        double step = dotMs / Q / 2; int m = llr.Length - skip, T = (int)(m / step); var path = new Path(); if (T < 4) return path;
        var cum = new double[T + 1]; { double c = 0; int i = 0; for (int t = 1; t <= T; t++) { double to = t * step, from = (t - 1) * step; for (i = (int)from; i < to && i < m; i++) c += llr[skip + i] * (Math.Min(i + 1, to) - Math.Max(i, from)); cum[t] = c; } }
        int N = Nodes; var M = new double[(T + 1) * N]; var S = new double[(T + 1) * N]; Array.Fill(M, -1e9); Array.Fill(S, -1e9); var bM = new sbyte[M.Length]; var bS = new sbyte[M.Length];
        var C = new double[T + 1]; var I = new double[T + 1]; var bC = new short[T + 1]; var bI = new bool[T + 1]; var bR = new short[T + 1]; Array.Fill(C, -1e9); Array.Fill(I, -1e9);
        if (_idle) I[0] = 0; else { C[0] = 0; bC[0] = -1; } S[0] = I[0]; bR[0] = -1; // S[t*N] = pronto per una lettera nuova; bR: -1 dal silenzio, altrimenti durata della pausa
        for (int t = 1; t <= T; t++)
        {
            int o = t * N;
            // segni
            for (int d = DotLo; d <= DotHi && d <= t; d++) { double add = cum[t] - cum[t - d] + PDot[d]; int f = (t - d) * N; for (int n = 0; n < N; n++) { int c = Dot[n]; if (c < 0) continue; double v = S[f + n] + add; if (v > M[o + c]) { M[o + c] = v; bM[o + c] = (sbyte)d; } } }
            for (int d = DashLo; d <= DashHi && d <= t; d++) { double add = cum[t] - cum[t - d] + PDash[d]; int f = (t - d) * N; for (int n = 0; n < N; n++) { int c = Dash[n]; if (c < 0) continue; double v = S[f + n] + add; if (v > M[o + c]) { M[o + c] = v; bM[o + c] = (sbyte)d; } } }
            // lettera finita
            for (int n = 1; n < N; n++) { double v = M[o + n] + Prior[n]; if (v > C[t]) { C[t] = v; bC[t] = (short)n; } }
            // pause dentro la lettera
            for (int d = GapLo; d <= GapHi && d <= t; d++) { double add = PGap[d]; int f = (t - d) * N; for (int n = 1; n < N; n++) { double v = M[f + n] + add; if (v > S[o + n]) { S[o + n] = v; bS[o + n] = (sbyte)d; } } }
            // silenzio lungo
            I[t] = I[t - 1]; if (t >= WdHi && C[t - WdHi] - 2.2 > I[t]) { I[t] = C[t - WdHi] - 2.2; bI[t] = true; }
            double r = I[t]; short br = -1;
            for (int d = ChLo; d <= ChHi && d <= t; d++) if (C[t - d] + PCh[d] > r) { r = C[t - d] + PCh[d]; br = (short)d; }
            for (int d = WdLo; d <= WdHi && d <= t; d++) if (C[t - d] + PWd[d] > r) { r = C[t - d] + PWd[d]; br = (short)(100 + d); }
            S[o] = r - 0.3; bR[t] = br;
        }
        // fine: silenzio, pausa in corso o lettera in corso
        int et = T, en = 0, kind = 0; double best = I[T]; void Try(double v, int t, int n, int k) { if (v > best) { best = v; et = t; en = n; kind = k; } }
        for (int d = 0; d < WdHi && d < T; d++) Try(C[T - d] - (d > ChHi ? 1.6 : 0.3), T - d, 0, 1);
        for (int d = 0; d <= GapHi && d < T; d++) for (int n = 1; n < N; n++) Try(M[(T - d) * N + n] - 1.5, T - d, n, 2); // lettera a metà, anche nella pausa fra due segni
        path.Score = best; path.Ended = kind == 0 || kind == 1 && (T - et) >= 11 * Q / 2;
        // percorso all'indietro
        double ms = 0; int units = 0; int pos = et; bool sil = kind == 0; int node = kind == 2 ? en : 0; bool any = false;
        while (true)
        {
            if (sil) { while (pos > 0 && !bI[pos]) pos--; if (pos <= 0) break; pos -= WdHi; if (any && path.Chars.Count > 0) path.Chars[^1] = path.Chars[^1] with { Space = true }; sil = false; node = 0; }
            if (node == 0) { if (pos <= 0) break; node = bC[pos]; if (node < 0) break; }
            // lettera che finisce in pos, dal fondo
            int end = pos; char sg = Sign[node]; int cur = node, p = pos;
            while (true)
            {
                int d = bM[p * N + cur]; int par = -1; bool dash = false; for (int n = 0; n < N; n++) { if (Dot[n] == cur) { par = n; break; } if (Dash[n] == cur) { par = n; dash = true; break; } }
                ms += d; units += dash ? 3 : 1; p -= d; cur = par; if (cur == 0) break; p -= bS[p * N + cur];
            }
            if (sg != '\0') { path.Chars.Add((sg, false, skip + (int)(end * step))); any = true; } else any = false;
            int br = bR[p]; pos = p; node = 0;
            if (br < 0) { sil = true; continue; }
            if (br >= 100) { if (any) path.Chars[^1] = path.Chars[^1] with { Space = true }; pos -= br - 100; } else pos -= br;
            if (pos <= 0) break;
        }
        path.Chars.Reverse(); if (units > 0) path.MarkDot = ms / units * step * 2; return path;
    }
}
