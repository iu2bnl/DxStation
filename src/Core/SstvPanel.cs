using System.Text.Json.Nodes;
using DxStation.Core.Digital;

namespace DxStation.Core;

public sealed partial class Backend
{
    // ================= scheda SSTV =================
    private readonly SstvDecoder _ssDec = new(); private volatile bool _ssOn, _ssTx; private CancellationTokenSource? _ssCts;
    private readonly Queue<float[]> _ssAudio = new(); private bool _ssBusy; private DateTime _ssLightAt;
    private string _ssTxMode = ""; private double _ssTxPct; private double _ssRxMhz;
    private Task _ssOut = Task.CompletedTask; private readonly object _ssOutLock = new();

    private string SstvDir => Path.Combine(_dataDir, "sstv");

    private void StartSstv()
    {
        _listen.Audio += SstvAudio;
        _ssDec.Started += (m, off) => { _ssRxMhz = _rig.Connected ? _rig.FreqMHz : 0; Log($"SSTV: ricevo {m.Name}" + (Math.Abs(off) >= 10 ? $" ({off:+0;-0} Hz)" : "")); EmitSstv(new { start = new { mode = m.Name, w = m.Width, h = m.Height } }); };
        _ssDec.Rows += (row, n, rgb) => EmitSstv(new { rows = new { y = row, n, data = Convert.ToBase64String(rgb) } });
        _ssDec.Finished += im =>
        {
            object? item = null;
            try { item = SaveSstv(im); } catch (Exception ex) { Log("SSTV: immagine non salvata: " + ex.Message); }
            Log($"SSTV: {im.Mode.Name} ricevuta" + (im.Partial ? " (incompleta)" : "") + (im.ClockPpm != 0 ? $", orologio {im.ClockPpm:+0;-0} ppm" : ""));
            EmitSstv(new { done = item });
        };
    }

    private object SaveSstv(SstvImage im)
    {
        Directory.CreateDirectory(SstvDir);
        string name = $"{im.Start:yyyyMMdd_HHmmss}_{im.Mode.Name.Replace(' ', '-')}" + (_ssRxMhz > 0 ? $"_{_ssRxMhz:0.000}".Replace(',', '.') : "") + (im.Partial ? "_parziale" : "") + ".png";
        var png = Png.Encode(im.Width, im.Height, im.Rgb); File.WriteAllBytes(Path.Combine(SstvDir, name), png);
        foreach (var old in Directory.GetFiles(SstvDir, "*.png").OrderByDescending(f => f).Skip(500)) try { File.Delete(old); } catch { }
        return Item(name, png);
    }

    private static object Item(string name, byte[] png)
    {
        var p = Path.GetFileNameWithoutExtension(name).Split('_');
        DateTime.TryParseExact(p.Length > 1 ? p[0] + p[1] : "", "yyyyMMddHHmmss", null, System.Globalization.DateTimeStyles.AssumeUniversal | System.Globalization.DateTimeStyles.AdjustToUniversal, out var t);
        return new { id = name, time = t.ToString("yyyy-MM-dd HH:mm"), mode = p.Length > 2 ? p[2].Replace('-', ' ') : "", mhz = p.Length > 3 && double.TryParse(p[3], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var f) ? f : 0, partial = name.Contains("_parziale"), url = "data:image/png;base64," + Convert.ToBase64String(png) };
    }

    private List<object> SstvList(int n)
    {
        if (!Directory.Exists(SstvDir)) return [];
        return Directory.GetFiles(SstvDir, "*.png").OrderByDescending(f => Path.GetFileName(f)).Take(n).Select(f => { try { return Item(Path.GetFileName(f), File.ReadAllBytes(f)); } catch { return null; } }).Where(x => x != null).Cast<object>().ToList();
    }

    private void SstvAudio(float[] x)
    {
        if (!_ssOn || _ssTx) return;
        lock (_ssAudio) { if (_ssAudio.Count > 600) _ssAudio.Clear(); _ssAudio.Enqueue(x); if (_ssBusy) return; _ssBusy = true; }
        Task.Run(() =>
        {
            while (true)
            {
                float[] b; lock (_ssAudio) { if (_ssAudio.Count == 0) { _ssBusy = false; break; } b = _ssAudio.Dequeue(); }
                try { lock (_ssDec) _ssDec.Push(b); } catch (Exception ex) { Log("Decodifica SSTV: " + ex.Message); lock (_ssDec) _ssDec.Reset(); }
            }
            if (DateTime.UtcNow >= _ssLightAt) { _ssLightAt = DateTime.UtcNow.AddSeconds(1); EmitSstv(null); }
        });
    }

    private object SstvLight()
    {
        var m = _ssDec.Current;
        return new { on = _ssOn && _listen.Running, rx = m?.Name, row = _ssDec.Row, rows = m?.Height ?? 0, tx = _ssTx, txMode = _ssTxMode, txPct = Math.Round(_ssTxPct), ready = TxReady };
    }

    private void EmitSstv(object? extra)
    {
        object light = SstvLight();
        lock (_ssOutLock) _ssOut = _ssOut.ContinueWith(_ => Emit("sstv", new { light, extra }), TaskScheduler.Default);
    }

    private string? SstvForbidden()
    {
        if (_mox) return "Stai già trasmettendo dalla pagina Radio";
        if (_cwKey.Active) return "Stai già trasmettendo in CW";
        if (_rtTx) return "Stai già trasmettendo dalla scheda RTTY";
        if (_tx.Armed || _tx.Transmitting) return "Ferma prima la trasmissione FT8-FT4-FT2";
        if (!TxReady) return "Configura prima la trasmissione nella scheda FT8-FT4-FT2: uscita audio e PTT";
        if (_rig.Connected)
        {
            string md = _rig.Mode.ToUpperInvariant();
            if (md is not ("USB" or "LSB" or "PKTUSB" or "PKTLSB")) return $"La radio è in {_rig.Mode}: per l'SSTV mettila in USB o LSB (o DATA-U/DATA-L)";
            double mhz = _rig.Yaesu?.TxMHz() ?? _rig.FreqMHz; bool lsb = md is "LSB" or "PKTLSB";
            if (!Geo.InBand(mhz + (lsb ? -2.3e-3 : 2.3e-3), 0, Region) || !Geo.InBand(mhz + (lsb ? -1.1e-3 : 1.1e-3), 0, Region)) return "La frequenza è fuori dalle bande radioamatoriali: trasmissione bloccata";
        }
        return null;
    }

    private void SstvSend(SstvMode m, byte[] rgb)
    {
        lock (_moxLock)
        {
            if (_ssTx) throw new Exception("Sta già trasmettendo un'immagine: fermala prima");
            if (SstvForbidden() is { } no) throw new Exception(no);
            _ssTx = true; _ssTxMode = m.Name; _ssTxPct = 0;
        }
        lock (_ssDec) _ssDec.Abort();
        var cts = new CancellationTokenSource(); _ssCts = cts; Log($"SSTV: trasmetto {m.Name} ({m.Seconds:0} s)");
        try { Directory.CreateDirectory(SstvDir); File.WriteAllBytes(Path.Combine(SstvDir, "inviate", $"{DateTime.UtcNow:yyyyMMdd_HHmmss}_{m.Name.Replace(' ', '-')}.png").EnsureDir(), Png.Encode(m.Width, m.Height, rgb)); } catch { }
        _ = Task.Run(() => SstvRun(m, rgb, cts.Token));
        EmitSstv(null);
    }

    private void SstvRun(SstvMode m, byte[] rgb, CancellationToken stop)
    {
        IPtt? ptt = null; IAudioSink? sink = null; string why = "";
        try
        {
            sink = AudioSink(Cfg("tx.device")); ptt = OpenPtt();
            var audio = SstvEncoder.Audio(m, rgb, sink.Rate);
            _rig.NoteTx(true); ptt.Set(true);
            if (!stop.WaitHandle.WaitOne(TimeSpan.FromMilliseconds(Math.Clamp(CfgInt("tx.delay", 200), 0, 1000))))
            {
                double at = TxEngine.Now() + 0.05, len = audio.Length / (double)sink.Rate; float g = _tx.Gain; sink.Play(audio, at, () => g);
                while (true)
                {
                    double done = TxEngine.Now() - at; _ssTxPct = Math.Clamp(done / len * 100, 0, 100); EmitSstv(null);
                    if (done >= len + 0.05 || stop.WaitHandle.WaitOne(1000)) break;
                }
            }
        }
        catch (Exception ex) { why = ex.Message; }
        finally
        {
            try { sink?.Dispose(); } catch { }
            try { ptt?.Set(false); } catch (Exception ex) { why = why.Length > 0 ? why : "Il PTT non si rilascia: " + ex.Message; }
            try { ptt?.Dispose(); } catch { }
            _rig.NoteTx(false); lock (_moxLock) { _ssTx = false; _ssTxMode = ""; }
            lock (_ssDec) _ssDec.Reset();
            if (why.Length > 0) { Log("SSTV: " + why); Emit("toast", new { kind = "error", text = why }); }
            EmitSstv(null);
        }
    }

    private void SstvStop() => _ssCts?.Cancel();

    private async Task<object?> HandleSstv(string cmd, JsonNode? a)
    {
        switch (cmd)
        {
            case "sstv.status": return new { light = SstvLight(), images = await Task.Run(() => SstvList(12)), settings = _settings["sstv"], modes = SstvMode.All.Select(m => new { name = m.Name, w = m.Width, h = m.Height, s = Math.Round(m.Seconds) }) };
            case "sstv.on": _ssOn = true; return SstvLight();
            case "sstv.off": _ssOn = false; lock (_ssDec) _ssDec.Abort(); return true;
            case "sstv.abort": lock (_ssDec) _ssDec.Abort(); EmitSstv(null); return SstvLight();
            case "sstv.send":
            {
                var m = SstvMode.ByName(S(a, "mode")) ?? throw new Exception("Modo SSTV sconosciuto");
                var rgb = Convert.FromBase64String(S(a, "rgb"));
                if (rgb.Length != m.Width * m.Height * 3) throw new Exception($"L'immagine per {m.Name} deve essere {m.Width}×{m.Height}");
                await Task.Run(() => SstvSend(m, rgb)); return SstvLight();
            }
            case "sstv.stop": SstvStop(); return SstvLight();
            case "sstv.delete":
            {
                string id = Path.GetFileName(S(a, "id")); var f = Path.Combine(SstvDir, id);
                if (id.EndsWith(".png") && File.Exists(f)) File.Delete(f);
                return new { images = SstvList(12) };
            }
            case "sstv.set":
            {
                var s = _settings["sstv"]!.AsObject(); var o = a as JsonObject;
                foreach (var k in s.Select(p => p.Key).ToList()) if (o?[k] is { } v) s[k] = v.DeepClone();
                SaveSettings(); return new { settings = _settings["sstv"] };
            }
            case "sstv.selftest":
            {
                // prova del ricevitore senza radio: un'immagine generata qui passa dal lettore come se arrivasse dall'audio
                var m = SstvMode.ByName(S(a, "mode")) ?? SstvMode.ByName("Robot 36")!; var rgb = new byte[m.Width * m.Height * 3];
                for (int y = 0; y < m.Height; y++) for (int x = 0; x < m.Width; x++) { int i = (y * m.Width + x) * 3; rgb[i] = (byte)(x * 255 / m.Width); rgb[i + 1] = (byte)(y * 255 / m.Height); rgb[i + 2] = (byte)((x / 40 + y / 40) % 2 * 200); }
                var au = SstvEncoder.Audio(m, rgb, SstvDecoder.Rate).Concat(new float[SstvDecoder.Rate]).ToArray(); var r = new Random(1);
                _ = Task.Run(async () => { for (int i = 0; i < au.Length; i += 1200) { var b = au[i..Math.Min(au.Length, i + 1200)]; for (int k = 0; k < b.Length; k++) b[k] += (float)(0.02 * (r.NextDouble() - 0.5)); lock (_ssDec) _ssDec.Push(b); await Task.Delay(10); } });
                return true;
            }            case "sstv.folder": Directory.CreateDirectory(SstvDir); return SstvDir;
            default: throw new Exception("Comando sconosciuto: " + cmd);
        }
    }
}

internal static class SstvPathExt
{
    public static string EnsureDir(this string path) { Directory.CreateDirectory(Path.GetDirectoryName(path)!); return path; }
}
