using System.Text.RegularExpressions;

namespace DxStation.Core.Digital;

/// <summary>Passi di un QSO. Call..Final corrispondono ai messaggi Tx1..Tx5 di WSJT-X, Cq a Tx6.</summary>
public enum TxStep { None, Call, Report, RReport, Rr73, Final, Cq }

/// <summary>QSO concluso, pronto per il log.</summary>
public sealed record FtxQso(string Call, string Grid, string Sent, string Rcvd, DateTime Start, DateTime End);

/// <summary>
/// Decide che cosa trasmettere: risponde ai messaggi ricevuti seguendo la sequenza normale
/// (locatore, rapporto, R+rapporto, RR73, 73). Non conosce né audio né orologio.
/// </summary>
public sealed partial class Sequencer
{
    private readonly CallHashes _hashes;
    private bool _pending, _logged, _fresh;

    public Sequencer(CallHashes hashes) => _hashes = hashes;

    public string MyCall { get; private set; } = "";
    public string MyGrid { get; private set; } = "";
    public string CqDir { get; set; } = "";
    /// <summary>Durante il CQ risponde da solo alla prima stazione che chiama.</summary>
    public bool AutoAnswer { get; set; } = true;
    /// <summary>Risponde a un CQ direttamente con il rapporto, senza mandare prima il locatore.</summary>
    public bool SkipTx1 { get; set; }
    /// <summary>Conferma con RRR (e aspetta il 73) invece che con RR73.</summary>
    public bool UseRrr { get; set; }
    /// <summary>Modo Hound (DXpedition in Fox/Hound): all'RR73 del Fox il QSO è a log e non si manda il 73.</summary>
    public bool Hound { get; set; }
    /// <summary>Stazioni a cui non rispondere da soli durante il CQ.</summary>
    public Func<string, bool>? Ignore { get; set; }

    public TxStep Step { get; private set; }
    public string DxCall { get; private set; } = "";
    public string DxGrid { get; private set; } = "";
    public int Report { get; private set; }
    public string Rcvd { get; private set; } = "";
    public DateTime Start { get; private set; }

    /// <summary>Il QSO è valido per entrambi: va messo a log.</summary>
    public event Action<FtxQso>? Completed;
    /// <summary>La sequenza è finita o si è interrotta (con il motivo, se c'è da spiegarlo).</summary>
    public event Action<string>? Ended;

    public void SetStation(string call, string grid)
    {
        MyCall = call.Trim().ToUpperInvariant(); MyGrid = grid.Trim().Length >= 4 ? grid.Trim()[..4].ToUpperInvariant() : "";
        if (MyCall.Length > 0) _hashes.Add(MyCall);
    }

    // ================= lettura dei messaggi =================
    public enum Kind { Other, Empty, Grid, Report, RReport, Roger, Bye }
    public readonly record struct Part(string To, string From, Kind Kind, string Value);

    [GeneratedRegex(@"^(\S+) RR73; (\S+) (\S+) ([+-]\d\d)$")] private static partial Regex Fox();
    [GeneratedRegex(@"^[A-R]{2}\d\d$")] private static partial Regex Grid4();
    [GeneratedRegex(@"^R?[+-]\d\d$")] private static partial Regex Rpt();
    [GeneratedRegex(@"^(?:[A-Z]{1,4}|\d{3})$")] private static partial Regex Direction();

    private static bool IsCall(string s) => s.Length is >= 3 and <= 11 && s.Any(char.IsDigit) && s.Any(char.IsLetter) && s.All(c => char.IsAsciiLetterOrDigit(c) || c == '/') && !Grid4().IsMatch(s);

    public static List<Part> Parse(string text)
    {
        text = text.Replace("<", "").Replace(">", "").Trim();
        if (Fox().Match(text) is { Success: true } f)
            return [new(f.Groups[1].Value, f.Groups[3].Value, Kind.Roger, "RR73"), new(f.Groups[2].Value, f.Groups[3].Value, Kind.Report, f.Groups[4].Value)];
        var w = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (w.Length < 2) return [];
        int i = 1; bool cq = w[0] is "CQ" or "QRZ" or "DE";
        if (cq && w.Length > 2 && !IsCall(w[1]) && Direction().IsMatch(w[1])) i = 2;
        if (!IsCall(w[i]) || (!cq && !IsCall(w[0]) && w[0] != "...")) return [];
        var rest = w[(i + 1)..];
        if (rest.Length > 1) return [new(w[0], w[i], Kind.Other, string.Join(' ', rest))];
        var v = rest.Length == 0 ? "" : rest[0];
        var k = v switch
        {
            "" => Kind.Empty, "RRR" or "RR73" => Kind.Roger, "73" => Kind.Bye,
            _ when Rpt().IsMatch(v) => v[0] == 'R' ? Kind.RReport : Kind.Report,
            _ when Grid4().IsMatch(v) => Kind.Grid, _ => Kind.Other,
        };
        return [new(w[0], w[i], k, v)];
    }

    /// <summary>Parte principale di un nominativo: IK1ABC/P e PJ4/IK1ABC valgono come IK1ABC.</summary>
    public static string BaseCall(string c) => c.Split('/').Where(p => p.Length > 0).OrderByDescending(p => p.Length).FirstOrDefault() ?? "";
    private static bool Same(string a, string b) => a.Length > 0 && b.Length > 0 && (a == b || BaseCall(a) == BaseCall(b));

    // ================= comandi =================
    public void Cq() { Check(MessageFor(TxStep.Cq)); Reset(); Step = TxStep.Cq; _pending = true; }

    /// <summary>Chiama la stazione di un messaggio ricevuto, riprendendo dal punto giusto se il messaggio è per noi.</summary>
    public void Call(string message, string call, int snr, DateTime now)
    {
        call = call.Trim('<', '>'); var ps = Parse(message); var p = ps.FirstOrDefault(x => x.From == call && Same(x.To, MyCall)); if (p.From == null) p = ps.FirstOrDefault(x => x.From == call); /* messaggio doppio: prima la parte per me */
        if (Same(call, MyCall)) throw new Exception("È il tuo nominativo");
        var (oc, og, or, os, ost) = (DxCall, DxGrid, Report, Step, Start);
        Reset(); DxCall = call; DxGrid = p.Kind == Kind.Grid ? p.Value : ""; Report = Clamp(snr); Start = now; _hashes.Add(call);
        try { foreach (var s in new[] { TxStep.Call, TxStep.Report, TxStep.RReport, TxStep.Rr73, TxStep.Final }) Check(MessageFor(s)); }
        catch { (DxCall, DxGrid, Report, Step, Start) = (oc, og, or, os, ost); throw; }
        Step = SkipTx1 && IsStandard(MyCall) && IsStandard(DxCall) ? TxStep.Report : TxStep.Call; _pending = true;
        if (p.From != null && Same(p.To, MyCall)) Reply(p, now);
    }

    /// <summary>Prepara i messaggi per una stazione scritta a mano, senza trasmettere.</summary>
    public void Prepare(string call, string grid, int report)
    {
        call = call.Trim().ToUpperInvariant(); grid = grid.Trim().ToUpperInvariant();
        if (!IsCall(call)) throw new Exception("Nominativo non valido");
        if (Same(call, MyCall)) throw new Exception("È il tuo nominativo");
        if (grid.Length > 0 && !(grid.Length >= 4 && Grid4().IsMatch(grid[..4]))) throw new Exception("Locatore non valido");
        if (DxCall == call && !_logged) { DxGrid = grid; SetReport(report); return; } // stessa stazione: si correggono solo i dati
        if (Step is not (TxStep.None or TxStep.Cq)) throw new Exception("C'è un QSO in corso: ferma prima la trasmissione");
        var (oc, og, or) = (DxCall, DxGrid, Report);
        DxCall = call; DxGrid = grid; Report = Clamp(report);
        try { foreach (var s in new[] { TxStep.Call, TxStep.Report, TxStep.RReport, TxStep.Rr73, TxStep.Final }) Check(MessageFor(s)); }
        catch { (DxCall, DxGrid, Report) = (oc, og, or); throw; }
        Step = TxStep.None; Rcvd = ""; _pending = _logged = false; _fresh = true;
    }
    public void SetReport(int r) => Report = Clamp(r);

    /// <summary>Scelta a mano del prossimo messaggio.</summary>
    public void SetStep(TxStep s)
    {
        if (s == TxStep.Cq) { Cq(); return; }
        if (s == TxStep.None || DxCall.Length == 0) throw new Exception("Scegli prima una stazione");
        Check(MessageFor(s)); Step = s; _pending = true;
    }

    public void Reset() { Step = TxStep.None; DxCall = DxGrid = Rcvd = ""; _pending = _logged = _fresh = false; Report = 0; }

    // ================= sequenza =================
    /// <summary>Messaggio ricevuto. Restituisce vero se ha fatto avanzare il QSO.</summary>
    public bool OnDecode(string message, int snr, DateTime now)
    {
        if (Step == TxStep.None || MyCall.Length == 0) return false;
        foreach (var p in Parse(message))
        {
            if (Same(p.From, MyCall)) continue;
            bool mine = Same(p.To, MyCall);
            if (Step == TxStep.Cq)
            {
                if (!mine || !AutoAnswer || p.Kind is Kind.Other or Kind.Roger or Kind.Bye || Ignore?.Invoke(p.From) == true) continue;
                try { Call(message, p.From, snr, now); return true; } catch { Cq(); continue; } // nominativo che non si può comporre
            }
            if (!Same(p.From, DxCall)) continue;
            if (mine) { if (p.Kind != Kind.RReport && Step is (TxStep.Call or TxStep.Report)) Report = Clamp(snr); return Reply(p, now); }
            // se risponde a un altro (o altri lo chiamano) si continua a chiamare: si ferma solo l'operatore (o il limite di tempo senza risposta)
        }
        return false;
    }

    private bool Reply(Part p, DateTime now)
    {
        var before = (Step, _pending);
        switch (p.Kind)
        {
            case Kind.Grid or Kind.Empty when !_logged && Step is (TxStep.Call or TxStep.Report or TxStep.RReport):
                if (p.Kind == Kind.Grid) DxGrid = p.Value;
                Step = TxStep.Report; _pending = true; break;
            case Kind.Report when !_logged: Rcvd = p.Value; Step = TxStep.RReport; _pending = true; break;
            case Kind.RReport: Rcvd = p.Value[1..]; Step = TxStep.Rr73; _pending = true; break;
            case Kind.Roger when Hound && Step is TxStep.RReport or TxStep.Rr73 or TxStep.Final: Log(now); End(""); return true;
            case Kind.Roger when Step is TxStep.RReport or TxStep.Rr73 or TxStep.Final: Step = TxStep.Final; _pending = true; Log(now); break;
            case Kind.Bye when Step is TxStep.RReport or TxStep.Rr73 or TxStep.Final: Log(now); End(""); return true;
            default: return false;
        }
        return before != (Step, _pending);
    }

    /// <summary>Prossimo messaggio, oppure null se non c'è altro da trasmettere.</summary>
    public string? Next()
    {
        if (Step == TxStep.None) return null;
        // RR73 e 73 si ripetono solo se l'altra stazione mostra di non averli ricevuti
        if (Step is TxStep.Rr73 or TxStep.Final && !_pending) { End(""); return null; }
        return MessageFor(Step);
    }

    /// <summary>Il messaggio di questo passo è stato trasmesso per intero.</summary>
    public void Sent(TxStep s, DateTime now)
    {
        if (s != Step) return; // nel frattempo è cambiato qualcosa
        _pending = false; if (_fresh) { Start = now; _fresh = false; }
        if (s is TxStep.Rr73 or TxStep.Final) Log(now);
    }

    private void Log(DateTime now)
    {
        if (_logged || DxCall.Length == 0 || Rcvd.Length == 0) return;
        _logged = true;
        Completed?.Invoke(new FtxQso(DxCall, DxGrid, Report.ToString("+00;-00"), Rcvd, Start, now));
    }

    private void End(string why) { Step = TxStep.None; _pending = false; Ended?.Invoke(why); }
    private static int Clamp(int snr) => Math.Clamp(snr, -30, 49);

    // ================= composizione =================
    public static bool IsStandard(string c) => Message77.IsStandardCall(c.EndsWith("/P") || c.EndsWith("/R") ? c[..^2] : c);

    public string MessageFor(TxStep s)
    {
        string my = MyCall, dx = DxCall, r = Report.ToString("+00;-00"); bool ms = IsStandard(my), ds = IsStandard(dx);
        if (s == TxStep.Cq) return string.Join(' ', new[] { "CQ", ms ? CqDir.Trim().ToUpperInvariant() : "", my, ms ? MyGrid : "" }.Where(x => x.Length > 0));
        if (dx.Length == 0) return "";
        // un nominativo fuori standard viaggia come codice (fra <>), e per intero quando serve a farsi riconoscere
        string d = ds ? dx : $"<{dx}>", m = ms ? my : $"<{my}>", full = ms ? $"{d} {my}" : $"<{dx}> {my}";
        return s switch
        {
            TxStep.Call => ms && ds && MyGrid.Length > 0 ? $"{full} {MyGrid}" : full,
            TxStep.Report => $"{d} {m} {r}", TxStep.RReport => $"{d} {m} R{r}",
            TxStep.Rr73 => full + (UseRrr ? " RRR" : " RR73"), TxStep.Final => full + " 73", _ => "",
        };
    }

    /// <summary>Un messaggio si trasmette solo se, riletto dai bit, torna identico: così in aria non va mai un testo storpiato.</summary>
    private void Check(string msg)
    {
        if (MyCall.Length == 0 || !IsCall(MyCall)) throw new Exception("Imposta prima il tuo nominativo nelle Impostazioni");
        if (DxCall.Length > 0) _hashes.Add(DxCall);
        if (Message77.Unpack(Message77.Pack(msg), _hashes) != msg) throw new Exception($"Il messaggio «{msg}» non si può trasmettere in FT8, FT4 o FT2");
    }
}
