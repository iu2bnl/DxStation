using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using DxStation.Core.Digital;

namespace DxStation.Core;

/// <summary>Una riga della finestra RTTY: testo ricevuto oppure trasmesso da noi.</summary>
public sealed class RttyLine
{
    public int Id { get; init; }
    public bool Tx { get; init; }
    public DateTime Time { get; init; }
    public DateTime Last { get; set; }
    public double Mhz { get; init; }
    public string Text { get; set; } = "";
}

public sealed partial class Backend
{
    // ================= scheda RTTY =================
    private readonly RttyDecoder _rtDec = new(); private readonly List<RttyLine> _rtLines = []; private int _rtId; private volatile bool _rtOn, _rtTx;
    private readonly Queue<float[]> _rtAudio = new(); private bool _rtBusy; private CancellationTokenSource? _rtCts; private string _rtRest = "";
    private Task _rtOut = Task.CompletedTask; private readonly object _rtOutLock = new();

    private void StartRtty()
    {
        ApplyRtty(); double c0 = Geo.ParseDouble(Cfg("rtty.center")); if (c0 >= 300) _rtDec.CenterHz = c0;
        _listen.Audio += RttyAudio;
        _rtDec.Text += s =>
        {
            RttyLine l;
            lock (_rtLines)
            {
                var now = DateTime.UtcNow; l = _rtLines.Count > 0 ? _rtLines[^1] : null!;
                if (l == null || l.Tx || l.Text.EndsWith('\n') || (now - l.Last).TotalSeconds > 20) { l = new RttyLine { Id = ++_rtId, Time = now, Mhz = _rig.Connected ? _rig.FreqMHz : 0 }; AddRtty(l); }
                if (!(s == "\n" && l.Text.Length == 0)) l.Text += s; l.Last = now;
            }
            EmitRtty(l);
        };
    }
    private RttyLine AddRtty(RttyLine l) { _rtLines.Add(l); if (_rtLines.Count > 500) _rtLines.RemoveRange(0, 100); return l; }

    /// <summary>In LSB il mark è sotto lo space nell'audio, in USB e DATA-U sopra. Nei modi RTTY della radio (RTTY-L e RTTY-U) l'audio è lo stesso:
    /// mark alla frequenza del menu (2125 Hz) e space sopra; RTTY-U inverte solo il segnale in aria (provato con la FT-710). "Inverti" scambia i due.</summary>
    private bool RttyMarkHigh => !(_rig.Connected && _rig.Mode.ToUpperInvariant() is "LSB" or "PKTLSB" or "RTTY" or "RTTYR") ^ CfgBool("rtty.reverse");

    /// <summary>Radio nei suoi modi RTTY (RTTY-L = "RTTY", RTTY-U = "RTTYR"): la radio filtra e trasmette in FSK da sola.</summary>
    private bool RttyFsk => _rig.Connected && _rig.Mode.ToUpperInvariant() is "RTTY" or "RTTYR";
    /// <summary>Porta COM della manipolazione FSK: quella scelta per l'RTTY, altrimenti quella del tasto CW.</summary>
    private string FskPort => Cfg("rtty.fskPort").Trim() is { Length: > 0 } p ? p : Cfg("cw.port").Trim();
    private string _rtMode = "";
    /// <summary>Velocità e shift scelti: 45,45 baud e 170 Hz per i radioamatori, 50 baud e 450 Hz per il DWD.</summary>
    private double RttyBaud => Geo.ParseDouble(Cfg("rtty.baud")) is var b && b >= 20 && b <= 300 ? b : RttyModem.Baud;
    private double RttyShift => Geo.ParseDouble(Cfg("rtty.shift")) is var s && s >= 50 && s <= 1200 ? s : RttyModem.Shift;

    /// <summary>Nei modi RTTY della radio i toni stanno fissi: mark alla frequenza del menu della radio (2125 Hz) e space sopra, in RTTY-L come in RTTY-U.</summary>
    private void RttyFollowMode()
    {
        string m = _rig.Connected ? _rig.Mode.ToUpperInvariant() : ""; if (m == _rtMode) return; _rtMode = m;
        ApplyRtty(); if (m is not ("RTTY" or "RTTYR")) { EmitRtty(null); return; }
        double mark = Math.Clamp(Geo.ParseDouble(Cfg("rtty.markHz")) is var k && k >= 300 ? k : 2125, 300, 3000), c = mark + RttyShift / 2;
        lock (_rtDec) _rtDec.CenterHz = c;
        _settings["rtty"]!["center"] = c; SaveSettings(); EmitRtty(null);
    }

    private void ApplyRtty()
    {
        lock (_rtDec)
        {
            if (_rtDec.Baud != RttyBaud) _rtDec.Baud = RttyBaud; if (_rtDec.Shift != RttyShift) _rtDec.Shift = RttyShift;
            _rtDec.MarkHigh = RttyMarkHigh; _rtDec.Afc = CfgBool("rtty.afc"); _rtDec.Usos = CfgBool("rtty.usos");
            _rtDec.SquelchDb = Math.Clamp(CfgInt("rtty.squelch", 3), 0, 30);
        }
    }

    private void RttyAudio(float[] x)
    {
        if (!_rtOn || _rtTx) return;
        lock (_rtAudio) { if (_rtAudio.Count > 400) _rtAudio.Clear(); _rtAudio.Enqueue(x); if (_rtBusy) return; _rtBusy = true; }
        Task.Run(() =>
        {
            bool tell = false;
            while (true)
            {
                float[] b; lock (_rtAudio) { if (_rtAudio.Count == 0) { _rtBusy = false; break; } b = _rtAudio.Dequeue(); }
                RttyFollowMode();
                try { lock (_rtDec) { bool hi = RttyMarkHigh; if (hi != _rtDec.MarkHigh) _rtDec.MarkHigh = hi; double c = _rtDec.CenterHz; _rtDec.Push(b); tell |= Math.Abs(c - _rtDec.CenterHz) > 0.5; } }
                catch (Exception ex) { Log("Decodifica RTTY: " + ex.Message); }
            }
            if (tell || DateTime.UtcNow >= _rtLightAt) { _rtLightAt = DateTime.UtcNow.AddSeconds(0.5); EmitRtty(null); }
        });
    }
    private DateTime _rtLightAt;

    private object RttyLight() => new
    {
        on = _rtOn && _listen.Running, center = Math.Round(_rtDec.CenterHz, 1), mark = Math.Round(_rtDec.MarkHz), space = Math.Round(_rtDec.SpaceHz), snr = Math.Round(_rtDec.Snr), open = _rtDec.Open,
        tx = _rtTx, rest = _rtRest, ready = RttyFsk ? FskPort.Length > 0 : TxReady, fsk = RttyFsk, fskPort = FskPort, markHigh = _rtDec.MarkHigh,
    };

    private void EmitRtty(RttyLine? l)
    {
        object light = RttyLight(); object? line; lock (_rtLines) line = l == null ? null : View(l);
        lock (_rtOutLock) _rtOut = _rtOut.ContinueWith(_ => Emit("rtty", new { light, line }), TaskScheduler.Default);
    }
    private static object View(RttyLine l) => new { id = l.Id, tx = l.Tx, time = l.Time.ToString("HHmmss"), mhz = l.Mhz, text = l.Text };
    private object RttyStatus() { List<object> v; lock (_rtLines) v = _rtLines.Select(View).ToList(); return new { light = RttyLight(), lines = v, settings = _settings["rtty"] }; }

    private string? RttyForbidden()
    {
        if (_mox) return "Stai già trasmettendo dalla pagina Radio";
        if (_cwKey.Active) return "Stai già trasmettendo in CW";
        if (_ssTx) return "Stai già trasmettendo dalla scheda SSTV";
        if (_tx.Armed || _tx.Transmitting) return "Ferma prima la trasmissione FT8-FT4-FT2";
        if (Cfg("callsign").Trim().Length == 0) return "Imposta prima il tuo nominativo nelle Impostazioni";
        if (RttyFsk)
        {
            if (FskPort.Length == 0) return "Per trasmettere in RTTY-L o RTTY-U scegli la porta COM della manipolazione FSK (☰ della scheda RTTY)";
            if (!Geo.InBand(_rig.Yaesu?.TxMHz() ?? _rig.FreqMHz, 1e-3, Region)) return "La frequenza è fuori dalle bande radioamatoriali: trasmissione bloccata";
            return null;
        }
        if (!TxReady) return "Configura prima la trasmissione nella scheda FT8-FT4-FT2: uscita audio e PTT";
        if (_rig.Connected)
        {
            if (_rig.Mode.ToUpperInvariant() is not ("USB" or "LSB" or "PKTUSB" or "PKTLSB")) return $"La radio è in {_rig.Mode}: per l'RTTY mettila in RTTY-L o RTTY-U (FSK) oppure in DATA-U (scheda audio)";
            double audio = _rtDec.CenterHz, mhz = _rig.Yaesu?.TxMHz() ?? _rig.FreqMHz; bool lsb = _rig.Mode.ToUpperInvariant() is "LSB" or "PKTLSB";
            if (!Geo.InBand(mhz + (lsb ? -audio : audio) / 1e6, 200e-6, Region)) return "La frequenza è fuori dalle bande radioamatoriali: trasmissione bloccata";
        }
        return null;
    }

    private void RttySend(string text)
    {
        text = text.Trim('\r', '\n', ' '); if (text.Length == 0) return;
        lock (_moxLock)
        {
            if (_rtTx) { _rtRest += " " + text; EmitRtty(null); return; } // in coda dopo quello che sta partendo
            if (RttyForbidden() is { } no) throw new Exception(no);
            _rtTx = true; _rtRest = "";
        }
        var cts = new CancellationTokenSource(); _rtCts = cts; bool fsk = RttyFsk; Log("RTTY" + (fsk ? " FSK: " : ": ") + Baudot.Clean(text).Replace('\n', ' '));
        if (fsk) new Thread(() => RttyRunFsk(text, cts.Token)) { IsBackground = true, Priority = ThreadPriority.Highest, Name = "RTTY FSK" }.Start();
        else _ = Task.Run(() => RttyRun(text, cts.Token));
    }

    private void RttyRun(string text, CancellationToken stop)
    {
        IPtt? ptt = null; IAudioSink? sink = null; string why = "";
        try
        {
            while (true)
            {
                sink ??= AudioSink(Cfg("tx.device")); ptt ??= OpenPtt();
                double center; bool hi; lock (_rtDec) { center = _rtDec.CenterHz; hi = RttyMarkHigh; }
                var (audio, marks) = RttyModem.Audio("\r\n" + text + "\r\n", center, hi, sink.Rate, baud: RttyBaud, shift: RttyShift);
                _rig.NoteTx(true); ptt.Set(true);
                if (stop.WaitHandle.WaitOne(TimeSpan.FromMilliseconds(Math.Clamp(CfgInt("tx.delay", 200), 0, 1000)))) break;
                double at = TxEngine.Now() + 0.05; float g = _tx.Gain; sink.Play(audio, at, () => g);
                var l = new RttyLine { Id = ++_rtId, Tx = true, Time = DateTime.UtcNow, Last = DateTime.UtcNow, Mhz = _rig.Connected ? _rig.FreqMHz : 0 };
                lock (_rtLines) AddRtty(l); EmitRtty(l);
                foreach (var (t, s) in marks)
                {
                    double wait = at + t - TxEngine.Now(); if (wait > 0 && stop.WaitHandle.WaitOne(TimeSpan.FromSeconds(wait))) break;
                    if (s == "\n" && l.Text.Length == 0) continue;
                    lock (_rtLines) { l.Text += s; l.Last = DateTime.UtcNow; } EmitRtty(l);
                }
                double end = at + audio.Length / (double)sink.Rate + 0.05 - TxEngine.Now();
                if (stop.IsCancellationRequested || end > 0 && stop.WaitHandle.WaitOne(TimeSpan.FromSeconds(end))) break;
                lock (_moxLock) { text = _rtRest.Trim(); _rtRest = ""; if (text.Length == 0) break; }
                ptt.Set(false); _rig.NoteTx(false); EmitRtty(null);
            }
        }
        catch (Exception ex) { why = ex.Message; }
        finally
        {
            try { sink?.Dispose(); } catch { }
            try { ptt?.Set(false); } catch (Exception ex) { why = why.Length > 0 ? why : "Il PTT non si rilascia: " + ex.Message; }
            try { ptt?.Dispose(); } catch { }
            _rig.NoteTx(false); lock (_moxLock) { _rtTx = false; _rtRest = ""; }
            lock (_rtDec) _rtDec.Reset();
            if (why.Length > 0) { Log("RTTY: " + why); Emit("toast", new { kind = "error", text = why }); }
            EmitRtty(null);
        }
    }

    [DllImport("winmm.dll")] private static extern int timeBeginPeriod(int ms);
    [DllImport("winmm.dll")] private static extern int timeEndPeriod(int ms);

    /// <summary>
    /// RTTY-L/RTTY-U: la radio genera mark e space, il programma muove una linea della porta COM (RTS o DTR, come nel menu
    /// «RTTY SHIFT PORT» della radio) a 45,45 baud. Linea spenta = mark, accesa = space; «Inverti FSK» le scambia. PTT dal CAT.
    /// </summary>
    private void RttyRunFsk(string text, CancellationToken stop)
    {
        string why = ""; ICwPort? port = null; bool ptt = false, win = OperatingSystem.IsWindows(), dtr = Cfg("rtty.fskLine") == "dtr", inv = CfgBool("rtty.fskInvert");
        if (win) timeBeginPeriod(1);
        var sw = Stopwatch.StartNew(); double at = 0;
        bool Until(double ms)
        {
            at += ms; double left; if (sw.Elapsed.TotalMilliseconds - at > 40) at = sw.Elapsed.TotalMilliseconds;
            while ((left = at - sw.Elapsed.TotalMilliseconds) > 0) { if (stop.IsCancellationRequested) return false; if (left > 2.5) Thread.Sleep(1); else Thread.SpinWait(200); }
            return !stop.IsCancellationRequested;
        }
        try
        {
            string name = FskPort;
            port = _rig.SerialPort.Length > 0 && _rig.SerialPort.Equals(name, StringComparison.OrdinalIgnoreCase) ? new SharedCwPort(_rig) : CwPort(name);
            void Mark(bool mark) => port!.Line(dtr, mark == inv);
            Mark(true);
            _rig.NoteTx(true); _rig.SetPtt(true).GetAwaiter().GetResult(); ptt = true;
            at = sw.Elapsed.TotalMilliseconds; bool go = Until(Math.Clamp(CfgInt("tx.delay", 200), 0, 1000) + 150);
            double Bit = 1000 / RttyBaud;
            while (go)
            {
                var l = new RttyLine { Id = ++_rtId, Tx = true, Time = DateTime.UtcNow, Last = DateTime.UtcNow, Mhz = _rig.FreqMHz };
                lock (_rtLines) AddRtty(l); EmitRtty(l);
                var codes = new List<(int Code, string Show)> { (Baudot.Ltrs, ""), (Baudot.Ltrs, "") };
                codes.AddRange(Baudot.Encode("\r\n" + text + "\r\n", CfgBool("rtty.usos")));
                foreach (var (code, show) in codes)
                {
                    if (!RttyFsk) { why = "La radio ha lasciato il modo RTTY: trasmissione fermata"; go = false; break; }
                    Mark(false); if (!(go = Until(Bit))) break;
                    for (int b = 0; b < 5 && go; b++) { Mark((code >> b & 1) == 1); go = Until(Bit); }
                    Mark(true); if (!go || !(go = Until(1.5 * Bit))) break;
                    if (show.Length > 0 && !(show == "\n" && l.Text.Length == 0)) { lock (_rtLines) { l.Text += show; l.Last = DateTime.UtcNow; } EmitRtty(l); }
                }
                if (!go) break;
                lock (_moxLock) { text = _rtRest.Trim(); _rtRest = ""; if (text.Length == 0) break; }
            }
            if (go) Until(100);
        }
        catch (Exception ex) { why = ex.Message; }
        finally
        {
            try { port?.Line(dtr, inv); } catch { }
            if (ptt) for (int i = 0; ; i++) try { _rig.SetPtt(false).GetAwaiter().GetResult(); break; } catch (Exception ex) { if (i < 4) { Thread.Sleep(150); continue; } why = "ATTENZIONE: la radio non conferma la fine della trasmissione. Fermala dal suo pannello. " + ex.Message; break; }
            try { port?.Dispose(); } catch { }
            if (win) timeEndPeriod(1);
            _rig.NoteTx(false); lock (_moxLock) { _rtTx = false; _rtRest = ""; }
            lock (_rtDec) _rtDec.Reset();
            if (why.Length > 0) { Log("RTTY: " + why); Emit("toast", new { kind = "error", text = why }); }
            EmitRtty(null);
        }
    }

    private void RttyStop() { _rtCts?.Cancel(); lock (_moxLock) _rtRest = ""; }

    private async Task<object?> HandleRtty(string cmd, JsonNode? a)
    {
        switch (cmd)
        {
            case "rtty.status": RttyFollowMode(); return RttyStatus();
            case "rtty.on": _rtOn = true; ApplyRtty(); RttyFollowMode(); return RttyStatus();
            case "rtty.off": _rtOn = false; return true;
            case "rtty.send": await Task.Run(() => RttySend(S(a, "text"))); return RttyLight();
            case "rtty.stop": RttyStop(); return RttyLight();
            case "rtty.tune":
            {
                double hz = Geo.ParseDouble(S(a, "hz")); if (hz < 300 || hz > 3200) throw new Exception("Scegli un punto tra 300 e 3200 Hz");
                lock (_rtDec) hz = S(a, "exact") == "true" ? _rtDec.CenterHz = hz : _rtDec.Tune(hz);
                _settings["rtty"]!["center"] = Math.Round(hz, 1); SaveSettings(); EmitRtty(null); return RttyLight();
            }
            case "rtty.clear": lock (_rtLines) _rtLines.Clear(); return RttyStatus();
            case "rtty.set":
            {
                var rt = _settings["rtty"]!.AsObject(); var o = a as JsonObject;
                double sh = RttyShift; foreach (var k in rt.Select(p => p.Key).ToList()) if (o?[k] is { } v) rt[k] = v.DeepClone();
                SaveSettings(); if (sh != RttyShift) _rtMode = ""; ApplyRtty(); RttyFollowMode(); return RttyStatus();
            }
            default: throw new Exception("Comando sconosciuto: " + cmd);
        }
    }
}
