using System.Reflection;
using System.Text.Json.Nodes;
using DxStation.Core;
using DxStation.Core.Dx;

namespace DxStation.Tools;

[AttributeUsage(AttributeTargets.Method)] public sealed class FactAttribute : Attribute;
[AttributeUsage(AttributeTargets.Method)] public sealed class TheoryAttribute : Attribute;
[AttributeUsage(AttributeTargets.Method, AllowMultiple = true)] public sealed class InlineDataAttribute(params object?[] data) : Attribute { public object?[] Data => data; }

/// <summary>Controlli con i nomi usati nelle prove di DXAllert.</summary>
public static class Assert
{
    [ThreadStatic] public static string Name;
    public static void True(bool v) => global::Tests.Check(v, Name);
    public static void False(bool v) => True(!v);
    public static void Null(object? o) => True(o is null);
    public static void NotNull(object? o) => True(o is not null);
    public static void Equal<T>(T expected, T actual) => global::Tests.Eq(actual, expected, Name);
    public static void Equal<T>(IEnumerable<T> expected, IEnumerable<T> actual) => True(expected.SequenceEqual(actual));
    public static void Equal(byte[] expected, byte[] actual) => True(expected.SequenceEqual(actual));
    public static void Equal(string? expected, string? actual) => global::Tests.Eq(actual, expected, Name);
    public static void Contains<T>(IEnumerable<T> l, Predicate<T> p) => True(l.Any(x => p(x)));
    public static void Contains(string s, IEnumerable<string> l) => True(l.Contains(s));
    public static void Contains(string part, string s) => True(s.Contains(part));
    public static void DoesNotContain<T>(IEnumerable<T> l, Predicate<T> p) => True(!l.Any(x => p(x)));
    public static void All<T>(IEnumerable<T> l, Action<T> a) { foreach (var x in l) a(x); }
    public static void Empty<T>(IEnumerable<T> l) => True(!l.Any());
    public static T Single<T>(IEnumerable<T> l) { True(l.Count() == 1); return l.First(); }
    public static T Single<T>(IEnumerable<T> l, Predicate<T> p) => Single(l.Where(x => p(x)));
    public static void StartsWith(string a, string? b) => True(b?.StartsWith(a) == true);
    public static async Task ThrowsAsync<T>(Func<Task> f) where T : Exception { try { await f(); True(false); } catch (T) { True(true); } }
}

public static class DxTests
{
    static void Check(bool c, string n) => global::Tests.Check(c, n);
    static void Eq<T>(T a, T b, string n) => global::Tests.Eq(a, b, n);
    static JsonNode J(object? o) => JsonNode.Parse(System.Text.Json.JsonSerializer.Serialize(o, Backend.Json))!;
    static string Sample(string n) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Samples", n));

    public static async Task Run(string resDir)
    {
        Console.WriteLine("== Elenchi DXpedition, contest, aggiornamenti ==");
        foreach (var t in new[] { typeof(ParserTests), typeof(ContestTests), typeof(UpdateTests) })
            foreach (var m in t.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            {
                var cases = m.GetCustomAttribute<FactAttribute>() != null ? [[]] : m.GetCustomAttributes<InlineDataAttribute>().Select(a => a.Data).ToArray();
                foreach (var c in cases)
                    try { Assert.Name = $"{t.Name}.{m.Name}({string.Join(", ", c)})"; if (m.Invoke(Activator.CreateInstance(t), c) is Task k) await k; }
                    catch (Exception ex) { Check(false, $"{t.Name}.{m.Name}: {(ex.InnerException ?? ex).Message}"); }
            }

        var dir = Path.Combine(Path.GetTempPath(), "dxstation_dx_" + Guid.NewGuid().ToString("N"));
        var cty = Cty.Parse(File.ReadAllText(Path.Combine(resDir, "data", "cty.csv")));
        try
        {
            await Spots(Path.Combine(dir, "a"), resDir, cty); AwardRules(cty); AwardsInLog(Path.Combine(dir, "b"), resDir); await Hub(); MigrationTest(Path.Combine(dir, "c"), resDir); await Service(Path.Combine(dir, "d"), cty);
        }
        catch (Exception ex) { Check(false, "prove DX: " + ex); }
        finally { Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); try { Directory.Delete(dir, true); } catch { } }
    }

    static async Task Spots(string dir, string res, Cty cty)
    {
        Console.WriteLine("== Spot, On Air e avvisi ==");
        long last = 0; var l = DxSummit.Parse(Sample("dxsummit.json"), ref last); Eq(l.Count, 25, "DXSummit: spot letti"); Check(last > 0 && DxSummit.Parse(Sample("dxsummit.json"), ref last).Count == 0, "DXSummit: gli spot già visti si saltano");
        Eq(ClusterClient.ParseSpot("DX de DF2CK-#:   14074.0  3X4U         FT8 -12 dB                     1855Z")?.Spotter, "DF2CK", "spot da skimmer");
        Eq(DxpeditionService.Resolve(cty, "3Y0L", "Bouvet Island")?.Dxcc ?? 0, 24, "entità dal nome della fonte"); Eq(DxpeditionService.Resolve(cty, "T88XM", "boh")?.Dxcc ?? 0, 22, "entità dal nominativo");
        var now = DateTime.UtcNow; var en = new AlertEngine();
        Check(en.IsNew("3X4U", now) && !en.IsNew("3X4U/P", now.AddMinutes(9)) && !en.IsNew("3X4U", now.AddMinutes(23)) && en.IsNew("3X4U", now.AddMinutes(40)), "un solo avviso finché resta in aria");

        using var b = new Backend(dir, res); var alerts = new List<string>(); var spots = new List<JsonNode>();
        b.Event += (n, d) => { if (n == "alert") lock (alerts) alerts.Add(J(d)["title"]!.ToString()); if (n == "spot") lock (spots) spots.Add(J(d)); };
        async Task<JsonNode> Do(string c, object a) => J(await b.Handle(c, JsonNode.Parse(System.Text.Json.JsonSerializer.Serialize(a))));
        await Do("settings.save", new { settings = new { callsign = "IK1ABC", grid = "JN45" } });
        await Do("qso.save", new { qso = new { call = "3X1AA", qso_date = "20240101", time_on = "1200", band = "20m", mode = "CW" } });
        b.SetDx([new() { Callsign = "3X4U", EntityName = "Guinea", StartUtc = now.Date.AddDays(-2), EndUtc = now.Date.AddDays(3), QslVia = "LoTW", Sources = { "X" } },
                 new() { Callsign = "VP8XX", EntityName = "Falkland Islands", StartUtc = now.Date.AddDays(10), EndUtc = now.Date.AddDays(20), Sources = { "X" } }, new() { Callsign = "II1XMAS", EntityName = "Italy", StartUtc = now.Date, EndUtc = now.Date, IsSpecialEvent = true, Sources = { "X" } }]);
        await Do("test.spot", new { line = $"DX de IK4XYZ:     21025.0  3X4U         up 2                           {now:HHmm}Z" });
        await Do("test.spot", new { line = $"DX de IZ0AAA:     21025.0  3X4U         up 2                           {now:HHmm}Z" });
        await Do("test.spot", new { line = $"DX de IZ0AAA:     21030.0  VP8XX                                     {now:HHmm}Z" });
        Eq(alerts.Count, 1, "un avviso per la DXpedition attiva"); Eq(alerts.FirstOrDefault() ?? "", "3X4U ON AIR – 15m CW", "testo dell'avviso");
        var s = spots[0]; Check(s["dxp"]!.GetValue<bool>() && !s["newDxcc"]!.GetValue<bool>() && s["newBand"]!.GetValue<bool>() && s["log"]!.ToString() == "~ 20m CW" && s["qsl"]!.ToString() == "LoTW" && s["mode"]!.ToString() == "CW", "dati dello spot: " + s.ToJsonString());
        Eq((await Do("dx.spots", new { })).AsArray().Count, 2, "una riga per nominativo, banda e modo");
        var d = await Do("dx.list", new { }); var items = d["items"]!.AsArray(); Eq(items.Count, 2, "nominativi speciali nascosti"); Check(items.Any(x => x!["call"]!.ToString() == "3X4U" && x["onair"]!.GetValue<bool>() && x["spots"]!.AsArray().Count == 2), "attiva e in aria"); Check(items.Any(x => x!["status"]!.ToString() == "planned"), "pianificata");
        await Do("settings.save", new { settings = new { alert = new { modes = "FT8" } } }); await Do("dx.favorite", new { call = "VP8XX" });
        Check((await Do("dx.list", new { }))["items"]!.AsArray().Any(x => x!["call"]!.ToString() == "VP8XX" && x["fav"]!.GetValue<bool>()), "preferita");
        var got = b.ImportDxAllert("""{"Callsign":"IU0ZZ","ClusterNodes":["dxc.ve7cc.net:23","cluster.test:8000"],"Favorites":["3Y0K"],"AlertOnSpot":false,"AlertSoundKind":1,"Bands":["20m"],"Modes":["CW"],"UseWebSpotFallback":false}""");
        var st = (await Do("init", new { }))["settings"]!; Check(st["callsign"]!.ToString() == "IK1ABC" && st["cluster"]!["extra"]!.ToString() == "cluster.test:8000" && st["dx"]!["favorites"]!.ToString().Contains("3Y0K") && st["alert"]!["kind"]!.ToString() == "1" && st["alert"]!["on"]!.ToString() == "false" && got.Contains("avvisi"), "impostazioni riprese da DXAllert");
        var ct = await Do("contest.list", new { from = "20261101", to = "20271101" }); Check(ct["items"]!.AsArray().Count > 60, "contest dei dodici mesi");
        foreach (var w in new[] { AlertSounds.Morse(), AlertSounds.Chime() }) Check(w.Length > 5000 && w[0] == 'R' && BitConverter.ToInt32(w, 4) == w.Length - 8, "suono dell'avviso");
    }

    static Dictionary<string, string> Q(params (string, string)[] f) => f.ToDictionary(x => x.Item1, x => x.Item2);
    static void AwardRules(Cty cty)
    {
        Console.WriteLine("== Diplomi ==");
        void Has(string want, params (string, string)[] f) { var got = string.Join(" ", Awards.Computed(Q(f), cty).Select(x => x.Code + ":" + x.Ref)); foreach (var w in want.Split(' ')) Check(w[0] == '!' ? !(" " + got).Contains(" " + w[1..]) : (" " + got + " ").Contains(" " + w + " "), $"{w} in {got}"); }
        Has("DXCC:291 WAZ:4 WITUZ:8 WAC:NA WPX:W9 VUCC:EN52 WAS:IL USA-CA:IL-MCHENRY FFMA:EN52 !WAE: !WUST: !CCC:", ("call", "W9ABC"), ("dxcc", "291"), ("cont", "NA"), ("cqz", "4"), ("ituz", "8"), ("gridsquare", "EN52ab"), ("state", "IL"), ("cnty", "IL,McHenry"));
        Has("WUST:202 !WAS:", ("call", "KP4AA"), ("dxcc", "202"), ("cont", "NA")); Has("WAE:IT9 CDM:IT9* WAIP:PA IARUR1:248 DXCC:248", ("call", "IT9ABC"), ("dxcc", "248"), ("cont", "EU"), ("state", "PA"));
        Has("WAE:281 CDM:EA*", ("call", "EA4ABC"), ("dxcc", "281"), ("cont", "EU")); Has("CCC:VK3* !WAE:", ("call", "VK3AB"), ("dxcc", "150"), ("cont", "OC")); Has("CCC:G* WAE:223", ("call", "M0ABC"), ("dxcc", "223"), ("cont", "EU"));
        Has("ELK:OH2*", ("call", "OH2AB"), ("dxcc", "224")); Has("JCC:0801 WAJA:08", ("call", "JA0JWQ"), ("dxcc", "339"), ("cnty", "0801")); Has("WAJA:01", ("call", "JA8XYZ"), ("dxcc", "339")); Has("!WAJA:", ("call", "JA1XYZ"), ("dxcc", "339"), ("state", "48"));
        Has("IOTA:EU-005 POTA:GB-0001 POTA:GB-0002 SOTA:G/LD-001 IIA:SI-001", ("call", "G4ABC"), ("iota", "eu-005"), ("pota_ref", "GB-0001,GB-0002@GB-ENG"), ("sota_ref", "G/LD-001"), ("sig", "IIA"), ("sig_info", "SI-001"));
        Eq(ChinaProvinces.Of("BG7IDX", "", "318", []), ("GD", true), "provincia cinese dal nominativo"); Eq(ChinaProvinces.Of("BG7IDX", "yn", "318", []), ("YN", false), "provincia cinese da STATE"); Eq(ChinaProvinces.Of("BV2A", "", "386", []), ("TW", false), "Taiwan"); Check(ChinaProvinces.Of("BG0ZZZ", "", "318", []) == null, "provincia sconosciuta");
        var q = Q(("call", "IT9ABC"), ("dxcc", "248"), ("cont", "EU"), ("state", "PA"), (Awards.Field, """[{"AC":"WAIP","R":"CT","S":"VALIDATED","SUB":[]},{"AC":"IIA","R":"PA-001"}]"""));
        int n = Awards.Fill(q, cty); Check(n > 3 && q[Awards.Field].StartsWith("""[{"AC":"WAIP","R":"CT","S":"VALIDATED","SUB":[]},{"AC":"IIA","R":"PA-001"}""") && !q[Awards.Field].Contains("WAIP\",\"R\":\"PA"), "i riferimenti presenti non cambiano"); Eq(Awards.Fill(q, cty), 0, "una seconda volta non aggiunge nulla");
        var was = new Dictionary<string, string>(q); q["state"] = "ME"; q["dxcc"] = "248"; q["call"] = "IK0ABC"; Awards.DropStale(q, was, cty); Awards.Fill(q, cty); Check(q[Awards.Field].Contains("\"R\":\"IK0\"") && !q[Awards.Field].Contains("\"R\":\"IT9\"") && q[Awards.Field].Contains("PA-001"), "dopo una modifica si ricalcolano solo quelli superati");
    }

    static void AwardsInLog(string dir, string res)
    {
        using var b = new Backend(dir, res); JsonNode Do(string c, object a) => J(b.Handle(c, JsonNode.Parse(System.Text.Json.JsonSerializer.Serialize(a))).Result);
        const string adi = "<eoh><call:5>K1ABC<qso_date:8>20250304<time_on:6>123000<band:2>6m<mode:3>FT8<dxcc:3>291<cont:2>NA<state:2>MA<cnty:12>MA,Middlesex<gridsquare:4>FN42<lotw_qsl_rcvd:1>Y<lat:11>N042 30.000<lon:11>W071 15.000<eor>" +
            "<call:5>W1AAA<qso_date:8>20250305<time_on:6>123000<band:3>20m<mode:3>FT8<gridsquare:4>FN42<eor><call:6>JA7WLY<qso_date:8>20240305<time_on:6>123000<band:3>20m<mode:2>CW<dxcc:3>339<state:1>3<eor>";
        Do("adif.import", new { text = adi }); Do("qso.save", new { qso = new { call = "IK2XYZ", qso_date = "20250101", time_on = "1010", band = "40m", mode = "SSB", state = "MI", app_l4ong_qso_award_references = """[{"AC":"WCA","R":"I-00001"}]""" } });
        var l = Do("award.list", new { }).AsArray(); int W(string c, string k = "worked") => l.First(x => x!["code"]!.ToString() == c)![k]!.GetValue<int>();
        Check(W("DXCC") == 3 && W("DXCC", "confirmed") == 1 && W("FFMA") == 1 && W("VUCC") == 1 && W("USA-CA") == 1 && W("WAIP") == 1 && W("WAJA") == 1 && W("WCA") == 1 && W("WAS") == 1, "riepilogo dei diplomi");
        var r = Do("award.refs", new { code = "FFMA" }); Check(r["refs"]!.AsArray().Count == 1 && r["refs"]![0]!["by"]!.ToString() == "L" && r["refs"]![0]!["bands"]!.ToString() == "6m", "FFMA solo in 6 metri");
        Check(Do("award.map", new { set = "us" })["counties"]!.AsArray().Count == 1 && Do("award.map", new { set = "it" })["regions"]![0]!["id"]!.ToString() == "MI" && Do("award.map", new { set = "jp" })["regions"]![0]!["id"]!.ToString() == "03" && Do("award.map", new { set = "refs" })["awards"]!.AsArray().Count >= 6 && Do("award.map", new { set = "cn" })["regions"]!.AsArray().Count == 0, "dati delle mappe");
        var m = Do("award.marathon", new { year = "2025" }); Check(m["countries"]!.AsArray().Count == 2 && m["years"]!.AsArray().Count == 2, "CQ Marathon");
        Check(Do("qso.list", new { search = "IK2XYZ" })["rows"]![0]![Awards.Field]!.ToString().Contains("\"WAIP\",\"R\":\"MI\""), "diplomi nei QSO nuovi");
        Eq(b.CompleteLog().Changed, 0, "niente da completare in un log già completo");
        var done = new ManualResetEventSlim(); JsonNode? end = null; b.Event += (n, d) => { if (n == "log.refresh" && J(d)["running"]!.ToString() == "false") { end = J(d); done.Set(); } };
        Do("log.refresh", new { online = false, confirmations = false }); Check(done.Wait(10000) && end!["error"] == null && File.Exists(end["file"]!.ToString()), "aggiornamento del log con copia di sicurezza");
    }

    static async Task Hub()
    {
        Console.WriteLine("== Cluster con più nodi ==");
        Eq(ClusterHub.ParseNode("dxc.test:8000"), ("dxc.test", 8000), "nodo con porta"); Eq(ClusterHub.ParseNode("dxc.test"), ("dxc.test", 7300), "nodo senza porta"); Check(ClusterHub.ParseNode("a b c") == null && ClusterHub.ParseNode("x:99999") == null, "nodo non valido");
        var srv = Enumerable.Range(0, 2).Select(_ => { var s = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0); s.Start(); return s; }).ToList(); int logins = 0;
        async Task Serve(System.Net.Sockets.TcpListener s, bool drop)
        {
            while (true)
            {
                System.Net.Sockets.TcpClient c; try { c = await s.AcceptTcpClientAsync(); } catch { return; }
                _ = Task.Run(async () =>
                {
                    var st = c.GetStream(); await st.WriteAsync("login: "u8.ToArray()); var buf = new byte[100]; int n = await st.ReadAsync(buf); if (System.Text.Encoding.ASCII.GetString(buf, 0, n).StartsWith("IK1TST")) Interlocked.Increment(ref logins);
                    await st.WriteAsync("DX de IK4XYZ:     14025.0  3X4U         up                             1234Z\r\n"u8.ToArray()); if (drop) { drop = false; await Task.Delay(200); c.Close(); } else await Task.Delay(8000);
                });
            }
        }
        _ = Serve(srv[0], true); _ = Serve(srv[1], false); using var hub = new ClusterHub { FirstDelay = 1 }; int spots = 0; hub.SpotReceived += _ => Interlocked.Increment(ref spots);
        hub.Connect(srv.Select(s => ("127.0.0.1", ((System.Net.IPEndPoint)s.LocalEndpoint).Port)), "IK1TST");
        for (int i = 0; i < 80 && logins < 3; i++) await Task.Delay(100); await Task.Delay(300);
        Check(logins >= 3 && hub.Connected && spots >= 3, $"due nodi e ricollegamento automatico ({logins} accessi, {spots} spot)"); Check(hub.Message.Contains("di 2 nodi"), "stato: " + hub.Message);
        hub.Disconnect(); Check(!hub.Connected && !hub.Wanted, "scollegato"); int was = logins; await Task.Delay(1500); Eq(logins, was, "dopo lo scollegamento non ritenta"); srv.ForEach(s => s.Stop());
    }

    static void MigrationTest(string dir, string res)
    {
        Console.WriteLine("== Passaggio da MyDxLog ==");
        string old = Path.Combine(dir, "MyDxLog"), neu = Path.Combine(dir, "DxStation");
        Check(!Migration.FromMyDxLog(old, neu), "senza MyDxLog non succede nulla");
        using (var b = new Backend(old, res)) { b.Handle("settings.save", JsonNode.Parse("""{"settings":{"callsign":"IK1OLD"},"secrets":{"lotw.password":"segreta"}}""")).Wait(); b.Handle("adif.import", JsonNode.Parse("""{"text":"<eoh><call:5>K1ABC<qso_date:8>20250304<time_on:6>123000<band:3>20m<mode:3>FT8<eor>"}""")).Wait(); }
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); File.Move(Path.Combine(old, "dxstation.db"), Path.Combine(old, "mydxlog.db")); File.WriteAllText(Path.Combine(old, "window.json"), "{}"); var size = new FileInfo(Path.Combine(old, "mydxlog.db")).Length;
        Check(Migration.FromMyDxLog(old, neu) && File.Exists(Path.Combine(neu, "window.json")), "dati copiati"); Check(new FileInfo(Path.Combine(old, "mydxlog.db")).Length == size, "gli originali restano"); Check(!Migration.FromMyDxLog(old, neu), "una volta sola");
        using var n = new Backend(neu, res); var i = J(n.Handle("init", null).Result); Check(i["count"]!.ToString() == "1" && i["settings"]!["callsign"]!.ToString() == "IK1OLD" && i["secrets"]!["lotw.password"]!.ToString() == "true", "log, impostazioni e password");
    }

    sealed class Src(string name, Func<List<Dxpedition>> f) : IDxpeditionSource { public string Name => name; public Task<IReadOnlyList<Dxpedition>> FetchAsync(HttpClient h, CancellationToken c) => Task.FromResult<IReadOnlyList<Dxpedition>>(f()); }
    static async Task Service(string dir, Cty cty)
    {
        var now = DateTime.UtcNow.Date; var list = new List<Dxpedition> { new() { Callsign = "3Y0K", EntityName = "Bouvet", StartUtc = now.AddDays(30), EndUtc = now.AddDays(40), Sources = { "A" } } }; bool down = false;
        var s = new DxpeditionService(new HttpClient(), dir, _ => { }, [new Src("A", () => down ? throw new Exception("giù") : list)]);
        var r = await s.Refresh(cty, false); Check(r.Items.Count == 1 && r.Fresh.Count == 0 && r.Items[0].Entity?.Dxcc == 24, "prima lettura: nessuna segnalata come nuova");
        list = [.. list, new() { Callsign = "T88ZZ", EntityName = "Palau", StartUtc = now.AddDays(5), EndUtc = now.AddDays(9), Sources = { "A" } }]; r = await s.Refresh(cty, false); Eq(string.Join(",", r.Fresh), "T88ZZ", "appena annunciata");
        down = true; r = await s.Refresh(cty, false); Check(r.Items.Count == 2 && r.Sources[0] is { Ok: false, FromCache: true }, "fonte giù: vale l'ultima copia"); r = await s.Refresh(cty, true); Eq(r.Items.Count, 2, "elenchi senza internet");
    }
}
