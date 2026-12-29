using System.Globalization;
using System.Text.Json.Nodes;

namespace DxStation.Core;

/// <summary>
/// Un comando della radio. I numeri di cifre non si danno per scontati: si ricavano da come risponde la radio.
/// Fonti: manuale CAT della FTDX10 (stessa generazione) e Hamlib per la FT-710. Quello che la radio rifiuta risulta «non disponibile».
/// </summary>
/// <param name="Digits">Cifre del valore in fondo alla risposta; 0 = tutte.</param>
public sealed record RigControl(string Id, string Read, double Min, double Max, int Digits = 0, double Scale = 1, double Offset = 0, RigValue Kind = RigValue.Number, int At = 0);
public enum RigValue { Number, Signed, Decimal, Digit, Agc, Processor, Meter }
public sealed record RigMemory(int No, double MHz, string Mode, string Tag);

public sealed partial class YaesuCat
{
    public static readonly RigControl[] Controls =
    [
        new("preamp", "PA0", 0, 2), new("att", "RA0", 0, 3), new("agc", "GT0", 0, 4, Kind: RigValue.Agc), new("af", "AG0", 0, 255), new("rf", "RG0", 0, 255), new("sql", "SQ0", 0, 100),
        new("nb", "NB0", 0, 1), new("nbLevel", "NL0", 0, 10), new("nr", "NR0", 0, 1), new("nrLevel", "RL0", 1, 15), new("dnf", "BC0", 0, 1), new("notch", "BP00", 0, 1), new("notchHz", "BP01", 10, 3200, Scale: 10),
        new("width", "SH0", 1, 23, 2), new("shift", "IS0", -1200, 1200, 5, Kind: RigValue.Signed), new("narrow", "NA0", 0, 1), new("contour", "CO00", 0, 1), new("contourHz", "CO01", 10, 3200), new("apf", "CO02", 0, 1), new("apfHz", "CO03", -250, 250, Scale: 10, Offset: -250),
        new("rit", "CF000", 0, 1, Kind: RigValue.Digit), new("xit", "CF000", 0, 1, Kind: RigValue.Digit, At: 1), new("clar", "CF001", -9990, 9990, 5, Kind: RigValue.Signed),
        new("power", "PC", 5, 100), new("mic", "MG", 0, 100), new("proc", "PR0", 0, 1, Kind: RigValue.Processor), new("procLevel", "PL", 1, 100), new("vox", "VX", 0, 1), new("voxGain", "VG", 0, 100), new("moni", "ML0", 0, 1), new("moniLevel", "ML1", 0, 100),
        new("tuner", "AC", 0, 1, 1), new("keyer", "KR", 0, 1), new("speed", "KS", 4, 60), new("pitch", "KP", 300, 1050, Scale: 10, Offset: 300), new("breakIn", "BI", 0, 1), new("lock", "LK", 0, 1),
        new("scSpeed", "SS00", 0, 4, Kind: RigValue.Digit), new("scPeak", "SS01", 0, 4, Kind: RigValue.Digit), new("scMarker", "SS02", 0, 1, Kind: RigValue.Digit), new("scColor", "SS03", 0, 10, Kind: RigValue.Digit), new("scLevel", "SS04", -30, 30, 5, Kind: RigValue.Decimal),
        new("scSpan", "SS05", 0, 9, Kind: RigValue.Digit), new("scMode", "SS06", 0, 11, Kind: RigValue.Digit), new("scHold", "SS08", 0, 1, Kind: RigValue.Digit), new("meter", "MS", 0, 5, Kind: RigValue.Meter),
    ];

    // misuratore sullo schermo della radio, nell'ordine PO, COMP, ALC, VDD, ID, SWR. Con due cifre (FTDX10) il codice è quello; con una (FT-710 secondo Hamlib) cambia
    private static readonly int[] MeterOne = [2, 0, 1, 5, 4, 3];
    private readonly Dictionary<string, double?> _values = new(); private readonly Dictionary<string, int> _rest = new();
    private readonly AutoResetEvent _wake = new(false); private DateTime _watch = DateTime.MinValue; private int _next; private bool? _procFromOne;
    public double FreqA { get; private set; }
    public double FreqB { get; private set; }
    public string ModeA { get; private set; } = "";
    public string ModeB { get; private set; } = "";
    public bool OnB => _vfo == '1';
    private bool Watched => DateTime.UtcNow < _watch;

    /// <summary>Valori letti finora. Chiamarla tiene viva la lettura: quando la pagina si chiude la radio non viene più interrogata su questi dati.</summary>
    public Dictionary<string, double?> Panel()
    {
        bool was = Watched; _watch = DateTime.UtcNow.AddSeconds(5); if (!was) _wake.Set();
        lock (_values) return new(_values);
    }

    private void ForgetPanel() { lock (_values) { _values.Clear(); _rest.Clear(); } _next = 0; _procFromOne = null; FreqA = FreqB = 0; ModeA = ModeB = ""; }

    private void PollPanel()
    {
        if (_tx || !Watched) return;
        try
        {
            lock (_io) { FreqA = Hz(Ask("FA")) / 1e6; FreqB = Hz(Ask("FB")) / 1e6; }
            lock (_io) ModeB = Modes.GetValueOrDefault(Ask("MD" + (OnB ? '0' : '1'))[3], "");
            if (OnB) { ModeA = ModeB; ModeB = Mode; } else ModeA = Mode;
        }
        catch (RefusedException) { }
        for (int i = 0; i < 8 && !_tx; i++)
        {
            var c = Controls[_next++ % Controls.Length];
            // ciò che la radio rifiuta, magari solo in questo modo, si richiede più di rado
            lock (_values) if (_rest.TryGetValue(c.Id, out var n) && n > 0) { _rest[c.Id] = n - 1; continue; }
            try { Keep(c, Parse(c, Ask(c.Read))); }
            catch (Exception ex) when (ex is RefusedException or TimeoutException or FormatException or ArgumentOutOfRangeException) { Keep(c, null); }
        }
    }

    private void Keep(RigControl c, double? v) { lock (_values) { _values[c.Id] = v; _rest[c.Id] = v == null ? 5 : 0; } }

    private double Parse(RigControl c, string r)
    {
        var p = r[c.Read.Length..^1];
        switch (c.Kind)
        {
            case RigValue.Digit: return p[c.At] is var d && char.IsDigit(d) ? d - '0' : char.IsAsciiHexDigitUpper(p[c.At]) ? p[c.At] - 'A' + 10 : throw new FormatException();
            case RigValue.Meter: { int m = p[0] - '0'; m = p.Length > 1 ? m : Array.IndexOf(MeterOne, m); return m is >= 0 and <= 5 ? m : throw new FormatException(); }
            case RigValue.Agc: return Math.Min(4, int.Parse(p[^1..])); // 4, 5 e 6 sono le tre velocità scelte da AUTO
            case RigValue.Processor:
                int v = int.Parse(p[^1..]); if (v == 0) _procFromOne = false; else if (v == 2) _procFromOne = true; // certi modelli usano 0/1, altri 1/2
                return _procFromOne == false ? v : v == 2 ? 1 : 0;
            case RigValue.Signed or RigValue.Decimal: return double.Parse(p[^c.Digits..], NumberStyles.Float, CultureInfo.InvariantCulture);
            default: return int.Parse(c.Digits > 0 ? p[^c.Digits..] : p) * c.Scale + c.Offset;
        }
    }

    public double Set(string id, double value)
    {
        var c = Controls.FirstOrDefault(x => x.Id == id) ?? throw new Exception("Comando sconosciuto: " + id);
        double v = Math.Clamp(value, c.Min, c.Max); v = c.Kind == RigValue.Decimal ? Math.Round(v * 2) / 2 : Math.Round((v - c.Offset) / c.Scale) * c.Scale + c.Offset;
        lock (_io)
        {
            string now; try { now = Ask(c.Read); } catch (RefusedException) { Keep(c, null); throw new Exception("la radio non accetta questo comando, almeno nel modo attuale"); }
            var p = now[c.Read.Length..^1]; string body;
            if (c.Kind == RigValue.Digit) { var a = p.ToCharArray(); a[c.At] = v < 10 ? (char)('0' + (int)v) : (char)('A' + (int)v - 10); body = new(a); }
            else if (c.Kind == RigValue.Signed) body = p[..^c.Digits] + ((int)v).ToString("+0000;-0000;+0000", CultureInfo.InvariantCulture);
            else if (c.Kind == RigValue.Decimal) body = p[..^c.Digits] + v.ToString("+00.0;-00.0;+00.0", CultureInfo.InvariantCulture);
            else if (c.Kind == RigValue.Meter) body = p.Length > 1 ? (int)v + p[1..] : MeterOne[(int)v].ToString();
            else if (c.Kind == RigValue.Processor)
            {
                Parse(c, now);
                if (_procFromOne == null && v == 1)
                    try { Do("PR02", "PR0", r => r[^2] == '2', "", 1); } catch { _procFromOne = false; }
                body = p[..^1] + (_procFromOne == false ? (int)v : (int)v + 1);
            }
            else
            {
                int n = c.Digits > 0 ? c.Digits : p.Length; body = p[..^n] + ((int)Math.Round((v - c.Offset) / c.Scale)).ToString("D" + n);
            }
            string r2;
            try { r2 = Do(c.Read + body, c.Read, r => Parse(c, r) == v, "accettato il valore", 2); }
            catch when (id == "power")
            {
                // la radio può avere nel suo menu un massimo più basso: si ferma lì senza protestare
                double w = Parse(c, Ask(c.Read)); Keep(c, w); Meters = Meters with { PowerSet = (int)w };
                if (w < v) throw new Exception($"la radio è rimasta a {w:0} W: nel suo menu può esserci un limite di potenza"); throw;
            }
            var got = Parse(c, r2); Keep(c, got);
            if (id == "power") Meters = Meters with { PowerSet = (int)got };
            return got;
        }
    }

    /// <summary>Comando senza lettura: se entro un attimo la radio non protesta, è stato accettato.</summary>
    private void Fire(string cmd)
    {
        lock (_io)
        {
            var p = _port ?? throw new Exception("La radio non è collegata"); p.Flush(); p.Write(cmd + ";");
            try { if (p.Read(150).EndsWith("?;")) throw new RefusedException(cmd); } catch (TimeoutException) { }
        }
    }

    public void SelectVfo(bool b) { lock (_io) { char c = b ? '1' : '0'; Do("VS" + c, "VS", r => r[2] == c, "cambiato VFO"); _vfo = c; _hasVs = true; } Refresh(); }
    public void SetVfoFreq(bool b, long hz) { lock (_io) { var v = b ? "FB" : "FA"; Do($"{v}{hz:000000000}", v, r => Hz(r) == hz, "accettato la frequenza"); if (b) FreqB = hz / 1e6; else FreqA = hz / 1e6; if (b == OnB) FreqMHz = hz / 1e6; } }
    public void VfoCopy(string cmd)
    {
        lock (_io)
        {
            char VfoNow() { try { return Ask("VS")[2]; } catch (Exception ex) when (ex is RefusedException or TimeoutException) { return '?'; } }
            long a = Hz(Ask("FA")), b = Hz(Ask("FB")); char v = VfoNow(); Fire(cmd); Thread.Sleep(60); long a2 = Hz(Ask("FA")), b2 = Hz(Ask("FB"));
            // la FT-710 non scambia le due frequenze: passa all'altro VFO. Per chi opera è lo stesso
            if (cmd == "SV" && a2 == a && b2 == b && VfoNow() is var v2 && v2 != v && v2 is '0' or '1') { _vfo = v2; Refresh(); return; }
            if (!(cmd switch { "AB" => b2 == a, "BA" => a2 == b, _ => a2 == b && b2 == a })) throw new Exception("la radio non ha eseguito il comando sui VFO");
        }
        Refresh();
    }
    public void SetSplitOn(bool on) { lock (_io) { Do(on ? "ST1" : "ST0", "ST", r => r[2] != '0' == on, on ? "attivato lo split" : "disattivato lo split"); Split = on; } Refresh(); }

    private static readonly string[] BandCodes = ["160m", "80m", "60m", "40m", "30m", "20m", "17m", "15m", "12m", "10m", "6m"];
    /// <summary>Come il tasto di banda della radio: riporta frequenza e modo usati l'ultima volta lì.</summary>
    public void SelectBand(string band)
    {
        int i = Array.IndexOf(BandCodes, band); if (i < 0) throw new Exception("Banda non prevista dalla radio");
        Fire($"BS{i:00}");
        for (int k = 0; k < 10; k++) { Thread.Sleep(60); if (Geo.BandFromMHz(Hz(Ask(Vfo)) / 1e6) == band) { Thread.Sleep(150); Refresh(); return; } }
        Refresh(); throw new Exception("la radio non ha cambiato banda");
    }

    /// <summary>Avvia l'accordatore interno: la radio trasmette per qualche secondo. La FT-710 usa un codice diverso dagli altri modelli.</summary>
    public void StartTuner()
    {
        bool ft710 = Model == "FT-710";
        try { Fire(ft710 ? "AC003" : "AC002"); } catch (RefusedException) { Fire(ft710 ? "AC002" : "AC003"); }
        if (!ft710) return;
        // provato su una FT-710 vera: AC002 è rifiutato, AC003 è accettato ma l'accordo può non partire. Chi preme il tasto deve saperlo
        for (int i = 0; i < 20; i++) { lock (_io) { if (Ask("TX")[2] != '0') return; } Thread.Sleep(80); }
        throw new Exception("La radio ha ricevuto il comando ma non ha avviato l'accordo: tieni premuto TUNE sulla radio");
    }

    /// <summary>Frequenza su cui trasmetterebbe adesso, riletta dalla radio: con lo split è quella dell'altro VFO.</summary>
    public double TxMHz() { lock (_io) { bool split = Ask("ST")[2] != '0'; return Hz(Ask(split ? OtherVfo : Vfo)) / 1e6; } }

    /// <summary>Rilegge subito frequenza, modo e VFO.</summary>
    private void Refresh()
    {
        lock (_io) { FreqMHz = Hz(Ask(Vfo)) / 1e6; Mode = Modes.GetValueOrDefault(Ask("MD" + _vfo)[3], ""); FreqA = Hz(Ask("FA")) / 1e6; FreqB = Hz(Ask("FB")) / 1e6; }
        _wake.Set(); Changed?.Invoke();
    }

    /// <summary>Le memorie della radio, da 1 a 99, con il nome se c'è. Solo lettura.</summary>
    public List<RigMemory> Memories()
    {
        foreach (var cmd in new[] { "MT", "MR" })
        {
            var l = new List<RigMemory>();
            for (int i = 1; i <= 99; i++)
            {
                if (_tx) throw new Exception("Lettura interrotta: la radio sta trasmettendo");
                string r;
                lock (_io)
                {
                    var p = _port ?? throw new Exception("La radio non è collegata"); p.Flush(); p.Write($"{cmd}{i:000};");
                    try { r = p.Read(300); } catch (TimeoutException) { continue; }
                }
                // MT + canale (3) + frequenza (9) + clarifier (5) + RX e TX clarifier + modo … nome dal carattere 28
                if (!r.StartsWith($"{cmd}{i:000}") || r.Length < 23 || !long.TryParse(r.AsSpan(5, 9), out var hz) || hz == 0) continue;
                l.Add(new(i, hz / 1e6, Modes.GetValueOrDefault(r[21], ""), r.Length > 29 ? r[28..^1].Trim() : ""));
            }
            if (l.Count > 0) return l;
        }
        return [];
    }
}

public sealed partial class RigClient
{
    public YaesuCat? Yaesu => _y;
    public bool IsOmni => _omni;
    private YaesuCat Y => _y ?? throw new Exception("Questo comando richiede il collegamento diretto Yaesu: Impostazioni → Radio");
    public Task Yaesu1(Action<YaesuCat> act) { var y = Y; return Task.Run(() => act(y)); }
}

public sealed partial class Backend
{
    // ================= pagina Radio =================
    private readonly object _moxLock = new(); private Timer? _moxTimer; private DateTime _moxSeen, _moxStart; private volatile bool _mox;

    private object PanelStatus()
    {
        var y = _rig.Yaesu; bool on = _rig.Connected; var v = on ? y?.Panel() : null;
        return new
        {
            full = y != null, omni = _rig.IsOmni, rig = RigStatus(), mox = _mox || _cwKey.Active || _rtTx || _ssTx, rx = _rx.Running, wanted = ModeOk ? "" : WantedMode, values = v ?? new(), ranges = YaesuCat.Controls.ToDictionary(c => c.Id, c => new[] { c.Min, c.Max, c.Kind == RigValue.Decimal ? 0.5 : c.Scale }),
            a = y?.FreqA ?? 0, b = y?.FreqB ?? 0, modeA = y?.ModeA ?? "", modeB = y?.ModeB ?? "", onB = y?.OnB ?? false,
        };
    }

    private void MoxOff()
    {
        lock (_moxLock)
        {
            if (!_mox) return;
            for (int i = 0; ; i++)
                try { _rig.SetPtt(false).GetAwaiter().GetResult(); break; }
                catch (Exception ex) { if (i < 4) { Thread.Sleep(150); continue; } Log("PTT della pagina Radio: " + ex.Message); Emit("toast", new { kind = "error", text = "ATTENZIONE: la radio non conferma la fine della trasmissione. Spegnila o ferma la trasmissione a mano." }); break; }
            _mox = false; _moxTimer?.Dispose(); _moxTimer = null;
        }
        Emit("rig.mox", new { on = false });
    }

    /// <summary>Trasmissione a pulsante premuto. La pagina deve confermare di continuo: se tace, o dopo tre minuti, la radio torna in ricezione.</summary>
    /// La conferma («keep») non può rimettere in trasmissione: se arriva dopo il rilascio non fa nulla.
    private void Mox(bool on)
    {
        if (!on) { MoxOff(); return; }
        lock (_moxLock)
        {
            _moxSeen = DateTime.UtcNow; if (_mox) return;
            if (_tx.Armed || _tx.Transmitting || _cwKey.Active || _rtTx || _ssTx) throw new Exception("Ferma prima la trasmissione");
            if (!_rig.Connected) throw new Exception("La radio non è collegata");
            if (!Geo.InBand(_rig.Yaesu?.TxMHz() ?? _rig.FreqMHz, 0, Region)) throw new Exception("La frequenza è fuori dalle bande radioamatoriali: trasmissione bloccata");
            _moxStart = DateTime.UtcNow; _mox = true;
            try { _rig.SetPtt(true).GetAwaiter().GetResult(); }
            catch { MoxOff(); throw; }
            _moxTimer = new Timer(_ => { var n = DateTime.UtcNow; if ((n - _moxSeen).TotalSeconds > 1.5 || (n - _moxStart).TotalMinutes > 3) MoxOff(); }, null, 200, 200);
        }
        Emit("rig.mox", new { on = true });
    }

    private async Task<object?> HandlePanel(string cmd, JsonNode? a)
    {
        if (cmd == "rig.panel") return PanelStatus();
        if (cmd == "rig.mox") { if (S(a, "keep") == "true") _moxSeen = DateTime.UtcNow; else await Task.Run(() => Mox(S(a, "on") == "true")); return _mox; }
        if (_tx.Transmitting || _mox || _cwKey.Active || _rtTx || _ssTx) throw new Exception("Ferma prima la trasmissione");
        if (cmd != "rig.memories" && _tx.Armed && cmd != "rig.set") _tx.StopNow(); // cambiare VFO, banda o modo a metà QSO lo farebbe proseguire sulla frequenza sbagliata
        switch (cmd)
        {
            case "rig.set": { double got = 0; await _rig.Yaesu1(y => got = y.Set(S(a, "id"), Geo.ParseDouble(S(a, "value")))); return got; }
            case "rig.mode": await _rig.SetMode(S(a, "mode")); break;
            case "rig.band": await _rig.Yaesu1(y => y.SelectBand(S(a, "band"))); break;
            case "rig.vfoFreq": await _rig.Yaesu1(y => y.SetVfoFreq(S(a, "vfo") == "B", (long)Math.Round(Geo.ParseDouble(S(a, "mhz")) * 1e6))); break;
            case "rig.vfo":
                var op = S(a, "op"); _splitOn = false;
                await _rig.Yaesu1(y => { switch (op) { case "A": y.SelectVfo(false); break; case "B": y.SelectVfo(true); break; case "AB": case "BA": case "SV": y.VfoCopy(op); break; case "split": y.SetSplitOn(true); break; case "simplex": y.SetSplitOn(false); break; default: throw new Exception("Comando sconosciuto: " + op); } });
                break;
            case "rig.tuner":
                if (!await Task.Run(() => Geo.InBand(_rig.Yaesu?.TxMHz() ?? _rig.FreqMHz, 0, Region))) throw new Exception("La frequenza è fuori dalle bande radioamatoriali: trasmissione bloccata");
                await _rig.Yaesu1(y => y.StartTuner()); break;
            case "rig.memories": { List<RigMemory> l = []; await _rig.Yaesu1(y => l = y.Memories()); return l; }
            case "rig.recall": { double f = Geo.ParseDouble(S(a, "mhz")); var m = S(a, "mode"); await _rig.Tune(f, _rig.IsOmni && m is not ("USB" or "PKTUSB") ? "" : m); break; }
            default: throw new Exception("Comando sconosciuto: " + cmd);
        }
        Emit("rig", RigStatus()); return PanelStatus();
    }
}
