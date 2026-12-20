using System.Collections.Concurrent;

namespace DxStation.Core.Digital;

/// <summary>Parametri di FT8, FT4 e FT2. FT2 è FT4 a velocità doppia: cambia solo la durata dei simboli.</summary>
public sealed class FtxMode
{
    public const int Rate = 12000;
    public string Name { get; }
    /// <summary>Campioni per simbolo a 12 kHz.</summary>
    public int Nsps { get; }
    public double Slot { get; }
    /// <summary>Numero di toni (8 o 4) e bit per simbolo (3 o 2).</summary>
    public int Tones { get; }
    public int Bits { get; }
    public int Symbols { get; }
    public int[] SyncPos { get; }
    public int[] SyncTone { get; }
    public int SyncBlock { get; }
    public int[] DataPos { get; }
    /// <summary>Campioni della finestra di analisi (multipla del fattore di decimazione).</summary>
    public int Window { get; }
    public double Baud => (double)Rate / Nsps;
    public double Duration => Symbols * (double)Nsps / Rate;
    public double Bandwidth => Tones * Baud;
    internal float Bt { get; }
    internal bool Ramp => Tones == 4;

    private FtxMode(string name, int nsps, double slot, int tones, int window)
    {
        Name = name; Nsps = nsps; Slot = slot; Tones = tones; Window = window; Bt = tones == 8 ? 2f : 1f;
        var pos = new List<int>(); var tone = new List<int>();
        if (tones == 8)
        {
            Bits = 3; Symbols = 79; SyncBlock = 7;
            foreach (var s in new[] { 0, 36, 72 }) for (int i = 0; i < 7; i++) { pos.Add(s + i); tone.Add(new[] { 3, 1, 4, 0, 6, 5, 2 }[i]); }
        }
        else
        {
            Bits = 2; Symbols = 103; SyncBlock = 4;
            int[][] c = [[0, 1, 3, 2], [1, 0, 2, 3], [2, 3, 1, 0], [3, 2, 0, 1]];
            for (int s = 0; s < 4; s++) for (int i = 0; i < 4; i++) { pos.Add(s * 33 + i); tone.Add(c[s][i]); }
        }
        SyncPos = pos.ToArray(); SyncTone = tone.ToArray();
        DataPos = Enumerable.Range(0, Symbols).Where(i => !pos.Contains(i)).ToArray();
    }

    public static readonly FtxMode Ft8 = new("FT8", 1920, 15.0, 8, 192000), Ft4 = new("FT4", 576, 7.5, 4, 103680), Ft2 = new("FT2", 288, 3.75, 4, 51840);
    public static readonly FtxMode[] All = [Ft8, Ft4, Ft2];
    public static FtxMode ByName(string n) => All.FirstOrDefault(m => m.Name.Equals(n, StringComparison.OrdinalIgnoreCase)) ?? Ft8;

    internal static readonly int[] Gray8 = [0, 1, 3, 2, 5, 6, 4, 7], Gray4 = [0, 1, 3, 2];
    // FT4 e FT2 mescolano i 77 bit con questa sequenza per evitare lunghe serie di zeri
    internal static readonly byte[] Scramble = "01001010010111101000100110110100101100001000101001111001010101011011111000101".Select(c => (byte)(c - '0')).ToArray();

    /// <summary>Toni di un messaggio (senza i simboli di rampa).</summary>
    public int[] Encode(ReadOnlySpan<byte> bits77)
    {
        var b = bits77[..77].ToArray();
        if (Tones == 4) for (int i = 0; i < 77; i++) b[i] ^= Scramble[i];
        return TonesOf(Ldpc.Encode(b));
    }

    internal int[] TonesOf(byte[] cw)
    {
        var t = new int[Symbols]; var gray = Tones == 8 ? Gray8 : Gray4;
        for (int i = 0; i < SyncPos.Length; i++) t[SyncPos[i]] = SyncTone[i];
        for (int i = 0; i < DataPos.Length; i++)
        {
            int v = 0; for (int k = 0; k < Bits; k++) v = v << 1 | cw[i * Bits + k];
            t[DataPos[i]] = gray[v];
        }
        return t;
    }

    private float[]? _pulse;
    private float[] Pulse()
    {
        if (_pulse != null) return _pulse;
        var p = new float[3 * Nsps]; double k = Math.PI * Math.Sqrt(2 / Math.Log(2));
        for (int i = 0; i < p.Length; i++) { double t = (i - 1.5 * Nsps) / Nsps; p[i] = (float)(0.5 * (Erf(k * Bt * (t + 0.5)) - Erf(k * Bt * (t - 0.5)))); }
        return _pulse = p;
    }

    private static double Erf(double x)
    {
        double t = 1 / (1 + 0.5 * Math.Abs(x));
        double r = 1 - t * Math.Exp(-x * x - 1.26551223 + t * (1.00002368 + t * (0.37409196 + t * (0.09678418 + t * (-0.18628806 + t * (0.27886807 +
            t * (-1.13520398 + t * (1.48851587 + t * (-0.82215223 + t * 0.17087277)))))))));
        return x >= 0 ? r : -r;
    }

    /// <summary>
    /// Segnale complesso GFSK di ampiezza 1. f0 è la frequenza del tono più basso. Il campione 0 è l'inizio del primo simbolo di
    /// sincronismo; per FT4 e FT2 lead campioni lo precedono (simbolo di rampa).
    /// </summary>
    public Cpx[] Waveform(int[] tones, double f0, out int lead)
    {
        lead = Ramp ? Nsps : 0; var (f, start, len, edge) = Track(tones);
        var w = new Cpx[len]; double ph = 0, a = 2 * Math.PI / Rate, b = 2 * Math.PI / Nsps;
        for (int i = 0; i < len; i++)
        {
            float g = Envelope(i, len, edge);
            w[i] = new Cpx(g * (float)Math.Cos(ph), g * (float)Math.Sin(ph));
            ph += a * f0 + b * f[start + i];
            if (ph > 2 * Math.PI) ph -= 2 * Math.PI;
        }
        return w;
    }

    /// <summary>Secondi di rampa che precedono il primo simbolo di sincronismo.</summary>
    public double Lead => Ramp ? (double)Nsps / Rate : 0;

    /// <summary>Segnale da trasmettere, generato direttamente alla frequenza di campionamento della scheda audio.</summary>
    public float[] Audio(int[] tones, double f0, int rate)
    {
        var (f, start, len, edge) = Track(tones); double step = (double)Rate / rate, ph = 0; int n = (int)(len / step);
        var x = new float[n];
        for (int i = 0; i < n; i++)
        {
            double t = i * step; int k = Math.Min((int)t, len - 1), q = Math.Min(k + 1, len - 1); double u = t - k;
            x[i] = Envelope(t, len, edge) * (float)Math.Sin(ph);
            ph += 2 * Math.PI / rate * (f0 + Baud * (f[start + k] * (1 - u) + f[start + q] * u));
            if (ph > 2 * Math.PI) ph -= 2 * Math.PI;
        }
        return x;
    }

    private static float Envelope(double i, int len, int edge) =>
        i < edge ? (float)(0.5 - 0.5 * Math.Cos(Math.PI * i / edge)) : i >= len - edge ? (float)(0.5 - 0.5 * Math.Cos(Math.PI * Math.Max(0, len - 1 - i) / edge)) : 1;

    /// <summary>Andamento dei toni (in unità di tono, a 12 kHz), con inizio, lunghezza e durata delle rampe.</summary>
    private (float[] F, int Start, int Len, int Edge) Track(int[] tones)
    {
        int ns = Nsps, n = tones.Length;
        var pulse = Pulse();
        var f = new float[(n + 2) * ns]; // il simbolo j occupa [j, j+3) simboli, centrato su j+1
        void Add(int j, int tone) { for (int i = 0; i < 3 * ns; i++) { int k = j * ns + i; if (k >= 0 && k < f.Length) f[k] += pulse[i] * tone; } }
        for (int j = 0; j < n; j++) Add(j, tones[j]);
        if (!Ramp) { Add(-1, tones[0]); Add(n, tones[n - 1]); }
        return (f, Ramp ? 0 : ns, Ramp ? (n + 2) * ns : n * ns, Ramp ? ns : ns / 8);
    }
}

public sealed record FtxDecode(string Message, double Freq, double Dt, int Snr, int Pass, bool Osd, int Hard = 0, double Dist = 0, int Sync = 0);

/// <summary>Decodifica un intervallo di trasmissione di FT8, FT4 o FT2 da audio a 12 kHz.</summary>
public sealed class FtxDecoder
{
    private const int Sps = 32; // campioni per simbolo dopo la decimazione
    private readonly FtxMode _m;
    private readonly CallHashes _hashes;
    public double MinFreq { get; set; } = 200;
    public double MaxFreq { get; set; } = 3500;
    public int Passes { get; set; } = 3;
    public int Threads { get; set; } = Math.Clamp(Environment.ProcessorCount - 2, 1, 12);

    public FtxDecoder(FtxMode mode, CallHashes? hashes = null) { _m = mode; _hashes = hashes ?? new CallHashes(); }

    private sealed record Cand(double F, double T, float S);
    private sealed record Hit(byte[] Cw, int[] Tones, double F, double T, double Snr, bool Osd, int Hard, double Dist, int Sync);

    /// <param name="audio">Campioni dall'inizio dell'intervallo (qualsiasi scala).</param>
    /// <param name="onDecode">Chiamata appena un messaggio è pronto, per mostrarlo senza aspettare la fine.</param>
    public List<FtxDecode> Decode(ReadOnlySpan<float> audio, Action<FtxDecode>? onDecode = null, CancellationToken ct = default)
    {
        int n = (int)(_m.Slot * FtxMode.Rate);
        var x = new float[n];
        audio[..Math.Min(n, audio.Length)].CopyTo(x);
        double p = 0; foreach (var v in x) p += v * (double)v;
        var found = new List<FtxDecode>();
        if (p <= 0) return found;
        float g = (float)(1 / Math.Sqrt(p / n)); for (int i = 0; i < n; i++) x[i] *= g;

        var seen = new Dictionary<string, double>();
        var tried = new HashSet<(int, int)>();
        float[]? noise = null;
        for (int pass = 1; pass <= Passes && !ct.IsCancellationRequested; pass++)
        {
            var spec = FullSpectrum(x);
            noise ??= Noise(spec);
            var cands = Candidates(x, pass);
            var hits = new ConcurrentBag<Hit>();
            Parallel.ForEach(cands, new ParallelOptions { MaxDegreeOfParallelism = Threads }, (c, st) =>
            {
                if (ct.IsCancellationRequested) { st.Stop(); return; }
                var h = Try(c, spec, noise);
                if (h != null) hits.Add(h);
            });
            int fresh = 0;
            foreach (var h in hits.OrderByDescending(h => h.Snr))
            {
                var key = string.Concat(h.Cw.Take(77));
                if (seen.TryGetValue(key, out var f0) && Math.Abs(f0 - h.F) < _m.Bandwidth) continue;
                var bits = h.Cw[..77];
                if (_m.Tones == 4) for (int i = 0; i < 77; i++) bits[i] ^= FtxMode.Scramble[i];
                if (h.Osd && !Plausible(bits)) continue;
                var text = Message77.Unpack(bits, _hashes);
                if (text == null || (h.Osd && (text.Contains("<...> ") && bits[74] == 1 || KnownCall != null && !CallsKnown(text)))) continue; // bits[74]: nominativo speciale
                seen[key] = h.F; fresh++;
                if (pass < Passes) Subtract(x, h);
                var d = new FtxDecode(text, Math.Round(h.F), Math.Round(h.T - 0.5, 2), (int)Math.Round(h.Snr), pass, h.Osd, h.Hard, Math.Round(h.Dist, 3), h.Sync);
                found.Add(d); onDecode?.Invoke(d);
            }
            if (fresh == 0) break;
        }
        return found;
    }

    /// <summary>Solo per le prove: dice a che punto si perde un segnale di cui si conoscono frequenza e inizio.</summary>
    public string Explain(float[] x, double f, double t)
    {
        var spec = FullSpectrum(x); var noise = Noise(spec); var c = Candidates(x, 1);
        var near = c.Where(k => Math.Abs(k.F - f) < _m.Baud && Math.Abs(k.T - t) < 0.6 / _m.Baud).ToList(); var perfect = Try(new Cand(f, t, 9), spec, noise);
        return $"candidati {c.Count}, vicini [{string.Join("; ", near.Select(k => $"pos {c.IndexOf(k)} dF {(k.F - f) / _m.Baud:0.00} dT {(k.T - t) * _m.Baud:0.00} S {k.S:0.00} -> {(Try(k, spec, noise) != null ? "ok" : "no")}"))}], con valori esatti {(perfect != null ? "ok" : "no")}";
    }

    /// <summary>Filtro in più per le decodifiche deboli: scarta i tipi di messaggio rari, quasi sempre falsi.</summary>
    private static bool Plausible(byte[] bits)
    {
        int i3 = bits[74] * 4 + bits[75] * 2 + bits[76], n3 = bits[71] * 4 + bits[72] * 2 + bits[73];
        if (i3 == 4) return true;
        if (i3 != 1) return i3 == 0 && n3 == 1;
        // niente suffissi /R o /P e niente "R + locatore": se sono veri arrivano comunque con segnali un po' più forti
        int g = 0; for (int i = 59; i < 74; i++) g = g << 1 | bits[i];
        return bits[28] == 0 && bits[57] == 0 && !(bits[58] == 1 && g < 32405);
    }

    /// <summary>Dice se un nominativo ha il prefisso di un paese esistente (facoltativa).</summary>
    public Func<string, bool>? KnownCall { get; set; }

    private bool CallsKnown(string text)
    {
        var w = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        foreach (var c in w.Take(2))
            if (c.Length >= 3 && c[0] != '<' && c.Any(char.IsDigit) && c.Any(char.IsLetter) && !KnownCall!(c)) return false;
        return true;
    }

    // ---------- ricerca dei segnali ----------
    private Cpx[] FullSpectrum(float[] x)
    {
        // due spettri reali in uno: la metà alta non serve, basta una trasformata complessa
        var a = new Cpx[_m.Window]; var o = new Cpx[_m.Window];
        for (int i = 0; i < x.Length; i++) a[i].Re = x[i];
        Fft.Get(_m.Window).Run(a, o);
        return o;
    }

    /// <summary>Densità di rumore (potenza per Hz) ogni 50 Hz, stimata dalla parte bassa dello spettro in una finestra di 400 Hz.</summary>
    private float[] Noise(Cpx[] spec)
    {
        double df = (double)FtxMode.Rate / _m.Window; int per = Math.Max(1, (int)(5 / df));
        int bins = (int)(6000 / 5);
        var s = new float[bins];
        for (int b = 0; b < bins; b++) { double t = 0; int i0 = (int)(b * 5 / df); for (int i = 0; i < per; i++) t += spec[i0 + i].Mag2; s[b] = (float)(t / per); }
        var r = new float[121]; int samples = (int)(_m.Slot * FtxMode.Rate);
        for (int k = 0; k < r.Length; k++)
        {
            int lo = Math.Max(0, k * 10 - 40), hi = Math.Min(bins, k * 10 + 40);
            var w = s[lo..hi]; Array.Sort(w);
            float avgInto = 0; int c = Math.Max(1, w.Length / 3); for (int i = 0; i < c; i++) avgInto += w[i];
            // |X|²/(N·fs) = potenza per Hz (bilatera); 1.1 compensa la scelta dei valori più bassi
            r[k] = (float)(avgInto / c * 1.1 / samples / FtxMode.Rate);
        }
        return r;
    }

    private List<Cand> Candidates(float[] x, int pass)
    {
        int ns = _m.Nsps, hop = ns / 4, len = 2 * ns, steps = (x.Length + ns) / hop, M = _m.Tones;
        double df = (double)FtxMode.Rate / len;
        int i0 = Math.Max(2, (int)(MinFreq / df)), i1 = Math.Min(len / 2 - 2 * M - 2, (int)(MaxFreq / df)), width = i1 - i0 + 2 * M + 2;
        if (i1 <= i0) return [];
        // potenza[passo][frequenza]: ogni spettro copre un simbolo e parte da passo*hop - ns/2 ... così si vedono anche i segnali in anticipo
        var pw = new float[steps][]; var fft = Fft.Get(len);
        int lead = ns; // i passi partono un simbolo prima dell'inizio
        Parallel.For(0, steps, new ParallelOptions { MaxDegreeOfParallelism = Threads }, () => (new Cpx[len], new Cpx[len]), (t, _, buf) =>
        {
            var (a, o) = buf; int s0 = t * hop - lead;
            Array.Clear(a);
            for (int i = 0; i < ns; i++) { int k = s0 + i; if (k >= 0 && k < x.Length) a[i].Re = x[k]; }
            fft.Run(a, o);
            var r = new float[width]; for (int i = 0; i < width; i++) r[i] = o[i0 + i].Mag2;
            pw[t] = r; return buf;
        }, _ => { });

        int used = M == 8 ? 7 : 4; // toni che compaiono nel sincronismo
        // inizio del segnale: da 2 s prima del previsto fino a quando ne resta almeno il 75% (limiti più stretti per i modi veloci)
        double early = _m.Slot > 10 ? 2.0 : _m.Slot > 5 ? 1.0 : 0.6;
        int lagLo = (int)((0.5 - early) * FtxMode.Rate) / hop, lagHi = (int)Math.Min((0.5 + 2.6) * FtxMode.Rate, x.Length - 0.80 * _m.Symbols * ns) / hop;
        int offs = lead / hop;
        var best = new List<Cand>[i1 - i0];
        int nb = _m.SyncPos.Length / _m.SyncBlock;
        Parallel.For(0, i1 - i0, new ParallelOptions { MaxDegreeOfParallelism = Threads }, f =>
        {
            var met = new float[lagHi - lagLo + 1];
            Span<float> sig = stackalloc float[nb], tot = stackalloc float[nb];
            for (int lag = lagLo; lag <= lagHi; lag++)
            {
                sig.Clear(); tot.Clear();
                for (int k = 0; k < _m.SyncPos.Length; k++)
                {
                    int t = lag + 4 * _m.SyncPos[k] + offs;
                    if (t < 0 || t >= steps) continue;
                    var r = pw[t]; int b = k / _m.SyncBlock;
                    sig[b] += r[f + 2 * _m.SyncTone[k]];
                    float s = 0; for (int q = 0; q < used; q++) s += r[f + 2 * q];
                    tot[b] += s;
                }
                float S = 0, T = 0; foreach (var v in sig) S += v; foreach (var v in tot) T += v;
                float a = S / Math.Max(1e-20f, (T - S) / (used - 1));
                // senza il primo blocco: recupera chi ha iniziato tardi o è coperto all'inizio
                float S2 = S - sig[0], T2 = T - tot[0], c = S2 / Math.Max(1e-20f, (T2 - S2) / (used - 1));
                met[lag - lagLo] = Math.Max(a, c * 0.92f);
            }
            // il massimo e, se lontano nel tempo, anche il secondo
            var l = new List<Cand>(2);
            for (int z = 0; z < 2; z++)
            {
                int m = 0; for (int i = 1; i < met.Length; i++) if (met[i] > met[m]) m = i;
                if (met[m] <= 0) break;
                l.Add(new Cand((i0 + f) * df, (m + lagLo) * hop / (double)FtxMode.Rate, met[m]));
                for (int i = Math.Max(0, m - 4); i <= Math.Min(met.Length - 1, m + 4); i++) met[i] = 0;
            }
            best[f] = l;
        });
        // si tengono i massimi locali: due candidati vicini in tempo e frequenza sono lo stesso segnale
        float thr = M == 8 ? 1.45f : 1.35f; int max = _m.Slot > 10 ? 320 : 220;
        var keep = new List<Cand>();
        foreach (var c in best.SelectMany(b => b).Where(c => c.S >= thr).OrderByDescending(c => c.S))
        {
            bool near = false;
            foreach (var k in keep) if (Math.Abs(k.F - c.F) < 0.8 * _m.Baud && Math.Abs(k.T - c.T) < 0.3 * ns / FtxMode.Rate) { near = true; break; }
            if (!near) keep.Add(c);
            if (keep.Count >= max) break;
        }
        return keep;
    }

    // ---------- demodulazione di un candidato ----------
    private static readonly Cpx[] Tw = Enumerable.Range(0, Sps).Select(i => new Cpx((float)Math.Cos(-2 * Math.PI * i / Sps), (float)Math.Sin(-2 * Math.PI * i / Sps))).ToArray();

    /// <summary>Porta in banda base il segnale che inizia a f0: il tono 0 va a frequenza zero, 32 campioni per simbolo.</summary>
    private Cpx[] Baseband(Cpx[] spec, double f0)
    {
        int nb = _m.Window * Sps / _m.Nsps; double df = (double)FtxMode.Rate / _m.Window;
        int c = (int)Math.Round(f0 / df), lo = (int)(-1.5 * _m.Baud / df), hi = (int)((_m.Tones + 0.5) * _m.Baud / df), taper = (int)(0.5 * _m.Baud / df);
        var a = new Cpx[nb]; var o = new Cpx[nb];
        for (int i = lo; i <= hi; i++)
        {
            int k = c + i; if (k <= 0 || k >= _m.Window / 2) continue;
            float g = 1; int e = Math.Min(i - lo, hi - i); if (e < taper) g = 0.5f - 0.5f * MathF.Cos(MathF.PI * e / taper);
            a[(i + nb) % nb] = new Cpx(spec[k].Re * g, spec[k].Im * g);
        }
        Fft.Get(nb, true).Run(a, o);
        return o;
    }

    /// <summary>Correlazione con i simboli di sincronismo, sommati in modo coerente a gruppi di g.</summary>
    private float SyncPower(Cpx[] c, int start, double dfSym, int g)
    {
        float total = 0; var acc = new Cpx(); int inGroup = 0;
        double w = -2 * Math.PI * dfSym / Sps; // dfSym: errore di frequenza in unità di baud
        var rot = new Cpx((float)Math.Cos(w), (float)Math.Sin(w));
        for (int k = 0; k < _m.SyncPos.Length; k++)
        {
            int p = _m.SyncPos[k] * Sps, s = start + p, tone = _m.SyncTone[k];
            if (s >= 0 && s + Sps <= c.Length)
            {
                var z = new Cpx(); double ph = w * p; var r = new Cpx((float)Math.Cos(ph), (float)Math.Sin(ph));
                for (int i = 0; i < Sps; i++) { z += c[s + i] * Tw[i * tone & (Sps - 1)] * r; r *= rot; }
                acc += z;
            }
            if (++inGroup == g || (k + 1) % _m.SyncBlock == 0) { total += acc.Mag2; acc = new Cpx(); inGroup = 0; }
        }
        return total;
    }

    private Hit? Try(Cand cand, Cpx[] spec, float[] noise)
    {
        double fsb = _m.Baud * Sps, f = cand.F;
        var c = Baseband(spec, f);
        double df0 = (double)FtxMode.Rate / _m.Window; f = Math.Round(f / df0) * df0;
        int i0 = (int)Math.Round(cand.T * fsb), full = _m.SyncBlock, half = full == 7 ? 3 : 4;
        // griglia tempo x frequenza: con segnali deboli il massimo assoluto può essere un lobo secondario, quindi si provano i migliori
        const int NF = 23, NT = 17; const double FS = 0.055;
        var grid = new float[NF, NT];
        for (int q = 0; q < NF; q++) for (int k = 0; k < NT; k++) grid[q, k] = SyncPower(c, i0 + k - NT / 2, (q - NF / 2) * FS, half);
        float top = 0;
        for (int hyp = 0; hyp < Hypotheses; hyp++)
        {
            int bq = 0, bk = 0; for (int q = 0; q < NF; q++) for (int k = 0; k < NT; k++) if (grid[q, k] > grid[bq, bk]) { bq = q; bk = k; }
            float v0 = grid[bq, bk]; if (hyp == 0) top = v0; if (v0 <= 0 || v0 < 0.6f * top) break;
            for (int q = Math.Max(0, bq - 2); q <= Math.Min(NF - 1, bq + 2); q++) for (int k = Math.Max(0, bk - 5); k <= Math.Min(NT - 1, bk + 5); k++) grid[q, k] = 0;
            int bestI = i0 + bk - NT / 2; double bestF = (bq - NF / 2) * FS, fine = bestF; float best = 0;
            for (int q = -3; q <= 3; q++) { double d = bestF + q * 0.015; var v = SyncPower(c, bestI, d, full); if (v > best) { best = v; fine = d; } }
            var hit = Demod(c, f, bestI, fine, noise);
            if (hit != null) return hit;
        }
        return null;
    }

    public int Hypotheses { get; set; } = 3;

    private Hit? Demod(Cpx[] c, double f, int bestI, double bestF, float[] noise)
    {
        double baud = _m.Baud, fsb = baud * Sps;
        // spettro di ogni simbolo: un valore complesso per tono
        int M = _m.Tones, ns = _m.Symbols; var s = new Cpx[ns * M];
        double w = -2 * Math.PI * bestF / Sps;
        for (int k = 0; k < ns; k++)
        {
            int st = bestI + k * Sps; if (st < 0 || st + Sps > c.Length) continue;
            double ph = w * k * Sps; var r = new Cpx((float)Math.Cos(ph), (float)Math.Sin(ph)); var rot = new Cpx((float)Math.Cos(w), (float)Math.Sin(w));
            Span<Cpx> y = stackalloc Cpx[Sps];
            for (int i = 0; i < Sps; i++) { y[i] = c[st + i] * r; r *= rot; }
            for (int t = 0; t < M; t++) { var z = new Cpx(); for (int i = 0; i < Sps; i++) z += y[i] * Tw[i * t & (Sps - 1)]; s[k * M + t] = z; }
        }
        int ok = 0;
        for (int k = 0; k < _m.SyncPos.Length; k++)
        {
            int o = _m.SyncPos[k] * M, m = 0; for (int t = 1; t < M; t++) if (s[o + t].Mag2 > s[o + m].Mag2) m = t;
            if (m == _m.SyncTone[k]) ok++;
        }
        if (ok < (M == 8 ? 7 : 7)) return null;

        var sets = Metrics(s);
        byte[]? cw = null; bool osd = false; int hardBits = 0; double distance = 0;
        var sum = new float[Ldpc.N];
        foreach (var l in sets) { cw = Ldpc.Bp(l, 30, null); if (cw != null) break; }
        if (cw == null && ok >= (M == 8 ? 8 : 8))
            foreach (var l in sets)
            {
                Array.Clear(sum); Ldpc.Bp(l, 4, sum);
                foreach (var v in new[] { l, sum })
                {
                    var (o, hard, dist) = Ldpc.Osd(v);
                    if (o == null) continue;
                    // quanto la parola trovata contraddice il segnale: oltre questi limiti sono quasi solo false decodifiche
                    int h2 = 0; float d2 = 0, tot = 0;
                    for (int i = 0; i < Ldpc.N; i++) { tot += MathF.Abs(l[i]); if (l[i] > 0 != (o[i] == 1)) { h2++; d2 += MathF.Abs(l[i]); } }
                    if (h2 <= MaxHard && d2 / tot <= MaxDist) { cw = o; osd = true; hardBits = h2; distance = d2 / tot; break; }
                }
                if (cw != null) break;
            }
        if (cw == null) return null;

        var tones = _m.TonesOf(cw);
        double sig = 0; int cnt = 0;
        for (int k = 0; k < ns; k++) { int st = bestI + k * Sps; if (st < 0 || st + Sps > c.Length) continue; sig += s[k * M + tones[k]].Mag2; cnt++; }
        // ampiezza del segnale reale: |z| = A/2 · N · Sps; potenza A²/2. Si toglie il contributo del rumore.
        double N0 = noise[Math.Clamp((int)Math.Round((f + _m.Bandwidth / 2) / 50), 0, noise.Length - 1)]; // per Hz, bilatero
        double zz = sig / Math.Max(1, cnt) / ((double)Sps * Sps);
        double pow = 2 * zz - 2 * N0 * baud * Scale2;
        double snr = 10 * Math.Log10(Math.Max(pow, 1e-12) / (2 * N0 * 2500 * Scale2));
        return new Hit(cw, tones, f + bestF * baud, bestI / fsb, Math.Clamp(snr, -26, 49), osd, hardBits, distance, ok);
    }

    /// <summary>La trasformata inversa non normalizzata lascia nei campioni in banda base un fattore Window: qui al quadrato.</summary>
    private double Scale2 => (double)_m.Window * _m.Window;
    public int MaxHard { get; set; } = 36;
    public float MaxDist { get; set; } = 0.16f;

    // ---------- affidabilità dei bit ----------
    private List<float[]> Metrics(Cpx[] s)
    {
        int M = _m.Tones, B = _m.Bits; var gray = M == 8 ? FtxMode.Gray8 : FtxMode.Gray4;
        int[] groups = M == 8 ? [1, 2, 3] : [1, 2, 4];
        var res = new List<float[]>(); var ratio = new float[Ldpc.N];
        foreach (int g in groups)
        {
            var l = new float[Ldpc.N];
            int nd = _m.DataPos.Length;
            for (int run = 0; run < nd; run += 29) // tratti di 29 simboli tra un sincronismo e l'altro
                for (int k = 0; k < 29; k += g)
                {
                    int q = Math.Min(g, 29 - k), bits = q * B, combos = 1 << bits;
                    Span<float> m1 = stackalloc float[bits], m0 = stackalloc float[bits]; float top = 0;
                    for (int v = 0; v < combos; v++)
                    {
                        var z = new Cpx();
                        for (int j = 0; j < q; j++) z += s[_m.DataPos[run + k + j] * M + gray[v >> (q - 1 - j) * B & (M - 1)]];
                        float a = MathF.Sqrt(z.Mag2); if (a > top) top = a;
                        for (int b = 0; b < bits; b++) if ((v >> (bits - 1 - b) & 1) != 0) { if (a > m1[b]) m1[b] = a; } else if (a > m0[b]) m0[b] = a;
                    }
                    for (int b = 0; b < bits; b++)
                    {
                        int i = (run + k) * B + b; l[i] = m1[b] - m0[b];
                        if (g == 1) ratio[i] = l[i] / Math.Max(top, 1e-12f);
                    }
                }
            Normalize(l); res.Add(l);
        }
        var avg = new float[Ldpc.N]; foreach (var l in res) for (int i = 0; i < avg.Length; i++) avg[i] += l[i];
        Normalize(avg); Normalize(ratio); res.Add(avg); res.Add(ratio);
        return res;
    }

    private static void Normalize(float[] l)
    {
        double a = 0, b = 0; foreach (var v in l) { a += v; b += v * (double)v; }
        a /= l.Length; b /= l.Length; double sd = Math.Sqrt(Math.Max(1e-20, b - a * a));
        float g = (float)(2.83 / sd); for (int i = 0; i < l.Length; i++) l[i] *= g;
    }

    // ---------- sottrazione ----------
    /// <summary>Ricostruisce il segnale decodificato, ne stima ampiezza e fase nel tempo e lo toglie dall'audio.</summary>
    private void Subtract(float[] x, Hit h)
    {
        var w = _m.Waveform(h.Tones, h.F, out int lead);
        int s0 = (int)Math.Round(h.T * FtxMode.Rate) - lead;
        int half = _m.Nsps * (_m.Tones == 8 ? 1 : 2); // mezza finestra del filtro che segue l'evanescenza
        // allineamento fine: si sceglie lo spostamento che toglie più energia
        int step = _m.Nsps / Sps; double e0 = Residual(x, w, s0, half), em = Residual(x, w, s0 - step, half), ep = Residual(x, w, s0 + step, half);
        double den = em - 2 * e0 + ep; int adj = den > 0 ? (int)Math.Round(Math.Clamp(0.5 * (em - ep) / den, -1, 1) * step) : em < ep ? -step : step;
        var a = Envelope(x, w, s0 + adj, half);
        for (int i = 0; i < w.Length; i++) { int k = s0 + adj + i; if (k >= 0 && k < x.Length) x[k] -= 2 * (a[i].Re * w[i].Re - a[i].Im * w[i].Im); }
    }

    private static double Residual(float[] x, Cpx[] w, int s0, int half)
    {
        // energia tolta = -somma|a|²: basta l'inviluppo
        var a = Envelope(x, w, s0, half); double e = 0; foreach (var v in a) e -= v.Mag2; return e;
    }

    /// <summary>Media mobile con finestra di Hann del prodotto audio × segnale coniugato, calcolata con somme progressive.</summary>
    private static Cpx[] Envelope(float[] x, Cpx[] w, int s0, int half)
    {
        int n = w.Length; double om = Math.PI / half;
        // prefissi di z, z·e^{+jωk} e z·e^{-jωk}
        var p = new (double R, double I, double R1, double I1, double R2, double I2)[n + 1];
        double cs = Math.Cos(om), sn = Math.Sin(om), c = 1, s = 0;
        for (int i = 0; i < n; i++)
        {
            int k = s0 + i; double v = k >= 0 && k < x.Length ? x[k] : 0, re = v * w[i].Re, im = -v * w[i].Im;
            var q = p[i];
            p[i + 1] = (q.R + re, q.I + im, q.R1 + re * c - im * s, q.I1 + re * s + im * c, q.R2 + re * c + im * s, q.I2 - re * s + im * c);
            (c, s) = (c * cs - s * sn, s * cs + c * sn);
        }
        var o = new Cpx[n]; c = 1; s = 0;
        for (int i = 0; i < n; i++)
        {
            int lo = Math.Max(0, i - half), hi = Math.Min(n, i + half + 1); var A = p[lo]; var B = p[hi];
            double r1 = B.R1 - A.R1, i1 = B.I1 - A.I1, r2 = B.R2 - A.R2, i2 = B.I2 - A.I2;
            double re = 0.5 * (B.R - A.R) + 0.25 * (r1 * c + i1 * s + r2 * c - i2 * s), im = 0.5 * (B.I - A.I) + 0.25 * (i1 * c - r1 * s + i2 * c + r2 * s);
            // somma dei pesi effettivi ai bordi
            double wgt = 0.5 * (hi - lo) + 0.5 * (SinSum(hi - 1 - i, om) - SinSum(lo - 1 - i, om));
            o[i] = new Cpx((float)(re / wgt), (float)(im / wgt));
            (c, s) = (c * cs - s * sn, s * cs + c * sn);
        }
        return o;
        // somma di cos(ωk) per k da 0 a m (anche negativo)
        static double SinSum(int m, double w) => Math.Sin((m + 0.5) * w) / (2 * Math.Sin(w / 2));
    }
}
