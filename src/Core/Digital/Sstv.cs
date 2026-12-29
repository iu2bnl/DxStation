using System.IO.Compression;

namespace DxStation.Core.Digital;

// SSTV analogico (Martin, Scottie, Robot, PD), scritto per DxStation dalle specifiche pubbliche dei modi:
// intestazione VIS, toni 1500 Hz = nero, 2300 Hz = bianco, sincronismo a 1200 Hz.

public enum SstvColor { Rgb, Robot36, Yuv, Pd }

/// <summary>Un tratto di una riga: tono fisso (Ch = -1) oppure scansione del canale Ch.</summary>
public readonly record struct SstvSeg(double Ms, double Hz, int Ch = -1);

public sealed class SstvMode
{
    public string Name { get; init; } = "";
    public int Vis { get; init; }
    public int Width { get; init; } = 320;
    public int Height { get; init; } = 256;
    public SstvColor Color { get; init; }
    /// <summary>Tono prima della prima riga (lo Scottie comincia con un sincronismo).</summary>
    public double LeadMs { get; init; }
    public int SyncSeg { get; init; }
    public Func<int, SstvSeg[]> Layout { get; init; } = _ => [];

    public int RowsPerFrame => Color == SstvColor.Pd ? 2 : 1;
    public int Frames => Height / RowsPerFrame;
    public double PeriodMs => Layout(0).Sum(s => s.Ms);
    public double SyncAtMs => Layout(0).Take(SyncSeg).Sum(s => s.Ms);
    public double SyncMs => Layout(0)[SyncSeg].Ms;
    /// <summary>Durata della trasmissione, intestazione VIS compresa.</summary>
    public double Seconds => (910 + LeadMs + Frames * PeriodMs) / 1000;

    private static SstvMode Martin(string n, int vis, double t) => new()
    {
        Name = n, Vis = vis, Color = SstvColor.Rgb, SyncSeg = 0,
        Layout = _ => [new(4.862, 1200), new(0.572, 1500), new(t, 0, 1), new(0.572, 1500), new(t, 0, 2), new(0.572, 1500), new(t, 0, 0), new(0.572, 1500)],
    };
    private static SstvMode Scottie(string n, int vis, double t) => new()
    {
        Name = n, Vis = vis, Color = SstvColor.Rgb, SyncSeg = 4, LeadMs = 9,
        Layout = _ => [new(1.5, 1500), new(t, 0, 1), new(1.5, 1500), new(t, 0, 2), new(9, 1200), new(1.5, 1500), new(t, 0, 0)],
    };
    private static SstvMode Pd(string n, int vis, int w, int h, double t) => new()
    {
        Name = n, Vis = vis, Width = w, Height = h, Color = SstvColor.Pd, SyncSeg = 0,
        Layout = _ => [new(20, 1200), new(2.08, 1500), new(t, 0, 0), new(t, 0, 1), new(t, 0, 2), new(t, 0, 3)],
    };

    public static readonly SstvMode[] All =
    [
        Martin("Martin 1", 44, 146.432), Martin("Martin 2", 40, 73.216),
        Scottie("Scottie 1", 60, 138.240), Scottie("Scottie 2", 56, 88.064), Scottie("Scottie DX", 76, 345.6),
        new() { Name = "Robot 36", Vis = 8, Height = 240, Color = SstvColor.Robot36, SyncSeg = 0,
            Layout = k => [new(9, 1200), new(3, 1500), new(88, 0, 0), new(4.5, k % 2 == 0 ? 1500 : 2300), new(1.5, 1900), new(44, 0, 1)] },
        new() { Name = "Robot 72", Vis = 12, Height = 240, Color = SstvColor.Yuv, SyncSeg = 0,
            Layout = _ => [new(9, 1200), new(3, 1500), new(138, 0, 0), new(4.5, 1500), new(1.5, 1900), new(69, 0, 1), new(4.5, 2300), new(1.5, 1900), new(69, 0, 2)] },
        Pd("PD 90", 99, 320, 256, 170.240), Pd("PD 120", 95, 640, 496, 121.6), Pd("PD 180", 96, 640, 496, 183.04), Pd("PD 240", 97, 640, 496, 244.48),
    ];
    public static SstvMode? ByVis(int v) => All.FirstOrDefault(m => m.Vis == v);
    public static SstvMode? ByName(string n) => All.FirstOrDefault(m => m.Name.Equals(n.Trim(), StringComparison.OrdinalIgnoreCase));

    public int Channels => Color switch { SstvColor.Robot36 => 2, SstvColor.Pd => 4, _ => 3 };

    // ---------- colori ----------
    internal static byte B(double v) => (byte)Math.Clamp(Math.Round(v), 0, 255);
    internal static (double Y, double Cr, double Cb) Ycc(byte r, byte g, byte b)
    {
        double y = 0.299 * r + 0.587 * g + 0.114 * b; return (y, 128 + (r - y) / 1.402, 128 + (b - y) / 1.772);
    }
    internal static void Rgb(double y, double cr, double cb, byte[] o, int at)
    {
        o[at] = B(y + 1.402 * (cr - 128)); o[at + 1] = B(y - 0.344136 * (cb - 128) - 0.714136 * (cr - 128)); o[at + 2] = B(y + 1.772 * (cb - 128));
    }

    /// <summary>I valori (0-255) dei canali di una riga di trasmissione, presi dall'immagine.</summary>
    public byte[][] FrameValues(byte[] rgb, int k)
    {
        int w = Width; var v = new byte[Channels][]; for (int c = 0; c < v.Length; c++) v[c] = new byte[w];
        (double Y, double Cr, double Cb) P(int row, int x) { int i = (row * w + x) * 3; return Ycc(rgb[i], rgb[i + 1], rgb[i + 2]); }
        for (int x = 0; x < w; x++)
            switch (Color)
            {
                case SstvColor.Rgb: { int i = (k * w + x) * 3; v[0][x] = rgb[i]; v[1][x] = rgb[i + 1]; v[2][x] = rgb[i + 2]; break; }
                case SstvColor.Yuv: { var p = P(k, x); v[0][x] = B(p.Y); v[1][x] = B(p.Cr); v[2][x] = B(p.Cb); break; }
                case SstvColor.Robot36:
                {
                    int e = k & ~1; var a = P(e, x); var b = P(Math.Min(e + 1, Height - 1), x); var p = P(k, x);
                    v[0][x] = B(p.Y); v[1][x] = B(k % 2 == 0 ? (a.Cr + b.Cr) / 2 : (a.Cb + b.Cb) / 2); break;
                }
                default:
                {
                    var a = P(2 * k, x); var b = P(2 * k + 1, x);
                    v[0][x] = B(a.Y); v[1][x] = B((a.Cr + b.Cr) / 2); v[2][x] = B((a.Cb + b.Cb) / 2); v[3][x] = B(b.Y); break;
                }
            }
        return v;
    }

    /// <summary>Scrive in rgb le righe della riga di trasmissione k; restituisce la prima riga e quante sono.</summary>
    public (int Row, int Count) Paint(byte[][][] vals, int k, byte[] rgb)
    {
        int w = Width; var v = vals[k];
        switch (Color)
        {
            case SstvColor.Rgb: for (int x = 0; x < w; x++) { int i = (k * w + x) * 3; rgb[i] = v[0][x]; rgb[i + 1] = v[1][x]; rgb[i + 2] = v[2][x]; } return (k, 1);
            case SstvColor.Yuv: for (int x = 0; x < w; x++) Rgb(v[0][x], v[1][x], v[2][x], rgb, (k * w + x) * 3); return (k, 1);
            case SstvColor.Robot36:
            {
                int e = k & ~1; var cr = vals[e]?[1]; var cb = e + 1 < Frames ? vals[e + 1]?[1] : null;
                for (int r = e; r <= Math.Min(k, e + 1); r++) { var y = vals[r]![0]; for (int x = 0; x < w; x++) Rgb(y[x], cr?[x] ?? 128, cb?[x] ?? 128, rgb, (r * w + x) * 3); }
                return (e, k - e + 1);
            }
            default:
                for (int x = 0; x < w; x++) { Rgb(v[0][x], v[1][x], v[2][x], rgb, (2 * k * w + x) * 3); Rgb(v[3][x], v[1][x], v[2][x], rgb, ((2 * k + 1) * w + x) * 3); }
                return (2 * k, 2);
        }
    }
}

/// <summary>Immagine ricevuta (o trasmessa): RGB a 8 bit, riga per riga.</summary>
public sealed record SstvImage(SstvMode Mode, byte[] Rgb, DateTime Start, double OffsetHz, bool Partial, double ClockPpm)
{
    public int Width => Mode.Width;
    public int Height => Mode.Height;
}

/// <summary>Genera l'audio SSTV, con l'intestazione VIS, a fase continua.</summary>
public static class SstvEncoder
{
    public static float[] Audio(SstvMode m, byte[] rgb, int rate, double amp = 0.5)
    {
        if (rgb.Length != m.Width * m.Height * 3) throw new Exception($"L'immagine deve essere {m.Width}×{m.Height}");
        var o = new List<float>((int)(m.Seconds * rate) + rate); double t = 0, ph = 0; long n = 0;
        void Tone(double ms, double hz)
        {
            t += ms; long end = (long)Math.Round(t * rate / 1000); double w = 2 * Math.PI * hz / rate;
            for (; n < end; n++) { ph += w; if (ph > 2 * Math.PI) ph -= 2 * Math.PI; o.Add((float)(amp * Math.Sin(ph))); }
        }
        Tone(300, 1900); Tone(10, 1200); Tone(300, 1900); Tone(30, 1200);
        int ones = 0; for (int b = 0; b < 7; b++) { bool one = (m.Vis >> b & 1) == 1; ones += one ? 1 : 0; Tone(30, one ? 1100 : 1300); }
        Tone(30, ones % 2 == 1 ? 1100 : 1300); Tone(30, 1200);
        if (m.LeadMs > 0) Tone(m.LeadMs, 1200);
        for (int k = 0; k < m.Frames; k++)
        {
            var v = m.FrameValues(rgb, k);
            foreach (var s in m.Layout(k))
                if (s.Ch < 0) Tone(s.Ms, s.Hz);
                else { double px = s.Ms / m.Width; foreach (byte x in v[s.Ch]) Tone(px, 1500 + x * 800.0 / 255); }
        }
        int ramp = rate * 3 / 1000; var a = o.ToArray();
        for (int i = 0; i < ramp && i < a.Length; i++) { float g = i / (float)ramp; a[i] *= g; a[^(i + 1)] *= g; }
        return a;
    }
}

/// <summary>
/// Ricevitore SSTV a 12 kHz: aspetta l'intestazione VIS, poi legge le righe seguendo i sincronismi, così l'immagine non
/// esce storta anche se le schede audio dei due PC non vanno alla stessa velocità. Alla fine ridisegna tutta l'immagine
/// con la retta che passa meglio per i sincronismi trovati.
/// </summary>
public sealed class SstvDecoder
{
    public const int Rate = 12000;
    private const double Lo = 1900; private const int Block = 120; // 10 ms
    private static readonly float[] Taps = MakeTaps(49, 1000);
    private readonly float[] _hr = new float[Taps.Length], _hi = new float[Taps.Length]; private int _hp, _zp; private double _ph; private readonly float[] _zr = new float[Lag], _zi = new float[Lag];
    // prodotto con il campione di Lag passi prima: stima della frequenza molto meno rumorosa, ancora univoca fino a ±1500 Hz da 1900
    private const int Lag = 4;
    private double[] _sr = new double[1 << 16], _si = new double[1 << 16]; private int _len = 1; private long _base;
    private long _lastBlock = -1;

    private SstvMode? _m; private long _t0; private double _off; private int _k; private byte[][][] _vals = []; private byte[] _rgb = [];
    private readonly List<(int K, double At)> _sync = []; private double _fa, _fb; private bool _fit; private DateTime _start;

    public SstvMode? Current => _m;
    public int Row => _m == null ? 0 : Math.Min(_m.Height, _k * _m.RowsPerFrame);
    public event Action<SstvMode, double>? Started;
    /// <summary>Righe pronte: prima riga, quante, RGB di quelle righe.</summary>
    public event Action<int, int, byte[]>? Rows;
    public event Action<SstvImage>? Finished;

    private static float[] MakeTaps(int n, double fc)
    {
        var t = new float[n]; double s = 0;
        for (int i = 0; i < n; i++)
        {
            double x = i - (n - 1) / 2.0, sinc = x == 0 ? 2 * fc / Rate : Math.Sin(2 * Math.PI * fc / Rate * x) / (Math.PI * x);
            t[i] = (float)(sinc * (0.5 - 0.5 * Math.Cos(2 * Math.PI * i / (n - 1)))); s += t[i];
        }
        for (int i = 0; i < n; i++) t[i] = (float)(t[i] / s); return t;
    }

    private long End => _base + _len - 1;

    public void Push(float[] x)
    {
        if (_len + x.Length + 1 > _sr.Length) { int c = Math.Max(_sr.Length * 2, _len + x.Length + 1); Array.Resize(ref _sr, c); Array.Resize(ref _si, c); }
        double w = 2 * Math.PI * Lo / Rate; int n = Taps.Length;
        foreach (float s in x)
        {
            _ph += w; if (_ph > 2 * Math.PI) _ph -= 2 * Math.PI;
            _hr[_hp] = (float)(s * Math.Cos(_ph)); _hi[_hp] = (float)(-s * Math.Sin(_ph)); _hp = (_hp + 1) % n;
            float zr = 0, zi = 0; for (int i = 0, j = _hp; i < n; i++, j = j + 1 == n ? 0 : j + 1) { zr += Taps[i] * _hr[j]; zi += Taps[i] * _hi[j]; }
            float pr = _zr[_zp], pi = _zi[_zp]; double dr = zr * pr + zi * pi, di = zi * pr - zr * pi; _zr[_zp] = zr; _zi[_zp] = zi; _zp = (_zp + 1) % Lag;
            _sr[_len] = _sr[_len - 1] + dr; _si[_len] = _si[_len - 1] + di; _len++;
        }
        if (_m == null) { Vis(); if (_m == null) Trim(); }
        if (_m != null) Render();
    }

    /// <summary>Ferma la ricezione: se c'era già un pezzo d'immagine, lo consegna.</summary>
    public void Abort() { if (_m != null) Finish(_k >= 8); }

    public void Reset() { _m = null; _len = 1; _sr[0] = _si[0] = 0; _base = 0; _lastBlock = -1; Array.Clear(_zr); Array.Clear(_zi); Array.Clear(_hr); Array.Clear(_hi); }

    private void Trim()
    {
        int keep = Rate * 2; if (_len - 1 <= Rate * 4) return;
        int from = _len - 1 - keep; double r0 = _sr[from], i0 = _si[from];
        for (int i = 0; i <= keep; i++) { _sr[i] = _sr[from + i] - r0; _si[i] = _si[from + i] - i0; }
        _base += from; _len = keep + 1;
    }

    // somma dei prodotti z[n]·conj(z[n-1]) fra due istanti (anche frazionari): l'angolo è la frequenza media, pesata sull'ampiezza
    private (double R, double I) Sum(double a, double b)
    {
        double P(double[] s, double t) { t -= _base; if (t <= 0) return s[0]; if (t >= _len - 1) return s[_len - 1]; int i = (int)t; return s[i] + (t - i) * (s[i + 1] - s[i]); }
        return (P(_sr, b) - P(_sr, a), P(_si, b) - P(_si, a));
    }
    private double Freq(double a, double b) { var (r, i) = Sum(a, b); return Lo + Math.Atan2(i, r) * Rate / (2 * Math.PI * Lag); }

    // ---------- intestazione VIS ----------
    private void Vis()
    {
        long last = End / Block - 1;
        for (long e = Math.Max(_lastBlock + 1, (_base + Block - 1) / Block + 62); e <= last; e++)
        {
            _lastBlock = e;
            if (TryVis(e)) return;
        }
        if (_lastBlock < last) _lastBlock = last;
    }

    private bool TryVis(long e)
    {
        double F(long j) => Freq(j * Block, (j + 1) * Block);
        var lead = new double[30]; for (int i = 0; i < 30; i++) lead[i] = F(e - 59 + i);
        var sorted = (double[])lead.Clone(); Array.Sort(sorted); double med = sorted[15];
        if (Math.Abs(med - 1900) > 150 || lead.Count(f => Math.Abs(f - med) < 60) < 22) return false;
        double off = med - 1900;
        bool Near(double f, double hz) => Math.Abs(f - off - hz) < 80;
        double Mid(long j) => Freq((j + 0.5) * Block, (j + 2.5) * Block); // 20 ms al centro di un bit da 30 ms
        if (!Near(Mid(e - 29), 1200) || !Near(Mid(e - 2), 1200)) return false;
        int code = 0, ones = 0;
        for (int b = 0; b < 8; b++)
        {
            double f = Mid(e - 26 + 3 * b); bool one;
            if (Near(f, 1100)) one = true; else if (Near(f, 1300)) one = false; else return false;
            if (one) { ones++; if (b < 7) code |= 1 << b; }
        }
        if (ones % 2 != 0) return false;
        var m = SstvMode.ByVis(code); if (m == null) return false;
        // istante preciso del passaggio dal 1900 Hz al bit di partenza
        double best = double.MinValue; long at = (e - 29) * Block;
        for (long a = (e - 31) * Block; a <= (e - 27) * Block; a += 3) { double s = Freq(a - 240, a) - Freq(a, a + 240); if (s > best) { best = s; at = a; } }
        Begin(m, at + 3600 + (long)Math.Round(m.LeadMs * Rate / 1000), off);
        return true;
    }

    private void Begin(SstvMode m, long t0, double off)
    {
        _m = m; _t0 = t0; _off = off; _k = 0; _vals = new byte[m.Frames][][]; _rgb = new byte[m.Width * m.Height * 3]; _sync.Clear(); _fit = false;
        _start = DateTime.UtcNow - TimeSpan.FromSeconds((End - t0) / (double)Rate + 0.91);
        Started?.Invoke(m, off);
    }

    /// <summary>Per le prove: comincia subito un'immagine di questo modo, all'istante t0 (campioni dall'inizio).</summary>
    public void BeginAt(SstvMode m, long t0) => Begin(m, t0, 0);

    // ---------- righe ----------
    private double P => _m!.PeriodMs * Rate / 1000;
    private double SyncAt => _m!.SyncAtMs * Rate / 1000;

    private double Predict(int k) => _fit ? _fa + _fb * k : _t0 + SyncAt + k * P;

    private void Fit(bool robust)
    {
        if (_sync.Count < 8) { _fit = false; return; }
        var pts = _sync.ToList();
        for (int pass = 0; pass < (robust ? 3 : 1); pass++)
        {
            double mk = pts.Average(p => p.K), mt = pts.Average(p => p.At), sxy = 0, sxx = 0;
            foreach (var (k, t) in pts) { sxy += (k - mk) * (t - mt); sxx += (k - mk) * (k - mk); }
            if (sxx <= 0) return;
            double b = sxy / sxx; if (Math.Abs(b / P - 1) > 0.02) return; // più del 2%: non è una retta credibile
            _fb = b; _fa = mt - b * mk; _fit = true;
            if (robust) { var keep = pts.Where(p => Math.Abs(p.At - (_fa + _fb * p.K)) < 18).ToList(); if (keep.Count < 8 || keep.Count == pts.Count) break; pts = keep; }
        }
    }

    private double? FindSync(double s, double win)
    {
        double len = _m!.SyncMs * Rate / 1000, g = Math.Min(len, 24); double best = double.MinValue, at = 0;
        for (double a = s - win; a <= s + win; a += 1)
        {
            double inside = Freq(a, a + len) - _off, score = Freq(a - g, a) + Freq(a + len, a + len + g) - 2 * Freq(a, a + len);
            if (Math.Abs(inside - 1200) < 150 && score > best) { best = score; at = a; }
        }
        return best > 500 ? at : null;
    }

    private void Render()
    {
        var m = _m!; double win = 10.0 * Rate / 1000;
        while (_k < m.Frames)
        {
            double s = Predict(_k);
            if (End < s - SyncAt + P + win + Taps.Length) return;
            if (FindSync(s, win) is double f && (!_fit || Math.Abs(f - s) < 96)) { _sync.Add((_k, f)); Fit(false); }
            Decode(_k);
            var (row, n) = m.Paint(_vals, _k, _rgb);
            Rows?.Invoke(row, n, _rgb[(row * m.Width * 3)..((row + n) * m.Width * 3)]);
            _k++;
        }
        Finish(true);
    }

    private void Decode(int k)
    {
        var m = _m!; double r = _fit ? _fb / P : 1, start = (_fit ? _fa + _fb * k : _sync.Count > 0 && _sync[^1].K == k ? _sync[^1].At : Predict(k)) - SyncAt * r, pos = start;
        var v = _vals[k] ??= new byte[m.Channels][];
        foreach (var seg in m.Layout(k))
        {
            double dur = seg.Ms * Rate / 1000 * r;
            if (seg.Ch >= 0)
            {
                var row = v[seg.Ch] = new byte[m.Width]; double px = dur / m.Width;
                for (int x = 0; x < m.Width; x++) row[x] = SstvMode.B((Freq(pos + x * px, pos + (x + 1) * px) - _off - 1500) * 255 / 800);
            }
            pos += dur;
        }
    }

    private void Finish(bool deliver)
    {
        var m = _m!; SstvImage? im = null;
        if (deliver)
        {
            Fit(true);
            if (_fit) for (int k = 0; k < _k; k++) { Decode(k); m.Paint(_vals, k, _rgb); }
            if (_k < m.Frames) for (int i = _k * m.RowsPerFrame * m.Width * 3; i < _rgb.Length; i++) _rgb[i] = 0;
            double ppm = _fit ? (_fb / P - 1) * 1e6 : 0;
            im = new SstvImage(m, _rgb, _start, _off, _k < m.Frames, Math.Round(ppm));
        }
        _m = null; _lastBlock = End / Block; Trim();
        if (im != null) Finished?.Invoke(im);
    }
}

/// <summary>PNG senza librerie esterne: RGB a 8 bit, compressione zlib.</summary>
public static class Png
{
    private static readonly uint[] Crc = MakeCrc();
    private static uint[] MakeCrc() { var t = new uint[256]; for (uint n = 0; n < 256; n++) { uint c = n; for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1; t[n] = c; } return t; }

    public static byte[] Encode(int w, int h, byte[] rgb)
    {
        using var o = new MemoryStream();
        o.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        var hdr = new byte[13]; Be(hdr, 0, (uint)w); Be(hdr, 4, (uint)h); hdr[8] = 8; hdr[9] = 2;
        Chunk(o, "IHDR", hdr);
        using (var raw = new MemoryStream())
        {
            using (var z = new ZLibStream(raw, CompressionLevel.Optimal, true))
                for (int y = 0; y < h; y++) { z.WriteByte(0); z.Write(rgb, y * w * 3, w * 3); }
            Chunk(o, "IDAT", raw.ToArray());
        }
        Chunk(o, "IEND", []);
        return o.ToArray();
    }

    /// <summary>Legge i PNG scritti da Encode (RGB, 8 bit, filtro 0); per le prove.</summary>
    public static (int W, int H, byte[] Rgb) Decode(byte[] png)
    {
        int at = 8, w = 0, h = 0; using var idat = new MemoryStream();
        while (at < png.Length)
        {
            int len = (int)(png[at] << 24 | png[at + 1] << 16 | png[at + 2] << 8 | png[at + 3]); string type = System.Text.Encoding.ASCII.GetString(png, at + 4, 4);
            if (type == "IHDR") { w = png[at + 8] << 24 | png[at + 9] << 16 | png[at + 10] << 8 | png[at + 11]; h = png[at + 12] << 24 | png[at + 13] << 16 | png[at + 14] << 8 | png[at + 15]; }
            if (type == "IDAT") idat.Write(png, at + 8, len);
            at += 12 + len;
        }
        idat.Position = 0; using var z = new ZLibStream(idat, CompressionMode.Decompress); using var flat = new MemoryStream(); z.CopyTo(flat);
        var f = flat.ToArray(); var rgb = new byte[w * h * 3];
        for (int y = 0; y < h; y++) Array.Copy(f, y * (w * 3 + 1) + 1, rgb, y * w * 3, w * 3);
        return (w, h, rgb);
    }

    private static void Be(byte[] b, int at, uint v) { b[at] = (byte)(v >> 24); b[at + 1] = (byte)(v >> 16); b[at + 2] = (byte)(v >> 8); b[at + 3] = (byte)v; }
    private static void Chunk(Stream o, string type, byte[] data)
    {
        var len = new byte[4]; Be(len, 0, (uint)data.Length); o.Write(len);
        var t = System.Text.Encoding.ASCII.GetBytes(type); o.Write(t); o.Write(data);
        uint c = 0xFFFFFFFF; foreach (byte x in t) c = Crc[(c ^ x) & 0xFF] ^ (c >> 8); foreach (byte x in data) c = Crc[(c ^ x) & 0xFF] ^ (c >> 8);
        var cb = new byte[4]; Be(cb, 0, c ^ 0xFFFFFFFF); o.Write(cb);
    }
}
