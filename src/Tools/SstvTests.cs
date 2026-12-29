using DxStation.Core.Digital;
using static Tests;

/// <summary>SSTV: ogni modo trasmesso e riletto, con rumore e con le schede audio a velocità un po' diverse.</summary>
static class SstvTests
{
    static byte[] Picture(SstvMode m)
    {
        int w = m.Width, h = m.Height; var o = new byte[w * h * 3];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int i = (y * w + x) * 3, band = x * 8 / w;
                if (y < h / 2) { o[i] = (byte)((band & 1) * 220 + 20); o[i + 1] = (byte)((band >> 1 & 1) * 220 + 20); o[i + 2] = (byte)((band >> 2 & 1) * 220 + 20); }
                else { byte g = (byte)(x * 255 / (w - 1)); o[i] = g; o[i + 1] = (byte)(255 - g); o[i + 2] = (byte)(y * 255 / (h - 1)); }
            }
        return o;
    }

    static float[] Air(float[] a, double sigma, double ratio, int seed)
    {
        var r = new Random(seed); int pad = SstvDecoder.Rate; int n = (int)((a.Length - 1) / ratio); var o = new float[n + 2 * pad];
        for (int i = 0; i < n; i++) { double t = i * ratio; int j = (int)t; double f = t - j; o[pad + i] = (float)(a[j] * (1 - f) + (j + 1 < a.Length ? a[j + 1] : 0) * f); }
        for (int i = 0; i < o.Length; i++) { double u1 = 1 - r.NextDouble(), u2 = r.NextDouble(); o[i] += (float)(sigma * Math.Sqrt(-2 * Math.Log(u1)) * Math.Cos(2 * Math.PI * u2)); }
        return o;
    }

    static SstvImage? Receive(float[] audio, out int started)
    {
        var d = new SstvDecoder(); SstvImage? got = null; int s = 0; d.Started += (_, _) => s++; d.Finished += im => got = im;
        for (int i = 0; i < audio.Length; i += 1200) d.Push(audio[i..Math.Min(audio.Length, i + 1200)]);
        started = s; return got;
    }

    static double Err(byte[] a, byte[] b) { double s = 0; for (int i = 0; i < a.Length; i++) s += Math.Abs(a[i] - b[i]); return s / a.Length; }

    public static void Unit()
    {
        Console.WriteLine("== SSTV ==");
        var png = Png.Encode(3, 2, [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18]); var back = Png.Decode(png);
        Check(back.W == 3 && back.H == 2 && back.Rgb[17] == 18, "SSTV: PNG scritto e riletto");
        Eq(Math.Round(SstvMode.ByName("Martin 1")!.PeriodMs, 3), 446.446, "SSTV: riga del Martin 1 da 446,446 ms");
        Eq(Math.Round(SstvMode.ByName("Scottie 1")!.PeriodMs, 3), 428.22, "SSTV: riga dello Scottie 1 da 428,22 ms");
        Eq(Math.Round(SstvMode.ByName("Robot 36")!.Seconds), 37.0, "SSTV: il Robot 36 dura circa 36 s più l'intestazione");

        foreach (var m in SstvMode.All)
        {
            if (m.Name is "PD 180" or "PD 240" or "Scottie DX") continue; // uguali agli altri, solo più lunghi
            var pic = Picture(m); var audio = SstvEncoder.Audio(m, pic, SstvDecoder.Rate);
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var im = Receive(Air(audio, 0.05, 1.0003, m.Vis), out int st);
            double e = im == null ? 999 : Err(im.Rgb, pic);
            Check(im != null && im.Mode == m && !im.Partial && e < (m.Color == SstvColor.Rgb ? 12 : 16), $"SSTV {m.Name}: riletto con rumore e 300 ppm di differenza fra le schede audio (errore medio {e:0.0}, orologio {im?.ClockPpm} ppm, {sw.ElapsedMilliseconds} ms)");
            if (m.Name == "Martin 1") Check(st == 1, "SSTV: una sola intestazione VIS riconosciuta");
        }
        {
            var m = SstvMode.ByName("Scottie 1")!; var pic = Picture(m);
            var weak = Receive(Air(SstvEncoder.Audio(m, pic, SstvDecoder.Rate, 0.2), 0.1, 0.9998, 11), out int ws);
            double e = weak == null ? 999 : Err(weak.Rgb, pic);
            Check(weak != null && e < 35, $"SSTV: Scottie 1 debole (6 dB sopra il rumore in 3 kHz) ancora riconoscibile (errore medio {e:0.0}, VIS {ws})");
            // 48 kHz come la scheda audio, ridotto a 12 kHz prendendo un campione su quattro dopo una media
            var hi = SstvEncoder.Audio(m, pic, 48000); var lo = new float[hi.Length / 4]; for (int i = 0; i < lo.Length; i++) lo[i] = (hi[4 * i] + hi[4 * i + 1] + hi[4 * i + 2] + hi[4 * i + 3]) / 4;
            var im = Receive(Air(lo, 0.02, 1, 12), out _); double e2 = im == null ? 999 : Err(im.Rgb, pic);
            Check(im != null && e2 < 14, $"SSTV: audio generato a 48 kHz riletto (errore medio {e2:0.0})");
        }
        {
            var noise = Air(new float[SstvDecoder.Rate * 60], 0.3, 1, 13); Receive(noise, out int st);
            Eq(st, 0, "SSTV: un minuto di solo rumore, nessuna immagine");
        }
        {
            var m = SstvMode.ByName("Martin 2")!; var a = SstvEncoder.Audio(m, Picture(m), SstvDecoder.Rate);
            var d = new SstvDecoder(); SstvImage? got = null; d.Finished += im => got = im;
            var half = Air(a, 0.02, 1, 14)[..(SstvDecoder.Rate + a.Length / 2)];
            for (int i = 0; i < half.Length; i += 1200) d.Push(half[i..Math.Min(half.Length, i + 1200)]);
            d.Abort(); Check(got != null && got.Partial && d.Current == null, "SSTV: fermata a metà, consegna la parte ricevuta");
        }
    }
}
