using DxStation.Core.Digital;
using static Tests;

/// <summary>Ricezione SuperFox, provata su una trasmissione vera di WSJT-X 3.0.2 (registrata da JTDX_CONTEST in qpc_measured.c).</summary>
static class SuperFoxTests
{
    // cinque messaggi del Fox UX7WF, nove Hound, con firma
    const string Tones0 = "0 0 69 0 108 35 0 57 44 77 0 28 2 72 102 0 40 98 80 101 91 0 41 65 22 47 82 56 0 4 111 116 85 22 7 101 0 115 0 20 53 0 0 25 0 26 94 0 100 37 20 0 82 17 33 63 0 80 104 55 34 24 0 35 128 119 109 5 3 0 101 82 15 30 71 113 46 0 125 0 120 48 0 0 40 0 53 30 0 89 63 47 57 94 78 7 46 102 9 69 112 71 64 128 123 70 82 37 72 114 92 24 94 119 75 35 50 83 51 88 60 22 5 74 124 60 62 93 48 53 52 105 123 79 61 84 56 72 1 13 112 89 65 3 53 105 27 66 80 22 91";
    const string Payload = "68 107 13 56 87 31 1 2 15 88 40 24 44 86 52 65 69 46 90 73 9 4 63 94 126 109 57 89 7 112 50 34 77 79 97 84 51 93 47 54 29 66 17 99 37 104 36 123 114 110";
    static readonly string[] Expected = ["SZ4HY UX7WF RR73", "HP8PS UX7WF RR73", "PR3WU UX7WF RR73", "LO3NTG UX7WF RR73", "VA1R UX7WF RR73", "UO1CC UX7WF +04", "B6F UX7WF -18", "BW1AP UX7WF +12", "NO1VOR UX7WF -17"]; // nel SuperFox i rapporti stanno tra -18 e +12

    static float[] Noisy(float[] a, double sigma, int seed)
    {
        var r = new Random(seed); var o = new float[a.Length];
        for (int i = 0; i < a.Length; i++) { double u1 = 1 - r.NextDouble(), u2 = r.NextDouble(); o[i] = (float)(a[i] + sigma * Math.Sqrt(-2 * Math.Log(u1)) * Math.Cos(2 * Math.PI * u2)); }
        return o;
    }

    public static void Unit()
    {
        Console.WriteLine("== SuperFox ==");
        var tones = Tones0.Split(' ').Select(int.Parse).ToArray();
        var msg = Payload.Split(' ').Select(byte.Parse).Reverse().ToArray(); // simboli nell'ordine del messaggio
        Eq(string.Join(" ", SuperFoxDecoder.Tones(msg)), Tones0, "SuperFox: codice polare e posizioni misurate danno gli stessi toni di WSJT-X");
        Eq(QpcCode.Crc(msg), 128 * 128 * msg[47] + 128 * msg[48] + msg[49], "SuperFox: controllo dei 47 simboli (lookup3) uguale a quello di WSJT-X");
        var text = SuperFoxDecoder.Unpack(msg, 0, 0, 0).Select(m => m.Text).ToList();
        Eq(string.Join(" | ", text.Order()), string.Join(" | ", Expected.Order()), "SuperFox: i nove messaggi del Fox dai simboli");

        var sw = System.Diagnostics.Stopwatch.StartNew();
        var got = SuperFoxDecoder.Decode(SuperFoxDecoder.Audio(tones, 750, 0.3, 0.2));
        Eq(string.Join(" | ", got.Select(m => m.Text).Order()), string.Join(" | ", Expected.Order()), "SuperFox: trasmissione letta dall'audio");
        Check(got.Count > 0 && Math.Abs(got[0].Dt - 0.2) < 0.1, $"SuperFox: ritardo letto ({(got.Count > 0 ? got[0].Dt : 0)} s)");
        var off = SuperFoxDecoder.Decode(Noisy(SuperFoxDecoder.Audio(tones, 790, 0.05), 0.25, 3));
        Eq(off.Count, 9, "SuperFox: segnale debole e 40 Hz fuori dal centro");
        Check(off.Count > 0 && Math.Abs(off[0].Freq - 790) < 3, $"SuperFox: frequenza del sincronismo letta ({(off.Count > 0 ? off[0].Freq : 0)} Hz)");
        Console.WriteLine($"  (decodifica in {sw.ElapsedMilliseconds} ms)");
        Eq(SuperFoxDecoder.Decode(Noisy(new float[15 * 12000], 0.25, 4)).Count, 0, "SuperFox: solo rumore, nessun messaggio");

        // un messaggio fatto qui: il controllo deve tornare anche con simboli qualsiasi
        var r = new Random(7); var x47 = new byte[47]; for (int i = 0; i < 47; i++) x47[i] = (byte)r.Next(128);
        var x = SuperFoxDecoder.WithCrc(x47); var back = SuperFoxDecoder.DecodeSymbols(Noisy(SuperFoxDecoder.Audio(SuperFoxDecoder.Tones(x)), 0.1, 5), 750, 100, 2, out _, out _, out _);
        Check(back != null && back.SequenceEqual(x), "SuperFox: simboli qualsiasi trasmessi e riletti");
    }
}
