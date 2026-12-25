using System.Diagnostics;
using System.Text.Json.Nodes;
using DxStation.Core;
using DxStation.Core.Digital;

/// <summary>Prove della decodifica e della manipolazione CW, con segnali sintetici.</summary>
static class CwTests
{
    /// <summary>Audio CW a 12 kHz. jitter: irregolarità della mano; snr in 500 Hz; fade: evanescenza lenta (0-1).</summary>
    public static float[] Make(string text, double wpm, double hz, double snrDb, int seed, double jitter = 0, double fade = 0, double before = 1.5, double after = 3)
    {
        var r = new Random(seed); double G() => Math.Sqrt(-2 * Math.Log(1 - r.NextDouble())) * Math.Cos(2 * Math.PI * r.NextDouble());
        double dot = 1200 / wpm / 1000; var key = new List<(double On, double Len)>(); double t = before; double J(double x) => x * Math.Max(0.4, 1 + jitter * G());
        foreach (var c in text) { if (c == ' ') { t += J(4 * dot); continue; } foreach (var e in CwCode.Table[c]) { double l = J((e == '.' ? 1 : 3) * dot); key.Add((t, l)); t += l + J(dot); } t += J(2 * dot); }
        int n = (int)((t + after) * 12000); var x = new float[n]; const double A = 0.1; double sd = A / Math.Sqrt(2) / Math.Pow(10, snrDb / 20) * Math.Sqrt(6000 / 500.0);
        foreach (var (on, len) in key) for (int i = (int)(on * 12000); i < (on + len) * 12000 && i < n; i++) { double u = i / 12000.0 - on, k = Math.Min(1, Math.Min(u, len - u) / 0.005); x[i] = (float)(A * k * (1 - fade * (0.5 + 0.5 * Math.Sin(2 * Math.PI * i / 12000 / 7))) * Math.Sin(2 * Math.PI * hz * i / 12000)); }
        for (int i = 0; i < n; i++) x[i] += (float)(sd * G()); return x;
    }
    /// <summary>Motore usato nelle prove: rete neurale (se inclusa) o classico.</summary>
    public static bool Net = true;
    public static (string Text, CwDecoder D, string Stations) Read(float[] x, CwDecoder? d = null)
    {
        d ??= new CwDecoder { UseNet = Net }; var s = new System.Text.StringBuilder(); string st = ""; d.Text += t => { if (t.New) { if (s.Length > 0) s.Append(' '); st += t.Station; } s.Append(t.Text); };
        for (int i = 0; i < x.Length; i += 480) d.Push(x.AsSpan(i, Math.Min(480, x.Length - i))); d.Commit(); return (s.ToString().Trim(), d, st);
    }
    /// <summary>Errori per carattere (distanza di Levenshtein sul testo giusto).</summary>
    public static double Cer(string want, string got)
    {
        var p = Enumerable.Range(0, got.Length + 1).ToArray();
        for (int i = 1; i <= want.Length; i++) { int prev = p[0]; p[0] = i; for (int j = 1; j <= got.Length; j++) { int c = Math.Min(Math.Min(p[j] + 1, p[j - 1] + 1), prev + (want[i - 1] == got[j - 1] ? 0 : 1)); prev = p[j]; p[j] = c; } }
        return (double)p[got.Length] / want.Length;
    }
    /// <summary>Due stazioni che si alternano, con nota, velocità e forza diverse.</summary>
    public static float[] Two() => [.. Make("CQ CQ DE IK1ABC K", 20, 600, 15, 1, 0.05), .. Make("IK1ABC DE DL5XYZ DL5XYZ K", 27, 655, 10, 2, 0.05), .. Make("DL5XYZ DE IK1ABC UR 599 K", 20, 600, 15, 3, 0.05)];
    public const string Qso = "CQ CQ DE IK1ABC IK1ABC K DL5XYZ DE IK1ABC GM TNX FER CALL UR RST 579 579 NAME MARCO QTH TORINO HW? DL5XYZ DE IK1ABC K";

    /// <summary>Porta COM finta: ricorda ogni cambio delle linee con il suo istante, in millisecondi.</summary>
    public sealed class Wire : ICwPort
    {
        private static readonly Stopwatch W = Stopwatch.StartNew(); public readonly List<(double T, bool On)> Keys = [], Ptts = []; public bool Closed; public string Port = "";
        public void Line(bool dtr, bool on) { lock (Keys) { var l = dtr ? Ptts : Keys; if (l.Count == 0 ? on : l[^1].On != on) l.Add((W.Elapsed.TotalMilliseconds, on)); } }
        public void Dispose() => Closed = true;
        /// <summary>Il testo che si legge dal tasto, con l'errore peggiore e quello tipico sulle durate dei segni.</summary>
        public (string Text, double Worst, double Mid) Read(double dot)
        {
            var o = new System.Text.StringBuilder(); string code = ""; var err = new List<double>(); void End() { if (code.Length > 0) { o.Append(CwCode.Table.First(p => p.Value == code).Key); code = ""; } }
            lock (Keys) for (int i = 0; i + 1 < Keys.Count; i += 2)
            {
                double on = Keys[i + 1].T - Keys[i].T; bool dash = on > 2 * dot; code += dash ? '-' : '.'; err.Add(Math.Abs(on - (dash ? 3 : 1) * dot));
                if (i + 2 < Keys.Count) { double off = Keys[i + 2].T - Keys[i + 1].T; int u = off > 5 * dot ? 7 : off > 2 * dot ? 3 : 1; err.Add(Math.Abs(off - u * dot)); if (u > 1) End(); if (u == 7) o.Append(' '); }
            }
            End(); err.Sort(); return (o.ToString(), err.Count > 0 ? err[^1] : 0, err.Count > 0 ? err[err.Count / 2] : 0);
        }
    }
    internal static bool Wait(Func<bool> f, double s) { var w = Stopwatch.StartNew(); while (w.Elapsed.TotalSeconds < s) { if (f()) return true; Thread.Sleep(10); } return f(); }

    public static void Decoder()
    {
        Tests.Check(CwNet.Shared != null, "CW: rete neurale inclusa nel programma");
        foreach (var net in new[] { false, true }) Decoder(net);
        // dove il motore AI deve fare meglio: evanescenza vera e scariche
        Parallel.Invoke(new ParallelOptions { MaxDegreeOfParallelism = 3 },
            () => { var r = Read(Hard(Qso, new Air(22, 8, Qsb: 0.5), 640, 21), new CwDecoder()); double c = Cer(Qso, r.Text); Tests.Check(c <= QsbMax, $"CW AI: evanescenza profonda, errori {c * 100:0.0}% ({r.Text})"); },
            () => { var r = Read(Hard(Qso, new Air(24, 6, Qrn: 3), 560, 22), new CwDecoder()); double c = Cer(Qso, r.Text); Tests.Check(c <= QrnMax, $"CW AI: scariche, errori {c * 100:0.0}% ({r.Text})"); });
    }
    public static double QsbMax = 0.15, QrnMax = 0.05;

    private static void Decoder(bool net)
    {
        string E = net ? "CW AI" : "CW classico"; CwDecoder D() => new() { UseNet = net };
        void T(string name, double max, float[] x) { var r = Read(x, D()); double c = Cer(Qso, r.Text); Tests.Check(c <= max, $"{E}: {name}, errori {c * 100:0.0}% ({r.Text})"); }
        Parallel.Invoke(new ParallelOptions { MaxDegreeOfParallelism = 3 },
            () => T("12 parole al minuto", 0.01, Make(Qso, 12, 600, 6, 1)), () => T("20 parole al minuto, segnale debole", 0.02, Make(Qso, 20, 700, 3, 2)), () => T("35 parole al minuto", 0.01, Make(Qso, 35, 500, 10, 3)), () => T("manipolazione a mano", 0.03, Make(Qso, 20, 650, 12, 4, 0.12)),
            () => { var r = Read(Two(), D()); Tests.Check(r.Stations == "ABA" && r.Text == "CQ CQ DE IK1ABC K IK1ABC DE DL5XYZ DL5XYZ K DL5XYZ DE IK1ABC UR 599 K", $"{E}: due stazioni riconosciute ({r.Stations} {r.Text})"); },
            () => Tests.Eq(Read(Filtered(450, 950), D()).Text, "", $"{E}: rumore nel filtro a 500 Hz della radio, non esce testo"), () => Tests.Eq(Read(Filtered(575, 825), D()).Text, "", $"{E}: rumore nel filtro a 250 Hz della radio, non esce testo"),
            () => { var q = new Random(3); var n = new float[12000 * 60]; for (int i = 0; i < n.Length; i++) n[i] = (float)(0.05 * (q.NextDouble() + q.NextDouble() + q.NextDouble() - 1.5)); Tests.Eq(Read(n, D()).Text, "", $"{E}: dal solo rumore non esce testo"); },
            () => { var x = Make("CQ TEST DE IK1ABC", 25, 600, 15, 5); var y = Make("ZZZZZZZ ZZZZ ZZZZ", 25, 900, 22, 6); for (int i = 0; i < x.Length && i < y.Length; i++) x[i] += y[i]; Tests.Check(Read(x, new CwDecoder { FixedHz = 600, UseNet = net }).Text.Contains("DE IK1ABC"), $"{E}: con la nota scelta a mano legge quella, non la più forte"); });
    }

    public static void Keyer()
    {
        var w = new Wire(); string why = "?"; int n = 0; var k = new CwKeyer { Wpm = 30, LeadMs = 60, Open = () => new CwLines(o => w.Line(false, o), o => w.Line(true, o), w.Dispose) }; k.Ended += x => { why = x; Interlocked.Increment(ref n); };
        Tests.Eq(CwKeyer.Clean(" cq  de ik1abc/p è <sk> § "), "CQ DE IK1ABC/P E *", "tasto CW: testo ripulito"); Tests.Check(StationTests.Err(() => k.Send(" § ")).Contains("niente"), "tasto CW: testo vuoto");
        k.Send("cq de"); Thread.Sleep(200); k.Send("ik1abc?"); Tests.Check(Wait(() => n == 1, 15) && !k.Active, "tasto CW: finisce da solo"); var r = w.Read(40);
        Tests.Eq(r.Text, "CQ DE IK1ABC?", "tasto CW: segni giusti, con il testo aggiunto in coda"); Tests.Check(r.Mid < 1.5, $"tasto CW: durate precise (tipico {r.Mid:0.00} ms, peggiore {r.Worst:0.0} ms)");
        Tests.Check(why == "" && w.Closed && w.Ptts.Count == 2 && w.Keys[0].T - w.Ptts[0].T >= 58 && w.Ptts[1].T > w.Keys[^1].T, "tasto CW: PTT prima del primo segno e dopo l'ultimo");
        w = new Wire(); k.Send("00000 00000"); Wait(() => w.Keys.Count > 2, 3); var s = Stopwatch.StartNew(); k.Stop(); Tests.Check(s.ElapsedMilliseconds < 100 && !w.Keys[^1].On && !w.Ptts[^1].On && w.Closed && !k.Active, $"tasto CW: «Ferma» rilascia subito tutto ({s.ElapsedMilliseconds} ms)");
        w = new Wire(); k.Longest = TimeSpan.FromSeconds(0.5); k.Send("EEEEEEEEEEEEEEEEEEEEEEEEEEEEEE"); Tests.Check(Wait(() => !k.Active, 3) && why.Contains("tre minuti") && !w.Ptts[^1].On, "tasto CW: tempo massimo"); k.Longest = TimeSpan.FromMinutes(3);
        bool no = false; w = new Wire(); k.Forbid = () => no ? "cambiato modo" : null; k.Send("EEEEEEEEEEEEEEEE"); Thread.Sleep(300); no = true; Tests.Check(Wait(() => !k.Active, 2) && why == "cambiato modo" && !w.Ptts[^1].On, "tasto CW: si ferma se la radio lascia il CW"); Tests.Check(StationTests.Err(() => k.Send("E")).Contains("cambiato modo"), "tasto CW: non parte fuori dal CW");
    }

    /// <summary>Audio finto a tempo reale: ripete lo stesso segnale CW.</summary>
    public sealed class Loop(float[] x) : IAudioSource
    {
        private Timer? _t; private long _n; private readonly Stopwatch _w = new(); public int Rate => 12000; public event Action<float[]>? Data; public event Action<string>? Failed { add { } remove { } }
        public void Start() { _w.Start(); _t = new Timer(_ => { lock (_w) { int c = (int)(_w.Elapsed.TotalSeconds * 12000 - _n); if (c <= 0) return; var o = new float[c]; for (int i = 0; i < c; i++) o[i] = x[(_n + i) % x.Length]; _n += c; Data?.Invoke(o); } }, null, 50, 50); }
        public void Dispose() => _t?.Dispose();
    }

    /// <summary>La scheda CW dal programma: ascolto, lettura, trasmissione e tutti i rifiuti.</summary>
    public static void Station(string res)
    {
        var dir = Path.Combine(Path.GetTempPath(), "dxstation_cw_" + Guid.NewGuid().ToString("N")); var r = new FakeYaesu { A = 14030000, ModeA = '3' }; Wire? w = null;
        try
        {
            using (var b = new Backend(dir, res) { CatPort = (_, baud) => r.Port(baud), CwPort = p => w = new Wire { Port = p }, AudioSource = (_, _) => new Loop(Make("CQ DE DL5XYZ K", 28, 640, 15, 9)) })
            {
                JsonNode Do(string c, string a = "{}") => JsonNode.Parse(System.Text.Json.JsonSerializer.Serialize(b.Handle(c, JsonNode.Parse(a)).GetAwaiter().GetResult(), Backend.Json))!; string Why(string c, string a = "{}") => StationTests.Err(() => Do(c, a));
                Do("settings.save", """{"settings":{"callsign":"IK1ABC","grid":"JN45","rig":{"enabled":true,"type":"yaesu","serial":"COM7","baud":38400,"poll":0.3}}}"""); Tests.Check(Wait(() => Do("rig.status")["connected"]!.GetValue<bool>(), 5), "scheda CW: radio collegata");
                Tests.Check(Why("cw.send", """{"text":"TEST"}""").Contains("Configura prima"), "scheda CW: senza porta non trasmette"); Do("cw.set", """{"port":"COM9","ptt":"rts"}"""); Tests.Check(Why("cw.send", """{"text":"TEST"}""").Contains("stessa linea"), "scheda CW: tasto e PTT su linee diverse"); Do("cw.set", """{"ptt":"dtr","wpm":40}""");
                Do("cw.on"); Do("rx.listen", """{"on":true}"""); Tests.Check(Wait(() => Do("cw.status")["lines"]!.AsArray().Any(l => l!["text"]!.ToString().Contains("DE DL5XYZ")), 14), "scheda CW: testo letto dall'audio"); var li = Do("cw.status")["light"]!; Tests.Check(Math.Abs(li["tone"]!.GetValue<double>() - 640) < 6 && Math.Abs(li["wpm"]!.GetValue<double>() - 28) < 4, $"scheda CW: nota e velocità ({li["tone"]} Hz, {li["wpm"]})");
                Do("cw.send", """{"text":"dl5xyz de ik1abc ik1abc ur 599 599 k"}"""); Tests.Check(Wait(() => w is { } && w.Keys.Count > 3, 2) && w!.Port == "COM9" && w.Ptts[^1].On && Do("rig.panel")["mox"]!.GetValue<bool>(), "scheda CW: in trasmissione");
                Tests.Check(Why("rig.mox", """{"on":true}""").Contains("Ferma prima") && Why("rig.setFreq", """{"mhz":7.03}""").Contains("Ferma prima") && Why("rig.mode", """{"mode":"USB"}""").Contains("Ferma prima"), "scheda CW: durante la trasmissione niente PTT, cambi di frequenza o modo");
                Do("cw.stop"); Tests.Check(!w!.Keys[^1].On && !w.Ptts[^1].On && w.Closed, "scheda CW: fermata"); Do("cw.send", """{"text":"73 ee"}"""); Tests.Check(Wait(() => !Do("cw.status")["light"]!["tx"]!.GetValue<bool>(), 5) && Wait(() => Do("cw.status")["lines"]!.AsArray().Any(l => l!["tx"]!.GetValue<bool>() && l["text"]!.ToString() == "73 EE"), 1), "scheda CW: il testo trasmesso compare nella lettura");
                Do("cw.send", """{"text":"test test test test"}"""); Thread.Sleep(150); b.PanicStop(); Tests.Check(!w!.Ptts[^1].On && w.Closed, "scheda CW: arresto d'emergenza"); Do("cw.send", """{"text":"test test test test"}"""); Thread.Sleep(150); Do("rx.start"); Wait(() => r.ModeA == 'C' && r.A == 14074000, 5); Thread.Sleep(500); Tests.Check(!w!.Ptts[^1].On && w.Closed, "scheda CW: avviando FT8 la trasmissione CW si ferma"); Do("rx.stop");
                r.ModeA = '2'; Tests.Check(Wait(() => Do("rig.status")["mode"]!.ToString() == "USB", 3) && Why("cw.send", """{"text":"E"}""").Contains("non è in CW"), "scheda CW: rifiutata fuori dal CW"); r.ModeA = '3'; r.A = 15000000; Tests.Check(Wait(() => Do("rig.status")["freq"]!.GetValue<double>() == 15 && Do("rig.status")["mode"]!.ToString() == "CW", 3) && Why("cw.send", """{"text":"E"}""").Contains("fuori dalle bande"), "scheda CW: rifiutata fuori banda"); r.A = 14030000;
                Do("cw.set", """{"port":"COM7"}"""); Wait(() => Do("rig.status")["freq"]!.GetValue<double>() == 14.03, 3); Do("cw.send", """{"text":"0"}"""); Tests.Check(Wait(() => r.Rts && r.Dtr, 1) && Wait(() => !r.Rts && !r.Dtr && !Do("cw.status")["light"]!["tx"]!.GetValue<bool>(), 4), "scheda CW: tasto sulla porta del CAT");
                Do("settings.save", """{"settings":{"antenna":"Dipolo"}}"""); Thread.Sleep(900); Tests.Eq(Do("rig.status")["mode"]!.ToString(), "CW", "salvare le impostazioni non toglie la radio dal CW"); Do("cw.set", """{"ptt":"cat"}"""); Do("cw.send", """{"text":"0"}"""); Tests.Check(Wait(() => r.Tx, 1) && Wait(() => !r.Tx, 4), "scheda CW: PTT via CAT"); Do("cw.clear"); Tests.Eq(Do("cw.status")["lines"]!.AsArray().Count, 0, "scheda CW: lettura svuotata");
            }
        }
        catch (Exception ex) { Tests.Check(false, "scheda CW: " + ex); }
        finally { Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); try { Directory.Delete(dir, true); } catch { } }
    }

    /// <summary>Solo le prove CW.</summary>
    /// <summary>Cinque secondi di silenzio assoluto e poi il fruscio come esce dalla radio, solo dentro il suo filtro.</summary>
    private static float[] Filtered(double lo, double hi)
    {
        const int L = 300; var q = new Random(9); var h = new double[2 * L + 1]; for (int i = -L; i <= L; i++) h[i + L] = (i == 0 ? 2 * (hi - lo) / 12000 : (Math.Sin(2 * Math.PI * hi * i / 12000) - Math.Sin(2 * Math.PI * lo * i / 12000)) / (Math.PI * i)) * (0.5 + 0.5 * Math.Cos(Math.PI * i / L));
        var w = new double[12000 * 35]; for (int i = 60000; i < w.Length; i++) w[i] = 0.1 * (q.NextDouble() + q.NextDouble() + q.NextDouble() - 1.5);
        var o = new float[w.Length]; for (int i = 60000 + 2 * L; i < o.Length; i++) { double s = 0; for (int k = 0; k <= 2 * L; k++) s += h[k] * w[i - k]; o[i] = (float)s; }
        return o;
    }

    public static int Only(string res) { Parallel.Invoke(Decoder, () => Station(res), LevelTests.Rule, () => LevelTests.Run(res)); Keyer(); return 0; }

    /// <summary>Condizioni d'aria per le prove più dure.</summary>
    public sealed record Air(double Wpm, double Snr, double Jitter = 0, double Qsb = 0, double QrmHz = 0, double QrmDb = 0, double Qrn = 0, double Drift = 0);

    /// <summary>Come Make, con evanescenza di Rayleigh (Qsb in Hz), una seconda stazione vicina (QrmHz, QrmDb rispetto alla prima), scariche al secondo (Qrn) e deriva della nota (Hz in tutto).</summary>
    public static float[] Hard(string text, Air a, double hz, int seed)
    {
        var x = Make(text, a.Wpm, hz, a.Snr, seed, a.Jitter); var r = new Random(seed * 7919 + 1); double G() => Math.Sqrt(-2 * Math.Log(1 - r.NextDouble())) * Math.Cos(2 * Math.PI * r.NextDouble());
        const double A = 0.1; double sd = A / Math.Sqrt(2) / Math.Pow(10, a.Snr / 20) * Math.Sqrt(6000 / 500.0);
        if (a.Qsb > 0 || a.Drift != 0)
        {
            // il rumore resta, il segnale si rifà con guadagno complesso (Rayleigh) e deriva
            var clean = Make(text, a.Wpm, hz, 300, seed, a.Jitter); for (int i = 0; i < x.Length; i++) x[i] -= clean[i];
            double k = Math.Exp(-2 * Math.PI * a.Qsb / 100), gr = 1, gi = 0, nr = 0, ni = 0, ph = 0; const int every = 120; double norm = Math.Sqrt((1 - k * k) / 2);
            var q = new Random(seed * 31 + 5); double Q() => Math.Sqrt(-2 * Math.Log(1 - q.NextDouble())) * Math.Cos(2 * Math.PI * q.NextDouble());
            // più semplice e sicuro: busta del tasto rifatta dal testo
            var keyEnv = Envelope(text, a.Wpm, seed, a.Jitter, x.Length); if (a.Qsb > 0) for (int i = 0; i < 300; i++) { nr = k * nr + Q(); ni = k * ni + Q(); }
            for (int i = 0; i < x.Length; i++)
            {
                if (a.Qsb > 0 && i % every == 0) { nr = k * nr + Q(); ni = k * ni + Q(); gr = nr * norm; gi = ni * norm; }
                ph += 2 * Math.PI * (hz + a.Drift * i / x.Length) / 12000; x[i] += (float)(A * keyEnv[i] * (gr * Math.Sin(ph) + gi * Math.Cos(ph)));
            }
        }
        if (a.QrmDb != 0 || a.QrmHz != 0) { var o = Make(Other[seed % Other.Length], 18 + seed % 13, hz + a.QrmHz, 300, seed + 99, 0.05, 0, 0.3, 0); double g = Math.Pow(10, a.QrmDb / 20); for (int i = 0; i < x.Length && i < o.Length; i++) x[i] += (float)(g * o[i]); }
        if (a.Qrn > 0) { int n = (int)(a.Qrn * x.Length / 12000.0); for (int c = 0; c < n; c++) { int at = r.Next(x.Length); double amp = sd * (8 + 20 * r.NextDouble()), tau = 12000 * (0.001 + 0.006 * r.NextDouble()); for (int i = at; i < x.Length && i < at + 6 * tau; i++) x[i] += (float)(amp * Math.Exp(-(i - at) / tau) * G()); } }
        return x;
    }
    private static readonly string[] Other = ["TEST DE OK1RR OK1RR TEST", "CQ CQ DE W1AW W1AW K", "UR 5NN 5NN TU", "QRZ? DE EA3XYZ", "R R TNX 73 73 DE G4ABC"];
    /// <summary>Busta del tasto (0-1) per il testo, con gli stessi tempi di Make.</summary>
    public static float[] Envelope(string text, double wpm, int seed, double jitter, int n, double before = 1.5)
    {
        var r = new Random(seed); double G() => Math.Sqrt(-2 * Math.Log(1 - r.NextDouble())) * Math.Cos(2 * Math.PI * r.NextDouble());
        double dot = 1200 / wpm / 1000; var key = new List<(double On, double Len)>(); double t = before; double J(double x) => x * Math.Max(0.4, 1 + jitter * G());
        foreach (var c in text) { if (c == ' ') { t += J(4 * dot); continue; } foreach (var e in CwCode.Table[c]) { double l = J((e == '.' ? 1 : 3) * dot); key.Add((t, l)); t += l + J(dot); } t += J(2 * dot); }
        var x = new float[n]; foreach (var (on, len) in key) for (int i = (int)(on * 12000); i < (on + len) * 12000 && i < n; i++) { double u = i / 12000.0 - on; x[i] = (float)Math.Min(1, Math.Min(u, len - u) / 0.005); }
        return x;
    }

    /// <summary>Prova dura, uguale per i due motori: errori per caso e media.</summary>
    /// <summary>Confronta la rete in C# con quella dell'addestramento sullo stesso audio.</summary>
    public static int NetCheck(string bin, string test)
    {
        using var fs = File.OpenRead(bin); var net = new CwNet(fs); using var r = new BinaryReader(File.OpenRead(test));
        int n = r.ReadInt32(), T = r.ReadInt32(); var x = new float[n]; for (int i = 0; i < n; i++) x[i] = r.ReadSingle();
        var f = CwNet.Features(x, 703); double df = 0; for (int b = 0; b < CwNet.Bands; b++) for (int t = 0; t < f[b].Length; t++) df = Math.Max(df, Math.Abs(f[b][t] - r.ReadSingle()));
        var sw = Stopwatch.StartNew(); var lp = net.Run(f); var ms = sw.Elapsed.TotalMilliseconds; double dl = 0; for (int t = 0; t < T; t++) for (int v = 0; v < CwNet.Vocab.Length; v++) dl = Math.Max(dl, Math.Abs(Math.Exp(lp[t][v]) - Math.Exp(r.ReadSingle())));
        Console.WriteLine($"frame {f[0].Length}/{lp.Length} (attesi {T}), scarto bande {df:g3}, scarto probabilità {dl:g3}, {ms:0} ms per {n / 12000.0:0} s: «{string.Concat(CwNet.Greedy(lp).Select(c => c.C))}»");
        return df < 2e-3 && dl < 2e-3 && lp.Length == T ? 0 : 1;
    }

    public static int Hard(bool net = true)
    {
        Net = net; Console.WriteLine(net && CwNet.Shared != null ? "motore AI" : "motore classico");
        var cases = new List<(string Name, Air A)>();
        foreach (var w in new[] { 15.0, 25, 35 }) foreach (var s in new[] { 3.0, 0, -3, -6 }) cases.Add(($"{w} WPM {s} dB", new Air(w, s)));
        cases.Add(("QSB 0,3 Hz 10 dB", new Air(22, 10, Qsb: 0.3))); cases.Add(("QSB 1 Hz 6 dB", new Air(22, 6, Qsb: 1))); cases.Add(("mano 15% 3 dB", new Air(20, 3, 0.15))); cases.Add(("mano 25% 10 dB", new Air(20, 10, 0.25)));
        cases.Add(("QRM +120 Hz uguale 6 dB", new Air(24, 6, QrmHz: 120, QrmDb: 0))); cases.Add(("QRM +250 Hz +10 dB", new Air(24, 6, QrmHz: 250, QrmDb: 10))); cases.Add(("QRN 3/s 6 dB", new Air(24, 6, Qrn: 3))); cases.Add(("deriva 30 Hz 6 dB", new Air(24, 6, Drift: 30)));
        var sw = Stopwatch.StartNew(); var o = new double[cases.Count]; var ex = new string[cases.Count]; double secs = 0; var cpu0 = Process.GetCurrentProcess().TotalProcessorTime;
        Parallel.For(0, cases.Count, new ParallelOptions { MaxDegreeOfParallelism = 5 }, i => { double c = 0; for (int k = 0; k < 3; k++) { var au = Hard(Qso, cases[i].A, 520 + 110 * k, 11 + 17 * k + i); lock (o) secs += au.Length / 12000.0; var r = Read(au); c += Cer(Qso, r.Text) / 3; if (k == 0) ex[i] = r.Text; } o[i] = c; });
        var cpu = (Process.GetCurrentProcess().TotalProcessorTime - cpu0).TotalSeconds; Console.WriteLine($"processore: {cpu / secs * 100:0.0}% di un core ({secs:0} s di audio)");
        for (int i = 0; i < cases.Count; i++) Console.WriteLine($"{cases[i].Name,-26} {o[i] * 100,6:0.0}%  {ex[i][..Math.Min(90, ex[i].Length)]}");
        var q = new Random(3); var noise = new float[12000 * 120]; for (int i = 0; i < noise.Length; i++) noise[i] = (float)(0.05 * (q.NextDouble() + q.NextDouble() + q.NextDouble() - 1.5)); var fq = Read(noise).Text;
        var fn = Read(Hard(" ", new Air(20, 0, Qrn: 4), 600, 5)).Text;
        Console.WriteLine($"MEDIA {o.Average() * 100:0.0}%  · rumore 2 min: «{fq}» · scariche: «{fn}» · {sw.Elapsed.TotalSeconds:0} s");
        return 0;
    }

    public static int Bench()
    {
        var sw = System.Diagnostics.Stopwatch.StartNew(); var jobs = new List<(string, double, double, double, double)>();
        foreach (var w in new[] { 12.0, 18, 25, 35 }) foreach (var s in new[] { 20.0, 6, 3, 0, -3 }) jobs.Add(($"{w} WPM {s} dB", w, s, 0, 0));
        foreach (var s in new[] { 15.0, 5 }) { jobs.Add(($"mano 10% {s} dB", 20, s, 0.10, 0)); jobs.Add(($"mano 18% {s} dB", 20, s, 0.18, 0)); jobs.Add(($"evanescenza {s} dB", 22, s, 0, 0.75)); }
        var o = new string[jobs.Count]; double audio = 0;
        Parallel.For(0, jobs.Count, new ParallelOptions { MaxDegreeOfParallelism = 4 }, i => { var (n, w, s, j, f) = jobs[i]; double c = 0; string ex = ""; for (int k = 0; k < 2; k++) { var x = Make(Qso, w, 520 + 130 * k, s, 7 + k, j, f); lock (o) audio += x.Length / 12000.0; var r = Read(x); c += Cer(Qso, r.Text) / 2; ex = $"{r.D.Wpm:0} wpm {r.D.ToneHz:0} Hz {r.Stations} {r.Text}"; } o[i] = $"{n,-22} {c * 100,5:0.0}%  {ex}"; });
        foreach (var l in o) Console.WriteLine(l); Console.WriteLine($"audio {audio:0} s in {sw.Elapsed.TotalSeconds:0.0} s");
        var two = Two(); var t2 = Read(two); Console.WriteLine($"due stazioni: {t2.Stations} {t2.Text}");
        var q = new Random(3); var noise = new float[12000 * 120]; for (int i = 0; i < noise.Length; i++) noise[i] = (float)(0.05 * (q.NextDouble() + q.NextDouble() + q.NextDouble() - 1.5)); Console.WriteLine("solo rumore, 2 min: «" + Read(noise).Text + "»"); return 0;
    }
}
