using DxStation.Core.Digital;

/// <summary>Prove della lettura CW su audio vero: registra dalla scheda della radio e rilegge i file.</summary>
public static class CwAir
{
    /// <summary>rec secondi file.wav [parte del nome della scheda] [effetti: con gli effetti di Windows]</summary>
    public static int Rec(string[] a)
    {
        var dev = WasapiSource.Devices().First(d => !d.Output && d.Name.Contains(a.ElementAtOrDefault(3) ?? "USB", StringComparison.OrdinalIgnoreCase));
        using var s = new WasapiSource(dev.Id, "left", !a.Contains("effetti")); var rs = new Resampler(s.Rate); var l = new List<float>(); int need = int.Parse(a[1]) * 12000;
        s.Data += x => { lock (l) l.AddRange(rs.Run(x)); }; s.Start(); var end = DateTime.UtcNow.AddSeconds(int.Parse(a[1]) + 5);
        while (DateTime.UtcNow < end) { lock (l) if (l.Count >= need) break; Thread.Sleep(50); }
        lock (l) { float[] x = [.. l.Take(need)]; for (int i = 0; i < x.Length; i++) x[i] *= 32767; FtxTools.WriteWav(a[2], x); Console.WriteLine($"{dev.Name} raw={s.Raw} {s.Rate} Hz: {x.Length / 12000.0:0.0} s"); }
        return 0;
    }

    /// <summary>read file.wav… : il testo letto dai due motori</summary>
    public static int Read(string[] a)
    {
        foreach (var f in a.Skip(1))
            foreach (var net in new[] { true, false })
            {
                var d = new CwDecoder { UseNet = net }; var sb = new System.Text.StringBuilder(); int sig = 0, n = 0; d.Text += t => { if (t.New && sb.Length > 0) sb.Append($" ‖{d.ToneHz:0}‖ "); sb.Append(t.Text); }; d.Updated += () => { n++; if (d.Signal) sig++; };
                var x = FtxTools.ReadWav(f); for (int i = 0; i < x.Length; i += 1200) d.Push(x.AsSpan(i, Math.Min(1200, x.Length - i))); d.Commit();
                Console.WriteLine($"{Path.GetFileName(f)} {(net ? "AI" : "classico")} segnale {100 * sig / Math.Max(1, n)}% nota {d.ToneHz:0} wpm {d.Wpm:0}: {sb}");
            }
        return 0;
    }
}
