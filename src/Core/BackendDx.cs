using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using DxStation.Core.Dx;

namespace DxStation.Core;

/// <summary>DXpedition, spot, avvisi, contest, diplomi, aggiornamento dei dati del log e del programma.</summary>
public sealed partial class Backend
{
    // ---------- collegamenti con Windows, forniti dall'applicazione ----------
    public Func<string?>? PickWav { get; set; }
    public Func<bool>? AutostartGet { get; set; }
    public Action<bool>? AutostartSet { get; set; }
    /// <summary>L'installer della versione nuova è pronto: l'applicazione si chiude e lo avvia.</summary>
    public Action<string>? InstallUpdate { get; set; }
    public bool SelfUpdate { get; set; } = true;

    private static readonly HttpClient DxHttp = MakeHttp();

    // ---------- livestream di Club Log ----------
    public const string LivestreamBase = "https://clublog.org/livestream/";
    /// <summary>Solo le pagine di livestream di Club Log possono aprirsi dentro la cornice della pagina Livestream.</summary>
    public static bool LivestreamFrameOk(string uri) => uri.StartsWith(LivestreamBase, StringComparison.OrdinalIgnoreCase);
    private object? _lsCache; private DateTime _lsAt;
    /// <summary>Elenco pubblico dei livestream attivi su Club Log (al massimo una richiesta al minuto).</summary>
    private async Task<object> Livestreams()
    {
        if (_lsCache != null && DateTime.UtcNow - _lsAt < TimeSpan.FromSeconds(60)) return _lsCache;
        var list = ParseLivestreams(await DxHttp.GetStringAsync("https://clublog.org/livestreams.php?api=1"));
        _lsCache = list; _lsAt = DateTime.UtcNow; return list;
    }
    /// <summary>[["9N1CA","369","2026-12-26 12:57","https://..."], ...] → nominativo, QSO, ultimo QSO (UTC).</summary>
    public static List<object> ParseLivestreams(string json)
    {
        var o = new List<object>();
        foreach (var r in JsonNode.Parse(json) as JsonArray ?? [])
            if (r is JsonArray a && a.Count >= 3 && a[0]?.ToString() is { Length: > 0 } c)
                o.Add(new { call = c.ToUpperInvariant(), qsos = long.TryParse(a[1]?.ToString(), out var n) ? n : 0, last = a[2]?.ToString() ?? "" });
        return o;
    }
    private static HttpClient MakeHttp()
    {
        var h = new HttpClient(new HttpClientHandler { AutomaticDecompression = System.Net.DecompressionMethods.All }) { Timeout = TimeSpan.FromSeconds(30) };
        h.DefaultRequestHeaders.UserAgent.ParseAdd(AppInfo.UserAgent); return h;
    }

    private string CacheDir => Path.Combine(_dataDir, "cache");
    private List<Dxpedition> _dx = new(); private List<SourceStatus> _dxSources = new(); private readonly HashSet<string> _dxFresh = new();
    private Dictionary<string, List<Dxpedition>> _dxByCall = new();
    private DateTime _dxAt, _feedAt, _updAt, _dxDay = DateTime.UtcNow.Date; private bool _dxBusy; private readonly DateTime _born = DateTime.UtcNow;
    private DxpeditionService? _dxService;
    private readonly AlertEngine _alerts = new();
    private Timer? _dxTimer; private long _summitLast; private bool _summitOn, _summitBusy;
    /// <summary>Ogni quanto si rileggono gli elenchi delle DXpedition.</summary>
    public const int DxRefreshMin = 30;

    private sealed record HeardSpot(long Id, DateTime Time, Spot S, string Band, string Mode);
    private readonly Dictionary<string, List<HeardSpot>> _dxSpots = new(); // spot recenti di ciascuna DXpedition
    private readonly List<(string Key, DateTime Time, object Row)> _spotRows = new(); // ultimi spot, uno per nominativo, banda e modo
    private long _spotSeq;

    public bool SettingOn(string path) => CfgBool(path);

    /// <summary>Avvia tutto ciò che usa internet da solo. Le prove automatiche non lo chiamano.</summary>
    public void StartOnline()
    {
        // la prima volta i QSO già a log ricevono i riferimenti dei diplomi calcolati da DxStation
        if (_db.GetSetting("awards.filled") == null) _ = Task.Run(() => { try { var (c, r, f) = CompleteLog(); _db.SetSetting("awards.filled", "1"); if (c > 0) { Log($"Diplomi calcolati: {c} QSO, {r} riferimenti, {f} campi"); Emit("log.changed", null); } } catch (Exception ex) { Log("Diplomi: " + ex.Message); } });
        _ = Task.Run(() => RefreshDx(true)).ContinueWith(_ => RefreshDx(false));
        _ = Task.Run(LoadFeed); ConnectCluster(auto: true);
        _dxTimer = new Timer(_ => DxTick(), null, 15000, 15000);
    }

    private void DxTick()
    {
        try
        {
            var now = DateTime.UtcNow;
            if (CfgBool("dx.enabled") && now - _dxAt > TimeSpan.FromMinutes(DxRefreshMin)) _ = RefreshDx(false);
            else if (now.Date != _dxDay) { _dxDay = now.Date; Emit("dx.changed", null); }
            if (now - _feedAt > TimeSpan.FromHours(6)) _ = LoadFeed();
            if (now - _born > TimeSpan.FromSeconds(40) && now - _summitAt > TimeSpan.FromSeconds(60)) _ = Summit();
            if (CfgBool("upd.check") && now - _born > TimeSpan.FromSeconds(25) && now - _updAt > TimeSpan.FromHours(24)) _ = CheckUpdate(false);
            if (now - _born > TimeSpan.FromSeconds(60) && now - _ctyTry > TimeSpan.FromHours(24)) _ = RefreshCty();
        }
        catch (Exception ex) { Log("Controllo periodico: " + ex.Message); }
    }

    // ---------- file dei paesi: ogni settimana ----------
    private DateTime _ctyTry;
    private async Task RefreshCty()
    {
        _ctyTry = DateTime.UtcNow; var f = Path.Combine(_dataDir, "cty.csv");
        if (File.Exists(f) && DateTime.UtcNow - File.GetLastWriteTimeUtc(f) < TimeSpan.FromDays(7)) return;
        try { await UpdateCty(); Log($"File dei paesi aggiornato: {_cty.Version}"); } catch (Exception ex) { Log("File dei paesi non aggiornato: " + ex.Message); }
    }
    private async Task UpdateCty()
    {
        var csv = await _online.DownloadCty(); var c = Cty.Parse(csv);
        if (c.EntityCount < 300) throw new Exception("File dei paesi non valido");
        await File.WriteAllTextAsync(Path.Combine(_dataDir, "cty.csv"), csv); _cty = c;
    }

    // ---------- DX cluster ----------
    private List<(string Host, int Port)> Nodes()
    {
        var l = new List<(string, int)>();
        if (Cfg("cluster.host").Length > 0) l.Add((Cfg("cluster.host"), CfgInt("cluster.port", 23)));
        foreach (var n in Cfg("cluster.extra").Split(new[] { '\n', '\r', ',', ';' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)) if (ClusterHub.ParseNode(n) is { } p) l.Add(p);
        return l;
    }
    private string _nodesUsed = "";
    private void ConnectCluster(bool auto)
    {
        var login = Cfg("callsign").Trim();
        if (auto && (!CfgBool("cluster.autoConnect") || login.Length == 0)) return;
        if (login.Length == 0) throw new Exception("Imposta prima il tuo nominativo");
        _nodesUsed = login + string.Join("|", Nodes()); _cluster.Connect(Nodes(), login);
    }
    /// <summary>Dopo il salvataggio delle impostazioni: ricollega solo se nodi o nominativo sono cambiati.</summary>
    private void ReapplyCluster()
    {
        if (_dxTimer == null && !_cluster.Wanted) return;
        if (_cluster.Wanted ? _nodesUsed != Cfg("callsign").Trim() + string.Join("|", Nodes()) : _dxTimer != null && CfgBool("cluster.autoConnect") && _nodesUsed.Length == 0) try { ConnectCluster(true); } catch (Exception ex) { Log("Cluster: " + ex.Message); }
    }

    private DateTime _summitAt;
    private async Task Summit()
    {
        _summitAt = DateTime.UtcNow;
        if (_summitBusy || !CfgBool("cluster.web") || !CfgBool("dx.enabled") || _cluster.Connected) { if (_summitOn && _cluster.Connected) { _summitOn = false; Emit("cluster.web", false); } return; }
        _summitBusy = true;
        try
        {
            var list = DxSummit.Parse(await DxHttp.GetStringAsync(DxSummit.Url), ref _summitLast);
            if (!_summitOn) { _summitOn = true; Log("Spot dalla riserva web DXSummit"); Emit("cluster.web", true); }
            foreach (var (t, s) in list) HandleSpot(s, t);
        }
        catch (Exception ex) { if (_summitOn) { _summitOn = false; Emit("cluster.web", false); Log("DXSummit: " + ex.Message); } }
        finally { _summitBusy = false; }
    }

    // ---------- "già collegata" ----------
    private (Dictionary<string, List<string>> Call, Dictionary<string, List<string>> Dxcc)? _slots;
    private string WorkedText(string call, string dxcc)
    {
        var s = _slots ??= _db.Slots();
        if (s.Call.TryGetValue(call, out var m)) return "✓ " + string.Join(" · ", m.Take(5));
        return dxcc.Length > 0 && s.Dxcc.TryGetValue(dxcc, out m) ? "~ " + string.Join(" · ", m.Take(5)) : "";
    }

    // ---------- spot ----------
    private void OnSpot(Spot s)
    {
        var now = DateTime.UtcNow; var t = now;
        if (s.Time.Length == 4 && int.TryParse(s.Time[..2], out var hh) && int.TryParse(s.Time[2..], out var mm) && hh < 24 && mm < 60)
        {
            t = now.Date.AddHours(hh).AddMinutes(mm); if (t > now.AddMinutes(10)) t = t.AddDays(-1); // lo spot riporta solo ore e minuti
        }
        HandleSpot(s, t);
    }

    private Dxpedition? ActiveDx(string call)
    {
        var now = DateTime.UtcNow;
        lock (_sync) return _dxByCall.TryGetValue(CallsignUtil.Normalize(call), out var l) ? l.FirstOrDefault(d => d.StatusAt(now) == DxStatus.Active && WantedDx(d)) : null;
    }
    private bool WantedDx(Dxpedition d) => CfgBool("dx.special") || !d.IsSpecialEvent;
    private string[] ListOf(string path) => Cfg(path).Split(new[] { '\n', '\r', ',', ';' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    // ---------- stazioni in contest ----------
    private readonly Dictionary<string, DateTime> _inContest = new(); private (DateTime At, string Names) _running;

    /// <summary>Chi ha mandato un messaggio da contest resta segnato per un'ora su quella banda, anche quando poi scrive solo RR73.</summary>
    private bool InContest(string call, string band, string message)
    {
        if (call.Length == 0) return false; var now = DateTime.UtcNow; var k = call + "|" + band;
        lock (_inContest)
        {
            if (WsjtxProtocol.IsContestText(message)) { if (_inContest.Count > 3000) _inContest.Clear(); _inContest[k] = now; return true; }
            return _inContest.TryGetValue(k, out var t) && (now - t).TotalMinutes < 60;
        }
    }

    /// <summary>Contest digitali in corso adesso secondo il calendario, per il suggerimento accanto alla stazione.</summary>
    private string RunningContests()
    {
        var now = DateTime.UtcNow; if ((now - _running.At).TotalMinutes < 5) return _running.Names;
        var l = ContestCatalog.Merge(ContestCatalog.Between(now.Date.AddDays(-3), now.Date.AddDays(1)), _feed.Where(e => e.EndUtc > now && e.StartUtc <= now))
            .Where(e => e.StartUtc <= now && e.EndUtc > now && (e.Modes.Contains("FT") || e.Modes.Contains("Digi", StringComparison.OrdinalIgnoreCase) || e.Modes.Contains("RTTY"))).Select(e => e.Name).Distinct().Take(3);
        return (_running = (now, string.Join(", ", l))).Names;
    }

    private void HandleSpot(Spot s, DateTime t)
    {
        var band = Geo.BandFromMHz(s.FreqKHz / 1000.0); var mode = BandPlan.ModeOf(s.FreqKHz, s.Comment); var norm = CallsignUtil.Normalize(s.Call);
        var dx = ActiveDx(s.Call); var ent = dx?.Entity ?? _cty.Lookup(s.Call); var de = _cty.Lookup(s.Spotter); var sets = Sets(); var id = ent?.Dxcc.ToString() ?? "";
        var key = $"{norm}|{band}|{mode}"; var my = Geo.GridToLatLon(Cfg("grid")); long seq = Interlocked.Increment(ref _spotSeq);
        if (ent != null && de != null && de.Cont.Length > 0 && de.Cont == MyCont) PropNote(norm, id, band, "spot", t); // sentito nel nostro continente
        object row = new
        {
            id = seq, key, ts = new DateTimeOffset(t, TimeSpan.Zero).ToUnixTimeSeconds(), spotter = s.Spotter, freq = s.FreqKHz, call = s.Call, comment = s.Comment, time = t.ToString("HHmm"), band, mode,
            country = ent?.Name ?? "", dxcc = id, cont = ent?.Cont ?? "", lat = ent?.Lat, lon = ent?.Lon, deDxcc = de?.Dxcc.ToString() ?? "", deCountry = de?.Name ?? "",
            km = my is { } m && ent != null ? Math.Round(Geo.DistanceKm(m.Lat, m.Lon, ent.Lat, ent.Lon)) : (double?)null, az = my is { } n && ent != null ? Math.Round(Geo.Bearing(n.Lat, n.Lon, ent.Lat, ent.Lon)) : (double?)null,
            newDxcc = id.Length > 0 && !sets.Dxcc.Contains(id), newBand = id.Length > 0 && band.Length > 0 && !sets.DxccBand.Contains(id + "|" + band),
            worked = sets.Calls.Contains(s.Call), log = WorkedText(s.Call, id),
            dxp = dx != null, fav = dx != null && AlertEngine.IsFavorite(dx, ListOf("dx.favorites")), qsl = dx?.QslVia ?? "", url = dx?.Url ?? "", end = dx?.EndUtc?.ToString("yyyyMMdd") ?? "",
        };
        lock (_sync)
        {
            // un nominativo compare una volta sola per banda e modo: vale lo spot più recente (lo stesso spot può arrivare da più nodi)
            int i = _spotRows.FindIndex(x => x.Key == key);
            if (i >= 0) { if (_spotRows[i].Time > t) return; _spotRows.RemoveAt(i); }
            _spotRows.Add((key, t, row)); if (_spotRows.Count > 600) _spotRows.RemoveRange(0, 100);
        }
        bool wasOn = dx != null && OnAir(dx.Callsign);
        if (dx != null)
            lock (_sync)
            {
                var k = CallsignUtil.Normalize(dx.Callsign); if (!_dxSpots.TryGetValue(k, out var l)) _dxSpots[k] = l = new();
                if (!l.Any(x => x.S.Spotter == s.Spotter && Math.Abs(x.S.FreqKHz - s.FreqKHz) < 0.2 && Math.Abs((x.Time - t).TotalMinutes) < 3)) l.Insert(0, new HeardSpot(seq, t, s, band, mode));
                l.Sort((a, b) => b.Time.CompareTo(a.Time)); if (l.Count > 8) l.RemoveRange(8, l.Count - 8);
            }
        Emit("spot", row);
        if (dx == null) return;
        if (!wasOn) Emit("dx.changed", null);
        if (DateTime.UtcNow - t <= AlertEngine.Window) Alert(dx, s, band, mode, ent);
    }

    private bool OnAir(string call) { lock (_sync) return _dxSpots.TryGetValue(CallsignUtil.Normalize(call), out var l) && l.Count > 0 && DateTime.UtcNow - l[0].Time <= AlertEngine.Window; }

    private void Alert(Dxpedition dx, Spot s, string band, string mode, Entity? ent)
    {
        if (!CfgBool("alert.on") || band.Length == 0 || !ListOf("alert.bands").Contains(band)) return;
        if (mode.Length > 0 && BandPlan.AllModes.Contains(mode) && !ListOf("alert.modes").Contains(mode)) return;
        if (CfgBool("alert.favOnly") && !AlertEngine.IsFavorite(dx, ListOf("dx.favorites"))) return;
        if (!_alerts.IsNew(s.Call, DateTime.UtcNow)) return;
        var title = $"{s.Call} ON AIR – {band} {mode}".TrimEnd();
        var text = $"{ent?.Name ?? dx.EntityName} · {s.FreqKHz.ToString("0.0", CultureInfo.InvariantCulture)} kHz · spot di {s.Spotter}" + (s.Comment.Length > 0 ? "\n" + s.Comment : "");
        Log("Avviso: " + title); Emit("alert", new { title, text, call = s.Call, sound = CfgBool("alert.sound"), kind = CfgInt("alert.kind", 0), file = Cfg("alert.file") });
    }

    // ---------- elenchi ----------
    private async Task RefreshDx(bool offline)
    {
        if (_dxBusy || (!offline && !CfgBool("dx.enabled"))) return;
        _dxBusy = true; if (!offline) _dxAt = DateTime.UtcNow; Emit("dx.busy", !offline);
        try
        {
            _dxService ??= new DxpeditionService(DxHttp, CacheDir, Log);
            var (items, src, fresh) = await _dxService.Refresh(_cty, offline); SetDx(items);
            lock (_sync) { _dxSources = src; foreach (var f in fresh) _dxFresh.Add(f); }
        }
        catch (Exception ex) { Log("DXpedition: " + ex.Message); }
        finally { _dxBusy = false; Emit("dx.busy", false); Emit("dx.changed", null); }
    }

    /// <summary>Imposta l'elenco delle DXpedition (usato anche dalle prove).</summary>
    public void SetDx(List<Dxpedition> items)
    {
        foreach (var d in items) d.Entity ??= DxpeditionService.Resolve(_cty, d.Callsign, d.EntityName);
        lock (_sync) { _dx = items; _dxByCall = items.GroupBy(d => CallsignUtil.Normalize(d.Callsign)).ToDictionary(g => g.Key, g => g.ToList()); }
    }

    private object DxList()
    {
        List<Dxpedition> all; Dictionary<string, List<HeardSpot>> spots; lock (_sync) { all = _dx.ToList(); spots = _dxSpots.ToDictionary(x => x.Key, x => x.Value.ToList()); }
        var now = DateTime.UtcNow; var my = Geo.GridToLatLon(Cfg("grid")); var fav = ListOf("dx.favorites");
        static string D(DateTime? d) => d?.ToString("yyyyMMdd") ?? "";
        return new
        {
            items = all.Where(WantedDx).Select(d =>
            {
                var e = d.Entity; var st = d.StatusAt(now); var l = st == DxStatus.Active ? spots.GetValueOrDefault(CallsignUtil.Normalize(d.Callsign)) ?? [] : []; var id = e?.Dxcc.ToString() ?? "";
                return new
                {
                    call = d.Callsign, entity = e?.Name ?? d.EntityName, dxcc = id, cont = id == "13" ? "AN" : e?.Cont ?? "", cq = e?.Cq, itu = e?.Itu, lat = e?.Lat, lon = e?.Lon, start = D(d.StartUtc), end = D(d.EndUtc), status = st.ToString().ToLowerInvariant(),
                    bands = d.Bands, modes = d.Modes, qsl = d.QslVia, url = d.Url, iota = d.Iota, info = d.Info, sources = d.Sources, special = d.IsSpecialEvent, fav = AlertEngine.IsFavorite(d, fav), fresh = _dxFresh.Contains(d.Callsign),
                    km = my is { } m && e != null ? Math.Round(Geo.DistanceKm(m.Lat, m.Lon, e.Lat, e.Lon)) : (double?)null, az = my is { } n && e != null ? Math.Round(Geo.Bearing(n.Lat, n.Lon, e.Lat, e.Lon)) : (double?)null,
                    log = WorkedText(d.Callsign, id), newDxcc = id.Length > 0 && !Sets().Dxcc.Contains(id), onair = l.Count > 0 && now - l[0].Time <= AlertEngine.Window,
                    spots = l.Select(x => new { ts = new DateTimeOffset(x.Time, TimeSpan.Zero).ToUnixTimeSeconds(), freq = x.S.FreqKHz, band = x.Band, mode = x.Mode, by = x.S.Spotter, comment = x.S.Comment }),
                };
            }).ToList(),
            sources = _dxSources.Select(s => new { name = s.Name, ok = s.Ok, cache = s.FromCache, count = s.Count, error = s.Error, at = s.FetchedUtc is { } f ? new DateTimeOffset(DateTime.SpecifyKind(f, DateTimeKind.Utc)).ToUnixTimeSeconds() : 0 }).ToList(),
            enabled = CfgBool("dx.enabled"), busy = _dxBusy, today = now.ToString("yyyyMMdd"), home = my is { } h ? new { lat = h.Lat, lon = h.Lon, call = Cfg("callsign"), locator = Cfg("grid") } : null,
        };
    }

    // ---------- contest ----------
    private List<IcsEvent> _feed = new(); private DateTime? _feedFetched;
    private async Task LoadFeed() { _feedAt = DateTime.UtcNow; (_feed, _feedFetched) = await ContestFeed.Load(DxHttp, CacheDir, !CfgBool("dx.enabled"), Log); Emit("contest.changed", null); }
    private object ContestList(string from, string to)
    {
        static DateTime P(string s, DateTime d) => DateTime.TryParseExact(s, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var x) ? x : d;
        var a = P(from, DateTime.UtcNow.Date); var b = P(to, a.AddMonths(12)); if (b > a.AddMonths(15)) b = a.AddMonths(15);
        static long U(DateTime d) => new DateTimeOffset(DateTime.SpecifyKind(d, DateTimeKind.Utc)).ToUnixTimeSeconds();
        return new
        {
            items = ContestCatalog.Merge(ContestCatalog.Between(a, b), _feed.Where(e => e.EndUtc > a && e.StartUtc < b)).Select(e => new { name = e.Name, region = (int)e.Region, modes = e.Modes, bands = e.Bands, url = e.Url, start = U(e.StartUtc), end = U(e.EndUtc), feed = e.FromWeeklyFeed }).ToList(),
            fetched = _feedFetched is { } f ? U(f) : 0,
        };
    }

    // ---------- diplomi ----------
    private static readonly string[] BandOrder = ["2190m", "630m", "160m", "80m", "60m", "40m", "30m", "20m", "17m", "15m", "12m", "10m", "6m", "4m", "2m", "1.25m", "70cm", "23cm", "13cm"];
    private static int Bo(string b) => Array.IndexOf(BandOrder, b) is >= 0 and var i ? i : 99;
    private sealed class RefAcc { public string Group = ""; public int N; public string Conf = ""; public bool Ok, Calc = true; public SortedSet<string> Bands = new(Comparer<string>.Create((a, b) => Bo(a) != Bo(b) ? Bo(a).CompareTo(Bo(b)) : string.CompareOrdinal(a, b))); public List<string> Calls = new(); public string Last = ""; public double La, Lo; public int Pos; public HashSet<string> Modes = new(), OkBands = new(); }

    private Dictionary<string, Dictionary<string, RefAcc>> AwardTable(Func<string, bool> want)
    {
        var t = new Dictionary<string, Dictionary<string, RefAcc>>();
        foreach (var q in _db.All())
        {
            string G(string k) => q.GetValueOrDefault(k, ""); var conf = Awards.Conferma(q); var band = G("band");
            foreach (var h in Awards.Of(q, _cty))
            {
                if (!want(h.Code)) continue;
                var def = Awards.Def(h.Code); if (def.Bands.Length > 0 && !def.Bands.Split(' ').Contains(band)) continue;
                if (!t.TryGetValue(h.Code, out var refs)) t[h.Code] = refs = new(StringComparer.OrdinalIgnoreCase);
                if (!refs.TryGetValue(h.Ref, out var a)) refs[h.Ref] = a = new();
                // gli stati di Log4OM: CONFIRMED = confermato, VALIDATED = confermato e valido per il diploma
                bool ok = conf.Length > 0 || h.Status is "CONFIRMED" or "VALIDATED"; a.N++; a.Ok |= ok; a.Calc &= h.Computed; foreach (var c in conf) if (!a.Conf.Contains(c)) a.Conf += c;
                if (a.Group.Length == 0 && !h.Group.Equals(h.Ref, StringComparison.OrdinalIgnoreCase)) a.Group = h.Group;
                if (band.Length > 0) { a.Bands.Add(band); if (ok) a.OkBands.Add(band); } a.Modes.Add(Db.DisplayMode(q)); if (a.Calls.Count < 8 && !a.Calls.Contains(G("call"))) a.Calls.Add(G("call"));
                if (string.CompareOrdinal(G("qso_date"), a.Last) > 0) a.Last = G("qso_date");
                if (Geo.ParseLoc(G("lat"), G("lon")) is { } p) { a.La += p.Lat; a.Lo += p.Lon; a.Pos++; }
            }
        }
        return t;
    }

    private static Dictionary<string, string> Table(string s) => s.Split(';').Select(x => x.Split('=')).ToDictionary(x => x[0], x => x[1]);
    private static readonly Dictionary<string, string> Provinces = Table("AG=Agrigento;AL=Alessandria;AN=Ancona;AO=Aosta;AP=Ascoli Piceno;AQ=L'Aquila;AR=Arezzo;AT=Asti;AV=Avellino;BA=Bari;BG=Bergamo;BI=Biella;BL=Belluno;BN=Benevento;BO=Bologna;BR=Brindisi;BS=Brescia;BT=Barletta-Andria-Trani;BZ=Bolzano;CA=Cagliari;CB=Campobasso;CE=Caserta;CH=Chieti;CI=Carbonia-Iglesias;CL=Caltanissetta;CN=Cuneo;CO=Como;CR=Cremona;CS=Cosenza;CT=Catania;CZ=Catanzaro;EN=Enna;FC=Forlì-Cesena;FE=Ferrara;FG=Foggia;FI=Firenze;FM=Fermo;FR=Frosinone;GE=Genova;GO=Gorizia;GR=Grosseto;IM=Imperia;IS=Isernia;KR=Crotone;LC=Lecco;LE=Lecce;LI=Livorno;LO=Lodi;LT=Latina;LU=Lucca;MB=Monza e Brianza;MC=Macerata;ME=Messina;MI=Milano;MN=Mantova;MO=Modena;MS=Massa-Carrara;MT=Matera;NA=Napoli;NO=Novara;NU=Nuoro;OG=Ogliastra;OR=Oristano;OT=Olbia-Tempio;PA=Palermo;PC=Piacenza;PD=Padova;PE=Pescara;PG=Perugia;PI=Pisa;PN=Pordenone;PO=Prato;PR=Parma;PT=Pistoia;PU=Pesaro e Urbino;PV=Pavia;PZ=Potenza;RA=Ravenna;RC=Reggio Calabria;RE=Reggio Emilia;RG=Ragusa;RI=Rieti;RM=Roma;RN=Rimini;RO=Rovigo;SA=Salerno;SI=Siena;SO=Sondrio;SP=La Spezia;SR=Siracusa;SS=Sassari;SV=Savona;TA=Taranto;TE=Teramo;TN=Trento;TO=Torino;TP=Trapani;TR=Terni;TS=Trieste;TV=Treviso;UD=Udine;VA=Varese;VB=Verbano-Cusio-Ossola;VC=Vercelli;VE=Venezia;VI=Vicenza;VR=Verona;VS=Medio Campidano;VT=Viterbo;VV=Vibo Valentia"),
        Prefectures = Table("01=Hokkaido;02=Aomori;03=Iwate;04=Akita;05=Yamagata;06=Miyagi;07=Fukushima;08=Niigata;09=Nagano;10=Tokyo;11=Kanagawa;12=Chiba;13=Saitama;14=Ibaraki;15=Tochigi;16=Gunma;17=Yamanashi;18=Shizuoka;19=Gifu;20=Aichi;21=Mie;22=Kyoto;23=Shiga;24=Nara;25=Osaka;26=Wakayama;27=Hyogo;28=Toyama;29=Fukui;30=Ishikawa;31=Okayama;32=Shimane;33=Yamaguchi;34=Tottori;35=Hiroshima;36=Kagawa;37=Tokushima;38=Ehime;39=Kochi;40=Fukuoka;41=Saga;42=Nagasaki;43=Kumamoto;44=Oita;45=Miyazaki;46=Kagoshima;47=Okinawa");
    private string RefName(string code, string r, string group) => code switch
    {
        "DXCC" or "DXCC_QSL" or "MARATHON" or "WUST" or "IARUR1" => int.TryParse(r, out var n) && _cty.ByDxcc(n) is { } e ? e.Name : group,
        "WAE" => int.TryParse(r, out var n2) && _cty.ByDxcc(n2) is { } e2 ? e2.Name : r switch { "IT9" => "Sicily", "GM/S" => "Shetland Islands", "TA1" => "European Turkey", "JW/B" => "Bear Island", "4U1V" => "Vienna Intl Ctr", _ => group },
        "WAIP" => Provinces.GetValueOrDefault(r, group), "WAJA" => Prefectures.GetValueOrDefault(r, group),
        "WPX" or "VUCC" => int.TryParse(group, out var n3) && _cty.ByDxcc(n3) is { } e3 ? e3.Name : "", _ => group,
    };

    private object AwardList()
    {
        var t = AwardTable(_ => true);
        var codes = Awards.All.Select(a => a.Code).Concat(t.Keys).Distinct();
        return codes.Select(c =>
        {
            var d = Awards.Def(c); var r = t.GetValueOrDefault(c);
            if (c == "MARATHON") { var (countries, zones, n) = MarathonScore(DateTime.UtcNow.Year.ToString()); return new { code = c, name = $"{d.Name} {DateTime.UtcNow.Year}", total = 0, url = d.Url, bands = "", auto = true, worked = countries + zones, confirmed = 0, qsos = n }; }
            return (object)new { code = c, name = d.Name, total = d.Total, url = d.Url, bands = d.Bands, auto = Awards.Automatic.Contains(c), worked = r?.Count ?? 0, confirmed = r?.Values.Count(x => x.Ok) ?? 0, qsos = r?.Values.Sum(x => x.N) ?? 0 };
        }).ToList();
    }

    private object AwardRefs(string code)
    {
        var d = Awards.Def(code); var t = AwardTable(c => c == code).GetValueOrDefault(code) ?? new();
        return new
        {
            code, name = d.Name, total = d.Total, url = d.Url, bandsOnly = d.Bands, auto = Awards.Automatic.Contains(code),
            refs = t.OrderBy(x => int.TryParse(x.Key, out var n) ? n.ToString("000000") : x.Key, StringComparer.OrdinalIgnoreCase).Select(x => RefRow(code, x.Key, x.Value)).ToList(),
        };
    }
    private object RefRow(string code, string r, RefAcc a) => new
    {
        r, name = RefName(code, r, a.Group), g = a.Group, qsos = a.N, conf = a.Ok, by = a.Conf, bands = string.Join(" ", a.Bands), okBands = string.Join(" ", a.Bands.Where(a.OkBands.Contains)), modes = string.Join(" ", a.Modes.Order()), calls = string.Join(", ", a.Calls),
        last = a.Last.Length == 8 ? $"{a.Last[6..]}/{a.Last[4..6]}/{a.Last[..4]}" : "", lat = a.Pos > 0 ? Math.Round(a.La / a.Pos, 3) : (double?)null, lon = a.Pos > 0 ? Math.Round(a.Lo / a.Pos, 3) : (double?)null,
    };

    /// <summary>Dati per le mappe dei diplomi: contee USA, regioni di un paese, riferimenti con posizione.</summary>
    private object AwardMap(string set)
    {
        bool dark = Cfg("theme") != "light"; var all = _db.All(); bool loaded = all.Count > 0;
        static string J(IEnumerable<string> s, string sep, int n = 99) => string.Join(sep, s.Where(x => x.Length > 0).Distinct().Take(n));
        static string B(IEnumerable<Dictionary<string, string>> g) => J(g.Select(q => q.GetValueOrDefault("band", "")).OrderBy(Bo), " ");
        if (set == "us")
        {
            var us = all.Where(q => q.GetValueOrDefault("dxcc", "") is "291" or "110" or "6").Select(q =>
            {
                var c = q.GetValueOrDefault("cnty", "").Split(',', 2); var st = c.Length == 2 ? c[0].Trim().ToUpperInvariant() : q.GetValueOrDefault("state", "").ToUpperInvariant();
                return (q, st, name: c[^1].Trim());
            }).ToList();
            var ok = us.Where(x => x.st.Length == 2 && x.name.Length > 1).ToList();
            return new
            {
                dark, logLoaded = loaded, anyCounty = ok.Count > 0, usQsos = us.Count, usNoCounty = us.Count - ok.Count,
                counties = ok.GroupBy(x => (x.st, x.name.ToUpperInvariant())).Select(g => new { g.Key.st, g.First().name, qsos = g.Count(), bands = B(g.Select(x => x.q)), modes = J(g.Select(x => Db.DisplayMode(x.q)).Order(), " "), calls = J(g.Select(x => x.q["call"]), ", ", 6), conf = g.Any(x => Awards.Conferma(x.q).Length > 0) }).ToList(),
            };
        }
        if (set == "refs")
        {
            string[] codes = ["IOTA", "POTA", "SOTA", "WWFF", "IIA", "WAIL", "DLI", "WCA", "ECA", "DDFM", "WAP_WADA"]; var t = AwardTable(codes.Contains);
            return new { dark, logLoaded = loaded, awards = codes.Where(c => c is "IOTA" or "POTA" or "SOTA" or "IIA" or "WAIL" or "DLI" || t.ContainsKey(c)).Select(c => new { code = c, name = Awards.Def(c).Name, url = Awards.Def(c).Url, refs = (t.GetValueOrDefault(c) ?? new()).OrderBy(x => x.Key).Select(x => RefRow(c, x.Key, x.Value)).ToList() }).ToList() };
        }
        string[] ids = set switch { "cn" => ["318", "386", "505", "321", "152"], "it" => ["248", "225"], "jp" => ["339"], _ => throw new Exception("Mappa non valida") };
        (string Id, bool Guess)? Place(Dictionary<string, string> q) => set switch
        {
            "cn" => ChinaProvinces.Of(q["call"], q.GetValueOrDefault("state", ""), q.GetValueOrDefault("dxcc", ""), Awards.Stored(q.GetValueOrDefault(Awards.Field))),
            _ => Awards.Of(q, _cty).Where(h => h.Code == (set == "it" ? "WAIP" : "WAJA")).Select(h => ((string, bool)?)(h.Ref, false)).FirstOrDefault(),
        };
        var qs = all.Where(q => ids.Contains(q.GetValueOrDefault("dxcc", ""))).Select(q => (q, r: Place(q))).ToList();
        return new
        {
            dark, set, logLoaded = loaded, qsos = qs.Count, unknown = qs.Where(x => x.r == null).Select(x => x.q["call"]).Distinct().Order().ToList(),
            regions = qs.Where(x => x.r != null).GroupBy(x => x.r!.Value.Id).Select(g => new { id = g.Key, qsos = g.Count(), guess = g.All(x => x.r!.Value.Guess), bands = B(g.Select(x => x.q)), modes = J(g.Select(x => Db.DisplayMode(x.q)).Order(), " "), calls = J(g.Select(x => x.q["call"]), ", ", 8), conf = g.Any(x => Awards.Conferma(x.q).Length > 0) }).ToList(),
        };
    }

    /// <summary>CQ DX Marathon: in un anno solare si contano una volta paesi e zone CQ.</summary>
    private (int Countries, int Zones, int Qsos) MarathonScore(string year)
    {
        var j = JsonSerializer.SerializeToNode(Marathon(year, true), Json)!; return ((int)j["countries"]!.AsArray().Count, j["zones"]!.AsArray().Count, _db.All(new Db.Filter(From: year + "0101", To: year + "1231")).Count);
    }
    private object Marathon(string year, bool exact = false)
    {
        var all = _db.All(); var years = all.Select(q => q.GetValueOrDefault("qso_date", "")).Where(d => d.Length == 8).Select(d => d[..4]).Distinct().OrderDescending().ToList();
        if (!exact && !years.Contains(year)) year = years.FirstOrDefault() ?? DateTime.UtcNow.Year.ToString();
        var c = new Dictionary<string, object>(); var z = new SortedDictionary<int, object>();
        foreach (var q in all.Where(q => q.GetValueOrDefault("qso_date", "").StartsWith(year)))
        {
            object row = new { call = q["call"], date = q["qso_date"], band = q.GetValueOrDefault("band", ""), mode = Db.DisplayMode(q) };
            var dx = q.GetValueOrDefault("dxcc", ""); var hit = Awards.Of(q, _cty).FirstOrDefault(h => h.Code == "WAE"); // i paesi del WAE (Sicilia, Shetland…) contano a parte
            var e = int.TryParse(dx, out var n) ? _cty.ByDxcc(n) : null; var key = hit != null && !hit.Ref.All(char.IsDigit) ? hit.Ref : dx;
            if (key.Length > 0 && key != "0") c.TryAdd(key == dx ? e?.Name ?? "DXCC " + dx : RefName("WAE", key, ""), row);
            if (int.TryParse(q.GetValueOrDefault("cqz", ""), out var zn) && zn is >= 1 and <= 40) z.TryAdd(zn, row);
        }
        return new { year, years, countries = c.OrderBy(x => x.Key).Select(x => new { name = x.Key, qso = x.Value }).ToList(), zones = z.Select(x => new { zone = x.Key, qso = x.Value }).ToList() };
    }

    // ---------- aggiornamento dei dati del log ----------
    private CancellationTokenSource? _refresh; private object? _refreshState;
    private void Progress(object o) { _refreshState = o; Emit("log.refresh", o); }

    /// <summary>Completa tutti i QSO con ciò che si ricava da soli: paese, zone, coordinate, distanza, prefisso, diplomi. Non cambia i valori presenti.</summary>
    public (int Changed, int Refs, int Fields) CompleteLog()
    {
        int changed = 0, refs = 0, fields = 0;
        _db.UpdateAll(q =>
        {
            int before = q.Count; var old = new HashSet<string>(q.Keys);
            EnrichBasic(q); int r = Awards.Fill(q, _cty); int f = q.Keys.Count(k => !old.Contains(k) && k != Awards.Field);
            if (r == 0 && f == 0) return false;
            refs += r; fields += f; changed++; return true;
        });
        InvalidateSets(); return (changed, refs, fields);
    }

    private async Task RefreshLog(bool online, bool confirmations)
    {
        var cts = _refresh = new CancellationTokenSource();
        try
        {
            Progress(new { running = true, step = "Copia di sicurezza", done = 0, total = 0 });
            var dir = Path.Combine(_dataDir, "backup"); Directory.CreateDirectory(dir); var file = Path.Combine(dir, $"prima-aggiornamento_{DateTime.UtcNow:yyyyMMdd_HHmmss}.adi");
            await File.WriteAllTextAsync(file, Adif.Write(_db.All()));
            int conf = 0, cards = 0; var notes = new List<string>();
            if (confirmations)
                foreach (var s in new[] { "lotw", "eqsl" }.Where(s => Secret(s + ".password").Length > 0 && Cfg(s + ".user").Length > 0))
                {
                    Progress(new { running = true, step = "Conferme da " + ServiceName(s), done = 0, total = 0 });
                    try { conf += ((dynamic)await DownloadConfirmations(s)).matched; } catch (Exception ex) { notes.Add($"{ServiceName(s)}: {ex.Message}"); }
                }
            if (online && Cfg("lookup.provider") != "none")
            {
                // una richiesta per nominativo, al più una al secondo, solo per chi ha dati mancanti
                var need = _db.All().Where(q => new[] { "name", "qth", "gridsquare" }.Any(k => !q.ContainsKey(k)) || (q.GetValueOrDefault("dxcc") == "291" && !q.ContainsKey("cnty"))).GroupBy(q => q["call"]).ToList(); int i = 0, bad = 0;
                foreach (var g in need)
                {
                    cts.Token.ThrowIfCancellationRequested(); Progress(new { running = true, step = "Dati dei corrispondenti", done = ++i, total = need.Count });
                    try
                    {
                        if (await _online.Lookup(g.Key) is { } info)
                            foreach (var q0 in g) if (_db.Get(long.Parse(q0["id"])) is { } q && Db.Merge(q, CardFields(info))) { Geometry(q); _db.Save(q); cards++; }
                        bad = 0;
                    }
                    catch (Exception ex) { if (++bad >= 5) { notes.Add("Ricerca online interrotta: " + ex.Message); break; } }
                    await Task.Delay(1000, cts.Token);
                }
            }
            Progress(new { running = true, step = "Paesi, zone e diplomi", done = 0, total = 0 });
            var (changed, refs, fields) = await Task.Run(CompleteLog);
            Log($"Log aggiornato: {changed} QSO completati, {fields} campi, {refs} riferimenti di diplomi, {cards} schede, {conf} conferme");
            Progress(new { running = false, changed, refs, fields, cards, conf, notes, file });
        }
        catch (OperationCanceledException) { CompleteLog(); Progress(new { running = false, cancelled = true }); }
        catch (Exception ex) { Log("Aggiornamento del log: " + ex.Message); Progress(new { running = false, error = ex.Message }); }
        finally { _refresh = null; Emit("log.changed", null); }
    }

    // ---------- aggiornamenti del programma ----------
    private UpdateInfo? _update; private string _updText = ""; private bool _updBusy;
    private static Version ThisVersion => Version.Parse(AppInfo.Version);
    private object UpdateStatus() => new { version = _update?.Version.ToString(3) ?? "", notes = _update?.PageUrl ?? "", text = _updText, busy = _updBusy };
    private async Task CheckUpdate(bool manual)
    {
        if (_updBusy) return; _updAt = DateTime.UtcNow;
        // la versione per Mac non si aggiorna da sola: su GitHub c'è solo l'installer di Windows
        if (!SelfUpdate) { _updText = "Su Mac gli aggiornamenti si installano a mano"; _update = null; if (manual) Emit("update", UpdateStatus()); return; }
        try
        {
            var i = await new UpdateService(DxHttp).CheckAsync(ThisVersion, default);
            _updText = i == null ? $"Hai già l'ultima versione ({AppInfo.Version})" : $"Disponibile la versione {i.Version.ToString(3)}";
            _update = i != null && (manual || i.Version.ToString(3) != Cfg("upd.skip")) ? i : null;
        }
        catch (Exception ex) { _updText = "Controllo non riuscito: " + ex.Message; if (!manual) Log("Aggiornamenti: " + ex.Message); }
        Emit("update", UpdateStatus());
    }
    private async Task DoUpdate()
    {
        if (_update is not { } u || _updBusy) return;
        if (InstallUpdate == null) throw new Exception("L'aggiornamento si installa solo dal programma installato");
        _updBusy = true;
        try
        {
            int last = -1; _updText = "Scaricamento in corso"; Emit("update", UpdateStatus());
            var path = await new UpdateService(DxHttp).DownloadAsync(u, new Progress<double>(p => { int n = (int)(p * 100); if (n / 5 == last) return; last = n / 5; _updText = $"Scaricamento: {n}%"; Emit("update", UpdateStatus()); }), default);
            Log("Aggiornamento scaricato: " + u.Version); _tx.StopNow(); InstallUpdate(path);
        }
        catch (Exception ex) { _updText = "Aggiornamento non riuscito: " + ex.Message; Log(_updText); }
        finally { _updBusy = false; Emit("update", UpdateStatus()); }
    }

    // ---------- impostazioni di DXAllert (solo lettura) ----------
    private static string DxAllertFile => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DXAllert", "settings.json");
    /// <summary>Riprende nodi, preferiti e avvisi da DXAllert; nominativo, locatore e accesso a QRZ.com solo se qui mancano.</summary>
    public List<string> ImportDxAllert(string json)
    {
        var o = JsonNode.Parse(json)!.AsObject(); var got = new List<string>(); string T(string k) => o[k] is JsonValue v ? v.ToString().Trim() : ""; bool B(string k) => T(k).Equals("true", StringComparison.OrdinalIgnoreCase);
        string[] L(string k) => o[k] is JsonArray a ? a.Select(x => x?.ToString() ?? "").Where(x => x.Length > 0).ToArray() : [];
        void Put(string sec, string k, JsonNode v) => _settings[sec]!.AsObject()[k] = v;
        if (Cfg("callsign").Length == 0 && T("Callsign").Length > 0) { _settings["callsign"] = T("Callsign"); got.Add("nominativo"); }
        if (Cfg("grid").Length == 0 && T("Locator").Length > 0) { _settings["grid"] = T("Locator"); got.Add("locatore"); }
        var nodes = L("ClusterNodes").Where(n => ClusterHub.ParseNode(n) is { } p && !Nodes().Any(x => x.Host.Equals(p.Host, StringComparison.OrdinalIgnoreCase) && x.Port == p.Port)).ToList();
        if (nodes.Count > 0) { Put("cluster", "extra", string.Join("\n", ListOf("cluster.extra").Concat(nodes))); got.Add("nodi del cluster"); }
        if (o["UseWebSpotFallback"] != null) Put("cluster", "web", B("UseWebSpotFallback"));
        if (L("Favorites").Length > 0) { Put("dx", "favorites", string.Join("\n", ListOf("dx.favorites").Concat(L("Favorites")).Distinct(StringComparer.OrdinalIgnoreCase))); got.Add("preferiti"); }
        if (o["IncludeSpecialEvents"] != null) Put("dx", "special", B("IncludeSpecialEvents"));
        if (o["AlertOnSpot"] != null)
        {
            Put("alert", "on", B("AlertOnSpot")); Put("alert", "favOnly", B("AlertOnlyFavorites")); Put("alert", "sound", B("AlertSound")); if (int.TryParse(T("AlertSoundKind"), out var k)) Put("alert", "kind", k); Put("alert", "file", T("AlertSoundFile"));
            if (L("Bands").Length > 0) Put("alert", "bands", string.Join(",", L("Bands"))); if (L("Modes").Length > 0) Put("alert", "modes", string.Join(",", L("Modes"))); got.Add("avvisi");
        }
        if (Cfg("lookup.qrzUser").Length == 0 && T("QrzUser").Length > 0 && T("QrzPasswordProtected").Length > 0)
            try
            {
                var pw = System.Text.Encoding.UTF8.GetString(Platform.Secrets.Unprotect(Convert.FromBase64String(T("QrzPasswordProtected"))));
                Put("lookup", "qrzUser", T("QrzUser")); SetSecret("lookup.qrzPassword", pw); if (Cfg("lookup.provider") == "none") Put("lookup", "provider", "qrz"); got.Add("accesso a QRZ.com");
            }
            catch (Exception ex) when (ex is FormatException or System.Security.Cryptography.CryptographicException) { }
        _db.SetSetting("settings", _settings.ToJsonString()); return got;
    }

    private async Task<object?> HandleDx(string cmd, JsonNode? a)
    {
        switch (cmd)
        {
            case "test.spot": if (_dxTimer == null && ClusterClient.ParseSpot(S(a, "line")) is { } ts) OnSpot(ts); return true; // solo per le prove, mai con internet attivo
            case "dx.list": return DxList();
            case "livestreams": return await Livestreams();
            case "dx.refresh": if (!CfgBool("dx.enabled")) throw new Exception("Gli elenchi delle DXpedition sono disattivati nelle Impostazioni"); if (DateTime.UtcNow - _dxAt < TimeSpan.FromMinutes(2)) throw new Exception("Elenchi aggiornati da poco: riprova fra un paio di minuti"); await RefreshDx(false); return DxList();
            case "dx.spots": lock (_sync) return _spotRows.Select(x => x.Row).ToList();
            case "dx.favorite":
            {
                var c = S(a, "call").Trim().ToUpperInvariant(); var l = ListOf("dx.favorites").ToList(); if (l.RemoveAll(x => x.Equals(c, StringComparison.OrdinalIgnoreCase)) == 0) l.Add(c);
                _settings["dx"]!["favorites"] = string.Join("\n", l); _db.SetSetting("settings", _settings.ToJsonString()); Emit("dx.changed", null); return new { favorites = Cfg("dx.favorites") };
            }
            case "dx.importDxAllert":
            {
                if (!File.Exists(DxAllertFile)) throw new Exception("DXAllert non risulta usato su questo PC");
                var got = ImportDxAllert(await File.ReadAllTextAsync(DxAllertFile)); _online = new Online(Cfg, Secret); ReapplyCluster(); Emit("dx.changed", null); return new { got };
            }
            case "contest.list": return ContestList(S(a, "from"), S(a, "to"));
            case "alert.test": Emit("alert", new { title = "DxStation", text = "Prova dell'avviso: così ti avverto quando una DXpedition va in aria", call = "", sound = true, kind = I(a, "kind", 0), file = S(a, "file") }); return true;
            case "alert.pickWav": return new { file = PickWav?.Invoke() ?? "" };
            case "award.list": return await Task.Run(AwardList);
            case "award.refs": return await Task.Run(() => AwardRefs(S(a, "code")));
            case "award.map": return await Task.Run(() => AwardMap(S(a, "set")));
            case "award.marathon": return await Task.Run(() => Marathon(S(a, "year")));
            case "log.refresh": if (_refresh != null) throw new Exception("L'aggiornamento del log è già in corso"); _ = Task.Run(() => RefreshLog(S(a, "online") == "true", S(a, "confirmations") == "true")); return true;
            case "log.refreshStop": _refresh?.Cancel(); return true;
            case "log.refreshStatus": return _refresh == null ? null : _refreshState;
            case "win.get": return new { shell = AutostartGet != null, autostart = AutostartGet?.Invoke() ?? false, dxallert = File.Exists(DxAllertFile) };
            case "win.autostart": AutostartSet?.Invoke(S(a, "on") == "true"); return new { autostart = AutostartGet?.Invoke() ?? false };
            case "update.status": return UpdateStatus();
            case "update.check": await CheckUpdate(true); return UpdateStatus();
            case "update.install": await DoUpdate(); return UpdateStatus();
            case "update.skip": if (_update != null) { _settings["upd"]!["skip"] = _update.Version.ToString(3); _db.SetSetting("settings", _settings.ToJsonString()); _update = null; } return UpdateStatus();
            default: throw new Exception("Comando sconosciuto: " + cmd);
        }
    }
}
