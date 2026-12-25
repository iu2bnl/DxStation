using System.Buffers.Binary;

namespace DxStation.Core;

/// <summary>File WAV: lettura di quelli comuni (PCM 8/16/24/32 bit e float, mono o stereo) e scrittura in PCM 16 bit mono.</summary>
public static class Wav
{
    public static byte[] Write(ReadOnlySpan<short> x, int rate)
    {
        var b = new byte[44 + x.Length * 2]; var s = b.AsSpan();
        "RIFF"u8.CopyTo(s); BinaryPrimitives.WriteInt32LittleEndian(s[4..], 36 + x.Length * 2); "WAVEfmt "u8.CopyTo(s[8..]);
        BinaryPrimitives.WriteInt32LittleEndian(s[16..], 16); BinaryPrimitives.WriteInt16LittleEndian(s[20..], 1); BinaryPrimitives.WriteInt16LittleEndian(s[22..], 1);
        BinaryPrimitives.WriteInt32LittleEndian(s[24..], rate); BinaryPrimitives.WriteInt32LittleEndian(s[28..], rate * 2); BinaryPrimitives.WriteInt16LittleEndian(s[32..], 2); BinaryPrimitives.WriteInt16LittleEndian(s[34..], 16);
        "data"u8.CopyTo(s[36..]); BinaryPrimitives.WriteInt32LittleEndian(s[40..], x.Length * 2);
        for (int i = 0; i < x.Length; i++) BinaryPrimitives.WriteInt16LittleEndian(s[(44 + i * 2)..], x[i]);
        return b;
    }

    public static byte[] Write(float[] x, int rate)
    {
        var s = new short[x.Length]; for (int i = 0; i < x.Length; i++) s[i] = (short)Math.Clamp(Math.Round(x[i] * 32767), -32768, 32767);
        return Write(s, rate);
    }

    /// <summary>Campioni mono fra -1 e 1 e frequenza di campionamento.</summary>
    public static (float[] Mono, int Rate) Read(byte[] b)
    {
        var s = b.AsSpan();
        if (s.Length < 12 || !s[..4].SequenceEqual("RIFF"u8) || !s[8..12].SequenceEqual("WAVE"u8)) throw new Exception("Il file non è un WAV");
        int fmt = 0, ch = 0, rate = 0, bits = 0, p = 12; ReadOnlySpan<byte> data = default;
        while (p + 8 <= s.Length)
        {
            var id = s.Slice(p, 4); int len = BinaryPrimitives.ReadInt32LittleEndian(s[(p + 4)..]); int body = p + 8; len = Math.Min(len, s.Length - body); if (len < 0) break;
            if (id.SequenceEqual("fmt "u8) && len >= 16)
            {
                fmt = BinaryPrimitives.ReadInt16LittleEndian(s[body..]); ch = BinaryPrimitives.ReadInt16LittleEndian(s[(body + 2)..]); rate = BinaryPrimitives.ReadInt32LittleEndian(s[(body + 4)..]); bits = BinaryPrimitives.ReadInt16LittleEndian(s[(body + 14)..]);
                if (fmt == unchecked((short)0xFFFE) && len >= 26) fmt = BinaryPrimitives.ReadInt16LittleEndian(s[(body + 24)..]); // WAVE_FORMAT_EXTENSIBLE: il formato vero è nel GUID
            }
            else if (id.SequenceEqual("data"u8)) data = s.Slice(body, len);
            p = body + len + (len & 1);
        }
        if (rate <= 0 || ch <= 0 || data.IsEmpty) throw new Exception("Il file WAV è vuoto o danneggiato");
        if (!(fmt == 1 && bits is 8 or 16 or 24 or 32 || fmt == 3 && bits is 32)) throw new Exception("Formato WAV non supportato: usa PCM 16 bit");
        int step = bits / 8 * ch, n = data.Length / step; var x = new float[n];
        for (int i = 0; i < n; i++)
        {
            double sum = 0;
            for (int c = 0; c < ch; c++)
            {
                var q = data[(i * step + c * bits / 8)..];
                sum += fmt == 3 ? BinaryPrimitives.ReadSingleLittleEndian(q) : bits switch
                {
                    8 => (q[0] - 128) / 128.0,
                    16 => BinaryPrimitives.ReadInt16LittleEndian(q) / 32768.0,
                    24 => ((q[0] | q[1] << 8 | q[2] << 16) << 8 >> 8) / 8388608.0,
                    _ => BinaryPrimitives.ReadInt32LittleEndian(q) / 2147483648.0,
                };
            }
            x[i] = (float)(sum / ch);
        }
        return (x, rate);
    }

    /// <summary>Cambio di frequenza di campionamento per la voce: media sull'intervallo quando si scende, interpolazione quando si sale.</summary>
    public static float[] Resample(float[] x, int from, int to)
    {
        if (from == to || x.Length == 0) return x;
        double r = (double)from / to; int n = (int)(x.Length / r); var y = new float[n];
        for (int i = 0; i < n; i++)
        {
            double a = i * r;
            if (r > 1) { int lo = (int)a, hi = Math.Min(x.Length, (int)(a + r)); double s = 0; for (int k = lo; k < hi; k++) s += x[k]; y[i] = (float)(s / Math.Max(1, hi - lo)); }
            else { int k = (int)a; double f = a - k; y[i] = (float)(x[k] * (1 - f) + (k + 1 < x.Length ? x[k + 1] : x[k]) * f); }
        }
        return y;
    }

    /// <summary>Toglie il silenzio iniziale e finale e porta il picco a 0,9.</summary>
    public static float[] Tidy(float[] x, int rate)
    {
        float peak = 0; foreach (var v in x) peak = Math.Max(peak, Math.Abs(v));
        if (peak < 0.003f) throw new Exception("La registrazione è muta: controlla il microfono");
        float th = peak * 0.04f; int a = 0, b = x.Length - 1;
        while (a < b && Math.Abs(x[a]) < th) a++; while (b > a && Math.Abs(x[b]) < th) b--;
        a = Math.Max(0, a - rate / 20); b = Math.Min(x.Length - 1, b + rate / 10);
        var y = new float[b - a + 1]; float g = 0.9f / peak; for (int i = 0; i < y.Length; i++) y[i] = x[a + i] * g;
        int fade = Math.Min(y.Length / 2, rate / 200); for (int i = 0; i < fade; i++) { float f = i / (float)fade; y[i] *= f; y[^(i + 1)] *= f; }
        return y;
    }
}
