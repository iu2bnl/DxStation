using System.Numerics;

namespace DxStation.Core.Digital;

/// <summary>Codifica e correzione d'errore LDPC (174,91) con CRC a 14 bit.</summary>
public static class Ldpc
{
    public const int N = 174, K = 91, M = 83;
    private static readonly int[][] Checks = LdpcTables.Checks.Select(r => r.Select(b => b - 1).ToArray()).ToArray();
    private static readonly int[][] VarChecks = BuildVar();
    private static readonly byte[][] Parity = LdpcTables.Generator.Select(h => Enumerable.Range(0, K).Select(i => (byte)(Convert.ToInt32(h.Substring(i / 4, 1), 16) >> (3 - i % 4) & 1)).ToArray()).ToArray();

    private static int[][] BuildVar()
    {
        var v = Enumerable.Range(0, N).Select(_ => new List<int>()).ToArray();
        for (int c = 0; c < M; c++) for (int i = 0; i < Checks[c].Length; i++) v[Checks[c][i]].Add(c * 8 + i);
        return v.Select(x => x.ToArray()).ToArray();
    }

    public static int Crc14(ReadOnlySpan<byte> bits77)
    {
        // il CRC si calcola sui 77 bit seguiti da 5 zeri
        int r = 0;
        for (int i = 0; i < 82 + 14; i++)
        {
            int bit = i < 77 ? bits77[i] : 0;
            bool top = (r & 0x2000) != 0;
            r = (r << 1 | bit) & 0x3FFF;
            if (top) r ^= 0x2757;
        }
        return r;
    }

    private static bool CrcOk(ReadOnlySpan<byte> cw)
    {
        int c = 0; bool any = false;
        for (int i = 0; i < 14; i++) c = c << 1 | cw[77 + i];
        for (int i = 0; i < 77; i++) any |= cw[i] != 0;
        return any && Crc14(cw[..77]) == c;
    }

    public static byte[] Encode(ReadOnlySpan<byte> bits77)
    {
        var cw = new byte[N];
        bits77[..77].CopyTo(cw);
        int c = Crc14(bits77);
        for (int i = 0; i < 14; i++) cw[77 + i] = (byte)(c >> (13 - i) & 1);
        for (int i = 0; i < M; i++)
        {
            int p = 0; var g = Parity[i];
            for (int j = 0; j < K; j++) p ^= g[j] & cw[j];
            cw[K + i] = (byte)p;
        }
        return cw;
    }

    /// <summary>Decodifica iterativa (belief propagation). llr &gt; 0 significa bit 1. sum raccoglie le stime delle prime iterazioni.</summary>
    public static byte[]? Bp(float[] llr, int maxIter, float[]? sum)
    {
        Span<float> msg = stackalloc float[M * 8]; // da controllo a bit
        Span<float> z = stackalloc float[N];
        Span<float> th = stackalloc float[8];
        var cw = new byte[N];
        msg.Clear();
        int stall = 0, last = 999;
        for (int it = 0; it <= maxIter; it++)
        {
            for (int v = 0; v < N; v++)
            {
                float s = llr[v];
                foreach (var e in VarChecks[v]) s += msg[e];
                z[v] = s; cw[v] = (byte)(s > 0 ? 1 : 0);
            }
            if (sum != null && it is > 0 and <= 3) for (int v = 0; v < N; v++) sum[v] += z[v];
            int bad = 0;
            foreach (var c in Checks) { int p = 0; foreach (var v in c) p ^= cw[v]; bad += p; }
            if (bad == 0) return CrcOk(cw) ? cw : null;
            // si ferma se non migliora
            if (bad < last) stall = 0; else stall++;
            last = bad;
            if (stall >= 5 && it >= 10 && bad > 15) return null;
            for (int c = 0; c < M; c++)
            {
                var vs = Checks[c]; int n = vs.Length;
                for (int i = 0; i < n; i++) th[i] = MathF.Tanh(-0.5f * (z[vs[i]] - msg[c * 8 + i]));
                for (int i = 0; i < n; i++)
                {
                    float t = 1; for (int j = 0; j < n; j++) if (j != i) t *= th[j];
                    t = Math.Clamp(t, -0.999999f, 0.999999f);
                    msg[c * 8 + i] = -MathF.Log((1 + t) / (1 - t)); // 2·atanh(-t)
                }
            }
        }
        return null;
    }

    /// <summary>
    /// Ricerca ordinata (OSD di ordine 2): parte dai 91 bit più affidabili, prova a invertirne uno o due e tiene la parola di
    /// codice più vicina al segnale ricevuto. Restituisce anche il numero di bit diversi e la distanza relativa.
    /// </summary>
    public static (byte[]? Cw, int Hard, float Dist) Osd(float[] llr, int depth = 2)
    {
        var ord = new int[N]; var key = new float[N];
        for (int i = 0; i < N; i++) { ord[i] = i; key[i] = -MathF.Abs(llr[i]); }
        Array.Sort(key, ord);
        // righe del generatore con le colonne in ordine di affidabilità: 3 parole da 64 bit
        Span<ulong> g = stackalloc ulong[K * 3]; g.Clear();
        Span<int> inv = stackalloc int[N];
        for (int i = 0; i < N; i++) inv[ord[i]] = i;
        for (int r = 0; r < K; r++)
        {
            int c = inv[r]; g[r * 3 + (c >> 6)] |= 1UL << (c & 63);
            for (int p = 0; p < M; p++) if (Parity[p][r] != 0) { c = inv[K + p]; g[r * 3 + (c >> 6)] |= 1UL << (c & 63); }
        }
        Span<int> pivot = stackalloc int[K];
        int row = 0;
        for (int c = 0; c < N && row < K; c++)
        {
            int w = c >> 6; ulong m = 1UL << (c & 63); int f = -1;
            for (int r = row; r < K; r++) if ((g[r * 3 + w] & m) != 0) { f = r; break; }
            if (f < 0) continue;
            if (f != row) for (int q = 0; q < 3; q++) (g[f * 3 + q], g[row * 3 + q]) = (g[row * 3 + q], g[f * 3 + q]);
            for (int r = 0; r < K; r++)
                if (r != row && (g[r * 3 + w] & m) != 0) { g[r * 3] ^= g[row * 3]; g[r * 3 + 1] ^= g[row * 3 + 1]; g[r * 3 + 2] ^= g[row * 3 + 2]; }
            pivot[row++] = c;
        }
        ulong h0 = 0, h1 = 0, h2 = 0; float total = 0;
        for (int i = 0; i < N; i++)
        {
            total -= key[i];
            if (llr[ord[i]] > 0) { if (i < 64) h0 |= 1UL << i; else if (i < 128) h1 |= 1UL << (i - 64); else h2 |= 1UL << (i - 128); }
        }
        // x = differenza tra la parola di prova e le decisioni secche
        ulong x0 = h0, x1 = h1, x2 = h2;
        for (int r = 0; r < K; r++)
        {
            int c = pivot[r]; ulong bit = (c < 64 ? h0 : c < 128 ? h1 : h2) >> (c & 63) & 1;
            if (bit != 0) { x0 ^= g[r * 3]; x1 ^= g[r * 3 + 1]; x2 ^= g[r * 3 + 2]; }
        }
        // peso delle differenze con tabelle per byte
        Span<float> tab = stackalloc float[22 * 256];
        for (int b = 0; b < 22; b++)
        {
            var t = tab.Slice(b * 256, 256); t[0] = 0;
            for (int v = 1; v < 256; v++) { int lo = BitOperations.TrailingZeroCount(v), i = b * 8 + lo; t[v] = t[v & (v - 1)] + (i < N ? -key[i] : 0); }
        }
        static float Weight(ulong a, ulong b, ulong c, ReadOnlySpan<float> t, float stop)
        {
            // prima la coda (meno affidabile, dove stanno quasi tutte le differenze), poi il resto
            float s = 0; int o = 16 * 256;
            for (int i = 0; i < 6; i++, o += 256, c >>= 8) s += t[o + (int)(c & 255)];
            if (s >= stop) return s;
            o = 8 * 256;
            for (int i = 0; i < 8; i++, o += 256, b >>= 8) s += t[o + (int)(b & 255)];
            if (s >= stop || a == 0) return s;
            o = 0;
            for (int i = 0; i < 8; i++, o += 256, a >>= 8) s += t[o + (int)(a & 255)];
            return s;
        }
        ReadOnlySpan<float> tb = tab;
        float best = Weight(x0, x1, x2, tb, float.MaxValue); ulong b0 = x0, b1 = x1, b2 = x2;
        for (int i = K - 1; i >= 0 && depth >= 1; i--)
        {
            ulong y0 = x0 ^ g[i * 3], y1 = x1 ^ g[i * 3 + 1], y2 = x2 ^ g[i * 3 + 2];
            float d = Weight(y0, y1, y2, tb, best);
            if (d < best) { best = d; b0 = y0; b1 = y1; b2 = y2; }
            if (depth < 2) continue;
            float wi = -key[pivot[i]];
            for (int j = i - 1; j >= 0; j--)
            {
                if (wi - key[pivot[j]] >= best) break; // invertire bit ancora più affidabili non può migliorare
                ulong z0 = y0 ^ g[j * 3], z1 = y1 ^ g[j * 3 + 1], z2 = y2 ^ g[j * 3 + 2];
                d = Weight(z0, z1, z2, tb, best);
                if (d < best) { best = d; b0 = z0; b1 = z1; b2 = z2; }
            }
        }
        var cw = new byte[N];
        ulong c0 = b0 ^ h0, c1 = b1 ^ h1, c2 = b2 ^ h2;
        for (int i = 0; i < N; i++) cw[ord[i]] = (byte)((i < 64 ? c0 >> i : i < 128 ? c1 >> (i - 64) : c2 >> (i - 128)) & 1);
        int hard = BitOperations.PopCount(b0) + BitOperations.PopCount(b1) + BitOperations.PopCount(b2);
        return (CrcOk(cw) ? cw : null, hard, best / Math.Max(total, 1e-9f));
    }
}
