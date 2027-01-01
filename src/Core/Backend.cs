using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using DxStation.Core.Digital;

namespace DxStation.Core;

/// <summary>Motore dell'applicazione: riceve i comandi dall'interfaccia e le invia gli eventi.</summary>
public sealed partial class Backend : IDisposable
{
    public static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public event Action<string, object?>? Event;

    private readonly string _dataDir, _resDir;
    private readonly Db _db;
    private Cty _cty;
    private Online _online;
    private readonly ClusterHub _cluster = new();
    private readonly RigClient _rig = new();
    private JsonObject _settings;
    private readonly Timer _timer5s, _timerQueue;
    private readonly SemaphoreSlim _queueLock = new(1, 1);
    private readonly HashSet<string> _blocked = new();
    private readonly object _sync = new();
    private readonly List<object> _decodes = new();
    private (HashSet<string> Calls, HashSet<string> Dxcc, HashSet<string> DxccBand, HashSet<string> Grids, HashSet<string> CallBand)? _sets;
    /// <summary>Decodifica originale, conservata per poter chiamare la stazione.</summary>
    private sealed record RawDecode(long Id, string Call, string Band, DateTime At, WsjtxMessage Msg);
    private readonly List<RawDecode> _raw = new();
    private long _decodeSeq;

    /// <summary>Nome con cui DxStation si presenta agli altri programmi.</summary>
    public const string OwnId = "DxStation";
    private readonly Receiver _rx = new();
    private readonly Receiver _listen = new() { Decode = false }; private string _listenError = ""; private readonly object _rxGate = new(); // ascolto della pagina Radio: mai insieme al ricevitore FT8
    private readonly TxEngine _tx;
    private string _rxError = "";
    /// <summary>Sorgente audio: di norma la scheda del PC; le prove ne usano una finta.</summary>
    public Func<string, string, IAudioSource> AudioSource { get; set; } = (id, ch) => Platform.AudioHw.Source(id, ch);

    public Func<string, IAudioSink> AudioSink { get; set; }

    private sealed record ClientState(bool Alive, string Mode, ulong DialFreq, string DxCall, bool Transmitting, bool TxEnabled);

    private static readonly string[] SecretNames =
    [
        "lookup.qrzPassword", "lookup.hamqthPassword", "qrz.apiKey", "clublog.token", "clublog.password", "clublog.apiKey",
        "eqsl.password", "hrdlog.code", "lotw.password",
    ];

    private const string DefaultSettings = """
    { "callsign":"", "grid":"", "operator":"", "power":"100", "antenna":"", "rigName":"", "myName":"", "myStreet":"", "myPostal":"", "myCity":"", "myCnty":"", "myState":"", "solar":true, "profile":"", "profiles":[],
      "lang":"it", "theme":"dark", "setupDone":false,
      "rx": {"device":"","channel":"left","mode":"FT8","dial":14.074,"autoStart":false,"fmin":200,"fmax":3500,"restoreDial":false,"saveWav":"none","wavDir":"","allTxt":"none"},
      "tx": {"dxMode":"","foxStreams":5,"foxFreq":300,"foxAuto":true,"superfox":false,"device":"","ptt":"","port":"","freq":1500,"hold":false,"level":30,"auto":true,"delay":200,"watchdog":6,"answer":true,"parity":0,"cqDir":"","rxFreq":1500,"skipTx1":false,"rrr":false,"ansB4":true,"wanted":"","wantedOnly":false,
             "out":"both","audioSrc":"","tuneSecs":10,"memTx":false,"memTune":false,"levels":{},"tuneLevels":{},"cwid":false,"cwidEvery":0,"qsyTx":true,"autoDxcc":true,"autoBand":true,"autoGrid":false,"autoIdle":10,"autoMatch":"","autoMatchOn":false},
      "cw": {"port":"","key":"rts","ptt":"dtr","wpm":25,"lead":50,"fmin":300,"fmax":1100,"engine":"ai","grey":true,"macros":[]},
      "rtty": {"center":1500,"reverse":false,"afc":true,"usos":true,"squelch":3,"macros":[],"rig":"rtty","fskPort":"","fskLine":"rts","fskInvert":false,"markHz":2125,"baud":45.45,"shift":170},
      "sstv": {"txMode":"Scottie 1","text1":"{MYCALL}","text2":"","rst":"595"},
      "contest": {"on":false,"id":"","name":"","since":"","until":"","start":1,"exch":"","cut":false,"macros":[],"pts":1,"mult":"","scope":"band","dupeMode":true,"esm":true,"run":true,"goal":0,"cat":{}}, "rec": {"on":true}, "swr": {"on":true},
      "backup": {"auto":true,"cloud":"","rec":true,"keep":10},
      "ui": {"region":0,"miles":false,"font":"","fontSize":13,"decFont":"","decSize":13,"sep":true,"newestBottom":false,"country":"name","hidePartial":false,"txToQso":true,"zoom":"auto"},
      "log": {"how":"auto","rtty":false,"reports":false,"distance":false,"clearDx":false,"myCall":false,"myGrid":false,"sinceOn":false,"since":""},
      "psk": {"send":false},
      "spot": {"via":"none","confirmed":true},
      "out": {"enabled":false,"host":"127.0.0.1","port":2237,"accept":false,"notify":true,"restore":false,"adif":false,"filter":"all","hide":"",
              "tcp":false,"tcpHost":"127.0.0.1","tcpPort":52001,"udp2":false,"udp2Host":"127.0.0.1","udp2Port":2333},
      "lookup": {"provider":"none","qrzUser":"","hamqthUser":""},
      "qrz": {"enabled":false,"realtime":true},
      "clublog": {"enabled":false,"realtime":true,"callsign":""},
      "eqsl": {"enabled":false,"realtime":true,"user":"","qthNickname":""},
      "hrdlog": {"enabled":false,"realtime":true,"callsign":""},
      "lotw": {"enabled":false,"realtime":false,"user":"","location":"","tqslPath":""},
      "cluster": {"host":"dxc.ve7cc.net","port":23,"autoConnect":true,"extra":"","web":true},
      "dx": {"enabled":true,"special":false,"favorites":""},
      "alert": {"on":true,"favOnly":false,"sound":true,"kind":0,"file":"","bands":"160m,80m,60m,40m,30m,20m,17m,15m,12m,10m,6m","modes":"CW,SSB,FT8,FT4,RTTY"},
      "upd": {"check":true,"skip":""}, "win": {"tray":false},
      "rig": {"enabled":false,"type":"rigctld","host":"127.0.0.1","port":4532,"omniRig":1,
              "serial":"","baud":0,"dataBits":8,"stopBits":1,"handshake":"none","dtr":"","rts":"","poll":1,"mode":"data","modeSet":1,"split":"none"} }
    """;

    public Backend(string dataDir, string resourceDir)
    {
        _dataDir = dataDir; _resDir = resourceDir;
        Directory.CreateDirectory(Path.Combine(dataDir, "logs"));
        string? restored = null; try { restored = FullBackup.ApplyPending(dataDir); } catch (Exception ex) { Log("Ripristino non riuscito: " + ex.Message); }
        _db = new Db(Path.Combine(dataDir, "dxstation.db"));
        _settings = LoadSettings();
        _cty = LoadCty();
        _online = new Online(Cfg, Secret);
        AudioSink = id => Platform.AudioHw.Sink(id, Cfg("tx.out"));

        _cluster.SpotReceived += OnSpot;
        _cluster.Line += l => Emit("cluster.line", l);
        _cluster.StatusChanged += (ok, msg) => Emit("cluster.status", new { connected = ok, message = msg, wanted = _cluster.Wanted });
        _rig.Changed += OnRigChanged; _rx.SlotAudio += OnSlotAudio;

        _timer5s = new Timer(_ => Tick5s(), null, 5000, 5000);
        _timerQueue = new Timer(_ => _ = Task.Run(async () => { await AutoSync(false); await ProcessQueue(); }), null, 20000, 300000);
        _rx.KnownCall = c => _cty.EntityCount < 300 || _cty.Lookup(c) != null;
        _rx.Line += l => Emit("rx.line", Convert.ToBase64String(l));
        _rx.Decoded += OnOwnDecode;
        _listen.Line += l => Emit("listen.line", Convert.ToBase64String(l));
        _listen.Failed += m => { _listenError = m; Log("Ascolto radio: " + m); Emit("toast", new { kind = "error", text = "Ascolto radio: " + m }); EmitOwn(); Emit("listen", ListenStatus()); };
        _rx.SlotDone += () => { Emit("rx", RxStatus()); if (_hunt.On) Task.Run(AutoStep); };
        _rx.Failed += m => { _rxError = m; Log("Ricevitore: " + m); Emit("toast", new { kind = "error", text = "Ricevitore: " + m }); Emit("rx", RxStatus()); };
        _tx = new TxEngine(_rx)
        {
            OpenSink = () => AudioSink(Cfg("tx.device")), Forbid = TxForbidden, Tone = SplitTone, BeforeTx = BeforeTx, AfterTx = AfterTx, WantId = WantCwId, OpenPtt = OpenPtt,
        };
        _tx.Changed += () => { EmitOwn(); Emit("tx", TxStatus()); SendStatus(); LogTx(); };
        _tx.Notice += (kind, text) => { Log("Trasmissione: " + text); Emit("toast", new { kind, text }); };
        _tx.Seq.Completed += q => Task.Run(() => LogOwnQso(q));
        _fox.Completed += q => Task.Run(() => LogOwnQso(q));
        _fox.Notice += text => { Log("Fox: " + text); Emit("toast", new { kind = "warn", text }); };
        _rx.SlotAudio += SuperFoxSlot;
        // QSO fatto: non si richiama, anche se il log chiede conferma e non è ancora salvato. A parte: qui la sequenza è bloccata
        _tx.Seq.Completed += q => Task.Run(() => { lock (_huntLock) if (_hunt.On) _hunt.Skip(q.Call, Geo.BandFromMHz(RxDial()), DateTime.UtcNow, TimeSpan.FromHours(12)); });
        ApplyTx(); StartCw(); StartRtty(); StartSstv(); StartExtras(); if (restored != null) { Log(restored); _logChangedAt = DateTime.UtcNow; }
        StartListeners();
        if (CfgBool("rx.autoStart"))
            try { StartRx(); } catch (Exception ex) { _rxError = ex.Message; Log("Avvio del ricevitore non riuscito: " + ex.Message); }
        try { var f = _db.DailyBackup(Path.Combine(dataDir, "backup")); if (f != null) Log("Backup creato: " + f); }
        catch (Exception ex) { Log("Backup non riuscito: " + ex.Message); }
        Log($"Avvio DxStation {AppInfo.Version}, {_db.Count()} QSO, cty {_cty.Version} ({_cty.EntityCount} entità)");
    }

    // ================= infrastruttura =================
    private void Emit(string name, object? data) { try { Event?.Invoke(name, data); } catch { } }

    private void Log(string msg)
    {
        try
        {
            var file = Path.Combine(_dataDir, "logs", "dxstation.log");
            if (File.Exists(file) && new FileInfo(file).Length > 2_000_000) File.Move(file, file + ".old", true);
            var now = DateTime.UtcNow;
            lock (_sync) File.AppendAllText(file, $"{now:yyyy-MM-dd HH:mm:ss}Z {msg}\r\n");
            Emit("applog", new { t = now.ToString("yyyy-MM-dd HH:mm:ss"), level = LogLevel(msg), text = msg });
        }
        catch { }
    }

    private Cty LoadCty()
    {
        foreach (var p in new[] { Path.Combine(_dataDir, "cty.csv"), Path.Combine(_resDir, "data", "cty.csv") })
        {
            try { if (File.Exists(p)) { var c = Cty.Load(p); if (c.EntityCount > 300) return c; } }
            catch (Exception ex) { Log("cty.csv non leggibile: " + ex.Message); }
        }
        return Cty.Parse("");
    }

    private JsonObject LoadSettings()
    {
        var s = JsonNode.Parse(DefaultSettings)!.AsObject();
        try
        {
            var saved = _db.GetSetting("settings");
            if (saved != null)
            {
                var old = JsonNode.Parse(saved)!.AsObject(); Merge(s, old);
                // fino alla 1.6.0 di base il modo della radio non si toccava: per FT8, FT4 e FT2 serve DATA-U (una volta sola, poi vale la scelta dell'utente)
                if (old["rig"] is JsonObject r && r["modeSet"] == null) s["rig"]!["mode"] = "data";
                // DxStation si collega da solo al cluster, come faceva DXAllert (una volta sola, poi vale la scelta dell'utente)
                if (old["dx"] == null) s["cluster"]!["autoConnect"] = true;
            }
        }
        catch (Exception ex) { Log("Impostazioni danneggiate, uso i valori predefiniti: " + ex.Message); }
        s.Remove("udp"); s.Remove("digital"); // voci di versioni precedenti
        return s;
    }

    private static void Merge(JsonObject target, JsonObject src)
    {
        foreach (var kv in src)
        {
            if (kv.Value is JsonObject so && target[kv.Key] is JsonObject to) Merge(to, so);
            else if (kv.Value is JsonArray arr && target[kv.Key] is null or JsonArray) target[kv.Key] = arr.DeepClone();
            else if (kv.Value is JsonValue && (target[kv.Key] is null or JsonValue)) target[kv.Key] = kv.Value.DeepClone();
        }
    }

    private string Cfg(string path)
    {
        JsonNode? n = _settings;
        foreach (var p in path.Split('.')) n = (n as JsonObject)?[p];
        return n is JsonValue v ? v.ToString() : "";
    }
    private bool CfgBool(string path) => Cfg(path).Equals("true", StringComparison.OrdinalIgnoreCase);
    private int CfgInt(string path, int def) => int.TryParse(Cfg(path), out var i) ? i : def;

    private string Secret(string name)
    {
        var v = _db.GetSetting("secret:" + name);
        if (string.IsNullOrEmpty(v)) return "";
        try { return Encoding.UTF8.GetString(Platform.Secrets.Unprotect(Convert.FromBase64String(v))); }
        catch { return ""; }
    }

    private void SetSecret(string name, string value)
    {
        if (!SecretNames.Contains(name)) return;
        if (value.Length == 0) { _db.DeleteSetting("secret:" + name); return; }
        _db.SetSetting("secret:" + name, Convert.ToBase64String(Platform.Secrets.Protect(Encoding.UTF8.GetBytes(value))));
    }

    private void StartListeners()
    {
        StartRig(); StartOutputs();
        EmitOwn();
    }

    private void Tick5s() { PropFlush(); BackupTick(); EmitOwn(); if (_rx.Running) Emit("rx", RxStatus()); if (_listen.Running) Emit("listen", ListenStatus()); }

    private object OwnStatus()
    {
        var c = OwnClient();
        return new { alive = c.Alive, mode = c.Mode, dialMHz = c.DialFreq / 1e6, band = Geo.BandFromMHz(c.DialFreq / 1e6), dxCall = c.DxCall, tx = c.Transmitting, txEnabled = c.TxEnabled, listen = _listen.Running };
    }
    private void EmitOwn() => Emit("own", OwnStatus());

    // ================= decodifiche =================
    private void OnDecode(ClientState c, WsjtxMessage m)
    {
        var (call, grid, cq) = WsjtxProtocol.ParseDecodeText(m.Message);
        var band = Geo.BandFromMHz(c.DialFreq / 1e6);
        var ent = call.Length > 0 ? _cty.Lookup(call) : null;
        var sets = Sets();
        var dx = ent?.Dxcc.ToString() ?? "";
        var pos = Geo.GridToLatLon(grid) ?? (ent != null ? (ent.Lat, ent.Lon) : ((double, double)?)null);
        var t = TimeSpan.FromMilliseconds(m.TimeMs);
        long did = Interlocked.Increment(ref _decodeSeq);
        bool contest = InContest(call, band, m.Message); var dxp = call.Length > 0 ? ActiveDx(call) : null;
        if (call.Length > 0 && ent != null && band.Length > 0 && m.Id == OwnId) PropNote(call, dx, band, "rx", DateTime.UtcNow);
        if (call.Length > 0)
            lock (_sync)
            {
                _raw.Add(new RawDecode(did, call, band, DateTime.UtcNow, m));
                if (_raw.Count > 1200) _raw.RemoveRange(0, 300);
            }
        var d = new
        {
            id = did, time = $"{t.Hours:00}{t.Minutes:00}{t.Seconds:00}", snr = m.Snr, dt = Math.Round(m.Dt, 1), df = m.Df,
            mode = m.Mode, message = m.Message, call, grid, cq, band, ts = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            country = ent?.Name ?? "", prefix = ent?.Prefix ?? "", dxcc = dx, cont = ent?.Cont ?? "",
            lat = pos?.Item1, lon = pos?.Item2, approx = grid.Length == 0,
            newDxcc = dx.Length > 0 && !sets.Dxcc.Contains(dx),
            newBand = dx.Length > 0 && !sets.DxccBand.Contains(dx + "|" + band),
            newGrid = grid.Length == 4 && !sets.Grids.Contains(grid),
            worked = call.Length > 0 && sets.Calls.Contains(call),
            workedBand = call.Length > 0 && sets.CallBand.Contains(call + "|" + band),
            contest, contests = contest ? RunningContests() : "", dxp = dxp != null, end = dxp?.EndUtc?.ToString("yyyyMMdd") ?? "",
        };
        lock (_sync) { _decodes.Add(d); if (_decodes.Count > 800) _decodes.RemoveRange(0, 200); }
        Emit("decode", d);
    }

    private (HashSet<string> Calls, HashSet<string> Dxcc, HashSet<string> DxccBand, HashSet<string> Grids, HashSet<string> CallBand) Sets()
    {
        lock (_sync) return _sets ??= _db.WorkedSets(CfgBool("log.myCall") ? Cfg("callsign") : "", CfgBool("log.myGrid") ? Cfg("grid") : "", CfgBool("log.sinceOn") ? Cfg("log.since") : "");
    }
    private void InvalidateSets() { lock (_sync) { _sets = null; _slots = null; } _logChangedAt = DateTime.UtcNow; Interlocked.Increment(ref _logVer); }
    private long _logVer;

    // ================= ricevitore interno (FT8, FT4, FT2) =================
    private object RxStatus() => new
    {
        running = _rx.Running, audio = _rx.HasAudio, level = Math.Round(_rx.LevelDb, 1), clip = _rx.Clipping, error = _rxError,
        mode = Cfg("rx.mode"), dial = RxDial(), band = Geo.BandFromMHz(RxDial()), fromRig = _rig.Connected, slot = FtxMode.ByName(Cfg("rx.mode")).Slot,
        lastMs = _rx.LastMs, lastCount = _rx.LastCount, device = Cfg("rx.device"), channel = Cfg("rx.channel"),
        maxHz = Receiver.WfMaxHz, bins = Receiver.WfBins, listen = _listen.Running,
    };

    /// <summary>Ascolto dalla pagina Radio: waterfall in qualunque modo, senza decodifica. Accenderlo spegne il ricevitore FT8 e viceversa.</summary>
    private object ListenStatus() => new { running = _listen.Running, audio = _listen.HasAudio, error = _listenError, ft8 = _rx.Running, mode = Cfg("rx.mode"), maxHz = Receiver.WfMaxHz, bins = Receiver.WfBins };

    private void Listen(bool on)
    {
        lock (_rxGate)
        {
            _listenError = "";
            if (on) { if (_rx.Running) StopRx(); lock (_cwDec) _cwDec.Reset(); _listen.Start(AudioSource(Cfg("rx.device"), Cfg("rx.channel"))!, FtxMode.Ft8); } else _listen.Stop();
        }
        Log(on ? "Ascolto radio avviato" : "Ascolto radio fermato"); EmitOwn(); Emit("listen", ListenStatus());
    }

    private void StartRx()
    {
        _cwKey.Stop(); // la radio sta per cambiare modo
        lock (_rxGate)
        {
        if (_listen.Running) { _listen.Stop(); Emit("listen", ListenStatus()); }
        _rxError = "";
        _rx.MinFreq = CfgInt("rx.fmin", 200); _rx.MaxFreq = CfgInt("rx.fmax", 3500);
        _rx.Start(AudioSource(Cfg("rx.device"), Cfg("rx.channel")), FtxMode.ByName(Cfg("rx.mode")));
        EmitOwn(); _restoreDial = CfgBool("rx.restoreDial"); _ = Task.Run(PrepareRig);
        Log($"Ricevitore avviato: {Cfg("rx.mode")}"); Emit("listen", ListenStatus());
        }
    }

    private void StopRx()
    {
        _tx.StopNow(); _ = EndSplit(); SaveDial();
        if (_hunt.On) AutoOff("Chiamata automatica fermata: la ricezione si è fermata");
        _rx.Stop();
        EmitOwn(); Emit("rx", RxStatus()); Emit("listen", ListenStatus());
    }

    // ================= trasmettitore interno =================
    private bool TxReady => Cfg("tx.device").Length > 0 && Cfg("tx.ptt").Length > 0;

    private void ApplyTx()
    {
        _tx.Seq.SetStation(Cfg("callsign"), Cfg("grid")); _tx.Seq.AutoAnswer = CfgBool("tx.answer") || _hunt.On && _hunt.CqOnly; _tx.Seq.CqDir = Cfg("tx.cqDir");
        _tx.Seq.SkipTx1 = CfgBool("tx.skipTx1"); _tx.Seq.UseRrr = CfgBool("tx.rrr"); _tx.Seq.Ignore = c => !CfgBool("tx.ansB4") && Sets().CallBand.Contains(c + "|" + Geo.BandFromMHz(RxDial())) || _hunt.On && _hunt.Skipped(c, Geo.BandFromMHz(RxDial()), DateTime.UtcNow); // chi è stato lasciato non riceve risposta per un'ora
        _tx.Freq = Math.Clamp(CfgInt("tx.freq", 1500), 200, 3000); _tx.TuneSeconds = Math.Clamp(CfgInt("tx.tuneSecs", 10), 3, 60); ApplyLevels();
        ApplyDxMode();
        _tx.PttDelay = Math.Clamp(CfgInt("tx.delay", 200), 0, 500) / 1000.0; _tx.WatchdogMinutes = Math.Clamp(CfgInt("tx.watchdog", 6), 1, 30);
        lock (_huntLock) { _hunt.NewDxcc = CfgBool("tx.autoDxcc"); _hunt.NewBand = CfgBool("tx.autoBand"); _hunt.NewGrid = CfgBool("tx.autoGrid"); _hunt.Match = CfgBool("tx.autoMatchOn") ? Cfg("tx.autoMatch") : ""; /* la casella accende il filtro, il testo resta */ _hunt.IdleMinutes = Math.Clamp(CfgInt("tx.autoIdle", 10), 1, 120); }
    }

    // ================= Fox e Hound (DXpedition, solo FT8) =================
    private readonly FoxEngine _fox = new();
    private string DxMode => Cfg("rx.mode") == "FT8" && Cfg("tx.dxMode") is "fox" or "hound" ? Cfg("tx.dxMode") : "";

    /// <summary>Hound con SuperFox: l'intervallo pari del Fox passa anche dal lettore SuperFox, e i messaggi vanno alla sequenza come gli altri.</summary>
    private void SuperFoxSlot(float[] audio, DateTime start, FtxMode m, int n)
    {
        if (m != FtxMode.Ft8 || DxMode != "hound" || !CfgBool("tx.superfox") || (long)(start - DateTime.UnixEpoch).TotalSeconds / 15 % 2 != 0) return;
        _ = Task.Run(() =>
        {
            try { foreach (var x in SuperFoxDecoder.Decode(audio)) OnOwnDecode(new FtxDecode(x.Text, x.Freq, x.Dt, x.Snr, 0, false), start, m); }
            catch (Exception ex) { Log("SuperFox: " + ex.Message); }
        });
    }

    private void ApplyDxMode()
    {
        var dm = DxMode;
        _tx.Hound = dm == "hound"; _tx.HoundStays = dm == "hound" && CfgBool("tx.superfox");
        if (dm == "fox")
        {
            _fox.SetStation(Cfg("callsign"), Cfg("grid")); _fox.Streams = Math.Clamp(CfgInt("tx.foxStreams", 5), 1, 5);
            _fox.BaseFreq = Math.Clamp(CfgInt("tx.foxFreq", 300), 200, 2700); _fox.AutoQueue = CfgBool("tx.foxAuto");
            if (_tx.Fox == null) { _tx.StopNow(); _fox.Reset(); _tx.Fox = _fox; Log("Modo Fox attivo"); }
            _tx.Freq = _fox.BaseFreq;
        }
        else if (_tx.Fox != null) { _tx.StopNow(); _tx.Fox = null; Log("Modo Fox spento"); }
    }

    private object FoxStatus() => new
    {
        streams = _fox.Streams, freq = (int)_fox.BaseFreq, auto = _fox.AutoQueue,
        hounds = _fox.Hounds.OrderBy(h => h.State).ThenBy(h => h.Heard).Select(h => new { call = h.Call, grid = h.Grid, snr = h.Snr, df = (int)h.Freq, state = h.State.ToString().ToLowerInvariant(), tries = h.Tries, sent = h.Sent, rcvd = h.Rcvd, age = (int)(DateTime.UtcNow - h.Heard).TotalSeconds }).ToList(),
    };

    // ================= chiamata automatica =================
    private readonly AutoCaller _hunt = new();
    private readonly object _huntLock = new();

    private object AutoSet(bool on)
    {
        if (on && DxMode != "") throw new Exception("La chiamata automatica non funziona in modo Fox o Hound");
        if (on)
        {
            if (!TxReady) throw new Exception("Configura prima la trasmissione nella pagina FT8-FT4-FT2");
            if (!_rx.Running) throw new Exception("Avvia prima la ricezione");
            if (TxForbidden() is { } no) throw new Exception(no);
            ApplyTx();
            lock (_huntLock)
            {
                if (!_hunt.On) { _hunt.Start(DateTime.UtcNow); Log($"Chiamata automatica accesa{(_hunt.CqOnly ? " (solo CQ)" : "")}: si ferma dopo {_hunt.IdleMinutes:0} minuti senza usare il PC"); }
            }
            Task.Run(AutoStep); // si sceglie subito fra le stazioni dell'ultimo turno
        }
        else AutoOff("");
        Emit("tx", TxStatus()); return TxStatus();
    }

    /// <summary>Spegne la chiamata automatica; con un motivo lo dice anche a chi guarda. Il QSO in corso, se c'è, non si interrompe qui.</summary>
    private void AutoOff(string why)
    {
        lock (_huntLock) { if (!_hunt.On) return; _hunt.Stop(); }
        _tx.Seq.AutoAnswer = CfgBool("tx.answer"); // in «solo CQ» la risposta automatica era forzata
        Log(why.Length > 0 ? why : "Chiamata automatica spenta");
        if (why.Length > 0) Emit("toast", new { kind = "warn", text = why });
        Emit("tx", TxStatus());
    }

    /// <summary>Stazioni sentite in CQ nell'ultimo turno, nella banda e nel modo attuali.</summary>
    private List<AutoCandidate> AutoHeard(FtxMode m, DateTime now)
    {
        var band = Geo.BandFromMHz(RxDial()); var sets = Sets(); List<RawDecode> raw; var recent = _hunt.Match.Length > 0 ? RecentCalls(now) : null;
        lock (_sync) raw = _raw.Where(x => x.Band == band && x.Msg.Mode == m.Name && (now - x.At).TotalSeconds < m.Slot * 1.5).ToList();
        var list = new List<AutoCandidate>();
        foreach (var r in raw)
        {
            var (call, grid, cq) = WsjtxProtocol.ParseDecodeText(r.Msg.Message);
            if (!cq || call.Length == 0) continue;
            var ent = _cty.Lookup(call); var dx = ent?.Dxcc.ToString() ?? "";
            list.Add(new AutoCandidate(r.Id, call, r.Msg.Message, r.Msg.Snr, band, dx.Length > 0 && !sets.Dxcc.Contains(dx), dx.Length > 0 && !sets.DxccBand.Contains(dx + "|" + band),
                grid.Length == 4 && !sets.Grids.Contains(grid), ent?.Cont ?? "", recent != null && recent.Contains(call.Trim('<', '>').ToUpperInvariant() + "|" + band)));
        }
        return list;
    }

    /// <summary>
    /// Chiamata automatica: l'ultimo messaggio (degli ultimi due turni) in cui un'altra stazione chiama noi, con il suo nominativo;
    /// null se nessuno. Chi è già a log su questa banda conta solo con «Anche già collegati».
    /// </summary>
    private RawDecode? AutoCallsMe(FtxMode m, DateTime now, string busy)
    {
        if (DxMode.Length > 0) return null; // Fox e Hound hanno le loro regole
        var band = Geo.BandFromMHz(RxDial()); var me = Cfg("callsign"); List<RawDecode> raw;
        lock (_sync) raw = _raw.Where(x => x.Band == band && x.Msg.Mode == m.Name && (now - x.At).TotalSeconds < m.Slot * 2.5).OrderByDescending(x => x.Id).ToList();
        foreach (var r in raw)
        {
            var c = AutoCaller.CallsMe(r.Msg.Message, me, busy); if (c.Length == 0) continue;
            if (!CfgBool("tx.ansB4") && Sets().CallBand.Contains(c + "|" + band)) continue;
            if (_hunt.Skipped(c, band, now)) continue; // appena collegata o lasciata: niente QSO doppi né giri a vuoto
            return r with { Call = c };
        }
        return null;
    }

    /// <summary>«NOMINATIVO|banda» collegati negli ultimi 32 giorni, per il filtro della chiamata automatica; si rilegge al più ogni minuto o quando cambia il log.</summary>
    private HashSet<string> RecentCalls(DateTime now)
    {
        lock (_sync)
        {
            if (_recent != null && _recentVer == Interlocked.Read(ref _logVer) && (now - _recentAt).TotalSeconds < 60) return _recent;
            var since = now.AddDays(-AutoCaller.RecentDays).ToString("yyyyMMddHHmmss");
            var s = _db.WorkedSets(CfgBool("log.myCall") ? Cfg("callsign") : "", CfgBool("log.myGrid") ? Cfg("grid") : "", since).CallBand;
            _recent = new HashSet<string>(s.Select(c => { var i = c.IndexOf('|'); return c[..i].ToUpperInvariant() + "|" + c[(i + 1)..].ToLowerInvariant(); })); /* «K1WWA|20m» */ _recentAt = now; _recentVer = Interlocked.Read(ref _logVer);
            return _recent;
        }
    }
    private HashSet<string>? _recent; private DateTime _recentAt; private long _recentVer;

    /// <summary>A ogni turno decodificato: arresto se l'operatore non c'è, abbandono di chi non risponde, scelta della prossima stazione.</summary>
    private void AutoStep()
    {
        string? stop = null;
        try
        {
            lock (_huntLock)
            {
                if (!_hunt.On) return;
                var now = DateTime.UtcNow;
                if (_hunt.Idle(now)) stop = $"Chiamata automatica fermata: nessun uso del PC da {_hunt.IdleMinutes:0} minuti";
                else if (!_rx.Running) stop = "Chiamata automatica fermata: la ricezione si è fermata";
                else if (TxForbidden() is { } no) stop = "Chiamata automatica fermata: " + no;
                else
                {
                    // per arrendersi contano le chiamate partite e l'ultimo turno decodificato, non l'orologio:
                    // la prima chiamata può slittare e, con il PC lento, la risposta può essere ancora in decodifica
                    var m = FtxMode.ByName(Cfg("rx.mode")); long heard = (long)Math.Round(_rx.LastStart / m.Slot);
                    if (_hunt.CqOnly) { stop = AutoCq(heard, now); goto done; }
                    if (_tx.Armed)
                    {
                        var s = _tx.Seq;
                        if (s.Step == TxStep.Cq || s.DxCall.Length == 0) return; // CQ fatto dall'operatore: lo si lascia andare
                        // con la chiamata automatica accesa ogni chiamata segue le sue regole, anche quella fatta con un doppio clic
                        // o rimasta in corso da prima di accenderla: altrimenti andrebbe avanti senza fine
                        if (s.DxCall != _hunt.Target) { _hunt.Calling(s.DxCall, Geo.BandFromMHz(RxDial()), _tx.Sent, s.Step); Log($"Chiamata automatica: segue anche la chiamata di {s.DxCall}"); }
                        // la stazione chiamata non ha ancora risposto e un'altra chiama noi: si risponde a quella, la prima si potrà richiamare
                        if (s.Step == TxStep.Call && AutoCallsMe(m, now, s.DxCall) is { } cm)
                        {
                            try { int sent0 = _tx.Sent; var was = s.DxCall; CallOwn(cm); _hunt.Calling(cm.Call, cm.Band, sent0, _tx.Seq.Step); Log($"Chiamata automatica: mi chiama {cm.Call}, rispondo (lascio {was})"); }
                            catch (Exception ex) { Log($"Chiamata automatica: risposta a {cm.Call} non riuscita: {ex.Message}"); }
                            goto done;
                        }
                        _hunt.Progress(s.Step, s.Rcvd, _tx.Sent); // una risposta fa ripartire il conteggio
                        if (!_hunt.GiveUp(_tx.Sent, _tx.LastTxSlot, heard)) return;
                        Log($"Chiamata automatica: {_hunt.Target} non risponde da {_hunt.MaxTries} trasmissioni, si passa a un'altra stazione");
                        _tx.StopNow(); _hunt.Done(now, false);
                    }
                    else _hunt.Done(now, false); // finita senza QSO (un QSO fatto è già stato segnato)
                    // prima chi ci sta chiamando, poi le stazioni in CQ
                    if (AutoCallsMe(m, now, "") is { } me2)
                    {
                        try { int sent0 = _tx.Sent; CallOwn(me2); _hunt.Calling(me2.Call, me2.Band, sent0, _tx.Seq.Step); Log($"Chiamata automatica: mi chiama {me2.Call}, rispondo"); }
                        catch (Exception ex) { _hunt.Skip(me2.Call, me2.Band, now, TimeSpan.FromMinutes(2)); Log($"Chiamata automatica: risposta a {me2.Call} non riuscita: {ex.Message}"); }
                        goto done;
                    }
                    var pick = _hunt.Pick(AutoHeard(m, now), Cfg("callsign"), _cty.Lookup(Cfg("callsign"))?.Cont ?? "", now);
                    if (pick == null) return;
                    RawDecode? r; lock (_sync) r = _raw.FirstOrDefault(x => x.Id == pick.Id);
                    if (r == null) return;
                    try
                    {
                        int sent = _tx.Sent; // prima di armare: la prima chiamata può partire subito
                        CallOwn(r); _hunt.Calling(pick.Call, pick.Band, sent, _tx.Seq.Step);
                        Log($"Chiamata automatica di {pick.Call} ({string.Join(", ", new[] { pick.NewDxcc && _hunt.NewDxcc ? "nuovo paese" : "", pick.NewBand && _hunt.NewBand ? "nuova banda" : "", pick.NewGrid && _hunt.NewGrid ? "nuovo locatore" : "", _hunt.Matches(pick.Call) ? $"contiene {_hunt.Match}" : "" }.Where(x => x.Length > 0))})");
                    }
                    catch (Exception ex) { _hunt.Skip(pick.Call, pick.Band, now); Log($"Chiamata automatica di {pick.Call} non riuscita: {ex.Message}"); }
                }
                done:;
            }
        }
        catch (Exception ex) { Log("Chiamata automatica: " + ex.Message); }
        if (stop != null) { _tx.StopNow(); AutoOff(stop); }
        else Emit("tx", TxStatus());
    }

    /// <summary>
    /// Chiamata automatica senza scelte: CQ col proprio nominativo, risposta a chi chiama e, finito il QSO, di nuovo CQ.
    /// Chi smette di rispondere viene lasciato dopo MaxTries trasmissioni, come nella ricerca delle stazioni nuove.
    /// Restituisce il motivo per fermarsi, oppure null. Si chiama con _huntLock preso.
    /// </summary>
    private string? AutoCq(long heard, DateTime now)
    {
        var s = _tx.Seq;
        if (_tx.Armed)
        {
            var step = s.Step; _hunt.LastStep = step;
            if (step == TxStep.Cq) return null; // CQ in onda
            if (_hunt.Target != s.DxCall) { _hunt.Calling(s.DxCall, Geo.BandFromMHz(RxDial()), _tx.Sent, step); Log($"Chiamata automatica: risponde {s.DxCall}"); }
            _hunt.Progress(step, s.Rcvd, _tx.Sent);
            if (!_hunt.GiveUp(_tx.Sent, _tx.LastTxSlot, heard)) return null;
            Log($"Chiamata automatica: {_hunt.Target} non risponde da {_hunt.MaxTries} trasmissioni, si torna al CQ");
            _tx.StopNow(); _hunt.Done(now, false);
        }
        else
        {
            bool stopped = _hunt.CqStopped;
            _hunt.Done(now, false);
            if (stopped) return "Chiamata automatica fermata: il CQ si è fermato senza risposte";
        }
        _hunt.LastStep = TxStep.Cq; s.AutoAnswer = true;
        _tx.Parity = CfgInt("tx.parity", 0) & 1; _tx.CallCq();
        Log("Chiamata automatica: CQ");
        return null;
    }

    /// <summary>Motivo per cui adesso non si può trasmettere, oppure null.</summary>
    private string? TxForbidden()
    {
        if (_mox) return "Stai già trasmettendo dalla pagina Radio";
        if (_cwKey.Active) return "Stai già trasmettendo dalla pagina CW";
        if (_rtTx) return "Stai già trasmettendo dalla scheda RTTY";
        if (_ssTx) return "Stai già trasmettendo dalla scheda SSTV";
        if (!TxReady) return "Configura prima la trasmissione: uscita audio e comando della radio";
        if (Cfg("tx.dxMode") is "fox" or "hound" && Cfg("rx.mode") != "FT8") return "Fox e Hound esistono solo in FT8: scegli FT8 o torna al modo normale";
        if (Cfg("callsign").Trim().Length == 0) return "Imposta prima il tuo nominativo nelle Impostazioni";
        double width = Cfg("rx.mode") == "FT8" ? 50e-6 : Cfg("rx.mode") == "FT4" ? 90e-6 : 180e-6;
        if (!Geo.InBand(RxDial() + _tx.Freq / 1e6, width, Region)) return "La frequenza è fuori dalle bande radioamatoriali: trasmissione bloccata";
        if (CfgBool("rig.enabled") && !_rig.Connected && Cfg("rig.split") != "none") return "La radio non è collegata: con lo split attivo non si può trasmettere";
        if (_rig.Connected && WantedMode.Length == 0 && _rig.Mode.ToUpperInvariant() is "LSB" or "CW" or "CWR" or "AM" or "FM" or "WFM" or "RTTY" or "RTTYR" or "PKTLSB" or "PKTFM" or "FMN" or "AMN" or "PKTFMN" or "PSK")
            return $"La radio è in {_rig.Mode}: mettila in USB o DATA-U prima di trasmettere";
        return null;
    }

    private object TxStatus()
    {
        var s = _tx.Seq;
        return new
        {
            ready = TxReady, armed = _tx.Armed, on = _tx.Transmitting, tuning = _tx.Tuning, onAir = _tx.OnAir, step = (int)s.Step, dx = s.DxCall, dxGrid = s.DxGrid, report = s.Report, rcvd = s.Rcvd, qsoStart = s.Start, rxFreq = CfgInt("tx.rxFreq", 1500), parity = _tx.Parity, freq = (int)_tx.Freq, level = CurrentLevel,
            messages = s.MyCall.Length == 0 ? [] : new[] { TxStep.Call, TxStep.Report, TxStep.RReport, TxStep.Rr73, TxStep.Final, TxStep.Cq }.Select(x => new { step = (int)x, text = s.MessageFor(x) }).Where(x => x.text.Length > 0).ToList(),
            lines = _tx.Lines.Where(l => (!l.Tx || CfgBool("ui.txToQso")) && !(l.Partial && CfgBool("ui.hidePartial"))).Select(l => new { partial = l.Partial, time = l.Time.ToString("HHmmss"), tx = l.Tx, text = l.Message, snr = l.Snr, df = (int)l.Freq }).ToList(),
            settings = _settings["tx"], autoState = !_rig.Connected ? "none" : _autoState, dxMode = DxMode, fox = DxMode == "fox" ? FoxStatus() : null,
            autoCall = new { on = _hunt.On, cq = _hunt.CqOnly, match = _hunt.Match, target = _hunt.Target, idleLeft = (int)Math.Ceiling(_hunt.IdleLeft(DateTime.UtcNow)) },
        };
    }

    /// <summary>Porte COM del PC; le prove ne indicano di finte.</summary>
    // su macOS si usano le porte «cu.»; quelle di sistema non sono radio
    private static string[] MacPorts() => Directory.GetFiles("/dev", "cu.*").Where(p => !p.Contains("Bluetooth") && !p.Contains("debug-console") && !p.Contains("wlan")).ToArray();
    public Func<string[]> ComPorts { get; set; } = () => { try { return (OperatingSystem.IsMacOS() ? MacPorts() : System.IO.Ports.SerialPort.GetPortNames()).Distinct().OrderBy(p => p.Length).ThenBy(p => p).ToArray(); } catch { return []; } };

    private object CallOwn(RawDecode r)
    {
        if (Geo.BandFromMHz(RxDial()) != r.Band) throw new Exception($"{r.Call} era in {r.Band}: sei su un'altra banda");
        if (r.Msg.Mode != Cfg("rx.mode")) throw new Exception($"{r.Call} era in {r.Msg.Mode}: ora ricevi in {Cfg("rx.mode")}");
        // Fox: il doppio clic mette in coda chi ha chiamato
        if (DxMode == "fox") { _fox.Queue(r.Call, true); Emit("tx", TxStatus()); return new { ok = true, call = r.Call, client = OwnId, txEnabled = true, wait = 0.0 }; }
        EditTx(t => t["rxFreq"] = (int)Math.Clamp(r.Msg.Df, 200, 3500));
        // Hound: si chiama sopra 1000 Hz, mai sulla frequenza del Fox
        if (DxMode == "hound") { if (!CfgBool("tx.superfox") && _tx.Freq < 1000) SetTxFreq(1500); }
        else if (!CfgBool("tx.hold")) SetTxFreq((int)Math.Clamp(r.Msg.Df, 200, 3000));
        _tx.Call(r.Msg.Message, r.Call, r.Msg.Snr, r.Msg.TimeMs / 1000.0);
        Log($"Chiamata di {r.Call}");
        return new { ok = true, call = r.Call, client = OwnId, txEnabled = true, wait = Math.Round(_tx.NextIn(), 1) };
    }

    /// <summary>Ultimo messaggio ricevuto da noi da questa stazione, nel modo e nella banda attuali, entro cinque minuti.</summary>
    private RawDecode? LastHeard(string call)
    {
        var b = Geo.BandFromMHz(RxDial()); var m = Cfg("rx.mode");
        lock (_sync) return call.Length == 0 ? null : _raw.LastOrDefault(x => x.Call == call && x.Band == b && x.Msg.Mode == m && (DateTime.UtcNow - x.At).TotalMinutes < 5);
    }
    private int SlotParity(RawDecode r) => (int)(Math.Round(r.Msg.TimeMs / 1000.0 / FtxMode.ByName(Cfg("rx.mode")).Slot) % 2);

    private void SetTxFreq(int hz) { EditTx(t => t["freq"] = hz); _tx.Freq = hz; lock (_txEdit) _db.SetSetting("settings", _settings.ToJsonString()); }

    private void LogOwnQso(FtxQso f)
    {
        try
        {
            var (mode, sub) = Geo.AdifMode(Cfg("rx.mode")); double mhz = RxDial() + _tx.Freq / 1e6;
            var q = new Dictionary<string, string>
            {
                ["call"] = f.Call, ["mode"] = mode, ["freq"] = mhz.ToString("0.000000", CultureInfo.InvariantCulture), ["band"] = Geo.BandFromMHz(mhz),
                ["rst_sent"] = f.Sent, ["rst_rcvd"] = f.Rcvd, ["qso_date"] = f.Start.ToString("yyyyMMdd"), ["time_on"] = f.Start.ToString("HHmmss"),
                ["qso_date_off"] = f.End.ToString("yyyyMMdd"), ["time_off"] = f.End.ToString("HHmmss"),
            };
            if (sub.Length > 0) q["submode"] = sub;
            if (f.Grid.Length > 0) q["gridsquare"] = f.Grid;
            if (TxPower() is { Length: > 0 } pw) q["tx_pwr"] = pw;
            if (Cfg("operator").Length > 0) q["operator"] = Cfg("operator");
            Comments(q, Cfg("rx.mode"));
            if (Cfg("log.how") == "ask") AddPending(q); else SaveOwn(q);
            if (CfgBool("log.clearDx")) ClearDxLater();
        }
        catch (Exception ex) { Log("QSO non salvato: " + ex.Message); Emit("toast", new { kind = "error", text = $"Il QSO con {f.Call} non è stato salvato: {ex.Message}" }); }
    }

    /// <summary>Potenza da scrivere nel log: quella impostata sulla radio, se è collegata e la dice; altrimenti quella delle Impostazioni.</summary>
    public static string PowerForLog(bool connected, int? set, string cfg) => connected && set is > 0 ? set.Value.ToString(CultureInfo.InvariantCulture) : cfg.Trim();
    private string TxPower() => PowerForLog(_rig.Connected, _rig.Meters.PowerSet, Cfg("power"));

    /// <summary>Stato attuale del ricevitore e del trasmettitore.</summary>
    private ClientState OwnClient() => new(_rx.Running, Cfg("rx.mode"), (ulong)Math.Round(RxDial() * 1e6), _tx.Armed ? _tx.Seq.DxCall : "", _tx.Transmitting, _tx.Armed);

    private void OnOwnDecode(FtxDecode d, DateTime slot, FtxMode m)
    {
        try
        {
            var own = OwnClient(); double dial = own.DialFreq / 1e6;
            OnDecode(own, new WsjtxMessage
            {
                Type = 2, Id = OwnId, IsNew = true, TimeMs = (uint)slot.TimeOfDay.TotalMilliseconds, Snr = d.Snr, Dt = d.Dt, Df = (uint)Math.Max(0, d.Freq), Mode = m.Name, Message = d.Message,
            });
            Publish(d, slot, m, dial);
        }
        catch (Exception ex) { Log("Decodifica interna: " + ex.Message); }
    }

    private static object AudioSourceList()
    {
        try { return new { devices = Platform.AudioHw.Devices(), error = "" }; }
        catch (Exception ex) { return new { devices = new List<AudioDevice>(), error = ex.Message }; }
    }

    /// <summary>Chiama la stazione di una decodifica.</summary>
    private object CallStation(long id, string callsign)
    {
        RawDecode? r; callsign = callsign.Trim().ToUpperInvariant();
        lock (_sync) r = _raw.FirstOrDefault(x => x.Id == id) ?? _raw.LastOrDefault(x => x.Call == callsign);
        if (r == null || (DateTime.UtcNow - r.At).TotalMinutes > 5) throw new Exception($"{r?.Call ?? callsign} non si sente da più di 5 minuti: aspetta una nuova decodifica");
        if (!TxReady) throw new Exception("Configura prima la trasmissione nella pagina FT8-FT4-FT2");
        return CallOwn(r);
    }

    // ================= QSO =================
    /// <summary>Ciò che si ricava dal QSO stesso: banda, paese, zone, coordinate, distanza e prefisso.</summary>
    private void EnrichBasic(Dictionary<string, string> q)
    {
        string G(string k) => q.GetValueOrDefault(k, "");
        void Fill(string k, string v) { if (G(k).Length == 0 && v.Length > 0 && v != "0") q[k] = v; }
        if (G("band").Length == 0 && G("freq").Length > 0) Fill("band", Geo.BandFromMHz(Geo.ParseDouble(G("freq"))));
        if (G("mode").Length > 0 && G("submode").Length == 0)
        {
            var (mode, sub) = Geo.AdifMode(G("mode"));
            if (sub.Length > 0) { q["mode"] = mode; q["submode"] = sub; }
        }
        Entity? ent = null;
        if (int.TryParse(G("dxcc"), out var dn) && dn > 0) ent = _cty.ByDxcc(dn);
        if (ent == null && G("dxcc").Length == 0) ent = _cty.Lookup(G("call"));
        if (ent != null)
        {
            Fill("dxcc", ent.Dxcc.ToString()); Fill("country", ent.Name); Fill("cont", ent.Cont);
            // zone dal prefisso solo se non già indicate
            var byCall = _cty.Lookup(G("call")) ?? ent;
            Fill("cqz", byCall.Cq.ToString()); Fill("ituz", byCall.Itu.ToString());
        }
    }

    private void Enrich(Dictionary<string, string> q)
    {
        EnrichBasic(q); Awards.Fill(q, _cty);
        void Fill(string k, string v) { if (q.GetValueOrDefault(k, "").Length == 0 && v.Length > 0 && v != "0") q[k] = v; }
        Fill("station_callsign", Cfg("callsign").ToUpperInvariant());
        Fill("my_gridsquare", Cfg("grid"));
        Fill("my_antenna", Cfg("antenna"));
        Fill("my_rig", Cfg("rigName"));
        Geometry(q);
    }

    /// <summary>Campi che si ricavano dagli altri: coordinate, distanza e prefisso WPX.</summary>
    private static void Geometry(Dictionary<string, string> q)
    {
        void Fill(string k, string v) { if (q.GetValueOrDefault(k, "").Length == 0 && v.Length > 0) q[k] = v; }
        var dx = Geo.GridToLatLon(q.GetValueOrDefault("gridsquare")); var my = Geo.GridToLatLon(q.GetValueOrDefault("my_gridsquare"));
        if (dx != null && Geo.ParseLoc(q.GetValueOrDefault("lat"), q.GetValueOrDefault("lon")) == null) { q.Remove("lat"); q.Remove("lon"); } // 0,0: non indicata
        if (dx is { } d) { Fill("lat", Geo.AdifLoc(d.Lat, true)); Fill("lon", Geo.AdifLoc(d.Lon, false)); }
        if (my is { } m) { Fill("my_lat", Geo.AdifLoc(m.Lat, true)); Fill("my_lon", Geo.AdifLoc(m.Lon, false)); }
        if (dx is { } a && my is { } b) Fill("distance", Geo.DistanceKm(b.Lat, b.Lon, a.Lat, a.Lon).ToString("0.##", CultureInfo.InvariantCulture));
        Fill("pfx", Geo.WpxPrefix(q.GetValueOrDefault("call", "")));
    }

    /// <summary>Dati della propria stazione e completamento, solo per i QSO nuovi fatti con DxStation.</summary>
    private void StationFill(Dictionary<string, string> q)
    {
        void Fill(string k, string v) { if (q.GetValueOrDefault(k, "").Length == 0 && v.Length > 0) q[k] = v; }
        foreach (var (k, c) in MyFields) Fill(k, Cfg(c).Trim());
        if (_cty.Lookup(q.GetValueOrDefault("station_callsign", "")) is { } me)
        {
            Fill("my_dxcc", me.Dxcc.ToString()); Fill("my_country", me.Name); Fill("my_cq_zone", me.Cq.ToString()); Fill("my_itu_zone", me.Itu.ToString());
        }
        Fill("qso_complete", "Y"); Fill("qso_random", "Y");
        // fine del QSO: adesso se è appena stato fatto, altrimenti l'ora d'inizio
        var now = DateTime.UtcNow; bool live = Math.Abs(new DateTimeOffset(now).ToUnixTimeSeconds() - Db.ComputeTs(q)) < 3600;
        if (q.GetValueOrDefault("time_off", "").Length == 0) { q["time_off"] = live ? now.ToString("HHmmss") : q.GetValueOrDefault("time_on", ""); q["qso_date_off"] = live ? now.ToString("yyyyMMdd") : q.GetValueOrDefault("qso_date", ""); }
        if (q.GetValueOrDefault("freq_rx", "").Length > 0) Fill("band_rx", Geo.BandFromMHz(Geo.ParseDouble(q["freq_rx"])));
    }
    private static readonly (string Field, string Cfg)[] MyFields =
        [("my_name", "myName"), ("my_street", "myStreet"), ("my_postal_code", "myPostal"), ("my_city", "myCity"), ("my_cnty", "myCnty"), ("my_state", "myState"), ("operator", "operator")];

    // ================= PSK Reporter: dove mi sentono =================
    private List<object>? _pskCache;
    private DateTime _pskAt;
    private string _pskCall = "";
    public const int PskMinIntervalSec = 300; // il servizio chiede non più di una richiesta ogni 5 minuti
    // intervalli che si chiedono al servizio: il più piccolo che copre quello scelto sulla mappa (sotto l'ora si chiede l'ora intera)
    private static readonly int[] PskWindows = [3600, 7200, 21600, 86400];
    private int _pskWin;

    /// <summary>Trasforma i rapporti di ricezione in punti per la mappa (uno per stazione e banda, il più recente).</summary>
    public List<object> PskPoints(IEnumerable<Online.PskReport> reports)
    {
        var my = Geo.GridToLatLon(Cfg("grid"));
        var best = new Dictionary<string, Online.PskReport>();
        foreach (var r in reports)
        {
            var key = r.Call + "|" + Geo.BandFromMHz(r.FreqMHz);
            if (!best.TryGetValue(key, out var old) || r.Time > old.Time) best[key] = r;
        }
        var list = new List<object>();
        foreach (var r in best.Values)
        {
            var ent = _cty.Lookup(r.Call);
            var exact = Geo.GridToLatLon(r.Grid.Length > 6 ? r.Grid[..6] : r.Grid);
            var pos = exact ?? (ent != null ? (ent.Lat, ent.Lon) : ((double, double)?)null);
            if (pos == null) continue;
            bool approx = exact == null;
            double? km = my != null ? Math.Round(Geo.DistanceKm(my.Value.Lat, my.Value.Lon, pos.Value.Item1, pos.Value.Item2)) : null;
            double? az = my != null ? Math.Round(Geo.Bearing(my.Value.Lat, my.Value.Lon, pos.Value.Item1, pos.Value.Item2)) : null;
            list.Add(new
            {
                call = r.Call, grid = r.Grid, lat = pos.Value.Item1, lon = pos.Value.Item2, band = Geo.BandFromMHz(r.FreqMHz),
                freq = Math.Round(r.FreqMHz, 4), mode = r.Mode, snr = r.Snr, ts = r.Time,
                country = r.Country.Length > 0 ? r.Country : ent?.Name ?? "", km, az, approx,
            });
        }
        return list;
    }

    /// <summary>Chi mi ha ricevuto negli ultimi <paramref name="seconds"/> secondi (fino a 24 ore). Al servizio si chiede al massimo ogni 5 minuti:
    /// se nel frattempo serve un intervallo più lungo, si risponde con i dati che ci sono e si dice fra quanto arrivano gli altri.</summary>
    private async Task<object> PskFetch(int seconds)
    {
        var call = Cfg("callsign").Trim().ToUpperInvariant();
        if (call.Length == 0) throw new Exception("Imposta prima il tuo nominativo");
        int win = PskWindows.FirstOrDefault(w => w >= seconds, PskWindows[^1]);
        double age = (DateTime.UtcNow - _pskAt).TotalSeconds;
        bool cached = _pskCache != null && _pskCall == call && age < PskMinIntervalSec;
        if (!cached)
        {
            var reports = await _online.PskReporter(call, win);
            long hourAgo = DateTimeOffset.UtcNow.ToUnixTimeSeconds() - 3600; // per la propagazione bastano quelli dell'ultima ora, come prima
            foreach (var r in reports) if (r.Time >= hourAgo) PropNote(r.Call, _cty.Lookup(r.Call)?.Dxcc.ToString() ?? "", Geo.BandFromMHz(r.FreqMHz), "psk", DateTimeOffset.FromUnixTimeSeconds(r.Time).UtcDateTime);
            _pskCache = PskPoints(reports); _pskAt = DateTime.UtcNow; _pskCall = call; _pskWin = win; age = 0;
            Log($"PSK Reporter: {reports.Count} rapporti, {_pskCache.Count} stazioni");
        }
        return new
        {
            callsign = call, reports = _pskCache, cached, fetchedAt = new DateTimeOffset(_pskAt).ToUnixTimeSeconds(),
            nextIn = Math.Max(0, (int)(PskMinIntervalSec - age)), seconds = _pskWin, // seconds: quanto indietro arrivano i dati restituiti
        };
    }

    // ================= Cabrillo =================
    private static readonly Dictionary<string, int> BandKHz = new()
    {
        ["160m"] = 1800, ["80m"] = 3500, ["40m"] = 7000, ["20m"] = 14000, ["15m"] = 21000, ["10m"] = 28000,
        ["6m"] = 50, ["4m"] = 70, ["2m"] = 144, ["1.25m"] = 222, ["70cm"] = 432, ["33cm"] = 902, ["23cm"] = 1200,
    };

    public static string CabrilloMode(string mode) => mode.ToUpperInvariant() switch
    {
        "SSB" or "USB" or "LSB" or "AM" => "PH", "FM" => "FM", "CW" => "CW", "RTTY" => "RY", _ => "DG",
    };

    /// <summary>Log in formato Cabrillo 3.0. Lo scambio usa STX/SRX se presenti, altrimenti la zona CQ.</summary>
    public string Cabrillo(IEnumerable<Dictionary<string, string>> qsos, string contest, string category)
    {
        var my = Cfg("callsign").ToUpperInvariant();
        var myZone = _cty.Lookup(my)?.Cq.ToString("00") ?? "";
        var sb = new StringBuilder();
        sb.Append("START-OF-LOG: 3.0\r\n");
        sb.Append($"CONTEST: {contest}\r\nCALLSIGN: {my}\r\nCATEGORY-OPERATOR: {(category.Length > 0 ? category : "SINGLE-OP")}\r\n");
        if (Cfg("grid").Length > 0) sb.Append($"GRID-LOCATOR: {Cfg("grid").ToUpperInvariant()}\r\n");
        if (Cfg("operator").Length > 0) sb.Append($"NAME: {Cfg("operator")}\r\n");
        sb.Append($"CREATED-BY: DxStation {AppInfo.Version}\r\n");
        foreach (var q in qsos)
        {
            string G(string k) => q.GetValueOrDefault(k, "");
            double mhz = Geo.ParseDouble(G("freq"));
            string freq = mhz >= 30 || mhz <= 0 ? BandKHz.GetValueOrDefault(G("band"), 0).ToString() : ((int)Math.Round(mhz * 1000)).ToString();
            string date = G("qso_date"), time = (G("time_on") + "0000")[..4];
            if (date.Length == 8) date = $"{date[..4]}-{date[4..6]}-{date[6..]}";
            string sent = G("stx_string").Length > 0 ? G("stx_string") : G("stx").Length > 0 ? G("stx") : myZone;
            string rcvd = G("srx_string").Length > 0 ? G("srx_string") : G("srx").Length > 0 ? G("srx") : (int.TryParse(G("cqz"), out var z) ? z.ToString("00") : "");
            sb.Append($"QSO: {freq,5} {CabrilloMode(Db.DisplayMode(q))} {date} {time} {G("station_callsign").PadRight(13)} {G("rst_sent"),3} {sent,-6} {G("call").PadRight(13)} {G("rst_rcvd"),3} {rcvd,-6}\r\n");
        }
        sb.Append("END-OF-LOG:\r\n");
        return sb.ToString();
    }

    /// <summary>Aggiunge un QSO fatto con DxStation o inserito a mano. Restituisce (id, duplicato).</summary>
    private (long Id, bool Duplicate) AddQso(Dictionary<string, string> q, string source, bool allowDuplicate = false)
    {
        if (q.GetValueOrDefault("call", "").Trim().Length == 0) throw new Exception("Nominativo mancante");
        Enrich(q); StationFill(q);
        if (!allowDuplicate)
        {
            var dup = _db.FindDuplicate(q, source == "dxstation" ? 180 : 60);
            if (dup != null) return (dup.Value, true);
        }
        q.Remove("id");
        q["source"] = source;
        long id = _db.Save(q);
        InvalidateSets();
        Log($"QSO salvato ({source}): {q["call"]} {q.GetValueOrDefault("band")} {Db.DisplayMode(q)}");
        Emit("qso.added", _db.Get(id));
        foreach (var svc in Online.StatusCol.Keys)
            if (CfgBool(svc + ".enabled") && CfgBool(svc + ".realtime")) _db.Enqueue(id, svc);
        _ = Task.Run(async () =>
        {
            await SolarFill(id);
            await OnlineFill(id);
            await ProcessQueue();
        });
        return (id, false);
    }

    /// <summary>Indici solari del momento (bollettino pubblico del NOAA), solo per i QSO appena fatti.</summary>
    private async Task SolarFill(long id)
    {
        try
        {
            if (!CfgBool("solar") || _db.Get(id) is not { } q0 || Math.Abs(DateTimeOffset.UtcNow.ToUnixTimeSeconds() - Db.ComputeTs(q0)) > 3 * 3600) return;
            if (await _online.Solar() is not { } s || _db.Get(id) is not { } q) return;
            if (Db.Merge(q, new Dictionary<string, string> { ["sfi"] = s.Sfi, ["a_index"] = s.A, ["k_index"] = s.K })) { _db.Save(q); Emit("qso.updated", _db.Get(id)); }
        }
        catch (Exception ex) { Log("Indici solari non disponibili: " + ex.Message); }
    }

    /// <summary>Dati di una scheda QRZ.com/HamQTH con i nomi dei campi ADIF.</summary>
    public static Dictionary<string, string> CardFields(IReadOnlyDictionary<string, string> c)
    {
        string G(string k) => c.GetValueOrDefault(k, "").Trim(); var d = new Dictionary<string, string>();
        foreach (var k in new[] { "name", "qth", "gridsquare", "state", "iota", "email" }) if (G(k).Length > 0) d[k] = G(k);
        if (G("address").Length > 0) d["address"] = string.Join(", ", new[] { G("address"), $"{G("zip")} {G("qth")}".Trim(), G("country") }.Where(x => x.Length > 0));
        if (G("qslmgr").Length > 0) d["qsl_via"] = G("qslmgr");
        if (G("county").Length > 0 && G("state").Length == 2) d["cnty"] = G("state") + "," + G("county");
        return d;
    }

    private async Task OnlineFill(long id)
    {
        try
        {
            if (Cfg("lookup.provider") == "none") return;
            var q = _db.Get(id);
            if (q == null || new[] { "name", "qth", "gridsquare", "address", "email" }.All(q.ContainsKey)) return;
            var info = await _online.Lookup(q["call"]);
            if (info == null) return;
            q = _db.Get(id); if (q == null) return; // può essere cambiato durante la richiesta
            if (Db.Merge(q, CardFields(info))) { Geometry(q); _db.Save(q); Emit("qso.updated", _db.Get(id)); }
        }
        catch (Exception ex) { Log("Lookup online non riuscito: " + ex.Message); }
    }

    // ================= coda di upload =================
    private async Task ProcessQueue()
    {
        if (Environment.GetEnvironmentVariable("DXSTATION_OFFLINE") == "1") return; // copia di prova: nessun QSO parte verso i servizi
        if (!await _queueLock.WaitAsync(0)) return;
        try
        {
            var items = _db.Queue().Where(i => i.Attempts < 20 && CfgBool(i.Service + ".enabled") && !_blocked.Contains(i.Service)).ToList();
            if (items.Count == 0) return;
            Emit("sync", SyncStatus(true));
            // LoTW: un solo file firmato da TQSL per tutti i QSO in coda
            var lotw = items.Where(i => i.Service == "lotw").Select(i => _db.Get(i.QsoId)).Where(q => q != null).Select(q => q!).ToList();
            if (lotw.Count > 0)
            {
                var r = await _online.UploadLotw(lotw);
                foreach (var q in lotw) Finish(long.Parse(q["id"]), "lotw", r);
                Report("lotw", r, lotw.Count);
            }
            // Club Log: fino a 100 QSO per richiesta
            var cl = items.Where(i => i.Service == "clublog").Select(i => (i.QsoId, Q: _db.Get(i.QsoId))).ToList();
            foreach (var (id, _) in cl.Where(x => x.Q == null)) _db.Dequeue(id, "clublog");
            cl = cl.Where(x => x.Q != null).ToList();
            for (int at = 0; at < cl.Count; at += 100)
            {
                var part = cl.Skip(at).Take(100).ToList();
                var rs = part.Count == 1 ? [await _online.Upload("clublog", part[0].Q!)] : await _online.UploadClubLogBatch(part.Select(x => (IReadOnlyDictionary<string, string>)x.Q!).ToList());
                for (int i = 0; i < part.Count; i++) Finish(part[i].QsoId, "clublog", rs[i]);
                var bad = rs.FirstOrDefault(r => !r.Ok && !r.Rejected); var rej = rs.Where(r => r.Rejected).ToList();
                Report("clublog", bad ?? rej.FirstOrDefault() ?? rs[0], rs.Count(r => r.Ok), rej.Count);
                if (bad != null) break;
                if (at + 100 < cl.Count) await Task.Delay(2000);
            }
            foreach (var grp in items.Where(i => i.Service is not ("lotw" or "clublog")).GroupBy(i => i.Service))
            {
                Online.Result? last = null, rejected = null; int ok = 0, no = 0;
                var list = grp.ToList();
                foreach (var it in list)
                {
                    var q = _db.Get(it.QsoId);
                    if (q == null) { _db.Dequeue(it.QsoId, it.Service); continue; }
                    last = await _online.Upload(it.Service, q);
                    Finish(it.QsoId, it.Service, last);
                    if (last.Ok) ok++;
                    else if (last.Rejected) { no++; rejected = last; continue; } // solo questo QSO non va: si passa al successivo
                    if (last.Fatal || !last.Ok) break; // al primo errore di rete o di accesso ci si ferma: si ritenterà dopo
                    if (list.Count > 1) await Task.Delay(400);
                }
                if (last != null) Report(grp.Key, last.Ok && rejected != null ? rejected : last, ok, no);
            }
        }
        catch (Exception ex) { Log("Errore coda upload: " + ex.Message); }
        finally { _queueLock.Release(); Emit("sync", SyncStatus(false)); }
    }

    private void Finish(long id, string service, Online.Result r)
    {
        if (r.Ok)
        {
            if (_db.Get(id) is { } q) { q[Online.StatusCol[service]] = "Y"; q[Online.DateCol[service]] = DateTime.UtcNow.ToString("yyyyMMdd"); _db.Save(q); }
            _db.Dequeue(id, service);
            Emit("qso.updated", _db.Get(id));
        }
        else if (r.Rejected) _db.QueueReject(id, service, r.Message);
        else
        {
            _db.QueueError(id, service, r.Message);
            if (r.Fatal) _blocked.Add(service);
        }
    }

    private void Report(string service, Online.Result r, int count, int rejected = 0)
    {
        Log($"Upload {service}: {(r.Ok ? "OK" : "ERRORE")} {r.Message} ({count} QSO inviati{(rejected > 0 ? $", {rejected} rifiutati" : "")})");
        if (!r.Ok) Emit("toast", new { kind = "error", text = $"{ServiceName(service)}: {r.Message}" + (rejected > 1 ? $" (e altri {rejected - 1} QSO rifiutati)" : "") });
    }

    private static string ServiceName(string s) => s switch
    {
        "qrz" => "QRZ.com", "clublog" => "Club Log", "hrdlog" => "HRDLog", "eqsl" => "eQSL", "lotw" => "LoTW", _ => s,
    };

    private object SyncStatus(bool busy = false)
    {
        var queue = _db.Queue();
        return new
        {
            busy,
            services = Online.StatusCol.Keys.Select(s => new
            {
                id = s, name = ServiceName(s), enabled = CfgBool(s + ".enabled"), realtime = CfgBool(s + ".realtime"),
                blocked = _blocked.Contains(s), queued = queue.Count(q => q.Service == s),
                notSent = _db.NotSent(Online.StatusCol[s]).Count,
                rejected = queue.Count(q => q.Service == s && q.Attempts >= 99),
                lastError = queue.Where(q => q.Service == s && q.LastError.Length > 0).Select(q => q.LastError).LastOrDefault() ?? "",
            }).ToList(),
            lotwLastSync = _db.GetSetting("lotw.lastSync") ?? "", eqslLastSync = _db.GetSetting("eqsl.lastSync") ?? "",
            qrzLastSync = _db.GetSetting("qrz.lastSync") ?? "", clublogLastSync = _db.GetSetting("clublog.lastSync") ?? "",
            tqsl = _online.FindTqsl() ?? "", auto = AutoSyncStatus(),
        };
    }

    private async Task<object> DownloadConfirmations(string service, bool quiet = false)
    {
        int matched = 0, unmatched = 0, total = 0;
        if (service == "lotw")
        {
            var since = _db.GetSetting("lotw.lastSync") ?? "1900-01-01";
            foreach (var rec in await _online.DownloadLotw(since))
            {
                total++;
                var id = _db.FindDuplicate(rec, 900);
                if (id == null) { unmatched++; continue; }
                matched++;
                var q = _db.Get(id.Value)!;
                q["lotw_qsl_rcvd"] = "Y"; q["lotw_qslrdate"] = rec.GetValueOrDefault("qslrdate", DateTime.UtcNow.ToString("yyyyMMdd"));
                foreach (var k in new[] { "gridsquare", "state", "cnty", "cqz", "ituz", "iota" })
                    if (!q.ContainsKey(k) && rec.TryGetValue(k, out var v)) q[k] = v;
                _db.Save(q);
            }
            _db.SetSetting("lotw.lastSync", DateTime.UtcNow.AddDays(-1).ToString("yyyy-MM-dd"));
        }
        else if (service == "eqsl")
        {
            var since = _db.GetSetting("eqsl.lastSync") ?? "";
            foreach (var rec in await _online.DownloadEqsl(since))
            {
                total++;
                var id = _db.FindDuplicate(rec, 3600);
                if (id == null) { unmatched++; continue; }
                matched++;
                var q = _db.Get(id.Value)!; q["eqsl_qsl_rcvd"] = "Y"; q.TryAdd("eqsl_qslrdate", DateTime.UtcNow.ToString("yyyyMMdd")); _db.Save(q);
            }
            _db.SetSetting("eqsl.lastSync", DateTime.UtcNow.AddDays(-1).ToString("yyyyMMdd"));
        }
        else if (service == "qrz")
        {
            // QRZ: si scarica sempre tutto il logbook, perché una conferma dell'altra stazione può non cambiare la data di modifica
            // del QSO. Quelli già a log prendono lo stato di QRZ (confermato o no); quelli che mancano nel log vengono aggiunti.
            // Un collegamento può essere doppio, nel log e su QRZ: ogni riga di QRZ va al QSO più vicino non ancora abbinato, e se non ne
            // restano una riga non confermata non copre una conferma già letta.
            int confirmed = 0; var taken = new Dictionary<long, bool>();
            var recs = await _online.DownloadQrz("", n => { if (!quiet) Emit("toast", new { kind = "info", text = $"QRZ.com: {n} QSO scaricati…" }); });
            var add = new List<Dictionary<string, string>>();
            foreach (var rec in recs)
            {
                total++;
                QrzFlags(rec);
                if (QrzConfirmed(rec)) confirmed++;
                var same = _db.FindDuplicates(rec, 900);
                if (same.Count == 0) { add.Add(rec); continue; }
                matched++;
                var free = same.Where(x => !taken.ContainsKey(x)).ToList();
                var id = free.Count > 0 ? free[0] : same[0];
                if (free.Count == 0 && (taken[id] || !QrzConfirmed(rec))) continue;
                taken[id] = QrzConfirmed(rec);
                var q = _db.Get(id)!; bool ch = false;
                foreach (var k in new[] { "qrzcom_qso_upload_status", "qrzcom_qso_upload_date", "app_qrzlog_status", "app_qrzlog_qsldate" })
                    if (rec.TryGetValue(k, out var v) && q.GetValueOrDefault(k) != v) { q[k] = v; ch = true; }
                if (rec.ContainsKey("app_qrzlog_status") && !QrzConfirmed(rec) && q.Remove("app_qrzlog_qsldate")) ch = true;
                foreach (var k in new[] { "gridsquare", "name", "qth", "state", "cnty", "cqz", "ituz", "iota" })
                    if (!q.ContainsKey(k) && rec.TryGetValue(k, out var v) && v.Length > 0) { q[k] = v; ch = true; }
                if (ch) _db.Save(q);
                _db.Dequeue(id, "qrz");
            }
            if (add.Count > 0)
            {
                foreach (var r in add) { r.Remove("app_qrzlog_logid"); r["qrzcom_qso_download_status"] = "Y"; r["qrzcom_qso_download_date"] = DateTime.UtcNow.ToString("yyyyMMdd"); }
                var (a, _, _) = _db.Import(add, Enrich);
                unmatched = a; InvalidateSets();
            }
            _db.SetSetting("qrz.lastSync", DateTime.UtcNow.ToString("yyyy-MM-dd"));
            Log($"Download QRZ: {total} QSO, {matched} già a log, {unmatched} aggiunti, {confirmed} confermati");
            Emit("log.changed", null);
            return new { total, matched, unmatched, added = unmatched, confirmed };
        }
        else if (service == "clublog")
        {
            // Club Log: i QSO già presenti vengono segnati come caricati, le conferme LoTW e gli abbinamenti con il log dell'altra stazione segnati nel log
            var since = _db.GetSetting("clublog.lastSync") ?? "";
            var (qsos, lotw, matches) = await _online.DownloadClubLog(since);
            int up = 0, lotwNew = 0, match = 0; total = qsos.Count;
            long? Find(Dictionary<string, string> r)
            {
                if (_db.FindDuplicate(r, 900) is { } id) return id;
                if (r.GetValueOrDefault("mode") == "SSB") foreach (var sb in new[] { "USB", "LSB" }) { r["submode"] = sb; if (_db.FindDuplicate(r, 900) is { } i2) return i2; }
                return null;
            }
            foreach (var r in qsos)
            {
                if (Find(r) is not { } id) { unmatched++; continue; }
                matched++; _db.Dequeue(id, "clublog");
                var q = _db.Get(id)!; if (q.GetValueOrDefault("clublog_qso_upload_status") == "Y") continue;
                q["clublog_qso_upload_status"] = "Y"; q.TryAdd("clublog_qso_upload_date", DateTime.UtcNow.ToString("yyyyMMdd")); _db.Save(q); up++;
            }
            foreach (var r in lotw)
            {
                if (Find(r) is not { } id) continue; var q = _db.Get(id)!; if (q.GetValueOrDefault("lotw_qsl_rcvd") == "Y") continue;
                q["lotw_qsl_rcvd"] = "Y"; q.TryAdd("lotw_qslrdate", DateTime.UtcNow.ToString("yyyyMMdd")); _db.Save(q); lotwNew++;
            }
            foreach (var r in matches)
            {
                if (Find(r) is not { } id) continue; var q = _db.Get(id)!; if (q.GetValueOrDefault("app_dxstation_clublog_match") == "Y") continue;
                q["app_dxstation_clublog_match"] = "Y"; _db.Save(q); match++;
            }
            _db.SetSetting("clublog.lastSync", DateTime.UtcNow.AddDays(-1).ToString("yyyy-MM-dd"));
            InvalidateSets();
            Log($"Download Club Log: {total} QSO sul servizio, {matched} trovati nel log ({up} segnati come caricati), {unmatched} non nel log, {lotwNew} conferme LoTW nuove, {match} abbinamenti nuovi");
            Emit("log.changed", null);
            return new { total, matched, unmatched, uploaded = up, lotw = lotwNew, matches = match };
        }
        else throw new Exception("servizio non valido");
        Log($"Download conferme {service}: {total} ricevute, {matched} abbinate");
        Emit("log.changed", null);
        return new { total, matched, unmatched };
    }

    /// <summary>
    /// Conferma dell'altra stazione su QRZ: la dice solo APP_QRZLOG_STATUS = C. QRZCOM_QSO_DOWNLOAD_STATUS = Y nello standard ADIF
    /// vuol dire soltanto "scaricato da QRZ".
    /// </summary>
    public static bool QrzConfirmed(IReadOnlyDictionary<string, string> q) => q.TryGetValue("app_qrzlog_status", out var s) && s.Equals("C", StringComparison.OrdinalIgnoreCase);

    /// <summary>Prepara un QSO letto dal logbook QRZ: è su QRZ, e lo stato di conferma è scritto in modo uniforme.</summary>
    public static void QrzFlags(Dictionary<string, string> rec)
    {
        rec["qrzcom_qso_upload_status"] = "Y";
        if (!rec.ContainsKey("qrzcom_qso_upload_date") && rec.GetValueOrDefault("app_qrzlog_logid", "").Length > 0) rec["qrzcom_qso_upload_date"] = rec.GetValueOrDefault("qso_date", "");
        if (rec.TryGetValue("app_qrzlog_status", out var st)) rec["app_qrzlog_status"] = st.Trim().ToUpperInvariant();
        var d = rec.GetValueOrDefault("app_qrzlog_qsldate", "").Replace("-", "");
        if (QrzConfirmed(rec) && d.Length >= 8) rec["app_qrzlog_qsldate"] = d[..8]; else rec.Remove("app_qrzlog_qsldate");
    }

    // ================= comandi dall'interfaccia =================
    private static string S(JsonNode? a, string k) => (a as JsonObject)?[k] is JsonValue v ? v.ToString() : "";
    private static int I(JsonNode? a, string k, int def) => int.TryParse(S(a, k), out var i) ? i : def;
    private static Db.Filter FilterOf(JsonNode? a) => new(S(a, "search"), S(a, "band"), S(a, "mode"), S(a, "from"), S(a, "to"), S(a, "confirmed"));

    private static Dictionary<string, string> QsoOf(JsonNode? n)
    {
        var q = new Dictionary<string, string>();
        if (n is JsonObject o)
            foreach (var kv in o)
                if (kv.Value is JsonValue v && v.ToString().Trim().Length > 0) q[kv.Key.ToLowerInvariant()] = v.ToString().Trim();
        return q;
    }

    public async Task<object?> Handle(string cmd, JsonNode? a)
    {
        switch (cmd)
        {
            case "init":
                return new
                {
                    version = AppInfo.Version, settings = _settings, count = _db.Count(),
                    secrets = SecretNames.ToDictionary(n => n, n => Secret(n).Length > 0),
                    cty = new { version = _cty.Version, entities = _cty.EntityCount },
                    bands = Geo.BandNames, pending = Pending(), psk = PskStatus(),
                    limits = Geo.BandNames.Select(b => (Band: b, L: Geo.BandLimits(b, Region))).Where(x => x.L != null).ToDictionary(x => x.Band, x => new[] { x.L!.Value.Lo, x.L.Value.Hi }), own = OwnStatus(), rig = RigStatus(), tx = TxStatus(), dataDir = _dataDir,
                    cluster = new { connected = _cluster.Connected, message = _cluster.Message, wanted = _cluster.Wanted, web = _summitOn },
                };

            case "settings.save":
            {
                _tx.StopNow(); await Task.Run(() => _cwKey.Stop()); RttyStop(); SstvStop(); await EndSplit();
                if ((a as JsonObject)?["settings"] is JsonObject incoming)
                {
                    var s = JsonNode.Parse(DefaultSettings)!.AsObject();
                    Merge(s, _settings); Merge(s, incoming);
                    _settings = s;
                    _db.SetSetting("settings", s.ToJsonString());
                }
                if ((a as JsonObject)?["secrets"] is JsonObject sec)
                    foreach (var kv in sec)
                        if (kv.Value is JsonValue v && v.ToString().Length > 0) SetSecret(kv.Key, v.ToString());
                if ((a as JsonObject)?["clearSecrets"] is JsonArray clr)
                    foreach (var n in clr) if (n != null) SetSecret(n.ToString(), "");
                _online = new Online(Cfg, Secret);
                _blocked.Clear();
                InvalidateSets();
                ApplyTx();
                StartListeners(); ReapplyCluster(); Emit("dx.changed", null);
                return await Handle("init", null);
            }

            case "qso.list":
            {
                var (rows, total) = _db.List(FilterOf(a), Math.Clamp(I(a, "limit", 200), 1, 1000), Math.Max(0, I(a, "offset", 0)));
                return new { rows, total };
            }
            case "qso.get": return _db.Get(I(a, "id", 0));

            case "qso.save":
            {
                var q = QsoOf((a as JsonObject)?["qso"]);
                if (q.GetValueOrDefault("call", "").Length == 0) throw new Exception("Inserisci il nominativo");
                if (q.GetValueOrDefault("qso_date", "").Length != 8) throw new Exception("Data non valida");
                if (q.ContainsKey("id"))
                {
                    // cambiati locatore o nominativo: i valori ricavati da quelli vecchi vanno ricalcolati
                    if (_db.Get(I(a?["qso"], "id", 0)) is { } was)
                    {
                        bool Same(string k) => q.GetValueOrDefault(k, "") == was.GetValueOrDefault(k, "");
                        void Stale(params string[] ks) { foreach (var k in ks) if (Same(k)) q.Remove(k); }
                        if (!Same("gridsquare")) Stale("lat", "lon", "distance"); if (!Same("my_gridsquare")) Stale("my_lat", "my_lon", "distance"); if (!Same("call")) Stale("pfx");
                        Geometry(q); Awards.DropStale(q, was, _cty);
                    }
                    Enrich(q);
                    long id = _db.Save(q);
                    InvalidateSets();
                    Emit("qso.updated", _db.Get(id));
                    return new { id, duplicate = false };
                }
                var (nid, dup) = AddQso(q, "manual", S(a, "force") == "true");
                bool rec = false; if (!dup && S(a, "rec") == "true") try { rec = RecordQso(nid, q, Geo.ParseDouble(S(a, "recFrom"))); } catch (Exception ex) { Log("Registrazione del QSO: " + ex.Message); }
                return new { id = nid, duplicate = dup, rec };
            }

            case "qso.delete":
            {
                var ids = ((a as JsonObject)?["ids"] as JsonArray)?.Select(n => long.Parse(n!.ToString())).ToList() ?? new();
                _db.Delete(ids); foreach (var i in ids) try { File.Delete(RecFile(i)); } catch { }
                InvalidateSets();
                Emit("log.changed", null);
                return new { deleted = ids.Count };
            }

            case "qso.check":
            {
                var call = S(a, "call").Trim().ToUpperInvariant();
                var ent = _cty.Lookup(call);
                var grid = S(a, "grid");
                var my = Geo.GridToLatLon(Cfg("grid"));
                var pos = Geo.GridToLatLon(grid) ?? (ent != null ? (ent.Lat, ent.Lon) : ((double, double)?)null);
                double? dist = null, az = null;
                if (my != null && pos != null)
                {
                    dist = Math.Round(Geo.DistanceKm(my.Value.Lat, my.Value.Lon, pos.Value.Item1, pos.Value.Item2));
                    az = Math.Round(Geo.Bearing(my.Value.Lat, my.Value.Lon, pos.Value.Item1, pos.Value.Item2));
                }
                var w = _db.Worked(call, S(a, "band"), S(a, "mode"), ent?.Dxcc.ToString() ?? "", grid.Length >= 4 ? grid[..4] : "");
                return new
                {
                    call, entity = ent, worked = w, previous = _db.ByCall(call), // tutti (fino a 50): servono alla griglia banda × modo di Nuovo QSO
                    distanceKm = dist, azimuth = az, azimuthLp = az.HasValue ? (az + 180) % 360 : null,
                    lat = pos?.Item1, lon = pos?.Item2,
                };
            }

            case "lookup":
            {
                var info = await _online.Lookup(S(a, "call").Trim().ToUpperInvariant());
                return info;
            }

            case "adif.import":
            {
                var text = S(a, "text");
                return await Task.Run(() =>
                {
                    var parsed = Adif.Parse(text);
                    // dati della propria stazione nel file: si possono riprendere nelle Impostazioni
                    var mine = parsed.Records.Where(r => r.GetValueOrDefault("station_callsign", "").Equals(Cfg("callsign"), StringComparison.OrdinalIgnoreCase) && r.ContainsKey("my_city"))
                        .OrderByDescending(Db.ComputeTs).Take(200).ToList();
                    var station = new Dictionary<string, string>();
                    foreach (var (k, c) in MyFields.Where(f => f.Field != "operator").Append(("my_antenna", "antenna")).Append(("my_rig", "rigName")))
                        if (Cfg(c).Length == 0 && mine.Select(r => r.GetValueOrDefault(k, "")).FirstOrDefault(v => v.Length > 0) is { } v) station[c] = v;
                    int fieldCount = parsed.Records.SelectMany(r => r.Keys).Distinct().Count();
                    var (added, dupes, updated) = _db.Import(parsed.Records, Enrich);
                    InvalidateSets();
                    Log($"Import ADIF: {added} aggiunti, {dupes} già presenti ({updated} completati), {parsed.Errors.Count} errori");
                    Emit("log.changed", null);
                    return new { added, dupes, updated, fieldCount, station, errors = parsed.Errors.Take(50).ToList(), errorCount = parsed.Errors.Count };
                });
            }
            case "adif.export": return new { text = Adif.Write(_db.All(FilterOf(a))), name = $"dxstation_{DateTime.UtcNow:yyyyMMdd_HHmm}.adi" };
            case "csv.export":
            {
                var sb = new StringBuilder(); var all = _db.All(FilterOf(a));
                var cols = Db.Cols.Concat(all.SelectMany(q => q.Keys).Where(k => k is not ("id" or "ts" or "source") && !Db.Cols.Contains(k)).Distinct().Order()).ToList();
                sb.AppendLine(string.Join(";", cols));
                foreach (var q in all)
                    sb.AppendLine(string.Join(";", cols.Select(c => "\"" + q.GetValueOrDefault(c, "").Replace("\"", "\"\"") + "\"")));
                return new { text = sb.ToString(), name = $"dxstation_{DateTime.UtcNow:yyyyMMdd_HHmm}.csv" };
            }

            case "cabrillo.export":
            {
                var contest = S(a, "contest").Trim();
                if (contest.Length == 0) throw new Exception("Indica il nome del contest");
                static string Safe(string s) => string.Concat(s.Select(ch => char.IsLetterOrDigit(ch) || ch == '-' ? ch : '_'));
                return new { text = Cabrillo(_db.All(FilterOf(a)), contest, S(a, "category")), name = $"{Safe(Cfg("callsign").ToUpperInvariant())}_{Safe(contest)}.cbr" };
            }

            case "qso.bulkUpdate":
            {
                var ids = ((a as JsonObject)?["ids"] as JsonArray)?.Select(n => long.Parse(n!.ToString())).ToList() ?? new();
                var fields = QsoOf((a as JsonObject)?["fields"]);
                var clear = ((a as JsonObject)?["clear"] as JsonArray)?.Select(n => n!.ToString().ToLowerInvariant()).ToList() ?? new();
                foreach (var k in fields.Keys.Concat(clear))
                    if (k is "id" or "call" or "qso_date" or "time_on" or "ts" or "source" or "extra") throw new Exception("Campo non modificabile in blocco: " + k);
                if (fields.Count == 0 && clear.Count == 0) throw new Exception("Nessun campo da modificare");
                int n2 = 0;
                foreach (var id in ids)
                {
                    var q = _db.Get(id);
                    if (q == null) continue;
                    foreach (var kv in fields) q[kv.Key] = kv.Value;
                    foreach (var k in clear) q.Remove(k);
                    Awards.DropStale(q, _db.Get(id)!, _cty); Awards.Fill(q, _cty); _db.Save(q);
                    n2++;
                }
                InvalidateSets();
                Log($"Modifica multipla: {n2} QSO, campi {string.Join(",", fields.Keys.Concat(clear))}");
                Emit("log.changed", null);
                return new { updated = n2 };
            }

            case "map.entities":
            {
                var status = _db.DxccStatus(S(a, "band"));
                return _cty.Entities.Select(e => new
                {
                    dxcc = e.Dxcc, name = e.Name, prefix = e.Prefix, lat = e.Lat, lon = e.Lon, cont = e.Cont, cq = e.Cq, itu = e.Itu,
                    status = status.GetValueOrDefault(e.Dxcc.ToString(), ""),
                }).ToList();
            }

            case "psk.fetch": return await PskFetch(Math.Clamp(I(a, "seconds", 3600), 60, 86400));

            case "stats": return _db.Stats(Cfg("grid"));
            case "awards": return _db.Awards();

            case "map.qsos":
            {
                var (rows, _) = _db.List(FilterOf(a), Math.Clamp(I(a, "limit", 3000), 1, 20000), 0);
                var list = new List<object>();
                foreach (var q in rows)
                {
                    var pos = Geo.GridToLatLon(q.GetValueOrDefault("gridsquare"));
                    pos ??= Geo.ParseLoc(q.GetValueOrDefault("lat"), q.GetValueOrDefault("lon"));
                    bool approx = pos == null;
                    if (pos == null && int.TryParse(q.GetValueOrDefault("dxcc"), out var dn) && _cty.ByDxcc(dn) is { } e) pos = (e.Lat, e.Lon);
                    if (pos == null) continue;
                    list.Add(new
                    {
                        id = q["id"], call = q["call"], lat = pos.Value.Lat, lon = pos.Value.Lon, approx,
                        band = q.GetValueOrDefault("band", ""), mode = Db.DisplayMode(q), date = q.GetValueOrDefault("qso_date", ""),
                        country = q.GetValueOrDefault("country", ""), grid = q.GetValueOrDefault("gridsquare", ""),
                        confirmed = q.GetValueOrDefault("lotw_qsl_rcvd") == "Y" || q.GetValueOrDefault("qsl_rcvd") == "Y" || q.GetValueOrDefault("eqsl_qsl_rcvd") == "Y",
                    });
                }
                var my = Geo.GridToLatLon(Cfg("grid"));
                return new { qsos = list, home = my != null ? new { lat = my.Value.Lat, lon = my.Value.Lon } : null };
            }

            case "decodes.recent": lock (_sync) return _decodes.ToList();
            case "decodes.clear": lock (_sync) _decodes.Clear(); return true;
            case "settings.theme": // dal pulsante in alto: salva senza riavviare i collegamenti
                _settings["theme"] = S(a, "theme") == "light" ? "light" : "dark";
                _db.SetSetting("settings", _settings.ToJsonString());
                return true;
            case "rx.devices": return AudioSourceList();
            case "rx.status": return RxStatus();
            case "rx.start": StartRx(); return RxStatus();
            case "rx.stop": StopRx(); return RxStatus();
            case "rx.listen": if (S(a, "on").Length > 0) Listen(S(a, "on") == "true"); return ListenStatus();
            case "rx.set":
            {
                // modo, frequenza, ingresso e canale: si salvano subito e valgono senza riavviare tutto
                _tx.StopNow(); await Task.Run(() => _cwKey.Stop());
                var rx = _settings["rx"]!.AsObject(); bool restart = false;
                foreach (var k in new[] { "mode", "dial", "device", "channel" })
                    if ((a as JsonObject)?[k] is JsonValue v) { if (k is "device" or "channel") restart |= rx[k]?.ToString() != v.ToString(); rx[k] = v.DeepClone(); }
                rx["mode"] = FtxMode.ByName(Cfg("rx.mode")).Name;
                _db.SetSetting("settings", _settings.ToJsonString());
                if (_rig.Connected && (a as JsonObject)?["dial"] != null)
                    try { await EndSplit(); _hold = null; var d = Geo.ParseDouble(Cfg("rx.dial")); await _rig.Tune(d, WantedMode); Log($"Radio: {_rig.FreqMHz:0.000000} MHz {_rig.Mode}"); Emit("rig", RigStatus()); }
                    catch (Exception ex) { Log("Frequenza alla radio: " + ex.Message); Emit("toast", new { kind = "error", text = "Radio: " + ex.Message }); }
                ApplyLevels(); SendStatus();
                if (_rx.Running) { if (restart) StartRx(); else { _rx.SetMode(FtxMode.ByName(Cfg("rx.mode"))); EmitOwn(); } }
                else if (_listen.Running && restart) Listen(true);
                return RxStatus();
            }

            case "tx.status": return TxStatus();
            case "tx.options": return new { devices = Platform.AudioHw.Devices().Where(d => d.Output), ports = ComPorts(), rig = _rig.Connected, rigType = Cfg("rig.type"), rigPort = _rig.SerialPort, rigModel = _rig.Model };
            case "tx.set":
            {
                var tx = _settings["tx"]!.AsObject();
                foreach (var k in new[] { "device", "ptt", "port", "delay", "out", "audioSrc" })
                    if ((a as JsonObject)?[k] is JsonValue v && tx[k]?.ToString() != v.ToString()) { _tx.StopNow(); break; } // si cambia la radio: prima ci si ferma
                if (!CfgBool("tx.qsyTx") && _tx.Transmitting && (a as JsonObject)?["freq"] != null) throw new Exception("Frequenza bloccata durante la trasmissione: si cambia in Impostazioni → FT8-FT4-FT2");
                EditTx(t => { foreach (var k in t.Select(p => p.Key).ToList()) if (k != "level" && (a as JsonObject)?[k] is JsonValue v) t[k] = v.DeepClone(); });
                if ((a as JsonObject)?["level"] is JsonValue lv && int.TryParse(lv.ToString(), out var lvn)) { if ((a as JsonObject)!["auto"] == null) EditTx(t => t["auto"] = false); StoreLevel(Math.Clamp(lvn, 0, 100)); } // regolato a mano: l'automatico si spegne
                EditTx(t => { t["freq"] = Math.Clamp(CfgInt("tx.freq", 1500), 200, 3000); t["rxFreq"] = Math.Clamp(CfgInt("tx.rxFreq", 1500), 200, 3500); });
                lock (_txEdit) _db.SetSetting("settings", _settings.ToJsonString()); // due modifiche insieme: niente salvataggio mentre l'altra cambia le impostazioni
                ApplyTx(); if ((a as JsonObject)?["parity"] != null) _tx.Parity = CfgInt("tx.parity", 0);
                Emit("tx", TxStatus());
                return TxStatus();
            }
            case "tx.cq":
                if (DxMode == "fox") { _tx.StartFox(); Log("Fox avviato"); return TxStatus(); }
                if (DxMode == "hound") throw new Exception("In modo Hound non si chiama CQ: fai doppio clic sul Fox per chiamarlo");
                _tx.Parity = CfgInt("tx.parity", 0) & 1; _tx.CallCq(); Log("Chiamata CQ"); return TxStatus();
            case "tx.foxQueue": _fox.Queue(S(a, "call").Trim().ToUpperInvariant(), S(a, "on") != "false"); Emit("tx", TxStatus()); return TxStatus();
            case "tx.foxClear": _fox.Clean(DateTime.UtcNow.AddHours(1)); Emit("tx", TxStatus()); return TxStatus();
            case "tx.step":
                // una stazione scritta a mano si chiama negli intervalli in cui non trasmette
                if (!_tx.Armed) _tx.Parity = I(a, "step", 0) != 6 && LastHeard(_tx.Seq.DxCall) is { } lh ? 1 - SlotParity(lh) : CfgInt("tx.parity", 0) & 1;
                _tx.SetStep((TxStep)I(a, "step", 0)); return TxStatus();
            case "tx.stop": _tx.StopNow(); AutoOff(""); return TxStatus(); // Ferma ed Esc spengono anche la chiamata automatica
            case "auto.set": return AutoSet(S(a, "on").Equals("true", StringComparison.OrdinalIgnoreCase));
            case "auto.alive": lock (_huntLock) _hunt.Alive(DateTime.UtcNow); return true;
            case "tx.tune": _tx.Tune(); return TxStatus();
            case "tx.prepare":
            {
                var pc = S(a, "call").Trim().ToUpperInvariant(); var pg = S(a, "grid").Trim(); var ph = LastHeard(pc);
                if (pg.Length == 0) lock (_sync) pg = _raw.Where(x => x.Call == pc).Select(x => WsjtxProtocol.ParseDecodeText(x.Msg.Message).Grid).LastOrDefault(g => g.Length > 0) ?? "";
                _tx.Prepare(pc, pg, I(a, "report", -10));
                if (!_tx.Armed && ph != null) { EditTx(t => t["rxFreq"] = (int)Math.Clamp(ph.Msg.Df, 200, 3500)); if (!CfgBool("tx.hold")) SetTxFreq((int)Math.Clamp(ph.Msg.Df, 200, 3000)); }
                return TxStatus();
            }
            case "tx.clearDx": _tx.StopNow(); AutoOff(""); _tx.ClearDx(); return TxStatus();
            case "tx.clear": _tx.ClearLines(); return TxStatus();

            case "tx.call":
            {
                // doppio clic con la chiamata automatica accesa: la stazione scelta segue le stesse regole (4 trasmissioni senza risposta)
                int sent0 = _tx.Sent; var res = CallStation(long.TryParse(S(a, "id"), out var did) ? did : 0, S(a, "call"));
                lock (_huntLock) if (_hunt.On) _hunt.Calling(_tx.Seq.DxCall, Geo.BandFromMHz(RxDial()), sent0, _tx.Seq.Step);
                return res;
            }

            case "cluster.connect":
                ConnectCluster(false); return true;
            case "cluster.disconnect": _cluster.Disconnect(); return true;

            case "spot.send": return await SendSpot(a);
            case "psk.status": return PskStatus();
            case { } when cmd.StartsWith("cw."): return await HandleCw(cmd, a);
            case { } when cmd.StartsWith("rtty."): return await HandleRtty(cmd, a);
            case { } when cmd.StartsWith("sstv."): return await HandleSstv(cmd, a);
            case { } when cmd.StartsWith("rig."): return await HandleRig(cmd, a);
            case { } when cmd.StartsWith("pending."): return HandlePending(cmd, a);

            case "sync.status": return SyncStatus(_queueLock.CurrentCount == 0);
            case "sync.enqueueAll":
            {
                var svc = S(a, "service");
                if (!Online.StatusCol.TryGetValue(svc, out var col)) throw new Exception("servizio non valido");
                var ids = _db.NotSent(col);
                foreach (var id in ids) _db.Enqueue(id, svc);
                _blocked.Remove(svc);
                _ = Task.Run(ProcessQueue);
                return new { queued = ids.Count };
            }
            case "sync.markAllSent":
            {
                var svc = S(a, "service");
                if (!Online.StatusCol.TryGetValue(svc, out var col)) throw new Exception("servizio non valido");
                var ids = _db.NotSent(col);
                foreach (var id in ids) _db.SetField(id, col, "Y");
                _db.ClearQueue(svc);
                Emit("log.changed", null);
                return new { marked = ids.Count };
            }
            case "sync.auto": return AutoSyncSet(a);
            case "sync.autoNow": _ = Task.Run(() => AutoSync(true)); return true;
            case "sync.retry": _blocked.Clear(); _db.ResetQueueAttempts(); _ = Task.Run(ProcessQueue); return true;
            case "sync.clearQueue": _db.ClearQueue(S(a, "service") is { Length: > 0 } s1 ? s1 : null); return SyncStatus();
            case "sync.download": return await DownloadConfirmations(S(a, "service"));
            case "sync.export":
            {
                var svc = S(a, "service");
                if (!Online.StatusCol.TryGetValue(svc, out var col)) throw new Exception("servizio non valido");
                var qs = _db.NotSent(col).Select(id => _db.Get(id)).Where(q => q != null).Select(q => q!).ToList();
                if (qs.Count == 0) throw new Exception("nessun QSO da esportare");
                var dir = Path.Combine(_dataDir, "export"); Directory.CreateDirectory(dir);
                var file = Path.Combine(dir, $"{svc}_{DateTime.Now:yyyyMMdd_HHmm}.adi");
                await File.WriteAllTextAsync(file, "DxStation <ADIF_VER:5>3.1.4 <PROGRAMID:9>DxStation <EOH>\r\n" + string.Join("\r\n", qs.Select(Online.UploadRecord)));
                return new { file, count = qs.Count };
            }
            case "sync.test":
            {
                try
                {
                    var r = S(a, "service") switch
                    {
                        "lookup" => await _online.TestLookup(),
                        "qrz" => await _online.TestQrzLogbook(),
                        "clublog" => await _online.TestClubLog(),
                        "lotw" => _online.FindTqsl() is { } p ? new Online.Result(true, "TQSL trovato: " + p) : new Online.Result(false, "TQSL non trovato su questo PC"),
                        _ => new Online.Result(true, "Questo servizio non offre una prova senza inviare dati: verrà verificato al primo caricamento"),
                    };
                    return new { ok = r.Ok, message = r.Message };
                }
                catch (Exception ex) { return new { ok = false, message = ex.Message }; }
            }

            case "cty.update":
            {
                await UpdateCty();
                return new { version = _cty.Version, entities = _cty.EntityCount };
            }

            case "backup.now":
            {
                var dir = Path.Combine(_dataDir, "backup");
                Directory.CreateDirectory(dir);
                var file = Path.Combine(dir, $"dxstation_{DateTime.UtcNow:yyyyMMdd_HHmmss}.adi");
                await File.WriteAllTextAsync(file, Adif.Write(_db.All()));
                return new { file };
            }

            default:
                if (cmd.StartsWith("contest.") && cmd != "contest.list") return await Task.Run(() => HandleContest(cmd, a));
                if (cmd.Split('.')[0] is "rec" or "prop" or "swr" or "backup" || cmd.StartsWith("applog.") || cmd is "awards.missing" or "sync.enqueue") return await HandleExtras(cmd, a) ?? throw new Exception("Comando sconosciuto: " + cmd);
                return await HandleDx(cmd, a);
        }
    }

    /// <summary>Esegue una richiesta JSON {id, cmd, args} e restituisce la risposta JSON {id, ok, result|error}.</summary>
    public async Task<string> HandleJson(string requestJson)
    {
        JsonNode? id = null;
        try
        {
            var req = JsonNode.Parse(requestJson)!.AsObject();
            id = req["id"]?.DeepClone();
            var result = await Handle(req["cmd"]!.ToString(), req["args"]);
            return JsonSerializer.Serialize(new { id, ok = true, result }, Json);
        }
        catch (Exception ex)
        {
            Log("Errore comando: " + ex.Message);
            return JsonSerializer.Serialize(new { id, ok = false, error = ex.Message }, Json);
        }
    }

    public static string EventJson(string name, object? data) => JsonSerializer.Serialize(new { @event = name, data }, Json);

    /// <summary>Arresto d'emergenza della trasmissione, per quando il programma sta per chiudersi.</summary>
    public void PanicStop() { try { _cwKey.Stop(); } catch { } try { MoxOff(); } catch { } try { _tx.StopNow(); } catch { } }

    public void Dispose()
    {
        ClosingStep = "trasmettitore"; _cwKey.Stop(); _tx.Dispose(); ClosingStep = "radio"; try { EndSplit().Wait(2000); SaveDial(); } catch { }
        ClosingStep = "ricevitore"; _rx.Dispose(); _listen.Dispose(); ClosingStep = "uscite"; _psk?.Dispose(); _outUdp?.Dispose(); _timer5s.Dispose(); _timerQueue.Dispose();
        ClosingStep = "cluster"; _dxTimer?.Dispose(); _refresh?.Cancel(); _cluster.Dispose(); ClosingStep = "CAT"; _rig.Dispose(); PropFlush(true);
        ClosingStep = "copia di sicurezza"; if (Cfg("backup.auto") != "false" && _logChangedAt > _backupAt) try { FullNow("chiusura", true).Wait(4000); } catch (Exception ex) { Log("Copia alla chiusura non riuscita: " + ex.Message); }
        ClosingStep = "log"; _db.Dispose(); ClosingStep = "fine";
    }

    /// <summary>Punto a cui è arrivata la chiusura.</summary>
    public string ClosingStep { get; private set; } = "finestra";

    /// <summary>Se la chiusura resta bloccata termina comunque il programma, rilasciando prima il PTT e annotando dove si era fermato.</summary>
    public void ForceExitAfter(int ms) => new Thread(() =>
    {
        Thread.Sleep(ms);
        var t = new Thread(() => { _tx.Emergency(); Log("Chiusura bloccata (" + ClosingStep + "): programma terminato"); }) { IsBackground = true }; t.Start(); t.Join(1500);
        System.Diagnostics.Process.GetCurrentProcess().Kill();
    }) { IsBackground = true, Name = "Chiusura" }.Start();
}
