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
        public readonly List<(string Method, string Url, string Body, string Auth, string Agent)> Rest = new();
        public string[] Extra = []; // altre righe del logbook QRZ, dopo le prime 251
        public int QrzFetches; public string QrzFirst = "N"; // stato su QRZ del primo QSO (K1ABC)
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
        {
            var body = req.Content == null ? "" : await req.Content.ReadAsStringAsync(ct);
            var form = body.Split('&', StringSplitOptions.RemoveEmptyEntries).Select(p => p.Split('=', 2))
                .ToDictionary(p => WebUtility.UrlDecode(p[0]), p => p.Length > 1 ? WebUtility.UrlDecode(p[1]) : "");
            var url = req.RequestUri!.ToString();
            if (req.RequestUri.Host == "clublog.org") return ClubLog(req, url, body);
            lock (Seen) Seen.Add((url, form));
            string Text(string s) => s;
            var adif = form.GetValueOrDefault("ADIF", form.GetValueOrDefault("adif", form.GetValueOrDefault("ADIFData", "")));
            string reply = req.RequestUri.Host switch
            {
                "logbook.qrz.com" when form.GetValueOrDefault("ACTION") == "FETCH" => QrzFetch(form.GetValueOrDefault("OPTION", "")),
                "logbook.qrz.com" => adif.Contains("<MODE:4>DATA") ? "RESULT=FAIL&REASON=Unable to add QSO to database: invalid mode&EXTENDED=" : "RESULT=OK&LOGID=7&COUNT=1",
                "robot.hrdlog.net" => adif.Contains("<CALL:5>W1AAA") ? "<?xml version=\"1.0\" ?><HrdLog><NewEntry><insert>0</insert></NewEntry></HrdLog>"
                                    : "<?xml version=\"1.0\" ?><HrdLog><NewEntry><insert>1</insert></NewEntry></HrdLog>",
                "www.eqsl.cc" => adif.Contains("<MODE:4>DATA") ? "<HTML>Error: Y=2026 M=02 D=28 PA5DX 40M Bad Mode: DATA<BR>Result: 0 out of 1 records added</HTML>"
                                    : "<HTML>Result: 1 out of 1 records added<BR></HTML>",
                _ => "",
            };
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Text(reply)) };
        }

        /// <summary>Club Log, API REST: token nell'intestazione, JSON in entrata e in uscita.</summary>
        HttpResponseMessage ClubLog(HttpRequestMessage req, string url, string body)
        {
            var auth = req.Headers.Authorization?.ToString() ?? ""; var ua = string.Join(" ", req.Headers.GetValues("User-Agent"));
            lock (Rest) Rest.Add((req.Method.Method, url, body, auth, ua));
            HttpResponseMessage J(int code, string json) => new((HttpStatusCode)code) { Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json") };
            if (auth != "Bearer cl_test") return J(401, """{"error":{"code":"unauthorized","message":"Invalid token","details":null}}""");
            var path = req.RequestUri!.AbsolutePath;
            string Item(JsonNode? q) { var a = q?["adif"]?.ToString() ?? ""; return a.Contains("<MODE:4>DATA") ? """{"status":"rejected","qsoid":null,"message":"Invalid mode"}""" : a.Contains("<CALL:5>W1AAA") ? """{"status":"duplicate","qsoid":5}""" : """{"status":"created","qsoid":7}"""; }
            if (path == "/api/v1/qso")
            {
                var it = Item(JsonNode.Parse(body)); return it.Contains("rejected") ? J(422, """{"error":{"code":"unprocessable","message":"Invalid mode","details":null}}""") : J(it.Contains("created") ? 201 : 200, it);
            }
            if (path == "/api/v1/qso/batch") return J(200, "{\"results\":[" + string.Join(",", (JsonNode.Parse(body)!["qsos"] as JsonArray)!.Select(Item)) + "]}");
            bool more = !url.Contains("cursor=");
            if (path == "/api/v1/logs/IK1ABC/qsos")
                return J(200, more ? """{"qsos":[{"qsoid":1,"dxcall":"K1ABC","qsodate":"2026-03-01T10:10:00Z","band":"20","mode":"FT8"},{"qsoid":2,"dxcall":"W1AAA","qsodate":"2026-03-02T11:00:00Z","band":"20","mode":"SSB"}],"next_cursor":"Mg"}"""
                                   : """{"qsos":[{"qsoid":3,"dxcall":"ZZ9ZZ","qsodate":"2026-03-05T11:00:00Z","band":"15","mode":"CW"}],"next_cursor":null}""");
            if (path == "/api/v1/logs/IK1ABC/lotw-state") return J(200, """{"qsos":[{"qsoid":1,"dxcall":"K1ABC","qsodate":"2026-03-01T10:10:00Z","band":"20","mode":"FT8","lotw":"C"},{"qsoid":2,"dxcall":"W1AAA","qsodate":"2026-03-02T11:00:00Z","band":"20","mode":"SSB","lotw":"S"}],"next_cursor":null}""");
            if (path == "/api/v1/logs/IK1ABC/matches") return J(200, """{"matches":[{"dxcall":"W1AAA","dxcc":291,"qsodate":"2026-03-02T11:00:00Z","band":"20","mode":"SSB"}],"next_cursor":null}""");
            return J(404, """{"error":{"code":"not_found","message":"Not found","details":null}}""");
        }

        /// <summary>Logbook QRZ di 251 QSO: due pagine da 250 e 1, ADIF scritto in entità HTML come fa QRZ.</summary>
        string QrzFetch(string opt)
        {
            Interlocked.Increment(ref QrzFetches);
            long after = long.Parse(System.Text.RegularExpressions.Regex.Match(opt, @"AFTERLOGID:(\d+)").Groups[1].Value);
            var recs = new List<string>();
            for (long id = Math.Max(1, after); id <= 251 + Extra.Length && recs.Count < 250; id++)
            {
                if (id > 251) { recs.Add(Extra[id - 252] + $"<app_qrzlog_logid:{id.ToString().Length}>{id}<eor>"); continue; }
                string F(string k, string v) => $"<{k}:{v.Length}>{v}";
                var call = id == 1 ? "K1ABC" : id == 2 ? "JA1XYZ" : $"DL{id}AB";
                var date = id <= 2 ? "20260301" : "20250101";
                var time = id == 1 ? "101000" : id == 2 ? "111500" : "1200";
                recs.Add(F("call", call) + F("qso_date", date) + F("time_on", time) + F("band", "20m") + F("mode", "FT8") + F("station_callsign", "IK1ABC") +
                         F("app_qrzlog_logid", id.ToString()) + (id == 1 && QrzFirst != "C" ? F("app_qrzlog_status", QrzFirst) : id <= 2 ? F("app_qrzlog_status", "C") + F("app_qrzlog_qsldate", "20260310") : F("app_qrzlog_status", "N")) +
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
        Check(Online.UploadMode(new Dictionary<string, string> { ["mode"] = "DATA", ["freq"] = "7.0745" }) == ("FT8", "") && Online.UploadMode(new Dictionary<string, string> { ["mode"] = "DATA", ["freq"] = "14.0815" }) == ("MFSK", "FT4")
              && Online.UploadMode(new Dictionary<string, string> { ["mode"] = "DATA", ["freq"] = "7.040" }) == ("DATA", "") && Online.UploadMode(new Dictionary<string, string> { ["mode"] = "MFSK", ["submode"] = "FT4", ["freq"] = "7.074" }) == ("MFSK", "FT4"),
              "invio: il modo DATA diventa FT8 o FT4 se la frequenza è quella abituale, altrimenti resta");
        Check(Online.ClubLogFail(401, "{}")!.Fatal && Online.ClubLogFail(403, "{}")!.Fatal && Online.ClubLogFail(422, """{"error":{"message":"Bad band"}}""", "K1ABC")!.Rejected
              && Online.ClubLogFail(422, "{}", "K1ABC")!.Message.Contains("K1ABC") && !Online.ClubLogFail(429, "{}")!.Fatal && Online.ClubLogFail(201, "{}") == null, "Club Log: codici di risposta");
        Check(f["qrzcom_qso_upload_status"] == "Y" && Backend.QrzConfirmed(f) && f["app_qrzlog_qsldate"] == "20260310" && !f.ContainsKey("qrzcom_qso_download_status"), "QRZ: confermato solo con lo stato C, con la data");
        Check(!Backend.QrzConfirmed(new Dictionary<string, string> { ["qrzcom_qso_download_status"] = "Y" }) && !Backend.QrzConfirmed(new Dictionary<string, string> { ["qrzcom_qso_download_status"] = "Y", ["app_qrzlog_status"] = "N" }),
              "QRZ: «scaricato» non vuol dire confermato");

        // tutto il giro dentro DxStation
        var fake = new Fake();
        var dir = Path.Combine(Path.GetTempPath(), "dxst_sync_" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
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
                    qrz = new { enabled = true, realtime = false }, clublog = new { enabled = true, realtime = false, callsign = "" },
                    eqsl = new { enabled = true, realtime = false, user = "IK1ABC", qthNickname = "Casa" }, hrdlog = new { enabled = true, realtime = false, callsign = "" },
                },
                secrets = new Dictionary<string, string> { ["qrz.apiKey"] = "TEST-KEY", ["clublog.token"] = "cl_test", ["eqsl.password"] = "pw", ["hrdlog.code"] = "code" },
            });
            Do("qso.save", new { qso = new { call = "K1ABC", qso_date = "20260301", time_on = "1010", band = "20m", mode = "FT8", rst_sent = "-10", rst_rcvd = "-12" } });
            Do("qso.save", new { qso = new { call = "PA5DX", qso_date = "20260228", time_on = "0900", band = "40m", mode = "DATA" } });
            Do("qso.save", new { qso = new { call = "W1AAA", qso_date = "20260302", time_on = "1100", band = "20m", mode = "SSB" } });
            Do("qso.save", new { qso = new { call = "F4ACR", qso_date = "20260219", time_on = "1000", band = "40m", freq = "7.0752", mode = "DATA" } });
            foreach (var s in new[] { "qrz", "eqsl", "hrdlog" }) Do("sync.enqueueAll", new { service = s });
            JsonNode Svc(string id) => Do("sync.status", new { })["services"]!.AsArray().First(x => x!["id"]!.ToString() == id)!;
            Check(Wait(() => Svc("qrz")["queued"]!.GetValue<int>() <= 1 && Svc("eqsl")["queued"]!.GetValue<int>() <= 1 && Svc("hrdlog")["queued"]!.GetValue<int>() == 0 && Do("sync.status", new { })["busy"]!.GetValue<bool>() == false, 30),
                "la coda arriva in fondo anche con un QSO rifiutato");
            var st = Svc("eqsl");
            Check(st["rejected"]!.GetValue<int>() == 1 && st["notSent"]!.GetValue<int>() == 1 && st["lastError"]!.ToString().Contains("Bad Mode") && st["blocked"]!.GetValue<bool>() == false,
                "eQSL: il QSO in DATA resta rifiutato, gli altri vanno");
            Check(Svc("qrz")["rejected"]!.GetValue<int>() == 1 && Svc("qrz")["notSent"]!.GetValue<int>() == 1 && Svc("qrz")["lastError"]!.ToString().Contains("PA5DX"), "QRZ: il QSO rifiutato è indicato con nominativo e data");
            Check(Svc("hrdlog")["notSent"]!.GetValue<int>() == 0, "HRDLog: inseriti e già presenti sono tutti segnati come inviati");
            List<(string Url, Dictionary<string, string> Form)> seen; lock (fake.Seen) seen = fake.Seen.ToList();
            Check(seen.Any(x => x.Url.Contains("eqsl.cc") && x.Form["ADIFData"].Contains("<CALL:5>F4ACR") && x.Form["ADIFData"].Contains("<MODE:3>FT8")), "eQSL: il QSO in DATA sulla frequenza FT8 parte come FT8");
            // Club Log: token, 100 QSO per richiesta, rifiutati e doppi
            Check(Online.ClubLogBase == "https://clublog.org/api/v1/", "Club Log: indirizzo dell'API REST");
            Do("sync.enqueueAll", new { service = "clublog" });
            Check(Wait(() => Svc("clublog")["queued"]!.GetValue<int>() == 1 && Do("sync.status", new { })["busy"]!.GetValue<bool>() == false, 20), "Club Log: tutta la coda in una passata, resta solo il QSO rifiutato");
            List<(string Method, string Url, string Body, string Auth, string Agent)> rest; lock (fake.Rest) rest = fake.Rest.ToList();
            Check(rest.Count == 1 && rest[0].Url.EndsWith("/api/v1/qso/batch") && rest[0].Auth == "Bearer cl_test" && rest[0].Agent.EndsWith("(IK1ABC)") && rest[0].Agent.StartsWith("DxStation/")
                  && JsonNode.Parse(rest[0].Body)!["qsos"]!.AsArray().Count == 4 && JsonNode.Parse(rest[0].Body)!["qsos"]![0]!["call"]!.ToString() == "IK1ABC",
                "Club Log: una richiesta per 4 QSO, con token e nominativo nell'User-Agent");
            Check(Svc("clublog")["rejected"]!.GetValue<int>() == 1 && Svc("clublog")["lastError"]!.ToString().Contains("PA5DX") && Svc("clublog")["notSent"]!.GetValue<int>() == 1, "Club Log: il QSO rifiutato è indicato, gli altri segnati come caricati");
            Do("qso.save", new { qso = new { call = "G4XYZ", qso_date = "20260303", time_on = "1200", band = "20m", mode = "CW" } });
            Do("sync.enqueueAll", new { service = "clublog" });
            Check(Wait(() => { lock (fake.Rest) return fake.Rest.Any(x => x.Url.EndsWith("/api/v1/qso")); }, 10) && Wait(() => Svc("clublog")["notSent"]!.GetValue<int>() == 1, 10), "Club Log: un QSO solo va con /qso");
            var tst = Do("sync.test", new { service = "clublog" }); Check(tst["ok"]!.GetValue<bool>() && tst["message"]!.ToString().Contains("IK1ABC"), "Club Log: prova del token");
            var cld = Do("sync.download", new { service = "clublog" });
            Check(cld["total"]!.GetValue<int>() == 3 && cld["matched"]!.GetValue<int>() == 2 && cld["unmatched"]!.GetValue<int>() == 1 && cld["lotw"]!.GetValue<int>() == 1 && cld["matches"]!.GetValue<int>() == 1,
                "Club Log: scarico in due pagine, conferme LoTW e abbinamenti");
            var kk = Do("qso.list", new { search = "K1ABC" })["rows"]![0]!; var ww = Do("qso.list", new { search = "W1AAA" })["rows"]![0]!;
            Check(kk["lotw_qsl_rcvd"]?.ToString() == "Y" && kk["clublog_qso_upload_status"]?.ToString() == "Y" && ww["app_dxstation_clublog_match"]?.ToString() == "Y", "Club Log: conferma LoTW e abbinamento scritti nel log (anche in SSB)");
            Do("settings.save", new { secrets = new Dictionary<string, string> { ["clublog.token"] = "cl_wrong" } });
            Do("qso.save", new { qso = new { call = "EA1ZZ", qso_date = "20260304", time_on = "1200", band = "20m", mode = "CW" } });
            Do("sync.enqueueAll", new { service = "clublog" });
            Check(Wait(() => Svc("clublog")["blocked"]!.GetValue<bool>() && Svc("clublog")["lastError"]!.ToString().Contains("token"), 10), "Club Log: token errato ferma il servizio con un messaggio chiaro");
            // registro errori: l'errore di Club Log, un comando sconosciuto e un errore dell'interfaccia, tutti con livello ERRORE
            Check(b.HandleJson("""{"id":1,"cmd":"comando.inesistente","args":{}}""").Result.Contains("\"ok\":false"), "comando sconosciuto: risposta di errore");
            Do("applog.js", new { text = "TypeError: x is undefined (sync.js:10)" });
            var lg = Do("applog.list", new { limit = 500 })["items"]!.AsArray();
            bool Has(string a, string b2 = "") => lg.Any(x => x!["level"]!.ToString() == "error" && x["text"]!.ToString().Contains(a) && x["text"]!.ToString().Contains(b2));
            Check(Has("clublog", "token") && Has("TypeError") && Has("Errore comando") && lg[0]!["text"]!.ToString().Contains("TypeError"), "registro errori: caricamenti, comandi e interfaccia, dal più recente");
            Check(Backend.LogLevel("Upload qrz: OK OK (3 QSO inviati)") == "info" && Backend.LogLevel("Upload eqsl: ERRORE eQSL ha rifiutato il QSO") == "error" && Backend.LogLevel("Avvio DxStation 2.8.0") == "info",
                "registro errori: livello giusto per ogni riga");
            Check(seen.Where(x => x.Url.Contains("hrdlog")).All(x => x.Url.StartsWith("https://robot.hrdlog.net/")), "HRDLog: indirizzo https");
            var eq = seen.First(x => x.Url.Contains("eqsl.cc"));
            Check(eq.Form["ADIFData"].Contains("<APP_EQSL_QTH_NICKNAME:4>Casa <EOR>") && eq.Form["EQSL_USER"] == "IK1ABC", "eQSL: QTH Nickname dentro il record ADIF");
            Check(seen.Where(x => x.Url.Contains("qrz.com")).All(x => x.Form["KEY"] == "TEST-KEY"), "QRZ: chiave del logbook");

            // scarico dal logbook QRZ: due pagine, un QSO già a log diventa confermato, gli altri vengono aggiunti
            var before = Do("qso.list", new { limit = 1 })["total"]!.GetValue<int>();
            // come dopo un'importazione da un altro programma: scaricato = Sì, ma nessuna conferma dichiarata da QRZ
            var id1 = long.Parse(Do("qso.list", new { search = "K1ABC" })["rows"]![0]!["id"]!.ToString());
            Do("qso.bulkUpdate", new { ids = new[] { id1 }, fields = new Dictionary<string, string> { ["qrzcom_qso_download_status"] = "Y", ["qrzcom_qso_download_date"] = "20240401" } });
            var r = Do("sync.download", new { service = "qrz" });
            Check(r["confirmed"]!.GetValue<int>() == 1, "QRZ: conta solo i QSO confermati");
            Check(r["total"]!.GetValue<int>() == 251 && r["matched"]!.GetValue<int>() == 1 && r["added"]!.GetValue<int>() == 250 && fake.QrzFetches == 2, "QRZ: logbook scaricato in due pagine");
            Check(Do("qso.list", new { limit = 1 })["total"]!.GetValue<int>() == before + 250, "QRZ: i QSO che mancano sono nel log");
            var k1 = Do("qso.list", new { search = "K1ABC" })["rows"]![0]!;
            Check(k1["qrzcom_qso_upload_status"]?.ToString() == "Y" && k1["app_qrzlog_status"]?.ToString() == "N" && k1["qrzcom_qso_download_status"]?.ToString() == "Y" && k1["qrzcom_qso_download_date"]?.ToString() == "20240401" && k1["rst_sent"]?.ToString() == "-10", "QRZ: il QSO già a log risulta non confermato e tiene i suoi dati");
            var ja = Do("qso.list", new { search = "JA1XYZ" })["rows"]![0]!;
            Check(ja["qrzcom_qso_upload_status"]?.ToString() == "Y" && ja["app_qrzlog_status"]?.ToString() == "C" && ja["app_qrzlog_qsldate"]?.ToString() == "20260310" && ja["app_qrzlog_logid"] == null && ja["country"]?.ToString() == "Japan", "QRZ: QSO aggiunto con paese e conferma, senza campi interni di QRZ");
            Check(Do("qso.list", new { search = "DL3AB" })["rows"]![0]!["comment"]?.ToString() == "73 & GL", "QRZ: testo con & intatto");
            Check(Do("sync.status", new { })["qrzLastSync"]!.ToString().Length == 10, "QRZ: data dell'ultimo scarico");
            JsonNode K1() => Do("qso.list", new { search = "K1ABC" })["rows"]![0]!;
            fake.QrzFetches = 0; fake.QrzFirst = "C"; r = Do("sync.download", new { service = "qrz" });
            Check(r["confirmed"]!.GetValue<int>() == 2 && r["added"]!.GetValue<int>() == 0 && K1()["app_qrzlog_status"]?.ToString() == "C" && K1()["app_qrzlog_qsldate"]?.ToString() == "20260310", "QRZ: una conferma arrivata dopo viene segnata");
            fake.QrzFirst = "N"; Do("sync.download", new { service = "qrz" });
            Check(K1()["app_qrzlog_status"]?.ToString() == "N" && K1()["app_qrzlog_qsldate"] == null, "QRZ: una conferma tolta non resta segnata");
            lock (fake.Seen) Check(!fake.Seen.Last(x => x.Url.Contains("qrz.com")).Form["OPTION"].Contains("MODSINCE:") && fake.QrzFetches == 4, "QRZ: ogni volta si rilegge tutto il logbook");
            // lo stesso collegamento due volte nel log e tre su QRZ: ogni copia prende il suo stato, e una riga in più non toglie la conferma
            static string Dup(string t, string s) => $"<call:6>OK1DUP<qso_date:8>20260228<time_on:{t.Length}>{t}<band:3>40m<mode:3>FT8<app_qrzlog_status:1>{s}" + (s == "C" ? "<app_qrzlog_qsldate:8>20260315" : "");
            foreach (var tm in new[] { "191000", "191200" }) Do("qso.save", new { qso = new Dictionary<string, string> { ["call"] = "OK1DUP", ["qso_date"] = "20260228", ["time_on"] = tm, ["band"] = "40m", ["mode"] = "FT8" }, force = true });
            fake.Extra = [Dup("191200", "C"), Dup("191000", "N"), Dup("191100", "N")];
            Do("sync.download", new { service = "qrz" });
            var dup = Do("qso.list", new { search = "OK1DUP" })["rows"]!.AsArray().ToDictionary(x => x!["time_on"]!.ToString(), x => x!["app_qrzlog_status"]?.ToString());
            Check(dup.Count == 2 && dup["191200"] == "C" && dup["191000"] == "N", "QRZ: con i QSO doppi ogni copia prende il suo stato di conferma");
            fake.Extra = [];
            var ex = Do("sync.export", new { service = "clublog" });
            Check(ex["count"]!.GetValue<int>() >= 1 && File.ReadAllText(ex["file"]!.ToString()).Contains("<EOH>"), "Club Log: file ADIF per l'arretrato");
        }
        finally
        {
            Online.TestHandler = null;
            try { Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); Directory.Delete(dir, true); } catch { }
        }
    }
}
