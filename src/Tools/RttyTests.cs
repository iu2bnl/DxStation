using DxStation.Core.Digital;
using static Tests;

/// <summary>RTTY: alfabeto Baudot, generatore AFSK e lettore.</summary>
static class RttyTests
{
    static string Read(float[] audio, double center, bool markHigh = true, double noise = 0, int seed = 1, double tuneAt = 0, bool afc = true)
    {
        var d = new RttyDecoder { CenterHz = center, MarkHigh = markHigh, Afc = afc }; var sb = new System.Text.StringBuilder(); d.Text += s => sb.Append(s);
        var r = new Random(seed); var x = new float[audio.Length + RttyDecoder.Rate];
        for (int i = 0; i < x.Length; i++) { double g = 0; if (noise > 0) { double u1 = 1 - r.NextDouble(), u2 = r.NextDouble(); g = Math.Sqrt(-2 * Math.Log(u1)) * Math.Cos(2 * Math.PI * u2) * noise; } x[i] = (float)((i >= RttyDecoder.Rate / 2 && i - RttyDecoder.Rate / 2 < audio.Length ? audio[i - RttyDecoder.Rate / 2] * 0.3 : 0) + g); }
        if (tuneAt > 0) { d.Push(x.AsSpan(0, RttyDecoder.Rate)); d.Tune(tuneAt); d.Push(x.AsSpan(RttyDecoder.Rate)); }
        else d.Push(x);
        return sb.ToString().Trim();
    }

    public static void Unit()
    {
        Console.WriteLine("== RTTY ==");
        var codes = Baudot.Encode("UR 599 599 = TNX");
        Eq(string.Concat(codes.Select(c => c.Show)), "UR 599 599 ; TNX", "RTTY: testo mostrato come lo leggerà il corrispondente");
        Eq(codes.Count(c => c.Code == Baudot.Figs), 3, "RTTY: dopo lo spazio si ripete il cambio in cifre (USOS)");
        Eq(Baudot.Clean("cq de iu2bnl\r\n"), "CQ DE IU2BNL\n", "RTTY: minuscole in maiuscole, a capo come una sola riga");

        const string msg = "CQ CQ DE IU2BNL IU2BNL PSE K\r\nUR RST 599 599 NR 001";
        var (a, marks) = RttyModem.Audio(msg, 1500, true, RttyDecoder.Rate);
        Check(Math.Abs(a.Length / (double)RttyDecoder.Rate - (0.25 + 0.15 + (marks.Count + 2 + Baudot.Encode(msg).Count(c => c.Show.Length == 0) - 1) * 7.5 / 45.45)) < 0.2, "RTTY: durata dell'audio, 7,5 bit per carattere a 45,45 baud");
        Eq(Read(a, 1500), "CQ CQ DE IU2BNL IU2BNL PSE K\nUR RST 599 599 NR 001", "RTTY: testo letto senza rumore");
        Eq(Read(a, 1500, noise: 0.06), "CQ CQ DE IU2BNL IU2BNL PSE K\nUR RST 599 599 NR 001", "RTTY: testo letto con un po' di rumore");
        Check(Read(a, 1500, noise: 0.5, seed: 3).Contains("UR RST 599 599 NR 001"), "RTTY: segnale debole (14 dB in 45 Hz) letto quasi tutto");
        var (lsb, _) = RttyModem.Audio(msg, 2210, false, RttyDecoder.Rate);
        Eq(Read(lsb, 2210, markHigh: false), "CQ CQ DE IU2BNL IU2BNL PSE K\nUR RST 599 599 NR 001", "RTTY: in LSB mark sotto lo space");
        Check(Read(lsb, 2210, markHigh: true) != "CQ CQ DE IU2BNL IU2BNL PSE K\nUR RST 599 599 NR 001", "RTTY: con mark e space invertiti il testo non si legge");
        var (off, _) = RttyModem.Audio(msg, 1563, true, RttyDecoder.Rate);
        Eq(Read(off, 1500, tuneAt: 1600), "CQ CQ DE IU2BNL IU2BNL PSE K\nUR RST 599 599 NR 001", "RTTY: il clic vicino al segnale trova la sintonia giusta");
        var (drift, _) = RttyModem.Audio(msg + " " + msg, 1508, true, RttyDecoder.Rate);
        Eq(Read(drift, 1500, noise: 0.03), (msg + " " + msg).Replace("\r\n", "\n"), "RTTY: con 8 Hz di errore la correzione automatica segue il segnale");
        Eq(Read(new float[RttyDecoder.Rate * 8], 1500, noise: 0.3), "", "RTTY: solo rumore, lo squelch non mostra caratteri a caso");
        {
            // rumore passato dal filtro stretto (500 Hz) del modo RTTY-L della radio: intorno ai toni c'è solo silenzio
            var r = new Random(5); int n = RttyDecoder.Rate * 8; var nb = new float[n]; var f = new double[200]; var ph = new double[200];
            for (int k = 0; k < 200; k++) { f[k] = 1960 + r.NextDouble() * 500; ph[k] = r.NextDouble() * 2 * Math.PI; }
            for (int i = 0; i < n; i++) { double s = 0; for (int k = 0; k < 200; k++) s += Math.Sin(2 * Math.PI * f[k] * i / RttyDecoder.Rate + ph[k]); nb[i] = (float)(s * 0.02); }
            var d = new RttyDecoder { CenterHz = 2210, MarkHigh = false }; var sb = new System.Text.StringBuilder(); d.Text += s => sb.Append(s); d.Push(nb);
            Eq(sb.ToString().Trim(), "", $"RTTY: rumore dietro il filtro stretto della radio, lo squelch resta chiuso (SNR {d.Snr:0} dB)");
            var sig = RttyModem.Audio("CQ CQ DE IU2BNL IU2BNL K", 2210, false, RttyDecoder.Rate).Audio; var mix = new float[n]; for (int i = 0; i < n; i++) mix[i] = nb[i] + (i >= 6000 && i - 6000 < sig.Length ? sig[i - 6000] * 0.5f : 0);
            var d2 = new RttyDecoder { CenterHz = 2210, MarkHigh = false }; var sb2 = new System.Text.StringBuilder(); d2.Text += s => sb2.Append(s); d2.Push(mix);
            Check(sb2.ToString().Contains("DE IU2BNL"), $"RTTY: segnale in RTTY-L dietro il filtro stretto letto ({sb2.ToString().Trim()})");
        }
        var (at48, _) = RttyModem.Audio("RYRYRY", 1500, true, 48000);
        Check(Math.Abs(at48.Length / 48000.0 - a.Length / (double)RttyDecoder.Rate) > 0 && at48.Max() <= 1.0001f, "RTTY: audio a 48 kHz per la scheda di uscita, senza superare il fondo scala");
    }
}
