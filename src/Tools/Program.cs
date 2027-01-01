// Strumenti di sviluppo di DxStation:
//   dxstation-tools test <cartella-risorse>              esegue i test automatici
//   dxstation-tools serve <wwwroot> <risorse> <dati> [porta]   interfaccia nel browser (sviluppo)
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;
using DxStation.Core;
using DxStation.Core.Digital;

Online.SolarUrl = Online.KpUrl = Online.HamQslUrl = ""; // nelle prove e in sviluppo nessuna richiesta vera
return args.FirstOrDefault() switch
{
    "adif" => AdifCheck.Run(args[1], args[2]),
    "test" => await Tests.Run(args.ElementAtOrDefault(1) ?? "."),
    "live" => await Tests.Live(Path.GetFullPath(args[1])),
    "unit" => Tests.Only(args[1]),
    "serve" => await DevServer.Run(args),
    "ftx" => FtxTools.Run(args),
    "sync" => SyncTests.Only(args[1]),
    "extra" => ExtrasTests.Only(args[1]),
    "cwrec" => CwAir.Rec(args),
    "cwread" => CwAir.Read(args),
    "level" => ExtrasTests.Only(args[1], LevelTests.Run),
    "contest" => ExtrasTests.Only(args[1], ContestTests2.Run),
    "cwnet" => CwTests.NetCheck(args[1], args[2]),
    "cw" => args.Length > 1 ? args[1] == "hard" ? CwTests.Hard(args.Length < 3 || args[2] != "classic") : CwTests.Only(args[1]) : CwTests.Bench(),
    _ => Usage(),
};

static int Usage() { Console.WriteLine("uso: dxstation-tools test|serve|ftx ..."); return 2; }

/// <summary>Importa un file ADIF in un log vuoto, lo riesporta e controlla campo per campo che non manchi nulla.</summary>
static class AdifCheck
{
    public static int Run(string file, string res)
    {
        var dir = Path.Combine(Path.GetTempPath(), "dxstation_adif_" + Guid.NewGuid().ToString("N")); int bad = 0;
        try
        {
            using var b = new Backend(dir, res); var text = File.ReadAllText(file); var src = Adif.Parse(text);
            JsonNode Do(string cmd, object a) => JsonNode.Parse(System.Text.Json.JsonSerializer.Serialize(b.Handle(cmd, System.Text.Json.JsonSerializer.SerializeToNode(a)).Result, Backend.Json))!;
            var sw = System.Diagnostics.Stopwatch.StartNew(); var r = Do("adif.import", new { text }); Console.WriteLine($"letti {src.Records.Count}, errori {src.Errors.Count}; importazione {sw.ElapsedMilliseconds} ms: aggiunti {r["added"]}, gia' presenti {r["dupes"]}, completati {r["updated"]}, campi {r["fieldCount"]}, dati stazione {r["station"]!.AsObject().Count}");
            var outp = Adif.Parse(Do("adif.export", new { })["text"]!.ToString()).Records.GroupBy(q => q["call"] + q["qso_date"] + q["time_on"]).ToDictionary(g => g.Key, g => g.First()); var miss = new Dictionary<string, int>(); int lost = 0;
            foreach (var q in src.Records)
            {
                if (!outp.TryGetValue(q["call"].ToUpperInvariant() + q["qso_date"] + q["time_on"], out var o)) { lost++; continue; }
                foreach (var (k, v) in q) if (k != Awards.Field && !string.Equals(o.GetValueOrDefault(k, ""), v, StringComparison.OrdinalIgnoreCase)) { miss[k] = miss.GetValueOrDefault(k) + 1; bad++; }
            }
            Console.WriteLine($"confronto: {lost} QSO senza riga propria, campi diversi: {(miss.Count == 0 ? "nessuno" : string.Join(", ", miss.Select(m => m.Key + " " + m.Value)))}");
            // diplomi: riferimenti calcolati da DxStation confrontati con quelli scritti da Log4OM
            var cty = Cty.Parse(File.ReadAllText(Path.Combine(res, "data", "cty.csv"))); var cmp = new SortedDictionary<string, (int Same, int Diff, int Only4, int OnlyDx, List<string> Ex)>();
            foreach (var q in src.Records)
            {
                var a = Awards.Stored(q.GetValueOrDefault(Awards.Field)).GroupBy(x => x.Code).ToDictionary(g => g.Key, g => g.Select(x => x.Ref).ToHashSet()); var c = Awards.Computed(q, cty).GroupBy(x => x.Code).ToDictionary(g => g.Key, g => g.Select(x => x.Ref).ToHashSet());
                foreach (var k in a.Keys.Union(c.Keys))
                {
                    var v = cmp.TryGetValue(k, out var t) ? t : (0, 0, 0, 0, new()); string ex = $"{q["call"]} dxcc {q.GetValueOrDefault("dxcc")} {q.GetValueOrDefault("band")}: L4 {(a.TryGetValue(k, out var x) ? string.Join("/", x) : "-")} Dx {(c.TryGetValue(k, out var y) ? string.Join("/", y) : "-")}";
                    if (x != null && y != null) { if (x.Overlaps(y)) v.Item1++; else { v.Item2++; if (v.Item5.Count < 4) v.Item5.Add(ex); } } else if (y == null) { v.Item3++; if (v.Item5.Count < 4) v.Item5.Add(ex); } else { v.Item4++; if (v.Item5.Count < 4) v.Item5.Add(ex); }
                    cmp[k] = v;
                }
            }
            foreach (var (k, v) in cmp) Console.WriteLine($"{k,-10} uguali {v.Same} diversi {v.Diff} solo Log4OM {v.Only4} solo DxStation {v.OnlyDx}  {string.Join(" | ", v.Ex)}");
            sw.Restart(); r = Do("adif.import", new { text }); Console.WriteLine($"seconda importazione {sw.ElapsedMilliseconds} ms: aggiunti {r["added"]}, completati {r["updated"]}");
            sw.Restart(); var aw = Do("awards", new { }); Console.WriteLine($"diplomi {sw.ElapsedMilliseconds} ms: pota {aw["pota"]!.AsObject().Count}, contee {aw["cnty"]!.AsObject().Count}, altri {string.Join(" ", aw["refs"]!.AsObject().Select(x => x.Key + "=" + x.Value!.AsObject().Count))}");
            sw.Restart(); Do("qso.list", new { search = "mantova" }); Console.WriteLine($"ricerca {sw.ElapsedMilliseconds} ms; mappa {Do("map.qsos", new { limit = 5000 })["qsos"]!.AsArray().Count}; CSV {Do("csv.export", new { })["text"]!.ToString().Split('\n')[0].Split(';').Length} colonne");
        }
        finally { Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); try { Directory.Delete(dir, true); } catch { } }
        return bad == 0 ? 0 : 1;
    }
}

static class DevServer
{
    public static async Task<int> Run(string[] args)
    {
        if (args.Length < 4) { Console.WriteLine("uso: serve <wwwroot> <risorse> <dati> [porta]"); return 2; }
        string www = Path.GetFullPath(args[1]);
        int port = args.Length > 4 ? int.Parse(args[4]) : 5177;
        using var backend = new Backend(Path.GetFullPath(args[3]), Path.GetFullPath(args[2]));
        if (args.Contains("--online")) backend.StartOnline();
        backend.PskTarget = ("127.0.0.1", 14739, 300); backend.SpotUrl = "http://127.0.0.1:14740/"; // in sviluppo non si pubblica mai nulla
        if (args.Contains("--fake-rig")) { FakeYaesu.Shared.BandMemory = true; backend.CatPort = (o, baud) => o.Port == "COM7" ? FakeYaesu.Shared.Port(baud) : throw new Exception($"La porta {o.Port} non si apre: accesso negato"); backend.ComPorts = () => ["COM3", "COM7"]; }
        if (args.Contains("--fake-audio"))
            backend.AudioSource = (_, _) => new FakeSource(() => DxStation.Core.Digital.FtxMode.ByName(((JsonNode)System.Text.Json.JsonSerializer.SerializeToNode(backend.Handle("rx.status", null).Result, Backend.Json)!)["mode"]!.ToString()));
        if (args.Contains("--fake-air"))
        {
            // etere simulato con una stazione vera e propria dall'altra parte: chiama CQ e risponde a chi la chiama
            var air = new Air(-6, 0.05); var me = new Air.Station("io") { Ptt = true }; var mode = DxStation.Core.Digital.FtxMode.ByName(args.SkipWhile(x => x != "--fake-air").ElementAtOrDefault(1) ?? "FT2");
            backend.AudioSource = (_, _) => air.Source(me); backend.AudioSink = _ => air.Sink(me);
            var robot = new AirStation(air, "K1XYZ", "FN42", mode, 1700); robot.Tx.WatchdogMinutes = 30;
            _ = Task.Run(async () => { while (true) { await Task.Delay((int)(mode.Slot * 3000)); if (!robot.Tx.Armed) try { robot.Tx.Parity = 0; robot.Tx.CallCq(); } catch (Exception ex) { Console.WriteLine(ex.Message); } } });
            robot.Rx.Decoded += (d, t, _) => { Console.WriteLine($"robot riceve: {d.Message}"); if (d.Message.StartsWith("CQ ") && robot.Tx.Seq.Step is DxStation.Core.Digital.TxStep.Cq or DxStation.Core.Digital.TxStep.None) { var p = DxStation.Core.Digital.Sequencer.Parse(d.Message); if (p.Count > 0) robot.Tx.Call(d.Message, p[0].From, d.Snr, (t - DateTime.UnixEpoch).TotalSeconds); } };
        }
        if (args.Contains("--fake-cw")) { backend.AudioSource = (_, _) => new CwTests.Loop([.. CwTests.Two(), .. new float[24000]]); backend.CwPort = p => new CwTests.Wire { Port = p }; }
        var clients = new List<HttpListenerResponse>();
        backend.Event += (name, data) =>
        {
            var bytes = Encoding.UTF8.GetBytes("data: " + Backend.EventJson(name, data) + "\n\n");
            lock (clients)
                foreach (var c in clients.ToList())
                    try { c.OutputStream.Write(bytes); c.OutputStream.Flush(); } catch { clients.Remove(c); }
        };
        var http = new HttpListener();
        http.Prefixes.Add($"http://localhost:{port}/");
        http.Start();
        Console.WriteLine($"DxStation (sviluppo) su http://localhost:{port}/");
        var mime = new Dictionary<string, string>
        {
            [".html"] = "text/html; charset=utf-8", [".js"] = "text/javascript; charset=utf-8", [".css"] = "text/css; charset=utf-8",
            [".svg"] = "image/svg+xml", [".png"] = "image/png", [".json"] = "application/json", [".ico"] = "image/x-icon",
        };
        while (true)
        {
            var ctx = await http.GetContextAsync();
            _ = Task.Run(async () =>
            {
                try
                {
                    var path = ctx.Request.Url!.AbsolutePath;
                    if (path == "/api" && ctx.Request.HttpMethod == "POST")
                    {
                        using var sr = new StreamReader(ctx.Request.InputStream, Encoding.UTF8);
                        var bytes = Encoding.UTF8.GetBytes(await backend.HandleJson(await sr.ReadToEndAsync()));
                        ctx.Response.ContentType = "application/json";
                        await ctx.Response.OutputStream.WriteAsync(bytes);
                        ctx.Response.Close();
                    }
                    else if (path == "/events")
                    {
                        ctx.Response.ContentType = "text/event-stream";
                        ctx.Response.Headers["Cache-Control"] = "no-cache";
                        ctx.Response.SendChunked = true;
                        ctx.Response.OutputStream.Write(Encoding.UTF8.GetBytes(": ok\n\n"));
                        ctx.Response.OutputStream.Flush();
                        lock (clients) clients.Add(ctx.Response);
                    }
                    else
                    {
                        var file = Path.GetFullPath(Path.Combine(www, path == "/" ? "index.html" : path.TrimStart('/')));
                        if (!file.StartsWith(www, StringComparison.OrdinalIgnoreCase) || !File.Exists(file)) { ctx.Response.StatusCode = 404; ctx.Response.Close(); return; }
                        ctx.Response.ContentType = mime.GetValueOrDefault(Path.GetExtension(file).ToLowerInvariant(), "application/octet-stream");
                        ctx.Response.Headers["Cache-Control"] = "no-store";
                        await ctx.Response.OutputStream.WriteAsync(await File.ReadAllBytesAsync(file));
                        ctx.Response.Close();
                    }
                }
                catch { try { ctx.Response.Abort(); } catch { } }
            });
        }
    }
}

static class Tests
{
    private static int _pass, _fail;
    /// <summary>Un gruppo di prove solo, mentre si lavora: rtty, fox.</summary>
    public static int Only(string what) { if (what == "rtty") RttyTests.Unit(); else if (what == "fox") FoxTests.Unit(); else if (what == "superfox") SuperFoxTests.Unit(); else if (what == "sstv") SstvTests.Unit(); Console.WriteLine($"RISULTATO: {_pass} superate, {_fail} fallite"); return _fail == 0 ? 0 : 1; }
    internal static void Check(bool cond, string name)
    {
        if (cond) Interlocked.Increment(ref _pass); else { Interlocked.Increment(ref _fail); Console.WriteLine("  FALLITO: " + name); }
    }
    internal static void Eq<T>(T actual, T expected, string name)
    {
        bool ok = EqualityComparer<T>.Default.Equals(actual, expected);
        if (ok) Interlocked.Increment(ref _pass); else { Interlocked.Increment(ref _fail); Console.WriteLine($"  FALLITO: {name} — atteso [{expected}], ottenuto [{actual}]"); }
    }

    private static bool Wait(Func<bool> ok, double s) { var e = DateTime.UtcNow.AddSeconds(s); while (DateTime.UtcNow < e) { if (ok()) return true; Thread.Sleep(10); } return ok(); }
    private static bool Throws(Action x) { try { x(); return false; } catch { return true; } }

    private static void TxMessages()
    {
            var rs2 = new Random(3);
            foreach (var m in FtxMode.All)
            {
                // il segnale generato a 48 e 44,1 kHz, riportato a 12 kHz, si decodifica alla frequenza e all'ora giuste
                foreach (var rate in new[] { 48000, 44100 })
                {
                    var w = m.Audio(m.Encode(Message77.Pack("IK1ABC K1XYZ R-07")), 1234, rate); int pad = (int)((0.5 - m.Lead) * rate); var x = new float[(int)(m.Slot * rate)]; w.CopyTo(x, pad);
                    var y = new Resampler(rate).Run(x).Select(v => v + (float)(rs2.NextDouble() - 0.5) * 0.02f).ToArray(); var d = new FtxDecoder(m).Decode(y).FirstOrDefault();
                    Check(d?.Message == "IK1ABC K1XYZ R-07" && Math.Abs(d.Freq - 1234) < 2 && Math.Abs(d.Dt) < 0.02 && w.Max() <= 1.0001, $"{m.Name}: segnale a {rate} Hz ({d?.Message}, {d?.Freq} Hz, DT {d?.Dt})");
                }
            }
            (Sequencer S, List<FtxQso> Q, List<string> E) New(string call = "IK1ABC", string grid = "JN45ol") { var s = new Sequencer(new CallHashes()); s.SetStation(call, grid); var q = new List<FtxQso>(); var e = new List<string>(); s.Completed += q.Add; s.Ended += e.Add; return (s, q, e); }
            var t = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);
            string Tx(Sequencer s) { var m = s.Next(); if (m != null) s.Sent(s.Step, t); return m ?? "-"; }

            var (a, qa, ea) = New(); a.Cq(); Eq(Tx(a), "CQ IK1ABC JN45", "CQ"); a.OnDecode("CQ K1XYZ FN42", -5, t); Eq(Tx(a), "CQ IK1ABC JN45", "CQ ripetuto senza risposta");
            a.OnDecode("IK1ABC K1XYZ FN42", -12, t); Eq(Tx(a), "K1XYZ IK1ABC -12", "risposta con il rapporto"); a.OnDecode("IK1ABC W2AAA FN20", -3, t); Eq(Tx(a), "K1XYZ IK1ABC -12", "un secondo chiamante non interrompe il QSO");
            a.OnDecode("IK1ABC K1XYZ R-09", -10, t); Eq(qa.Count, 0, "nessun QSO a log prima di RR73"); Eq(Tx(a), "K1XYZ IK1ABC RR73", "RR73"); Eq(qa.Count, 1, "a log dopo RR73");
            a.OnDecode("IK1ABC K1XYZ R-09", -10, t); Eq(Tx(a), "K1XYZ IK1ABC RR73", "RR73 ripetuto se non ricevuto"); Eq(qa.Count, 1, "a log una volta sola"); a.OnDecode("IK1ABC K1XYZ 73", -10, t); Eq(Tx(a) + ea.Count, "-1", "fine dopo 73");
            Check(qa[0] == new FtxQso("K1XYZ", "FN42", "-12", "-09", t, t), "dati del QSO");

            var (b, qb, eb) = New(); b.Call("CQ DX K1XYZ FN42", "K1XYZ", 3, t); Eq(Tx(b), "K1XYZ IK1ABC JN45", "chiamata di un CQ"); b.OnDecode("IK1ABC K1XYZ -15", 3, t); Eq(Tx(b), "K1XYZ IK1ABC R+03", "R+rapporto");
            b.OnDecode("IK1ABC K1XYZ RR73", 3, t); Eq(Tx(b), "K1XYZ IK1ABC 73", "73"); Eq(qb.Count + Tx(b), "1-", "QSO chiuso, poi silenzio"); Eq(qb[0].Sent + qb[0].Rcvd, "+03-15", "rapporti");
            var (c, qc, ec) = New(); c.Call("CQ K1XYZ FN42", "K1XYZ", 3, t); c.OnDecode("W2AAA K1XYZ RR73", 3, t); Eq(Tx(c), "K1XYZ IK1ABC JN45", "continua se chiude il QSO precedente"); c.OnDecode("W2AAA K1XYZ -05", 3, t); Eq(Tx(c) + ec.Count, "K1XYZ IK1ABC JN450", "se risponde a un altro si continua a chiamare");
            c.OnDecode("W2AAA K1XYZ RR73", 3, t); c.OnDecode("W3BBB K1XYZ FN20", 3, t); Eq(Tx(c), "K1XYZ IK1ABC JN45", "altri lo chiamano: si continua a chiamare"); Eq(Tx(c), "K1XYZ IK1ABC JN45", "chiamata ripetuta a ogni turno");
            c.OnDecode("IK1ABC K1XYZ -11", 3, t); Eq(Tx(c), "K1XYZ IK1ABC R+03", "finito con l'altro, risponde a noi: il QSO prosegue");
            var (f, qf, _) = New(); f.Call("CQ K1XYZ FN42", "K1XYZ", 3, t); f.OnDecode("W2AAA RR73; IK1ABC <K1XYZ> -08", 1, t); Eq(Tx(f), "K1XYZ IK1ABC R+01", "messaggio doppio (DXpedition)");
            var (n, _, _) = New(); n.Call("CQ PJ4/K1XYZ", "PJ4/K1XYZ", -4, t); Eq(string.Join("|", new[] { TxStep.Call, TxStep.Report, TxStep.RReport, TxStep.Rr73, TxStep.Final }.Select(n.MessageFor)), "<PJ4/K1XYZ> IK1ABC|<PJ4/K1XYZ> IK1ABC -04|<PJ4/K1XYZ> IK1ABC R-04|<PJ4/K1XYZ> IK1ABC RR73|<PJ4/K1XYZ> IK1ABC 73", "nominativo speciale altrui");
            var (o, qo, _) = New("EA8/IK1ABC", "IL18"); o.Cq(); Eq(Tx(o), "CQ EA8/IK1ABC", "CQ con nominativo speciale"); o.OnDecode("<EA8/IK1ABC> K1XYZ", -7, t); Eq(Tx(o), "K1XYZ <EA8/IK1ABC> -07", "rapporto con nominativo speciale"); o.OnDecode("<EA8/IK1ABC> K1XYZ R-01", -7, t); Eq(Tx(o), "<K1XYZ> EA8/IK1ABC RR73", "RR73 con nominativo speciale");
            var (p, _, _) = New("IK1ABC/P"); p.Call("CQ K1XYZ FN42", "K1XYZ", -4, t); Eq(Tx(p), "K1XYZ IK1ABC/P JN45", "portatile /P");
            Check(Throws(() => o.Call("CQ PJ4/K1XYZ", "PJ4/K1XYZ", 0, t)), "due nominativi speciali: rifiutato"); Check(Throws(() => New("").S.Cq()) && Throws(() => New("CIAO").S.Cq()), "senza nominativo valido non si trasmette");
            var (z, _, _) = New(); z.CqDir = "DX"; z.Cq(); Eq(Tx(z), "CQ DX IK1ABC JN45", "CQ DX"); z.CqDir = "TROPPO"; Check(Throws(z.Cq), "CQ con testo non valido rifiutato"); z.CqDir = ""; z.AutoAnswer = false; z.Cq(); z.OnDecode("IK1ABC K1XYZ FN42", 0, t); Eq(Tx(z), "CQ IK1ABC JN45", "senza risposta automatica continua il CQ");

    }

    private static void TxSafety1()
    {
            var air = new Air(-5); using var st = new AirStation(air, "IK1ABC", "JN45", FtxMode.Ft2, 1500);
            st.Tx.CallCq(); Check(Wait(() => st.Radio.Ptt, 9), "PTT premuto nel proprio intervallo"); double el = st.Radio.OnAt % 3.75; Check(el < 0.6, $"PTT all'inizio dell'intervallo ({el:0.00} s)");
            Thread.Sleep(500); var sw = System.Diagnostics.Stopwatch.StartNew(); st.Tx.StopNow(); Check(!st.Radio.Ptt && sw.ElapsedMilliseconds < 300 && !st.Tx.Armed, $"Ferma: PTT rilasciato in {sw.ElapsedMilliseconds} ms"); int k0 = st.Radio.Keys; Thread.Sleep(8000); Eq(st.Radio.Keys, k0, "dopo Ferma non riparte");
            st.Tx.Tune(); Check(Wait(() => st.Radio.Ptt, 2), "accordo: in trasmissione"); st.Tx.Tune(); Check(!st.Radio.Ptt, "accordo: secondo clic ferma");
    }

    /// <summary>Doppio clic a turno già iniziato: si parte subito, il resto del messaggio si decodifica; troppo tardi, si aspetta il turno dopo.</summary>
    private static void TxLate()
    {
        const double T = 3.75; var air = new Air(0); using var st = new AirStation(air, "IK1ABC", "JN45", FtxMode.Ft2, 1500); using var dx = new AirStation(air, "K1XYZ", "FN42", FtxMode.Ft2, 1700);
        var heard = new List<string>(); dx.Rx.Decoded += (d, _, _) => { lock (heard) heard.Add(d.Message); };
        bool Heard(string m, double s) => Wait(() => { lock (heard) return heard.Contains(m); }, s);
        double At(double el) { while (true) { var n = TxEngine.Now(); if (n % T >= el && n % T < el + 0.06) return Math.Floor(n / T) * T; Thread.Sleep(5); } }
        Thread.Sleep(4000);
        double s0 = At(0.6); st.Tx.Call("CQ K1XYZ FN42", "K1XYZ", -5, s0 - T); Wait(() => st.Radio.Ptt, 0.3); st.Tx.StopNow(); st.Tx.Call("CQ K1XYZ FN42", "K1XYZ", -5, s0 - T); Check(Wait(() => st.Radio.Ptt, 0.3), "fermata e richiamata nello stesso turno: riparte subito"); st.Tx.StopNow(); Thread.Sleep(500);
        s0 = At(0.85); st.Tx.Call("CQ K1XYZ FN42", "K1XYZ", -5, s0 - T); double lateIn = st.Tx.NextIn(), lateEl = TxEngine.Now() - s0; var lateSw = System.Diagnostics.Stopwatch.StartNew(); bool lateOn = Wait(() => st.Radio.Ptt, 0.3);
        Check(lateIn == 0 && lateOn, $"doppio clic a turno iniziato: in trasmissione subito (clic a {lateEl:0.00} s, attesa prevista {lateIn:0.00} s, PTT {(lateOn ? $"dopo {lateSw.ElapsedMilliseconds} ms" : "non premuto entro 0,3 s")})");
        Check(Wait(() => !st.Radio.Ptt, 4) && st.Radio.OffAt < s0 + 0.5 + FtxMode.Ft2.Duration + 0.4, $"la trasmissione in ritardo finisce al momento solito ({st.Radio.OffAt - s0:0.00} s)");
        Check(Heard("K1XYZ IK1ABC JN45", 3), "messaggio senza l'inizio decodificato dall'altra stazione"); st.Tx.StopNow();
        s0 = At(1.9); int k = st.Radio.Keys; st.Tx.Call("CQ K1XYZ FN42", "K1XYZ", -5, s0 - T); double w = st.Tx.NextIn(); Thread.Sleep(600); Check(st.Radio.Keys == k && w > 5 && w < 5.8, $"troppo tardi: aspetta il turno dopo ({w:0.0} s)"); st.Tx.StopNow();
        At(3.5); st.Tx.Parity = (int)(Math.Floor(TxEngine.Now() / T) + 1) % 2; st.Tx.CallCq(); Wait(() => st.Radio.Ptt, 2); s0 = At(0.75); st.Tx.Call("CQ K1XYZ FN42", "K1XYZ", -5, s0 - T);
        Check(Wait(() => st.Radio.Ptt && st.Tx.OnAir == "K1XYZ IK1ABC JN45", 0.4), "doppio clic durante il proprio CQ: lo interrompe e chiama subito"); st.Tx.StopNow(); Check(!st.Radio.Ptt, "PTT rilasciato dopo la chiamata in ritardo");
    }

    /// <summary>Decodifica anticipata: il messaggio compare prima della fine dell'intervallo, una volta sola.</summary>
    private static void EarlyNames(FtxMode m, double before)
    {
        var air = new Air(-6, 0.05); var me = new Air.Station("io"); using var dx = new AirStation(air, "K1XYZ", "FN42", m, 1700); using var rx = new Receiver();
        var got = new List<(double El, string Msg)>(); rx.Decoded += (d, t, _) => { lock (got) got.Add((TxEngine.Now() - (t - DateTime.UnixEpoch).TotalSeconds, d.Message)); };
        rx.Start(air.Source(me), m); double n = TxEngine.Now(); Thread.Sleep((int)(((m.Slot * 2 - n % m.Slot - 0.5) % m.Slot) * 1000)); dx.Tx.Parity = (int)(Math.Floor(TxEngine.Now() / m.Slot) + 1) % 2; dx.Tx.CallCq();
        Thread.Sleep((int)(m.Slot * 1000) + 1000); bool counted = Wait(() => rx.LastCount == 1, 4); dx.Tx.StopNow(); Thread.Sleep(200);
        List<(double El, string Msg)> g; lock (got) g = got.Where(x => x.Msg == "CQ K1XYZ FN42").ToList();
        Check(g.Count == 1 && g[0].El < before, $"{m.Name}: nome mostrato prima della fine dell'intervallo, una volta sola ({string.Join(" e ", g.Select(x => $"{x.El:0.0} s"))} su {m.Slot})"); Check(counted, $"{m.Name}: messaggi contati nell'intervallo"); Console.WriteLine($"{m.Name}: nome dopo {(g.Count > 0 ? g[0].El : 0):0.0} s su {m.Slot}");
    }

    private static void TxSafety2()
    {
            var air = new Air(-5); using var st = new AirStation(air, "IK1ABC", "JN45", FtxMode.Ft2, 1500);
            st.Radio.FailOn = true; st.Tx.CallCq(); Check(Wait(() => st.Notes.Count > 0, 9) && !st.Tx.Armed && !st.Radio.Ptt, "radio che non risponde: si ferma con un avviso"); st.Radio.FailOn = false;
            st.Notes.Clear(); st.Tx.CallCq(); Wait(() => st.Radio.Ptt, 9); st.Radio.FailOff = true; Check(Wait(() => st.Notes.Any(x => x.StartsWith("ATTENZIONE")), 6) && !st.Tx.Armed, "PTT che non si rilascia: avviso forte e fermo"); st.Radio.FailOff = false; air.Ptt(st.Radio).Set(false);
    }

    private static void TxSafety3()
    {
            var air = new Air(-5); using var st = new AirStation(air, "IK1ABC", "JN45", FtxMode.Ft2, 1500);
            st.Notes.Clear(); st.Tx.WatchdogMinutes = 0.02; st.Tx.CallCq(); Check(Wait(() => st.Notes.Any(x => x.StartsWith("Nessuna risposta")), 9) && !st.Tx.Armed && !st.Radio.Ptt, "limite di tempo senza risposta"); st.Tx.WatchdogMinutes = 6;
            st.Tx.CallCq(); Wait(() => st.Radio.Ptt, 9); st.Rx.Stop(); Check(Wait(() => !st.Tx.Armed && !st.Radio.Ptt, 4), "ricezione interrotta: trasmissione fermata");
    }

    private static void TxCat()
    {
            // CAT: finto rigctld
            var srv = new TcpListener(IPAddress.Loopback, 0); srv.Start(); var cmds = new List<string>(); string mode = "USB";
            _ = Task.Run(async () => { try { while (true) { using var cl = await srv.AcceptTcpClientAsync(); var ns = cl.GetStream(); var bf = new byte[64]; int nn = await ns.ReadAsync(bf); var cmd = Encoding.ASCII.GetString(bf, 0, nn).Trim(); lock (cmds) if (cmd.StartsWith('T')) cmds.Add(cmd); await ns.WriteAsync(Encoding.ASCII.GetBytes(cmd == "f" ? "14074000\n" : cmd == "m" ? mode + "\n3000\n" : "RPRT 0\n")); } } catch { } });
            using var rig = new RigClient(); rig.Start("127.0.0.1", ((IPEndPoint)srv.LocalEndpoint).Port); Wait(() => rig.Connected, 4); using (var rp = new RigPtt(rig)) { rp.Set(true); rp.Set(false); } Eq(string.Join(",", cmds), "T 1,T 0", "PTT via rigctld"); srv.Stop(); Check(Throws(() => new RigPtt(new RigClient())), "PTT via CAT senza radio: errore chiaro");
            }

    /// <summary>Motore completo: doppio clic su un CQ, QSO con una stazione vera nell'etere simulato, salvataggio nel log.</summary>
    private static async Task TxBackend(string resDir)
    {
        var dir = Path.Combine(Path.GetTempPath(), "dxstation_tx_" + Guid.NewGuid().ToString("N"));
        try
        {
            var air = new Air(-6, 0.05); var me = new Air.Station("io"); using var robot = new AirStation(air, "K1XYZ", "FN42", FtxMode.Ft2, 1700);
            using var be = new Backend(dir, resDir) { AudioSource = (_, _) => air.Source(me), AudioSink = _ => air.Sink(me) };
            var dec = new List<JsonNode>(); be.Event += (n, d) => { if (n == "decode") lock (dec) dec.Add(JsonNode.Parse(System.Text.Json.JsonSerializer.Serialize(d, Backend.Json))!); };
            async Task<JsonNode> J(string c, string a = "{}") => JsonNode.Parse(System.Text.Json.JsonSerializer.Serialize(await be.Handle(c, JsonNode.Parse(a)), Backend.Json))!;
            async Task<string> Err(string c, string a = "{}") { try { await be.Handle(c, JsonNode.Parse(a)); return ""; } catch (Exception ex) { return ex.Message; } }
            await J("settings.save", """{"settings":{"callsign":"IK1ABC","grid":"JN45ol","power":"50","lang":"it"}}"""); await J("rx.set", """{"mode":"FT2","dial":14.084}"""); await J("rx.start");
            Check((await Err("tx.cq")).Contains("Configura prima"), "senza uscita audio scelta non si trasmette"); await J("tx.set", """{"device":"x","ptt":"vox","level":100}""");
            await J("rx.set", """{"dial":14.5}"""); Check((await Err("tx.cq")).Contains("fuori dalle bande"), "fuori banda non si trasmette"); await J("rx.set", """{"dial":14.084}""");
            // senza PTT comandato (VOX) l'etere simulato va aperto a mano
            me.Ptt = true; robot.Tx.CallCq();
            Wait(() => { lock (dec) return dec.Any(d => d["message"]!.ToString() == "CQ K1XYZ FN42"); }, 15); string id; lock (dec) id = dec.First(d => d["cq"]!.ToString() == "true")["id"]!.ToString();
            var r = await J("tx.call", $"{{\"id\":\"{id}\"}}"); Check(r["client"]!.ToString() == "DxStation" && (await J("tx.status"))["freq"]!.ToString() is "1700" or "1699" or "1701", "doppio clic: DxStation chiama sulla frequenza della stazione");
            Wait(() => J("qso.list").Result["rows"]!.AsArray().Count > 0 && robot.Log.Count > 0, 40); var rows = (await J("qso.list"))["rows"]!.AsArray(); Eq(rows.Count, 1, "QSO salvato nel log");
            if (rows.Count == 1 && robot.Log.Count == 1) { var q = rows[0]!; string G(string k) => q[k]?.ToString() ?? ""; Eq($"{G("call")} {G("gridsquare")} {G("band")} {G("mode")} {G("submode")} {G("rst_sent")} {G("rst_rcvd")} {G("tx_pwr")} {G("station_callsign")}", $"K1XYZ FN42 20m MFSK FT2 {robot.Log[0].Rcvd} {robot.Log[0].Sent} 50 IK1ABC", "dati del QSO salvato"); Check(G("freq").StartsWith("14.0857") || G("freq").StartsWith("14.0856"), "frequenza con la nota audio (" + G("freq") + ")"); }
            Check(Wait(() => J("tx.status").Result["armed"]!.ToString() == "false", 9), "dopo il QSO la trasmissione si spegne da sola");
            await J("tx.cq"); await J("rx.set", """{"dial":7.052}"""); Eq((await J("tx.status"))["armed"]!.ToString(), "false", "cambiando banda la trasmissione si ferma");
        }
        finally { try { Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); Directory.Delete(dir, true); } catch { } }
    }

    /// <summary>Chiamata automatica: chi si sceglie, quando ci si arrende, quando ci si ferma.</summary>
    private static void AutoCall()
    {
        var t = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);
        Eq(AutoCaller.CallsMe("IU2BNL K1ABC -10", "IU2BNL", "W9XYZ"), "K1ABC", "chiamata automatica: un altro mi dà il rapporto");
        Eq(AutoCaller.CallsMe("IU2BNL K1ABC FN42", "IU2BNL", ""), "K1ABC", "chiamata automatica: un altro mi chiama col locatore");
        Eq(AutoCaller.CallsMe("OK6DM RR73; IU2BNL <LZ0WWA> -14", "IU2BNL", "W9XYZ"), "LZ0WWA", "chiamata automatica: rapporto per me nel messaggio doppio");
        Eq(AutoCaller.CallsMe("IU2BNL W9XYZ -10", "IU2BNL", "W9XYZ"), "", "chiamata automatica: la stazione del QSO in corso non conta");
        Eq(AutoCaller.CallsMe("IU2BNL K1ABC RR73", "IU2BNL", "") + AutoCaller.CallsMe("IU2BNL K1ABC 73", "IU2BNL", "") + AutoCaller.CallsMe("DL1AA K1ABC -10", "IU2BNL", "") + AutoCaller.CallsMe("CQ K1ABC FN42", "IU2BNL", ""), "", "chiamata automatica: RR73, 73, messaggi per altri e CQ non sono chiamate per me");
        Check(AutoCaller.ForMe("CQ K1XYZ FN42", "EU", "NA") && AutoCaller.ForMe("CQ K1XYZ", "EU", "NA") && AutoCaller.ForMe("CQ DX K1XYZ FN42", "EU", "NA") && AutoCaller.ForMe("CQ EU K1XYZ FN42", "EU", "NA"), "chiamata automatica: CQ normali, CQ DX da un altro continente, CQ verso il proprio continente");
        Check(!AutoCaller.ForMe("CQ DX DL1ABC JO62", "EU", "EU") && !AutoCaller.ForMe("CQ NA K1XYZ FN42", "EU", "NA") && !AutoCaller.ForMe("CQ POTA K1XYZ FN42", "EU", "NA") && !AutoCaller.ForMe("CQ 290 K1XYZ FN42", "EU", "NA") && !AutoCaller.ForMe("K1XYZ IK1ABC -10", "EU", "NA"), "chiamata automatica: niente CQ DX dal proprio continente, CQ per altri, gare o altre frequenze");
        AutoCandidate C(long id, string call, int snr, bool dxcc, bool band, bool grid, string msg = "") => new(id, call, msg.Length > 0 ? msg : $"CQ {call} AA00", snr, "20m", dxcc, band, grid, "NA");
        var heard = new[] { C(1, "K1AAA", 10, false, false, true), C(2, "K2BBB", -15, false, true, false), C(3, "K3CCC", -20, true, true, false), C(4, "K4DDD", 5, false, false, false), C(5, "IK1ABC", 0, true, true, true) };
        var a = new AutoCaller { NewDxcc = true, NewBand = true, NewGrid = true };
        Eq(a.Pick(heard, "IK1ABC", "EU", t)?.Call, "K3CCC", "chiamata automatica: prima il nuovo paese, anche se più debole");
        a.NewDxcc = false; Eq(a.Pick(heard, "IK1ABC", "EU", t)?.Call, "K2BBB", "chiamata automatica: senza «nuovo paese» vale la nuova banda");
        a.NewBand = false; Eq(a.Pick(heard, "IK1ABC", "EU", t)?.Call, "K1AAA", "chiamata automatica: poi il nuovo locatore");
        a.NewGrid = false; Eq(a.Pick(heard, "IK1ABC", "EU", t)?.Call, null, "chiamata automatica: niente di nuovo, nessuna chiamata (né il proprio nominativo)");
        a.NewDxcc = a.NewBand = a.NewGrid = true;
        Eq(a.Pick([C(1, "K5EEE", -5, true, false, false), C(2, "K6FFF", 3, true, false, false)], "IK1ABC", "EU", t)?.Call, "K6FFF", "chiamata automatica: a parità, il segnale più forte");
        Eq(a.Pick([C(1, "K7GGG", 0, true, false, false, "CQ NA K7GGG DN31")], "IK1ABC", "EU", t)?.Call, null, "chiamata automatica: un CQ rivolto ad altri non si chiama");
        a.Calling("K3CCC", "20m", 10, TxStep.Call);
        Check(!a.GiveUp(13, 205, 300), "chiamata automatica: tre chiamate partite non bastano per arrendersi, anche se è passato tanto tempo");
        Check(!a.GiveUp(14, 207, 207) && a.GiveUp(14, 207, 208), "chiamata automatica: dopo la quarta chiamata ci si arrende solo dopo aver ascoltato il turno della risposta");
        a.Progress(TxStep.Call, "", 14); Check(a.GiveUp(14, 207, 208), "chiamata automatica: senza risposta il passo non cambia e il conteggio resta");
        a.Progress(TxStep.RReport, "-05", 14); // ha risposto con il rapporto: si manda R-05
        Check(!a.GiveUp(17, 213, 214), "chiamata automatica: dopo una risposta il conteggio riparte (tre R+rapporto non bastano)");
        Check(!a.GiveUp(18, 215, 215) && a.GiveUp(18, 215, 216), "chiamata automatica: quattro R+rapporto senza RR73 e si passa a un'altra stazione");
        a.Progress(TxStep.RReport, "-05", 18); Check(a.GiveUp(18, 215, 216), "chiamata automatica: lo stesso passo ripetuto non fa ripartire il conteggio");
        a.Done(t, false); Eq(a.Target, "", "chiamata automatica: finita la chiamata, nessuna stazione");
        Check(a.Skipped("K3CCC", "20m", t.AddMinutes(59)) && !a.Skipped("K3CCC", "20m", t.AddMinutes(61)) && !a.Skipped("K3CCC", "40m", t), "chiamata automatica: chi non risponde si salta per un'ora, solo su quella banda");
        Check(a.Skipped("<K3CCC>", "20m", t.AddMinutes(1)) && a.Skipped("k3ccc", "20m", t.AddMinutes(1)), "chiamata automatica: il nominativo saltato vale anche tra <> o in minuscolo");
        Eq(a.Pick(heard, "IK1ABC", "EU", t.AddMinutes(1))?.Call, "K2BBB", "chiamata automatica: saltata quella che non risponde, si passa alla successiva");
        a.Skip("K2BBB", "20m", t, TimeSpan.FromHours(12)); a.Skip("K2BBB", "20m", t); Check(a.Skipped("K2BBB", "20m", t.AddHours(11)), "chiamata automatica: un QSO fatto non si richiama per ore, anche se dopo arriva una pausa più corta");
        a.IdleMinutes = 10; a.Start(t);
        Check(!a.Idle(t.AddMinutes(9.9)) && a.Idle(t.AddMinutes(10).AddSeconds(1)), "chiamata automatica: si ferma dopo i minuti scelti senza usare il PC");
        a.Alive(t.AddMinutes(5)); Check(!a.Idle(t.AddMinutes(10).AddSeconds(1)) && a.Idle(t.AddMinutes(15).AddSeconds(1)) && Math.Abs(a.IdleLeft(t.AddMinutes(6)) - 540) < 0.01, "chiamata automatica: usare il PC fa ripartire il conto");
        a.Stop(); Check(!a.On && !a.Idle(t.AddHours(1)), "chiamata automatica: spenta non si ferma niente");

        var q = new AutoCaller { NewDxcc = false, NewBand = false, NewGrid = false };
        Check(q.CqOnly && !a.CqOnly, "chiamata automatica: senza nessuna spunta si fa solo CQ col proprio nominativo");
        q.Start(t); Check(!q.CqStopped, "chiamata automatica solo CQ: appena accesa si comincia col CQ");
        q.LastStep = TxStep.Cq; Check(q.CqStopped, "chiamata automatica solo CQ: se il CQ si ferma senza risposte (limite di tempo, errore) ci si ferma");
        q.LastStep = TxStep.Final; Check(!q.CqStopped, "chiamata automatica solo CQ: finito un QSO si riprende il CQ");
        q.Start(t); Check(q.LastStep == TxStep.None && q.Target == "", "chiamata automatica solo CQ: riaccesa riparte da capo");

        // filtro sul nominativo (gare WWA): solo chi contiene il testo, anche già collegato, ma non negli ultimi 32 giorni
        var w = new AutoCaller { NewDxcc = false, NewBand = false, NewGrid = false, Match = " wwa " };
        Check(!w.CqOnly && w.Match == "WWA" && w.Matches("<K1WWA>") && !w.Matches("K1ABC"), "chiamata automatica: con il filtro sul nominativo non è solo CQ");
        AutoCandidate W(long id, string call, int snr, bool recent, string msg = "") => new(id, call, msg.Length > 0 ? msg : $"CQ {call} FN42", snr, "20m", false, false, false, "NA", recent);
        Eq(w.Pick([W(1, "K1ABC", 20, false), W(2, "K1WWA", -18, false), W(3, "W2WWA", 5, true)], "IK1ABC", "EU", t)?.Call, "K1WWA", "chiamata automatica: col filtro solo i nominativi che lo contengono, anche già a log; non chi è collegato da meno di 32 giorni");
        Eq(w.Pick([W(1, "K1WWA", -3, false), W(2, "DL0WWA", 7, false)], "IK1ABC", "EU", t)?.Call, "DL0WWA", "chiamata automatica: col filtro, fra più stazioni la più forte");
        Eq(w.Pick([W(1, "K1WWA", 0, false, "CQ WWA K1WWA FN42")], "IK1ABC", "EU", t)?.Call, "K1WWA", "chiamata automatica: col filtro vale anche il CQ di gara (CQ WWA)");
        Eq(w.Pick([W(1, "K1WWA", 0, false, "CQ NA K1WWA FN42"), W(2, "K2WWA", 0, false, "CQ 290 K2WWA FN42")], "IK1ABC", "EU", t)?.Call, null, "chiamata automatica: col filtro non si chiamano i CQ verso un altro continente o su un'altra frequenza");
        w.Calling("K1WWA", "20m", 0, TxStep.Call); w.Done(t, false);
        Eq(w.Pick([W(1, "K1WWA", 0, false), W(2, "DL0WWA", -20, false)], "IK1ABC", "EU", t.AddMinutes(1))?.Call, "DL0WWA", "chiamata automatica: col filtro, chi non risponde si lascia e si passa al prossimo");
        Check(!AutoCaller.ForMeOrContest("CQ DX DL1ABC JO62", "EU", "EU") && AutoCaller.ForMeOrContest("CQ TEST K1WWA FN42", "EU", "NA"), "chiamata automatica: CQ di gara sì, CQ DX dal proprio continente no");
    }

    /// <summary>Chiamata automatica dal programma, in etere simulato: trova una stazione nuova, fa il QSO, non la richiama, Ferma la spegne.</summary>
    private static async Task TxAuto(string resDir)
    {
        var dir = Path.Combine(Path.GetTempPath(), "dxstation_auto_" + Guid.NewGuid().ToString("N"));
        try
        {
            var air = new Air(-6, 0.05); var me = new Air.Station("io"); using var robot = new AirStation(air, "K1XYZ", "FN42", FtxMode.Ft2, 1700);
            using var be = new Backend(dir, resDir) { AudioSource = (_, _) => air.Source(me), AudioSink = _ => air.Sink(me) };
            var notes = new List<string>(); be.Event += (n, d) => { if (n is "toast" or "log") lock (notes) notes.Add(System.Text.Json.JsonSerializer.Serialize(d, Backend.Json)); };
            async Task<JsonNode> J(string c, string a = "{}") => JsonNode.Parse(System.Text.Json.JsonSerializer.Serialize(await be.Handle(c, JsonNode.Parse(a)), Backend.Json))!;
            async Task<string> Err(string c, string a = "{}") { try { await be.Handle(c, JsonNode.Parse(a)); return ""; } catch (Exception ex) { return ex.Message; } }
            await J("settings.save", """{"settings":{"callsign":"IK1ABC","grid":"JN45ol","lang":"it"}}"""); await J("rx.set", """{"mode":"FT2","dial":14.084}"""); await J("rx.start");
            Check((await Err("auto.set", """{"on":true}""")).Contains("Configura prima"), "chiamata automatica: senza trasmissione configurata non parte");
            await J("tx.set", """{"device":"x","ptt":"vox","level":100,"autoDxcc":false,"autoBand":false,"autoGrid":false}""");
            var c0 = await J("auto.set", """{"on":true}"""); Check(c0["autoCall"]!["on"]!.GetValue<bool>() && c0["autoCall"]!["cq"]!.GetValue<bool>(), "chiamata automatica: senza spunte si accende in solo CQ");
            await Task.Delay(1500); var c1 = await J("tx.status"); Check(c1["armed"]!.GetValue<bool>() && c1["step"]!.GetValue<int>() == 6, "chiamata automatica solo CQ: parte il CQ col proprio nominativo");
            var c2 = await J("tx.stop"); Check(!c2["autoCall"]!["on"]!.GetValue<bool>() && !c2["armed"]!.GetValue<bool>(), "chiamata automatica solo CQ: Ferma spegne CQ e chiamata automatica");
            await J("tx.set", """{"autoDxcc":true,"autoBand":true,"autoIdle":5}""");
            var s = await J("auto.set", """{"on":true}"""); Check(s["autoCall"]!["on"]!.GetValue<bool>() && s["autoCall"]!["idleLeft"]!.GetValue<int>() is > 290 and <= 300, "chiamata automatica: accesa, si ferma fra 5 minuti senza usare il PC");
            me.Ptt = true; robot.Tx.CallCq(); // senza PTT comandato (VOX) l'etere simulato va aperto a mano
            Check(Wait(() => J("tx.status").Result["autoCall"]!["target"]!.ToString() == "K1XYZ", 15), "chiamata automatica: chiama da sola la stazione nuova in CQ");
            Check(Wait(() => J("qso.list").Result["rows"]!.AsArray().Count > 0 && robot.Log.Count > 0, 40), "chiamata automatica: QSO fatto e salvato");
            var rows = (await J("qso.list"))["rows"]!.AsArray(); Check(rows.Count == 1 && rows[0]!["call"]!.ToString() == "K1XYZ" && robot.Log.Count == 1 && robot.Log[0].Call == "IK1ABC", "chiamata automatica: nel log K1XYZ, e l'altra stazione ha noi");
            string Seen() { var x = J("tx.status").Result; return $"armed {x["armed"]}, dx {x["dx"]}, step {x["step"]}, auto {x["autoCall"]!.ToJsonString()}; avvisi: {string.Join(" | ", notes)}"; }
            Check(Wait(() => J("tx.status").Result["armed"]!.ToString() == "false", 9) && (await J("tx.status"))["autoCall"]!["on"]!.GetValue<bool>(), "chiamata automatica: finito il QSO resta accesa e ascolta (" + Seen() + ")");
            robot.Tx.CallCq(); bool again = Wait(() => J("tx.status").Result["armed"]!.ToString() == "true", 4 * FtxMode.Ft2.Slot);
            Check(!again, "chiamata automatica: la stazione appena collegata non si richiama (" + Seen() + ")");
            await J("tx.stop"); Check(!(await J("tx.status"))["autoCall"]!["on"]!.GetValue<bool>(), "chiamata automatica: Ferma TX la spegne");
            await J("auto.set", """{"on":true}"""); await J("rx.stop"); Check(!(await J("tx.status"))["autoCall"]!["on"]!.GetValue<bool>(), "chiamata automatica: fermando la ricezione si spegne");

            // chiamata fatta a mano a una stazione che poi tace, e chiamata automatica accesa dopo: anche questa si lascia dopo 4 trasmissioni
            // (prima andava avanti senza fine) e la stazione non si richiama
            await J("rx.start"); using var mute = new AirStation(air, "DL2DEF", "JO62", FtxMode.Ft2, 1900);
            // il doppio clic riesce appena il CQ di DL2DEF è stato decodificato
            mute.Tx.CallCq(); bool heardCq = Wait(() => Err("tx.call", """{"call":"DL2DEF"}""").Result.Length == 0, 4 * FtxMode.Ft2.Slot);
            mute.Tx.StopNow(); // da qui DL2DEF non trasmette più
            Check(heardCq && (await J("tx.status"))["dx"]!.ToString() == "DL2DEF", "chiamata automatica: chiamata a mano a DL2DEF in corso (" + Seen() + ")");
            await J("auto.set", """{"on":true}""");
            string AppLog() { try { using var f = new FileStream(Path.Combine(dir, "logs", "dxstation.log"), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete); return new StreamReader(f).ReadToEnd(); } catch { return ""; } }
            bool left = Wait(() => AppLog().Contains("DL2DEF non risponde"), 7 * 2 * FtxMode.Ft2.Slot);
            Check(left, "chiamata automatica: la chiamata già in corso a chi non risponde si lascia dopo 4 trasmissioni (" + Seen() + ")");
            mute.Tx.CallCq(); bool recalled = Wait(() => J("tx.status").Result["dx"]!.ToString() == "DL2DEF" && J("tx.status").Result["armed"]!.ToString() == "true", 4 * FtxMode.Ft2.Slot);
            mute.Tx.StopNow(); Check(!recalled, "chiamata automatica: chi non ha risposto non si richiama (" + Seen() + ")");
            await J("tx.stop");
        }
        finally { try { Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); Directory.Delete(dir, true); } catch { } }
    }

    /// <summary>Solo le prove in tempo reale della trasmissione, senza altro carico.</summary>
    public static async Task<int> Live(string resDir)
    {
        ThreadPool.SetMinThreads(64, 64);
        await RunLive(resDir);
        Console.WriteLine($"RISULTATO: {_pass} superati, {_fail} falliti");
        return _fail == 0 ? 0 : 1;
    }

    /// <summary>Le prove in tempo reale, una alla volta: insieme saturano un PC da 4 core e i tempi misurati (decimi di secondo) non tornano.</summary>
    private static async Task RunLive(string resDir)
    {
        Console.WriteLine("== Trasmissione in tempo reale ==");
        Func<Task>[] live = [() => Task.Run(TxSafety1), () => Task.Run(TxLate), () => Task.Run(() => EarlyNames(FtxMode.Ft8, 14.4)), () => Task.Run(() => EarlyNames(FtxMode.Ft4, 7.2)), () => Task.Run(TxSafety2), () => Task.Run(TxSafety3), () => Task.Run(TxCat), () => TxBackend(resDir), () => TxAuto(resDir), () => Task.Run(FoxTests.Air), () => Task.Run(StationTests.Cat), () => Task.Run(StationTests.Psk), () => Task.Run(StationTests.Audio), () => Task.Run(StationTests.Jtdx), () => Task.Run(() => StationTests.Full(resDir))];
        // DXSTATION_LIVE=n esegue solo la prova n (da 0), per cercare un problema senza aspettare tutte le altre
        if (int.TryParse(Environment.GetEnvironmentVariable("DXSTATION_LIVE"), out var only) && only >= 0 && only < live.Length) live = [live[only]];
        foreach (var l in live) try { await l(); } catch (Exception ex) { Check(false, "prova della trasmissione: " + ex); }
    }

    /// <summary>Senza le prove in tempo reale, da eseguire a parte con «live» quando il PC è carico.</summary>
    private static bool Quiet => Environment.GetCommandLineArgs().Contains("--no-live");

    public static async Task<int> Run(string resDir)
    {
        resDir = Path.GetFullPath(resDir);
        // prove della trasmissione in tempo reale: girano una alla volta dopo le altre (RunLive)
        foreach (var fm in new[] { FtxMode.Ft8, FtxMode.Ft4, FtxMode.Ft2 })
            Check(new[] { 0.0, 0.1, 0.2, 0.5 }.All(d => TxEngine.HoldUntil(fm, d) <= TxEngine.LastStart(fm, d) - 0.1), $"{fm.Name}: con il PC occupato il turno di trasmissione non salta");
        // le prove in tempo reale occupano un thread ciascuna: senza questi in più, timer e audio simulato resterebbero in coda
        ThreadPool.SetMinThreads(64, 64);
        Console.WriteLine("== Trasmissione ==");
        TxMessages(); AutoCall(); FoxTests.Unit(); RttyTests.Unit(); SuperFoxTests.Unit(); SstvTests.Unit();
        Console.WriteLine("== ADIF ==");
        {
            var p = Adif.Parse("intestazione <adif_ver:5>3.1.4 <eoh>\n<CALL:6>IK1ABC <QSO_DATE:8>20250102 <time_on:6>123456 <BAND:3>20M <mode:3>SSB <eor>\n<call:5>K1ABC<eor>\n<call:4>W1AW <qso_date:8>20250103 <comment:7>ciao <3 <eor>");
            Eq(p.Records.Count, 2, "record validi");
            Eq(p.Errors.Count, 1, "record senza data segnalato");
            Eq(p.Records[0]["call"], "IK1ABC", "call");
            Eq(p.Records[0]["band"], "20M", "band");
            Eq(p.Records[1]["comment"], "ciao <3", "campo con '<' nel valore");
            var text = Adif.Write(p.Records);
            var again = Adif.Parse(text);
            Eq(again.Records.Count, 2, "round trip");
            Eq(again.Records[1]["comment"], "ciao <3", "round trip valore");
            Eq(Adif.Parse("spazzatura senza tag").Records.Count, 0, "file non ADIF");
            Eq(Adif.Parse("<call:99>X<eor>").Errors.Count, 1, "campo troncato");
        }

        Console.WriteLine("== Geografia ==");
        {
            var jn45 = Geo.GridToLatLon("JN45")!.Value;
            Check(Math.Abs(jn45.Lat - 45.5) < 0.01 && Math.Abs(jn45.Lon - 9.0) < 0.01, "JN45 centro");
            var sub = Geo.GridToLatLon("JN45ol")!.Value;
            Check(Math.Abs(sub.Lat - 45.479) < 0.01 && Math.Abs(sub.Lon - 9.208) < 0.01, "JN45ol centro");
            Check(Geo.GridToLatLon("ZZ99") == null && Geo.GridToLatLon("JN4") == null &&Geo.GridToLatLon("") == null, "locatori non validi");
            Eq(Geo.LatLonToGrid(45.479, 9.208), "JN45ol", "lat/lon → locatore");
            var fn31 = Geo.GridToLatLon("FN31")!.Value;
            var d = Geo.DistanceKm(jn45.Lat, jn45.Lon, fn31.Lat, fn31.Lon);
            Check(d > 6200 && d < 6600, $"distanza JN45-FN31 ({d:0} km)");
            var az = Geo.Bearing(jn45.Lat, jn45.Lon, fn31.Lat, fn31.Lon);
            Check(az > 290 && az < 310, $"azimut JN45-FN31 ({az:0}°)");
            Eq(Geo.BandFromMHz(14.074), "20m", "banda 20m"); Eq(Geo.BandFromMHz(7.074), "40m", "banda 40m");
            Eq(Geo.BandFromMHz(50.313), "6m", "banda 6m"); Eq(Geo.BandFromMHz(144.174), "2m", "banda 2m");
            Eq(Geo.BandFromMHz(13.0), "", "fuori banda");
            Eq(Geo.AdifMode("FT4"), ("MFSK", "FT4"), "modo FT4"); Eq(Geo.AdifMode("FT8"), ("FT8", ""), "modo FT8");
            Eq(Geo.WpxPrefix("IK1ABC"), "IK1", "WPX IK1"); Eq(Geo.WpxPrefix("9A2QRS"), "9A2", "WPX 9A2");
            Eq(Geo.WpxPrefix("K1ABC/P"), "K1", "WPX /P"); Eq(Geo.WpxPrefix("EA8/IK1ABC"), "EA8", "WPX EA8/");
        }

        Console.WriteLine("== Paesi DXCC (cty.csv) ==");
        var cty = Cty.Load(Path.Combine(resDir, "data", "cty.csv"));
        {
            Check(cty.EntityCount >= 330, $"numero entità ({cty.EntityCount})");
            void C(string call, int dxcc, string label) => Eq(cty.Lookup(call)?.Dxcc ?? -1, dxcc, $"{call} → {label}");
            C("IK1ABC", 248, "Italia"); C("K1ABC", 291, "USA"); C("W6XYZ", 291, "USA"); C("JA1QRS", 339, "Giappone");
            C("DL1PQR", 230, "Germania"); C("G4STU", 223, "Inghilterra"); C("VK2DEF", 150, "Australia");
            C("EA8/IK1ABC", 29, "Canarie"); C("IK1ABC/P", 248, "Italia /P"); C("IK1ABC/EA8", 29, "Canarie suffisso");
            C("IS0ABC", 225, "Sardegna"); C("KH6RST", 110, "Hawaii"); C("UA3HIJ", 54, "Russia europea");
            C("UA9ABC", 15, "Russia asiatica"); C("PY2JKL", 108, "Brasile"); C("ZS6GHI", 462, "Sudafrica");
            Check(cty.Lookup("IK1ABC/MM") == null, "/MM senza paese");
            Check(cty.Lookup("") == null, "nominativo vuoto");
            var it = cty.Lookup("IK1ABC")!;
            Check(it.Cq == 15 && it.Itu == 28 && it.Cont == "EU" && it.Lon > 5 && it.Lon < 20, "zone e coordinate Italia");
            Check(cty.Lookup("K1ABC")!.Lon < 0, "longitudine USA negativa (ovest)");
        }

        Console.WriteLine("== Protocollo UDP per gli altri programmi ==");
        {
            var t = new DateTime(2025, 3, 4, 12, 30, 15, DateTimeKind.Utc);
            var hb = WsjtxProtocol.Parse(WsjtxProtocol.BuildHeartbeat("WSJT-X"))!;
            Eq(hb.Type, 0u, "heartbeat tipo"); Eq(hb.Id, "WSJT-X", "heartbeat id"); Eq(hb.Version, "2.7.0", "heartbeat versione");
            var st = WsjtxProtocol.Parse(WsjtxProtocol.BuildStatus("JTDX", 7074000, "FT8", "IK1ABC", "JN45"))!;
            Eq(st.Type, 1u, "status tipo"); Eq(st.DialFreq, 7074000ul, "status frequenza"); Eq(st.DeCall, "IK1ABC", "status de call");
            Eq(st.DeGrid, "JN45", "status de grid"); Eq(st.Mode, "FT8", "status modo");
            var de = WsjtxProtocol.Parse(WsjtxProtocol.BuildDecode("WSJT-X", t, -12, 0.3, 1234, "~", "CQ DX K1ABC FN42"))!;
            Eq(de.Type, 2u, "decode tipo"); Eq(de.Snr, -12, "decode snr"); Eq(de.Df, 1234u, "decode df");
            Eq(de.Message, "CQ DX K1ABC FN42", "decode testo"); Check(de.IsNew, "decode nuovo");
            Eq(de.TimeMs, (uint)t.TimeOfDay.TotalMilliseconds, "decode ora");
            var lg = WsjtxProtocol.Parse(WsjtxProtocol.BuildQsoLogged("WSJT-X", t.AddMinutes(-1), t, "K1ABC", "FN42", 14075500, "FT8", "-10", "-08", "IK1ABC", "JN45"))!;
            Eq(lg.Type, 5u, "logged tipo"); Eq(lg.DxCall, "K1ABC", "logged call"); Eq(lg.TxFreq, 14075500ul, "logged freq");
            Eq(lg.TimeOn, t.AddMinutes(-1), "logged ora inizio"); Eq(lg.TimeOff, t, "logged ora fine");
            Eq(lg.ReportSent, "-10", "logged rapporto dato"); Eq(lg.MyGrid, "JN45", "logged my grid");
            var ad = WsjtxProtocol.Parse(WsjtxProtocol.BuildLoggedAdif("WSJT-X", "<call:5>K1ABC <eor>"))!;
            Eq(ad.AdifText, "<call:5>K1ABC <eor>", "logged ADIF");
            Check(WsjtxProtocol.Parse(new byte[] { 1, 2, 3 }) == null, "pacchetto troppo corto");
            Check(WsjtxProtocol.Parse(Encoding.ASCII.GetBytes("<call:5>K1ABC <eor>")) == null, "pacchetto non WSJT-X");
            // Status troncato (stile JTDX / versioni vecchie): deve restare leggibile
            var full = WsjtxProtocol.BuildStatus("JTDX", 7074000, "FT8", "IK1ABC", "JN45");
            var cut = WsjtxProtocol.Parse(full.AsSpan(0, full.Length - 30));
            Check(cut != null && cut.DialFreq == 7074000, "status troncato tollerato");

            Eq(WsjtxProtocol.ParseDecodeText("CQ K1ABC FN42"), ("K1ABC", "FN42", true), "testo CQ");
            Eq(WsjtxProtocol.ParseDecodeText("CQ DX JA1QRS PM95"), ("JA1QRS", "PM95", true), "testo CQ DX");
            Eq(WsjtxProtocol.ParseDecodeText("CQ POTA W6XYZ CM87"), ("W6XYZ", "CM87", true), "testo CQ POTA");
            foreach (var x in new[] { "CQ TEST K1ABC FN42", "CQ RU K1ABC FN42", "CQ WW K1ABC FN42", "TU; W9XYZ K1ABC R 579 MA", "W9XYZ K1ABC 559 0013", "W9XYZ K1ABC R FN42", "W9XYZ K1ABC R 2A EMA", "G4ABC PA9XYZ R 570123 IO91NP" }) Check(WsjtxProtocol.IsContestText(x), "contest: " + x);
            foreach (var x in new[] { "CQ K1ABC FN42", "CQ DX K1ABC FN42", "CQ POTA K1ABC FN42", "W9XYZ K1ABC FN42", "W9XYZ K1ABC R-05", "W9XYZ K1ABC RR73", "W9XYZ K1ABC RRR", "TNX QSO 73 GL" }) Check(!WsjtxProtocol.IsContestText(x), "non contest: " + x);
            Eq(WsjtxProtocol.ParseDecodeText("TU; W9XYZ K1ABC R 579 MA").Call, "K1ABC", "contest: chi trasmette");
            Eq(WsjtxProtocol.ParseDecodeText("IK1ABC K1ABC -12"), ("K1ABC", "", false), "testo rapporto");
            Eq(WsjtxProtocol.ParseDecodeText("IK1ABC K1ABC FN42"), ("K1ABC", "FN42", false), "testo risposta con locatore");
            Eq(WsjtxProtocol.ParseDecodeText("IK1ABC K1ABC RR73"), ("K1ABC", "", false), "RR73 non è un locatore");
            Eq(WsjtxProtocol.ParseDecodeText("IK1ABC <PJ4/K1ABC> R-05"), ("PJ4/K1ABC", "", false), "nominativo hash");
            Eq(WsjtxProtocol.ParseDecodeText("TNX BOB 73 GL"), ("", "", false), "testo libero");
        }

        Console.WriteLine("== Decodificatore FT8 / FT4 / FT2 ==");
        {
            var hs = new DxStation.Core.Digital.CallHashes();
            foreach (var msg in new[] { "CQ K1ABC FN42", "CQ DX JA1QRS PM95", "CQ 123 IK1ABC JN45", "IK1ABC K1ABC -12", "IK1ABC K1ABC R+05", "IK1ABC K1ABC RR73", "IK1ABC K1ABC 73", "IK1ABC/P K1ABC FN42", "IK1ABC K1ABC R FN42",
                "3DA0XYZ 3XA1BC -01", "CQ 4U1A JN88", "CQ PJ4/K1ABC", "TNX BOB 73 GL", "<PJ4/K1ABC> IK1ABC -05" })
                Eq(DxStation.Core.Digital.Message77.Unpack(DxStation.Core.Digital.Message77.Pack(msg), hs), msg, "messaggio: " + msg);
            foreach (var m in DxStation.Core.Digital.FtxMode.All)
            {
                double weak = m.Name == "FT8" ? -18 : m.Name == "FT4" ? -14.5 : -11.5;
                var want = new (string, double, double, double)[] { ("CQ IK1ABC JN45", 600, 0.1, weak), ("K1ABC JA1QRS -15", 1100, -0.1, weak + 3), ("CQ DL1PQR JO62", 1600.4, 0.2, 0), ("G4STU VK2DEF RR73", 1600.4 + m.Bandwidth * 0.4, 0, 6), ("CQ ZS6GHI KG33", 2700, 0, 12) };
                var got = new DxStation.Core.Digital.FtxDecoder(m).Decode(FtxTools.Synth(m, want, new Random(4)));
                Check(want.All(w => got.Any(d => d.Message == w.Item1 && Math.Abs(d.Freq - w.Item2) < 4 && Math.Abs(d.Dt - w.Item3) < 0.06)), $"{m.Name}: 5 stazioni insieme, deboli e sovrapposte");
                Eq(got.Count, want.Length, $"{m.Name}: nessuna decodifica in piu'");
                var one = got.FirstOrDefault(d => d.Message == want[0].Item1); Check(one != null && Math.Abs(one.Snr - weak) <= 1.6, $"{m.Name}: rapporto segnale/rumore ({one?.Snr} contro {weak})");
                var r = new Random(8); Eq(Enumerable.Range(0, 4).Sum(_ => new DxStation.Core.Digital.FtxDecoder(m).Decode(FtxTools.Synth(m, [], r)).Count), 0, $"{m.Name}: solo rumore, nessuna falsa decodifica");
            }
            var rs = new DxStation.Core.Digital.Resampler(44100); int made = 0; double pk = 0;
            for (int i = 0; i < 50; i++) { var o = rs.Run(Enumerable.Range(i * 1000, 1000).Select(k => (float)Math.Sin(2 * Math.PI * 1500 * k / 44100.0)).ToArray()); made += o.Length; if (i > 5) pk = Math.Max(pk, o.Max()); }
            Check(Math.Abs(made - 50000 * 12000 / 44100) < 60 && Math.Abs(pk - 1) < 0.02, $"conversione da 44,1 a 12 kHz ({made} campioni, picco {pk:0.000})");
        }

        Console.WriteLine("== DX cluster ==");
        {
            var s = ClusterClient.ParseSpot("DX de IK4XYZ:     14074.0  JA1QRS       FT8 -12dB from PM95             1234Z JN54");
            Check(s != null && s.Call == "JA1QRS" && s.Spotter == "IK4XYZ" && s.FreqKHz == 14074.0 && s.Time == "1234", "spot standard");
            Check(ClusterClient.ParseSpot("Hello IK1ABC, this is a cluster") == null, "riga non spot");
        }

        Console.WriteLine("== Database ==");
        var tmp = Path.Combine(Path.GetTempPath(), "dxstation_test_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmp);
        try
        {
            using (var db = new Db(Path.Combine(tmp, "t.db")))
            {
                var q = new Dictionary<string, string>
                {
                    ["call"] = "k1abc", ["qso_date"] = "20250304", ["time_on"] = "123000", ["band"] = "20M", ["mode"] = "FT8",
                    ["dxcc"] = "291", ["country"] = "United States", ["gridsquare"] = "fn42", ["cqz"] = "5", ["app_test_field"] = "x",
                };
                long id = db.Save(q);
                var back = db.Get(id)!;
                Eq(back["call"], "K1ABC", "call in maiuscolo"); Eq(back["band"], "20m", "banda in minuscolo");
                Eq(back["gridsquare"], "FN42", "locatore normalizzato"); Eq(back["app_test_field"], "x", "campo extra conservato");
                Check(db.FindDuplicate(new Dictionary<string, string> { ["call"] = "K1ABC", ["qso_date"] = "20250304", ["time_on"] = "123100", ["band"] = "20m", ["mode"] = "FT8" }) == id, "duplicato entro 3 minuti");
                Check(db.FindDuplicate(new Dictionary<string, string> { ["call"] = "K1ABC", ["qso_date"] = "20250304", ["time_on"] = "133100", ["band"] = "20m", ["mode"] = "FT8" }) == null, "non duplicato un'ora dopo");
                Check(db.FindDuplicate(new Dictionary<string, string> { ["call"] = "K1ABC", ["qso_date"] = "20250304", ["time_on"] = "123100", ["band"] = "40m", ["mode"] = "FT8" }) == null, "non duplicato su altra banda");
                db.Save(new Dictionary<string, string> { ["call"] = "JA1QRS", ["qso_date"] = "20250305", ["time_on"] = "0800", ["band"] = "15m", ["mode"] = "MFSK", ["submode"] = "FT4", ["dxcc"] = "339", ["lotw_qsl_rcvd"] = "Y", ["cqz"] = "25" });
                var w = db.Worked("K1ABC", "20m", "FT8", "291", "FN42");
                Check(w.Call && w.CallBandMode && w.Dxcc && w.DxccBand && w.Grid, "già collegato");
                var w2 = db.Worked("W1AW", "40m", "FT8", "291", "FN31");
                Check(!w2.Call && w2.Dxcc && !w2.DxccBand && !w2.Grid, "paese collegato ma banda nuova");
                Check(!db.Worked("DL1AA", "20m", "SSB", "230", "").Dxcc, "paese nuovo");
                Eq(db.List(new Db.Filter(Mode: "FT4"), 10, 0).Total, 1L, "filtro per modo FT4 (submode)");
                Eq(db.List(new Db.Filter(Search: "k1a"), 10, 0).Total, 1L, "ricerca");
                Eq(db.List(new Db.Filter(Confirmed: "Y"), 10, 0).Total, 1L, "filtro confermati");
                Eq(db.List(new Db.Filter(), 10, 0).Rows[0]["call"], "JA1QRS", "ordinamento dal più recente");
                var imp = db.Import(Adif.Parse("<eoh><call:5>K1ABC<qso_date:8>20250304<time_on:6>123010<band:3>20m<mode:3>FT8<eor><call:4>W1AW<qso_date:8>20240101<time_on:4>0000<band:3>40m<mode:2>CW<eor>").Records);
                Eq((imp.Added, imp.Dupes), (1, 1), "import: 1 nuovo, 1 duplicato");
                // tutti i campi: conservati, completati e ritrovati
                const string L4 = "<eoh><call:5>K1ABC<qso_date:8>20250304<time_on:6>123010<band:3>20m<mode:3>FT8<name:4>Altr<email:7>a@b.com<lotw_qsl_rcvd:1>Y<lotw_qslrdate:8>20250401<cnty:10>IL,McHenry // McHenry <app_l4ong_qso_award_references:40>[{\"AC\":\"WAIP\",\"R\":\"MN\",\"S\":\"CONFIRMED\"}]<sfi:3>134<eor>";
                var before = db.Get(id)!; var up = db.Import(Adif.Parse(L4).Records); var after = db.Get(id)!;
                Eq((up.Added, up.Dupes, up.Updated), (0, 1, 1), "reimportazione: QSO presente completato"); Eq(after["lotw_qsl_rcvd"], "Y", "conferma nuova aggiunta"); Eq(after["cnty"], "IL,McHenry", "campo senza colonna conservato");
                Check(before.Where(k => k.Key != "lotw_qsl_rcvd").All(k => after[k.Key] == k.Value), "i dati già presenti non cambiano"); Eq(db.Import(Adif.Parse(L4).Records).Updated, 0, "seconda volta niente da completare");
                Eq(db.List(new Db.Filter(Search: "a@b.com"), 10, 0).Total, 1L, "ricerca in un campo aggiuntivo"); Check(Adif.Record(after).Contains("<SFI:3>134"), "esportazione con i campi aggiuntivi");
                var a2 = JsonNode.Parse(System.Text.Json.JsonSerializer.Serialize(db.Awards(), Backend.Json))!; Eq(a2["refs"]!["WAIP"]!["MN"]!.ToString(), "C", "riferimenti ai diplomi di Log4OM");
                Eq(Geo.AdifLoc(45.2979, true) + Geo.AdifLoc(-10.7791, false), "N045 17.874W010 46.746", "coordinate ADIF"); Check(Geo.ParseLoc("N000 00.000", "E000 00.000") == null && Math.Abs(Geo.ParseLoc("S045 30.000", "W010 45.000")!.Value.Lat + 45.5) < 1e-6, "lettura delle coordinate");
                var kp = """[{"time_tag":"2026-12-20T19:01:00","kp_index":0,"estimated_kp":0.33,"kp":"0P"},{"time_tag":"2026-12-20T19:02:00","kp_index":5,"estimated_kp":4.67,"kp":"5M"}]"""; var at = new DateTime(2026, 12, 20, 19, 5, 0, DateTimeKind.Utc);
                Eq(Online.ParseKp(kp, at), new Online.KpData(4.67, "19:02"), "Kp attuale"); Check(Online.ParseKp(kp, at.AddHours(4)) == null && Online.ParseKp("[]", at) == null, "Kp vecchio o mancante non mostrato");
                var hq = Online.ParseHamQsl("""
                    <?xml version="1.0" encoding="UTF-8" ?>
                    <solar><solardata><source url="http://www.hamqsl.com/solar.html">N0NBH</source><updated> 28 Dec 2026 1101 GMT</updated>
                    <solarflux>103</solarflux><aindex> 5</aindex><kindex> 2</kindex><kindexnt>No Report</kindexnt><xray>B3.7</xray><sunspots>61</sunspots><magneticfield>  6.2</magneticfield>
                    <calculatedconditions><band name="80m-40m" time="day">Good</band><band name="12m-10m" time="day">Poor</band><band name="80m-40m" time="night">Fair</band><band name="12m-10m" time="night">Poor</band></calculatedconditions>
                    <calculatedvhfconditions><phenomenon name="E-Skip" location="europe_6m">Band Closed</phenomenon></calculatedvhfconditions><geomagfield>INACTIVE</geomagfield><muf>NoRpt</muf></solardata></solar>
                    """)!;
                Check(hq.Updated == new DateTime(2026, 12, 28, 11, 1, 0, DateTimeKind.Utc) && hq.Values["solarflux"] == "103" && hq.Values["magneticfield"] == "6.2" && hq.Values["geomagfield"] == "INACTIVE", "hamqsl.com: data e valori solari");
                Check(hq.Bands.Count == 2 && hq.Bands[0] == ("80m-40m", "Good", "Fair") && hq.Bands[1] == ("12m-10m", "Poor", "Poor") && hq.Vhf.Single() == ("E-Skip", "europe_6m", "Band Closed"), "hamqsl.com: bande di giorno e di notte, VHF");
                Eq(Online.KpFromHamQsl(hq, hq.Updated.AddHours(2)), new Online.KpData(2, "11:01", "hamqsl.com (N0NBH)"), "Kp in alto da hamqsl.com");
                Check(Online.KpFromHamQsl(hq, hq.Updated.AddHours(7)) == null && Online.ParseHamQsl("<html>errore</html>") == null && Online.ParseHamQsl("non xml") == null, "hamqsl.com: dato vecchio o file sbagliato, si usa il NOAA");
                var t0 = new DateTime(2026, 12, 28, 10, 0, 0, DateTimeKind.Utc);
                Check(Backend.AutoSyncDue(null, t0, 60) && !Backend.AutoSyncDue(t0, t0.AddMinutes(55), 60) && Backend.AutoSyncDue(t0, t0.AddMinutes(59.5), 60), "sincronizzazione automatica: primo giro subito, poi all'intervallo scelto");
                Eq(Online.ParseWwv("Solar flux 84 and estimated planetary A-index 5.\nThe estimated planetary K-index at 1500 UTC on 20 December was 0.67.\n"), new Online.SolarData("84", "5", "1"), "bollettino solare");
                Eq(Backend.CardFields(new Dictionary<string, string> { ["address"] = "Via X 1", ["zip"] = "1", ["qth"] = "Y", ["state"] = "IL", ["county"] = "Will", ["qslmgr"] = "LOTW" }).Count, 5, "scheda QRZ in campi ADIF");
                Eq(db.Count(), 3L, "conteggio");
                var stats = JsonNode.Parse(System.Text.Json.JsonSerializer.Serialize(db.Stats(), Backend.Json))!;
                Eq((int)stats["total"]!, 3, "statistiche totale"); Eq((int)stats["dxccWorked"]!, 2, "statistiche DXCC collegati");
                Eq((int)stats["dxccConfirmed"]!, 2, "statistiche DXCC confermati");
                var st2 = JsonNode.Parse(System.Text.Json.JsonSerializer.Serialize(db.Stats("JN55"), Backend.Json))!;
                var ls = Backend.ParseLivestreams("""[["9N1CA","369","2026-12-26 12:57","https:\/\/clublog.org\/livestream\/9N1CA"],["x"],[]]""");
                Check(ls.Count == 1 && System.Text.Json.JsonSerializer.Serialize(ls[0]).Contains("\"qsos\":369") && Backend.LivestreamFrameOk("https://clublog.org/livestream/VK9XY") && !Backend.LivestreamFrameOk("https://clublog.org/logsearch/VK9XY") && !Backend.LivestreamFrameOk("https://evil.example/https://clublog.org/livestream/"), "livestream: elenco di Club Log e sole pagine livestream nella cornice");
                Check(st2["conf"]!["lotw"] != null && (int)st2["calls"]! >= 1 && st2["dxccByBand"]!.AsArray().Count >= 1 && st2["farthest"] is JsonArray, "dashboard: conferme, DXCC per banda e DX più lontani");
                var aw = JsonNode.Parse(System.Text.Json.JsonSerializer.Serialize(db.Awards(), Backend.Json))!;
                Eq(aw["dxcc"]!.AsArray().Count, 2, "diplomi: entità"); Eq(aw["waz"]!["25"]!.ToString(), "C", "WAZ zona 25 confermata");
                db.Enqueue(id, "qrz"); db.Enqueue(id, "qrz"); Eq(db.Queue().Count, 1, "coda senza doppioni");
                db.Dequeue(id, "qrz"); Eq(db.Queue().Count, 0, "coda svuotata");
                db.Delete([id]); Eq(db.Count(), 2L, "cancellazione");
            }

            Console.WriteLine("== Motore completo ==");
            int port = 20000 + Random.Shared.Next(2000);
            using (var be = new Backend(Path.Combine(tmp, "data"), resDir))
            {
                var events = new List<(string Name, string Json)>();
                be.Event += (n, d) => { lock (events) events.Add((n, System.Text.Json.JsonSerializer.Serialize(d, Backend.Json))); };
                await be.Handle("settings.save", JsonNode.Parse("""{"settings":{"callsign":"IK1TEST","grid":"JN45","udp":{"enabled":true,"port":PORT,"adifEnabled":true},"digital":{"autoStart":true}},"secrets":{"qrz.apiKey":"chiave-di-prova"}}""".Replace("PORT", port.ToString())));
                var init = JsonNode.Parse(System.Text.Json.JsonSerializer.Serialize(await be.Handle("init", null), Backend.Json))!;
                Eq(init["settings"]!["callsign"]!.ToString(), "IK1TEST", "impostazioni salvate");
                Check((bool)init["secrets"]!["qrz.apiKey"]! && !(bool)init["secrets"]!["lotw.password"]!, "segreti: solo presenza, mai il valore");
                Check(!init.ToJsonString().Contains("chiave-di-prova"), "il segreto non esce verso l'interfaccia");
                static string ReadShared(string f)
                {
                    if (!File.Exists(f)) return "";
                    using var fs = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    using var sr = new StreamReader(fs, Encoding.Latin1);
                    return sr.ReadToEnd();
                }
                var dbFile = Path.Combine(tmp, "data", "dxstation.db");
                Check(!(ReadShared(dbFile) + ReadShared(dbFile + "-wal")).Contains("chiave-di-prova"), "il segreto non è in chiaro nel database");
                Check((ReadShared(dbFile) + ReadShared(dbFile + "-wal")).Contains("secret:qrz.apiKey"), "il segreto cifrato è stato salvato");
                // le vecchie impostazioni di ascolto non hanno più effetto: la porta resta libera
                using (var free = new UdpClient(AddressFamily.InterNetwork) { ExclusiveAddressUse = true }) { free.Client.Bind(new IPEndPoint(IPAddress.Any, port)); Check(init["udp"] == null, "nessun ascolto UDP: la porta resta libera"); }
                foreach (var old in new[] { "udp.status", "digital.status", "digital.start", "digital.call" }) { string m = ""; try { await be.Handle(old, JsonNode.Parse("{}")); } catch (Exception ex) { m = ex.Message; } Check(m.StartsWith("Comando sconosciuto"), "comando tolto: " + old); }
                var t = DateTime.UtcNow;
                async Task Add(string j) => await be.Handle("qso.save", JsonNode.Parse("{\"qso\":" + j + "}"));
                await Add($"{{\"call\":\"ja1qrs\",\"gridsquare\":\"PM95\",\"mode\":\"FT8\",\"freq\":\"14.075200\",\"rst_sent\":\"-09\",\"rst_rcvd\":\"-14\",\"qso_date\":\"{t:yyyyMMdd}\",\"time_on\":\"{t:HHmmss}\"}}");
                await Add($"{{\"call\":\"VK2DEF\",\"gridsquare\":\"QF56\",\"mode\":\"MFSK\",\"submode\":\"FT4\",\"freq\":\"7.048000\",\"qso_date\":\"{t:yyyyMMdd}\",\"time_on\":\"{t:HHmmss}\"}}");

                var list = JsonNode.Parse(System.Text.Json.JsonSerializer.Serialize(await be.Handle("qso.list", JsonNode.Parse("{}")), Backend.Json))!;
                Eq((int)list["total"]!, 2, "2 QSO registrati");
                var ja = list["rows"]!.AsArray().First(r => r!["call"]!.ToString() == "JA1QRS")!;
                Eq(ja["country"]!.ToString(), "Japan", "paese aggiunto automaticamente"); Eq(ja["dxcc"]!.ToString(), "339", "DXCC aggiunto");
                Eq(ja["band"]!.ToString(), "20m", "banda dalla frequenza"); Eq(ja["cqz"]!.ToString(), "25", "zona CQ");
                Eq(ja["station_callsign"]!.ToString(), "IK1TEST", "nominativo di stazione");
                var vk = list["rows"]!.AsArray().First(r => r!["call"]!.ToString() == "VK2DEF")!;
                Eq(vk["mode"]!.ToString() + "/" + vk["submode"]!.ToString(), "MFSK/FT4", "FT4 salvato come MFSK/FT4");
                Eq(vk["band"]!.ToString(), "40m", "banda 40m dalla frequenza");
                lock (events)
                {
                    Eq(events.Count(e => e.Name == "qso.added"), 2, "eventi qso.added");
                }

                // ricevitore interno: audio finto in tempo reale -> decodifiche -> stesse schermate degli altri programmi
                {
                    be.AudioSource = (_, _) => new FakeSource(() => DxStation.Core.Digital.FtxMode.Ft2, 1.4); // fuori dagli intervalli, come puo' fare FT2
                    await be.Handle("rx.set", JsonNode.Parse("""{"mode":"FT2","dial":14.084}"""));
                    await be.Handle("rx.start", null); await Task.Delay(9500);
                    var rst = JsonNode.Parse(System.Text.Json.JsonSerializer.Serialize(await be.Handle("rx.status", null), Backend.Json))!;
                    await be.Handle("rx.stop", null);
                    List<string> dj; lock (events) dj = events.Where(e => e.Name == "decode").Select(e => JsonNode.Parse(e.Json)!).Select(j => j["message"] + "|" + j["band"] + "|" + j["mode"] + "|" + j["country"]).ToList();
                    Check((bool)rst["running"]! && (bool)rst["audio"]! && dj.Distinct().Count() >= 5 && dj.Contains("CQ DL2DEF JO62|20m|FT2|Fed. Rep. of Germany"), $"ricevitore FT2 dal vivo, anche fuori dagli intervalli ({dj.Distinct().Count()} stazioni)");
                    Eq(dj.Count, dj.Distinct().Count(), "ricevitore: nessun messaggio ripetuto dalle finestre sovrapposte");
                    lock (events) Check(events.Count(e => e.Name == "rx.line") > 30, "righe del waterfall");
                    lock (events) { var dec = events.FirstOrDefault(e => e.Name == "decode" && e.Json.Contains("DL2DEF")).Json ?? ""; Check(dec.Contains("\"newDxcc\":true") && dec.Contains("\"band\":\"20m\"") && dec.Contains("\"cq\":true"), "evento decodifica con paese nuovo"); Check(events.Any(e => e.Name == "own" && e.Json.Contains("\"alive\":true") && e.Json.Contains("14.084")), "stato del ricevitore"); }
                    string gone = ""; try { await be.Handle("tx.call", JsonNode.Parse("""{"call":"ZZ1ZZZ"}""")); } catch (Exception ex) { gone = ex.Message; }
                    Check(gone.Contains("5 minuti"), "chiamata rifiutata se non si sente");
                    string err = ""; try { await be.Handle("tx.call", JsonNode.Parse("""{"call":"DL2DEF"}""")); } catch (Exception ex) { err = ex.Message; }
                    Check(err.Contains("Configura prima la trasmissione"), "senza configurazione non promette di trasmettere");
                }

                // inserimento manuale + controllo duplicato
                var man = """{"qso":{"call":"dl1pqr","qso_date":"20250601","time_on":"1015","band":"40m","mode":"SSB","rst_sent":"59","rst_rcvd":"57","freq":"7.150"}}""";
                var r1 = JsonNode.Parse(System.Text.Json.JsonSerializer.Serialize(await be.Handle("qso.save", JsonNode.Parse(man)), Backend.Json))!;
                Check(!(bool)r1["duplicate"]!, "inserimento manuale");
                var r2 = JsonNode.Parse(System.Text.Json.JsonSerializer.Serialize(await be.Handle("qso.save", JsonNode.Parse(man)), Backend.Json))!;
                Check((bool)r2["duplicate"]!, "duplicato manuale segnalato");
                var chk = JsonNode.Parse(System.Text.Json.JsonSerializer.Serialize(await be.Handle("qso.check", JsonNode.Parse("""{"call":"DL1PQR","band":"40m","mode":"SSB"}""")), Backend.Json))!;
                Eq(chk["entity"]!["name"]!.ToString(), "Fed. Rep. of Germany", "controllo: paese");
                Check((bool)chk["worked"]!["callBandMode"]! && (double)chk["distanceKm"]! > 300 && (double)chk["distanceKm"]! < 1200, "controllo: già collegato e distanza");
                var exp = JsonNode.Parse(System.Text.Json.JsonSerializer.Serialize(await be.Handle("adif.export", JsonNode.Parse("{}")), Backend.Json))!["text"]!.ToString();
                Eq(Adif.Parse(exp).Records.Count, 3, "export ADIF rileggibile");
                var map = JsonNode.Parse(System.Text.Json.JsonSerializer.Serialize(await be.Handle("map.qsos", JsonNode.Parse("{}")), Backend.Json))!;
                Eq(map["qsos"]!.AsArray().Count, 3, "QSO sulla mappa"); Check(map["home"] != null, "posizione di casa");
                // Cabrillo, modifica multipla, entità per la mappa, profili
                async Task<JsonNode> J(string cmd, string args) => JsonNode.Parse(System.Text.Json.JsonSerializer.Serialize(await be.Handle(cmd, JsonNode.Parse(args)), Backend.Json))!;
                var cab = (await J("cabrillo.export", """{"contest":"CQ-WW-SSB"}"""))["text"]!.ToString();
                Check(cab.StartsWith("START-OF-LOG: 3.0") && cab.Contains("CONTEST: CQ-WW-SSB") && cab.Contains("CALLSIGN: IK1TEST") && cab.TrimEnd().EndsWith("END-OF-LOG:"), "Cabrillo: intestazione e chiusura");
                Check(System.Text.RegularExpressions.Regex.IsMatch(cab, @"QSO:\s+7150 PH 2025-06-01 1015 IK1TEST\s+59 15\s+DL1PQR\s+57 14"), "Cabrillo: riga QSO in fonia con zone CQ");
                Check(System.Text.RegularExpressions.Regex.IsMatch(cab, @"QSO:\s+14075 DG \d{4}-\d\d-\d\d \d{4} IK1TEST\s+-09 15\s+JA1QRS\s+-14 25"), "Cabrillo: riga QSO digitale");
                Eq(Backend.CabrilloMode("CW") + Backend.CabrilloMode("RTTY") + Backend.CabrilloMode("FM") + Backend.CabrilloMode("FT8"), "CWRYFMDG", "Cabrillo: sigle dei modi");
                var allIds = string.Join(",", list["rows"]!.AsArray().Select(r => r!["id"]!.ToString()));
                var bulk = await J("qso.bulkUpdate", $"{{\"ids\":[{allIds}],\"fields\":{{\"tx_pwr\":\"5\",\"comment\":\"QRP\"}}}}");
                Eq((int)bulk["updated"]!, 2, "modifica multipla: 2 QSO aggiornati");
                var after = await J("qso.list", "{}");
                Eq(after["rows"]!.AsArray().Count(r => r!["tx_pwr"]?.ToString() == "5" && r!["comment"]?.ToString() == "QRP"), 2, "modifica multipla: campi scritti");
                Eq(after["rows"]!.AsArray().First(r => r!["call"]!.ToString() == "JA1QRS")!["gridsquare"]!.ToString(), "PM95", "modifica multipla: gli altri campi restano");
                bool refused = false;
                try { await J("qso.bulkUpdate", $"{{\"ids\":[{allIds}],\"fields\":{{\"call\":\"X1X\"}}}}"); } catch { refused = true; }
                Check(refused, "modifica multipla: il nominativo non si cambia in blocco");
                var ents = (await J("map.entities", "{}")).AsArray();
                Check(ents.Count >= 330 && ents.First(e => e!["dxcc"]!.ToString() == "339")!["status"]!.ToString() == "W" && ents.First(e => e!["dxcc"]!.ToString() == "1")!["status"]!.ToString() == "", "entità DXCC per la mappa con stato");
                Eq((await J("map.entities", """{"band":"80m"}""")).AsArray().Count(e => e!["status"]!.ToString() != ""), 0, "entità DXCC filtrate per banda");
                var prof = await J("settings.save", """{"settings":{"profile":"Portatile","antenna":"Dipolo","profiles":[{"name":"Casa","callsign":"IK1TEST","grid":"JN45"},{"name":"Portatile","callsign":"IK1TEST/P","grid":"JN35"}]}}""");
                Eq(prof["settings"]!["profiles"]!.AsArray().Count, 2, "profili di stazione salvati");
                await J("settings.save", """{"settings":{"profiles":[{"name":"Casa","callsign":"IK1TEST","grid":"JN45"}]}}""");
                Eq((await J("init", "{}"))["settings"]!["profiles"]!.AsArray().Count, 1, "profilo eliminato");
                await J("qso.save", """{"qso":{"call":"F5VWX","qso_date":"20250602","time_on":"0900","band":"20m","mode":"CW"}}""");
                var f5 = (await J("qso.list", """{"search":"F5VWX"}"""))["rows"]![0]!;
                Eq(f5["my_antenna"]?.ToString(), "Dipolo", "antenna del profilo salvata nel QSO");
                Eq(RigClient.OmniRigMode(0x02000000) + RigClient.OmniRigMode(0x00800000) + RigClient.OmniRigMode(0x40000000), "USBCWFM", "OmniRig: decodifica del modo");

                // PSK Reporter: lettura della risposta e punti per la mappa
                var pskXml = """
                    <?xml version="1.0"?>
                    <receptionReports currentSeconds="1794433600">
                      <lastSequenceNumber value="74741742055"/>
                      <maxFlowStartSeconds value="1794433504"/>
                      <receptionReport receiverCallsign="K1ABC" receiverLocator="FN42hn" senderCallsign="IK1TEST" senderLocator="JN45" frequency="14075123" flowStartSeconds="1794433000" mode="FT8" isSenderCallsign="1" receiverDXCC="United States" receiverDXCCCode="K" sNR="-12" />
                      <receptionReport receiverCallsign="K1ABC" receiverLocator="FN42hn" senderCallsign="IK1TEST" frequency="14075123" flowStartSeconds="1794433300" mode="FT8" sNR="-9" />
                      <receptionReport receiverCallsign="k1abc" receiverLocator="FN42hn" senderCallsign="IK1TEST" frequency="7075500" flowStartSeconds="1794433100" mode="FT8" sNR="3" />
                      <receptionReport receiverCallsign="VK2DEF" receiverLocator="QF56od12" senderCallsign="IK1TEST" frequency="14075123" flowStartSeconds="1794433200" mode="FT8" />
                      <receptionReport receiverCallsign="ZZ9ZZZ" receiverLocator="" senderCallsign="IK1TEST" frequency="14075123" flowStartSeconds="1794433200" mode="FT8" sNR="-20" />
                      <activeReceiver callsign="G4STU" locator="IO91" />
                    </receptionReports>
                    """.Trim();
                var parsed = Online.ParsePskReporter(pskXml);
                Eq(parsed.Count, 5, "PSK Reporter: rapporti letti");
                Check(parsed[0].Call == "K1ABC" && parsed[0].Snr == -12 && Math.Abs(parsed[0].FreqMHz - 14.075123) < 1e-9 && parsed[0].Country == "United States" && parsed[3].Snr == null, "PSK Reporter: campi del rapporto");
                Eq(Online.ParsePskReporter("<?xml version=\"1.0\"?><receptionReports><lastSequenceNumber value=\"1\"/></receptionReports>").Count, 0, "PSK Reporter: nessun rapporto");
                var pts = JsonNode.Parse(System.Text.Json.JsonSerializer.Serialize(be.PskPoints(parsed), Backend.Json))!.AsArray();
                Eq(pts.Count, 4, "PSK Reporter: un punto per stazione e banda");
                Check((bool)pts.First(p => p!["call"]!.ToString() == "ZZ9ZZZ")!["approx"]! && !(bool)pts.First(p => p!["call"]!.ToString() == "VK2DEF")!["approx"]!, "PSK Reporter: senza locatore si usa il centro del paese");
                var k20 = pts.First(p => p!["call"]!.ToString() == "K1ABC" && p!["band"]!.ToString() == "20m")!;
                Check((int)k20["snr"]! == -9 && (double)k20["km"]! > 6000 && (double)k20["km"]! < 6800 && (double)k20["lon"]! < -70, "PSK Reporter: rapporto più recente, distanza e posizione");
                var vkPsk = pts.First(p => p!["call"]!.ToString() == "VK2DEF")!;
                Check((double)vkPsk["km"]! > 15000 && vkPsk["country"]!.ToString() == "Australia" && vkPsk["snr"] == null, "PSK Reporter: paese dal prefisso e locatore lungo");

                // Lookup: lettura della scheda QRZ.com
                var qrzCard = Online.ParseQrz(System.Xml.Linq.XDocument.Parse("""
                    <QRZDatabase version="1.34" xmlns="http://xmldata.qrz.com"><Callsign><call>K1ABC</call><fname>John A</fname><name>Smith</name>
                    <addr1>12 Main St</addr1><addr2>Boston</addr2><state>MA</state><zip>02101</zip><country>United States</country><grid>FN42hn</grid>
                    <cqzone>5</cqzone><ituzone>8</ituzone><email>john@example.com</email><image>https://cdn.example/k1abc.jpg</image><class>E</class>
                    <lotw>1</lotw><eqsl>0</eqsl><mqsl>1</mqsl><qslmgr>via bureau</qslmgr><born>1960</born></Callsign><Session><Key>abc</Key></Session></QRZDatabase>
                    """.Trim()))!;
                Check(qrzCard["name"] == "John A Smith" && qrzCard["qth"] == "Boston" && qrzCard["gridsquare"] == "FN42hn" && qrzCard["address"] == "12 Main St" && qrzCard["zip"] == "02101", "QRZ: nome, QTH, indirizzo");
                Check(qrzCard["lotw"] == "1" && qrzCard["eqsl"] == "0" && qrzCard["image"].StartsWith("https://") && qrzCard["email"] == "john@example.com" && qrzCard["class"] == "E" && qrzCard["source"] == "QRZ.com", "QRZ: QSL, foto, email, classe");
                Check(Online.ParseQrz(System.Xml.Linq.XDocument.Parse("<QRZDatabase xmlns=\"http://xmldata.qrz.com\"><Session><Error>Not found: X1X</Error></Session></QRZDatabase>")) == null, "QRZ: nominativo non trovato");
            }
        }
        finally { try { Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); Directory.Delete(tmp, true); } catch { } }

        Console.WriteLine();
        // prove con la radio simulata, in parallelo con le altre: finiscono prima delle prove in tempo reale
        var radio = new[] { Task.Run(StationTests.Panel), Task.Run(() => StationTests.Mox(resDir)), Task.Run(() => CwTests.Station(resDir)), Task.Run(() => LevelTests.Run(resDir)) };
        await DxStation.Tools.DxTests.Run(resDir);
        foreach (var l in radio) try { await l; } catch (Exception ex) { Check(false, "prova della trasmissione: " + ex); }
        // a PC libero e una alla volta: misurano decimi di secondo con l'orologio vero
        if (!Quiet) await RunLive(resDir);
        ContestTests2.Run(resDir); ExtrasTests.Wav(); ExtrasTests.Run(resDir);
        SyncTests.Run(resDir); // da sola: per qualche secondo i servizi online rispondono finti a tutto il programma
        // dopo le prove che misurano i tempi: la decodifica CW occupa il processore, il manipolatore misura i millisecondi
        CwTests.Decoder(); LevelTests.Rule(); CwTests.Keyer();
        Console.WriteLine($"RISULTATO: {_pass} superati, {_fail} falliti");
        return _fail == 0 ? 0 : 1;
    }
}
