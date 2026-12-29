using System.Text.Json.Nodes;
using DxStation.Core.Digital;

namespace DxStation.Core;

/// <summary>Un passaggio nella finestra di lettura: di una stazione ricevuta (A, B…) oppure trasmesso da noi.</summary>
public sealed class CwLine
{
    public int Id { get; init; }
    public bool Tx { get; init; }
    public string Station { get; init; } = "";
    public DateTime Time { get; init; }
    public double Mhz { get; init; }
    public string Text { get; set; } = "";
    public int Tone { get; set; }
    public int Wpm { get; set; }
}

public sealed partial class Backend
{
    // ================= pagina CW =================
    private readonly CwDecoder _cwDec = new(); private readonly CwKeyer _cwKey = new(); private readonly List<CwLine> _cwLines = []; private int _cwId; private volatile bool _cwOn;
    private readonly Queue<float[]> _cwAudio = new(); private bool _cwBusy; private Task _cwOut = Task.CompletedTask; private readonly object _cwOutLock = new();

    /// <summary>Apre la porta COM del tasto; le prove ne indicano una finta.</summary>
    public Func<string, ICwPort> CwPort { get; set; } = p => new SerialCwPort(p);

    private void StartCw()
    {
        ApplyCw();
        _listen.Audio += CwAudio;
        _cwDec.Text += t =>
        {
            CwLine l;
            lock (_cwLines)
            {
                l = _cwLines.Count > 0 ? _cwLines[^1] : null!;
                if (t.New || l == null || l.Tx) { l = new CwLine { Id = ++_cwId, Station = t.Station.ToString(), Time = DateTime.UtcNow, Mhz = _rig.Connected ? _rig.FreqMHz : 0 }; AddCw(l); }
                l.Text += t.Text; l.Tone = (int)Math.Round(_cwDec.ToneHz); l.Wpm = (int)Math.Round(_cwDec.Wpm);
            }
            EmitCw(l);
        };
        _cwDec.Updated += () => EmitCw(null, _cwDec.Keying);
        _cwKey.Open = OpenCw;
        _cwKey.Forbid = () => !_rig.Connected ? "La radio non è collegata" : _rig.Mode is "CW" or "CWR" ? null : "La radio non è in CW: cambia modo prima di trasmettere";
        _cwKey.Started += () =>
        {
            lock (_cwDec) { lock (_cwAudio) _cwAudio.Clear(); _cwDec.Commit(); }
            _rig.Yaesu?.NoteTx(true); EmitCw(null);
        };
        _cwKey.Sent += c =>
        {
            CwLine l; lock (_cwLines) { l = _cwLines.Count > 0 && _cwLines[^1].Tx && _cwTxLine ? _cwLines[^1] : AddCw(new CwLine { Id = ++_cwId, Tx = true, Time = DateTime.UtcNow, Wpm = _cwKey.Wpm, Mhz = _rig.FreqMHz }); _cwTxLine = true; l.Text += CwCode.Show(c); }
            EmitCw(l);
        };
        _cwKey.Ended += why =>
        {
            _cwTxLine = false; _rig.Yaesu?.NoteTx(false); if (why.Length > 0) { Log("CW: " + why); Emit("toast", new { kind = "error", text = why }); }
            EmitCw(null);
        };
    }
    private volatile bool _cwTxLine;
    private CwLine AddCw(CwLine l) { _cwLines.Add(l); if (_cwLines.Count > 400) _cwLines.RemoveRange(0, 100); return l; }

    private void ApplyCw()
    {
        lock (_cwDec) { double lo = Math.Clamp(CfgInt("cw.fmin", 300), 150, 2500); _cwDec.MinHz = lo; _cwDec.MaxHz = Math.Clamp(CfgInt("cw.fmax", 1100), lo + 100, 3000); _cwDec.UseNet = _settings["cw"]?["engine"]?.ToString() != "classic"; }
        _cwKey.Wpm = CfgInt("cw.wpm", 25); _cwKey.LeadMs = Math.Clamp(CfgInt("cw.lead", 50), 0, 500);
    }

    // l'audio arriva ogni pochi centesimi di secondo: si decodifica su un altro filo per non fermare la scheda audio
    private void CwAudio(float[] x)
    {
        if (!_cwOn || _cwKey.Active) return;
        lock (_cwAudio) { if (_cwAudio.Count > 400) _cwAudio.Clear(); _cwAudio.Enqueue(x); if (_cwBusy) return; _cwBusy = true; }
        Task.Run(() =>
        {
            while (true)
            {
                float[] b; lock (_cwAudio) { if (_cwAudio.Count == 0) { _cwBusy = false; return; } b = _cwAudio.Dequeue(); }
                try { lock (_cwDec) _cwDec.Push(b); } catch (Exception ex) { Log("Decodifica CW: " + ex.Message); }
            }
        });
    }

    private object CwLight(string? key = null) => new
    {
        on = _cwOn && _listen.Running, tone = Math.Round(_cwDec.ToneHz), hold = _cwDec.FixedHz > 0, wpm = Math.Round(_cwDec.Wpm), snr = double.IsNaN(_cwDec.Snr) ? (double?)null : Math.Round(_cwDec.Snr), signal = _cwDec.Signal,
        tail = _cwKey.Active ? "" : _cwDec.Tail, open = _cwDec.Open, tx = _cwKey.Active, rest = string.Concat(_cwKey.Rest.Select(CwCode.Show)), txWpm = _cwKey.Wpm, ready = Cfg("cw.port").Length > 0, key,
    };

    /// <summary>Invia lo stato e, se c'è, il passaggio cambiato; in ordine e senza far aspettare chi sta manipolando.</summary>
    private void EmitCw(CwLine? l, string? key = null)
    {
        object light = CwLight(key); object? line; lock (_cwLines) line = l == null ? null : View(l);
        lock (_cwOutLock) _cwOut = _cwOut.ContinueWith(_ => Emit("cw", new { light, line }), TaskScheduler.Default);
    }
    private static object View(CwLine l) => new { id = l.Id, tx = l.Tx, station = l.Station, time = l.Time.ToString("HHmmss"), mhz = l.Mhz, text = l.Text, tone = l.Tone, wpm = l.Wpm };

    private object CwStatus() { List<object> v; lock (_cwLines) v = _cwLines.Select(View).ToList(); return new { light = CwLight(), lines = v, settings = _settings["cw"] }; }

    private CwLines OpenCw()
    {
        string port = Cfg("cw.port"), ptt = Cfg("cw.ptt"); bool key = Cfg("cw.key") == "dtr";
        if (port.Length == 0) throw new Exception("Configura prima il tasto CW: porta COM e linea");
        if (ptt is "rts" or "dtr" && ptt == "dtr" == key) throw new Exception("Tasto e PTT non possono usare la stessa linea");
        var p = _rig.SerialPort.Length > 0 && _rig.SerialPort.Equals(port, StringComparison.OrdinalIgnoreCase) ? new SharedCwPort(_rig) : CwPort(port);
        return new CwLines(on => p.Line(key, on), on => { if (ptt == "cat") _rig.SetPtt(on).GetAwaiter().GetResult(); else if (ptt is "rts" or "dtr") p.Line(ptt == "dtr", on); }, p.Dispose);
    }

    private void CwSend(string text)
    {
        lock (_moxLock) // mai due trasmissioni insieme
        {
            if (!_cwKey.Active)
            {
                if (_tx.Armed || _tx.Transmitting || _mox || _rtTx || _ssTx) throw new Exception("Ferma prima la trasmissione");
                if (_rig.Connected && !Geo.InBand(_rig.Yaesu?.TxMHz() ?? _rig.FreqMHz, 0, Region)) throw new Exception("La frequenza è fuori dalle bande radioamatoriali: trasmissione bloccata");
            }
            _cwKey.Send(text);
        }
        Log("CW: " + CwKeyer.Clean(text)); EmitCw(null);
    }

    private async Task<object?> HandleCw(string cmd, JsonNode? a)
    {
        switch (cmd)
        {
            case "cw.status": return CwStatus();
            case "cw.on": _cwOn = true; return CwStatus();
            case "cw.send": await Task.Run(() => CwSend(S(a, "text"))); return CwLight();
            case "cw.stop": await Task.Run(() => _cwKey.Stop()); return CwLight();
            case "cw.tone": lock (_cwDec) { double hz = Geo.ParseDouble(S(a, "hz")); _cwDec.FixedHz = hz > 0 ? Math.Clamp(hz, 150, 3000) : 0; } EmitCw(null); return CwLight();
            case "cw.clear": lock (_cwDec) { lock (_cwLines) _cwLines.Clear(); _cwDec.Reset(); _cwDec.ForgetStations(); lock (_cwLines) _cwLines.Clear(); } return CwStatus();
            case "cw.options": return new { ports = ComPorts(), rigPort = _rig.SerialPort, rig = _rig.Connected };
            case "cw.set":
            {
                var cw = _settings["cw"]!.AsObject(); var o = a as JsonObject;
                foreach (var k in new[] { "port", "key", "ptt", "lead" }) if (o?[k] is JsonValue v && cw[k]?.ToString() != v.ToString()) { await Task.Run(() => _cwKey.Stop()); break; }
                foreach (var k in cw.Select(p => p.Key).ToList()) if (o?[k] is { } v) cw[k] = v.DeepClone();
                cw["wpm"] = Math.Clamp(CfgInt("cw.wpm", 25), 5, 60); _db.SetSetting("settings", _settings.ToJsonString()); ApplyCw(); return CwStatus();
            }
            default: throw new Exception("Comando sconosciuto: " + cmd);
        }
    }
}
