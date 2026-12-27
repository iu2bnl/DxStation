using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;
using DxStation.Core;
using DxStation.Core.Digital;

/// <summary>FT-710 simulato: risponde ai comandi CAT come da manuale e ricorda il proprio stato.</summary>
sealed class FakeYaesu
{
    /// <summary>Impostazioni: comando di lettura → valore. Le cifre sono quelle del manuale FTDX10, di Hamlib per la FT-710.</summary>
    public readonly Dictionary<string, string> Set = new()
    {
        ["PA0"] = "0", ["RA0"] = "0", ["GT0"] = "5", ["AG0"] = "080", ["RG0"] = "255", ["SQ0"] = "000", ["NB0"] = "0", ["NL0"] = "005", ["NR0"] = "0", ["RL0"] = "05", ["BC0"] = "0", ["BP00"] = "000", ["BP01"] = "150", ["SH0"] = "020", ["IS0"] = "0+0000", ["NA0"] = "0",
        ["CO00"] = "0000", ["CO01"] = "1500", ["CO02"] = "0000", ["CO03"] = "0025", ["CF000"] = "00000", ["CF001"] = "+0000", ["PC"] = "025", ["MG"] = "050", ["PR0"] = "1", ["PL"] = "030", ["VX"] = "0", ["VG"] = "040", ["ML0"] = "000", ["ML1"] = "020",
        ["AC"] = "000", ["MS"] = "3", ["KR"] = "0", ["KS"] = "020", ["KP"] = "40", ["BI"] = "0", ["LK"] = "0", ["SS00"] = "20000", ["SS01"] = "00000", ["SS02"] = "10000", ["SS03"] = "00000", ["SS04"] = "+05.0", ["SS05"] = "60000", ["SS06"] = "40000", ["SS08"] = "00000",
    };
    public readonly HashSet<string> Refuse = []; public bool OnB, TuneDead; public int Tuned; public DateTime TuneEnd;
    private string? Setting(string c)
    {
        var k = Set.Keys.Where(c.StartsWith).OrderByDescending(x => x.Length).FirstOrDefault(); if (k == null || Refuse.Contains(k)) return "?";
        if (c == k) return k + Set[k]; if (c is "AC003") { Tuned++; if (!TuneDead) TuneEnd = DateTime.UtcNow.AddMilliseconds(500); return null; } if (c.Length != k.Length + Set[k].Length) return "?"; Set[k] = c[k.Length..]; return null;
    }

    /// <summary>Potenza e ALC (0-255) letti dai misuratori in trasmissione; senza, 25 W e ALC fermo.</summary>
    public Func<(int Po, int Alc)>? Meter;
    public static readonly FakeYaesu Shared = new();
    public int Baud = 38400; public string Id = "0800"; public long A = 14074000, B = 7074000; public char ModeA = '2', ModeB = '1'; public bool Tx, Split, On = true, Mute, IgnoreTx, StuckTx; public bool Rts, Dtr; public int Opened;
    /// <summary>Come la radio vera: ogni banda ricorda il suo modo, richiamato con un po' di ritardo, e il cambio di modo può spostare la frequenza.</summary>
    /// <summary>Lettura grezza del ROS (52 = 1,5).</summary>
    public int SwrRaw = 52;
    public bool BandMemory; private readonly Dictionary<string, char> _mem = new(); private (DateTime At, char Mode)? _late;
    public readonly List<string> Log = new(); private DateTime _wake = DateTime.MinValue;
    /// <summary>Frequenza e modo di ogni passaggio in trasmissione, e frequenza di ricezione al rilascio.</summary>
    public readonly List<(long Hz, char Mode)> OnAir = new();

    public ICatPort Port(int baud) { Opened++; return new P(this, baud); }

    private sealed class P(FakeYaesu r, int baud) : ICatPort
    {
        private readonly Queue<string> _out = new(); private bool _closed;
        public void Write(string s) { if (_closed) throw new ObjectDisposedException("porta"); if (baud != r.Baud) return; lock (r) foreach (var c in s.Split(';', StringSplitOptions.RemoveEmptyEntries)) { var a = r.Run(c); if (a != null) _out.Enqueue(a + ";"); } }
        public string Read(int ms) { if (_out.Count > 0) return _out.Dequeue(); Thread.Sleep(Math.Min(ms, 60)); throw new TimeoutException(); }
        public void Flush() => _out.Clear();
        public void Line(bool dtr, bool on) { if (dtr) r.Dtr = on; else r.Rts = on; }
        public void Dispose() => _closed = true;
    }

    /// <summary>Come la FT-710 vera: SV passa all'altro VFO invece di scambiare le frequenze.</summary>
    public bool SwapToggles; public int MaxPower = 100;
    private void Key(bool on) { if (on && !Tx) OnAir.Add(Split ? (B, ModeB) : (A, ModeA)); Tx = on; }

    private string? Run(string c)
    {
        if (c.StartsWith("PS") && c.Length == 3)
        {
            if (c == "PS0") { On = false; return null; }
            // all'accensione il primo comando sveglia, il secondo deve arrivare fra 1 e 2 secondi dopo
            var gap = (DateTime.UtcNow - _wake).TotalSeconds; if (!On && gap is > 1 and < 2) On = true; _wake = DateTime.UtcNow; return null;
        }
        if (!On || Mute) return null;
        if (c.Length > 2 && c[..2] is not ("SM" or "RM") || c is "ID") Log.Add(c);
        if (_late is { } l && DateTime.UtcNow >= l.At) { ModeA = l.Mode; _late = null; }
        switch (c[..2])
        {
            case "ID": return "ID" + Id;
            case "FA": if (c.Length == 2) return $"FA{A:000000000}"; if (c.Length != 11) return "?";
                { long to = long.Parse(c[2..]); string f0 = Geo.BandFromMHz(A / 1e6), f1 = Geo.BandFromMHz(to / 1e6); if (BandMemory && f0 != f1) { _mem[f0] = ModeA; _late = (DateTime.UtcNow.AddMilliseconds(120), _mem.GetValueOrDefault(f1, to < 10_000_000 ? '1' : '2')); } A = to; } return null;
            case "FB": if (c.Length == 2) return $"FB{B:000000000}"; if (c.Length != 11) return "?"; B = long.Parse(c[2..]); return null;
            case "MD": if (c.Length == 3) return c + (c[2] == '0' ? ModeA : ModeB); if (c[2] == '0') { if (BandMemory && ModeA != c[3]) A += 1000; ModeA = c[3]; } else ModeB = c[3]; return null;
            case "ST": if (c.Length == 2) return "ST" + (Split ? 1 : 0); Split = c[2] != '0'; return null;
            case "VS": if (c.Length == 2) return "VS" + (OnB ? 1 : 0); OnB = c[2] == '1'; return null;
            case "AB": B = A; ModeB = ModeA; return null;
            case "BA": A = B; ModeA = ModeB; return null;
            case "PC" when c.Length == 5 && int.Parse(c[2..]) > MaxPower: Set["PC"] = MaxPower.ToString("000"); return null;
            case "SV" when SwapToggles: OnB = !OnB; return null;
            case "SV": (A, B, ModeA, ModeB) = (B, A, ModeB, ModeA); return null;
            case "BS": { long to = c[2..] switch { "03" => 7100000, "05" => 14200000, "09" => 28500000, "10" => 50313000, _ => 3700000 }; if (OnB) B = to; else { A = to; ModeA = to < 10_000_000 ? '1' : '2'; } return null; }
            case "MT": return c switch { "MT001" => "MT001014195000+000000" + "2110000" + "DX 20m      ", "MT007" => "MT007007030000+000000" + "3110000" + "CW 40        ", _ => "?" };
            case "TX": if (c.Length == 2) return "TX" + (Tx || DateTime.UtcNow < TuneEnd ? 1 : 0); if (c[2] == '1' && IgnoreTx || c[2] == '0' && StuckTx) return null; Key(c[2] == '1'); return null;
            case "SM": return "SM0130";
            case "RM": return c[2] switch { '5' => $"RM5{Meter?.Invoke().Po ?? 94:000}000", '6' => $"RM6{SwrRaw:000}000", '4' => $"RM4{Meter?.Invoke().Alc ?? 0:000}000", _ => "?" };
            default: return Setting(c);
        }
    }
}

static class StationTests
{
    private static bool Wait(Func<bool> f, double s) { var t = DateTime.UtcNow.AddSeconds(s); while (DateTime.UtcNow < t) { if (f()) return true; Thread.Sleep(20); } return f(); }
    internal static string Err(Action a) { try { a(); return ""; } catch (Exception ex) { return (ex as AggregateException)?.InnerException?.Message ?? ex.Message; } }

    public static void Cat()
    {
        var r = new FakeYaesu { Baud = 4800 }; using var rig = new RigClient(); rig.StartYaesu(b => r.Port(b), "COM7", 0, 0.3);
        Tests.Check(Wait(() => rig.Connected && rig.Meters.S != null, 5), "FT-710: collegata cercando la velocità"); Tests.Eq($"{rig.Model} {rig.Baud} {rig.FreqMHz:0.000} {rig.Mode} S{rig.Meters.S} {rig.Meters.PowerSet} W", $"FT-710 4800 {14.074:0.000} USB S0 25 W", "FT-710: modello, frequenza, modo e misuratori");
        rig.SetFreq(7.074).Wait(); Tests.Check(r.A == 7074000 && Math.Abs(rig.FreqMHz - 7.074) < 1e-9, "FT-710: cambio di frequenza"); rig.SetMode("PKTUSB").Wait(); Tests.Check(r.ModeA == 'C' && rig.Mode == "PKTUSB", "FT-710: modo DATA-U");
        r.BandMemory = true; bool tuned = true; foreach (var (f, hz) in new[] { (3.573, 3573000L), (14.074, 14074000L), (7.0475, 7047500L), (10.136, 10136000L), (50.313, 50313000L), (7.074, 7074000L) }) { rig.Tune(f, "PKTUSB").Wait(); Thread.Sleep(150); rig.Tune(f, "").Wait(); tuned &= r.A == hz && r.ModeA == 'C' && rig.Mode == "PKTUSB"; }
        Tests.Check(tuned, "FT-710: a ogni cambio di banda DATA-U e frequenza esatta, anche se la radio richiama LSB o USB"); r.BandMemory = false;
        using (var p = new RigPtt(rig)) { p.Set(true); Tests.Check(r.Tx && Wait(() => rig.Meters.Watt == 25 && rig.Meters.Swr == 1.5, 3), "FT-710: trasmissione, potenza e ROS letti"); p.Set(false); Tests.Check(!r.Tx, "FT-710: fine trasmissione"); }
        r.IgnoreTx = true; Tests.Check(Err(() => rig.SetPtt(true).Wait()).Contains("avviato la trasmissione"), "FT-710: trasmissione non confermata, errore"); r.IgnoreTx = false;
        rig.SetPtt(true).Wait(); r.StuckTx = true; Tests.Check(Err(() => rig.SetPtt(false).Wait()).Contains("smesso di trasmettere"), "FT-710: PTT bloccato, errore"); r.StuckTx = false; rig.SetPtt(false).Wait(); Tests.Check(!r.Tx, "FT-710: PTT rilasciato al secondo tentativo");
        rig.SetSplit(7.0745).Wait(); Tests.Check(r.Split && r.B == 7074500 && r.ModeB == 'C', "FT-710: split con VFO B nello stesso modo"); rig.SetSplit(null).Wait(); Tests.Check(!r.Split, "FT-710: split tolto");
        using (var p = new SharedLinePtt(rig, false)) { p.Set(true); Tests.Check(r.Rts && !r.Dtr, "PTT su RTS della porta del CAT"); p.Set(false); Tests.Check(!r.Rts, "RTS rilasciato"); }
        rig.Power(false).Wait(); Tests.Check(!r.On && !rig.Connected && rig.Error == "Radio spenta", "FT-710: spegnimento"); rig.Power(true).Wait(); Tests.Check(r.On && Wait(() => rig.Connected, 8), "FT-710: accensione con doppio comando");
        r.Mute = true; Tests.Check(Wait(() => !rig.Connected && rig.Error.Length > 0, 6), "FT-710: radio muta, lo si dice"); r.Mute = false;
        Tests.Check(YaesuCat.Probe(b => r.Port(b)) is ("FT-710", 4800), "ricerca della radio: modello e velocità"); r.Mute = true; Tests.Check(YaesuCat.Probe(b => r.Port(b)) == null, "ricerca: nessuna risposta, nessuna radio");
    }

    /// <summary>Comandi della pagina Radio.</summary>
    public static void Panel()
    {
        var r = new FakeYaesu(); r.Refuse.Add("CO02"); using var rig = new RigClient(); rig.StartYaesu(b => r.Port(b), "COM7", 38400, 0.3); Tests.Check(Wait(() => rig.Connected, 5), "pagina Radio: collegata");
        var y = rig.Yaesu!; y.Panel(); Tests.Check(Wait(() => y.Panel().Count == YaesuCat.Controls.Length, 12), $"pagina Radio: letti tutti i comandi ({y.Panel().Count} di {YaesuCat.Controls.Length})");
        var v = y.Panel(); Tests.Check(v["agc"] == 4 && v["notchHz"] == 1500 && v["width"] == 20 && v["shift"] == 0 && v["pitch"] == 700 && v["scLevel"] == 5 && v["proc"] == 0 && v["scSpan"] == 6 && v["apfHz"] == 0, "pagina Radio: valori letti"); Tests.Check(v["apf"] == null, "pagina Radio: il comando rifiutato risulta non disponibile");
        bool all = true; foreach (var c in YaesuCat.Controls.Where(c => c.Id != "apf")) foreach (var x in new[] { c.Min, c.Max, Math.Round((c.Min + c.Max) / 2 / c.Scale) * c.Scale }) { double got = double.NaN; var e = Err(() => got = y.Set(c.Id, x)); if (got != x) { all = false; Tests.Check(false, $"pagina Radio: {c.Id} = {x}, ottenuto {got} {e}"); } }
        Tests.Check(all, "pagina Radio: ogni comando impostato a minimo, massimo e metà, e riletto");
        y.Set("shift", -340); y.Set("scMode", 11); y.Set("rit", 1); y.Set("xit", 0); y.Set("clar", -120); y.Set("proc", 1); Tests.Check(r.Set["IS0"] == "0-0340" && r.Set["SS06"] == "B0000" && r.Set["CF000"] == "10000" && r.Set["CF001"] == "-0120" && r.Set["PR0"] == "2", "pagina Radio: formato dei comandi");
        r.Set["PR0"] = "0"; Thread.Sleep(50); y.Set("proc", 1); Tests.Eq(r.Set["PR0"], "1", "pagina Radio: compressore con i codici 0/1"); Tests.Check(Err(() => y.Set("apf", 1)).Contains("non accetta"), "pagina Radio: errore per il comando rifiutato");
        Tests.Check(y.Set("meter", 0) == 0 && r.Set["MS"] == "2", "pagina Radio: misuratore a una cifra"); r.Set["MS"] = "50"; Tests.Check(y.Set("meter", 2) == 2 && r.Set["MS"] == "20", "pagina Radio: misuratore a due cifre");
        y.SetVfoFreq(true, 14074830); Tests.Check(r.B == 14074830 && r.A == 14074000, "pagina Radio: frequenza del VFO B"); y.SelectVfo(true); Tests.Check(r.OnB && Math.Abs(rig.FreqMHz - 14.07483) < 1e-9, "pagina Radio: ricezione sul VFO B"); y.SelectVfo(false);
        y.VfoCopy("SV"); Tests.Check(r.A == 14074830 && r.B == 14074000, "pagina Radio: scambio A/B"); y.VfoCopy("AB"); Tests.Check(r.B == 14074830, "pagina Radio: copia A in B"); y.SetSplitOn(true); Tests.Check(r.Split && rig.Split, "pagina Radio: split"); y.SetSplitOn(false);
        r.B = 21042300; r.SwapToggles = true; y.VfoCopy("SV"); Tests.Check(y.OnB && Math.Abs(rig.FreqMHz - 21.0423) < 1e-9, "pagina Radio: scambio A/B della FT-710, passa al VFO B"); y.VfoCopy("SV"); Tests.Check(!y.OnB && Math.Abs(rig.FreqMHz - 14.07483) < 1e-9, "pagina Radio: secondo scambio, torna al VFO A"); r.SwapToggles = false;
        y.Set("power", 50); r.MaxPower = 90; Tests.Check(Err(() => y.Set("power", 100)).Contains("90 W") && rig.Meters.PowerSet == 90, "pagina Radio: limite di potenza della radio spiegato"); r.MaxPower = 100; y.Set("power", 25);
        y.SelectBand("40m"); Tests.Check(rig.FreqMHz == 7.1 && rig.Mode == "LSB", "pagina Radio: tasto di banda"); y.StartTuner(); Tests.Eq(r.Tuned, 1, "pagina Radio: accordatore"); Thread.Sleep(550);
        r.TuneDead = true; var dead = ""; try { y.StartTuner(); } catch (Exception ex) { dead = ex.Message; } r.TuneDead = false; r.Tuned = 1; Tests.Check(dead.Contains("TUNE"), "pagina Radio: se l'accordo non parte lo si dice");
        Tests.Check(Backend.PowerForLog(true, 50, "100") == "50" && Backend.PowerForLog(false, 50, "100") == "100" && Backend.PowerForLog(true, null, " 100 ") == "100" && Backend.PowerForLog(true, 0, "") == "",
            "log: la potenza è quella impostata sulla radio, se collegata");
        var m = y.Memories(); Tests.Check(m.Count == 2 && m[0] is { No: 1, MHz: 14.195, Mode: "USB", Tag: "DX 20m" } && m[1].Mode == "CW", "pagina Radio: memorie: " + string.Join(", ", m));
        Thread.Sleep(5600); int n = r.Log.Count; Thread.Sleep(900); Tests.Check(r.Log.Count - n < 20, "pagina Radio: chiusa la pagina, la radio non viene più interrogata su tutto");
    }

    /// <summary>Trasmissione a pulsante premuto dalla pagina Radio.</summary>
    public static void Mox(string res)
    {
        var dir = Path.Combine(Path.GetTempPath(), "dxstation_mox_" + Guid.NewGuid().ToString("N")); var r = new FakeYaesu();
        try
        {
            using (var b = new Backend(dir, res) { CatPort = (_, baud) => r.Port(baud) })
            {
                JsonNode? Do(string c, string a = "{}") => JsonNode.Parse(System.Text.Json.JsonSerializer.Serialize(b.Handle(c, JsonNode.Parse(a)).Result, Backend.Json));
                Do("settings.save", """{"settings":{"callsign":"IK1ABC","grid":"JN45","rig":{"enabled":true,"type":"yaesu","serial":"COM7","baud":38400,"poll":0.3}}}"""); Tests.Check(Wait(() => Do("rig.status")!["connected"]!.GetValue<bool>(), 5), "PTT a mano: radio collegata");
                Do("rig.mox", """{"on":true}"""); Tests.Check(r.Tx, "PTT a mano: in trasmissione"); for (int i = 0; i < 5; i++) { Thread.Sleep(400); Do("rig.mox", """{"keep":true}"""); } Tests.Check(r.Tx, "PTT a mano: resta finché la pagina conferma");
                Tests.Check(Err(() => Do("rig.mode", """{"mode":"LSB"}""")).Contains("Ferma prima"), "PTT a mano: niente cambi in trasmissione"); Tests.Check(Wait(() => !r.Tx, 3), "PTT a mano: se la pagina tace la trasmissione finisce");
                Do("rig.mox", """{"on":true}"""); Do("rig.mox", """{"on":false}"""); Tests.Check(!r.Tx, "PTT a mano: rilascio"); Do("rig.mox", """{"keep":true}"""); Thread.Sleep(100); Tests.Check(!r.Tx, "PTT a mano: una conferma in ritardo non rimette in trasmissione"); Do("rig.mox", """{"on":true}"""); b.PanicStop(); Tests.Check(!r.Tx, "PTT a mano: arresto alla chiusura");
                r.A = 15000000; Tests.Check(Wait(() => Math.Abs(Do("rig.status")!["freq"]!.GetValue<double>() - 15) < 1e-6, 3) && Err(() => Do("rig.mox", """{"on":true}""")).Contains("fuori dalle bande") && Err(() => Do("rig.tuner")).Contains("fuori dalle bande") && !r.Tx && r.Tuned == 0, "PTT e accordatore bloccati fuori banda");
                r.A = 14200000; r.B = 15000000; r.Split = true; Tests.Check(Err(() => Do("rig.mox", """{"on":true}""")).Contains("fuori dalle bande") && !r.Tx, "PTT a mano: con lo split conta la frequenza dell'altro VFO"); r.Split = false;
                Do("rig.mode", """{"mode":"LSB"}"""); var p = Do("rig.recall", """{"mhz":7.03,"mode":"CW"}""")!; Tests.Check(r.A == 7030000 && r.ModeA == '3' && p["full"]!.GetValue<bool>(), "memoria richiamata");
            }
        }
        finally { Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); try { Directory.Delete(dir, true); } catch { } }
    }

    /// <summary>Legge un datagramma IPFIX usando i modelli che contiene (o quelli già ricevuti).</summary>
    public static List<Dictionary<int, string>> Ipfix(byte[] d, Dictionary<int, List<(int Id, int Len)>> tpl, out uint seq)
    {
        int U16(int i) => BinaryPrimitives.ReadUInt16BigEndian(d.AsSpan(i)); seq = BinaryPrimitives.ReadUInt32BigEndian(d.AsSpan(8)); var o = new List<Dictionary<int, string>>();
        if (U16(0) != 10 || U16(2) != d.Length) throw new Exception("intestazione");
        for (int p = 16; p < d.Length;)
        {
            int id = U16(p), len = U16(p + 2), end = p + len, q = p + 4; if (len < 4 || end > d.Length) throw new Exception("lunghezza");
            if (id is 2 or 3)
            {
                int t = U16(q), n = U16(q + 2); q += id == 3 ? 6 : 4; var f = new List<(int, int)>();
                for (int i = 0; i < n; i++) { int a = U16(q), l = U16(q + 2); q += 4; if ((a & 0x8000) != 0) { if (BinaryPrimitives.ReadUInt32BigEndian(d.AsSpan(q)) != 30351) throw new Exception("ente"); q += 4; } f.Add((a & 0x7FFF, l)); }
                tpl[t] = f;
            }
            else while (end - q > 3)
            {
                var rec = new Dictionary<int, string>();
                foreach (var (a, l0) in tpl[id])
                    if (l0 == 0xFFFF) { int l = d[q++]; rec[a] = Encoding.UTF8.GetString(d, q, l); q += l; }
                    else { long v = 0; for (int i = 0; i < l0; i++) v = v << 8 | d[q++]; rec[a] = (a == 6 ? (sbyte)v : v).ToString(); }
                o.Add(rec);
            }
            p = end;
        }
        return o;
    }

    public static void Psk()
    {
        // il lettore si prova prima sull'esempio pubblicato da PSK Reporter
        var ex = Convert.FromHexString(("000A00AC 47953272 00000001 00000000 00030024 99920003 0001 8002FFFF0000768F 8004FFFF0000768F 8008FFFF0000768F 0000 0002002C 99930005 8001FFFF0000768F 800500040000768F 800AFFFF0000768F 800B00010000768F 00960004" +
            "99920020 044E314451 06464E3432686E 0D486F6D65627265772076352E36 0000 9993002C 044E314451 00D6B327 0350534B 01 47953254 064B42314D4258 00D6B4CB 0350534B 01 47953268 0000").Replace(" ", ""));
        var e = Ipfix(ex, new(), out _); Tests.Check(e.Count == 3 && e[0][8] == "Homebrew v5.6" && e[2][1] == "KB1MBX" && e[2][5] == "14070987" && e[1][150] == "1200960084", "PSK Reporter: esempio ufficiale letto");
        using var srv = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0)); srv.Client.ReceiveTimeout = 4000; int port = ((IPEndPoint)srv.Client.LocalEndPoint!).Port;
        using var p = new PskReporter("127.0.0.1", port, 600); var t = new DateTime(2026, 12, 20, 10, 0, 0, DateTimeKind.Utc);
        Tests.Check(!p.Add(new PskSpot("K1ABC", "FN42", 14075234, -12, "FT8", t)), "PSK Reporter: senza nominativo e locatore non si accoda"); p.SetStation("ik1abc", "JN45ol", "Dipolo");
        Tests.Check(p.Add(new PskSpot("K1ABC", "FN42", 14075234, -12, "FT8", t)) && p.Add(new PskSpot("JA1XYZ", "", 14074500, 3, "FT4", t)), "PSK Reporter: stazioni in coda");
        Tests.Check(!p.Add(new PskSpot("K1ABC", "FN42", 14075200, -9, "FT8", t.AddMinutes(30))), "PSK Reporter: la stessa stazione una volta all'ora"); Tests.Check(!p.Add(new PskSpot("JA1XYZ", "", 7074500, 3, "FT8", t.AddMinutes(3))) && p.Add(new PskSpot("JA1XYZ", "", 7074500, 3, "FT8", t.AddMinutes(6))), "PSK Reporter: nuova banda dopo cinque minuti");
        Tests.Check(!p.Add(new PskSpot("IK1ABC", "JN45", 14075234, 0, "FT8", t)), "PSK Reporter: mai sé stessi");
        p.Flush(); var tpl = new Dictionary<int, List<(int, int)>>(); IPEndPoint? f1 = null, f2 = null; var r = Ipfix(srv.Receive(ref f1), tpl, out var s1);
        Tests.Check(r.Count == 4 && r[0][2] == "IK1ABC" && r[0][4] == "JN45ol" && r[0][8].StartsWith("DxStation ") && r[0][9] == "Dipolo", "PSK Reporter: dati della stazione");
        Tests.Eq($"{r[1][1]} {r[1][3]} {r[1][5]} {r[1][6]} {r[1][10]} {r[1][11]} {r[1][150]}", $"K1ABC FN42 14075234 -12 FT8 1 {(t - DateTime.UnixEpoch).TotalSeconds}", "PSK Reporter: rapporto di ricezione");
        for (int i = 0; i < 3; i++) { p.Add(new PskSpot($"K{i}AA", "", 14075000, 0, "FT8", t)); p.Flush(); }
        byte[] last = []; uint s4 = 0; for (int i = 0; i < 3; i++) { last = srv.Receive(ref f2); r = Ipfix(last, tpl, out s4); }
        Tests.Check(s1 == 0 && s4 == 5 && f1!.Port == f2!.Port && BinaryPrimitives.ReadUInt16BigEndian(last.AsSpan(16)) == 0x9992, "PSK Reporter: numerazione, stessa porta, modelli solo nei primi tre pacchetti");
        for (int i = 0; i < 44; i++) p.Add(new PskSpot($"W{i % 10}AB{(char)('A' + i / 10)}", "FN31", 14075000, 0, "FT8", t)); Tests.Check(srv.Available == 0, "PSK Reporter: senza pacchetto pieno si aspetta"); p.Add(new PskSpot("W9ZZZ", "FN31", 14075000, 0, "FT8", t));
        var big = srv.Receive(ref f2); Tests.Check(big.Length <= 1300 && Ipfix(big, tpl, out _).Count == 46, $"PSK Reporter: pacchetto pieno inviato subito ({big.Length} byte)");
    }

    public static void Audio()
    {
        Tests.Eq(string.Concat(CwId.Units("IK1").Select(b => b ? '1' : '0')), "1010" + "00" + "1110101110" + "00" + "10111011101110" + "1110", "CW: punti e linee"); var x = CwId.Audio("IK1ABC", 1500, 48000);
        Tests.Check(x.Max() <= 1 && x.Max() > 0.95 && Math.Abs(x.Length / 48000.0 - CwId.Units("IK1ABC").Count * 0.048) < 0.01, $"CW: nominativo in {x.Length / 48000.0:0.0} s");
        Tests.Check(Geo.InBand(7.074, 50e-6, 2) && !Geo.InBand(7.25, 50e-6, 1) && Geo.InBand(7.25, 50e-6, 2) && !Geo.InBand(14.34998, 50e-6, 0) && Geo.BandLimits("4m", 2) == null, "limiti di banda per regione IARU");
        Tests.Check(Backend.PassFilter("CQ K1ABC FN42", true, false, "cq", "") && !Backend.PassFilter("K1ABC IK1ABC -10", false, true, "cq", "") && !Backend.PassFilter("CQ TEST K1ABC FN42", true, true, "all", "pota, test") && !Backend.PassFilter("CQ K1ABC FN42", true, false, "new", ""), "filtri sui messaggi inviati via UDP");
    }

    public static void Jtdx()
    {
        var t = DateTime.UtcNow; Sequencer New() { var q = new Sequencer(new CallHashes()); q.SetStation("IK1ABC", "JN45ol"); return q; }
        string Tx(Sequencer q) { var m = q.Next(); if (m != null) q.Sent(q.Step, t); return m ?? "-"; }
        var s = New(); s.Prepare("k1xyz", "fn42", -7); Tests.Check(s.Step == TxStep.None && s.Next() == null, "DX scritto a mano: preparato, non trasmette"); s.SetStep(TxStep.Report); Tests.Eq(Tx(s), "K1XYZ IK1ABC -07", "DX scritto a mano: rapporto");
        Tests.Check(s.Start == t, "ora di inizio presa dalla prima trasmissione"); s.Prepare("K1XYZ", "FN42", -3); Tests.Eq(s.MessageFor(TxStep.RReport), "K1XYZ IK1ABC R-03", "rapporto corretto a QSO in corso"); Tests.Check(Err(() => s.Prepare("W1AW", "", 0)).Contains("QSO in corso"), "altra stazione rifiutata a QSO in corso"); Tests.Eq(s.DxCall, "K1XYZ", "il QSO in corso non cambia");
        Tests.Check(Err(() => New().Prepare("CIAO", "", 0)).Length > 0 && Err(() => New().Prepare("K1XYZ", "ZZ99", 0)).Contains("Locatore") && Err(() => New().Prepare("IK1ABC", "", 0)).Contains("tuo"), "DX non validi rifiutati");
        s = New(); var logged = new List<FtxQso>(); s.Completed += logged.Add; s.SkipTx1 = true; s.UseRrr = true; s.Call("CQ K1XYZ FN42", "K1XYZ", -5, t); Tests.Eq(Tx(s), "K1XYZ IK1ABC -05", "Salta Tx1: subito il rapporto"); s.OnDecode("IK1ABC K1XYZ R-12", -5, t); Tests.Eq(Tx(s), "K1XYZ IK1ABC RRR", "conferma con RRR"); Tests.Check(logged.Count == 1 && logged[0].Rcvd == "-12", "QSO con RRR registrato");
        s = New(); s.SkipTx1 = true; s.Call("CQ K1XYZ FN42", "K1XYZ", -5, t); Tx(s); s.OnDecode("W1AW K1XYZ -10", -5, t); Tests.Eq(Tx(s), "K1XYZ IK1ABC -05", "Salta Tx1: se risponde a un altro si continua a chiamare");
        s = New(); s.Ignore = c => c == "K1XYZ"; s.Cq(); s.OnDecode("IK1ABC K1XYZ FN42", -5, t); Tests.Eq(s.Step, TxStep.Cq, "già collegato ignorato durante il CQ"); s.OnDecode("IK1ABC W1AW FN31", -5, t); Tests.Eq(s.DxCall, "W1AW", "stazione nuova accettata");
    }

    /// <summary>Tutto insieme: motore con FT-710 simulato, split, livelli, log con conferma, spot e uscite verso altri programmi (solo su questo PC).</summary>
    public static async Task Full(string resDir)
    {
        var dir = Path.Combine(Path.GetTempPath(), "dxstation_st_" + Guid.NewGuid().ToString("N"));
        try
        {
            using var psk = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0)); using var gt = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0)); using var adif = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0)); var tcp = new TcpListener(IPAddress.Loopback, 0); tcp.Start();
            static int Pt(UdpClient u) => ((IPEndPoint)u.Client.LocalEndPoint!).Port;
            var got = new List<WsjtxMessage>(); IPEndPoint? back = null; _ = Task.Run(async () => { try { while (true) { var d = await gt.ReceiveAsync(); back = d.RemoteEndPoint; if (WsjtxProtocol.Parse(d.Buffer) is { } m) lock (got) got.Add(m); } } catch { } });
            string tcpText = ""; _ = Task.Run(async () => { try { while (true) { using var c = await tcp.AcceptTcpClientAsync(); using var sr = new StreamReader(c.GetStream()); tcpText += await sr.ReadToEndAsync(); } } catch { } });
            var web = new HttpListener(); int wp = 18000 + Random.Shared.Next(2000); web.Prefixes.Add($"http://127.0.0.1:{wp}/"); web.Start(); string query = ""; _ = Task.Run(async () => { try { var c = await web.GetContextAsync(); query = c.Request.Url!.Query; c.Response.Close(); } catch { } });

            var r = new FakeYaesu(); var air = new Air(-6, 0.05); var me = new Air.Station("io") { Ptt = true }; using var robot = new AirStation(air, "K1XYZ", "FN42", FtxMode.Ft2, 1700);
            using var be = new Backend(dir, resDir) { AudioSource = (_, _) => air.Source(me), AudioSink = _ => air.Sink(me), CatPort = (_, b) => r.Port(b), PskTarget = ("127.0.0.1", Pt(psk), 600), SpotUrl = $"http://127.0.0.1:{wp}/spot" };
            var ev = new List<string>(); be.Event += (n, d) => { lock (ev) ev.Add(n); };
            async Task<JsonNode> J(string c, string a = "{}") => JsonNode.Parse(System.Text.Json.JsonSerializer.Serialize(await be.Handle(c, JsonNode.Parse(a)), Backend.Json))!;
            string Why(string c, string a = "{}") => Err(() => be.Handle(c, JsonNode.Parse(a)).Wait());
            await J("settings.save", $$"""
            {"settings":{"callsign":"IK1ABC","grid":"JN45ol","power":"50","ui":{"region":1},"psk":{"send":true},"spot":{"via":"dxsummit","confirmed":false},
            "log":{"how":"ask","reports":true,"distance":true,"clearDx":true},"rx":{"allTxt":"decoded","saveWav":"decoded","restoreDial":true,"mode":"FT2","dial":14.084},"rig":{"enabled":true,"type":"yaesu","serial":"COM7","poll":0.3,"mode":"data","split":"fake"},
            "out":{"enabled":true,"port":{{Pt(gt)}},"accept":true,"adif":true,"tcp":true,"tcpPort":{{((IPEndPoint)tcp.LocalEndpoint).Port}},"udp2":true,"udp2Port":{{Pt(adif)}}} } }
            """);
            var st = await J("rig.test"); Tests.Eq(st["model"]!.ToString(), "FT-710", "prova del CAT"); await J("rx.start"); Tests.Check(Wait(() => r.A == 14084000 && r.ModeA == 'C', 4), "all'avvio: ultima frequenza e modo DATA-U");
            // ascolto dalla pagina Radio e ricezione FT8: uno spegne l'altro
            int Count(string n) { lock (ev) return ev.Count(x => x == n); }
            var li = await J("rx.listen", """{"on":true}"""); Tests.Check(li["running"]!.ToString() == "true" && li["ft8"]!.ToString() == "false" && (await J("rx.status"))["running"]!.ToString() == "false", "l'ascolto radio spegne la ricezione FT8");
            int n0 = Count("listen.line"); Tests.Check(Wait(() => Count("listen.line") > n0, 4), "ascolto radio: arriva il waterfall"); int f0 = Count("rx.line"); Thread.Sleep(300); Tests.Eq(Count("rx.line"), f0, "in ascolto radio il waterfall FT8 è fermo"); Tests.Check(Why("tx.cq").Length > 0, "in ascolto radio non si chiama CQ in FT8");
            await J("rx.start"); Tests.Check((await J("rx.status"))["running"]!.ToString() == "true" && (await J("rx.listen"))["running"]!.ToString() == "false", "la ricezione FT8 spegne l'ascolto radio");
            int opened = r.Opened; await J("settings.save", """{"settings":{"antenna":"Dipolo"}}"""); Tests.Eq(r.Opened, opened, "salvare altre impostazioni non riapre la porta del CAT");
            await J("tx.set", """{"device":"x","ptt":"cat","level":90,"memTx":true,"memTune":true}""");
            // livelli per banda e modo
            await J("rx.set", """{"dial":7.052}"""); await J("tx.set", """{"level":40}"""); await J("rx.set", """{"dial":14.084}"""); Tests.Eq((await J("tx.status"))["level"]!.ToString(), "90", "livello ricordato per banda"); await J("rx.set", """{"dial":7.15}"""); Tests.Eq((await J("tx.status"))["level"]!.ToString(), "40", "livello ricordato sull'altra banda");
            await J("rx.set", """{"dial":7.25}"""); Tests.Check(Why("tx.cq").Contains("fuori dalle bande"), "regione 1: 7,250 MHz vietato"); await J("rx.set", """{"dial":14.084}""");
            await J("tx.set", """{"freq":2300}"""); await J("rig.ptt"); Tests.Check(r.Tx && r.OnAir[^1] == (14084500, 'C'), "split Fake It: dial spostato di 500 Hz"); Tests.Eq((await J("rx.status"))["dial"]!.ToString(), "14.084", "durante la trasmissione resta indicata la frequenza di ricezione");
            await J("tx.stop"); Tests.Check(!r.Tx && r.A == 14084000, "dopo la trasmissione il dial torna a posto"); await J("rig.ptt"); Tests.Check(Wait(() => !r.Tx, 5) && Wait(() => r.A == 14084000, 2), "la prova del PTT finisce da sola");
            // radio che a ogni banda richiama il suo modo e cambiando modo si sposta
            r.BandMemory = true; bool ok = true; foreach (var (d, hz) in new[] { ("7.052", 7052000L), ("3.578", 3578000L), ("14.084", 14084000L) }) { await J("rx.set", "{\"dial\":" + d + "}"); Thread.Sleep(200); ok &= r.A == hz && r.ModeA == 'C'; }
            Tests.Check(ok, "scelta della banda: radio in DATA-U sulla frequenza esatta"); r.ModeA = '2'; await Task.Delay(700); await J("rig.ptt"); Tests.Check(r.OnAir[^1] == (14084500, 'C'), "radio lasciata in USB: prima di trasmettere torna in DATA-U senza spostarsi"); await J("tx.stop"); Tests.Check(r.A == 14084000, "e il dial resta quello"); r.BandMemory = false;
            await J("rig.vfo", """{"op":"split"}"""); Tests.Check(r.Split, "split acceso dalla pagina Radio"); await J("rig.ptt"); Tests.Check(r.Tx && !r.Split && r.OnAir[^1] == (14084500, 'C'), "FT8: uno split rimasto acceso si toglie prima di trasmettere"); await J("tx.stop");
            // chiamata richiesta da un altro programma, QSO completo, conferma a mano
            Thread.Sleep((int)(FtxMode.Ft2.Slot * 1000) + 100); // un intervallo intero con il dial fermo: prima, giustamente, non si segnala a PSK Reporter
            robot.Tx.CallCq(); WsjtxMessage? cq = null; Wait(() => { lock (got) cq = got.FirstOrDefault(m => m.Type == 2 && m.Message == "CQ K1XYZ FN42"); return cq != null; }, 20); Tests.Check(cq != null, "decodifiche inviate agli altri programmi");
            if (cq == null) return;
            lock (got) Tests.Check(got.Any(m => m.Type == 0) && got.Any(m => m.Type == 1 && m.DialFreq == 14084000 && m.Mode == "FT2" && m.DeCall == "IK1ABC"), "stato inviato agli altri programmi");
            var rep = WsjtxProtocol.BuildReply("DxStation", cq); await gt.SendAsync(rep, rep.Length, back!); Tests.Check(Wait(() => J("tx.status").Result["armed"]!.ToString() == "true", 3), "Reply ricevuto: DxStation chiama la stazione");
            Wait(() => J("pending.list").Result.AsArray().Count > 0, 45); var pend = (await J("pending.list")).AsArray(); Tests.Check(pend.Count == 1 && (await J("qso.list"))["rows"]!.AsArray().Count == 0, "QSO in attesa di conferma, non ancora nel log");
            if (pend.Count != 1) return;
            var q = pend[0]!.AsObject(); Tests.Check(q["comment"]!.ToString().StartsWith("FT2  Sent: ") && q["comment"]!.ToString().Contains("Distance: 6"), "rapporti e distanza nel commento"); Tests.Check(q["freq"]!.ToString().StartsWith("14.0857") || q["freq"]!.ToString().StartsWith("14.0856"), "frequenza a log non toccata dallo split (" + q["freq"] + ")");
            var key = q["call"]!.ToString() + q["qso_date"] + q["time_on"]; q["name"] = "Bob"; await J("pending.ok", new JsonObject { ["key"] = key, ["qso"] = q.DeepClone() }.ToJsonString());
            var rows = (await J("qso.list"))["rows"]!.AsArray(); Tests.Check(rows.Count == 1 && rows[0]!["name"]!.ToString() == "Bob" && (await J("pending.list")).AsArray().Count == 0, "QSO confermato e salvato"); Tests.Check(Why("pending.ok", "{\"key\":\"" + key + "\"}").Contains("già stato"), "conferma ripetuta rifiutata");
            Tests.Check(Wait(() => { lock (got) return got.Any(m => m.Type == 5 && m.DxCall == "K1XYZ") && got.Any(m => m.Type == 12 && m.AdifText.Contains("<CALL:5>K1XYZ")); }, 4), "QSO e ADIF inviati via UDP");
            var sec = adif.ReceiveAsync(); Tests.Check(sec.Wait(4000) && Encoding.UTF8.GetString(sec.Result.Buffer).Contains("<CALL:5>K1XYZ"), "ADIF al server UDP secondario"); Tests.Check(Wait(() => tcpText.StartsWith("<command:3>Log <parameters:") && tcpText.Contains("<CALL:5>K1XYZ") && tcpText.EndsWith("<EOR>"), 4), "ADIF al server TCP");
            Tests.Check(Wait(() => J("tx.status").Result is var s && s["armed"]!.ToString() == "false" && s["dx"]!.ToString() == "", 15), "stazione chiamata cancellata dopo il QSO"); Tests.Check(r.OnAir.All(o => o.Mode == 'C' && Math.Abs(o.Hz - 14084000) <= 500) && r.A == 14084000, "tutte le trasmissioni in DATA-U e dial a posto");
            await J("tx.cq"); var halt = new WsjtxProtocol.Writer(8, "DxStation").Bool(false).ToArray(); await gt.SendAsync(halt, halt.Length, back!); Tests.Check(Wait(() => J("tx.status").Result["armed"]!.ToString() == "false", 3), "Halt Tx da un altro programma");
            await J("spot.send", """{"call":"k1xyz","khz":14085.7,"info":"FT2 -10 dB"}"""); Tests.Eq(query, "?callSign=IK1ABC&dxCallSign=K1XYZ&frequency=14085.7&info=FT2%20-10%20dB", "spot a DXSummit (server di prova)");
            await J("settings.save", """{"settings":{"psk":{"send":false}}}"""); var pr = psk.ReceiveAsync(); string seen = pr.Wait(3000) ? string.Join(" / ", Ipfix(pr.Result.Buffer, new(), out _).Skip(1).Select(x => string.Join(",", x))) : "niente"; Tests.Check(pr.IsCompleted && Ipfix(pr.Result.Buffer, new(), out _) is var all0 && all0.Skip(1).Where(x => x[1] == "K1XYZ").ToList() is { Count: 1 } rec && rec[0][3] == "FN42" && rec[0][10] == "FT2" && rec[0][5].StartsWith("140857") | rec[0][5].StartsWith("140856"), "PSK Reporter: stazione ricevuta segnalata una volta sola (" + seen + ")");
            var all = File.ReadAllText(Path.Combine(dir, "ALL.TXT")); Tests.Check(all.Contains(" Rx FT2 ") && all.Contains("CQ K1XYZ FN42") && all.Contains(" Tx FT2 ") && all.Contains("QSO logged: K1XYZ"), "ALL.TXT"); Tests.Check(Directory.GetFiles(Path.Combine(dir, "wav"), "*_FT2_20m.wav").Length > 0, "audio salvato in WAV");
            tcp.Stop(); web.Stop();
        }
        catch (Exception ex) { Tests.Check(false, "prova della stazione: " + ex); }
        finally { try { Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); Directory.Delete(dir, true); } catch { } }
    }
}
