namespace DxStation.Core.Digital;

/// <summary>Stazione sentita in CQ nell'ultimo turno, con ciò che sarebbe nuovo per il log.</summary>
public sealed record AutoCandidate(long Id, string Call, string Message, int Snr, string Band, bool NewDxcc, bool NewBand, bool NewGrid, string Cont);

/// <summary>
/// Chiamata automatica: sceglie fra le stazioni in CQ quella più utile per il log (nuovo paese, nuova banda, nuovo locatore)
/// e lascia perdere quelle che non rispondono. Non trasmette: dice solo chi chiamare e quando arrendersi.
/// </summary>
public sealed class AutoCaller
{
    public bool On { get; private set; }
    public bool NewDxcc { get; set; } = true;
    public bool NewBand { get; set; } = true;
    public bool NewGrid { get; set; }
    /// <summary>Trasmissioni senza risposta (in qualunque punto del QSO) prima di passare a un'altra stazione.</summary>
    public int MaxTries { get; set; } = 4;
    /// <summary>Per quanto non si richiama una stazione che non ha risposto.</summary>
    public TimeSpan SkipFor { get; set; } = TimeSpan.FromMinutes(30);
    /// <summary>Minuti senza che l'operatore tocchi il PC dopo i quali tutto si ferma.</summary>
    public double IdleMinutes { get; set; } = 10;

    /// <summary>Stazione chiamata da noi; vuoto se non stiamo chiamando nessuno.</summary>
    public string Target { get; private set; } = "";
    public string TargetBand { get; private set; } = "";
    private int _startSent;
    private DateTime _alive;
    private readonly Dictionary<string, DateTime> _skip = new();

    /// <summary>Nessuna delle tre scelte: si fa solo CQ col proprio nominativo, si risponde a chi chiama e poi si riprende il CQ.</summary>
    public bool CqOnly => !NewDxcc && !NewBand && !NewGrid;
    /// <summary>Solo CQ: l'operatore ha chiamato a mano una stazione; la si lascia fare fino alla fine del QSO.</summary>
    public bool Manual { get; set; }
    /// <summary>Solo CQ: passo della sequenza all'ultimo turno, per capire perché la trasmissione si è fermata.</summary>
    public TxStep LastStep { get; set; }

    /// <summary>
    /// Solo CQ, trasmissione ferma: vero se si è fermata mentre si faceva CQ senza che nessuno rispondesse
    /// (limite di tempo, errore). Allora ci si ferma anche qui invece di ricominciare all'infinito.
    /// Dopo un QSO, finito o lasciato perché l'altro non risponde più, si riprende il CQ.
    /// </summary>
    public bool CqStopped => LastStep == TxStep.Cq && !Manual;

    public void Start(DateTime now) { On = true; _alive = now; Target = ""; Manual = false; LastStep = TxStep.None; }
    public void Stop() { On = false; Target = ""; }
    /// <summary>L'operatore ha usato il PC.</summary>
    public void Alive(DateTime now) => _alive = now;
    /// <summary>Secondi che restano prima dell'arresto per inattività.</summary>
    public double IdleLeft(DateTime now) => Math.Max(0, IdleMinutes * 60 - (now - _alive).TotalSeconds);
    public bool Idle(DateTime now) => On && IdleLeft(now) <= 0;

    /// <summary>Quanto vale la stazione per il log; 0 se non è interessante.</summary>
    public int Score(AutoCandidate c) => (NewDxcc && c.NewDxcc ? 4 : 0) + (NewBand && c.NewBand ? 2 : 0) + (NewGrid && c.NewGrid ? 1 : 0);

    /// <summary>Il CQ è rivolto anche a noi? «CQ DX» vale solo da un altro continente; «CQ EU» solo dal continente nominato; gare, numeri e altro no.</summary>
    public static bool ForMe(string message, string myCont, string dxCont)
    {
        var w = message.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (w.Length < 2 || w[0] != "CQ") return false;
        if (w.Length == 2 || w[1].Any(char.IsDigit) && w[1].Any(char.IsLetter)) return true; // «CQ K1ABC» o «CQ K1ABC FN42»
        if (w[1].All(char.IsDigit)) return false; // «CQ 290 K1ABC»: chiama su un'altra frequenza
        var dir = w[1];
        if (dir == "DX") return myCont.Length > 0 && dxCont.Length > 0 && myCont != dxCont;
        return dir == myCont;
    }

    private static string Key(string call, string band) => call + "|" + band;
    public bool Skipped(string call, string band, DateTime now) => _skip.TryGetValue(Key(call, band), out var until) && until > now;
    /// <summary>Non richiamare questa stazione su questa banda per un po'.</summary>
    public void Skip(string call, string band, DateTime now, TimeSpan? span = null)
    {
        var k0 = Key(call, band); var until = now + (span ?? SkipFor);
        if (!_skip.TryGetValue(k0, out var was) || was < until) _skip[k0] = until; // vale la pausa più lunga
        foreach (var k in _skip.Where(x => x.Value <= now).Select(x => x.Key).ToList()) _skip.Remove(k);
    }

    /// <summary>La stazione migliore fra quelle sentite, oppure null.</summary>
    public AutoCandidate? Pick(IEnumerable<AutoCandidate> heard, string myCall, string myCont, DateTime now) =>
        heard.Where(c => c.Call.Length > 0 && Sequencer.BaseCall(c.Call) != Sequencer.BaseCall(myCall) && Score(c) > 0 && !Skipped(c.Call, c.Band, now) && ForMe(c.Message, myCont, c.Cont))
             .GroupBy(c => c.Call).Select(g => g.OrderByDescending(x => x.Id).First())
             .OrderByDescending(Score).ThenByDescending(c => c.Snr).FirstOrDefault();

    /// <summary>Si comincia a chiamare questa stazione nel turno slot.</summary>
    public void Calling(string call, string band, int sent, TxStep first) { Target = call; TargetBand = band; _startSent = sent; _step = first; _rcvd = ""; }
    private TxStep _step; private string _rcvd = "";
    /// <summary>
    /// Stato del QSO dopo l'ultimo turno: se la stazione ha risposto (il passo è cambiato o è arrivato il rapporto)
    /// il conteggio riparte. Così ci si arrende dopo MaxTries trasmissioni senza risposta in qualunque punto del QSO,
    /// non solo alla prima chiamata.
    /// </summary>
    public void Progress(TxStep step, string rcvd, int sent)
    {
        if (step == _step && rcvd == _rcvd) return;
        _step = step; _rcvd = rcvd; _startSent = sent;
    }

    /// <summary>
    /// Ancora nessuna risposta: vero quando è ora di arrendersi. Contano le trasmissioni partite davvero (sent, dal trasmettitore),
    /// non i turni passati: la prima può slittare di qualche turno. E si aspetta di aver decodificato (heard) il turno
    /// dopo l'ultima chiamata (lastTx), dove arriverebbe la risposta.
    /// </summary>
    public bool GiveUp(int sent, long lastTx, long heard) => Target.Length > 0 && sent - _startSent >= MaxTries && heard > lastTx;

    /// <summary>La chiamata alla stazione è finita (QSO fatto, nessuna risposta o fermata): per un po' non la si richiama.</summary>
    public void Done(DateTime now, bool worked)
    {
        if (Target.Length == 0) return;
        Skip(Target, TargetBand, now, worked ? TimeSpan.FromHours(12) : null);
        Target = ""; TargetBand = "";
    }

    /// <summary>L'operatore ha scelto un'altra stazione: la chiamata automatica la lascia fare.</summary>
    public void Forget() { Target = ""; TargetBand = ""; }
}
