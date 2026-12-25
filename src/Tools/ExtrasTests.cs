using System.Text.Json.Nodes;
using DxStation.Core;
using DxStation.Core.Digital;

/// <summary>Contest, registratore dei QSO, messaggi vocali, propagazione, QSL mancanti, ROS e copia di sicurezza completa.</summary>
static class ExtrasTests
{
    public static void Wav()
    {
        var x = Enumerable.Range(0, 24000).Select(i => (float)(0.5 * Math.Sin(2 * Math.PI * 700 * i / 48000.0))).ToArray();
        var (y, rate) = DxStation.Core.Wav.Read(DxStation.Core.Wav.Write(x, 48000)); Tests.Check(rate == 48000 && y.Length == x.Length && Math.Abs(y[1234] - x[1234]) < 1e-3, "WAV: scrittura e lettura");
        var z = DxStation.Core.Wav.Resample(y, 48000, 12000); Tests.Check(Math.Abs(z.Length - 6000) <= 1 && z.Max() > 0.45, $"WAV: ricampionamento a 12 kHz ({z.Length})");
        var pad = new float[30000]; Array.Copy(z, 0, pad, 12000, z.Length); var t = DxStation.Core.Wav.Tidy(pad, 12000);
        Tests.Check(t.Length < 9000 && Math.Abs(t.Max(Math.Abs) - 0.9) < 0.02, $"WAV: silenzio tolto e volume regolato ({t.Length})");
        Tests.Check(StationTests.Err(() => DxStation.Core.Wav.Tidy(new float[12000], 12000)).Contains("muta"), "WAV: registrazione muta rifiutata");
    }

    private sealed class Sink : IAudioSink
    {
        public static int Plays; public static float LastGain; public static int Samples; public int Rate => 48000; public event Action<string>? Failed { add { } remove { } }
        public void Play(float[] x, double at, Func<float> gain) { Plays++; Samples = x.Length; LastGain = gain(); }
        public void Dispose() { }
    }

    public static void Run(string res)
    {
        var dir = Path.Combine(Path.GetTempPath(), "dxstation_extra_" + Guid.NewGuid().ToString("N")); var cloud = Path.Combine(dir + "_cloud"); Directory.CreateDirectory(dir); Directory.CreateDirectory(cloud);
        var r = new FakeYaesu { A = 14200000, ModeA = '2' };
        var tone = Enumerable.Range(0, 12000 * 4).Select(i => (float)(0.3 * Math.Sin(2 * Math.PI * 800 * i / 12000.0))).ToArray();
        // ROS abituale di 20 m nei giorni scorsi: 1,5
        using (var db = new Db(Path.Combine(dir, "dxstation.db"))) for (int d = 1; d <= 4; d++) for (int k = 0; k < 3; k++) db.AddSwr(DateTime.UtcNow.AddDays(-d).AddMinutes(k), "20m", 1.5, 25);
        // propagazione verso il Giappone: 20 m forte alle 8 UTC, 40 m alle 20; un altro paese non deve contare
        using (var db = new Db(Path.Combine(dir, "dxstation.db")))
        {
            var day = DateTime.UtcNow.AddDays(-2).ToString("yyyyMMdd"); var old = DateTime.UtcNow.AddDays(-60).ToString("yyyyMMdd");
            db.AddProp(new Dictionary<(string, int, string, string, string), int> { [(day, 8, "20m", "339", "rx")] = 9, [(day, 7, "20m", "339", "spot")] = 2, [(day, 20, "40m", "339", "psk")] = 4, [(day, 12, "20m", "150", "rx")] = 50, [(old, 3, "15m", "339", "rx")] = 40 });
        }
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try
        {
            long id1, id2;
            using (var b = new Backend(dir, res) { CatPort = (_, baud) => r.Port(baud), AudioSink = _ => new Sink(), AudioSource = (_, _) => new CwTests.Loop(tone) })
            {
                JsonNode Do(string c, string a = "{}") => JsonNode.Parse(System.Text.Json.JsonSerializer.Serialize(b.Handle(c, JsonNode.Parse(a)).GetAwaiter().GetResult(), Backend.Json))!; string Why(string c, string a = "{}") => StationTests.Err(() => Do(c, a));
                var toasts = new List<string>(); b.Event += (n, d) => { if (n == "toast") lock (toasts) toasts.Add(System.Text.Json.JsonSerializer.Serialize(d, Backend.Json)); };
                Do("settings.save", """{"settings":{"callsign":"IK1ABC","grid":"JN45","rig":{"enabled":true,"type":"yaesu","serial":"COM7","baud":38400,"poll":0.2},"tx":{"device":"x","ptt":"cat","delay":50}}}""");
                Tests.Check(CwTests.Wait(() => Do("rig.status")["connected"]!.GetValue<bool>(), 5), "extra: radio collegata");

                // ---------- contest ----------
                var st = Do("contest.set", """{"on":true,"name":"TEST-SSB","start":7,"exch":"MI","call":"DL1AA","band":"20m","mode":"SSB"}""");
                Tests.Check(st["on"]!.GetValue<bool>() && st["next"]!.GetValue<int>() == 7 && !st["dupe"]!.GetValue<bool>(), "contest: primo numero");
                var q = """{"call":"DL1AA","qso_date":"20261224","time_on":"120000","band":"20m","freq":"14.2","mode":"SSB","rst_sent":"59","rst_rcvd":"59","contest_id":"TEST-SSB","stx":"7","srx":"12"}""";

                // ---------- registratore: l'audio ascoltato finisce nel file del QSO ----------
                Do("rx.listen", """{"on":true}"""); Thread.Sleep(3200);
                id1 = Do("qso.save", "{\"qso\":" + q + ",\"rec\":\"true\",\"recFrom\":\"" + (DateTimeOffset.UtcNow.ToUnixTimeSeconds() - 2) + "\"}")["id"]!.GetValue<long>();
                Tests.Check(CwTests.Wait(() => Do("rec.has", "{\"ids\":[\"" + id1 + "\"]}").AsArray().Count == 1, 3), "registratore: QSO in fonia registrato");
                var wav = Convert.FromBase64String(Do("rec.get", "{\"id\":" + id1 + "}")["data"]!.ToString()); var (ra, rr) = DxStation.Core.Wav.Read(wav);
                Tests.Check(rr == 12000 && ra.Length >= 12000 * 2 && ra.Length <= 12000 * 20 && ra.Max() > 0.2, $"registratore: audio giusto ({ra.Length / 12000.0:0.0} s)");
                st = Do("contest.state", """{"call":"DL1AA","band":"20m","mode":"SSB"}"""); Tests.Check(st["next"]!.GetValue<int>() == 8 && st["dupe"]!.GetValue<bool>() && st["count"]!.GetValue<int>() == 1, "contest: numero successivo e doppio riconosciuto");
                Tests.Check(!Do("contest.state", """{"call":"DL1AA","band":"40m","mode":"SSB"}""")["dupe"]!.GetValue<bool>(), "contest: su un'altra banda non è doppio");
                id2 = Do("qso.save", """{"qso":{"call":"JA1XX","qso_date":"20261224","time_on":"121000","band":"20m","freq":"14.03","mode":"FT8"},"rec":"true"}""")["id"]!.GetValue<long>();
                Thread.Sleep(300); Tests.Check(Do("rec.has", "{\"ids\":[\"" + id2 + "\"]}").AsArray().Count == 0, "registratore: in FT8 non registra");
                Do("qso.delete", "{\"ids\":[" + id1 + "]}"); Tests.Check(Do("rec.has", "{\"ids\":[\"" + id1 + "\"]}").AsArray().Count == 0, "registratore: cancellato il QSO, cancellata la registrazione");
                Do("rx.listen", """{"on":false}""");

                // ---------- messaggi vocali ----------
                Tests.Check(Why("voice.play", """{"slot":1}""").Contains("non è ancora registrato"), "voce: messaggio vuoto rifiutato");
                var msg = new float[12000 * 3]; for (int i = 6000; i < 30000; i++) msg[i] = (float)(0.4 * Math.Sin(2 * Math.PI * 500 * i / 12000.0));
                var v = Do("voice.upload", "{\"slot\":1,\"data\":\"" + Convert.ToBase64String(DxStation.Core.Wav.Write(msg, 12000)) + "\"}");
                Tests.Check(v["slots"]![0]!["has"]!.GetValue<bool>() && v["slots"]![0]!["seconds"]!.GetValue<double>() is > 1.8 and < 2.2, "voce: messaggio salvato e ripulito dal silenzio");
                Do("voice.set", """{"level":50}"""); r.SwrRaw = 126; // ROS 3
                Do("voice.play", """{"slot":1}"""); Tests.Check(CwTests.Wait(() => r.Tx, 1) && Sink.Plays == 1 && Sink.Samples > 48000 * 1.8 && Math.Abs(Sink.LastGain - Math.Pow(0.5, 1.5)) < 0.01, "voce: in onda con il PTT del CAT");
                Tests.Check(Why("rig.setFreq", """{"mhz":14.25}""").Length > 0 && Why("cw.send", """{"text":"E"}""").Length > 0, "voce: in trasmissione niente cambi di frequenza o CW");
                Tests.Check(CwTests.Wait(() => !r.Tx && !Do("voice.status")["on"]!.GetValue<bool>(), 5), "voce: a fine messaggio torna in ricezione");
                // ---------- ROS: 3 contro l'abituale 1,5 ----------
                Tests.Check(CwTests.Wait(() => { lock (toasts) return toasts.Any(t => t.Contains("ROS") && t.Contains("20m")); }, 3), "ROS: avviso quando cambia rispetto ai giorni scorsi");
                var sw = Do("swr.status")["bands"]!.AsArray().First(x => x!["band"]!.ToString() == "20m")!; Tests.Check(sw["warn"]!.GetValue<bool>() && Math.Abs(sw["ref"]!.GetValue<double>() - 1.5) < 0.05 && sw["swr"]!.GetValue<double>() > 2.5, "ROS: misura e valore abituale per banda");
                Do("voice.play", """{"slot":1}"""); CwTests.Wait(() => r.Tx, 1); Do("voice.stop"); Tests.Check(CwTests.Wait(() => !r.Tx, 1), "voce: fermata a metà");
                r.ModeA = '3'; CwTests.Wait(() => Do("rig.status")["mode"]!.ToString() == "CW", 3); Tests.Check(Why("voice.play", """{"slot":1}""").Contains("fonia"), "voce: rifiutata in CW");

                // ---------- propagazione ----------
                var pr = Do("prop.query", """{"target":"JA1ABC","days":30}"""); var b20 = pr["bands"]!.AsArray().First(x => x!["band"]!.ToString() == "20m")!; var b15 = pr["bands"]!.AsArray().First(x => x!["band"]!.ToString() == "15m")!;
                Tests.Check(pr["entity"]!["dxcc"]!.GetValue<int>() == 339 && b20["best"]!.AsArray().Select(x => x!.GetValue<int>()).First() == 8 && b20["cells"]![12]!.GetValue<double>() == 0 && b15["total"]!.GetValue<double>() == 0 && pr["sources"]!["psk"]!.GetValue<long>() == 4,
                    "propagazione: ore migliori per banda verso il paese, solo nei giorni scelti"); Tests.Check(StationTests.Err(() => Do("prop.query", """{"target":"QQQ"}""")).Length > 0, "propagazione: prefisso sconosciuto");

                // ---------- QSL mancanti ----------
                var m = Do("awards.missing", """{"award":"DXCC"}"""); Tests.Check(m["refs"]!.AsArray().Any(x => x!["qsos"]!.AsArray().Any(y => y!["call"]!.ToString() == "JA1XX" && y["lotw"]!.ToString() == "")), "QSL mancanti: il QSO non confermato è nella lista");

                // ---------- copia completa nel cloud ----------
                Do("backup.set", "{\"cloud\":" + System.Text.Json.JsonSerializer.Serialize(cloud) + ",\"keep\":5}");
                var bk = Do("backup.full"); Tests.Check(bk["cloud"]!.ToString().Length > 0 && File.Exists(bk["file"]!.ToString()) && Directory.GetFiles(Path.Combine(cloud, "DxStation"), "*.zip").Length == 1, "copia completa: sul PC e nel cloud");
                var li = Do("backup.list"); Tests.Check(li["items"]!.AsArray().Count >= 1 && li["items"]![0]!["qsos"]!.GetValue<int>() == 1, "copia completa: nell'elenco con il numero di QSO");
                Do("qso.save", """{"qso":{"call":"VK2ZZ","qso_date":"20261225","time_on":"080000","band":"15m","freq":"21.2","mode":"SSB"}}""");
                Tests.Check(Do("backup.restore", "{\"file\":" + System.Text.Json.JsonSerializer.Serialize(bk["file"]!.ToString()) + "}")["staged"]!.GetValue<bool>(), "ripristino: preparato");
            }
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            // riavvio: il ripristino si applica prima di aprire il log
            using (var b = new Backend(dir, res))
            {
                JsonNode Do(string c, string a = "{}") => JsonNode.Parse(System.Text.Json.JsonSerializer.Serialize(b.Handle(c, JsonNode.Parse(a)).GetAwaiter().GetResult(), Backend.Json))!;
                var calls = Do("qso.list", """{"limit":50}""").ToJsonString();
                Tests.Check(calls.Contains("JA1XX") && !calls.Contains("VK2ZZ"), "ripristino: il log torna com'era nella copia");
                Tests.Check(Do("voice.status")["slots"]![0]!["has"]!.GetValue<bool>() && Do("contest.state")["settings"]!["name"]!.ToString() == "TEST-SSB", "ripristino: messaggi vocali e impostazioni tornati");
                Tests.Check(Directory.GetDirectories(Path.Combine(dir, "backup"), "prima-del-ripristino_*").Length == 1, "ripristino: i dati di prima messi da parte");
            }
        }
        catch (Exception ex) { Tests.Check(false, "extra: " + ex); }
        finally { Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); try { Directory.Delete(dir, true); } catch { } try { Directory.Delete(cloud, true); } catch { } }
    }

    public static int Only(string res) { Wav(); Run(res); return 0; }
}
