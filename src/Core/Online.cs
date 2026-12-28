using System.Text.Json.Nodes;
using System.Globalization;
using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace DxStation.Core;

/// <summary>Collegamento ai servizi online: lookup nominativi, upload dei QSO, download delle conferme.</summary>
public sealed class Online
{
    private readonly HttpClient _http;
    private readonly Func<string, string> _cfg;      // impostazione, es. "clublog.email"
    private readonly Func<string, string> _secret;   // segreto decifrato, es. "clublog.password"
    private string? _qrzSession, _hamqthSession;

    public static readonly Dictionary<string, string> StatusCol = new()
    {
        ["lotw"] = "lotw_qsl_sent", ["qrz"] = "qrzcom_qso_upload_status", ["clublog"] = "clublog_qso_upload_status",
        ["eqsl"] = "eqsl_qsl_sent", ["hrdlog"] = "hrdlog_qso_upload_status",
    };

    /// <summary>Campo ADIF con la data dell'invio a ciascun servizio.</summary>
    public static readonly Dictionary<string, string> DateCol = new()
    {
        ["lotw"] = "lotw_qslsdate", ["qrz"] = "qrzcom_qso_upload_date", ["clublog"] = "clublog_qso_upload_date",
        ["eqsl"] = "eqsl_qslsdate", ["hrdlog"] = "hrdlog_qso_upload_date",
    };

    /// <summary>Solo per le prove: risponde al posto dei servizi veri.</summary>
    public static HttpMessageHandler? TestHandler { get; set; }

    public Online(Func<string, string> cfg, Func<string, string> secret, HttpMessageHandler? handler = null)
    {
        _cfg = cfg; _secret = secret;
        _http = new HttpClient(handler ?? TestHandler ?? new HttpClientHandler { AutomaticDecompression = DecompressionMethods.All });
        _http.Timeout = TimeSpan.FromSeconds(30);
        _http.DefaultRequestHeaders.UserAgent.ParseAdd(AppInfo.UserAgent);
    }

    private static readonly string[] UploadFields =
    [
        "call", "qso_date", "time_on", "qso_date_off", "time_off", "band", "freq", "mode", "submode", "rst_sent",
        "rst_rcvd", "gridsquare", "name", "qth", "comment", "station_callsign", "my_gridsquare", "operator",
        "tx_pwr", "prop_mode", "sat_name", "dxcc", "cqz", "ituz", "country", "state", "iota",
    ];

    public static string UploadRecord(IReadOnlyDictionary<string, string> q)
    {
        var sb = new StringBuilder(); var (mode, sub) = UploadMode(q);
        foreach (var f in UploadFields) sb.Append(Adif.Field(f, f == "mode" ? mode : f == "submode" ? sub : q.GetValueOrDefault(f, "")));
        return sb.Append("<EOR>").ToString();
    }

    // frequenze abituali (kHz) dei modi digitali: servono a riconoscere i QSO salvati con il modo generico DATA
    private static readonly double[] Ft8Dial = [1840, 3573, 5357, 7074, 10136, 14074, 18100, 21074, 24915, 28074, 50313, 50323, 70154, 144174];
    private static readonly double[] Ft4Dial = [3575, 7047.5, 10140, 14080, 18104, 21140, 24919, 28180, 50318, 144170];
    private static readonly double[] Ft2Dial = [1843, 3578, 5360, 7052, 10144, 14084, 18108, 21144, 24923, 28184];

    /// <summary>
    /// MODE e SUBMODE da inviare. «DATA» (come lo chiama la radio) non è un modo ADIF e i servizi lo rifiutano:
    /// se la frequenza è quella di FT8, FT4 o FT2 si manda quel modo, altrimenti resta com'è.
    /// </summary>
    public static (string Mode, string Submode) UploadMode(IReadOnlyDictionary<string, string> q)
    {
        var mode = q.GetValueOrDefault("mode", ""); var sub = q.GetValueOrDefault("submode", "");
        if (!mode.Equals("DATA", StringComparison.OrdinalIgnoreCase) && !mode.Equals("PKT", StringComparison.OrdinalIgnoreCase) || sub.Length > 0 && !sub.Equals("DATA", StringComparison.OrdinalIgnoreCase)) return (mode, sub);
        double khz = Geo.ParseDouble(q.GetValueOrDefault("freq", "")) * 1000;
        bool Near(double[] l) => l.Any(f => khz >= f - 0.2 && khz <= f + 3.5);
        return Near(Ft4Dial) ? ("MFSK", "FT4") : Near(Ft2Dial) ? ("MFSK", "FT2") : Near(Ft8Dial) ? ("FT8", "") : (mode, sub);
    }

    private static string? El(XContainer? x, string name) =>
        x?.Descendants().FirstOrDefault(e => e.Name.LocalName.Equals(name, StringComparison.OrdinalIgnoreCase))?.Value;

    private async Task<XDocument> PostXml(string url, Dictionary<string, string> form)
    {
        using var resp = await _http.PostAsync(url, new FormUrlEncodedContent(form));
        resp.EnsureSuccessStatusCode();
        return XDocument.Parse(await resp.Content.ReadAsStringAsync());
    }

    // ================= LOOKUP =================
    public async Task<Dictionary<string, string>?> Lookup(string call)
    {
        call = call.Trim().ToUpperInvariant();
        lock (_lookupCache)
            if (_lookupCache.TryGetValue(call, out var c) && (DateTime.UtcNow - c.At).TotalMinutes < 60) return c.Card;
        var card = _cfg("lookup.provider") switch
        {
            "qrz" => await LookupQrz(call, true),
            "hamqth" => await LookupHamQth(call, true),
            _ => null,
        };
        if (card != null) lock (_lookupCache) _lookupCache[call] = (DateTime.UtcNow, card);
        return card;
    }

    private async Task QrzLogin()
    {
        var doc = await PostXml("https://xmldata.qrz.com/xml/current/", new()
        {
            ["username"] = _cfg("lookup.qrzUser"), ["password"] = _secret("lookup.qrzPassword"), ["agent"] = AppInfo.UserAgent,
        });
        _qrzSession = El(doc, "Key");
        if (string.IsNullOrEmpty(_qrzSession)) throw new Exception("QRZ.com: " + (El(doc, "Error") ?? "accesso non riuscito"));
    }

    private async Task<Dictionary<string, string>?> LookupQrz(string call, bool retry)
    {
        if (_qrzSession == null) await QrzLogin();
        var doc = await PostXml("https://xmldata.qrz.com/xml/current/", new() { ["s"] = _qrzSession!, ["callsign"] = call });
        var err = El(doc, "Error");
        var card = ParseQrz(doc);
        if (card == null)
        {
            if (err != null && (err.Contains("Session") || err.Contains("session")) && retry) { _qrzSession = null; return await LookupQrz(call, false); }
            if (err != null && err.StartsWith("Not found", StringComparison.OrdinalIgnoreCase)) return null;
            if (err != null) throw new Exception("QRZ.com: " + err);
            return null;
        }
        return card;
    }

    /// <summary>Scheda di un nominativo dalla risposta XML di QRZ.com (null se non c'è).</summary>
    public static Dictionary<string, string>? ParseQrz(XDocument doc)
    {
        var cs = doc.Descendants().FirstOrDefault(e => e.Name.LocalName == "Callsign");
        if (cs == null) return null;
        var d = new Dictionary<string, string> { ["source"] = "QRZ.com" };
        void Put(string k, string? v) { if (!string.IsNullOrWhiteSpace(v)) d[k] = v.Trim(); }
        Put("call", El(cs, "call"));
        Put("name", $"{El(cs, "fname")} {El(cs, "name")}".Trim()); Put("nickname", El(cs, "nickname"));
        Put("address", El(cs, "addr1")); Put("qth", El(cs, "addr2")); Put("zip", El(cs, "zip"));
        Put("gridsquare", El(cs, "grid")); Put("country", El(cs, "country")); Put("county", El(cs, "county"));
        Put("state", El(cs, "state")); Put("cqz", El(cs, "cqzone")); Put("ituz", El(cs, "ituzone"));
        Put("lat", El(cs, "lat")); Put("lon", El(cs, "lon")); Put("iota", El(cs, "iota"));
        Put("email", El(cs, "email")); Put("class", El(cs, "class")); Put("born", El(cs, "born")); Put("aliases", El(cs, "aliases"));
        Put("qslmgr", El(cs, "qslmgr")); Put("lotw", El(cs, "lotw")); Put("eqsl", El(cs, "eqsl")); Put("mqsl", El(cs, "mqsl"));
        var img = El(cs, "image");
        if (img != null && img.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) d["image"] = img.Trim();
        return d;
    }

    // Le schede già lette restano in memoria per un'ora: niente richieste ripetute mentre si scrive
    private readonly Dictionary<string, (DateTime At, Dictionary<string, string> Card)> _lookupCache = new();

    private async Task HamQthLogin()
    {
        var doc = await PostXml("https://www.hamqth.com/xml.php", new() { ["u"] = _cfg("lookup.hamqthUser"), ["p"] = _secret("lookup.hamqthPassword") });
        _hamqthSession = El(doc, "session_id");
        if (string.IsNullOrEmpty(_hamqthSession)) throw new Exception("HamQTH: " + (El(doc, "error") ?? "accesso non riuscito"));
    }

    private async Task<Dictionary<string, string>?> LookupHamQth(string call, bool retry)
    {
        if (_hamqthSession == null) await HamQthLogin();
        var doc = await PostXml("https://www.hamqth.com/xml.php", new() { ["id"] = _hamqthSession!, ["callsign"] = call, ["prg"] = "DxStation" });
        var err = El(doc, "error");
        if (err != null)
        {
            if (err.Contains("Session", StringComparison.OrdinalIgnoreCase) && retry) { _hamqthSession = null; return await LookupHamQth(call, false); }
            if (err.Contains("not found", StringComparison.OrdinalIgnoreCase)) return null;
            throw new Exception("HamQTH: " + err);
        }
        var d = new Dictionary<string, string> { ["source"] = "HamQTH" };
        void Put(string k, string? v) { if (!string.IsNullOrWhiteSpace(v)) d[k] = v.Trim(); }
        Put("call", El(doc, "callsign")?.ToUpperInvariant());
        Put("name", El(doc, "adr_name") ?? El(doc, "nick")); Put("nickname", El(doc, "nick")); Put("qth", El(doc, "qth") ?? El(doc, "adr_city")); Put("gridsquare", El(doc, "grid"));
        Put("address", El(doc, "adr_street1")); Put("zip", El(doc, "adr_zip"));
        Put("country", El(doc, "country")); Put("state", El(doc, "us_state")); Put("cqz", El(doc, "cq")); Put("ituz", El(doc, "itu"));
        Put("lat", El(doc, "latitude")); Put("lon", El(doc, "longitude")); Put("iota", El(doc, "iota"));
        Put("email", El(doc, "email")); Put("born", El(doc, "birth_year")); Put("qslmgr", El(doc, "qsl_via"));
        static string? Yn(string? v) => v == null ? null : v.Trim().ToUpperInvariant() switch { "Y" => "1", "N" => "0", _ => null };
        Put("lotw", Yn(El(doc, "lotw"))); Put("eqsl", Yn(El(doc, "eqsl"))); Put("mqsl", Yn(El(doc, "qsl")));
        var pic = El(doc, "picture");
        if (pic != null && pic.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) d["image"] = pic.Trim();
        return d;
    }

    // ================= UPLOAD =================
    /// <summary>Esito di un invio. Fatal: non ritentare finché l'utente non corregge le impostazioni.
    /// Rejected: il servizio rifiuta proprio questo QSO (modo, banda, date...): inutile ritentarlo, si passa al successivo.</summary>
    public sealed record Result(bool Ok, string Message, bool Fatal = false, bool Rejected = false);

    /// <summary>Carica un QSO su un servizio.</summary>
    public async Task<Result> Upload(string service, IReadOnlyDictionary<string, string> q)
    {
        try
        {
            return service switch
            {
                "qrz" => await UploadQrz(q),
                "clublog" => await UploadClubLog(q),
                "hrdlog" => await UploadHrdLog(q),
                "eqsl" => await UploadEqsl(q),
                "lotw" => await UploadLotw([q]),
                _ => new Result(false, "servizio sconosciuto", true),
            };
        }
        catch (TaskCanceledException) { return new Result(false, "tempo scaduto (rete assente?)"); }
        catch (HttpRequestException ex) { return new Result(false, "errore di rete: " + ex.Message); }
        catch (Exception ex) { return new Result(false, ex.Message); }
    }

    private async Task<string> PostForm(string url, Dictionary<string, string> form)
    {
        using var resp = await _http.PostAsync(url, new FormUrlEncodedContent(form));
        var body = await resp.Content.ReadAsStringAsync();
        if (!resp.IsSuccessStatusCode && body.Length == 0) resp.EnsureSuccessStatusCode();
        return body;
    }

    private static Dictionary<string, string> ParseKv(string body) =>
        body.Split('&').Select(p => p.Split('=', 2)).Where(p => p.Length == 2)
            .GroupBy(p => p[0].Trim().ToUpperInvariant()).ToDictionary(g => g.Key, g => WebUtility.UrlDecode(g.First()[1]).Trim());

    private async Task<Result> UploadQrz(IReadOnlyDictionary<string, string> q)
    {
        var key = _secret("qrz.apiKey");
        if (key.Length == 0) return new Result(false, "chiave API del logbook QRZ mancante", true);
        var kv = ParseKv(await PostForm("https://logbook.qrz.com/api", new() { ["KEY"] = key, ["ACTION"] = "INSERT", ["ADIF"] = UploadRecord(q) }));
        var res = kv.GetValueOrDefault("RESULT", "");
        var reason = kv.GetValueOrDefault("REASON", "");
        if (res is "OK" or "REPLACE") return new Result(true, "OK");
        if (reason.Contains("duplicate", StringComparison.OrdinalIgnoreCase)) return new Result(true, "già presente");
        if (res == "AUTH" || kv.GetValueOrDefault("STATUS") == "AUTH" || reason.Contains("invalid api key", StringComparison.OrdinalIgnoreCase))
            return new Result(false, "QRZ: chiave API non valida o abbonamento mancante", true);
        if (reason.Length > 0) return new Result(false, $"QRZ: {reason} ({Who(q)})", Rejected: true); // date, nominativo, banda o modo non accettati
        return new Result(false, "QRZ: risposta inattesa");
    }

    public async Task<Result> TestQrzLogbook()
    {
        var key = _secret("qrz.apiKey");
        if (key.Length == 0) return new Result(false, "chiave API mancante");
        var kv = ParseKv(await PostForm("https://logbook.qrz.com/api", new() { ["KEY"] = key, ["ACTION"] = "STATUS" }));
        return kv.GetValueOrDefault("RESULT") == "OK"
            ? new Result(true, $"Logbook di {kv.GetValueOrDefault("CALLSIGN", "?")}: {kv.GetValueOrDefault("COUNT", "?")} QSO")
            : new Result(false, kv.GetValueOrDefault("REASON", "chiave non valida"));
    }

    /// <summary>Il QSO in breve, per i messaggi d'errore: nominativo, data, banda e modo.</summary>
    private static string Who(IReadOnlyDictionary<string, string> q) =>
        $"{q.GetValueOrDefault("call", "?")} {q.GetValueOrDefault("qso_date", "")} {q.GetValueOrDefault("band", "")} {Db.DisplayMode(q)}".Trim();

    private static string Snip(string body)
    {
        var t = Regex.Replace(body, "<[^>]+>", " ");
        t = Regex.Replace(t, @"\s+", " ").Trim();
        return t.Length > 160 ? t[..160] + "…" : t.Length == 0 ? "risposta vuota" : t;
    }

    // ---------- QRZ.com: scarico del logbook ----------
    public sealed record QrzPage(List<Dictionary<string, string>> Records, int Count, string Error);

    /// <summary>Legge una risposta FETCH del logbook QRZ: RESULT=..&COUNT=..&ADIF=... con l'ADIF scritto in entità HTML.</summary>
    public static QrzPage ParseQrzFetch(string body)
    {
        int at = body.IndexOf("ADIF=", StringComparison.Ordinal);
        var head = ParseKv(at >= 0 ? body[..at] : body);
        int.TryParse(head.GetValueOrDefault("COUNT", "0"), out var count);
        var res = head.GetValueOrDefault("RESULT", "");
        if (res == "AUTH" || head.GetValueOrDefault("STATUS") == "AUTH") return new([], 0, "chiave API non valida o abbonamento mancante");
        if (res == "FAIL")
        {
            var why = head.GetValueOrDefault("REASON", "");
            // nessun QSO che corrisponde: non è un errore
            return why.Length == 0 || why.Contains("no log entries", StringComparison.OrdinalIgnoreCase) || why.Contains("not found", StringComparison.OrdinalIgnoreCase)
                ? new([], 0, "") : new([], 0, why);
        }
        if (at < 0) return new([], count, res == "OK" ? "" : "risposta inattesa");
        var adif = body[(at + 5)..];
        if (adif.Contains("%3C", StringComparison.OrdinalIgnoreCase) && !adif.Contains('<')) adif = WebUtility.UrlDecode(adif);
        adif = WebUtility.HtmlDecode(adif);
        return new(Adif.Parse(adif).Records, count, "");
    }

    /// <summary>Scarica dal logbook QRZ i QSO modificati dalla data indicata (yyyy-MM-dd), 250 alla volta.</summary>
    public async Task<List<Dictionary<string, string>>> DownloadQrz(string since, Action<int>? progress = null)
    {
        var key = _secret("qrz.apiKey");
        if (key.Length == 0) throw new Exception("chiave API del logbook QRZ mancante");
        var all = new List<Dictionary<string, string>>();
        long after = 0;
        for (int page = 0; page < 400; page++)
        {
            var opt = $"MAX:250,AFTERLOGID:{after}" + (since.Length > 0 ? $",MODSINCE:{since}" : "");
            using var resp = await _http.PostAsync("https://logbook.qrz.com/api", new FormUrlEncodedContent(new Dictionary<string, string> { ["KEY"] = key, ["ACTION"] = "FETCH", ["OPTION"] = opt }));
            var body = await resp.Content.ReadAsStringAsync();
            if (!resp.IsSuccessStatusCode && body.Length == 0) resp.EnsureSuccessStatusCode();
            var r = ParseQrzFetch(body);
            if (r.Error.Length > 0) throw new Exception("QRZ: " + r.Error);
            all.AddRange(r.Records);
            progress?.Invoke(all.Count);
            long max = r.Records.Select(x => long.TryParse(x.GetValueOrDefault("app_qrzlog_logid"), out var id) ? id : 0).DefaultIfEmpty(0).Max();
            if (r.Records.Count < 250 || max < after) break;
            after = max + 1;
            await Task.Delay(500);
        }
        return all;
    }

    // ---------- Club Log: API REST con il token personale (clublog.org → Settings → API) ----------
    public static string ClubLogBase { get; set; } = "https://clublog.org/api/v1/";
    public string ClubLogCall => (_cfg("clublog.callsign").Trim().Length > 0 ? _cfg("clublog.callsign") : _cfg("callsign")).Trim().ToUpperInvariant();

    private HttpRequestMessage ClubLogReq(HttpMethod m, string path, string? json = null)
    {
        var r = new HttpRequestMessage(m, ClubLogBase + path);
        r.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", _secret("clublog.token").Trim());
        // Club Log vuole nome e versione del programma e, tra parentesi, il nominativo di chi usa il token
        r.Headers.TryAddWithoutValidation("User-Agent", $"{AppInfo.UserAgent} ({ClubLogCall})");
        if (json != null) r.Content = new StringContent(json, Encoding.UTF8, "application/json");
        return r;
    }

    private static string ClubLogMsg(string body)
    {
        try { var j = JsonNode.Parse(body); var m = (j?["error"]?["message"] ?? j?["message"])?.ToString(); if (!string.IsNullOrWhiteSpace(m)) return m.Trim(); } catch { }
        return Snip(body);
    }

    /// <summary>Esito di una risposta di errore di Club Log; null se è andata bene.</summary>
    public static Result? ClubLogFail(int code, string body, string who = "") => code switch
    {
        >= 200 and < 300 => null,
        401 => new Result(false, "Club Log: token non valido o revocato. Creane uno nuovo su clublog.org (Settings → API) e scrivilo nelle impostazioni", true),
        403 => new Result(false, "Club Log: accesso negato (" + ClubLogMsg(body) + "). Il nominativo deve appartenere all'account del token", true),
        404 => new Result(false, "Club Log: log non trovato per questo nominativo (" + ClubLogMsg(body) + ")", true),
        422 => new Result(false, "Club Log ha rifiutato il QSO" + (who.Length > 0 ? " " + who : "") + ": " + ClubLogMsg(body), Rejected: who.Length > 0),
        429 => new Result(false, "Club Log: troppe richieste, si riprova più tardi"),
        444 => new Result(false, "Club Log ha chiuso la connessione per troppe richieste", true),
        _ => new Result(false, $"Club Log: errore {code} {ClubLogMsg(body)}"),
    };

    private string? ClubLogMissing() =>
        _secret("clublog.token").Trim().Length == 0 ? "token API di Club Log mancante: crealo su clublog.org (Settings → API)" :
        ClubLogCall.Length == 0 ? "nominativo per Club Log mancante" : null;

    private static Result ClubLogItem(JsonNode? j, string who)
    {
        var st = j?["status"]?.ToString() ?? "";
        var msg = (j?["message"] ?? j?["error"]?["message"])?.ToString() ?? "";
        var warn = j?["warning"]?.ToString() ?? "";
        return st switch
        {
            "created" => new Result(true, warn.Length > 0 ? "OK (" + warn + ")" : "OK"),
            "updated" => new Result(true, "aggiornato"),
            "duplicate" => new Result(true, "già presente"),
            "rejected" => new Result(false, $"Club Log ha rifiutato il QSO {who}: {(msg.Length > 0 ? msg : "dati non validi")}", Rejected: true),
            _ => new Result(false, "Club Log: risposta inattesa " + (j?.ToJsonString() ?? "")),
        };
    }

    private object ClubLogQso(IReadOnlyDictionary<string, string> q) => new { call = ClubLogCall, adif = UploadRecord(q) };

    private async Task<Result> UploadClubLog(IReadOnlyDictionary<string, string> q)
    {
        if (ClubLogMissing() is { } miss) return new Result(false, miss, true);
        using var resp = await _http.SendAsync(ClubLogReq(HttpMethod.Post, "qso", System.Text.Json.JsonSerializer.Serialize(ClubLogQso(q))));
        var body = await resp.Content.ReadAsStringAsync();
        if (ClubLogFail((int)resp.StatusCode, body, Who(q)) is { } fail) return fail;
        try { return ClubLogItem(JsonNode.Parse(body), Who(q)); } catch { return new Result(true, "OK"); }
    }

    /// <summary>Carica fino a 100 QSO in una sola richiesta: un esito per QSO, nello stesso ordine.</summary>
    public async Task<List<Result>> UploadClubLogBatch(IReadOnlyList<IReadOnlyDictionary<string, string>> qs)
    {
        List<Result> All(Result r) => qs.Select(_ => r).ToList();
        try
        {
            if (ClubLogMissing() is { } miss) return All(new Result(false, miss, true));
            using var resp = await _http.SendAsync(ClubLogReq(HttpMethod.Post, "qso/batch", System.Text.Json.JsonSerializer.Serialize(new { qsos = qs.Select(ClubLogQso).ToList() })));
            var body = await resp.Content.ReadAsStringAsync();
            if (ClubLogFail((int)resp.StatusCode, body) is { } fail) return All(fail);
            var res = JsonNode.Parse(body)?["results"] as JsonArray ?? [];
            return qs.Select((q, i) => i < res.Count ? ClubLogItem(res[i], Who(q)) : new Result(false, "Club Log: nessun esito per questo QSO")).ToList();
        }
        catch (TaskCanceledException) { return All(new Result(false, "tempo scaduto (rete assente?)")); }
        catch (HttpRequestException ex) { return All(new Result(false, "errore di rete: " + ex.Message)); }
        catch (Exception ex) { return All(new Result(false, "Club Log: " + ex.Message)); }
    }

    /// <summary>Legge un elenco di Club Log pagina per pagina (fino a 5000 righe per pagina).</summary>
    private async Task<List<JsonNode>> ClubLogList(string what, string key, string since)
    {
        if (ClubLogMissing() is { } miss) throw new Exception(miss);
        var all = new List<JsonNode>(); string? cursor = null;
        for (int page = 0; page < 40; page++)
        {
            var url = $"logs/{Uri.EscapeDataString(ClubLogCall)}/{what}?limit=5000" + (since.Length > 0 ? "&since=" + since : "") + (cursor != null ? "&cursor=" + Uri.EscapeDataString(cursor) : "");
            using var resp = await _http.SendAsync(ClubLogReq(HttpMethod.Get, url));
            var body = await resp.Content.ReadAsStringAsync();
            if (ClubLogFail((int)resp.StatusCode, body) is { } fail) throw new Exception(fail.Message);
            var j = JsonNode.Parse(body);
            foreach (var r in j?[key] as JsonArray ?? []) if (r != null) all.Add(r);
            cursor = j?["next_cursor"]?.ToString();
            if (string.IsNullOrEmpty(cursor)) break;
            await Task.Delay(1100); // al massimo 60 richieste al minuto
        }
        return all;
    }

    /// <summary>Una riga di Club Log (dxcall, qsodate, band, mode…) come QSO ADIF, per cercarla nel log.</summary>
    public static Dictionary<string, string> ClubLogRow(JsonNode r)
    {
        var d = new Dictionary<string, string> { ["call"] = (r["dxcall"]?.ToString() ?? "").Trim().ToUpperInvariant() };
        if (DateTime.TryParse(r["qsodate"]?.ToString(), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var t))
        { d["qso_date"] = t.ToString("yyyyMMdd"); d["time_on"] = t.ToString("HHmmss"); }
        var b = (r["band"]?.ToString() ?? "").Trim().ToLowerInvariant();
        d["band"] = b.Length == 0 || b.EndsWith('m') ? b : b == "0.7" ? "70cm" : b == "0.23" ? "23cm" : b + "m";
        var (m, s) = Geo.AdifMode(r["mode"]?.ToString() ?? ""); d["mode"] = m; if (s.Length > 0) d["submode"] = s;
        if (r["qsoid"] != null) d["app_clublog_qsoid"] = r["qsoid"]!.ToString();
        if (r["lotw"] != null) d["app_clublog_lotw"] = r["lotw"]!.ToString();
        return d;
    }

    /// <summary>QSO presenti su Club Log, QSO confermati da LoTW secondo Club Log, QSO abbinati al log dell'altra stazione.</summary>
    public async Task<(List<Dictionary<string, string>> Qsos, List<Dictionary<string, string>> Lotw, List<Dictionary<string, string>> Matches)> DownloadClubLog(string since)
    {
        var qsos = (await ClubLogList("qsos", "qsos", "")).Select(ClubLogRow).ToList();
        await Task.Delay(1100);
        var lotw = (await ClubLogList("lotw-state", "qsos", since)).Select(ClubLogRow).Where(r => r.GetValueOrDefault("app_clublog_lotw") is "C" or "G").ToList();
        await Task.Delay(1100);
        var matches = (await ClubLogList("matches", "matches", since)).Select(ClubLogRow).ToList();
        return (qsos, lotw, matches);
    }

    public async Task<Result> TestClubLog()
    {
        if (ClubLogMissing() is { } miss) return new Result(false, miss);
        using var resp = await _http.SendAsync(ClubLogReq(HttpMethod.Get, $"logs/{Uri.EscapeDataString(ClubLogCall)}/qsos?limit=1"));
        var body = await resp.Content.ReadAsStringAsync();
        return ClubLogFail((int)resp.StatusCode, body) is { } f ? new Result(false, f.Message) : new Result(true, $"Token valido: accesso al log di {ClubLogCall} su Club Log");
    }

    private async Task<Result> UploadHrdLog(IReadOnlyDictionary<string, string> q)
    {
        var code = _secret("hrdlog.code");
        if (code.Length == 0) return new Result(false, "codice di upload HRDLog mancante", true);
        var body = await PostForm("https://robot.hrdlog.net/NewEntry.aspx", new()
        {
            ["Callsign"] = _cfg("hrdlog.callsign").Length > 0 ? _cfg("hrdlog.callsign") : _cfg("callsign"),
            ["Code"] = code, ["App"] = "DxStation", ["ADIFData"] = UploadRecord(q),
        });
        return HrdLogResult(body, Who(q));
    }

    /// <summary>Risposta XML di robot.hrdlog.net: &lt;insert&gt;1 inserito, &lt;insert&gt;0 già presente, &lt;error&gt; altrimenti.</summary>
    public static Result HrdLogResult(string body, string who = "")
    {
        if (Regex.IsMatch(body, @"<insert>\s*[1-9]", RegexOptions.IgnoreCase)) return new Result(true, "OK");
        var m = Regex.Match(body, "<error>(.*?)</error>", RegexOptions.IgnoreCase | RegexOptions.Singleline);
        var err = m.Success ? Regex.Replace(m.Groups[1].Value, @"\s+", " ").Trim() : "";
        if (err.Length == 0 && Regex.IsMatch(body, @"<insert>\s*0", RegexOptions.IgnoreCase)) return new Result(true, "già presente");
        if (err.Contains("exist", StringComparison.OrdinalIgnoreCase) || err.Contains("duplicat", StringComparison.OrdinalIgnoreCase)) return new Result(true, "già presente");
        if (Regex.IsMatch(err, "unknown user|invalid token|invalid code|wrong code|not authori", RegexOptions.IgnoreCase))
            return new Result(false, "HRDLog: nominativo o codice di upload errati (" + err + ")", true);
        if (err.Length > 0) return new Result(false, $"HRDLog: {err}" + (who.Length > 0 ? $" ({who})" : ""), Rejected: true);
        return new Result(false, "HRDLog: risposta inattesa: " + Snip(body));
    }

    private async Task<Result> UploadEqsl(IReadOnlyDictionary<string, string> q)
    {
        var pwd = _secret("eqsl.password");
        if (pwd.Length == 0) return new Result(false, "password eQSL mancante", true);
        if (_cfg("eqsl.user").Length == 0) return new Result(false, "utente eQSL mancante", true);
        var rec = UploadRecord(q);
        // il QTH Nickname va dentro il record ADIF: eQSL lo usa per scegliere il profilo (luogo e date) dell'account
        if (_cfg("eqsl.qthNickname") is { Length: > 0 } nick) rec = rec[..^5] + Adif.Field("app_eqsl_qth_nickname", nick) + "<EOR>";
        var adif = "DxStation <ADIF_VER:5>3.1.4 <PROGRAMID:9>DxStation <EOH>\r\n" + rec;
        var form = new Dictionary<string, string> { ["ADIFData"] = adif, ["EQSL_USER"] = _cfg("eqsl.user"), ["EQSL_PSWD"] = pwd };
        return EqslResult(await PostForm("https://www.eqsl.cc/qslcard/importADIF.cfm", form), Who(q));
    }

    /// <summary>Risposta di importADIF.cfm: "Result: 1 out of 1 records added", Warning per i duplicati, Error per i QSO rifiutati.</summary>
    public static Result EqslResult(string body, string who = "")
    {
        if (Regex.IsMatch(body, @"Result:\s*1 out of 1", RegexOptions.IgnoreCase)) return new Result(true, "OK");
        if (body.Contains("Duplicate", StringComparison.OrdinalIgnoreCase)) return new Result(true, "già presente");
        if (body.Contains("No match on eQSL_User", StringComparison.OrdinalIgnoreCase))
            return new Result(false, "eQSL: utente, password o QTH Nickname errati (attenzione a maiuscole e minuscole)", true);
        var m = Regex.Match(body, @"(Error|Warning):\s*([^<\r\n]+)", RegexOptions.IgnoreCase);
        if (m.Success)
        {
            var why = m.Groups[2].Value.Trim();
            if (Regex.IsMatch(why, "password|user|account|login", RegexOptions.IgnoreCase) && !Regex.IsMatch(why, "Bad |date", RegexOptions.IgnoreCase))
                return new Result(false, "eQSL: " + why, true);
            return new Result(false, "eQSL ha rifiutato il QSO: " + why, Rejected: true); // es. "Bad Mode", data fuori dal profilo QTH
        }
        return new Result(false, "eQSL: risposta inattesa: " + Snip(body));
    }

    // ---------- LoTW tramite TQSL ----------
    public string? FindTqsl()
    {
        var custom = _cfg("lotw.tqslPath");
        string[] cands =
        [
            custom,
            "/Applications/TrustedQSL/tqsl.app/Contents/MacOS/tqsl",
            "/Applications/tqsl.app/Contents/MacOS/tqsl",
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "TrustedQSL", "tqsl.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "TrustedQSL", "tqsl.exe"),
        ];
        return cands.FirstOrDefault(p => !string.IsNullOrWhiteSpace(p) && File.Exists(p));
    }

    public async Task<Result> UploadLotw(IReadOnlyList<IReadOnlyDictionary<string, string>> qsos)
    {
        var tqsl = FindTqsl();
        if (tqsl == null) return new Result(false, "TQSL non trovato: installalo da arrl.org/tqsl o indica il percorso nelle impostazioni", true);
        var loc = _cfg("lotw.location");
        if (loc.Length == 0) return new Result(false, "Station Location di TQSL non indicata nelle impostazioni", true);
        var tmp = Path.Combine(Path.GetTempPath(), $"dxstation_lotw_{Guid.NewGuid():N}.adi");
        try
        {
            await File.WriteAllTextAsync(tmp, "DxStation <ADIF_VER:5>3.1.4 <EOH>\r\n" + string.Join("\r\n", qsos.Select(UploadRecord)));
            var psi = new ProcessStartInfo(tqsl)
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, RedirectStandardOutput = true,
            };
            foreach (var a in new[] { "-d", "-u", "-a", "compliant", "-x", "-l", loc, tmp }) psi.ArgumentList.Add(a);
            using var p = Process.Start(psi)!;
            var errTask = p.StandardError.ReadToEndAsync();
            var outTask = p.StandardOutput.ReadToEndAsync();
            using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(3));
            try { await p.WaitForExitAsync(cts.Token); }
            catch (OperationCanceledException) { try { p.Kill(true); } catch { } return new Result(false, "TQSL non ha risposto entro 3 minuti"); }
            var text = ((await errTask) + "\n" + (await outTask)).Trim();
            var lastLine = text.Split('\n', StringSplitOptions.RemoveEmptyEntries).LastOrDefault()?.Trim() ?? "";
            return p.ExitCode switch
            {
                0 => new Result(true, "OK"),
                8 => new Result(true, "già caricati in precedenza"),
                9 => new Result(true, "caricati (alcuni erano duplicati o fuori dalle date del certificato)"),
                1 => new Result(false, "TQSL: operazione annullata", true),
                2 => new Result(false, "LoTW ha rifiutato il file: " + lastLine, true),
                3 => new Result(false, "LoTW: risposta inattesa dal server. " + lastLine),
                4 => new Result(false, "TQSL: errore. " + lastLine, true),
                5 => new Result(false, "TQSL: errore interno. " + lastLine, true),
                6 => new Result(false, "TQSL: impossibile leggere il file. " + lastLine, true),
                10 => new Result(false, "TQSL: parametri non validi (controlla il nome della Station Location). " + lastLine, true),
                11 => new Result(false, "LoTW non raggiungibile (rete assente?)"),
                var c => new Result(false, $"TQSL: codice {c}. {lastLine}"),
            };
        }
        finally { try { File.Delete(tmp); } catch { } }
    }

    // ================= DOWNLOAD CONFERME =================
    /// <summary>Scarica da LoTW le conferme ricevute dalla data indicata (yyyy-MM-dd).</summary>
    public async Task<List<Dictionary<string, string>>> DownloadLotw(string since)
    {
        var user = _cfg("lotw.user"); var pwd = _secret("lotw.password");
        if (user.Length == 0 || pwd.Length == 0) throw new Exception("utente o password LoTW mancanti");
        var url = "https://lotw.arrl.org/lotwuser/lotwreport.adi?login=" + Uri.EscapeDataString(user) +
                  "&password=" + Uri.EscapeDataString(pwd) + "&qso_query=1&qso_qsl=yes&qso_qsldetail=yes&qso_qslsince=" + since;
        using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd(AppInfo.UserAgent);
        var body = await http.GetStringAsync(url);
        if (!body.Contains("<eoh>", StringComparison.OrdinalIgnoreCase))
            throw new Exception(body.Contains("password", StringComparison.OrdinalIgnoreCase) ? "LoTW: utente o password errati" : "LoTW: risposta inattesa");
        return Adif.Parse(body).Records;
    }

    /// <summary>Scarica l'inbox di eQSL (conferme ricevute) dalla data indicata (yyyyMMdd).</summary>
    public async Task<List<Dictionary<string, string>>> DownloadEqsl(string since)
    {
        var user = _cfg("eqsl.user"); var pwd = _secret("eqsl.password");
        if (user.Length == 0 || pwd.Length == 0) throw new Exception("utente o password eQSL mancanti");
        var form = new Dictionary<string, string> { ["UserName"] = user, ["Password"] = pwd };
        if (since.Length > 0) form["RcvdSince"] = since;
        if (_cfg("eqsl.qthNickname").Length > 0) form["QTHNickname"] = _cfg("eqsl.qthNickname");
        var page = await PostForm("https://www.eqsl.cc/qslcard/DownloadInBox.cfm", form);
        if (page.Contains("You have no log entries", StringComparison.OrdinalIgnoreCase)) return new();
        var m = Regex.Match(page, "href=\"([^\"]+\\.adi)\"", RegexOptions.IgnoreCase);
        if (!m.Success)
            throw new Exception(page.Contains("Error", StringComparison.OrdinalIgnoreCase) ? "eQSL: accesso non riuscito (utente o password?)" : "eQSL: risposta inattesa");
        var link = new Uri(new Uri("https://www.eqsl.cc/qslcard/"), m.Groups[1].Value);
        return Adif.Parse(await _http.GetStringAsync(link)).Records;
    }

    // ================= PSK REPORTER =================
    public sealed record PskReport(string Call, string Grid, double FreqMHz, string Mode, int? Snr, long Time, string Country);

    /// <summary>Legge la risposta XML di retrieve.pskreporter.info (elementi receptionReport).</summary>
    public static List<PskReport> ParsePskReporter(string xml)
    {
        var list = new List<PskReport>();
        var doc = XDocument.Parse(xml);
        foreach (var e in doc.Descendants().Where(x => x.Name.LocalName == "receptionReport"))
        {
            string A(string name) => e.Attributes().FirstOrDefault(a => a.Name.LocalName.Equals(name, StringComparison.OrdinalIgnoreCase))?.Value ?? "";
            var call = A("receiverCallsign").Trim().ToUpperInvariant();
            if (call.Length == 0) continue;
            list.Add(new PskReport(call, A("receiverLocator").Trim(), Geo.ParseDouble(A("frequency")) / 1e6, A("mode").Trim().ToUpperInvariant(),
                int.TryParse(A("sNR"), out var snr) ? snr : null, long.TryParse(A("flowStartSeconds"), out var t) ? t : 0, A("receiverDXCC").Trim()));
        }
        return list;
    }

    /// <summary>Chi ha ricevuto il nominativo indicato negli ultimi <paramref name="seconds"/> secondi (massimo 24 ore).</summary>
    public async Task<List<PskReport>> PskReporter(string callsign, int seconds)
    {
        var url = "https://retrieve.pskreporter.info/query?senderCallsign=" + Uri.EscapeDataString(callsign) +
                  $"&flowStartSeconds=-{Math.Clamp(seconds, 300, 86400)}&rronly=1&noactive=1&rptlimit=3000";
        using var resp = await _http.GetAsync(url);
        if ((int)resp.StatusCode is 429 or 503) throw new Exception("PSK Reporter è occupato o ha limitato le richieste: riprova tra qualche minuto");
        resp.EnsureSuccessStatusCode();
        return ParsePskReporter(await resp.Content.ReadAsStringAsync());
    }

    public sealed record SolarData(string Sfi, string A, string K);

    /// <summary>Legge il bollettino geofisico WWV del NOAA (flusso solare, indici A e K).</summary>
    public static SolarData? ParseWwv(string s)
    {
        var f = Regex.Match(s, @"Solar flux (\d+)"); var a = Regex.Match(s, @"A-index (\d+)"); var k = Regex.Match(s, @"K-index at .*? was (\d+(?:\.\d+)?)", RegexOptions.Singleline);
        return f.Success || a.Success || k.Success ? new SolarData(f.Groups[1].Value, a.Groups[1].Value, k.Success ? Math.Round(Geo.ParseDouble(k.Groups[1].Value), MidpointRounding.AwayFromZero).ToString(CultureInfo.InvariantCulture) : "") : null; // in ADIF K è un intero
    }

    /// <summary>Indirizzo del bollettino solare; vuoto = non interrogare (nelle prove).</summary>
    public static string SolarUrl { get; set; } = "https://services.swpc.noaa.gov/text/wwv.txt";
    private (DateTime At, SolarData? Data) _solar;
    public async Task<SolarData?> Solar()
    {
        if (SolarUrl.Length == 0) return null;
        if ((DateTime.UtcNow - _solar.At).TotalMinutes < (_solar.Data == null ? 10 : 60)) return _solar.Data;
        _solar = (DateTime.UtcNow, null); // anche un errore vale qualche minuto: niente richieste a raffica
        return (_solar = (DateTime.UtcNow, ParseWwv(await _http.GetStringAsync(SolarUrl)))).Data;
    }

    /// <summary>Dati solari e condizioni di propagazione di N0NBH (hamqsl.com): valori, bande HF di giorno e di notte, VHF.</summary>
    public sealed record HamQsl(DateTime Updated, Dictionary<string, string> Values, List<(string Band, string Day, string Night)> Bands, List<(string Name, string Where, string Cond)> Vhf);
    /// <summary>Indirizzo del file XML di hamqsl.com; vuoto = non interrogare (nelle prove).</summary>
    public static string HamQslUrl { get; set; } = "https://www.hamqsl.com/solarxml.php";
    private (DateTime At, HamQsl? Data) _hamqsl;

    /// <summary>Legge solarxml.php di hamqsl.com. Null se il file non è quello atteso.</summary>
    public static HamQsl? ParseHamQsl(string xml)
    {
        XElement? d;
        try { d = XDocument.Parse(xml).Root?.Element("solardata"); } catch { return null; }
        if (d == null) return null;
        // «28 Dec 2026 1101 GMT»
        var up = DateTime.TryParseExact(Regex.Replace(d.Element("updated")?.Value.Trim() ?? "", @"\s+", " ").Replace(" GMT", ""), "d MMM yyyy HHmm", CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var u) ? u : DateTime.MinValue;
        var values = d.Elements().Where(e => !e.HasElements).ToDictionary(e => e.Name.LocalName, e => e.Value.Trim());
        var bands = new List<(string, string, string)>();
        foreach (var g in (d.Element("calculatedconditions")?.Elements("band") ?? []).GroupBy(e => (string?)e.Attribute("name") ?? ""))
            bands.Add((g.Key, g.FirstOrDefault(e => (string?)e.Attribute("time") == "day")?.Value.Trim() ?? "", g.FirstOrDefault(e => (string?)e.Attribute("time") == "night")?.Value.Trim() ?? ""));
        var vhf = (d.Element("calculatedvhfconditions")?.Elements("phenomenon") ?? []).Select(e => ((string?)e.Attribute("name") ?? "", (string?)e.Attribute("location") ?? "", e.Value.Trim())).ToList();
        return values.Count == 0 ? null : new HamQsl(up, values, bands, vhf);
    }

    /// <summary>Dati di hamqsl.com, al più una richiesta ogni 15 minuti (il sito si aggiorna più di rado).</summary>
    public async Task<HamQsl?> HamQslNow()
    {
        if (HamQslUrl.Length == 0) return null;
        if ((DateTime.UtcNow - _hamqsl.At).TotalMinutes < (_hamqsl.Data == null ? 5 : 15)) return _hamqsl.Data;
        var was = _hamqsl.Data; _hamqsl = (DateTime.UtcNow, was); // anche un errore vale qualche minuto: niente richieste a raffica
        try { return (_hamqsl = (DateTime.UtcNow, ParseHamQsl(await _http.GetStringAsync(HamQslUrl)) ?? was)).Data; }
        catch { return was; }
    }

    /// <summary>Kp da hamqsl.com, se il dato ha meno di sei ore (il K si misura ogni tre).</summary>
    public static KpData? KpFromHamQsl(HamQsl? h, DateTime now) =>
        h != null && (now - h.Updated).TotalHours < 6 && h.Values.TryGetValue("kindex", out var k) && double.TryParse(k, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && v is >= 0 and <= 9
            ? new(v, h.Updated.ToString("HH:mm"), "hamqsl.com (N0NBH)") : null;

    /// <summary>Indice geomagnetico planetario (0-9): da hamqsl.com, altrimenti la stima del NOAA minuto per minuto.</summary>
    public sealed record KpData(double Kp, string Time, string Source = "NOAA");
    public static string KpUrl { get; set; } = "https://services.swpc.noaa.gov/json/planetary_k_index_1m.json";
    private (DateTime At, KpData? Data) _kp;

    public static KpData? ParseKp(string json, DateTime now)
    {
        foreach (var x in (JsonNode.Parse(json) as JsonArray ?? []).Reverse())
            if (x?["estimated_kp"] is JsonValue k && Geo.ParseDouble(k.ToString()) is >= 0 and <= 9 and var v && DateTime.TryParse(x["time_tag"]?.ToString(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var t))
                return (now - t).TotalHours < 3 ? new(v, t.ToString("HH:mm")) : null; // un dato vecchio non è il Kp attuale
        return null;
    }

    public async Task<KpData?> KpNow()
    {
        if (KpFromHamQsl(await HamQslNow(), DateTime.UtcNow) is { } h) return h;
        if (KpUrl.Length == 0) return null;
        if ((DateTime.UtcNow - _kp.At).TotalMinutes < 4.5) return _kp.Data;
        _kp = (DateTime.UtcNow, null); // una richiesta ogni cinque minuti, anche se va male
        return (_kp = (DateTime.UtcNow, ParseKp(await _http.GetStringAsync(KpUrl), DateTime.UtcNow))).Data;
    }

    public async Task<string> DownloadCty() =>
        await _http.GetStringAsync("https://www.country-files.com/cty/cty.csv");

    public async Task<Result> TestLookup()
    {
        _qrzSession = null; _hamqthSession = null;
        switch (_cfg("lookup.provider"))
        {
            case "qrz": await QrzLogin(); return new Result(true, "Accesso a QRZ.com riuscito");
            case "hamqth": await HamQthLogin(); return new Result(true, "Accesso a HamQTH riuscito");
            default: return new Result(false, "nessun servizio di lookup selezionato");
        }
    }
}
