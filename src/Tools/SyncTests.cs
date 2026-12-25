using System.Net;
using System.Text.Json.Nodes;
using DxStation.Core;

/// <summary>Sincronizzazione con QRZ.com, Club Log, eQSL e HRDLog contro un finto server: nessun dato esce dal PC.</summary>
static class SyncTests
{
    static void Check(bool c, string n) => Tests.Check(c, n);
    static JsonNode J(object? o) => JsonNode.Parse(System.Text.Json.JsonSerializer.Serialize(o, Backend.Json))!;
    static bool Wait(Func<bool> ok, double s) { var e = DateTime.UtcNow.AddSeconds(s); while (DateTime.UtcNow < e) { if (ok()) return true; Thread.Sleep(20); } return ok(); }

    /// <summary>Finto server: risponde come i servizi veri e ricorda ogni richiesta.</summary>
    sealed class Fake : HttpMessageHandler
    {
        public readonly List<(string Url, Dictionary<string, string> Form)> Seen = new();
        public int QrzFetches;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
        {
            var body = req.Content == null ? "" : await req.Content.ReadAsStringAsync(ct);
            var form = body.Split('&', StringSplitOptions.RemoveEmptyEntries).Select(p => p.Split('=', 2))
                .ToDictionary(p => WebUtility.UrlDecode(p[0]), p => p.Length > 1 ? WebUtility.UrlDecode(p[1]) : "");
            var url = req.RequestUri!.ToString();
            lock (Seen) Seen.Add((url, form));
            string Text(string s) => s;
            var adif = form.GetValueOrDefault("ADIF", form.GetValueOrDefault("adif", form.GetValueOrDefault("ADIFData", "")));
            string reply = req.RequestUri.Host switch
            {
                "logbook.qrz.com" when form.GetValueOrDefault("ACTION") == "FETCH" => QrzFetch(form.GetValueOrDefault("OPTION", "")),
                "logbook.qrz.com" => adif.Contains("<MODE:4>DATA") ? "RESULT=FAIL&REASON=Unable to add QSO to database: invalid mode&EXTENDED=" : "RESULT=OK&LOGID=7&COUNT=1",
                "clublog.org" => "OK",
                "robot.hrdlog.net" => adif.Contains("<CALL:5>W1AAA") ? "<?xml version=\"1.0\" ?><HrdLog><NewEntry><insert>0</insert></NewEntry></HrdLog>"
                                    : "<?xml version=\"1.0\" ?><HrdLog><NewEntry><insert>1</insert></NewEntry></HrdLog>",
                "www.eqsl.cc" => adif.Contains("<MODE:4>DATA") ? "<HTML>Error: Y=2026 M=02 D=28 PA5DX 40M Bad Mode: DATA<BR>Result: 0 out of 1 records added</HTML>"
                                    : "<HTML>Result: 1 out of 1 records added<BR></HTML>",
                _ => "",
            };
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Text(reply)) };
        }

        /// <summary>Logbook QRZ di 251 QSO: due pagine da 250 e 1, ADIF scritto in entità HTML come fa QRZ.</summary>
        string QrzFetch(string opt)
        {
            Interlocked.Increment(ref QrzFetches);
            long after = long.Parse(System.Text.RegularExpressions.Regex.Match(opt, @"AFTERLOGID:(\d+)").Groups[1].Value);
            var recs = new List<string>();
            for (long id = Math.Max(1, after); id <= 251 && recs.Count < 250; id++)
            {
                string F(string k, string v) => $"<{k}:{v.Length}>{v}";
                var call = id == 1 ? "K1ABC" : id == 2 ? "JA1XYZ" : $"DL{id}AB";
                var date = id <= 2 ? "20260301" : "20250101";
                var time = id == 1 ? "101000" : id == 2 ? "111500" : "1200";
                recs.Add(F("call", call) + F("qso_date", date) + F("time_on", time) + F("band", "20m") + F("mode", "FT8") + F("station_callsign", "IK1ABC") +
                         F("app_qrzlog_logid", id.ToString()) + (id <= 2 ? F("app_qrzlog_status", "C") + F("app_qrzlog_qsldate", "20260310") : F("app_qrzlog_status", "N")) +
                         (id == 3 ? F("comment", "73 & GL") : "") + "<eor>");
            }
            var adi = WebUtility.HtmlEncode(string.Join("\n", recs));
            return $"RESULT=OK&COUNT={recs.Count}&ADIF={adi}";
        }
    }

    public static int Only(string res) { Run(res); Console.WriteLine("fatto"); return 0; }

    public static void Run(string res)
    {
        // risposte dei servizi lette una per una
        var h = Online.HrdLogResult("<HrdLog><NewEntry><insert>0</insert></NewEntry></HrdLog>");
        Check(h.Ok && h.Message == "già presente", "HRDLog: <insert>0 vuol dire già presente");
        h = Online.HrdLogResult("<HrdLog><NewEntry><error>Unknown user</error></NewEntry></HrdLog>");
        Check(!h.Ok && h.Fatal, "HRDLog: utente sconosciuto ferma il servizio");
        h = Online.HrdLogResult("<HrdLog><NewEntry><error>Invalid band</error></NewEntry></HrdLog>", "K1ABC");
        Check(!h.Ok && h.Rejected && !h.Fatal && h.Message.Contains("K1ABC"), "HRDLog: un QSO rifiutato non ferma la coda");
        h = Online.HrdLogResult("<html>Server Error</html>");
        Check(!h.Ok && !h.Rejected && h.Message.Contains("Server Error"), "HRDLog: risposta inattesa con il testo ricevuto");
        var e = Online.EqslResult("Error: Y=2026 M=02 D=28 PA5DX 40M Bad Mode: DATA<BR>Result: 0 out of 1");
        Check(!e.Ok && e.Rejected && e.Message.Contains("Bad Mode"), "eQSL: modo non accettato = solo quel QSO rifiutato");
        e = Online.EqslResult("Error: No match on eQSL_User/eQSL_Pswd for date 2026-02-28");
        Check(!e.Ok && e.Fatal, "eQSL: credenziali errate fermano il servizio");
        Check(Online.EqslResult("Warning: Y=2026 M=03 D=01 K1ABC 20M FT8 Bad record: Duplicate<BR>Result: 0 out of 1").Ok, "eQSL: duplicato = già presente");
        var p = Online.ParseQrzFetch("RESULT=OK&COUNT=1&ADIF=" + WebUtility.HtmlEncode("<call:5>K1ABC<qso_date:8>20260301<comment:7>73 & GL<eor>"));
        Check(p.Records.Count == 1 && p.Records[0]["comment"] == "73 & GL" && p.Error == "", "QRZ: ADIF in entità HTML, anche con & nei campi");
        Check(Online.ParseQrzFetch("RESULT=FAIL&REASON=no log entries found&COUNT=0").Error == "", "QRZ: logbook vuoto non è un errore");
        Check(Online.ParseQrzFetch("RESULT=AUTH&REASON=invalid api key").Error.Contains("chiave"), "QRZ: chiave errata");
        var f = new Dictionary<string, string> { ["qso_date"] = "20260301", ["app_qrzlog_logid"] = "5", ["app_qrzlog_status"] = "C", ["app_qrzlog_qsldate"] = "2026-03-10" };
        Backend.QrzFlags(f);
        Check(f["qrzcom_qso_upload_status"] == "Y" && f["qrzcom_qso_download_status"] == "Y" && f["qrzcom_qso_download_date"] == "20260310", "QRZ: conferma nei campi ADIF standard");

        // tutto il giro dentro DxStation
        var fake = new Fake();
        var dir = Path.Combine(Path.GetTempPath(), "dxst_sync_" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        var burst = Backend.ClubLogBurst;
        Online.TestHandler = fake;
        try
        {
            using var b = new Backend(dir, res);
            JsonNode Do(string c, object a) => J(b.Handle(c, JsonNode.Parse(System.Text.Json.JsonSerializer.Serialize(a))).Result);
            Do("settings.save", new
            {
                settings = new
                {
                    callsign = "IK1ABC", grid = "JN45",
                    qrz = new { enabled = true, realtime = false }, clublog = new { enabled = true, realtime = false, email = "op@example.com", callsign = "" },
                    eqsl = new { enabled = true, realtime = false, user = "IK1ABC", qthNickname = "Casa" }, hrdlog = new { enabled = true, realtime = false, callsign = "" },
                },
                secrets = new Dictionary<string, string> { ["qrz.apiKey"] = "TEST-KEY", ["clublog.password"] = "app-pw", ["clublog.apiKey"] = "OLD-KEY", ["eqsl.password"] = "pw", ["hrdlog.code"] = "code" },
            });
            Do("qso.save", new { qso = new { call = "K1ABC", qso_date = "20260301", time_on = "1010", band = "20m", mode = "FT8", rst_sent = "-10", rst_rcvd = "-12" } });
            Do("qso.save", new { qso = new { call = "PA5DX", qso_date = "20260228", time_on = "0900", band = "40m", mode = "DATA" } });
            Do("qso.save", new { qso = new { call = "W1AAA", qso_date = "20260302", time_on = "1100", band = "20m", mode = "SSB" } });
            Backend.ClubLogBurst = 2;
            foreach (var s in new[] { "qrz", "eqsl", "hrdlog" }) Do("sync.enqueueAll", new { service = s });
            JsonNode Svc(string id) => Do("sync.status", new { })["services"]!.AsArray().First(x => x!["id"]!.ToString() == id)!;
            Check(Wait(() => Svc("qrz")["queued"]!.GetValue<int>() <= 1 && Svc("eqsl")["queued"]!.GetValue<int>() <= 1 && Svc("hrdlog")["queued"]!.GetValue<int>() == 0 && Do("sync.status", new { })["busy"]!.GetValue<bool>() == false, 30),
                "la coda arriva in fondo anche con un QSO rifiutato");
            var st = Svc("eqsl");
            Check(st["rejected"]!.GetValue<int>() == 1 && st["notSent"]!.GetValue<int>() == 1 && st["lastError"]!.ToString().Contains("Bad Mode") && st["blocked"]!.GetValue<bool>() == false,
                "eQSL: il QSO in DATA resta rifiutato, gli altri vanno");
            Check(Svc("qrz")["rejected"]!.GetValue<int>() == 1 && Svc("qrz")["notSent"]!.GetValue<int>() == 1 && Svc("qrz")["lastError"]!.ToString().Contains("PA5DX"), "QRZ: il QSO rifiutato è indicato con nominativo e data");
            Check(Svc("hrdlog")["notSent"]!.GetValue<int>() == 0, "HRDLog: inseriti e già presenti sono tutti segnati come inviati");
            Do("sync.enqueueAll", new { service = "clublog" });
            Check(Wait(() => Svc("clublog")["queued"]!.GetValue<int>() == 1 && Do("sync.status", new { })["busy"]!.GetValue<bool>() == false, 20), "Club Log: pochi QSO per volta");
            List<(string Url, Dictionary<string, string> Form)> seen; lock (fake.Seen) seen = fake.Seen.ToList();
            var cl = seen.Where(x => x.Url.Contains("clublog.org")).ToList();
            Check(cl.Count == 2 && cl.All(x => x.Url == "https://clublog.org/realtime.php" && !x.Form.ContainsKey("api") && x.Form["password"] == "app-pw" && x.Form["email"] == "op@example.com" && x.Form["callsign"] == "IK1ABC"),
                "Club Log: realtime.php con email e app password, senza chiave API");
            Do("sync.retry", new { });
            Check(Wait(() => Svc("clublog")["queued"]!.GetValue<int>() == 0, 20), "Club Log: il resto parte al giro successivo");
            Check(seen.Where(x => x.Url.Contains("hrdlog")).All(x => x.Url.StartsWith("https://robot.hrdlog.net/")), "HRDLog: indirizzo https");
            var eq = seen.First(x => x.Url.Contains("eqsl.cc"));
            Check(eq.Form["ADIFData"].Contains("<APP_EQSL_QTH_NICKNAME:4>Casa <EOR>") && eq.Form["EQSL_USER"] == "IK1ABC", "eQSL: QTH Nickname dentro il record ADIF");
            Check(seen.Where(x => x.Url.Contains("qrz.com")).All(x => x.Form["KEY"] == "TEST-KEY"), "QRZ: chiave del logbook");

            // scarico dal logbook QRZ: due pagine, un QSO già a log diventa confermato, gli altri vengono aggiunti
            var before = Do("qso.list", new { limit = 1 })["total"]!.GetValue<int>();
            var r = Do("sync.download", new { service = "qrz" });
            Check(r["total"]!.GetValue<int>() == 251 && r["matched"]!.GetValue<int>() == 1 && r["added"]!.GetValue<int>() == 250 && fake.QrzFetches == 2, "QRZ: logbook scaricato in due pagine");
            Check(Do("qso.list", new { limit = 1 })["total"]!.GetValue<int>() == before + 250, "QRZ: i QSO che mancano sono nel log");
            var k1 = Do("qso.list", new { search = "K1ABC" })["rows"]![0]!;
            Check(k1["qrzcom_qso_upload_status"]?.ToString() == "Y" && k1["qrzcom_qso_download_status"]?.ToString() == "Y" && k1["rst_sent"]?.ToString() == "-10", "QRZ: il QSO già a log ha la conferma e tiene i suoi dati");
            var ja = Do("qso.list", new { search = "JA1XYZ" })["rows"]![0]!;
            Check(ja["qrzcom_qso_upload_status"]?.ToString() == "Y" && ja["qrzcom_qso_download_status"]?.ToString() == "Y" && ja["app_qrzlog_logid"] == null && ja["country"]?.ToString() == "Japan", "QRZ: QSO aggiunto con paese e conferma, senza campi interni di QRZ");
            Check(Do("qso.list", new { search = "DL3AB" })["rows"]![0]!["comment"]?.ToString() == "73 & GL", "QRZ: testo con & intatto");
            Check(Do("sync.status", new { })["qrzLastSync"]!.ToString().Length == 10, "QRZ: data dell'ultimo scarico");
            fake.QrzFetches = 0; Do("sync.download", new { service = "qrz" });
            lock (fake.Seen) Check(fake.Seen.Last(x => x.Url.Contains("qrz.com")).Form["OPTION"].Contains("MODSINCE:"), "QRZ: la volta dopo solo i QSO cambiati");
            var ex = Do("sync.export", new { service = "clublog" });
            Check(ex["count"]!.GetValue<int>() >= 1 && File.ReadAllText(ex["file"]!.ToString()).Contains("<EOH>"), "Club Log: file ADIF per l'arretrato");
        }
        finally
        {
            Online.TestHandler = null; Backend.ClubLogBurst = burst;
            try { Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); Directory.Delete(dir, true); } catch { }
        }
    }
}
