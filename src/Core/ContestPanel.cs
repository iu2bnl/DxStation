using DxStation.Core.Dx;
using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;

namespace DxStation.Core;

/// <summary>Contest: sessione, controllo del nominativo, punteggio, registrazione dei QSO e file Cabrillo.</summary>
public sealed partial class Backend
{
    private ContestScore? _ct; private string _ctKey = ""; private readonly object _ctLock = new();
    private bool ContestOn => CfgBool("contest.on") && Cfg("contest.name").Trim().Length > 0;

    private ContestRule Rule() => ContestRules.ById(Cfg("contest.id")) ??
        ContestRules.Generic(Cfg("contest.name").Trim(), Math.Max(0, CfgInt("contest.pts", 1)), Cfg("contest.mult"), Cfg("contest.scope"), "", Cfg("contest.dupeMode") != "false");

    /// <summary>La parte fissa dello scambio: quella scritta, oppure quella che si ricava dai dati della stazione.</summary>
    private string MyExch(ContestRule r)
    {
        var x = Cfg("contest.exch").Trim().ToUpperInvariant(); if (x.Length > 0) return x;
        var me = _cty.Lookup(Cfg("callsign"));
        return r.Sent switch
        {
            "cq" => me?.Cq.ToString("00") ?? "", "itu" => me?.Itu.ToString("00") ?? "", "prov" => Cfg("myState").Trim().ToUpperInvariant(), "pwr" => Cfg("power").Trim(),
            "grid" or "nr grid" => Cfg("grid").Trim().ToUpperInvariant() is { Length: >= 6 } g ? g[..6] : Cfg("grid").Trim().ToUpperInvariant(), _ => "",
        };
    }
    private static bool IsSerial(ContestRule r) => r.Sent.StartsWith("nr");

    private ContestScore Contest()
    {
        lock (_ctLock)
        {
            var r = Rule(); var key = string.Join('|', _settings["contest"]?.ToJsonString(), Cfg("callsign"), Cfg("grid"), Cfg("myState"), Cfg("power"), Interlocked.Read(ref _logVer));
            if (_ct != null && key == _ctKey) return _ct;
            var s = new ContestScore(r, _cty, Cfg("callsign"), MyExch(r), Cfg("grid"));
            foreach (var q in _db.ContestQsos(Cfg("contest.name").Trim(), Cfg("contest.since"))) s.Add(q);
            _ct = s; _ctKey = key; return s;
        }
    }

    private int NextNr(ContestScore s)
    {
        int last = s.Rows.Count == 0 ? 0 : s.Rows.Max(r => int.TryParse(r.Q.GetValueOrDefault("stx", ""), out var n) ? n : 0);
        return last > 0 ? last + 1 : Math.Max(1, CfgInt("contest.start", 1));
    }

    private static object MultOut((string Type, string Key) m) => new { type = m.Type, key = m.Key };

    private object ContestState(JsonNode? a)
    {
        var s = Contest(); var r = s.Rule; var now = DateTime.UtcNow; int next = NextNr(s); var call = S(a, "call").Trim();
        bool dupe = call.Length > 2 && s.Check(call, S(a, "band"), S(a, "mode"), "").Dupe;
        var bandOrder = BandOrder.ToList();
        int In(double min) => s.Rows.Count(x => !x.Dupe && (now - x.At).TotalMinutes <= min && x.At <= now.AddMinutes(2));
        var good = s.Rows.Where(x => !x.Dupe).ToList();
        double rate10 = 0; var last10 = good.TakeLast(10).ToList(); if (last10.Count == 10) rate10 = 600 / Math.Max(1, (now - last10[0].At).TotalMinutes);
        return new
        {
            settings = _settings["contest"], on = ContestOn, next, dupe, count = (long)s.Rows.Count, serial = IsSerial(r), exch = MyExch(r),
            rule = new { id = r.Id, name = r.Id.Length > 0 ? r.Name : Cfg("contest.name"), bands = r.Bands, kinds = r.Kinds, note = r.Note, scope = r.Scope.ToString().ToLowerInvariant() },
            score = s.Score, points = s.Points, dupes = s.Dupes, mults = s.Mults.Count, qsos = good.Count, bad = good.Count(x => x.Problem.Length > 0),
            rate10 = (int)Math.Round(rate10), rate60 = In(60),
            types = s.Mults.Select(m => m.Type).Distinct().ToList(),
            bands = s.Rows.GroupBy(x => x.Band).OrderBy(g => bandOrder.IndexOf(g.Key)).Select(g => new
            {
                band = g.Key, qso = g.Count(x => !x.Dupe), dupe = g.Count(x => x.Dupe), pts = g.Sum(x => x.Points),
                mults = g.SelectMany(x => x.New).GroupBy(m => m.Type).ToDictionary(m => m.Key, m => m.Count()),
            }).ToList(),
            worked = s.Mults.GroupBy(m => m.Type).ToDictionary(g => g.Key, g => g.GroupBy(m => string.Join(' ', new[] { m.Band, m.Kind }.Where(x => x.Length > 0))).ToDictionary(b => b.Key, b => b.Select(m => m.Key).Distinct().Order().ToList())),
            universe = s.Mults.Select(m => m.Type).Distinct().Where(k => ContestRules.Universe(r, k).Length > 0).ToDictionary(k => k, k => ContestRules.Universe(r, k)),
            hours = good.Where(x => x.At > now.AddHours(-24)).GroupBy(x => x.At.ToString("yyyyMMddHH")).ToDictionary(g => g.Key, g => g.Count()),
            log = s.Rows.AsEnumerable().Reverse().Take(200).Select(RowOut).ToList(),
        };
    }

    private static object RowOut(ContestScore.Row x)
    {
        string G(string k) => x.Q.GetValueOrDefault(k, "");
        return new
        {
            id = long.TryParse(G("id"), out var id) ? id : 0, time = (G("time_on") + "0000")[..4], date = G("qso_date"), call = x.Call, band = x.Band, freq = G("freq"), mode = Db.DisplayMode(x.Q),
            sent = $"{G("rst_sent")} {SentOf(x.Q)}".Trim(), rcvd = $"{G("rst_rcvd")} {ContestScore.Received(x.Q)}".Trim(), rst = G("rst_rcvd"), exch = ContestScore.Received(x.Q), pts = x.Points, dupe = x.Dupe, problem = x.Problem, mults = x.New.Select(MultOut).ToList(),
        };
    }

    private static string SentOf(Dictionary<string, string> q)
    {
        var n = int.TryParse(q.GetValueOrDefault("stx", ""), out var i) ? i.ToString("000") : ""; return (n + " " + q.GetValueOrDefault("stx_string", "")).Trim();
    }

    /// <summary>Lo scambio più probabile, da mostrare già scritto: zona dal prefisso, oppure quello di un QSO precedente.</summary>
    private string Guess(ContestScore s, ContestQso q)
    {
        var need = s.Rule.Need(q).Select(k => k.TrimEnd('?')).ToList(); var outp = new List<string>();
        var here = s.Rows.LastOrDefault(x => x.Call == q.Call && x.Problem.Length == 0); Dictionary<string, string> old = new();
        if (here != null) { var v = s.Check(q.Call, here.Band, Db.DisplayMode(here.Q), ContestScore.Received(here.Q)); old = v.Q.Got; }
        var past = old.Count == 0 && need.Any(k => k is "state" or "prov" or "grid" or "iota") ? _db.LastWith(q.Call, 5) : new();
        string Past(string f) => past.Select(x => x.GetValueOrDefault(f, "")).FirstOrDefault(x => x.Length > 0) ?? "";
        foreach (var k in need)
        {
            var v = k switch
            {
                "nr" => "", "cq" => old.GetValueOrDefault("cq") ?? q.Dx?.Cq.ToString("00") ?? "", "ituhq" => old.GetValueOrDefault("hq") ?? old.GetValueOrDefault("itu") ?? q.Dx?.Itu.ToString("00") ?? "",
                "state" or "prov" => old.GetValueOrDefault(k) ?? Past("state"), "grid" => old.GetValueOrDefault("grid") ?? (Past("gridsquare") is { Length: >= 6 } g ? g[..6] : ""), "iota" => old.GetValueOrDefault("iota") ?? Past("iota"),
                "text" => "", _ => old.GetValueOrDefault(k, ""),
            };
            if (v.Length == 0) { if (k == "nr") return ""; continue; }
            outp.Add(v.ToUpperInvariant());
        }
        return string.Join(' ', outp);
    }

    private object ContestCheck(JsonNode? a)
    {
        var s = Contest(); var call = S(a, "call").Trim().ToUpperInvariant(); var band = S(a, "band"); var mode = S(a, "mode"); var exch = S(a, "exch");
        List<string> partial = new();
        if (call.Length >= 2)
        {
            var here = s.Rows.Select(x => x.Call).Distinct().Where(c => c.Contains(call)).Order().ToList();
            partial = here.Concat(Sets().Calls.Where(c => c.Contains(call) && !here.Contains(c)).Order().Take(40)).Take(40).ToList();
        }
        if (call.Length < 3) return new { ok = false, partial };
        var v = s.Check(call, band, mode, exch); var guess = Guess(s, v.Q); var best = exch.Trim().Length > 0 && v.Problem.Length == 0 ? v : s.Check(call, band, mode, guess);
        var ent = v.Q.Dx; var my = Geo.GridToLatLon(Cfg("grid"));
        return new
        {
            ok = true, dupe = v.Dupe, problem = v.Problem, points = best.Points, mults = best.New.Select(MultOut).ToList(), guess, expect = string.Join(" e ", s.Rule.Need(v.Q).Select(ContestRules.WhatIs)), partial,
            country = ent?.Name ?? "", prefix = ent?.Prefix ?? "", az = my is { } m && ent != null ? (int?)Math.Round(Geo.Bearing(m.Lat, m.Lon, ent.Lat, ent.Lon)) : null,
            before = s.Rows.Where(x => x.Call == call).Select(x => new { band = x.Band, mode = Db.DisplayMode(x.Q), time = (x.Q.GetValueOrDefault("time_on", "") + "0000")[..4], exch = ContestScore.Received(x.Q) }).ToList(),
        };
    }

    /// <summary>Campi ADIF ricavati dallo scambio ricevuto, così servono anche per i diplomi.</summary>
    private static void FillFromExchange(Dictionary<string, string> q, Dictionary<string, string> got, string exch)
    {
        exch = exch.Trim().ToUpperInvariant(); q.Remove("srx"); q.Remove("srx_string");
        if (exch.Length == 0) return;
        if (got.TryGetValue("nr", out var n)) q["srx"] = n; else if (exch.All(char.IsDigit) && got.ContainsKey("text")) q["srx"] = exch;
        if (!q.ContainsKey("srx") || got.Count > 1) q["srx_string"] = exch;
        foreach (var (k, f) in new[] { ("cq", "cqz"), ("itu", "ituz"), ("prov", "state"), ("state", "state"), ("iota", "iota"), ("grid", "gridsquare") }) if (got.TryGetValue(k, out var v)) q[f] = f is "cqz" or "ituz" ? int.Parse(v).ToString() : v;
        if (got.TryGetValue("age", out var age) && age is not ("00" or "01")) q["age"] = age;
    }

    private object ContestLog(JsonNode? a)
    {
        if (!ContestOn) throw new Exception("Scegli prima il contest");
        var s = Contest(); var r = s.Rule; var call = S(a, "call").Trim().ToUpperInvariant(); if (!System.Text.RegularExpressions.Regex.IsMatch(call, @"^(?=.*\d)(?=.*[A-Z])[A-Z0-9/]{3,}$")) throw new Exception("Nominativo non valido");
        double mhz = Geo.ParseDouble(S(a, "freq")); var band = mhz > 0 ? Geo.BandFromMHz(mhz) : S(a, "band"); if (band.Length == 0) throw new Exception("Frequenza fuori dalle bande");
        var mode = S(a, "mode"); if (mode.Length == 0) throw new Exception("Scegli il modo"); var exch = S(a, "exch"); var v = s.Check(call, band, mode, exch); bool force = S(a, "force") == "true";
        if (!force && v.Problem.Length > 0) return new { saved = false, problem = v.Problem };
        if (!force && v.Dupe) return new { saved = false, problem = $"{call} è già a log in {band}" };
        var now = DateTime.UtcNow; var rst = mode is "CW" or "RTTY" ? "599" : "59"; string Or(string k) => S(a, k).Trim() is { Length: > 0 } x ? x : rst;
        var q = new Dictionary<string, string>
        {
            ["call"] = call, ["qso_date"] = now.ToString("yyyyMMdd"), ["time_on"] = now.ToString("HHmmss"), ["band"] = band, ["mode"] = mode, ["rst_sent"] = Or("rstS"), ["rst_rcvd"] = Or("rstR"), ["contest_id"] = Cfg("contest.name").Trim(), ["tx_pwr"] = Cfg("power"),
        };
        if (mhz > 0) q["freq"] = mhz.ToString("0.0#####", CultureInfo.InvariantCulture);
        if (IsSerial(r)) q["stx"] = NextNr(s).ToString(); if (MyExch(r) is { Length: > 0 } x) q["stx_string"] = x;
        FillFromExchange(q, v.Q.Got, exch);
        var (id, _) = AddQso(q, "manual", true); try { RecordQso(id, q, Geo.ParseDouble(S(a, "recFrom"))); } catch (Exception ex) { Log("Registrazione del QSO: " + ex.Message); }
        return new { saved = true, id, dupe = v.Dupe, points = v.Points, mults = v.New.Select(MultOut).ToList() };
    }

    private object ContestEdit(JsonNode? a)
    {
        var q = _db.Get(I(a, "id", 0)) ?? throw new Exception("QSO non trovato"); var call = S(a, "call").Trim().ToUpperInvariant(); if (call.Length < 3) throw new Exception("Nominativo non valido");
        if (call != q.GetValueOrDefault("call")) foreach (var k in new[] { "dxcc", "country", "cont", "cqz", "ituz", "pfx", "lat", "lon", "distance", "gridsquare", "state", "iota", "name", "qth", "app_l4ong_qso_award_references" }) q.Remove(k);
        q["call"] = call; if (S(a, "rst").Length > 0) q["rst_rcvd"] = S(a, "rst").Trim();
        var v = Contest().Check(call, q.GetValueOrDefault("band", ""), Db.DisplayMode(q), S(a, "exch")); FillFromExchange(q, v.Q.Got, S(a, "exch"));
        Enrich(q); long id = _db.Save(q); InvalidateSets(); Emit("qso.updated", _db.Get(id)); return new { id, problem = v.Problem };
    }

    /// <summary>I contest dell'elenco, con le date dell'edizione in corso o della prossima.</summary>
    private object ContestDefs()
    {
        var now = DateTime.UtcNow; var ed = ContestCatalog.Between(now.AddDays(-1), now.AddDays(370));
        return ContestRules.All.Select(r =>
        {
            var e = ed.Where(x => x.Name == r.Catalog && x.EndUtc > now).OrderBy(x => x.StartUtc).FirstOrDefault();
            return new { id = r.Id, name = r.Name, cabrillo = r.Cabrillo, bands = r.Bands, kinds = r.Kinds, serial = IsSerial(r), sent = r.Sent, note = r.Note, start = e?.StartUtc.ToString("yyyyMMddHHmm") ?? "", end = e?.EndUtc.ToString("yyyyMMddHHmm") ?? "" };
        }).ToList();
    }

    /// <summary>File Cabrillo 3.0 della sessione, con le categorie scelte e il punteggio dichiarato.</summary>
    private object ContestCabrillo(JsonNode? a)
    {
        SetCat(a); var s = Contest(); if (s.Rows.Count == 0) throw new Exception("Non c'è ancora nessun QSO in questo contest");
        var cat = _settings["contest"]?["cat"] as JsonObject; string C(string k) => cat?[k]?.ToString().Trim() ?? ""; var my = Cfg("callsign").ToUpperInvariant(); var name = C("cabrillo") is { Length: > 0 } n ? n : Cfg("contest.name").Trim();
        var sb = new StringBuilder("START-OF-LOG: 3.0\r\n"); void H(string k, string v) { if (v.Length > 0) sb.Append($"{k}: {v}\r\n"); }
        H("CONTEST", name.ToUpperInvariant()); H("CALLSIGN", my); H("LOCATION", C("location").ToUpperInvariant());
        foreach (var k in new[] { "operator", "assisted", "band", "mode", "power", "station", "transmitter", "overlay" }) H("CATEGORY-" + k.ToUpperInvariant(), C(k));
        H("CLAIMED-SCORE", s.Score.ToString(CultureInfo.InvariantCulture)); H("OPERATORS", C("operators").ToUpperInvariant()); H("CLUB", C("club")); H("NAME", Cfg("myName").Length > 0 ? Cfg("myName") : Cfg("operator")); H("GRID-LOCATOR", Cfg("grid").ToUpperInvariant()); H("CREATED-BY", "DxStation " + AppInfo.Version);
        foreach (var x in s.Rows)
        {
            string G(string k) => x.Q.GetValueOrDefault(k, ""); double mhz = Geo.ParseDouble(G("freq"));
            var f = mhz >= 30 || mhz <= 0 ? BandKHz.GetValueOrDefault(x.Band, 0).ToString() : ((int)Math.Floor(mhz * 1000 + 1e-6)).ToString();
            var rcvd = int.TryParse(ContestScore.Received(x.Q), out var nr) && G("srx").Length > 0 && G("srx_string").Length == 0 ? nr.ToString("000") : ContestScore.Received(x.Q);
            sb.Append($"QSO: {f,5} {CabrilloMode(Db.DisplayMode(x.Q))} {x.At:yyyy-MM-dd} {x.At:HHmm} {(G("station_callsign") is { Length: > 0 } sc ? sc : my),-13} {G("rst_sent"),3} {SentOf(x.Q),-10} {x.Call,-13} {G("rst_rcvd"),3} {rcvd,-10}".TrimEnd() + "\r\n");
        }
        sb.Append("END-OF-LOG:\r\n"); return new { text = sb.ToString(), name = $"{NameOf(my)}_{NameOf(name)}.cbr", qsos = s.Rows.Count, bad = s.Rows.Count(x => x.Problem.Length > 0 && !x.Dupe) };
    }
    private static string NameOf(string s) => string.Concat(s.Select(c => char.IsLetterOrDigit(c) || c is '-' or '_' ? c : '-'));
    private void SetCat(JsonNode? a) { if (a?["cat"] is JsonObject c) SetSection("contest", new JsonObject { ["cat"] = c.DeepClone() }, "cat"); }

    private object? HandleContest(string cmd, JsonNode? a)
    {
        switch (cmd)
        {
            case "contest.state": return ContestState(a);
            case "contest.set":
                if (a?["id"] is { } idn && idn.ToString() is { Length: > 0 } id && ContestRules.ById(id) == null) throw new Exception("Contest sconosciuto");
                SetSection("contest", a, "on", "id", "name", "since", "until", "start", "exch", "cut", "macros", "pts", "mult", "scope", "dupeMode", "esm", "run", "goal"); Emit("contest", null); return ContestState(a);
            case "contest.defs": return ContestDefs();
            case "contest.check": return ContestCheck(a);
            case "contest.log": return ContestLog(a);
            case "contest.edit": return ContestEdit(a);
            case "contest.cabrillo": return ContestCabrillo(a);
            case "contest.adif": { var s = Contest(); if (s.Rows.Count == 0) throw new Exception("Non c'è ancora nessun QSO in questo contest"); return new { text = Adif.Write(s.Rows.Select(x => x.Q)), name = $"{NameOf(Cfg("callsign").ToUpperInvariant())}_{NameOf(Cfg("contest.name"))}.adi" }; }
            case "contest.marks":
            {
                var s = Contest();
                return ((a?["spots"] as JsonArray) ?? []).Select(n =>
                {
                    var g = S(n, "call"); var v = s.Check(g, S(n, "band"), S(n, "mode"), ""); if (!v.Dupe) v = s.Check(g, S(n, "band"), S(n, "mode"), Guess(s, v.Q));
                    return new { key = S(n, "key"), dupe = v.Dupe, mult = v.New.Count, pts = v.Points };
                }).ToList();
            }
        }
        throw new Exception("Comando sconosciuto: " + cmd);
    }
}
