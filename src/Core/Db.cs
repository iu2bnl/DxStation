using System.Globalization;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace DxStation.Core;

/// <summary>Database SQLite del log. Un QSO è un dizionario campo ADIF (minuscolo) → valore.</summary>
public sealed class Db : IDisposable
{
    public static readonly string[] Cols =
    [
        "call", "qso_date", "time_on", "qso_date_off", "time_off", "band", "freq", "freq_rx", "mode", "submode",
        "rst_sent", "rst_rcvd", "gridsquare", "name", "qth", "country", "dxcc", "cqz", "ituz", "cont", "state",
        "iota", "sota_ref", "pota_ref", "tx_pwr", "comment", "notes", "station_callsign", "my_gridsquare",
        "operator", "prop_mode", "sat_name",
        "lotw_qsl_sent", "lotw_qsl_rcvd", "eqsl_qsl_sent", "eqsl_qsl_rcvd", "qsl_sent", "qsl_rcvd",
        "qrzcom_qso_upload_status", "clublog_qso_upload_status", "hrdlog_qso_upload_status",
    ];
    private static readonly HashSet<string> ColSet = new(Cols);

    private readonly SqliteConnection _c;
    private readonly object _lock = new();
    public string Path { get; }

    public Db(string path)
    {
        Path = path;
        var dir = System.IO.Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        _c = new SqliteConnection($"Data Source={path}");
        _c.Open();
        Exec("PRAGMA journal_mode=WAL; PRAGMA synchronous=NORMAL;");
        Migrate();
    }

    private void Migrate()
    {
        long ver = (long)(Scalar("PRAGMA user_version") ?? 0L);
        if (ver < 1)
        {
            Exec($@"CREATE TABLE IF NOT EXISTS qso (
                id INTEGER PRIMARY KEY AUTOINCREMENT, ts INTEGER NOT NULL DEFAULT 0, source TEXT NOT NULL DEFAULT '',
                {string.Join(", ", Cols.Select(c => $"{c} TEXT NOT NULL DEFAULT ''"))},
                extra TEXT NOT NULL DEFAULT '');
              CREATE INDEX IF NOT EXISTS ix_qso_call ON qso(call);
              CREATE INDEX IF NOT EXISTS ix_qso_ts ON qso(ts);
              CREATE INDEX IF NOT EXISTS ix_qso_dxcc ON qso(dxcc);
              CREATE TABLE IF NOT EXISTS settings (key TEXT PRIMARY KEY, value TEXT NOT NULL);
              CREATE TABLE IF NOT EXISTS upload_queue (
                qso_id INTEGER NOT NULL, service TEXT NOT NULL, attempts INTEGER NOT NULL DEFAULT 0,
                last_error TEXT NOT NULL DEFAULT '', PRIMARY KEY (qso_id, service));
              PRAGMA user_version=1;");
        }
        if (ver < 2)
        {
            // propagazione: conteggi per giorno, ora, banda ed entità; ROS letto in trasmissione
            Exec(@"CREATE TABLE IF NOT EXISTS prop (day TEXT NOT NULL, hour INTEGER NOT NULL, band TEXT NOT NULL, dxcc TEXT NOT NULL, src TEXT NOT NULL, n INTEGER NOT NULL DEFAULT 0,
                     PRIMARY KEY (day, hour, band, dxcc, src));
                   CREATE TABLE IF NOT EXISTS swr (ts INTEGER NOT NULL, band TEXT NOT NULL, swr REAL NOT NULL, watt REAL NOT NULL);
                   CREATE INDEX IF NOT EXISTS ix_swr_band ON swr(band, ts);
                   PRAGMA user_version=2;");
        }
    }

    // ---------- helper ----------
    private void Exec(string sql, params (string, object?)[] p)
    {
        lock (_lock) { using var cmd = Cmd(sql, p); cmd.ExecuteNonQuery(); }
    }
    private object? Scalar(string sql, params (string, object?)[] p)
    {
        lock (_lock) { using var cmd = Cmd(sql, p); var r = cmd.ExecuteScalar(); return r is DBNull ? null : r; }
    }
    private SqliteCommand Cmd(string sql, params (string, object?)[] p)
    {
        var cmd = _c.CreateCommand();
        cmd.CommandText = sql;
        foreach (var (k, v) in p) cmd.Parameters.AddWithValue(k, v ?? DBNull.Value);
        return cmd;
    }
    private List<Dictionary<string, object?>> Query(string sql, params (string, object?)[] p)
    {
        lock (_lock)
        {
            using var cmd = Cmd(sql, p);
            using var r = cmd.ExecuteReader();
            var list = new List<Dictionary<string, object?>>();
            while (r.Read())
            {
                var d = new Dictionary<string, object?>(r.FieldCount);
                for (int i = 0; i < r.FieldCount; i++) d[r.GetName(i)] = r.IsDBNull(i) ? null : r.GetValue(i);
                list.Add(d);
            }
            return list;
        }
    }

    // ---------- settings ----------
    public string? GetSetting(string key) => Scalar("SELECT value FROM settings WHERE key=$k", ("$k", key)) as string;
    public void SetSetting(string key, string value) =>
        Exec("INSERT INTO settings(key,value) VALUES($k,$v) ON CONFLICT(key) DO UPDATE SET value=$v", ("$k", key), ("$v", value));
    public void DeleteSetting(string key) => Exec("DELETE FROM settings WHERE key=$k", ("$k", key));

    // ---------- QSO ----------
    public static long ComputeTs(IReadOnlyDictionary<string, string> q)
    {
        var d = q.GetValueOrDefault("qso_date", "");
        var t = (q.GetValueOrDefault("time_on", "") + "000000")[..6];
        return DateTime.TryParseExact(d + t, "yyyyMMddHHmmss", CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var dt)
            ? new DateTimeOffset(dt).ToUnixTimeSeconds() : 0;
    }

    private static Dictionary<string, string> RowToQso(Dictionary<string, object?> row)
    {
        var q = new Dictionary<string, string>();
        foreach (var kv in row)
        {
            if (kv.Key == "extra")
            {
                var s = kv.Value as string;
                if (!string.IsNullOrEmpty(s))
                    try { foreach (var e in JsonSerializer.Deserialize<Dictionary<string, string>>(s)!) q.TryAdd(e.Key, e.Value); }
                    catch { /* extra danneggiato: ignorato */ }
                continue;
            }
            var v = Convert.ToString(kv.Value, CultureInfo.InvariantCulture) ?? "";
            if (v.Length > 0 || kv.Key == "id") q[kv.Key] = v;
        }
        return q;
    }

    /// <summary>Inserisce o aggiorna (se presente "id"). Restituisce l'id.</summary>
    public long Save(Dictionary<string, string> q, SqliteTransaction? tx = null)
    {
        q["call"] = q.GetValueOrDefault("call", "").Trim().ToUpperInvariant();
        if (q.TryGetValue("band", out var b)) q["band"] = b.ToLowerInvariant();
        if (q.TryGetValue("mode", out var m)) q["mode"] = m.ToUpperInvariant();
        if (q.TryGetValue("gridsquare", out var g) && g.Length >= 4) q["gridsquare"] = g[..2].ToUpperInvariant() + g[2..].ToLowerInvariant();
        var extra = q.Where(kv => kv.Value.Length > 0 && !ColSet.Contains(kv.Key) && kv.Key is not ("id" or "ts" or "source" or "extra"))
                     .ToDictionary(kv => kv.Key, kv => kv.Value);
        var p = new List<(string, object?)>
        {
            ("$ts", ComputeTs(q)), ("$source", q.GetValueOrDefault("source", "")),
            ("$extra", extra.Count > 0 ? JsonSerializer.Serialize(extra) : ""),
        };
        foreach (var c in Cols) p.Add(("$" + c, q.GetValueOrDefault(c, "")));
        lock (_lock)
        {
            if (q.TryGetValue("id", out var ids) && long.TryParse(ids, out var id) && id > 0)
            {
                using var cmd = Cmd($"UPDATE qso SET ts=$ts, extra=$extra, {string.Join(", ", Cols.Select(c => $"{c}=${c}"))} WHERE id=$id",
                    [.. p.Where(x => x.Item1 != "$source"), ("$id", id)]);
                cmd.Transaction = tx; cmd.ExecuteNonQuery();
                return id;
            }
            using var ins = Cmd($"INSERT INTO qso (ts, source, extra, {string.Join(", ", Cols)}) VALUES ($ts, $source, $extra, {string.Join(", ", Cols.Select(c => "$" + c))}); SELECT last_insert_rowid();",
                [.. p]);
            ins.Transaction = tx;
            var newId = (long)ins.ExecuteScalar()!;
            q["id"] = newId.ToString();
            return newId;
        }
    }

    public Dictionary<string, string>? Get(long id) =>
        Query("SELECT * FROM qso WHERE id=$id", ("$id", id)).Select(RowToQso).FirstOrDefault();

    public void Delete(IEnumerable<long> ids)
    {
        foreach (var id in ids)
        {
            Exec("DELETE FROM qso WHERE id=$id", ("$id", id));
            Exec("DELETE FROM upload_queue WHERE qso_id=$id", ("$id", id));
        }
    }

    public void SetField(long id, string col, string value)
    {
        if (!ColSet.Contains(col)) throw new ArgumentException("campo non valido: " + col);
        Exec($"UPDATE qso SET {col}=$v WHERE id=$id", ("$v", value), ("$id", id));
    }

    public sealed record Filter(string? Search = null, string? Band = null, string? Mode = null, string? From = null, string? To = null, string? Confirmed = null);

    private static (string Where, List<(string, object?)> P) BuildWhere(Filter f)
    {
        var w = new List<string>(); var p = new List<(string, object?)>();
        if (!string.IsNullOrWhiteSpace(f.Search))
        {
            w.Add("(call LIKE $s OR country LIKE $s OR name LIKE $s OR gridsquare LIKE $s OR comment LIKE $s OR notes LIKE $s OR qth LIKE $s OR iota LIKE $s OR pota_ref LIKE $s OR sota_ref LIKE $s OR state LIKE $s" +
                string.Concat(new[] { "address", "email", "cnty", "qsl_via", "my_city", "contest_id" }.Select(k => $" OR {Extra(k)} LIKE $s")) + ")");
            p.Add(("$s", "%" + f.Search.Trim() + "%"));
        }
        if (!string.IsNullOrEmpty(f.Band)) { w.Add("band=$b"); p.Add(("$b", f.Band)); }
        if (!string.IsNullOrEmpty(f.Mode)) { w.Add("(CASE WHEN submode<>'' THEN submode ELSE mode END)=$m"); p.Add(("$m", f.Mode)); }
        if (!string.IsNullOrEmpty(f.From)) { w.Add("qso_date>=$from"); p.Add(("$from", f.From)); }
        if (!string.IsNullOrEmpty(f.To)) { w.Add("qso_date<=$to"); p.Add(("$to", f.To)); }
        if (f.Confirmed == "Y") w.Add(ConfirmedSql);
        if (f.Confirmed == "N") w.Add($"NOT {ConfirmedSql}");
        return (w.Count > 0 ? "WHERE " + string.Join(" AND ", w) : "", p);
    }

    /// <summary>Espressione SQL per un campo ADIF che non ha una colonna propria.</summary>
    private static string Extra(string key) => $"ifnull(json_extract(CASE WHEN extra='' THEN '{{}}' ELSE extra END,'$.{key}'),'')";

    public const string ConfirmedSql = "(lotw_qsl_rcvd='Y' OR qsl_rcvd='Y' OR eqsl_qsl_rcvd='Y')";
    private const string ModeSql = "(CASE WHEN submode<>'' THEN submode ELSE mode END)";

    public (List<Dictionary<string, string>> Rows, long Total) List(Filter f, int limit, int offset)
    {
        var (where, p) = BuildWhere(f);
        long total = (long)(Scalar($"SELECT COUNT(*) FROM qso {where}", [.. p]) ?? 0L);
        p.Add(("$l", limit)); p.Add(("$o", offset));
        var rows = Query($"SELECT * FROM qso {where} ORDER BY ts DESC, id DESC LIMIT $l OFFSET $o", [.. p]).Select(RowToQso).ToList();
        return (rows, total);
    }

    public List<Dictionary<string, string>> All(Filter? f = null)
    {
        var (where, p) = BuildWhere(f ?? new Filter());
        return Query($"SELECT * FROM qso {where} ORDER BY ts, id", [.. p]).Select(RowToQso).ToList();
    }

    /// <summary>Applica una modifica a tutti i QSO in una sola transazione; si salvano quelli per cui la funzione risponde vero.</summary>
    public void UpdateAll(Func<Dictionary<string, string>, bool> change)
    {
        lock (_lock)
        {
            var all = All(); using var tx = _c.BeginTransaction();
            foreach (var q in all) if (change(q)) Save(q, tx);
            tx.Commit();
        }
    }

    /// <summary>Banda e modo già collegati, per nominativo e per entità DXCC (il più recente per primo).</summary>
    public (Dictionary<string, List<string>> Call, Dictionary<string, List<string>> Dxcc) Slots()
    {
        var c = new Dictionary<string, List<string>>(); var d = new Dictionary<string, List<string>>();
        foreach (var r in Query($"SELECT call, dxcc, band, {ModeSql} AS m FROM qso GROUP BY call, dxcc, band, m ORDER BY MAX(ts) DESC"))
        {
            var t = $"{r["band"]} {r["m"]}".Trim();
            foreach (var (map, k) in new[] { (c, r["call"] as string ?? ""), (d, r["dxcc"] as string ?? "") })
            {
                if (k.Length == 0) continue; if (!map.TryGetValue(k, out var l)) map[k] = l = new(); if (!l.Contains(t)) l.Add(t);
            }
        }
        return (c, d);
    }

    public List<Dictionary<string, string>> ByCall(string call) =>
        Query("SELECT * FROM qso WHERE call=$c ORDER BY ts DESC LIMIT 50", ("$c", call.ToUpperInvariant())).Select(RowToQso).ToList();

    public long Count() => (long)(Scalar("SELECT COUNT(*) FROM qso") ?? 0L);

    /// <summary>Cerca un duplicato: stesso nominativo, banda e modo entro ±windowSec secondi.</summary>
    public long? FindDuplicate(IReadOnlyDictionary<string, string> q, int windowSec = 180)
    {
        long ts = ComputeTs(q);
        var r = Scalar($"SELECT id FROM qso WHERE call=$c AND band=$b AND {ModeSql}=$m AND ts BETWEEN $a AND $z LIMIT 1",
            ("$c", q.GetValueOrDefault("call", "").ToUpperInvariant()), ("$b", q.GetValueOrDefault("band", "").ToLowerInvariant()),
            ("$m", DisplayMode(q)), ("$a", ts - windowSec), ("$z", ts + windowSec));
        return r as long?;
    }

    /// <summary>Come FindDuplicate, ma tutti i QSO che corrispondono, dal più vicino come orario.</summary>
    public List<long> FindDuplicates(IReadOnlyDictionary<string, string> q, int windowSec)
    {
        long ts = ComputeTs(q);
        return Query($"SELECT id FROM qso WHERE call=$c AND band=$b AND {ModeSql}=$m AND ts BETWEEN $a AND $z ORDER BY abs(ts-$t), id",
            ("$c", q.GetValueOrDefault("call", "").ToUpperInvariant()), ("$b", q.GetValueOrDefault("band", "").ToLowerInvariant()),
            ("$m", DisplayMode(q)), ("$a", ts - windowSec), ("$z", ts + windowSec), ("$t", ts)).Select(r => Convert.ToInt64(r["id"])).ToList();
    }

    public static string DisplayMode(IReadOnlyDictionary<string, string> q)
    {
        var s = q.GetValueOrDefault("submode", "");
        return (s.Length > 0 ? s : q.GetValueOrDefault("mode", "")).ToUpperInvariant();
    }

    /// <summary>Completa un QSO già a log: aggiunge i campi che mancano e le conferme nuove (da N a Y), senza cambiare ciò che c'è.</summary>
    public static bool Merge(Dictionary<string, string> q, IEnumerable<KeyValuePair<string, string>> from)
    {
        bool changed = false;
        foreach (var (k, v) in from)
        {
            if (k is "id" or "ts" or "source" or "extra" || v.Length == 0) continue;
            var old = q.GetValueOrDefault(k, "");
            if (old.Length > 0 && !(v == "Y" && old == "N")) continue;
            q[k] = v; changed = true;
        }
        return changed;
    }

    /// <summary>Import massivo in transazione. Restituisce (inseriti, già presenti, di questi quelli completati con campi nuovi).</summary>
    public (int Added, int Dupes, int Updated) Import(IEnumerable<Dictionary<string, string>> recs, Action<Dictionary<string, string>>? enrich = null)
    {
        int added = 0, dupes = 0, updated = 0;
        SqliteTransaction tx;
        lock (_lock) tx = _c.BeginTransaction();
        try
        {
            foreach (var q in recs)
            {
                var raw = q.ToList(); // i valori del file, prima di aggiungere quelli calcolati
                enrich?.Invoke(q);
                if (FindDuplicate(q, 60) is { } old)
                {
                    dupes++; var have = Get(old)!;
                    if (Merge(have, raw)) { enrich?.Invoke(have); Save(have, tx); updated++; }
                    continue;
                }
                q.Remove("id");
                q["source"] = "import";
                Save(q, tx);
                added++;
            }
            lock (_lock) tx.Commit();
        }
        catch { lock (_lock) tx.Rollback(); throw; }
        finally { tx.Dispose(); }
        return (added, dupes, updated);
    }

    // ---------- "già collegato" ----------
    public sealed record WorkedInfo(bool Call, bool CallBandMode, bool Dxcc, bool DxccBand, bool DxccMode, bool Grid);

    public WorkedInfo Worked(string call, string band, string mode, string dxcc, string grid4)
    {
        bool Has(string sql, params (string, object?)[] p) => Scalar("SELECT 1 FROM qso WHERE " + sql + " LIMIT 1", p) != null;
        call = call.ToUpperInvariant(); band = band.ToLowerInvariant(); mode = mode.ToUpperInvariant();
        bool hasDxcc = dxcc.Length > 0 && dxcc != "0";
        return new WorkedInfo(
            Has("call=$c", ("$c", call)),
            Has($"call=$c AND band=$b AND {ModeSql}=$m", ("$c", call), ("$b", band), ("$m", mode)),
            !hasDxcc || Has("dxcc=$d", ("$d", dxcc)),
            !hasDxcc || Has("dxcc=$d AND band=$b", ("$d", dxcc), ("$b", band)),
            !hasDxcc || Has($"dxcc=$d AND {ModeSql}=$m", ("$d", dxcc), ("$m", mode)),
            grid4.Length < 4 || Has("substr(upper(gridsquare),1,4)=$g", ("$g", grid4.ToUpperInvariant())));
    }

    /// <summary>Insiemi in memoria per colorare velocemente le decodifiche.</summary>
    public (HashSet<string> Calls, HashSet<string> Dxcc, HashSet<string> DxccBand, HashSet<string> Grids, HashSet<string> CallBand) WorkedSets(string myCall = "", string myGrid = "", string since = "")
    {
        var calls = new HashSet<string>(); var dx = new HashSet<string>(); var dxb = new HashSet<string>();
        var grids = new HashSet<string>(); var cb = new HashSet<string>();
        foreach (var r in Query("SELECT DISTINCT call, band, dxcc, substr(upper(gridsquare),1,4) AS g FROM qso WHERE ($c='' OR upper(station_callsign)=$c) AND ($g='' OR substr(upper(my_gridsquare),1,4)=$g) AND ($s='' OR qso_date||substr(time_on||'000000',1,6)>=$s)",
            ("$c", myCall.ToUpperInvariant()), ("$g", myGrid.Length >= 4 ? myGrid[..4].ToUpperInvariant() : ""), ("$s", since)))
        {
            var call = (string)r["call"]!; var band = (string)r["band"]!; var d = (string)r["dxcc"]!; var g = r["g"] as string ?? "";
            calls.Add(call); cb.Add(call + "|" + band);
            if (d.Length > 0) { dx.Add(d); dxb.Add(d + "|" + band); }
            if (g.Length == 4) grids.Add(g);
        }
        return (calls, dx, dxb, grids, cb);
    }

    // ---------- statistiche ----------
    public object Stats(string myGrid = "")
    {
        List<object> Group(string expr, string order = "n DESC") =>
            Query($"SELECT {expr} AS k, COUNT(*) AS n FROM qso GROUP BY k HAVING k<>'' ORDER BY {order}")
                .Select(r => (object)new { k = Convert.ToString(r["k"]), n = (long)r["n"]! }).ToList();
        long S(string sql) => (long)(Scalar(sql) ?? 0L);
        return new
        {
            total = Count(),
            dxccWorked = S("SELECT COUNT(DISTINCT dxcc) FROM qso WHERE dxcc NOT IN ('','0')"),
            dxccConfirmed = S($"SELECT COUNT(DISTINCT dxcc) FROM qso WHERE dxcc NOT IN ('','0') AND {ConfirmedSql}"),
            grids = S("SELECT COUNT(DISTINCT substr(upper(gridsquare),1,4)) FROM qso WHERE length(gridsquare)>=4"),
            cqz = S("SELECT COUNT(DISTINCT CAST(cqz AS INTEGER)) FROM qso WHERE cqz<>''"),
            confirmed = S($"SELECT COUNT(*) FROM qso WHERE {ConfirmedSql}"),
            today = S("SELECT COUNT(*) FROM qso WHERE qso_date=strftime('%Y%m%d','now')"),
            byBand = Group("band"),
            byMode = Group(ModeSql),
            byYear = Group("substr(qso_date,1,4)", "k"),
            byMonth = Query("SELECT substr(qso_date,1,6) AS k, COUNT(*) AS n FROM qso WHERE ts >= strftime('%s','now','-12 months') GROUP BY k ORDER BY k")
                .Select(r => (object)new { k = Convert.ToString(r["k"]), n = (long)r["n"]! }).ToList(),
            byCont = Group("cont"),
            topCountries = Query("SELECT country AS k, COUNT(*) AS n FROM qso WHERE country<>'' GROUP BY k ORDER BY n DESC LIMIT 10")
                .Select(r => (object)new { k = Convert.ToString(r["k"]), n = (long)r["n"]! }).ToList(),
            // conferme per servizio: Club Log conta i QSO presenti anche nel log dell'altra stazione, la cartacea esclude le eQSL salvate come QSL_RCVD via E
            conf = new
            {
                lotw = S("SELECT COUNT(*) FROM qso WHERE lotw_qsl_rcvd='Y'"),
                eqsl = S("SELECT COUNT(*) FROM qso WHERE eqsl_qsl_rcvd='Y'"),
                qrz = S($"SELECT COUNT(*) FROM qso WHERE {Extra("app_qrzlog_status")}='C'"),
                clublog = S($"SELECT COUNT(*) FROM qso WHERE {Extra("app_dxstation_clublog_match")}='Y'"),
                paper = S($"SELECT COUNT(*) FROM qso WHERE qsl_rcvd='Y' AND upper({Extra("qsl_rcvd_via")})<>'E'"),
            },
            dxccByBand = Query($"SELECT band AS k, COUNT(DISTINCT dxcc) AS w, COUNT(DISTINCT CASE WHEN {ConfirmedSql} THEN dxcc END) AS c FROM qso WHERE dxcc NOT IN ('','0') AND band<>'' GROUP BY band")
                .Select(r => (object)new { k = Convert.ToString(r["k"]), w = Convert.ToInt64(r["w"]), c = Convert.ToInt64(r["c"]) }).ToList(),
            calls = S("SELECT COUNT(DISTINCT upper(call)) FROM qso"),
            first = Convert.ToString(Scalar("SELECT MIN(qso_date) FROM qso WHERE qso_date<>''")) ?? "",
            days = S("SELECT COUNT(DISTINCT qso_date) FROM qso"),
            year = S("SELECT COUNT(*) FROM qso WHERE substr(qso_date,1,4)=strftime('%Y','now')"),
            month = S("SELECT COUNT(*) FROM qso WHERE substr(qso_date,1,6)=strftime('%Y%m','now')"),
            newDxccYear = Query("SELECT dxcc, MAX(country) AS country, MIN(qso_date) AS d FROM qso WHERE dxcc NOT IN ('','0') GROUP BY dxcc HAVING substr(MIN(qso_date),1,4)=strftime('%Y','now') ORDER BY d DESC")
                .Select(r => (object)new { country = Convert.ToString(r["country"]), date = Convert.ToString(r["d"]) }).ToList(),
            bestDay = Query("SELECT qso_date AS k, COUNT(*) AS n FROM qso WHERE qso_date<>'' GROUP BY k ORDER BY n DESC, k DESC LIMIT 1")
                .Select(r => (object)new { date = Convert.ToString(r["k"]), n = (long)r["n"]! }).FirstOrDefault(),
            farthest = Farthest(myGrid),
        };
    }

    /// <summary>I cinque QSO più lontani dal mio locatore, uno per nominativo.</summary>
    private List<object> Farthest(string myGrid)
    {
        if (Geo.GridToLatLon(myGrid) is not { } me) return [];
        var best = new Dictionary<string, (double Km, Dictionary<string, object?> R)>();
        foreach (var r in Query("SELECT call, gridsquare, qso_date, band, country, dxcc, (CASE WHEN submode<>'' THEN submode ELSE mode END) AS m FROM qso WHERE length(gridsquare)>=4"))
        {
            if (Geo.GridToLatLon(Convert.ToString(r["gridsquare"])) is not { } p) continue;
            double km = Geo.DistanceKm(me.Lat, me.Lon, p.Lat, p.Lon); var c = Convert.ToString(r["call"])!.ToUpperInvariant();
            if (!best.TryGetValue(c, out var b) || km > b.Km) best[c] = (km, r);
        }
        return best.OrderByDescending(x => x.Value.Km).Take(5).Select(x => (object)new { call = x.Key, km = Math.Round(x.Value.Km), date = Convert.ToString(x.Value.R["qso_date"]), band = Convert.ToString(x.Value.R["band"]), mode = Convert.ToString(x.Value.R["m"]), country = Convert.ToString(x.Value.R["country"]), dxcc = Convert.ToString(x.Value.R["dxcc"]), grid = Convert.ToString(x.Value.R["gridsquare"]) }).ToList();
    }

    public object Awards()
    {
        var dxcc = Query($@"SELECT dxcc, MAX(country) AS country, band, MAX({ConfirmedSql}) AS c FROM qso
                            WHERE dxcc NOT IN ('','0') GROUP BY dxcc, band")
            .GroupBy(r => (string)r["dxcc"]!)
            .Select(g => new
            {
                dxcc = g.Key,
                country = g.Select(r => r["country"] as string).FirstOrDefault(s => !string.IsNullOrEmpty(s)) ?? ("DXCC " + g.Key),
                bands = g.ToDictionary(r => (string)r["band"]!, r => Convert.ToInt64(r["c"]) == 1 ? "C" : "W"),
            }).OrderBy(x => x.country).ToList();
        Dictionary<string, string> Simple(string expr, string where)
        {
            var d = new Dictionary<string, string>();
            foreach (var r in Query($"SELECT {expr} AS k, MAX({ConfirmedSql}) AS c FROM qso WHERE {where} GROUP BY k"))
            {
                var k = Convert.ToString(r["k"]) ?? "";
                if (k.Length > 0) d[k] = Convert.ToInt64(r["c"]) == 1 ? "C" : "W";
            }
            return d;
        }
        // riferimenti ai diplomi calcolati da Log4OM e importati con il QSO
        var refs = new SortedDictionary<string, SortedDictionary<string, string>>();
        foreach (var r in Query($"SELECT {Extra("app_l4ong_qso_award_references")} AS j, {ConfirmedSql} AS c FROM qso WHERE extra LIKE '%award_references%'"))
            foreach (var (code, reference, ok) in AwardRefs(r["j"] as string))
            {
                if (!refs.TryGetValue(code, out var d)) refs[code] = d = new();
                if (ok || Convert.ToInt64(r["c"]) == 1) d[reference] = "C"; else d.TryAdd(reference, "W");
            }
        var wpx = new HashSet<string>();
        foreach (var r in Query("SELECT DISTINCT call FROM qso")) wpx.Add(Geo.WpxPrefix((string)r["call"]!));
        return new
        {
            dxcc,
            waz = Simple("CAST(cqz AS INTEGER)", "cqz<>'' AND CAST(cqz AS INTEGER) BETWEEN 1 AND 40"),
            was = Simple("upper(state)", "state<>'' AND dxcc IN ('291','110','6')"),
            iota = Simple("upper(iota)", "iota<>''"),
            pota = Simple("upper(pota_ref)", "pota_ref<>''"),
            cnty = Simple($"replace(upper({Extra("cnty")}),', ',',')", $"{Extra("cnty")} LIKE '__,%' AND dxcc IN ('291','110','6')"),
            refs,
            grids = Simple("substr(upper(gridsquare),1,4)", "length(gridsquare)>=4"),
            wpx = wpx.Count,
        };
    }

    public static List<(string Code, string Ref, bool Confirmed)> AwardRefs(string? json)
    {
        var l = new List<(string, string, bool)>(); if (string.IsNullOrEmpty(json)) return l;
        try
        {
            using var d = JsonDocument.Parse(json);
            foreach (var e in d.RootElement.EnumerateArray())
            {
                string G(string k) => e.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";
                if (G("AC").Length > 0 && G("R").Length > 0) l.Add((G("AC"), G("R"), G("S") is "CONFIRMED" or "VALIDATED"));
            }
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException) { /* formato sconosciuto: ignorato */ }
        return l;
    }

    /// <summary>Stato di ogni entità DXCC: "C" confermata, "W" collegata. Opzionalmente per una sola banda.</summary>
    public Dictionary<string, string> DxccStatus(string band = "")
    {
        var d = new Dictionary<string, string>();
        var rows = band.Length > 0
            ? Query($"SELECT dxcc, MAX({ConfirmedSql}) AS c FROM qso WHERE dxcc NOT IN ('','0') AND band=$b GROUP BY dxcc", ("$b", band.ToLowerInvariant()))
            : Query($"SELECT dxcc, MAX({ConfirmedSql}) AS c FROM qso WHERE dxcc NOT IN ('','0') GROUP BY dxcc");
        foreach (var r in rows) d[(string)r["dxcc"]!] = Convert.ToInt64(r["c"]) == 1 ? "C" : "W";
        return d;
    }

    // ---------- contest ----------
    /// <summary>I QSO di un contest da un certo momento in poi (AAAAMMGGhhmm, vuoto = tutti), in ordine di tempo.</summary>
    public List<Dictionary<string, string>> ContestQsos(string name, string since) =>
        name.Length == 0 ? new() : Query($"SELECT * FROM qso WHERE extra LIKE '%contest_id%' AND upper({Extra("contest_id")})=upper($n) AND qso_date||substr(time_on||'000000',1,4)>=$s ORDER BY ts, id", ("$n", name), ("$s", since)).Select(RowToQso).ToList();

    /// <summary>Ultimi QSO con un nominativo, dal più recente.</summary>
    public List<Dictionary<string, string>> LastWith(string call, int n) => Query("SELECT * FROM qso WHERE call=$c ORDER BY ts DESC LIMIT $n", ("$c", call.ToUpperInvariant()), ("$n", n)).Select(RowToQso).ToList();

    // ---------- propagazione ----------
    public void AddProp(IEnumerable<KeyValuePair<(string Day, int Hour, string Band, string Dxcc, string Src), int>> rows)
    {
        lock (_lock)
        {
            using var tx = _c.BeginTransaction();
            foreach (var (k, n) in rows)
            {
                using var cmd = Cmd("INSERT INTO prop(day,hour,band,dxcc,src,n) VALUES($d,$h,$b,$x,$s,$n) ON CONFLICT(day,hour,band,dxcc,src) DO UPDATE SET n=n+$n",
                    ("$d", k.Day), ("$h", k.Hour), ("$b", k.Band), ("$x", k.Dxcc), ("$s", k.Src), ("$n", n));
                cmd.Transaction = tx; cmd.ExecuteNonQuery();
            }
            tx.Commit();
            using var old = Cmd("DELETE FROM prop WHERE day < $d", ("$d", DateTime.UtcNow.AddDays(-120).ToString("yyyyMMdd"))); old.ExecuteNonQuery();
        }
    }
    /// <summary>Conteggi per un'entità (o per tutte, con dxcc vuoto) a partire da un giorno.</summary>
    public List<(int Hour, string Band, string Src, long N)> Prop(string dxcc, string fromDay) =>
        Query("SELECT hour, band, src, SUM(n) AS n FROM prop WHERE day >= $f AND ($x = '' OR dxcc = $x) GROUP BY hour, band, src", ("$f", fromDay), ("$x", dxcc))
            .Select(r => ((int)(long)r["hour"]!, (string)r["band"]!, (string)r["src"]!, (long)r["n"]!)).ToList();
    public string? PropSince() => Scalar("SELECT MIN(day) FROM prop") as string;

    // ---------- ROS ----------
    public void AddSwr(DateTime at, string band, double swr, double watt) =>
        Exec("INSERT INTO swr(ts,band,swr,watt) VALUES($t,$b,$s,$w)", ("$t", new DateTimeOffset(at, TimeSpan.Zero).ToUnixTimeSeconds()), ("$b", band), ("$s", swr), ("$w", watt));
    public List<(DateTime At, string Band, double Swr, double Watt)> Swr(DateTime from) =>
        Query("SELECT ts, band, swr, watt FROM swr WHERE ts >= $f ORDER BY ts", ("$f", new DateTimeOffset(from, TimeSpan.Zero).ToUnixTimeSeconds()))
            .Select(r => (DateTimeOffset.FromUnixTimeSeconds((long)r["ts"]!).UtcDateTime, (string)r["band"]!, Convert.ToDouble(r["swr"]), Convert.ToDouble(r["watt"]))).ToList();

    // ---------- coda di upload ----------
    public void Enqueue(long qsoId, string service) =>
        Exec("INSERT OR IGNORE INTO upload_queue(qso_id, service) VALUES($i,$s)", ("$i", qsoId), ("$s", service));
    public void Dequeue(long qsoId, string service) =>
        Exec("DELETE FROM upload_queue WHERE qso_id=$i AND service=$s", ("$i", qsoId), ("$s", service));
    public void QueueError(long qsoId, string service, string err) =>
        Exec("UPDATE upload_queue SET attempts=attempts+1, last_error=$e WHERE qso_id=$i AND service=$s", ("$i", qsoId), ("$s", service), ("$e", err));
    /// <summary>Il servizio ha rifiutato questo QSO: resta in coda con l'errore, ma non si ritenta da solo.</summary>
    public void QueueReject(long qsoId, string service, string err) =>
        Exec("UPDATE upload_queue SET attempts=99, last_error=$e WHERE qso_id=$i AND service=$s", ("$i", qsoId), ("$s", service), ("$e", err));
    public void ResetQueueAttempts() => Exec("UPDATE upload_queue SET attempts=0");
    public void ClearQueue(string? service = null)
    {
        if (service == null) Exec("DELETE FROM upload_queue"); else Exec("DELETE FROM upload_queue WHERE service=$s", ("$s", service));
    }
    public List<(long QsoId, string Service, long Attempts, string LastError)> Queue() =>
        Query("SELECT qso_id, service, attempts, last_error FROM upload_queue ORDER BY qso_id")
            .Select(r => ((long)r["qso_id"]!, (string)r["service"]!, (long)r["attempts"]!, (string)r["last_error"]!)).ToList();

    public List<long> NotSent(string col)
    {
        if (!ColSet.Contains(col)) throw new ArgumentException(col);
        return Query($"SELECT id FROM qso WHERE {col}<>'Y' ORDER BY ts").Select(r => (long)r["id"]!).ToList();
    }

    /// <summary>Copia di sicurezza del database (una al giorno, conserva le ultime 14).</summary>
    public string? DailyBackup(string backupDir)
    {
        Directory.CreateDirectory(backupDir);
        var file = System.IO.Path.Combine(backupDir, $"dxstation_{DateTime.UtcNow:yyyyMMdd}.adi");
        if (File.Exists(file) || Count() == 0) return null;
        File.WriteAllText(file, Adif.Write(All()));
        foreach (var old in Directory.GetFiles(backupDir, "dxstation_*.adi").OrderByDescending(f => f).Skip(14)) File.Delete(old);
        return file;
    }

    /// <summary>Copia coerente del database, compreso ciò che è ancora nel giornale.</summary>
    public void BackupTo(string file)
    {
        lock (_lock) { using var b = new SqliteConnection($"Data Source={file};Pooling=False"); b.Open(); _c.BackupDatabase(b); }
    }

        public void Dispose() => _c.Dispose();
}
