using System.Text.Json.Nodes;
using DxStation.Core;

/// <summary>Regole dei contest: punti, moltiplicatori, doppi, scambi e file Cabrillo.</summary>
static class ContestTests2
{
    public static void Run(string res)
    {
        var cty = Cty.Load(Path.Combine(res, "data", "cty.csv"));
        ContestScore New(string id, string exch = "", string grid = "JN45OL") => new(ContestRules.ById(id)!, cty, "IK1ABC", exch, grid);
        int t = 0;
        ContestScore.Row Q(ContestScore s, string call, string band, string mode, string exch) => s.Add(new() { ["call"] = call, ["band"] = band, ["mode"] = mode, ["srx_string"] = exch, ["qso_date"] = "20261128", ["time_on"] = $"{12 + t / 60:00}{t++ % 60:00}00" });
        void Is(ContestScore.Row r, int pts, string mults, string name) => Tests.Check(r.Points == pts && string.Join(',', r.New.Select(m => m.Key)) == mults && r.Problem == "", $"{name} → {r.Points} [{string.Join(',', r.New.Select(m => m.Key))}] {r.Problem}");

        var s = New("CQ-WW-CW", "15");
        Is(Q(s, "K1ABC", "20m", "CW", "5"), 3, "05,K", "CQ WW: altro continente 3 punti, zona e paese");
        Is(Q(s, "DL1AA", "20m", "CW", "14"), 1, "14,DL", "CQ WW: stesso continente 1 punto");
        Is(Q(s, "I2XYZ", "20m", "CW", "15"), 0, "15,I", "CQ WW: stesso paese 0 punti ma vale come moltiplicatore");
        Is(Q(s, "IT9ZZZ", "20m", "CW", "15"), 1, "IT9", "CQ WW: la Sicilia è un paese a parte (lista WAE)");
        Is(Q(s, "DL2BB", "20m", "CW", "14"), 1, "", "CQ WW: moltiplicatori già presi in banda");
        Is(Q(s, "DL1AA", "40m", "CW", "14"), 1, "14,DL", "CQ WW: su un'altra banda valgono di nuovo");
        Tests.Check(Q(s, "DL1AA", "40m", "CW", "14") is { Dupe: true, Points: 0 }, "CQ WW: doppio senza punti");
        Tests.Check(s.Points == 7 && s.Mults.Count == 9 && s.Score == 63, $"CQ WW: punteggio 7 × 9 = {s.Score}");
        Tests.Check(s.Check("W1AW", "20m", "SSB", "5").Problem.Contains("non vale") && s.Check("W1AW", "17m", "CW", "5").Problem.Contains("non vale") && s.Check("W1AW", "20m", "CW", "77").Problem.Contains("zona CQ") && s.Check("W1AW", "20m", "CW", "").Problem.Contains("Manca"), "CQ WW: modo, banda e zona sbagliati segnalati");

        s = New("CQ-WPX-SSB");
        Is(Q(s, "K1ABC", "20m", "SSB", "001"), 3, "K1", "WPX: 3 punti in 20 m"); Is(Q(s, "K1ABC", "40m", "SSB", "12"), 6, "", "WPX: 6 punti in 40 m, prefisso contato una volta sola");
        Is(Q(s, "DL1AA", "80m", "SSB", "4"), 2, "DL1", "WPX: 2 punti in 80 m nel continente"); Is(Q(s, "IK2XX", "80m", "SSB", "4"), 1, "IK2", "WPX: 1 punto con il proprio paese");
        Is(Q(s, "DL5AA/7", "20m", "SSB", "4"), 1, "DL7", "WPX: prefisso di chi opera in un'altra area"); Tests.Check(ContestRules.Wpx("9A1A") == "9A1" && ContestRules.Wpx("R100A") == "R100" && ContestRules.Wpx("HB9/IK1ABC") == "HB9", "WPX: prefissi");

        s = New("ARI-DX", "MI");
        Is(Q(s, "DL1AA", "20m", "SSB", "17"), 1, "DL", "ARI DX: Europa 1 punto"); Is(Q(s, "I2XYZ", "20m", "SSB", "MN"), 10, "MN", "ARI DX: italiane 10 punti e provincia");
        Is(Q(s, "I2XYZ", "20m", "CW", "MN"), 10, "", "ARI DX: stessa stazione in un altro modo"); Is(Q(s, "JA1XX", "20m", "CW", "8"), 3, "JA", "ARI DX: altro continente 3 punti");
        Tests.Check(s.Check("I2AAA", "20m", "CW", "123").Problem.Contains("provincia"), "ARI DX: senza provincia avvisa");

        s = New("ARI-40-80", "MI");
        Is(Q(s, "I2XYZ", "40m", "CW", "MN"), 3, "MN", "40/80: CW 3 punti"); Is(Q(s, "I2XYZ", "40m", "RTTY", "MN"), 2, "MN", "40/80: RTTY 2 punti, provincia per modo"); Is(Q(s, "I2XYZ", "80m", "SSB", "MN"), 1, "MN", "40/80: SSB 1 punto");
        s = New("ARI-SEZIONI", "L01"); Is(Q(s, "IK4AA", "10m", "SSB", "D05"), 4, "D05", "Sezioni: 4 punti in 10 m"); Is(Q(s, "IK4AA", "160m", "CW", "D05"), 3, "D05", "Sezioni: 3 punti in 160 m");

        s = New("IARU-HF", "28");
        Is(Q(s, "IK4AA", "20m", "SSB", "28"), 1, "28", "IARU: stessa zona 1 punto"); Is(Q(s, "G3AA", "20m", "SSB", "27"), 3, "27", "IARU: altra zona, stesso continente 3"); Is(Q(s, "K1AA", "20m", "SSB", "8"), 5, "08", "IARU: altro continente 5");
        Is(Q(s, "W1AW", "20m", "SSB", "ARRL"), 1, "ARRL", "IARU: stazione HQ"); Is(Q(s, "G3AA", "20m", "CW", "27"), 3, "", "IARU: moltiplicatori per banda, non per modo");

        s = New("ARRL-DX-CW", "100"); Is(Q(s, "K1ABC", "20m", "CW", "MA"), 3, "MA", "ARRL DX: stato"); Is(Q(s, "VE3AA", "20m", "CW", "ONT"), 3, "ON", "ARRL DX: provincia scritta in un altro modo");
        Tests.Check(Q(s, "DL1AA", "20m", "CW", "100").Points == 0, "ARRL DX: con l'Europa non si fanno punti");
        s = New("ARRL-10"); Is(Q(s, "K1ABC", "10m", "CW", "MA"), 4, "MA", "ARRL 10 m: CW 4 punti"); Is(Q(s, "K1ABC", "10m", "SSB", "MA"), 2, "MA", "ARRL 10 m: SSB 2 punti, moltiplicatore per modo"); Is(Q(s, "KH6AA", "10m", "SSB", "HI"), 2, "HI", "ARRL 10 m: Hawaii come stato"); Is(Q(s, "IT9ZZ", "10m", "SSB", "8"), 2, "I", "ARRL 10 m: paesi DXCC, non WAE");
        s = New("RDXC"); Is(Q(s, "UA3AA", "20m", "CW", "MA"), 10, "MA,UA", "RDXC: Russia 10 punti"); Is(Q(s, "IK4AA", "20m", "CW", "3"), 2, "I", "RDXC: proprio paese 2 punti"); Is(Q(s, "K1AA", "20m", "CW", "3"), 5, "K", "RDXC: altro continente 5 punti");
        s = New("RSGB-IOTA"); Is(Q(s, "G3AA", "20m", "CW", "17 EU5"), 15, "EU-005", "IOTA: isola 15 punti"); Is(Q(s, "DL1AA", "20m", "CW", "18"), 2, "", "IOTA: due stazioni di terraferma 2 punti");
        s = New("RSGB-IOTA", "EU025"); Is(Q(s, "DL1AA", "20m", "CW", "18"), 5, "", "IOTA: dall'isola 5 punti"); Is(Q(s, "IT9AA", "20m", "CW", "18 EU-025"), 5, "EU-025", "IOTA: stessa isola 5 punti");
        s = New("CQ-160-CW", "15"); Is(Q(s, "K1ABC", "160m", "CW", "MA"), 10, "MA", "CQ 160: America 10 punti"); Is(Q(s, "DL1AA", "160m", "CW", "14"), 5, "DL", "CQ 160: Europa 5 punti"); Is(Q(s, "I2XX", "160m", "CW", "15"), 2, "I", "CQ 160: Italia 2 punti");
        s = New("CQ-WW-RTTY", "15"); Is(Q(s, "K1ABC", "20m", "RTTY", "5 MA"), 3, "05,K,MA", "CQ WW RTTY: zona, paese e stato"); Is(Q(s, "I2XX", "20m", "RTTY", "15"), 1, "15,I", "CQ WW RTTY: proprio paese 1 punto");
        s = New("AA-CW", "50"); Is(Q(s, "JA1XX", "160m", "CW", "45"), 3, "JA1", "All Asian: 3 punti in 160 m"); Tests.Check(Q(s, "K1AA", "20m", "CW", "45") is { Points: 0, New.Count: 0 }, "All Asian: solo l'Asia");
        s = New("VHF"); var km = Q(s, "IK4AA", "2m", "SSB", "12 JN54KM"); Tests.Check(km.Points is > 150 and < 250 && s.Score == km.Points && s.Check("IK5AA", "2m", "SSB", "12 JN54").Problem.Contains("locatore"), $"VHF: punti per chilometro ({km.Points})");

        // ---------- sessione completa nel programma ----------
        var dir = Path.Combine(Path.GetTempPath(), "dxstation_ct_" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(dir);
        try
        {
            using (var b = new Backend(dir, res))
            {
                JsonNode Do(string c, string a = "{}") => JsonNode.Parse(System.Text.Json.JsonSerializer.Serialize(b.Handle(c, JsonNode.Parse(a)).GetAwaiter().GetResult(), Backend.Json))!;
                Do("settings.save", """{"settings":{"callsign":"IK1ABC","grid":"JN45OL","myState":"MI","power":"100","myName":"Mario Rossi"}}""");
                Do("qso.save", """{"qso":{"call":"DL9ZZ","qso_date":"20200101","time_on":"120000","band":"20m","mode":"CW","contest_id":"CQ-WW-CW","stx":"99"}}""");
                Tests.Check(Do("contest.defs").AsArray().Count == ContestRules.All.Count && Do("contest.defs").AsArray().Single(x => x!["id"]!.ToString() == "ARI-DX")!["start"]!.ToString().Length == 12, "contest: elenco con le date");
                foreach (var r in ContestRules.All.Where(r => r.Catalog.Length > 0)) Tests.Check(DxStation.Core.Dx.ContestCatalog.All.Any(c => c.Name == r.Catalog), "contest: nel calendario " + r.Name);
                var st = Do("contest.set", """{"on":true,"id":"CQ-WW-CW","name":"CQ-WW-CW","since":"202601010000","exch":""}""");
                Tests.Check(st["exch"]!.ToString() == "15" && !st["serial"]!.GetValue<bool>() && st["count"]!.GetValue<int>() == 0, "contest: zona dal nominativo, l'edizione vecchia non conta");
                var c = Do("contest.check", """{"call":"k1abc","band":"20m","mode":"CW","exch":""}"""); Tests.Check(c["guess"]!.ToString() == "05" && c["points"]!.GetValue<int>() == 3 && c["mults"]!.AsArray().Count == 2, "contest: scambio previsto e valore del QSO");
                var bad = Do("contest.log", """{"call":"K1ABC","freq":"14.025","mode":"CW","exch":"MA"}"""); Tests.Check(!bad["saved"]!.GetValue<bool>() && bad["problem"]!.ToString().Contains("zona CQ"), "contest: scambio sbagliato non registrato");
                Tests.Check(Do("contest.log", """{"call":"K1ABC","freq":"14.0255","mode":"CW","exch":"5"}""")["points"]!.GetValue<int>() == 3, "contest: QSO registrato");
                Tests.Check(!Do("contest.log", """{"call":"K1ABC","freq":"14.03","mode":"CW","exch":"5"}""")["saved"]!.GetValue<bool>(), "contest: il doppio chiede conferma");
                Do("contest.log", """{"call":"DL1AA","freq":"7.01","mode":"CW","exch":"14"}""");
                Tests.Check(Do("contest.check", """{"call":"1AB","band":"20m","mode":"CW","exch":""}""")["partial"]!.AsArray().Any(x => x!.ToString() == "K1ABC"), "contest: controllo parziale");
                var m = Do("contest.marks", """{"spots":[{"key":"a","call":"K1ABC","band":"20m","mode":"CW"},{"key":"b","call":"JA1XX","band":"20m","mode":"CW"},{"key":"c","call":"K2XX","band":"20m","mode":"CW"}]}""").AsArray(); Tests.Check(m[0]!["dupe"]!.GetValue<bool>() && m[1]!["mult"]!.GetValue<int>() == 2 && m[2]!["mult"]!.GetValue<int>() == 0, "contest: spot doppi e nuovi moltiplicatori");
                st = Do("contest.state"); Tests.Check(st["score"]!.GetValue<int>() == 4 * 4 && st["bands"]!.AsArray().Count == 2 && st["worked"]!["Zone"]!["20m"]!.AsArray().Count == 1 && st["log"]!.AsArray().Count == 2, "contest: punteggio e tabella");
                var id = st["log"]![1]!["id"]!.ToString(); Do("contest.edit", "{\"id\":" + id + ",\"call\":\"W6AA\",\"exch\":\"3\",\"rst\":\"599\"}"); st = Do("contest.state"); Tests.Check(st["log"]![1]!["call"]!.ToString() == "W6AA" && st["worked"]!["Zone"]!["20m"]![0]!.ToString() == "03", "contest: correzione di un QSO e punteggio rifatto");
                var cbr = Do("contest.cabrillo", """{"cat":{"operator":"SINGLE-OP","power":"LOW","band":"ALL","mode":"CW"}}""")["text"]!.ToString();
                Tests.Check(cbr.Contains("CONTEST: CQ-WW-CW\r\n") && cbr.Contains("CATEGORY-POWER: LOW\r\n") && cbr.Contains("CLAIMED-SCORE: 16\r\n") && System.Text.RegularExpressions.Regex.IsMatch(cbr, @"QSO: 14025 CW \d{4}-\d\d-\d\d \d{4} IK1ABC +599 15 +W6AA +599 3\r\n") && !cbr.Contains("DL9ZZ"), "contest: file Cabrillo");
                Do("contest.set", """{"id":"CQ-WPX-SSB","name":"CQ-WPX-SSB","start":1}"""); Do("contest.log", """{"call":"DL1AA","freq":"14.2","mode":"SSB","exch":"12"}"""); Do("contest.log", """{"call":"DL2AA","freq":"14.2","mode":"SSB","exch":"13"}""");
                st = Do("contest.state"); Tests.Check(st["next"]!.GetValue<int>() == 3 && st["log"]![0]!["sent"]!.ToString() == "59 002" && st["log"]![0]!["rcvd"]!.ToString() == "59 13" && st["score"]!.GetValue<int>() == 4, "contest: numero progressivo");
                Do("contest.set", """{"id":"","name":"PROVA-CLUB","pts":2,"mult":"exch","scope":"band","exch":"MI"}"""); Do("contest.log", """{"call":"IK2AA","freq":"7.1","mode":"SSB","exch":"001 MN"}"""); Do("contest.log", """{"call":"IK2AB","freq":"7.1","mode":"SSB","exch":"002 MN"}""");
                st = Do("contest.state"); Tests.Check(st["score"]!.GetValue<int>() == 4 && st["mults"]!.GetValue<int>() == 1 && st["log"]![0]!["sent"]!.ToString() == "59 002 MI", "contest: contest fuori elenco");
            }
        }
        finally { Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); try { Directory.Delete(dir, true); } catch { } }
    }
}
