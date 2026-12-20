namespace DxStation.Core.Digital;

/// <summary>Numero complesso a precisione singola.</summary>
public struct Cpx(float re, float im)
{
    public float Re = re, Im = im;
    public readonly float Mag2 => Re * Re + Im * Im;
    public static Cpx operator +(Cpx a, Cpx b) => new(a.Re + b.Re, a.Im + b.Im);
    public static Cpx operator -(Cpx a, Cpx b) => new(a.Re - b.Re, a.Im - b.Im);
    public static Cpx operator *(Cpx a, Cpx b) => new(a.Re * b.Re - a.Im * b.Im, a.Re * b.Im + a.Im * b.Re);
}

/// <summary>Trasformata di Fourier per lunghezze prodotto di 2, 3 e 5. L'oggetto è immutabile: si può usare da più thread.</summary>
public sealed class Fft
{
    private readonly int[] _radix;
    private readonly Cpx[] _tw;
    private readonly bool _inv;
    public int Size { get; }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<(int, bool), Fft> Cache = new();
    public static Fft Get(int n, bool inverse = false) => Cache.GetOrAdd((n, inverse), k => new Fft(k.Item1, k.Item2));

    private Fft(int n, bool inverse)
    {
        Size = n; _inv = inverse;
        var r = new List<int>(); int m = n;
        foreach (var f in new[] { 4, 2, 3, 5 }) while (m % f == 0) { r.Add(f); m /= f; }
        if (m != 1) throw new ArgumentException("lunghezza non gestita: " + n);
        _radix = r.ToArray();
        _tw = new Cpx[n];
        for (int i = 0; i < n; i++) { var a = (inverse ? 2 : -2) * Math.PI * i / n; _tw[i] = new Cpx((float)Math.Cos(a), (float)Math.Sin(a)); }
    }

    /// <summary>Trasforma src in dst (array diversi). L'inversa non divide per N.</summary>
    public void Run(Cpx[] src, Cpx[] dst) => Work(dst, 0, src, 0, 1, 0, Size);

    private void Work(Cpx[] o, int oi, Cpx[] x, int xi, int stride, int level, int n)
    {
        int p = _radix[level], m = n / p;
        if (m == 1) for (int i = 0; i < p; i++) o[oi + i] = x[xi + i * stride];
        else for (int i = 0; i < p; i++) Work(o, oi + i * m, x, xi + i * stride, stride * p, level + 1, m);
        var s = o.AsSpan(oi, n); var tw = _tw;
        switch (p)
        {
            case 2:
                for (int k = 0; k < m; k++) { var t = s[k + m] * tw[k * stride]; s[k + m] = s[k] - t; s[k] += t; }
                break;
            case 4:
            {
                int a = 0, b = 0, c = 0; float g = _inv ? -1 : 1;
                for (int k = 0; k < m; k++, a += stride, b += 2 * stride, c += 3 * stride)
                {
                    var t1 = s[k + m] * tw[a]; var t2 = s[k + 2 * m] * tw[b]; var t3 = s[k + 3 * m] * tw[c];
                    var u0 = s[k] + t2; var u1 = s[k] - t2; var u2 = t1 + t3; var u3 = t1 - t3;
                    var j = new Cpx(u3.Im * g, -u3.Re * g);
                    s[k] = u0 + u2; s[k + 2 * m] = u0 - u2; s[k + m] = u1 + j; s[k + 3 * m] = u1 - j;
                }
                break;
            }
            default:
            {
                Span<Cpx> t = stackalloc Cpx[p];
                for (int k = 0; k < m; k++)
                {
                    for (int q = 0; q < p; q++) t[q] = s[k + q * m] * tw[q * k * stride];
                    for (int q = 0; q < p; q++)
                    {
                        var v = t[0];
                        for (int w = 1; w < p; w++) v += t[w] * tw[q * w % p * (Size / p)];
                        s[k + q * m] = v;
                    }
                }
                break;
            }
        }
    }
}
