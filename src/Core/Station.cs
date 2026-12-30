using System.Globalization;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using DxStation.Core.Digital;

namespace DxStation.Core;

/// <summary>Parte del motore che riguarda la stazione: radio, split, livelli, invio di spot e QSO ad altri servizi e programmi.</summary>
public sealed partial class Backend
{
    private PskReporter? _psk; private WsjtxOut? _outUdp; private string _outKey = "";
    private readonly Dictionary<string, int> _heard = new();
    /// <summary>Solo per le prove: indirizzo a cui inviare i rapporti, e intervallo in secondi.</summary>
    public (string Host, int Port, double Interval) PskTarget { get; set; } = (PskReporter.Host, PskReporter.Port, 300);
    public string SpotUrl { get; set; } = "http://www.dxsummit.fi/SendSpot.aspx";
    /// <summary>Apre la porta del CAT: di norma una COM, nelle prove una radio simulata.</summary>
    public Func<SerialOptions, int, ICatPort> CatPort { get; set; } = (o, baud) => new SerialCatPort(o, baud);

    // ================= radio =================
    private SerialOptions SerialCfg() => new(Cfg("rig.serial"), CfgInt("rig.baud", 0), CfgInt("rig.dataBits", 8), CfgInt("rig.stopBits", 1), Cfg("rig.handshake"), Cfg("rig.dtr"), Cfg("rig.rts"));

    private double? _hold; private DateTime _holdUntil = DateTime.MaxValue; private long _shift, _splitSet; private bool _splitOn, _wasConnected, _restoreDial;
    private double _lastDial; private DateTime _dialChanged = DateTime.MinValue;
    private int Region => CfgInt("ui.region", 0);

    /// <summary>Frequenza di ricezione (MHz). Durante la trasmissione con lo split «Fake It» la radio è spostata: vale quella di prima.</summary>
    private double RxDial()
    {
        double d = _rig.Connected && _rig.FreqMHz > 0 ? _rig.FreqMHz : Geo.ParseDouble(Cfg("rx.dial"));
        if (_hold is { } h)
        {
            if (DateTime.UtcNow < _holdUntil && Math.Abs(d - h) > 1.5e-6 || _holdUntil == DateTime.MaxValue) return h;
            _hold = null;
        }
        if (Math.Abs(d - _lastDial) > 1e-5) { _lastDial = d; _dialChanged = DateTime.UtcNow; }
        return d;
    }

    private string WantedMode => Cfg("rig.mode") switch { "usb" => "USB", "data" => "PKTUSB", _ => "" };
    private bool ModeOk => WantedMode.Length == 0 || _rig.Mode == WantedMode || (WantedMode == "PKTUSB" && _rig.Mode == "DATA");
    private bool SplitActive => _rig.Connected && Cfg("rig.split") is "rig" or "fake" && _rig.Connected;

    /// <summary>Con lo split la nota audio resta fra 1500 e 2000 Hz: le armoniche cadono fuori dal filtro di trasmissione.</summary>
    private double SplitTone(double f)
    {
        _shift = SplitActive ? (long)Math.Floor(f / 500) * 500 - 1500 : 0;
        return f - _shift;
    }

    private void BeforeTx()
    {
        if (!_rig.Connected) return;
        bool silent = _tx.SilentTest; _tx.SilentTest = false;
        _rig.NoteTx(true); if (CfgBool("tx.auto") && !silent) { double t = TxEngine.Now(); _ = Task.Run(() => AutoLevels(t)); }
        if (!ModeOk) { double dial = RxDial(); _rig.SetMode(WantedMode).GetAwaiter().GetResult(); _rig.SetFreq(dial).GetAwaiter().GetResult(); } // cambiando modo la frequenza può spostarsi
        // uno split acceso a mano (dalla pagina Radio o sulla radio) farebbe trasmettere sull'altro VFO
        if (_rig.Yaesu != null && _rig.Split && !_splitOn && !(SplitActive && Cfg("rig.split") == "rig")) _rig.SetSplit(null).GetAwaiter().GetResult();
        if (!SplitActive) return;
        double rx = RxDial(); long tx = (long)Math.Round(rx * 1e6) + _shift;
        if (Cfg("rig.split") == "rig") { if (!_splitOn || _splitSet != tx) { _rig.SetSplit(tx / 1e6).GetAwaiter().GetResult(); _splitOn = true; _splitSet = tx; } }
        else if (_shift != 0) { _holdUntil = DateTime.MaxValue; _hold = rx; _rig.SetFreq(tx / 1e6).GetAwaiter().GetResult(); }
    }

    private void AfterTx()
    {
        _rig.NoteTx(false);
        if (_hold is not { } h) return;
        try
        {
            for (int i = 0; ; i++)
                try { _rig.SetFreq(h).GetAwaiter().GetResult(); break; } catch when (i < 2) { Thread.Sleep(200); }
        }
        finally { _holdUntil = DateTime.UtcNow.AddSeconds(4); }
    }

    private async Task EndSplit()
    {
        if (!_splitOn) return;
        _splitOn = false; if (_rig.Connected) try { await _rig.SetSplit(null); } catch (Exception ex) { Log("Fine dello split: " + ex.Message); }
    }

    private string _rigKey = "";
    private void StartRig(bool force = false)
    {
        // se i dati del collegamento non sono cambiati la porta resta aperta; modo e split valgono subito
        var key = string.Join("|", new[] { "enabled", "type", "host", "port", "omniRig", "serial", "baud", "dataBits", "stopBits", "handshake", "dtr", "rts", "poll" }.Select(k => Cfg("rig." + k)));
        if (!force && key == _rigKey) { if (_rig.Connected && _rx.Running) _ = Task.Run(PrepareRig); return; }
        _rigKey = key; _splitOn = false; _wasConnected = false;
        double poll = Math.Max(0.3, Geo.ParseDouble(Cfg("rig.poll")));
        if (!CfgBool("rig.enabled")) _rig.Stop();
        else if (Cfg("rig.type") == "omnirig") _rig.StartOmniRig(CfgInt("rig.omniRig", 1), poll);
        else if (Cfg("rig.type") == "yaesu") { var o = SerialCfg(); _rig.StartYaesu(b => CatPort(o, b), o.Port, o.Baud, poll); }
        else _rig.Start(Cfg("rig.host"), CfgInt("rig.port", 4532), poll);
    }

    private void OnRigChanged()
    {
        if (_rig.Connected && !_wasConnected) { _wasConnected = true; Log($"Radio collegata: {_rig.Model} {_rig.FreqMHz:0.000000} MHz {_rig.Mode}"); if (_rx.Running || _restoreDial) _ = Task.Run(PrepareRig); }
        else if (!_rig.Connected && _wasConnected) { _wasConnected = false; Log("Radio scollegata: " + _rig.Error); }
        _listen.Narrow = _rig.Connected && _rig.Mode.ToUpperInvariant() is "RTTY" or "RTTYR" or "CW" or "CWR";
        SwrWatch(); ApplyLevels(); Emit("rig", RigStatus()); EmitOwn();
    }

    /// <summary>All'avvio della ricezione: ultima frequenza usata e modo, se richiesti.</summary>
    private async Task PrepareRig()
    {
        try
        {
            if (!_rig.Connected || _tx.Transmitting) return;
            if (_restoreDial) { _restoreDial = false; var d = Geo.ParseDouble(Cfg("rx.dial")); if (d > 0 && Math.Abs(d - _rig.FreqMHz) > 1e-6) { await _rig.Tune(d, WantedMode); Emit("rig", RigStatus()); return; } }
            if (!ModeOk) await _rig.Tune(RxDial(), WantedMode);
        }
        catch (Exception ex) { Log("Preparazione della radio: " + ex.Message); Emit("toast", new { kind = "warn", text = "Radio: " + ex.Message }); }
        Emit("rig", RigStatus());
    }

    private void SaveDial()
    {
        if (!_rig.Connected) return;
        _settings["rx"]!["dial"] = Math.Round(RxDial(), 6); SaveSettings();
    }
    private void SaveSettings() => _db.SetSetting("settings", _settings.ToJsonString());

    private object RigStatus()
    {
        var m = _rig.Meters;
        return new
        {
            enabled = CfgBool("rig.enabled"), connected = _rig.Connected, freq = _hold ?? _rig.FreqMHz, mode = _rig.Mode, band = Geo.BandFromMHz(_hold ?? _rig.FreqMHz),
            model = _rig.Model, error = _rig.Error, split = _rig.Split, baud = _rig.Baud, type = Cfg("rig.type"), s = m.S, watt = m.Watt, swr = m.Swr, alc = m.Alc, powerSet = m.PowerSet,
        };
    }

    private IPtt OpenPtt()
    {
        var kind = Cfg("tx.ptt");
        if (kind == "cat") return new RigPtt(_rig, Cfg("tx.audioSrc"));
        if (kind is not ("rts" or "dtr")) return new VoxPtt();
        // la porta del PTT è la stessa del CAT: si usa quella già aperta
        return _rig.SerialPort.Length > 0 && _rig.SerialPort.Equals(Cfg("tx.port"), StringComparison.OrdinalIgnoreCase) ? new SharedLinePtt(_rig, kind == "dtr") : new SerialPtt(Cfg("tx.port"), kind == "dtr");
    }

    private async Task<object?> HandleRig(string cmd, JsonNode? a)
    {
        switch (cmd)
        {
            case "rig.status": return RigStatus();
            case "rig.ports": return ComPorts();
            case "rig.kp": return await _online.KpNow();
            case "rig.solar":
            {
                // dati di hamqsl.com per la pagina Propagazione
                var s = await _online.HamQslNow();
                return s == null ? null : new
                {
                    updated = s.Updated == DateTime.MinValue ? "" : s.Updated.ToString("o"), values = s.Values,
                    bands = s.Bands.Select(x => new { band = x.Band, day = x.Day, night = x.Night }), vhf = s.Vhf.Select(x => new { name = x.Name, where = x.Where, cond = x.Cond }),
                };
            }
            case "rig.panel" or "rig.set" or "rig.mode" or "rig.band" or "rig.vfo" or "rig.vfoFreq" or "rig.tuner" or "rig.mox" or "rig.memories" or "rig.recall": return await HandlePanel(cmd, a);
            case "rig.setFreq": if (_mox || _cwKey.Active) throw new Exception("Ferma prima la trasmissione"); _tx.StopNow(); await _rig.SetFreq(Geo.ParseDouble(S(a, "mhz"))); return true;
            case "rig.power": MoxOff(); await Task.Run(() => _cwKey.Stop()); _tx.StopNow(); await _rig.Power(S(a, "on") == "true"); return true;
            case "rig.test":
            {
                if (!CfgBool("rig.enabled")) throw new Exception("Attiva prima il controllo della radio");
                var until = DateTime.UtcNow.AddSeconds(7);
                while (!_rig.Connected && DateTime.UtcNow < until) await Task.Delay(100);
                if (!_rig.Connected) throw new Exception(_rig.Error.Length > 0 ? _rig.Error : "La radio non risponde");
                return RigStatus();
            }
            case "rig.find":
            {
                // si interroga ogni porta COM con la sola richiesta di identificazione; quella già in uso si libera prima
                _tx.StopNow(); await Task.Run(() => _cwKey.Stop()); _rig.Stop(); await Task.Delay(300);
                try
                {
                    var o = SerialCfg(); var ports = ComPorts(); var notes = new List<string>();
                    var found = await Task.WhenAll(ports.Select(p => Task.Run(() =>
                    {
                        try { return YaesuCat.Probe(b => CatPort(o with { Port = p }, b)) is { } r ? new { port = p, model = r.Model, baud = r.Baud } : null; }
                        catch (Exception ex) { lock (notes) notes.Add(ex.Message); return null; }
                    })));
                    return new { found = found.Where(f => f != null).ToList(), ports, notes };
                }
                finally { StartRig(true); Emit("rig", RigStatus()); }
            }
            case "rig.ptt": _tx.Tune(true); return TxStatus(); // prova del PTT: tre secondi senza audio
            default: throw new Exception("Comando sconosciuto: " + cmd);
        }
    }

    // ================= livelli per banda e modo =================
    private string LevelKey => Geo.BandFromMHz(RxDial()) + "|" + Cfg("rx.mode");

    private void ApplyLevels()
    {
        double Of(string map, double def) => (_settings["tx"]?[map] as JsonObject)?[LevelKey] is JsonValue v && double.TryParse(v.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var i) ? i : def;
        double lv = CfgInt("tx.level", 30), tx = CfgBool("tx.memTx") || CfgBool("tx.auto") ? Of("levels", lv) : lv;
        _tx.Gain = (float)(Math.Clamp(tx, 0, 100) / 100);
        _tx.TuneGain = CfgBool("tx.memTune") ? (float)(Math.Clamp(Of("tuneLevels", tx), 0, 100) / 100) : null;
    }

    private int CurrentLevel => (int)Math.Round((_tx.Tuning ? _tx.TuneGain ?? _tx.Gain : _tx.Gain) * 100);

    // ================= livello automatico =================
    private readonly Dictionary<string, AutoLevel> _auto = new(); private int _autoRun; private volatile string _autoState = "";

    /// <summary>Durante ogni trasmissione FT8, FT4 e FT2 legge potenza e ALC e corregge il livello, fino a potenza piena con ALC fermo.</summary>
    private async Task AutoLevels(double t0)
    {
        int run = Interlocked.Increment(ref _autoRun); string key = LevelKey; AutoLevel al; lock (_auto) { if (!_auto.TryGetValue(key, out al!)) _auto[key] = al = new(); }
        bool Mine() => run == Volatile.Read(ref _autoRun); bool seen = false, moved = false; RigMeters? last = null; double quiet = 0;
        try
        {
            while (Mine() && _tx.Air.From <= t0) { if (TxEngine.Now() > t0 + 8) return; await Task.Delay(30); }
            al.Begin(); quiet = _tx.Air.From + 0.6; // il primo mezzo secondo i misuratori stanno ancora salendo
            while (Mine() && _tx.Transmitting && CfgBool("tx.auto"))
            {
                await Task.Delay(30); var m = _rig.Meters; double now = TxEngine.Now(); if (ReferenceEquals(m, last)) continue; last = m;
                if (now < quiet || now > _tx.Air.To - 0.3 || m.Alc is not { } alc) continue;
                bool tune = _tx.Tuning && _tx.TuneGain != null; double g = tune ? _tx.TuneGain!.Value : _tx.Gain, x = al.Step(g, alc, m.Watt, m.PowerSet, m.Swr); seen = true; bool ch = Math.Abs(x - g) > 1e-4;
                if (ch) { if (tune) _tx.TuneGain = (float)x; else _tx.Gain = (float)x; KeepLevel(key, x, tune); moved = true; quiet = now + 0.5; }
                if (ch || _autoState != al.State) { _autoState = al.State; Emit("tx", TxStatus()); }
            }
            if (!Mine()) return;
            if (!seen && TxEngine.Now() - t0 > 3) { _autoState = "none"; Emit("tx", TxStatus()); }
            if (moved) { _db.SetSetting("settings", _settings.ToJsonString()); Log($"Livello automatico {key}: {CurrentLevel}% ({al.State})"); }
        }
        catch (Exception ex) { Log("Livello automatico: " + ex.Message); }
    }

    private void KeepLevel(string key, double gain, bool tune)
    {
        EditTx(tx =>
        {
            var map = tune ? "tuneLevels" : "levels"; if (tx[map] is not JsonObject) tx[map] = new JsonObject();
            tx[map]![key] = Math.Round(gain * 100, 1); if (!tune) tx["level"] = (int)Math.Round(gain * 100);
        });
    }

    /// <summary>Cambia le impostazioni di trasmissione su una copia e poi la mette al loro posto: chi le sta leggendo (la pagina, il salvataggio) non le vede mai a metà.</summary>
    private void EditTx(Action<JsonObject> edit) { lock (_txEdit) { var t = (JsonObject)_settings["tx"]!.DeepClone(); edit(t); _settings["tx"] = t; } }
    private readonly object _txEdit = new();

    private void StoreLevel(int v)
    {
        bool tune = _tx.Tuning && CfgBool("tx.memTune"), mem = CfgBool("tx.memTx"); var key = LevelKey;
        EditTx(tx =>
        {
            if (!tune) tx["level"] = v;
            if (tune || mem) { var k = tune ? "tuneLevels" : "levels"; if (tx[k] is not JsonObject) tx[k] = new JsonObject(); tx[k]![key] = v; }
        });
    }

    // ================= nominativo in CW =================
    private DateTime _lastId = DateTime.UtcNow;
    private bool WantCwId(TxStep step)
    {
        int every = CfgInt("tx.cwidEvery", 0);
        bool yes = CfgBool("tx.cwid") && step == TxStep.Final || every > 0 && (DateTime.UtcNow - _lastId).TotalMinutes >= every;
        if (yes) _lastId = DateTime.UtcNow;
        return yes;
    }

    // ================= ALL.TXT e WAV =================
    private static string F(FormattableString s) => s.ToString(CultureInfo.InvariantCulture);

    private void AllTxt(string line, bool debug = false)
    {
        var how = Cfg("rx.allTxt"); if (how is not ("decoded" or "debug") || debug && how != "debug") return;
        try
        {
            var f = Path.Combine(_dataDir, "ALL.TXT");
            lock (_sync)
            {
                if (File.Exists(f) && new FileInfo(f).Length > 100_000_000) File.Move(f, Path.Combine(_dataDir, $"ALL_{DateTime.UtcNow:yyyyMMdd_HHmmss}.TXT"));
                File.AppendAllText(f, line + "\r\n");
            }
        }
        catch (Exception ex) { Log("ALL.TXT: " + ex.Message); }
    }

    private string _lastTxLine = "";
    private void LogTx()
    {
        if (!_tx.Transmitting) { _lastTxLine = ""; return; }
        if (_tx.OnAir.Length == 0 || _tx.OnAir == _lastTxLine) return;
        _lastTxLine = _tx.OnAir; AllTxt(F($"{DateTime.UtcNow:yyMMdd_HHmmss} {RxDial(),10:0.000000} Tx {Cfg("rx.mode")} {0,6} {0.0,4:0.0} {_tx.Freq,4:0} {_tx.OnAir}"));
    }

    private string WavDir => Cfg("rx.wavDir").Trim() is { Length: > 0 } d ? d : Path.Combine(_dataDir, "wav");
    private string _wavError = "";
    private void OnSlotAudio(float[] x, DateTime start, FtxMode m, int n)
    {
        AllTxt(F($"{start:yyMMdd_HHmmss} {RxDial(),10:0.000000} -- {m.Name} {n} messaggi in {_rx.LastMs} ms, livello {_rx.LevelDb:0.0} dB"), true);
        if (!(Cfg("rx.saveWav") is "all" || Cfg("rx.saveWav") == "decoded" && n > 0)) return;
        try
        {
            Directory.CreateDirectory(WavDir);
            var f = Path.Combine(WavDir, $"{start:yyMMdd_HHmmss}_{m.Name}_{Geo.BandFromMHz(RxDial())}.wav");
            using var w = new NAudio.Wave.WaveFileWriter(f, new NAudio.Wave.WaveFormat(12000, 16, 1)); w.WriteSamples(x, 0, x.Length); _wavError = "";
        }
        catch (Exception ex) { if (_wavError != ex.Message) { _wavError = ex.Message; Log("WAV: " + ex.Message); Emit("toast", new { kind = "error", text = "Audio non salvato: " + ex.Message }); } }
    }

    // ================= uscite verso altri programmi e servizi =================
    private void StartOutputs()
    {
        if (CfgBool("psk.send"))
        {
            if (_psk == null) { _psk = new PskReporter(PskTarget.Host, PskTarget.Port, PskTarget.Interval); _psk.Changed += () => Emit("psk", PskStatus()); }
            _psk.SetStation(Cfg("callsign"), Cfg("grid"), Cfg("antenna"));
        }
        else { _psk?.Dispose(); _psk = null; }
        var key = CfgBool("out.enabled") ? Cfg("out.host") + ":" + CfgInt("out.port", 2237) : "";
        if (key != _outKey)
        {
            _outUdp?.Dispose(); _outUdp = null; _outKey = "";
            if (key.Length > 0)
                try
                {
                    _outUdp = new WsjtxOut(Cfg("out.host"), CfgInt("out.port", 2237)); _outUdp.Request += OnRequest; _outKey = key;
                }
                catch (Exception ex) { Log("Uscita UDP: " + ex.Message); Emit("toast", new { kind = "error", text = "Uscita UDP: " + ex.Message }); }
        }
        SendStatus();
    }

    private object PskStatus() => new { on = _psk != null, sent = _psk?.Sent ?? 0, queued = _psk?.Queued ?? 0, error = _psk?.Error ?? "", last = _psk?.LastSent?.ToString("HH:mm") ?? "" };

    private void SendStatus()
    {
        if (_outUdp is not { } o) return;
        var s = _tx.Seq; uint f = (uint)_tx.Freq;
        o.Send(WsjtxProtocol.BuildFullStatus(OwnId, (ulong)Math.Round(RxDial() * 1e6), Cfg("rx.mode"), s.DxCall, s.DxCall.Length > 0 ? s.Report.ToString("+00;-00") : "", _tx.Armed, _tx.Transmitting, f, f,
            Cfg("callsign"), Cfg("grid"), s.DxGrid, (uint)Math.Round(FtxMode.ByName(Cfg("rx.mode")).Slot), _tx.OnAir));
    }

    /// <summary>Un nominativo è confermato se è già nel log o se è stato sentito almeno due volte in questa sessione.</summary>
    private bool Confirmed(string call)
    {
        int n; lock (_heard) { if (_heard.Count > 20000) _heard.Clear(); _heard.TryGetValue(call, out n); _heard[call] = ++n; }
        return n >= 2 || Sets().Calls.Contains(call);
    }

    /// <summary>Vero se il messaggio supera i filtri scelti per l'uscita UDP.</summary>
    public static bool PassFilter(string message, bool cq, bool isNew, string filter, string hide)
    {
        if (filter == "cq" && !cq || filter == "new" && !isNew) return false;
        foreach (var w in hide.Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries)) if (message.Contains(w, StringComparison.OrdinalIgnoreCase)) return false;
        return true;
    }

    private void Publish(FtxDecode d, DateTime slot, FtxMode m, double dial)
    {
        AllTxt(F($"{slot:yyMMdd_HHmmss} {dial,10:0.000000} Rx {m.Name} {d.Snr,6} {d.Dt,4:0.0} {d.Freq,4:0} {d.Message}"));
        if (_outUdp == null && _psk == null) return;
        var (call, grid, cq) = WsjtxProtocol.ParseDecodeText(d.Message);
        bool ok = !CfgBool("spot.confirmed") || call.Length > 0 && Confirmed(call);
        if (!ok) return;
        var ent = call.Length > 0 ? _cty.Lookup(call) : null;
        if (_outUdp != null)
        {
            var sets = Sets(); var dx = ent?.Dxcc.ToString() ?? "";
            bool isNew = dx.Length > 0 && !sets.DxccBand.Contains(dx + "|" + Geo.BandFromMHz(dial)) || grid.Length == 4 && !sets.Grids.Contains(grid);
            if (PassFilter(d.Message, cq, isNew, Cfg("out.filter"), Cfg("out.hide")))
                _outUdp.Send(WsjtxProtocol.BuildDecode(OwnId, slot, d.Snr, d.Dt, (uint)Math.Max(0, d.Freq), m.Name switch { "FT8" => "~", "FT4" => "+", _ => m.Name }, d.Message));
        }
        // a PSK Reporter: solo nominativi trasmessi per intero, e mai se la frequenza è cambiata durante l'intervallo
        if (_psk is { } p && ent != null && !d.Message.Contains("<" + call + ">") && _dialChanged < slot)
            p.Add(new PskSpot(call, grid, (long)Math.Round(dial * 1e6 + d.Freq), d.Snr, m.Name, slot));
    }

    private void OnRequest(WsjtxMessage r)
    {
        try
        {
            if (!CfgBool("out.accept")) { Log("Richiesta UDP ignorata: l'accettazione è disattivata"); return; }
            if (r.Type == 8) { _tx.StopNow(); Log("Trasmissione fermata da una richiesta UDP"); Notify("Trasmissione fermata da un altro programma"); return; }
            RawDecode? pick;
            lock (_sync) pick = _raw.Where(x => x.Msg.Message == r.Message && x.Msg.TimeMs == r.TimeMs && (DateTime.UtcNow - x.At).TotalMinutes < 5).OrderByDescending(x => x.At).FirstOrDefault();
            if (pick == null) { Log("Richiesta UDP ignorata: decodifica non trovata"); return; }
            CallOwn(pick); Notify($"Chiamata di {pick.Call} richiesta da un altro programma");
        }
        catch (Exception ex) { Log("Richiesta UDP: " + ex.Message); Emit("toast", new { kind = "error", text = ex.Message }); }
    }

    private void Notify(string text)
    {
        if (CfgBool("out.notify")) Emit("toast", new { kind = "info", text });
        if (CfgBool("out.restore")) Emit("window.restore", null);
    }

    private static readonly string[] AdifSend = ["call", "gridsquare", "mode", "submode", "rst_sent", "rst_rcvd", "qso_date", "time_on", "qso_date_off", "time_off", "band", "freq", "station_callsign", "my_gridsquare", "tx_pwr", "comment", "name", "operator"];

    /// <summary>QSO fatto con DxStation: va comunicato agli altri programmi scelti.</summary>
    private async Task BroadcastQso(long id)
    {
        var all = _db.Get(id); if (all == null) return;
        var q = AdifSend.Where(all.ContainsKey).ToDictionary(k => k, k => all[k]); var rec = Adif.Record(q);
        string G(string k) => q.GetValueOrDefault(k, "");
        static DateTime T(string d, string t) => DateTime.TryParseExact(d + (t + "000000")[..6], "yyyyMMddHHmmss", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var r) ? r : DateTime.UtcNow;
        void Fail(string where, string why) { Log($"Invio del QSO a {where}: {why}"); Emit("toast", new { kind = "error", text = $"QSO non inviato a {where}: {why}" }); }
        if (_outUdp is { } o)
        {
            var mode = G("submode").Length > 0 ? G("submode") : G("mode");
            o.Send(WsjtxProtocol.BuildQsoLogged(OwnId, T(G("qso_date"), G("time_on")), T(G("qso_date_off"), G("time_off")), G("call"), G("gridsquare"), (ulong)Math.Round(Geo.ParseDouble(G("freq")) * 1e6), mode, G("rst_sent"), G("rst_rcvd"), G("station_callsign"), G("my_gridsquare")));
            if (CfgBool("out.adif")) o.Send(WsjtxProtocol.BuildLoggedAdif(OwnId, $"\n<adif_ver:5>3.1.4\n<programid:7>DxStation\n<EOH>\n{rec}"));
        }
        if (CfgBool("out.udp2"))
            try
            {
                var (h, p) = (Cfg("out.udp2Host"), CfgInt("out.udp2Port", 2333));
                using var u = new UdpClient(); var b = Encoding.UTF8.GetBytes(rec); await u.SendAsync(b, b.Length, h, p);
            }
            catch (Exception ex) { Fail("server UDP secondario", ex.Message); }
        if (CfgBool("out.tcp"))
            try
            {
                using var t = new TcpClient(); using var ct = new CancellationTokenSource(5000);
                await t.ConnectAsync(Cfg("out.tcpHost"), CfgInt("out.tcpPort", 52001), ct.Token);
                await t.GetStream().WriteAsync(Encoding.UTF8.GetBytes($"<command:3>Log <parameters:{rec.Length}> {rec}"), ct.Token); t.Client.Shutdown(SocketShutdown.Send);
            }
            catch (Exception ex) { Fail("server TCP", ex is OperationCanceledException ? "nessuna risposta" : ex.Message); }
    }

    // ================= registrazione dei QSO fatti con DxStation =================
    private readonly object _pendLock = new();

    private void SaveOwn(Dictionary<string, string> q)
    {
        var call = q["call"]; var (id, dup) = AddQso(q, "dxstation");
        Emit("toast", new { kind = dup ? "warn" : "ok", text = dup ? $"QSO con {call} già presente nel log" : $"QSO con {call} completato e messo a log" });
        if (!dup) { AllTxt($"{DateTime.UtcNow:yyMMdd_HHmmss} QSO logged: {call}"); _ = Task.Run(() => BroadcastQso(id)); }
    }

    private void Comments(Dictionary<string, string> q, string mode)
    {
        var c = new List<string>();
        if (CfgBool("log.reports")) c.Add($"{mode}  Sent: {q["rst_sent"]}  Rcvd: {q["rst_rcvd"]}");
        if (CfgBool("log.distance") && Geo.GridToLatLon(Cfg("grid")) is { } me && Geo.GridToLatLon(q.GetValueOrDefault("gridsquare")) is { } dx)
        {
            double km = Geo.DistanceKm(me.Lat, me.Lon, dx.Lat, dx.Lon);
            c.Add("Distance: " + (CfgBool("ui.miles") ? Math.Round(km * 0.621371) + " mi" : Math.Round(km) + " km"));
        }
        if (c.Count > 0) q["comment"] = string.Join("  ", c);
        if (CfgBool("log.rtty")) { q["mode"] = "RTTY"; q.Remove("submode"); }
    }

    private List<Dictionary<string, string>> Pending() { try { return JsonSerializer.Deserialize<List<Dictionary<string, string>>>(_db.GetSetting("pendingQso") ?? "[]") ?? []; } catch { return []; } }
    private void SetPending(List<Dictionary<string, string>> l) { _db.SetSetting("pendingQso", JsonSerializer.Serialize(l)); Emit("qso.pending", l); }
    private void AddPending(Dictionary<string, string> q) { lock (_pendLock) { var l = Pending(); l.Add(q); SetPending(l); } Emit("window.restore", null); }

    private object? HandlePending(string cmd, JsonNode? a)
    {
        lock (_pendLock)
        {
            var l = Pending(); var key = S(a, "key");
            if (cmd == "pending.list") return l;
            var one = l.FirstOrDefault(q => q["call"] + q["qso_date"] + q["time_on"] == key) ?? throw new Exception("Questo QSO è già stato confermato o scartato");
            if (cmd == "pending.ok")
            {
                var q = QsoOf((a as JsonObject)?["qso"]); if (q.GetValueOrDefault("call", "").Length == 0) throw new Exception("Inserisci il nominativo");
                q["call"] = q["call"].ToUpperInvariant(); SaveOwn(q);
            }
            l.Remove(one); SetPending(l); return l;
        }
    }

    /// <summary>Aspetta la fine della sequenza (il 73 di cortesia) prima di dimenticare la stazione chiamata.</summary>
    private void ClearDxLater() { for (int i = 0; i < 400 && _tx.Armed; i++) Thread.Sleep(100); _tx.ClearDx(); }

    // ================= spot =================
    private static readonly HttpClient SpotHttp = new() { Timeout = TimeSpan.FromSeconds(10) };
    private async Task<object> SendSpot(JsonNode? a)
    {
        var dx = S(a, "call").Trim().ToUpperInvariant(); double khz = Geo.ParseDouble(S(a, "khz")); var info = S(a, "info").Trim(); if (info.Length > 30) info = info[..30];
        var my = Cfg("callsign").Trim().ToUpperInvariant();
        if (my.Length == 0) throw new Exception("Imposta prima il tuo nominativo");
        if (dx.Length < 3 || !dx.All(c => char.IsAsciiLetterOrDigit(c) || c == '/') || Geo.BandFromMHz(khz / 1000).Length == 0) throw new Exception("Nominativo o frequenza non validi");
        var fr = khz.ToString("0.0", CultureInfo.InvariantCulture);
        if (Cfg("spot.via") == "cluster") { await _cluster.Send($"DX {fr} {dx} {info}"); Log($"Spot di {dx} inviato al cluster"); return new { message = $"Spot di {dx} inviato al DX cluster" }; }
        if (Cfg("spot.via") != "dxsummit") throw new Exception("Scegli prima dove inviare gli spot: Impostazioni → Servizi online");
        using var r = await SpotHttp.GetAsync($"{SpotUrl}?callSign={Uri.EscapeDataString(my)}&dxCallSign={Uri.EscapeDataString(dx)}&frequency={fr}&info={Uri.EscapeDataString(info)}");
        if (!r.IsSuccessStatusCode) throw new Exception($"DXSummit ha risposto {(int)r.StatusCode}: spot non inviato");
        Log($"Spot di {dx} inviato a DXSummit"); return new { message = $"Spot di {dx} inviato a DXSummit" };
    }
}
