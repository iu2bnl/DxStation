namespace DxStation.Core.Digital;

/// <summary>
/// Modo Fox delle DXpedition (FT8, come in WSJT-X): il Fox trasmette sempre nel primo intervallo, fino a 5 messaggi insieme
/// a 60 Hz l'uno dall'altro, e risponde alle stazioni (Hound) che lo chiamano nel secondo. Sequenza per ogni Hound:
/// rapporto → la Hound risponde R+rapporto → RR73 (e il QSO va a log), di solito nello stesso messaggio del rapporto
/// alla Hound successiva: "K1ABC RR73; W9XYZ &lt;FOX&gt; -08". Non conosce né audio né orologio.
/// </summary>
public sealed class FoxEngine
{
    public enum HoundState { Calling, Queued, Reported, Rogered, Done }

    public sealed class Hound
    {
        public string Call { get; init; } = "";
        public string Grid { get; set; } = "";
        public int Snr { get; set; }
        public double Freq { get; set; }
        public DateTime Heard { get; set; }
        public HoundState State { get; set; }
        /// <summary>Rapporti mandati senza ricevere R+rapporto.</summary>
        public int Tries { get; set; }
        public string Rcvd { get; set; } = "";
        public string Sent { get; set; } = "";
        public DateTime Start { get; set; }
    }

    private readonly object _l = new();
    private readonly List<Hound> _h = new();
    private List<(string Msg, double Freq, Action Commit)>? _plan;

    public string MyCall { get; private set; } = "";
    public string MyGrid { get; private set; } = "";
    /// <summary>Messaggi trasmessi insieme (1-5).</summary>
    public int Streams { get; set; } = 5;
    /// <summary>Frequenza audio del primo messaggio; gli altri seguono a 60 Hz.</summary>
    public double BaseFreq { get; set; } = 300;
    public const double Spacing = 60;
    /// <summary>Rapporti senza risposta prima di lasciare la Hound.</summary>
    public int MaxTries { get; set; } = 3;
    /// <summary>Mette in coda da solo chi chiama (se no lo sceglie l'operatore).</summary>
    public bool AutoQueue { get; set; } = true;
    /// <summary>Quando non c'è nessuno da servire chiama CQ.</summary>
    public bool CqWhenIdle { get; set; } = true;

    public event Action<FtxQso>? Completed;
    /// <summary>Avviso per l'operatore.</summary>
    public event Action<string>? Notice;

    public void SetStation(string call, string grid)
    {
        MyCall = call.Trim().ToUpperInvariant(); MyGrid = grid.Trim().Length >= 4 ? grid.Trim()[..4].ToUpperInvariant() : "";
    }

    public List<Hound> Hounds { get { lock (_l) return [.. _h]; } }

    private static bool Same(string a, string b) => a.Length > 0 && b.Length > 0 && (a == b || Sequencer.BaseCall(a) == Sequencer.BaseCall(b));
    private Hound? Find(string call) => _h.FirstOrDefault(x => Same(x.Call, call));

    /// <summary>Messaggio ricevuto (nel secondo intervallo). Restituisce vero se riguarda il Fox.</summary>
    public bool OnDecode(string message, int snr, double freq, DateTime now)
    {
        if (MyCall.Length == 0) return false;
        bool any = false;
        lock (_l)
        {
            foreach (var p in Sequencer.Parse(message))
            {
                if (!Same(p.To, MyCall) || Same(p.From, MyCall)) continue;
                var h = Find(p.From);
                switch (p.Kind)
                {
                    case Sequencer.Kind.Grid or Sequencer.Kind.Empty or Sequencer.Kind.Report:
                        // chiamata (o rapporto mandato per sbaglio come prima risposta)
                        if (h == null)
                        {
                            h = new Hound { Call = p.From, State = AutoQueue ? HoundState.Queued : HoundState.Calling };
                            _h.Add(h);
                        }
                        else if (h.State == HoundState.Done) break; // già fatto: non si ricomincia
                        if (p.Kind == Sequencer.Kind.Grid) h.Grid = p.Value;
                        h.Snr = snr; h.Freq = freq; h.Heard = now; any = true;
                        break;
                    case Sequencer.Kind.RReport when h != null:
                        // R+rapporto: si risponde RR73. Anche se il QSO era già a log (non ha ricevuto l'RR73) lo si ripete.
                        h.Rcvd = p.Value[1..]; h.Heard = now; h.Snr = snr;
                        if (h.State is HoundState.Reported or HoundState.Done) h.State = HoundState.Rogered; // senza il nostro rapporto non c'è QSO
                        any = true;
                        break;
                }
            }
        }
        return any;
    }

    /// <summary>Mette in coda (o toglie dalla coda) una Hound scelta dall'operatore.</summary>
    public void Queue(string call, bool on)
    {
        lock (_l)
        {
            var h = Find(call) ?? throw new Exception($"{call} non ha chiamato");
            if (on && h.State == HoundState.Calling) h.State = HoundState.Queued;
            else if (!on && h.State is HoundState.Queued or HoundState.Reported) h.State = HoundState.Calling;
        }
    }

    /// <summary>Dimentica chi ha già finito o chiama da più di 10 minuti.</summary>
    public void Clean(DateTime now)
    {
        lock (_l) _h.RemoveAll(h => (h.State is HoundState.Done or HoundState.Calling) && (now - h.Heard).TotalMinutes > 10);
    }

    public void Reset() { lock (_l) { _h.Clear(); _logged.Clear(); _plan = null; } }

    private static int FoxReport(int snr) { int r = Math.Clamp(snr, -30, 32); return r % 2 == 0 ? r : r - 1; }
    private string Rpt(Hound h) => FoxReport(h.Snr).ToString("+00;-00");

    /// <summary>
    /// Messaggi del prossimo intervallo del Fox, con le loro frequenze; vuoto se non c'è niente da trasmettere.
    /// Lo stato cambia solo quando arriva <see cref="Sent"/>, cioè a messaggio trasmesso davvero.
    /// </summary>
    public List<(string Msg, double Freq)> Plan(DateTime now)
    {
        var plan = new List<(string Msg, double Freq, Action Commit)>();
        lock (_l)
        {
            int n = Math.Clamp(Streams, 1, 5);
            var rog = _h.Where(h => h.State == HoundState.Rogered).OrderBy(h => h.Heard).ToList();
            // chi aspetta il rapporto: prima chi l'ha già avuto (si ripete), poi la coda nell'ordine di arrivo
            var rep = _h.Where(h => h.State == HoundState.Reported).OrderBy(h => h.Start)
                .Concat(_h.Where(h => h.State == HoundState.Queued).OrderBy(h => h.Heard)).ToList();
            void Report(Hound h)
            {
                if (h.State == HoundState.Queued) { h.State = HoundState.Reported; h.Tries = 0; h.Start = now; h.Sent = Rpt(h); }
                h.Tries++;
            }
            foreach (var r in rog)
            {
                if (plan.Count >= n) break;
                void Done() { if (r.State != HoundState.Rogered) return; bool first = r.Sent.Length > 0 && !_logged.Contains(r.Call); r.State = HoundState.Done; if (first) { _logged.Add(r.Call); Completed?.Invoke(new FtxQso(r.Call, r.Grid, r.Sent, r.Rcvd, r.Start == default ? now : r.Start, now)); } }
                var next = rep.FirstOrDefault(h => Sequencer.IsStandard(h.Call) && Sequencer.IsStandard(r.Call));
                if (next != null && Sequencer.IsStandard(r.Call))
                {
                    rep.Remove(next); var nx = next;
                    var msg = $"{r.Call} RR73; {nx.Call} <{MyCall}> {FoxReport(nx.Snr).ToString("+00;-00")}";
                    plan.Add((msg, 0, () => { Done(); Report(nx); }));
                }
                else plan.Add(($"{r.Call} {MyCall} RR73", 0, Done));
            }
            foreach (var h in rep)
            {
                if (plan.Count >= n) break;
                if (h.State == HoundState.Reported && h.Tries >= MaxTries) continue; // lasciata qui sotto
                var hh = h; plan.Add(($"{h.Call} {MyCall} {Rpt(h)}", 0, () => Report(hh)));
            }
            // Hound che non hanno risposto al rapporto: si lasciano, possono richiamare
            foreach (var h in _h.Where(h => h.State == HoundState.Reported && h.Tries >= MaxTries).ToList())
            {
                h.State = HoundState.Calling; h.Tries = 0; Notice?.Invoke($"{h.Call} non risponde al rapporto: lasciato");
            }
            if (plan.Count == 0 && CqWhenIdle && MyCall.Length > 0)
                plan.Add((MyGrid.Length > 0 && Sequencer.IsStandard(MyCall) ? $"CQ {MyCall} {MyGrid}" : $"CQ {MyCall}", 0, () => { }));
            for (int i = 0; i < plan.Count; i++) plan[i] = (plan[i].Msg, BaseFreq + i * Spacing, plan[i].Commit);
            _plan = plan;
        }
        return plan.Select(p => (p.Msg, p.Freq)).ToList();
    }

    private readonly HashSet<string> _logged = new();

    /// <summary>Il piano dell'ultimo <see cref="Plan"/> è andato in aria per intero.</summary>
    public void Sent()
    {
        lock (_l) { if (_plan == null) return; foreach (var p in _plan) p.Commit(); _plan = null; }
    }

    /// <summary>Il piano non è stato trasmesso (fermata, errore, troppo tardi).</summary>
    public void Dropped() { lock (_l) _plan = null; }
}
