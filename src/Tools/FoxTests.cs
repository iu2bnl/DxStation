using DxStation.Core.Digital;
using static Tests;

/// <summary>Modo Fox e Hound delle DXpedition (FT8).</summary>
static class FoxTests
{
    public static void Unit()
    {
        Console.WriteLine("== Fox e Hound ==");
        // messaggio doppio del Fox: RR73 a una stazione e rapporto alla successiva
        var h = new CallHashes(); h.Add("KH1/KH7Z");
        const string two = "K1ABC RR73; W9XYZ <KH1/KH7Z> -08";
        Eq(Message77.Unpack(Message77.Pack(two), h), two, "Fox: messaggio RR73 + rapporto trasmesso e riletto");
        Check(Message77.Unpack(Message77.Pack("K1ABC RR73; W9XYZ <KH1/KH7Z> -07"), h) != "K1ABC RR73; W9XYZ <KH1/KH7Z> -07", "Fox: un rapporto dispari non sta nel messaggio doppio");

        // il Fox serve due Hound
        var t = new DateTime(2026, 12, 29, 12, 0, 0, DateTimeKind.Utc);
        var fox = new FoxEngine(); fox.SetStation("KH7Z", "BK29"); var log = new List<FtxQso>(); var notes = new List<string>();
        fox.Completed += q => log.Add(q); fox.Notice += notes.Add;
        Eq(string.Join("|", fox.Plan(t).Select(p => p.Msg)), "CQ KH7Z BK29", "Fox: senza nessuno da servire chiama CQ");
        fox.Dropped();
        fox.OnDecode("KH7Z IK1ABC JN45", -10, 1500, t); fox.OnDecode("KH7Z K1XYZ FN42", -5, 1800, t.AddSeconds(1));
        var p1 = fox.Plan(t.AddSeconds(15));
        Eq(string.Join("|", p1.Select(p => $"{p.Msg}@{p.Freq}")), "IK1ABC KH7Z -10@300|K1XYZ KH7Z -06@360", "Fox: rapporti a chi chiama, a 60 Hz l'uno dall'altro (rapporto pari)");
        fox.Sent();
        fox.OnDecode("KH7Z IK1ABC R-12", -9, 300, t.AddSeconds(22));
        var p2 = fox.Plan(t.AddSeconds(30));
        Eq(string.Join("|", p2.Select(p => p.Msg)), "IK1ABC RR73; K1XYZ <KH7Z> -06", "Fox: RR73 alla prima Hound insieme al rapporto ripetuto alla seconda");
        Check(log.Count == 0, "Fox: il QSO va a log solo quando l'RR73 è trasmesso");
        fox.Sent();
        Check(log.Count == 1 && log[0].Call == "IK1ABC" && log[0].Grid == "JN45" && log[0].Sent == "-10" && log[0].Rcvd == "-12", "Fox: QSO con IK1ABC a log con locatore e rapporti");
        // la seconda Hound non risponde: dopo 3 rapporti la si lascia
        fox.Plan(t.AddSeconds(60)); fox.Sent();
        Eq(string.Join("|", fox.Plan(t.AddSeconds(90)).Select(p => p.Msg)), "CQ KH7Z BK29", "Fox: chi non risponde a 3 rapporti viene lasciato");
        Check(notes.Any(n => n.Contains("K1XYZ")), "Fox: avviso per la Hound lasciata");
        fox.Dropped();
        // la prima Hound non ha ricevuto l'RR73 e ripete R-12: si ripete l'RR73 senza un secondo QSO a log
        fox.OnDecode("KH7Z IK1ABC R-12", -9, 300, t.AddSeconds(97));
        Eq(string.Join("|", fox.Plan(t.AddSeconds(105)).Select(p => p.Msg)), "IK1ABC KH7Z RR73", "Fox: RR73 ripetuto a chi non l'ha ricevuto");
        fox.Sent(); Check(log.Count == 1, "Fox: nessun QSO doppio a log");
        // senza coda automatica si sceglie a mano
        fox.Reset(); fox.AutoQueue = false; fox.OnDecode("KH7Z DL2DEF JO62", -3, 1200, t);
        Check(fox.Plan(t).Single().Msg.StartsWith("CQ"), "Fox: senza coda automatica chi chiama aspetta la scelta dell'operatore"); fox.Dropped();
        fox.Queue("DL2DEF", true); Eq(fox.Plan(t).Single().Msg, "DL2DEF KH7Z -04", "Fox: la stazione scelta riceve il rapporto"); fox.Dropped();

        // messaggio doppio: chi trasmette è il terzo nominativo; con un doppio clic si risponde al rapporto per me
        Eq(DxStation.Core.WsjtxProtocol.ParseDecodeText("OK6DM RR73; IU2BNL <LZ0WWA> -14"), ("LZ0WWA", "", false), "messaggio doppio: nominativo di chi trasmette");
        var dc = new Sequencer(new CallHashes()); dc.SetStation("IU2BNL", "JN45");
        dc.Call("OK6DM RR73; IU2BNL <LZ0WWA> -14", "LZ0WWA", -9, t); Eq(dc.Next(), "LZ0WWA IU2BNL R-09", "messaggio doppio: il doppio clic risponde con R+rapporto");
        // Hound: all'RR73 del Fox il QSO è a log e non si manda il 73
        var seq = new Sequencer(new CallHashes()) { Hound = true }; seq.SetStation("IK1ABC", "JN45"); FtxQso? got = null; seq.Completed += q => got = q;
        seq.Call("CQ KH7Z BK29", "KH7Z", -8, t); Eq(seq.Next(), "KH7Z IK1ABC JN45", "Hound: chiama il Fox con il locatore");
        seq.Sent(TxStep.Call, t); seq.OnDecode("IK1ABC KH7Z -10", -8, t.AddSeconds(15)); Eq(seq.Next(), "KH7Z IK1ABC R-08", "Hound: risponde al rapporto con R+rapporto");
        seq.Sent(TxStep.RReport, t.AddSeconds(30)); seq.OnDecode("IK1ABC RR73; K1XYZ <KH7Z> -06", -8, t.AddSeconds(45));
        Check(got != null && got.Call == "KH7Z" && got.Rcvd == "-10" && got.Sent == "-08", "Hound: QSO a log all'RR73 del messaggio doppio");
        Check(seq.Step == TxStep.None && seq.Next() == null, "Hound: dopo l'RR73 non trasmette più (niente 73)");
    }

    /// <summary>Un Fox e due Hound fanno i QSO in tempo reale nell'etere simulato (FT8, circa due minuti).</summary>
    public static void Air()
    {
        var m = FtxMode.Ft8; var air = new Air(-8, 0.05);
        using var fox = new AirStation(air, "KH7Z", "BK29", m, 300);
        using var a = new AirStation(air, "IK1ABC", "JN45", m, 1500);
        using var b = new AirStation(air, "K1XYZ", "FN42", m, 1900);
        var engine = new FoxEngine(); engine.SetStation("KH7Z", "BK29"); var foxLog = new List<FtxQso>();
        engine.Completed += q => { lock (foxLog) foxLog.Add(q); };
        fox.Tx.Fox = engine; a.Tx.Hound = b.Tx.Hound = true;
        foreach (var hs in new[] { a, b })
        {
            var s = hs; bool called = false;
            s.Rx.Decoded += (d, t, _) =>
            {
                if (!called && d.Message.StartsWith("CQ KH7Z")) { called = true; try { s.Tx.Call(d.Message, "KH7Z", d.Snr, (t - DateTime.UnixEpoch).TotalSeconds); } catch (Exception ex) { lock (s.Notes) s.Notes.Add(ex.Message); } }
            };
        }
        fox.Tx.StartFox(); double t0 = TxEngine.Now();
        while (TxEngine.Now() - t0 < m.Slot * 16 && (foxLog.Count < 2 || a.Tx.Armed || b.Tx.Armed)) Thread.Sleep(100);
        fox.Tx.StopNow(); Thread.Sleep(200);
        string Why() => $"Fox {foxLog.Count} QSO, A {a.Log.Count}, B {b.Log.Count}; avvisi: {string.Join(" | ", fox.Notes.Concat(a.Notes).Concat(b.Notes))}";
        lock (foxLog) Check(foxLog.Select(q => q.Call).OrderBy(c => c).SequenceEqual(new[] { "IK1ABC", "K1XYZ" }), "Fox in aria: due QSO a log (" + Why() + ")");
        Check(a.Log.Count == 1 && a.Log[0].Call == "KH7Z" && b.Log.Count == 1 && b.Log[0].Call == "KH7Z", "Hound in aria: tutte e due hanno il QSO con il Fox (" + Why() + ")");
        Check(foxLog.All(q => (q.Call == "IK1ABC" ? a : b).Log.FirstOrDefault() is { } hq && hq.Rcvd == q.Sent && hq.Sent == q.Rcvd), "Fox in aria: rapporti uguali dalle due parti");
        Check(!a.Tx.Armed && !b.Tx.Armed && !a.Radio.Ptt && !b.Radio.Ptt && !fox.Radio.Ptt, "Fox in aria: trasmissioni finite e PTT rilasciati");
        Check(a.Tx.Freq == 1500 && b.Tx.Freq == 1900, $"Hound in aria: finito il QSO si torna alla frequenza di chiamata ({a.Tx.Freq}, {b.Tx.Freq})");
    }
}
