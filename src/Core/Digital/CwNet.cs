using System.Numerics;
using System.Runtime.InteropServices;

namespace DxStation.Core.Digital;

/// <summary>
/// Rete neurale che legge il CW (motore AI). Addestrata su CW sintetico con rumore, evanescenza, QRM e QRN.
/// Ingresso: 9 bande larghe ±50 Hz intorno alla nota, ogni 5 ms, rispetto al rumore degli ultimi due secondi. Uscita: per ogni 20 ms la probabilità di ogni segno (CTC).
/// Tre convoluzioni, poi due strati GRU nei due sensi. Gira tutta qui, senza librerie.
/// </summary>
public sealed class CwNet
{
    public const int Rate = 12000, Hop = 60, Win = 240, Bands = 9, Down = 4;
    public static readonly string Vocab = "\0 " + string.Concat(CwCode.Table.Keys);
    private static readonly float[] Hann = Enumerable.Range(0, Win).Select(i => (float)(0.5 - 0.5 * Math.Cos(2 * Math.PI * i / Win))).ToArray();

    private readonly Dictionary<string, (int[] Shape, float[] W)> _p = [];
    private readonly int _h;

    private static CwNet? _shared; private static bool _tried;
    /// <summary>La rete inclusa nel programma; null se manca.</summary>
    public static CwNet? Shared
    {
        get
        {
            if (_tried) return _shared; _tried = true;
            try { using var s = typeof(CwNet).Assembly.GetManifestResourceStream("DxStation.Core.cwnet.bin"); if (s != null) _shared = new CwNet(s); } catch { _shared = null; }
            return _shared;
        }
    }

    public CwNet(Stream s)
    {
        using var r = new BinaryReader(s);
        if (new string(r.ReadChars(4)) != "CWNN") throw new InvalidDataException("rete CW non valida");
        r.ReadInt32(); _h = r.ReadInt32(); int n = r.ReadInt32();
        for (int i = 0; i < n; i++)
        {
            var name = new string(r.ReadChars(r.ReadInt32())); int nd = r.ReadInt32(); var sh = new int[nd]; int len = 1; for (int d = 0; d < nd; d++) len *= sh[d] = r.ReadInt32();
            var w = new float[len]; var b = r.ReadBytes(len * 4); Buffer.BlockCopy(b, 0, w, 0, b.Length); _p[name] = (sh, w);
        }
        if (_p["out.weight"].Shape[0] != Vocab.Length) throw new InvalidDataException("alfabeto della rete diverso");
    }

    /// <summary>Bande intorno alla nota: [banda][frame], log10 della potenza meno la mediana, come in addestramento.</summary>
    public static float[][] Features(ReadOnlySpan<float> x, double hz)
    {
        int fr = x.Length < Win ? 0 : (x.Length - Win) / Hop + 1; var o = new float[Bands][]; for (int b = 0; b < Bands; b++) o[b] = new float[fr];
        if (fr == 0) return o;
        var c = new float[Bands * Win]; var s = new float[Bands * Win];
        for (int b = 0; b < Bands; b++) { double w = 2 * Math.PI * (hz + (b - 4) * 40.0) / Rate; for (int k = 0; k < Win; k++) { c[b * Win + k] = (float)Math.Cos(w * k); s[b * Win + k] = (float)Math.Sin(w * k); } }
        var buf = new float[Win];
        for (int f = 0; f < fr; f++)
        {
            var seg = x.Slice(f * Hop, Win); for (int k = 0; k < Win; k++) buf[k] = seg[k] * Hann[k];
            for (int b = 0; b < Bands; b++) { float re = Dot(buf, c.AsSpan(b * Win, Win)), im = Dot(buf, s.AsSpan(b * Win, Win)); o[b][f] = (float)Math.Log10(re * re + im * im + 1e-20); }
        }
        // rumore locale: mediana di tutte le bande su ±1 s, ogni 0,25 s, interpolata (come in addestramento)
        int nb = Math.Max(1, fr / 50); var m = new float[nb]; var tmp = new List<float>(Bands * 400);
        for (int j = 0; j < nb; j++)
        {
            int ctr = 25 + 50 * j, lo = Math.Max(0, ctr - 200), hi = Math.Min(fr, ctr + 200); tmp.Clear();
            for (int b = 0; b < Bands; b++) for (int f = lo; f < hi; f++) tmp.Add(o[b][f]);
            tmp.Sort(); m[j] = tmp[(tmp.Count - 1) / 2]; // come torch.median: il più basso dei due centrali
        }
        for (int f = 0; f < fr; f++)
        {
            float fl; if (nb == 1) fl = m[0]; else { int j = Math.Clamp((f - 25) / 50, 0, nb - 2); float w = Math.Clamp((f - 25 - 50 * j) / 50f, 0, 1); fl = m[j] + (m[j + 1] - m[j]) * w; }
            for (int b = 0; b < Bands; b++) o[b][f] = Math.Clamp((o[b][f] - fl) * 0.5f, -2, 5);
        }
        return o;
    }

    /// <summary>Logaritmo delle probabilità: [frame ogni 20 ms][segno].</summary>
    public float[][] Run(float[][] feat)
    {
        var x = Conv(feat, "c1", 1); Relu(x); x = Conv(x, "c2", 2); Relu(x); x = Conv(x, "c3", 2); Relu(x);
        int T = x[0].Length; var seq = new float[T][]; for (int t = 0; t < T; t++) { seq[t] = new float[x.Length]; for (int c = 0; c < x.Length; c++) seq[t][c] = x[c][t]; }
        for (int l = 0; l < 2; l++)
        {
            var fw = Gru(seq, $"rnn.weight_ih_l{l}", $"rnn.weight_hh_l{l}", $"rnn.bias_ih_l{l}", $"rnn.bias_hh_l{l}", false);
            var bw = Gru(seq, $"rnn.weight_ih_l{l}_reverse", $"rnn.weight_hh_l{l}_reverse", $"rnn.bias_ih_l{l}_reverse", $"rnn.bias_hh_l{l}_reverse", true);
            for (int t = 0; t < T; t++) { var v = new float[2 * _h]; fw[t].CopyTo(v, 0); bw[t].CopyTo(v, _h); seq[t] = v; }
        }
        var (ow, ob) = (_p["out.weight"].W, _p["out.bias"].W); int V = ob.Length; var o = new float[T][];
        for (int t = 0; t < T; t++)
        {
            var y = new float[V]; float mx = float.NegativeInfinity;
            for (int v = 0; v < V; v++) { y[v] = ob[v] + Dot(seq[t], ow.AsSpan(v * 2 * _h, 2 * _h)); mx = Math.Max(mx, y[v]); }
            double z = 0; for (int v = 0; v < V; v++) z += Math.Exp(y[v] - mx); float lz = mx + (float)Math.Log(z); for (int v = 0; v < V; v++) y[v] -= lz;
            o[t] = y;
        }
        return o;
    }

    /// <summary>Lettura più probabile, frame per frame: (segno, frame in cui compare). ' ' = spazio.</summary>
    public static List<(char C, int Frame, float P)> Greedy(float[][] lp)
    {
        var o = new List<(char, int, float)>(); int prev = 0;
        for (int t = 0; t < lp.Length; t++)
        {
            int b = 0; for (int v = 1; v < lp[t].Length; v++) if (lp[t][v] > lp[t][b]) b = v;
            if (b != prev && b != 0) o.Add((Vocab[b], t, MathF.Exp(lp[t][b])));
            prev = b;
        }
        return o;
    }

    private float[][] Conv(float[][] x, string name, int stride)
    {
        var (sh, w) = _p[name + ".weight"]; var bias = _p[name + ".bias"].W; int oc = sh[0], ic = sh[1], k = sh[2], pad = k / 2, T = x[0].Length, To = (T + 2 * pad - k) / stride + 1;
        var o = new float[oc][];
        for (int c = 0; c < oc; c++)
        {
            var y = new float[To]; Array.Fill(y, bias[c]);
            for (int i = 0; i < ic; i++)
            {
                var xi = x[i]; int wb = (c * ic + i) * k;
                for (int j = 0; j < k; j++) { float wv = w[wb + j]; int off = j - pad; for (int t = 0; t < To; t++) { int u = t * stride + off; if ((uint)u < (uint)T) y[t] += wv * xi[u]; } }
            }
            o[c] = y;
        }
        return o;
    }
    private static void Relu(float[][] x) { foreach (var r in x) for (int i = 0; i < r.Length; i++) if (r[i] < 0) r[i] = 0; }

    private float[][] Gru(float[][] seq, string wi, string wh, string bi, string bh, bool reverse)
    {
        var (shi, Wi) = _p[wi]; var Wh = _p[wh].W; var Bi = _p[bi].W; var Bh = _p[bh].W; int H = _h, I = shi[1], T = seq.Length;
        var o = new float[T][]; var h = new float[H]; var gi = new float[3 * H]; var gh = new float[3 * H];
        for (int s = 0; s < T; s++)
        {
            int t = reverse ? T - 1 - s : s; var x = seq[t];
            for (int r = 0; r < 3 * H; r++) { gi[r] = Bi[r] + Dot(x, Wi.AsSpan(r * I, I)); gh[r] = Bh[r] + Dot(h, Wh.AsSpan(r * H, H)); }
            var nh = new float[H];
            for (int j = 0; j < H; j++)
            {
                float rr = Sig(gi[j] + gh[j]), z = Sig(gi[H + j] + gh[H + j]), n = MathF.Tanh(gi[2 * H + j] + rr * gh[2 * H + j]);
                nh[j] = (1 - z) * n + z * h[j];
            }
            h = nh; o[t] = nh;
        }
        return o;
    }
    private static float Sig(float v) => 1 / (1 + MathF.Exp(-v));

    private static float Dot(ReadOnlySpan<float> a, ReadOnlySpan<float> b)
    {
        int n = a.Length, i = 0; float s = 0;
        if (Vector.IsHardwareAccelerated && n >= Vector<float>.Count)
        {
            var va = MemoryMarshal.Cast<float, Vector<float>>(a); var vb = MemoryMarshal.Cast<float, Vector<float>>(b[..n]); var acc = Vector<float>.Zero;
            for (int k = 0; k < va.Length; k++) acc += va[k] * vb[k];
            s = Vector.Dot(acc, Vector<float>.One); i = va.Length * Vector<float>.Count;
        }
        for (; i < n; i++) s += a[i] * b[i];
        return s;
    }
}
