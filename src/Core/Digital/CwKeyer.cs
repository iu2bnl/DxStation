using System.Diagnostics;
using System.IO.Ports;
using System.Runtime.InteropServices;
using System.Text;

namespace DxStation.Core.Digital;

/// <summary>Le due linee di una porta COM usate per manipolare e per andare in trasmissione.</summary>
public interface ICwPort : IDisposable { void Line(bool dtr, bool on); }

/// <summary>Porta COM dedicata al tasto. Se il programma si chiude, Windows rilascia le linee.</summary>
public sealed class SerialCwPort : ICwPort
{
    private readonly SerialPort _p;
    public SerialCwPort(string port)
    {
        _p = new SerialPort(port) { DtrEnable = false, RtsEnable = false, Handshake = Handshake.None };
        try { _p.Open(); _p.RtsEnable = false; _p.DtrEnable = false; } catch (Exception ex) { _p.Dispose(); throw new Exception($"La porta {port} del tasto CW non si apre: {ex.Message}"); }
    }
    public void Line(bool dtr, bool on) { if (dtr) _p.DtrEnable = on; else _p.RtsEnable = on; }
    public void Dispose() { try { _p.Dispose(); } catch { } }
}

/// <summary>Le linee della porta COM già aperta per il CAT.</summary>
public sealed class SharedCwPort(RigClient rig) : ICwPort
{
    public void Line(bool dtr, bool on) => rig.KeyLine(dtr, on);
    public void Dispose() { }
}

/// <summary>Quello che il manipolatore comanda: tasto, PTT e rilascio finale.</summary>
public sealed record CwLines(Action<bool> Key, Action<bool> Ptt, Action Close);

/// <summary>
/// Trasforma il testo in punti e linee sul tasto della radio. Il tasto e il PTT vengono sempre rilasciati: a testo finito, con «Ferma»,
/// in caso di errore e comunque dopo tre minuti.
/// </summary>
public sealed class CwKeyer
{
    [DllImport("winmm.dll")] private static extern int timeBeginPeriod(int ms);
    [DllImport("winmm.dll")] private static extern int timeEndPeriod(int ms);

    private readonly object _q = new(); private readonly StringBuilder _text = new(); private Thread? _t; private bool _closing; private volatile bool _stop; private string _why = "";
    private volatile int _wpm = 25;
    public int Wpm { get => _wpm; set => _wpm = Math.Clamp(value, 5, 60); }
    /// <summary>Attesa fra il PTT e il primo segno, in millisecondi.</summary>
    public int LeadMs { get; set; } = 50;
    public TimeSpan Longest { get; set; } = TimeSpan.FromMinutes(3);
    public Func<CwLines> Open { get; set; } = () => throw new Exception("Tasto CW non configurato");
    /// <summary>Riletto prima di ogni lettera: motivo per fermarsi, oppure null.</summary>
    public Func<string?> Forbid { get; set; } = () => null;
    public bool Active { get { lock (_q) return _t != null; } }
    /// <summary>Testo ancora da trasmettere.</summary>
    public string Rest { get { lock (_q) return _text.ToString(); } }
    public event Action? Started;
    /// <summary>Lettera appena trasmessa.</summary>
    public event Action<char>? Sent;
    /// <summary>Fine della trasmissione, con il motivo se non è quello normale.</summary>
    public event Action<string>? Ended;

    /// <summary>Solo caratteri che esistono in Morse, con i segnali di procedura scritti per esteso.</summary>
    public static string Clean(string s)
    {
        s = s.ToUpperInvariant().Replace("<SK>", "*").Replace("<AS>", "&").Replace("<KN>", "(").Replace("<AR>", "+").Replace("<BT>", "=");
        var o = new StringBuilder();
        foreach (var c in s.Normalize(NormalizationForm.FormD))
            if (CwCode.Table.ContainsKey(c)) o.Append(c); else if (char.IsWhiteSpace(c) && o.Length > 0 && o[^1] != ' ') o.Append(' ');
        return o.ToString().Trim();
    }

    /// <summary>Accoda il testo; se non si sta trasmettendo, comincia.</summary>
    public void Send(string text)
    {
        text = Clean(text); if (text.Length == 0) throw new Exception("Non c'è niente da trasmettere");
        Thread? old; lock (_q) { if (_t != null && !_closing && !_stop) { if (_text.Length > 0) _text.Append(' '); else text = " " + text; _text.Append(text); return; } old = _t; }
        old?.Join(3000);
        lock (_q)
        {
            if (_t != null) throw new Exception("Ferma prima la trasmissione");
            if (Forbid() is { } no) throw new Exception(no);
            var l = Open(); _text.Clear(); _text.Append(text); _stop = _closing = false; _why = "";
            _t = new Thread(() => Run(l)) { IsBackground = true, Priority = ThreadPriority.Highest, Name = "Tasto CW" }; _t.Start();
        }
        Started?.Invoke();
    }

    /// <summary>Ferma subito, anche a metà di un segno, e torna quando il PTT è rilasciato.</summary>
    public void Stop(string why = "") { Thread? t; lock (_q) { t = _t; if (t == null) return; _text.Clear(); if (!_stop) _why = why; _stop = true; } if (t != Thread.CurrentThread) t.Join(3000); }

    private void Run(CwLines l)
    {
        bool win = OperatingSystem.IsWindows(); if (win) timeBeginPeriod(1); string why = "";
        var sw = Stopwatch.StartNew(); double at = 0; // ms: gli istanti si sommano, così gli errori non si accumulano
        bool Until(double ms)
        {
            at += ms; double left; if (sw.Elapsed.TotalMilliseconds - at > 40) at = sw.Elapsed.TotalMilliseconds; // il PC si è fermato un attimo: non si rincorre
            while ((left = at - sw.Elapsed.TotalMilliseconds) > 0) { if (_stop) return false; if (left > 2.5) Thread.Sleep(1); else Thread.SpinWait(200); }
            return !_stop;
        }
        try
        {
            l.Ptt(true); at = sw.Elapsed.TotalMilliseconds; bool go = Until(LeadMs), sent = false;
            while (go)
            {
                char c = '\0'; lock (_q) if (_text.Length > 0) { c = _text[0]; _text.Remove(0, 1); }
                double dot = 1200.0 / _wpm;
                if (c == '\0')
                {
                    // finito: si aspetta una pausa fra parole, nel caso arrivi altro testo
                    if (sent) { sent = false; if (!Until(4 * dot)) break; continue; }
                    lock (_q) { if (_text.Length > 0) continue; _closing = true; } break;
                }
                if (c == ' ') { if (sent) { if (!Until(4 * dot)) break; } Sent?.Invoke(c); continue; }
                if (Forbid() is { } no) { why = no; break; }
                if (sw.Elapsed > Longest) { why = "Trasmissione CW fermata: durava da più di tre minuti"; break; }
                var code = CwCode.Table[c];
                for (int i = 0; i < code.Length && go; i++) { l.Key(true); go = Until(code[i] == '.' ? dot : 3 * dot); l.Key(false); if (go) go = Until(i < code.Length - 1 ? dot : 3 * dot); }
                sent = true; if (go) Sent?.Invoke(c);
            }
        }
        catch (Exception ex) { why = "Trasmissione CW interrotta: " + ex.Message; }
        lock (_q) _closing = true;
        try { l.Key(false); } catch { }
        for (int i = 0; ; i++) try { l.Ptt(false); break; } catch (Exception ex) { if (i < 4) { Thread.Sleep(150); continue; } why = "ATTENZIONE: la radio non conferma la fine della trasmissione. Spegnila o ferma la trasmissione dal suo pannello. " + ex.Message; break; }
        try { l.Close(); } catch { }
        if (win) timeEndPeriod(1);
        lock (_q) { if (why.Length == 0) why = _why; _text.Clear(); _t = null; }
        Ended?.Invoke(why);
    }
}
