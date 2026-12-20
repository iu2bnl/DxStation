using System.Diagnostics;
using DxStation.Core.Digital;
using NAudio.CoreAudioApi;
using NAudio.Wave;

/// <summary>Prove del decodificatore: registrazioni reali e segnali sintetici di cui si conosce il contenuto.</summary>
static class FtxTools
{
    public static float[] ReadWav(string file)
    {
        var b = File.ReadAllBytes(file); int p = 12, ch = 1, rate = 12000, bits = 16;
        while (p + 8 <= b.Length)
        {
            var id = System.Text.Encoding.ASCII.GetString(b, p, 4); int len = BitConverter.ToInt32(b, p + 4); p += 8;
            if (id == "fmt ") { ch = BitConverter.ToInt16(b, p + 2); rate = BitConverter.ToInt32(b, p + 4); bits = BitConverter.ToInt16(b, p + 14); }
            if (id == "data")
            {
                if (rate != 12000 || bits != 16) throw new Exception($"serve un WAV a 12000 Hz e 16 bit: {file}");
                len = Math.Min(len, b.Length - p); var x = new float[len / 2 / ch];
                for (int i = 0; i < x.Length; i++) x[i] = BitConverter.ToInt16(b, p + i * 2 * ch);
                return x;
            }
            p += len + (len & 1);
        }
        throw new Exception("WAV non valido: " + file);
    }

    public static void WriteWav(string file, float[] x)
    {
        using var w = new BinaryWriter(File.Create(file)); int n = x.Length * 2;
        w.Write("RIFF"u8); w.Write(36 + n); w.Write("WAVEfmt "u8); w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(12000); w.Write(24000); w.Write((short)2); w.Write((short)16);
        w.Write("data"u8); w.Write(n); foreach (var v in x) w.Write((short)Math.Clamp(v, -32768, 32767));
    }

    private static double Gauss(Random r) => Math.Sqrt(-2 * Math.Log(1 - r.NextDouble())) * Math.Cos(2 * Math.PI * r.NextDouble());

    /// <summary>Audio di un intervallo: rumore bianco con deviazione 1 e i segnali indicati (SNR in 2500 Hz). spread: evanescenza in Hz.</summary>
    public static float[] Synth(FtxMode m, IEnumerable<(string Msg, double F, double Dt, double Snr)> sigs, Random r, double spread = 0)
    {
        var x = new float[(int)(m.Slot * 12000)];
        for (int i = 0; i < x.Length; i++) x[i] = (float)Gauss(r);
        foreach (var (msg, f, dt, snr) in sigs)
        {
            // potenza del rumore in 2500 Hz: 2500/6000 di quella totale (1)
            double amp = Math.Sqrt(2 * Math.Pow(10, snr / 10) * 2500 / 6000);
            var w = m.Waveform(m.Encode(Message77.Pack(msg)), f, out int lead); int s0 = (int)Math.Round((0.5 + dt) * 12000) - lead;
            double ph0 = r.NextDouble() * 6.28; double cr = Math.Cos(ph0), ci = Math.Sin(ph0);
            // canale a evanescenza: somma di 8 onde con spostamenti doppler casuali
            var dop = Enumerable.Range(0, 8).Select(_ => (Gauss(r) * spread / 2, r.NextDouble() * 6.28, Math.Abs(1.0))).ToArray();
            for (int i = 0; i < w.Length; i++)
            {
                int k = s0 + i; if (k < 0 || k >= x.Length) continue;
                if (spread > 0 && i % 16 == 0) { cr = ci = 0; foreach (var (d, p, a) in dop) { double z = 2 * Math.PI * d * i / 12000 + p; cr += a * Math.Cos(z); ci += a * Math.Sin(z); } cr /= Math.Sqrt(8); ci /= Math.Sqrt(8); }
                x[k] += (float)(amp * (w[i].Re * cr - w[i].Im * ci));
            }
        }
        return x;
    }

    public static int Run(string[] a)
    {
        switch (a.ElementAtOrDefault(1))
        {
            case "audio": return AudioCheck.Run(FtxMode.ByName(a.ElementAtOrDefault(2) ?? "FT4"));
            case "live": return QsoCheck.Live(FtxMode.ByName(a[2]), a[3]);
            case "qso": return QsoCheck.Run(FtxMode.ByName(a[2]), double.Parse(a.ElementAtOrDefault(3) ?? "-8", System.Globalization.CultureInfo.InvariantCulture));
            case "stage": Stage(a[2], int.Parse(a.ElementAtOrDefault(3) ?? "4")); return 0;
            case "early": EarlyCheck(a[2]); return 0;
            case "real": return Real(a[2], a.Contains("-v"));
            case "late": Late(FtxMode.ByName(a[2]), int.Parse(a.ElementAtOrDefault(3) ?? "12")); return 0;
            case "sens": foreach (var m in FtxMode.All) Sens(m, a); return 0;
            case "false": foreach (var m in FtxMode.All) if (a.Length < 4 || a[3] == m.Name) False(m, int.Parse(a.ElementAtOrDefault(2) ?? "40")); return 0;
            case "tones":
            {
                var b = Message77.Pack(a[3]); Console.WriteLine(string.Concat(b)); Console.WriteLine(string.Concat(FtxMode.ByName(a[2]).Encode(b))); return 0;
            }
            case "miss":
            {
                // elenca i casi falliti a un dato SNR: modo, SNR, prove
                var m = FtxMode.ByName(a[2]); var r = new Random(11); int bad = 0, n = int.Parse(a[4]); double snr = double.Parse(a[3], System.Globalization.CultureInfo.InvariantCulture);
                for (int i = 0; i < n; i++)
                {
                    var msg = $"CQ {(char)('A' + i % 26)}{i % 10}{(char)('A' + i / 3 % 26)}BC JN{i % 100:00}"; double f = 500 + r.NextDouble() * 2000, dt = r.NextDouble() * 0.4 - 0.2;
                    var x = Synth(m, [(msg, f, dt, snr)], r); if (new FtxDecoder(m).Decode(x).Any(d => d.Message == msg)) continue;
                    bad++; Console.WriteLine($"{f:0.0} Hz ({f / m.Baud % 1:0.00}) DT {dt:0.000}: " + new FtxDecoder(m).Explain(x, f, dt + 0.5));
                }
                Console.WriteLine($"{m.Name} {snr} dB: falliti {bad} su {n}"); return 0;
            }
            case "gen":
            {
                var m = FtxMode.ByName(a[2]); var r = new Random(1);
                WriteWav(a[3], Synth(m, [(a[4], 1500, 0, double.Parse(a[5]))], r).Select(v => v * 1000).ToArray()); return 0;
            }
            default:
                foreach (var f in a.Skip(2)) foreach (var d in new FtxDecoder(FtxMode.ByName(a[1])).Decode(ReadWav(f))) Console.WriteLine($"{d.Snr,4} {d.Dt,5:0.0} {d.Freq,5:0} ~ {d.Message}");
                return 0;
        }
    }

    /// <summary>Confronto con le decodifiche di WSJT-X salvate accanto alle registrazioni.</summary>
    private static int Real(string dir, bool verbose)
    {
        int refs = 0, match = 0, extra = 0, mine = 0; double ms = 0, worst = 0, dsnr = 0, ddt = 0; int files = 0; var h = new CallHashes();
        foreach (var wav in Directory.GetFiles(dir, "*.wav").OrderBy(f => f))
        {
            var want = File.ReadAllLines(Path.ChangeExtension(wav, ".txt")).Where(l => l.Contains('~')).Select(l =>
            {
                var c = l[(l.IndexOf('~') + 1)..].Trim(); c = System.Text.RegularExpressions.Regex.Split(c, @"\s{2,}|\s(?:a\d|\?)")[0];
                var p = l.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                return (Msg: Norm(c), Snr: int.Parse(p[1]), Dt: double.Parse(p[2], System.Globalization.CultureInfo.InvariantCulture), F: int.Parse(p[3]));
            }).DistinctBy(w => w.Msg).ToList();
            var x = ReadWav(wav); var sw = Stopwatch.StartNew(); var got = new FtxDecoder(FtxMode.Ft8, h) { KnownCall = Known }.Decode(x); double t = sw.Elapsed.TotalMilliseconds;
            ms += t; worst = Math.Max(worst, t); files++;
            var g = got.DistinctBy(d => Norm(d.Message)).ToDictionary(d => Norm(d.Message)); int ok = 0;
            // "..." e' un nominativo che uno dei due non ha saputo risolvere: vale come lo stesso messaggio se il resto coincide
            static bool Same(string a, string b) { var x = a.Split(' '); var y = b.Split(' '); return x.Length == y.Length && x.Zip(y).All(z => z.First == z.Second || z.First == "..." || z.Second == "..."); }
            want = want.Select(w => g.ContainsKey(w.Msg) || g.Values.FirstOrDefault(d => Math.Abs(d.Freq - w.F) < 8 && Same(Norm(d.Message), w.Msg)) is not { } q ? w : w with { Msg = Norm(q.Message) }).DistinctBy(w => w.Msg).ToList();
            foreach (var w in want) if (g.TryGetValue(w.Msg, out var d)) { ok++; dsnr += d.Snr - w.Snr; ddt += d.Dt - w.Dt; }
            refs += want.Count; match += ok; mine += g.Count; extra += g.Count - ok;
            if (verbose)
            {
                Console.WriteLine($"{Path.GetFileName(wav)}: WSJT-X {want.Count}, trovati {ok}, in piu' {g.Count - ok}, {t:0} ms");
                foreach (var w in want.Where(w => !g.ContainsKey(w.Msg))) Console.WriteLine($"   manca {w.Snr,4} {w.F,5} {w.Msg}");
                foreach (var d in g.Where(d => !want.Any(w => w.Msg == d.Key))) Console.WriteLine($"   in piu' {d.Value.Snr,4} {d.Value.Freq,5} {d.Key} {(d.Value.Osd ? "osd" : "")} p{d.Value.Pass}");
            }
        }
        Console.WriteLine($"{files} registrazioni: WSJT-X {refs}, miei {mine}; in comune {match} ({100.0 * match / refs:0.0}%), in piu' {extra}; tempo medio {ms / files:0} ms, massimo {worst:0}; differenza SNR {dsnr / match:+0.0;-0.0} dB, DT {ddt / match:+0.00;-0.00} s");
        return 0;
        static string Norm(string s) => System.Text.RegularExpressions.Regex.Replace(s.Replace("<", "").Replace(">", ""), @"\s+", " ").Trim();
    }

    /// <summary>Decodifica anticipata: quanti messaggi si trovano con l'audio arrivato solo fino a un certo secondo, e in quanto tempo.</summary>
    /// <summary>Messaggi delle decodifiche anticipate che né WSJT-X né la decodifica completa confermano, e falsi con solo rumore.</summary>
    private static void EarlyCheck(string dir)
    {
        static float[] Cut(float[] x, double at) { int n = Math.Min(x.Length, (int)(at * 12000)); Array.Clear(x, n, x.Length - n); return x; }
        int tot = 0, unk = 0, noise = 0; var ex = new System.Collections.Concurrent.ConcurrentBag<string>(); var o = new ParallelOptions { MaxDegreeOfParallelism = 3 };
        Parallel.ForEach(Directory.GetFiles(dir, "*.wav"), o, f =>
        {
            var want = File.ReadAllText(Path.ChangeExtension(f, ".txt")); var full = new FtxDecoder(FtxMode.Ft8) { KnownCall = Known }.Decode(ReadWav(f)).Select(d => d.Message).ToHashSet();
            foreach (var at in new[] { 10.5, 13.0 })
                foreach (var d in new FtxDecoder(FtxMode.Ft8) { KnownCall = Known, Passes = 2 }.Decode(Cut(ReadWav(f), at)).DistinctBy(d => d.Message))
                { Interlocked.Increment(ref tot); if (full.Contains(d.Message) || want.Contains(d.Message)) continue; Interlocked.Increment(ref unk); ex.Add($"{at} {d.Snr,4} {d.Message} h{d.Hard} d{d.Dist} s{d.Sync}{(d.Osd ? " osd" : "")} p{d.Pass}"); }
        });
        Parallel.For(0, 60, o, i => { foreach (var d in new FtxDecoder(FtxMode.Ft8) { KnownCall = Known, Passes = 2 }.Decode(Cut(Synth(FtxMode.Ft8, [], new Random(i)), 10.5))) { Interlocked.Increment(ref noise); ex.Add("rumore: " + d.Message); } });
        foreach (var e in ex.Order()) Console.WriteLine(e); Console.WriteLine($"{tot} messaggi anticipati, {unk} senza conferma; {noise} falsi in 60 intervalli di rumore");
    }

    private static void Stage(string dir, int every)
    {
        var files = Directory.GetFiles(dir, "*.wav").OrderBy(f => f).Where((_, i) => i % every == 0).ToList();
        var full = files.ToDictionary(f => f, f => new FtxDecoder(FtxMode.Ft8) { KnownCall = Known }.Decode(ReadWav(f)).Select(d => d.Message).ToHashSet()); int tot = full.Values.Sum(v => v.Count);
        foreach (var passes in new[] { 1, 2 })
            foreach (var at in new[] { 10.5, 11.2, 11.8, 12.4, 13.0, 13.5, 15 })
            {
                int ok = 0, extra = 0; var sw = new Stopwatch(); double worst = 0;
                foreach (var f in files)
                {
                    var x = ReadWav(f); Array.Clear(x, Math.Min(x.Length, (int)(at * 12000)), Math.Max(0, x.Length - (int)(at * 12000)));
                    double t0 = sw.Elapsed.TotalMilliseconds; sw.Start(); var g = new FtxDecoder(FtxMode.Ft8) { KnownCall = Known, Passes = passes }.Decode(x).Select(d => d.Message).ToHashSet(); sw.Stop(); worst = Math.Max(worst, sw.Elapsed.TotalMilliseconds - t0);
                    ok += g.Count(full[f].Contains); extra += g.Count(m => !full[f].Contains(m));
                }
                Console.WriteLine($"passate {passes}, audio fino a {at:0.0} s: {100.0 * ok / tot:0.0}% dei messaggi, {extra} diversi, {sw.ElapsedMilliseconds / files.Count} ms (massimo {worst:0})");
            }
        Console.WriteLine($"{files.Count} registrazioni, {tot} messaggi");
    }

    /// <summary>Trasmissione cominciata in ritardo: quanti messaggi si decodificano ancora se ne manca l'inizio.</summary>
    private static void Late(FtxMode m, int n)
    {
        var o = new System.Text.StringBuilder();
        foreach (var snr in new[] { -12, 0 })
        {
            o.Append($"{m.Name} {snr} dB:");
            foreach (var lost in new[] { 0, .15, .25, .3, .35, .4, .5 })
            {
                var r = new Random(5); int ok = 0;
                for (int i = 0; i < n; i++)
                {
                    var msg = $"{(char)('A' + i % 26)}{i % 10}{(char)('A' + i / 3 % 26)}BC IK1ABC JN{i % 100:00}"; double f = 500 + r.NextDouble() * 2000, amp = Math.Sqrt(2 * Math.Pow(10, snr / 10.0) * 2500 / 6000);
                    var s = m.Audio(m.Encode(Message77.Pack(msg)), f, 12000); var x = new float[(int)(m.Slot * 12000)]; int at = 6000 + r.Next(2400);
                    for (int k = 0; k < x.Length; k++) x[k] = (float)(0.02 * (Math.Sqrt(-2 * Math.Log(1 - r.NextDouble())) * Math.Cos(2 * Math.PI * r.NextDouble()) + (k >= at + lost * s.Length && k < at + s.Length ? amp * s[k - at] : 0)));
                    if (new FtxDecoder(m).Decode(x).Any(d => d.Message == msg)) ok++;
                }
                o.Append($" {lost * 100:0}%→{100 * ok / n}");
            }
            o.AppendLine(); Console.Write(o); o.Clear();
        }
    }

    private static void Sens(FtxMode m, string[] a)
    {
        int n = int.Parse(a.ElementAtOrDefault(2) ?? "40"); double spread = a.Contains("-fading") ? 1 : 0;
        int lo = m.Name == "FT8" ? -23 : m.Name == "FT4" ? -19 : -16; var r = new Random(5); var q = new List<(int H, double D, int S)>(); Console.Write($"{m.Name}{(spread > 0 ? " (evanescenza 1 Hz)" : "")}: ");
        for (int s = lo; s <= lo + 5; s++)
        {
            int ok = 0; double e = 0;
            for (int i = 0; i < n; i++)
            {
                var msg = $"CQ {(char)('A' + i % 26)}{i % 10}{(char)('A' + i / 3 % 26)}BC JN{i % 100:00}";
                var d = new FtxDecoder(m).Decode(Synth(m, [(msg, 500 + r.NextDouble() * 2000, r.NextDouble() * 0.4 - 0.2, s)], r, spread)).FirstOrDefault(d => d.Message == msg);
                if (d != null) { ok++; e += d.Snr; if (d.Osd) q.Add((d.Hard, d.Dist, d.Sync)); }
            }
            if (s == lo + 5 && q.Count > 4) { var hh = q.Select(v => v.H).Order().ToList(); var dd = q.Select(v => v.D).Order().ToList(); var ss = q.Select(v => v.S).Order().ToList(); Console.Write($"[OSD {q.Count}: bit diversi 50% {hh[hh.Count / 2]}, 90% {hh[hh.Count * 9 / 10]}, max {hh[^1]}; distanza 50% {dd[dd.Count / 2]}, 90% {dd[dd.Count * 9 / 10]}, max {dd[^1]}; sincro min {ss[0]}, 10% {ss[ss.Count / 10]}] "); }
            Console.Write($"{s} dB {100 * ok / n}%{(ok > 0 ? $" (stima {e / ok:0.0})" : "")}; ");
        }
        Console.WriteLine();
    }

    private static DxStation.Core.Cty? _cty;
    private static bool Known(string c) => (_cty ??= DxStation.Core.Cty.Load("App/data/cty.csv")).Lookup(c) != null;

    private static void False(FtxMode m, int n)
    {
        var r = new Random(9); int f = 0; var sw = Stopwatch.StartNew(); var ex = new List<string>();
        for (int i = 0; i < n; i++) foreach (var d in new FtxDecoder(m) { KnownCall = Known }.Decode(Synth(m, [], r))) { f++; ex.Add($"{d.Message} h{d.Hard} d{d.Dist} s{d.Sync}{(d.Osd ? "" : " BP")}"); }
        Console.WriteLine($"{m.Name}: {f} false decodifiche in {n} intervalli di solo rumore ({sw.ElapsedMilliseconds / n} ms l'uno) {string.Join(" | ", ex.Take(12))}");
    }
}

/// <summary>Ricevitore finto: produce in tempo reale, a 48 kHz, una banda con stazioni diverse in ogni intervallo.</summary>
sealed class FakeSource(Func<FtxMode> mode, double offset = 0) : IAudioSource
{
    private Timer? _t; private long _sent; private double _t0; private float[] _slot = []; private long _slotNo = long.MinValue; private FtxMode? _slotMode; private readonly Random _r = new(3);
    public static readonly string[] Calls = ["IK1ABC JN45", "K1XYZ FN42", "JA1QRS PM95", "DL2DEF JO62", "EA4GHI IN80", "PY2JKL GG66", "VK3MNO QF22", "SP5PQR KO02", "G3STU IO91", "ZS6VWX KG33"];
    public int Rate => 48000;
    public event Action<float[]>? Data;
    public event Action<string>? Failed { add { } remove { } }
    private static double Now() => (DateTime.UtcNow - DateTime.UnixEpoch).TotalSeconds;
    public void Start() { _t0 = Now(); _t = new Timer(_ => Pump(), null, 50, 50); }
    private void Pump()
    {
        lock (_r)
        {
            long want = (long)((Now() - _t0) * 48000); int n = (int)(want - _sent); if (n <= 0) return;
            var o = new float[n];
            for (int i = 0; i < n; i++)
            {
                var m = mode(); double t = _t0 + (_sent + i) / 48000.0 - offset; long no = (long)Math.Floor(t / m.Slot);
                if (no != _slotNo || m != _slotMode)
                {
                    _slotNo = no; _slotMode = m; int first = (int)(Math.Abs(no) % 2) * 5;
                    _slot = FtxTools.Synth(m, Enumerable.Range(0, 5).Select(k => ("CQ " + Calls[first + k], 600.0 + 500 * k + _r.Next(60), _r.NextDouble() * 0.3 - 0.1, -12.0 + 4 * k)), _r);
                }
                double x = (t - no * m.Slot) * 12000; int a = Math.Clamp((int)x, 0, _slot.Length - 2); float f = (float)(x - a);
                o[i] = 0.02f * (_slot[a] * (1 - f) + _slot[a + 1] * f);
            }
            _sent = want; Data?.Invoke(o);
        }
    }
    public void Dispose() => _t?.Dispose();
}

static class AudioCheck
{
    /// <summary>Prova la catena vera: riproduce a volume bassissimo un segnale e lo riascolta dalla scheda audio ("loopback").</summary>
    public static int Run(FtxMode m)
    {
        foreach (var d in WasapiSource.Devices()) Console.WriteLine((d.Output ? "uscita   " : "ingresso ") + d.Name);
        using var e = new MMDeviceEnumerator(); using var dev = e.GetDefaultAudioEndpoint(DataFlow.Render, Role.Console);
        var got = new List<string>(); using var rx = new Receiver();
        rx.Decoded += (d, t, _) => { lock (got) got.Add($"{t:HH:mm:ss} {d.Snr} dB  DT {d.Dt:0.00}  {d.Freq} Hz  {d.Message}"); };
        rx.Failed += x => Console.WriteLine("errore: " + x);
        rx.Start(new WasapiSource(dev.ID, "left"), m);
        double now = (DateTime.UtcNow - DateTime.UnixEpoch).TotalSeconds, at = Math.Ceiling((now + 0.5) / m.Slot) * m.Slot;
        // la stessa uscita usata per trasmettere, a volume bassissimo
        using var sink = new WasapiSink(dev.ID); var w = m.Audio(m.Encode(Message77.Pack("CQ IK1ABC JN45")), 1200, sink.Rate); var w2 = m.Audio(m.Encode(Message77.Pack("K1XYZ DL2DEF -12")), 1800, sink.Rate);
        for (int i = 0; i < w.Length; i++) w[i] = (w[i] + w2[i]) / 2;
        Thread.Sleep((int)Math.Max(0, (at - TxEngine.Now()) * 1000 + 250)); sink.Play(w, at + 0.5 - m.Lead, () => 0.0015f);
        Thread.Sleep((int)(m.Slot * 1000) + 2500);
        Console.WriteLine($"livello {rx.LevelDb:0} dB; decodifiche: {got.Count}"); foreach (var g in got) Console.WriteLine("  " + g);
        return got.Count >= 2 ? 0 : 1;
    }
}
