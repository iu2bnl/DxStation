// Ricezione SuperFox (modo Hound delle DXpedition in FT8).
//
// Porting in C# del ricevitore SuperFox di WSJT-X (lib/superfox: qpc_sync, sfox_demod, qpc_decode2,
// qpc_likelihoods2, qpc_snr, sfox_unpack; Joseph Taylor K1JT e altri, GNU GPL versione 3) e del
// decodificatore polare q-ario di Nico Palermo IV3NWV (np_qpc.c, qpc_fwht.c, GNU GPL versione 3).
// L'impronta per il controllo è lookup3 di Bob Jenkins (nhash2.c, pubblico dominio).
//
// Le posizioni dei 50 simboli del messaggio nel codice polare (127,50) non vengono dal file di WSJT-X
// qpc_n127k50q128.c, le cui tabelle sono riservate dall'autore: sono quelle MISURATE da JTDX_CONTEST
// (CE3TSK, lib/superfox/qpc/qpc_measured.c) sulla sequenza di toni di una trasmissione dello stesso
// WSJT-X; JTDX_CONTEST non rivendica alcun diritto su quei numeri.
//
// Questo file è distribuito con licenza GNU GPL versione 3 o successiva.

namespace DxStation.Core.Digital;

/// <summary>Un messaggio letto da un segnale SuperFox.</summary>
public sealed record SuperFoxMessage(string Text, int Snr, double Dt, double Freq);

/// <summary>Codice polare q-ario (127,50), Q = 128, del SuperFox.</summary>
public static class QpcCode
{
    public const int N = 128, K = 50, Q = 128, Log2N = 7;
    /// <summary>Simbolo k del messaggio → posizione tra i 128 ingressi della trasformata (misurate da JTDX_CONTEST).</summary>
    public static readonly int[] XPos = [1, 2, 3, 4, 5, 6, 8, 9, 10, 12, 16, 32, 17, 18, 64, 20, 33, 34, 24, 7, 11, 36, 13, 19, 14, 65, 40, 21, 66, 22, 35, 68, 25, 48, 37, 26, 72, 15, 38, 28, 41, 67, 23, 80, 42, 69, 49, 96, 44, 27];
    private static readonly bool[] Info = MakeInfo();
    private static bool[] MakeInfo() { var b = new bool[N]; foreach (int p in XPos) b[p] = true; return b; }

    /// <summary>Trasformata polare (è l'inversa di sé stessa).</summary>
    public static void Transform(byte[] y)
    {
        for (int k = 0; k < Log2N; k++)
        {
            int step = 1 << k, group = step << 1;
            for (int g = 0; g < N; g += group) for (int m = 0; m < step; m++) y[g + m + step] ^= y[g + m];
        }
    }

    /// <summary>Parola di codice di 128 simboli (il primo è sempre zero e non si trasmette).</summary>
    public static byte[] Encode(ReadOnlySpan<byte> x)
    {
        var y = new byte[N]; for (int k = 0; k < K; k++) y[XPos[k]] = x[k]; Transform(y); return y;
    }

    /// <summary>Decodifica: py = 128 righe da 128 probabilità (riga 0 ignorata: simbolo non trasmesso).</summary>
    public static void Decode(float[] py, byte[] xdec, byte[] ydec)
    {
        Array.Clear(py, 0, Q); py[0] = 1; // simbolo 0 noto: zero
        var x = new byte[N]; var w = new Work();
        Rec(w, 0, x, 0, ydec, 0, py, 0, N);
        for (int k = 0; k < K; k++) xdec[k] = x[XPos[k]];
    }

    private sealed class Work
    {
        public readonly float[][] L = new float[Log2N + 1][], H = new float[Log2N + 1][];
        public readonly float[] A = new float[Q], B = new float[Q];
        public Work() { for (int d = 0, rows = N / 2; d < Log2N; d++, rows /= 2) { L[d] = new float[rows * Q]; H[d] = new float[rows * Q]; } }
    }

    private static void Rec(Work w, int depth, byte[] xdec, int xo, byte[] ydec, int yo, float[] py, int po, int rows)
    {
        if (rows == 1)
        {
            int best = 0; float max = py[po]; for (int k = 1; k < Q; k++) if (py[po + k] > max) { max = py[po + k]; best = k; }
            xdec[xo] = (byte)best; ydec[yo] = Info[xo] ? (byte)best : (byte)0;
            return;
        }
        int next = rows >> 1, size = next * Q; float[] pl = w.L[depth], ph = w.H[depth];
        Array.Copy(py, po, pl, 0, size); Array.Copy(py, po + size, ph, 0, size);
        for (int r = 0; r < next; r++) Conv(w, ph, r * Q, pl, r * Q, ph, r * Q);
        Rec(w, depth + 1, xdec, xo + next, ydec, yo + next, ph, 0, next);
        for (int r = 0; r < next; r++) { int hd = ydec[yo + next + r]; for (int k = 0; k < Q; k++) ph[r * Q + k] = py[po + size + r * Q + (k ^ hd)]; }
        for (int r = 0; r < next; r++) Mul(pl, r * Q, ph, r * Q);
        Rec(w, depth + 1, xdec, xo, ydec, yo, pl, 0, next);
        for (int r = 0; r < next; r++) ydec[yo + next + r] ^= ydec[yo + r];
    }

    // convoluzione di due distribuzioni sul gruppo XOR: trasformata di Walsh-Hadamard
    private static void Conv(Work w, float[] dst, int d, float[] p1, int o1, float[] p2, int o2)
    {
        Array.Copy(p1, o1, w.A, 0, Q); Array.Copy(p2, o2, w.B, 0, Q); Fwht(w.A); Fwht(w.B);
        for (int k = 0; k < Q; k++) w.A[k] *= w.B[k];
        Fwht(w.A); for (int k = 0; k < Q; k++) dst[d + k] = w.A[k] / Q;
    }

    private static void Mul(float[] a, int o, float[] b, int ob)
    {
        float norm = 0; for (int k = 0; k < Q; k++) { a[o + k] *= b[ob + k]; norm += a[o + k]; }
        if (norm <= 0) for (int k = 0; k < Q; k++) a[o + k] = 1f / Q; else for (int k = 0; k < Q; k++) a[o + k] /= norm;
    }

    private static void Fwht(float[] x)
    {
        for (int h = 1; h < Q; h <<= 1)
            for (int i = 0; i < Q; i += h << 1)
                for (int j = i; j < i + h; j++) { float a = x[j], b = x[j + h]; x[j] = a + b; x[j + h] = a - b; }
    }

    /// <summary>Impronta lookup3 (hashlittle) di Bob Jenkins, come nhash2 di WSJT-X.</summary>
    public static uint Hash(ReadOnlySpan<byte> k, uint init)
    {
        uint a, b, c; a = b = c = 0xdeadbeef + (uint)k.Length + init; int n = k.Length, i = 0;
        static uint Rot(uint x, int r) => x << r | x >> (32 - r);
        uint W(ReadOnlySpan<byte> s, int o, int len) { uint v = 0; for (int q = 0; q < Math.Min(4, len); q++) v |= (uint)s[o + q] << (8 * q); return v; }
        while (n > 12)
        {
            a += W(k, i, 4); b += W(k, i + 4, 4); c += W(k, i + 8, 4);
            a -= c; a ^= Rot(c, 4); c += b; b -= a; b ^= Rot(a, 6); a += c; c -= b; c ^= Rot(b, 8); b += a;
            a -= c; a ^= Rot(c, 16); c += b; b -= a; b ^= Rot(a, 19); a += c; c -= b; c ^= Rot(b, 4); b += a;
            n -= 12; i += 12;
        }
        if (n == 0) return c;
        a += W(k, i, n); if (n > 4) b += W(k, i + 4, n - 4); if (n > 8) c += W(k, i + 8, n - 8);
        c ^= b; c -= Rot(b, 14); a ^= c; a -= Rot(c, 11); b ^= a; b -= Rot(a, 25); c ^= b; c -= Rot(b, 16);
        a ^= c; a -= Rot(c, 4); b ^= a; b -= Rot(a, 14); c ^= b; c -= Rot(b, 24);
        return c;
    }

    /// <summary>Controllo di 21 bit sui primi 47 simboli; sta negli ultimi tre.</summary>
    public static int Crc(ReadOnlySpan<byte> x47) => (int)(Hash(x47[..47], 571) & ((1u << 21) - 1));
}

/// <summary>Lettore SuperFox: un intervallo pari di 15 s a 12 kHz, il tono di sincronismo vicino a 750 Hz.</summary>
public static class SuperFoxDecoder
{
    private const int NMax = 15 * 12000, Nsps = 1024, NQ = 128, NN = 127, NS = 24, NDS = 151;
    private const double Fs = 12000, Baud = Fs / Nsps;
    private const int NQu1Rks = 203514677;
    public static readonly int[] Sync = [1, 2, 4, 7, 11, 16, 22, 29, 37, 39, 42, 43, 45, 48, 52, 57, 63, 70, 78, 80, 83, 84, 86, 89];
    private const string A42 = " 0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ+-./?", A38 = " 0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ/";
    private static readonly int[] Idf = [0, 0, -1, 0, -1, 1, 0, -1, 1, -2, 0, -1, 1, -2, 2, 0, -1, 1, -2, 2, -3, 0, -1, 1, -2, 2, -3, 3, 0, -1, 1, -2, 2, -3, 3, -4, 0, -1, 1, -2, 2, -3, 3, -4, 4, 0, -1, 1, -2, 2, -3, 3, -4, 4, -5, -1, 1, -2, 2, -3, 3, -4, 4, -5, 1, -2, 2, -3, 3, -4, 4, -5, -2, 2, -3, 3, -4, 4, -5, 2, -3, 3, -4, 4, -5, -3, 3, -4, 4, -5, 3, -4, 4, -5, -4, 4, -5, 4, -5, -5];
    private static readonly int[] Idt = [0, -1, 0, 1, -1, 0, -2, 1, -1, 0, 2, -2, 1, -1, 0, -3, 2, -2, 1, -1, 0, 3, -3, 2, -2, 1, -1, 0, -4, 3, -3, 2, -2, 1, -1, 0, 4, -4, 3, -3, 2, -2, 1, -1, 0, -5, 4, -4, 3, -3, 2, -2, 1, -1, 0, -5, 4, -4, 3, -3, 2, -2, 1, -1, -5, 4, -4, 3, -3, 2, -2, 1, -5, 4, -4, 3, -3, 2, -2, -5, 4, -4, 3, -3, 2, -5, 4, -4, 3, -3, -5, 4, -4, 3, -5, 4, -4, -5, 4, -5];

    /// <summary>Messaggi del Fox, oppure nessuno. audio: 15 s dall'inizio dell'intervallo, a 12 kHz.</summary>
    public static List<SuperFoxMessage> Decode(float[] audio, double fsync = 750, double ftol = 100, int depth = 2, CancellationToken stop = default)
    {
        var x = DecodeSymbols(audio, fsync, ftol, depth, out double snr, out double f, out double t, stop);
        return x == null ? [] : Unpack(x, (int)Math.Round(snr), t, f - 750);
    }

    /// <summary>I 50 simboli del messaggio (già nell'ordine di sfox_unpack) se il controllo torna.</summary>
    public static byte[]? DecodeSymbols(float[] audio, double fsync, double ftol, int depth, out double snr, out double fbest, out double tbest, CancellationToken stop = default)
    {
        snr = -99; fbest = tbest = 0;
        var c0 = Analytic(audio);
        QpcSync(c0, fsync, ftol, out double f2, out double t2, out double snrsync);
        double f00 = 1500 + f2, t00 = t2; fbest = f00; tbest = t00;
        int maxd = new[] { 1, 20, 50, 100, 200, 500, 1000, 2000, 5000 }[Math.Clamp(depth, 0, 8)];
        int maxft = snrsync < 4 || depth <= 0 ? 1 : Idf.Length;
        var c = new Cpx[NMax]; var s3 = new float[NQ * NQ]; var py = new float[NQ * NQ]; var py0 = new float[NQ * NQ]; var pyd = new float[NQ * NQ];
        var xdec = new byte[QpcCode.K]; var ydec = new byte[QpcCode.N]; var rnd = new Random(321278106);
        for (int id = 0; id < maxft; id++)
        {
            if (stop.IsCancellationRequested) return null;
            if (id >= 1) maxd = 1;
            double f = f00 + Idf[id] * 0.5, t = t00 + Idt[id] * 8.0 / 1024;
            Shift(c0, c, 1500 - (f + Baud));
            for (int kk = 0; kk < 4; kk++)
            {
                double b = kk switch { 0 => 0, 1 => 0.4, 2 => 0.5, _ => 0.6 };
                Demod(c, 1500, t, s3);
                if (b > 0) for (int j = 0; j < NQ; j++) Smo121a(s3, j * NQ, NQ, 1, b);
                float base3 = Pctile(s3, NQ * NQ, 50); if (base3 > 0) for (int i = 0; i < s3.Length; i++) s3[i] /= base3;
                Array.Copy(s3, py0, s3.Length);
                Likelihoods(py, s3, 3.16f, 1f);
                for (int kkk = 1; kkk <= maxd; kkk++)
                {
                    if (kkk == 1) Array.Copy(py0, pyd, pyd.Length);
                    else for (int i = 0; i < pyd.Length; i++) { double r = kkk > 2 ? 2 * (rnd.NextDouble() - 0.5) : 0; if (py[i] > 0.5f) r = 0; pyd[i] = (float)(py[i] * (1 + r)); }
                    for (int j = 0; j < NQ; j++) { float ss = 0; for (int i = 0; i < NQ; i++) ss += pyd[j * NQ + i]; for (int i = 0; i < NQ; i++) pyd[j * NQ + i] = ss > 0 ? pyd[j * NQ + i] / ss : 0; }
                    QpcCode.Decode(pyd, xdec, ydec);
                    Array.Reverse(xdec);
                    int sent = 128 * 128 * xdec[47] + 128 * xdec[48] + xdec[49];
                    if (QpcCode.Crc(xdec) == sent)
                    {
                        double p = 0; for (int j = 1; j < NQ; j++) p += s3[j * NQ + ydec[j]];
                        snr = Db(p / 127) - Db(127) - 4;
                        if (snr < -16.5) return null;
                        fbest = f; tbest = t; return xdec;
                    }
                }
            }
        }
        return null;
    }

    private static double Db(double x) => x <= 1.259e-10 ? -99 : 10 * Math.Log10(x);

    /// <summary>Segnale analitico: si tolgono le frequenze negative.</summary>
    private static Cpx[] Analytic(float[] audio)
    {
        var a = new Cpx[NMax]; float fac = 2f / NMax; // l'audio è già tra -1 e 1
        for (int i = 0; i < NMax && i < audio.Length; i++) a[i] = new Cpx(fac * audio[i], 0);
        var b = new Cpx[NMax]; Fft.Get(NMax).Run(a, b);
        for (int i = NMax / 2 + 1; i < NMax; i++) b[i] = default;
        b[0] = new Cpx(b[0].Re * 0.5f, b[0].Im * 0.5f);
        Fft.Get(NMax, true).Run(b, a); return a;
    }

    private static void Shift(Cpx[] src, Cpx[] dst, double fshift)
    {
        double dphi = 2 * Math.PI * fshift / Fs, wr = 1, wi = 0, sr = Math.Cos(dphi), si = Math.Sin(dphi);
        for (int i = 0; i < src.Length; i++)
        {
            double r = wr * sr - wi * si; wi = wr * si + wi * sr; wr = r;
            if ((i & 4095) == 4095) { double m = Math.Sqrt(wr * wr + wi * wi); wr /= m; wi /= m; }
            dst[i] = new Cpx((float)(wr * src[i].Re - wi * src[i].Im), (float)(wr * src[i].Im + wi * src[i].Re));
        }
    }

    private static void QpcSync(Cpx[] c0full, double fsync, double ftol, out double f2, out double t2, out double snrsync)
    {
        const int N9 = 9 * 12000, NDown = 16, NZ = N9 / NDown;
        double df2 = Fs / N9;
        var a = new Cpx[N9]; for (int i = 0; i < N9; i++) a[i] = new Cpx(c0full[i].Re / N9, c0full[i].Im / N9);
        var c0 = new Cpx[N9]; Fft.Get(N9).Run(a, c0);
        int iz = N9 / 4; var s = new double[iz + 2];
        for (int i = 1; i <= iz; i++) s[i] = c0[i].Mag2;
        for (int k = 0; k < 4; k++) Smo121(s, 1, iz);
        int ia = Math.Max(1, (int)Math.Round((fsync - ftol) / df2)), ib = Math.Min(27000, (int)Math.Round((fsync + ftol) / df2));
        int i0 = ia; for (int i = ia; i <= ib; i++) if (s[i] > s[i0]) i0 = i;
        ia = Math.Max(1, (int)Math.Round(i0 - Baud / df2)); ib = Math.Min(27000, (int)Math.Round(i0 + Baud / df2));
        double s0 = 0, s1 = 0; for (int i = ia; i <= ib; i++) { s0 += s[i]; s1 += (i - i0) * s[i]; }
        if (s0 > 0) i0 = (int)Math.Round(i0 + s1 / s0);
        f2 = i0 * df2 - 750;
        var c1 = new Cpx[NZ];
        ia = Math.Max(0, (int)Math.Round(i0 - Baud / df2)); ib = Math.Min(N9 - 1, (int)Math.Round(i0 + Baud / df2));
        for (int i = ia; i <= ib; i++) { int j = i - i0; c1[j >= 0 ? j : j + NZ] = c0[i]; }
        var ct = new Cpx[NZ]; Fft.Get(NZ, true).Run(c1, ct);
        var sum = new Cpx[NZ]; sum[0] = ct[0]; for (int i = 1; i < NZ; i++) sum[i] = sum[i - 1] + ct[i];
        int nspsd = Nsps / NDown; double dt = NDown / Fs; int lagmax = (int)(1.5 / dt), st0 = (int)Math.Round(0.5 * Fs / NDown);
        var p = new double[2 * lagmax + 1]; double pmax = 0; int lagpk = 0;
        for (int lag = -lagmax; lag <= lagmax; lag++)
        {
            double sp = 0;
            foreach (int q in Sync)
            {
                int i1 = st0 + (q - 1) * nspsd + lag, i2 = i1 + nspsd;
                if (i1 < 0 || i1 > NZ - 1 || i2 < 0 || i2 > NZ - 1) continue;
                sp += (sum[i2] - sum[i1]).Mag2;
            }
            if (sp > pmax) { pmax = sp; lagpk = lag; }
            p[lag + lagmax] = sp;
        }
        t2 = lagpk * dt;
        double tsym = Nsps / Fs, sp2 = 0, sq = 0; int n = 0;
        for (int lag = -lagmax; lag <= lagmax; lag++) { if (Math.Abs((lag - lagpk) * dt) < tsym) continue; n++; sp2 += p[lag + lagmax]; sq += p[lag + lagmax] * p[lag + lagmax]; }
        double ave = sp2 / Math.Max(1, n), rms = Math.Sqrt(Math.Max(1e-30, sq / Math.Max(1, n) - ave * ave));
        snrsync = (pmax - ave) / rms;
    }

    /// <summary>Spettri dei 127 simboli di dati (colonna 0: il simbolo non trasmesso). s3[colonna * 128 + tono].</summary>
    private static void Demod(Cpx[] c, double f, double t, float[] s3)
    {
        var s2 = new float[NQ * 152];
        int j0 = (int)Math.Round(Fs * (t + 0.5)); double df = Fs / Nsps; int i0 = (int)Math.Round(f / df) - NQ / 2;
        var buf = new Cpx[Nsps]; var spec = new Cpx[Nsps]; var fft = Fft.Get(Nsps);
        for (int n = 1; n <= NDS; n++)
        {
            int jb = n * Nsps + j0, ja = jb - Nsps + 1;
            if (ja < 1 || jb > NMax) continue;
            Array.Copy(c, ja - 1, buf, 0, Nsps); fft.Run(buf, spec);
            for (int i = 0; i < NQ; i++) s2[n * NQ + i] = spec[i0 + i].Mag2;
        }
        float base2 = Pctile(s2, NQ * 151, 50); if (base2 > 0) for (int i = 0; i < s2.Length; i++) s2[i] /= base2;
        var hist1 = new int[NQ]; var hist2 = new int[NQ];
        for (int j = 0; j <= 151; j++) { int best = 1; for (int i = 2; i < NQ; i++) if (s2[j * NQ + i] > s2[j * NQ + best]) best = i; hist1[best - 1]++; }
        hist1[0] = 0;
        for (int i = 0; i <= 123; i++) hist2[i] = hist1[i] + hist1[i + 1] + hist1[i + 2] + hist1[i + 3];
        int m1 = hist1.Max(), i2 = Array.IndexOf(hist2, hist2.Max()), m2 = hist2.Max();
        if (m1 > 12) for (int i = 0; i < NQ; i++) if (hist1[i] > 12) for (int j = 0; j <= 151; j++) s2[j * NQ + i] = 1;
        if (m2 > 20) { if (i2 >= 1) i2--; if (i2 > 120) i2 = 120; for (int i = i2; i <= i2 + 7; i++) for (int j = 0; j <= 151; j++) s2[j * NQ + i] = 1; }
        Array.Clear(s3); int k3 = 0;
        for (int n = 1; n <= NDS; n++)
        {
            if (Array.IndexOf(Sync, n) >= 0) continue;
            k3++; Array.Copy(s2, n * NQ, s3, k3 * NQ, NQ);
        }
        float base3 = Pctile(s3, NQ * NN, 50); if (base3 > 0) for (int i = 0; i < s3.Length; i++) s3[i] /= base3;
    }

    private static void Likelihoods(float[] py, float[] s3, float esno, float no)
    {
        float norm = esno / (esno + 1) / no;
        for (int k = 0; k < NQ; k++)
        {
            float max = 0; for (int j = 0; j < NQ; j++) { float v = norm * s3[k * NQ + j]; py[k * NQ + j] = v; if (v > max) max = v; }
            float sum = 0; for (int j = 0; j < NQ; j++) { py[k * NQ + j] = MathF.Exp(py[k * NQ + j] - max); sum += py[k * NQ + j]; }
            for (int j = 0; j < NQ; j++) py[k * NQ + j] /= sum;
        }
    }

    private static void Smo121(double[] x, int from, int n)
    {
        double x0 = x[from];
        for (int i = from + 1; i < from + n - 1; i++) { double x1 = x[i]; x[i] = 0.5 * x[i] + 0.25 * (x0 + x[i + 1]); x0 = x1; }
    }

    private static void Smo121a(float[] x, int o, int n, double a, double b)
    {
        double fac = 1 / (a + 2 * b), x0 = x[o];
        for (int i = o + 1; i < o + n - 1; i++) { double x1 = x[i]; x[i] = (float)(fac * (a * x[i] + b * (x0 + x[i + 1]))); x0 = x1; }
    }

    private static float Pctile(float[] x, int n, int pct)
    {
        var t = new float[n]; Array.Copy(x, t, n); Array.Sort(t);
        int j = Math.Clamp((int)Math.Round(n * 0.01 * pct), 1, n); return t[j - 1];
    }

    // ================= dai simboli ai messaggi (sfox_unpack) =================
    private static string Bits(byte[] x) => string.Concat(x.Take(47).Select(v => Convert.ToString(v, 2).PadLeft(7, '0')));
    private static long Val(string bits, int from1, int len) { long v = 0; for (int i = 0; i < len; i++) v = v * 2 + (bits[from1 - 1 + i] - '0'); return v; }
    private static string Text71(string bits, int from1)
    {
        var n = System.Numerics.BigInteger.Zero; for (int i = 0; i < 71; i++) n = n * 2 + (bits[from1 - 1 + i] - '0');
        var c = new char[13]; for (int i = 12; i >= 0; i--) { c[i] = A42[(int)(n % 42)]; n /= 42; }
        return new string(c);
    }

    /// <summary>Testo dei messaggi del Fox, come li scrive WSJT-X (senza la riga della firma).</summary>
    public static List<SuperFoxMessage> Unpack(byte[] x, int snr, double dt, double freq)
    {
        var o = new List<SuperFoxMessage>(); void Add(string s) => o.Add(new SuperFoxMessage(s.Trim(), snr, Math.Round(dt, 1), Math.Round(freq)));
        string mb = Bits(x); var h = new CallHashes();
        int i3 = (int)Val(mb, 327, 3);
        string fox = Message77.Call28((int)Val(mb, 1, 28), h) ?? "";
        if (i3 == 3)
        {
            long n58 = Val(mb, 1, 58); var fc = new char[11]; for (int i = 10; i >= 0; i--) { fc[i] = A38[(int)(n58 % 38)]; n58 /= 38; }
            fox = new string(fc).Trim();
            Add($"CQ {fox} {Message77.Grid15((int)Val(mb, 59, 15)) ?? ""}");
            if (Val(mb, 74, 32) != NQu1Rks) { var ft = (Text71(mb, 74) + Text71(mb, 145)).TrimEnd('.', ' ').Trim(); if (ft.Length > 0) Add(ft); }
            return o;
        }
        if (fox.Length == 0) return o;
        if (i3 == 2) { var ft = (Text71(mb, 161) + Text71(mb, 232)).TrimEnd('.', ' ').Trim(); if (ft.Length > 0) Add(ft); }
        int j = i3 == 2 ? 141 : 281; var rpt = new string[4];
        for (int i = 0; i < 4; i++, j += 5) { int n = (int)Val(mb, j, 5); rpt[i] = n == 31 ? "RR73" : (n - 18 < 0 ? "-" : "+") + Math.Abs(n - 18).ToString("00"); }
        int iz = i3 is 2 or 3 ? 4 : 9, ncq = 0;
        for (int i = 1; i <= iz; i++)
        {
            int n28 = (int)Val(mb, 28 * i + 1, 28);
            if (n28 == 0 || n28 == NQu1Rks) continue;
            string? c = Message77.Call28(n28, h); if (c == null) continue;
            string m = c + " " + fox;
            if (m.StartsWith("CQ ")) { ncq++; if (ncq > 1) continue; }
            else m += " " + (i3 == 2 ? rpt[i - 1] : i <= 5 ? "RR73" : rpt[i - 6]);
            Add(m);
        }
        if (mb[305] == '1' && ncq < 1) Add("CQ " + fox);
        return o;
    }

    // ================= toni di prova (per le prove: FSK semplice, non il GFSK del Fox vero) =================
    /// <summary>I 151 toni di una trasmissione: 0 = sincronismo, v+1 = simbolo v.</summary>
    public static int[] Tones(ReadOnlySpan<byte> x50)
    {
        var msg = x50.ToArray(); Array.Reverse(msg); var y = QpcCode.Encode(msg); var t = new int[NDS]; int k = 0;
        for (int n = 1; n <= NDS; n++) t[n - 1] = Array.IndexOf(Sync, n) >= 0 ? 0 : y[++k] + 1;
        return t;
    }

    /// <summary>Audio a 12 kHz di 15 s: parte a 0,5 s, tono di sincronismo a f0.</summary>
    public static float[] Audio(int[] tones, double f0 = 750, double amp = 0.3, double dt = 0)
    {
        var a = new float[NMax]; double ph = 0; int start = (int)Math.Round((0.5 + dt) * Fs);
        for (int n = 0; n < tones.Length; n++)
        {
            double w = 2 * Math.PI * (f0 + tones[n] * Baud) / Fs;
            for (int i = 0; i < Nsps; i++) { int at = start + n * Nsps + i; if (at < 0 || at >= NMax) continue; ph += w; a[at] = (float)(amp * Math.Sin(ph)); }
        }
        return a;
    }

    /// <summary>Simboli di un messaggio con il controllo negli ultimi tre.</summary>
    public static byte[] WithCrc(ReadOnlySpan<byte> x47)
    {
        var x = new byte[50]; x47[..47].CopyTo(x); int c = QpcCode.Crc(x); x[47] = (byte)(c >> 14 & 127); x[48] = (byte)(c >> 7 & 127); x[49] = (byte)(c & 127); return x;
    }
}
