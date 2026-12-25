using System.Text.Json.Nodes;
using DxStation.Core;
using DxStation.Core.Digital;

/// <summary>Regolazione automatica del livello: potenza piena con l'ALC fermo.</summary>
static class LevelTests
{
    /// <summary>Radio simulata: la potenza cresce col quadrato del livello fino a quella impostata, poi interviene l'ALC.</summary>
    static (double Watt, double Alc) Radio(double gain, double full, double set) { double w = set * Math.Pow(gain / full, 2); return w <= set ? (w, 0) : (set, Math.Min(1, (gain / full - 1) * 1.6)); }

    public static void Rule()
    {
        foreach (var (start, full) in new[] { (0.30, 0.12), (0.30, 0.55), (0.02, 0.8), (1.0, 0.05), (0.5, 0.5) })
        {
            var a = new AutoLevel(); a.Begin(); double g = start; int n = 0, still = 0; while (n < 40 && still < 3) { var (w, x) = Radio(g, full, 25); double b = a.Step(g, x, w, 25, 1.2); still = b == g ? still + 1 : 0; g = b; n++; }
            var (W, X) = Radio(g, full, 25); Tests.Check(W >= 24 && X <= AutoLevel.Quiet && n < 25, $"livello automatico da {start} con piena potenza a {full}: {W:0.0} W, ALC {X:0.00}, {n} letture");
            double lo = g, hi = g; for (int t = 0; t < 30; t++) { a.Begin(); for (int i = 0; i < 6; i++) { var (w, x) = Radio(g, full, 25); g = a.Step(g, x, w, 25, 1.2); lo = Math.Min(lo, g); hi = Math.Max(hi, g); } } Tests.Check(hi / lo < 1.02, $"livello automatico stabile nelle trasmissioni seguenti ({lo:0.000}-{hi:0.000})");
        }
        var s = new AutoLevel(); double q = 0.2; for (int i = 0; i < 20; i++) { var (w, x) = Radio(q, 0.2, 25); q = s.Step(q, x, w, 25, 1.2); } for (int i = 0; i < 20; i++) { var (w, x) = Radio(q, 0.4, 100); q = s.Step(q, x, w, 100, 1.2); } Tests.Check(Radio(q, 0.4, 100).Watt > 96, "livello automatico: alzando la potenza della radio risale");
        q = 0.3; s = new(); for (int i = 0; i < 20; i++) q = s.Step(q, 0, 0, 25, 1); Tests.Check(q <= 0.7 && s.State == "limit", "livello automatico: senza potenza non sale all'infinito"); q = 0.3; s = new(); for (int i = 0; i < 20; i++) q = s.Step(q, 0, 8, 25, 4); Tests.Eq(q, 0.3, "livello automatico: con ROS alto non spinge");
        q = 0.3; s = new(); for (int i = 0; i < 40; i++) { var (w, x) = Radio(q, 0.5, 50); q = s.Step(q, x, null, null, null); } Tests.Check(q is > 0.45 and < 0.52, $"livello automatico con il solo ALC ({q:0.00})");
    }

    private sealed class Sink : IAudioSink
    {
        public static Func<float>? Gain; public int Rate => 12000; public event Action<string>? Failed { add { } remove { } }
        public void Play(float[] x, double at, Func<float> gain) => Gain = gain;
        public void Dispose() => Gain = null;
    }

    /// <summary>Con il programma intero: una chiamata CQ, la radio simulata risponde ai misuratori.</summary>
    public static void Run(string res)
    {
        var dir = Path.Combine(Path.GetTempPath(), "dxstation_alc_" + Guid.NewGuid().ToString("N")); var r = new FakeYaesu { ModeA = 'C' };
        r.Meter = () => { var (w, x) = Radio(Sink.Gain?.Invoke() ?? 0, 0.12, 25); return ((int)(w <= 5 ? w / 5 * 27 : 27 + (w - 5) / 20 * 67), (int)(x * 255)); };
        try
        {
            using var b = new Backend(dir, res) { CatPort = (_, baud) => r.Port(baud), AudioSink = _ => new Sink(), AudioSource = (_, _) => new CwTests.Loop(new float[12000]) };
            JsonNode Do(string c, string a = "{}") => JsonNode.Parse(System.Text.Json.JsonSerializer.Serialize(b.Handle(c, JsonNode.Parse(a)).GetAwaiter().GetResult(), Backend.Json))!;
            Do("settings.save", """{"settings":{"callsign":"IK1ABC","grid":"JN45","rig":{"enabled":true,"type":"yaesu","serial":"COM7","baud":38400,"poll":0.3},"tx":{"device":"x","ptt":"cat","tuneSecs":10}}}"""); Tests.Check(CwTests.Wait(() => Do("rig.status")["connected"]!.GetValue<bool>(), 5), "livello automatico: radio collegata"); Do("rx.start"); Thread.Sleep(1200); int l0 = Do("tx.status")["level"]!.GetValue<int>(); int L0(JsonNode _) => l0;
            Do("rig.ptt"); Thread.Sleep(3600); Tests.Check(Do("tx.status") is { } p0 && p0["level"]!.GetValue<int>() == L0(p0), "la prova del PTT, senza audio, non cambia il livello"); Do("tx.stop");
            Do("tx.tune"); bool ok = CwTests.Wait(() => Do("tx.status") is { } t && t["autoState"]!.ToString() == "ok" && t["level"]!.GetValue<int>() is >= 11 and <= 12, 10); var s = Do("tx.status"); Tests.Check(ok, $"livello automatico in trasmissione: {s["level"]}% {s["autoState"]}"); Do("tx.stop");
            Tests.Check(CwTests.Wait(() => Do("tx.status")["settings"]!["levels"]!.AsObject().Any(p => p.Key == "20m|FT8"), 2), "livello automatico ricordato per banda e modo"); Do("tx.set", """{"level":50}"""); s = Do("tx.status"); Tests.Check(s["settings"]!["auto"]!.ToString() == "false" && s["level"]!.GetValue<int>() == 50, "spostando il cursore a mano l'automatico si spegne");
        }
        catch (Exception ex) { Tests.Check(false, "livello automatico: " + ex); }
        finally { Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); try { Directory.Delete(dir, true); } catch { } }
    }
}
