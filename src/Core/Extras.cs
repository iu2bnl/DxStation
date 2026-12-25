using System.Text.Json.Nodes;
using DxStation.Core.Digital;

namespace DxStation.Core;

/// <summary>Contest in fonia e CW, registratore dei QSO, messaggi vocali, propagazione, QSL mancanti, ROS e copie di sicurezza complete.</summary>
public sealed partial class Backend
{
    /// <summary>Sceglie un file (filtro nel formato di Windows, per esempio «Copia di DxStation|*.zip»).</summary>
    public Func<string, string?>? PickFile { get; set; }
    /// <summary>Sceglie una cartella.</summary>
    public Func<string?>? PickFolder { get; set; }
    /// <summary>Riavvia il programma: serve per applicare un ripristino.</summary>
    public Action? Restart { get; set; }

    /// <summary>Salva i valori di una sezione delle impostazioni senza riavviare ricevitore, cluster e collegamenti.</summary>
    private JsonObject SetSection(string name, JsonNode? a, params string[] only)
    {
        if (_settings[name] is not JsonObject o) _settings[name] = o = new JsonObject();
        if (a is JsonObject inc) foreach (var kv in inc) if (only.Length == 0 || only.Contains(kv.Key)) o[kv.Key] = kv.Value?.DeepClone();
        _db.SetSetting("settings", _settings.ToJsonString()); return o;
    }

    private void StartExtras()
    {
        _listen.Audio += RecAudio; _rx.Audio += RecAudio;
        var since = _db.GetSetting("backup.last"); if (DateTime.TryParse(since, null, System.Globalization.DateTimeStyles.RoundtripKind, out var t)) _backupAt = t.ToUniversalTime();
    }

    private bool TxBusy => _tx.Armed || _tx.Transmitting || _mox || _cwKey.Active || _voiceOn;

    // ================= contest =================
    private object ContestState(JsonNode? a)
    {
        var name = Cfg("contest.name").Trim(); var (last, dupe, count) = _db.Contest(name, S(a, "call").Trim(), S(a, "band"), S(a, "mode"));
        int start = Math.Max(1, CfgInt("contest.start", 1)); int next = count == 0 ? start : Math.Max(last + 1, 1);
        return new { settings = _settings["contest"], next, dupe, count, on = CfgBool("contest.on") && name.Length > 0 };
    }

    // ================= registratore dei QSO =================
    private const int RecRate = 12000, RecLen = RecRate * 60 * 12, RecMaxSec = 600;
    private readonly short[] _recRing = new short[RecLen]; private long _recN; private DateTime _recAt; private readonly object _recLock = new();
    private string RecDir => Path.Combine(_dataDir, "rec");
    private string RecFile(long id) => Path.Combine(RecDir, id + ".wav");

    private void RecAudio(float[] x)
    {
        if (Cfg("rec.on") == "false") return; var now = DateTime.UtcNow;
        lock (_recLock)
        {
            // dopo una pausa dell'audio si mette silenzio, così il tempo resta allineato con l'orologio
            double gap = _recN == 0 ? 0 : (now - _recAt).TotalSeconds - x.Length / (double)RecRate;
            if (gap > 1) { long fill = Math.Min((long)(gap * RecRate), RecLen); for (long i = 0; i < fill; i++) _recRing[_recN++ % RecLen] = 0; }
            foreach (var v in x) _recRing[_recN++ % RecLen] = (short)Math.Clamp(v * 32767f, -32768f, 32767f);
            _recAt = now;
        }
    }

    /// <summary>Audio ricevuto da «from» a ora, se c'è: almeno due secondi e ascolto ancora acceso.</summary>
    private short[]? RecSlice(DateTime from)
    {
        lock (_recLock)
        {
            var now = DateTime.UtcNow; if (_recN == 0 || (now - _recAt).TotalSeconds > 5) return null;
            long avail = Math.Min(_recN, RecLen), want = (long)(Math.Min(RecMaxSec, Math.Max(0, (_recAt - from).TotalSeconds)) * RecRate), n = Math.Min(avail, want);
            if (n < RecRate * 2) return null;
            var y = new short[n]; for (long i = 0; i < n; i++) y[i] = _recRing[(_recN - n + i) % RecLen];
            return y;
        }
    }

    /// <summary>Dopo il salvataggio di un QSO in fonia o CW: l'audio dall'inizio del QSO resta collegato alla riga del log.</summary>
    private bool RecordQso(long id, Dictionary<string, string> q, double fromUnix)
    {
        if (Cfg("rec.on") == "false" || Db.DisplayMode(q) is not ("SSB" or "USB" or "LSB" or "CW" or "AM" or "FM")) return false;
        var from = fromUnix > 0 ? DateTimeOffset.FromUnixTimeSeconds((long)fromUnix).UtcDateTime : DateTime.UtcNow.AddSeconds(-90);
        var x = RecSlice(from.AddSeconds(-10)); if (x == null) return false;
        Directory.CreateDirectory(RecDir); File.WriteAllBytes(RecFile(id), Wav.Write(x, RecRate));
        Log($"Registrazione del QSO con {q.GetValueOrDefault("call")}: {x.Length / RecRate} s"); return true;
    }

    // ================= messaggi vocali =================
    private volatile bool _voiceOn; private CancellationTokenSource? _voiceStop; private IAudioSink? _voiceSink; private IPtt? _voicePtt; private int _voiceSlot;
    private string VoiceDir => Path.Combine(_dataDir, "voice");
    private string VoiceFile(int slot) => Path.Combine(VoiceDir, $"F{slot}.wav");
    private static int Slot(JsonNode? a) { int s = I(a, "slot", 0); return s is >= 1 and <= 12 ? s : throw new Exception("Messaggio non valido"); }

    private object VoiceStatus() => new
    {
        on = _voiceOn, playing = _voiceOn ? _voiceSlot : 0, settings = _settings["voice"], ready = Cfg("tx.device").Length > 0,
        slots = Enumerable.Range(1, 12).Select(i => { var f = new FileInfo(VoiceFile(i)); return new { slot = i, has = f.Exists, seconds = f.Exists ? Math.Round((f.Length - 44) / (2.0 * RecRate), 1) : 0 }; }),
    };

    private void VoiceSave(int slot, byte[] wav)
    {
        var (x, rate) = Wav.Read(wav); if (x.Length < rate / 4) throw new Exception("La registrazione è troppo corta");
        var y = Wav.Tidy(Wav.Resample(x, rate, RecRate), RecRate); if (y.Length > RecRate * 90) throw new Exception("Il messaggio dura più di 90 secondi");
        Directory.CreateDirectory(VoiceDir); File.WriteAllBytes(VoiceFile(slot), Wav.Write(y, RecRate));
    }

    private void VoicePlay(int slot)
    {
        lock (_moxLock)
        {
            if (_voiceOn) VoiceEnd(_voiceStop, "");
            if (TxBusy) throw new Exception("Ferma prima la trasmissione");
            if (!_rig.Connected) throw new Exception("La radio non è collegata");
            if (_rig.Mode is not ("USB" or "LSB" or "AM" or "AMN" or "FM" or "FMN")) throw new Exception("La radio non è in fonia: metti SSB prima di trasmettere un messaggio");
            if (!Geo.InBand(_rig.Yaesu?.TxMHz() ?? _rig.FreqMHz, 0, Region)) throw new Exception("La frequenza è fuori dalle bande radioamatoriali: trasmissione bloccata");
            if (!File.Exists(VoiceFile(slot))) throw new Exception($"Il messaggio F{slot} non è ancora registrato");
            if (Cfg("tx.device").Length == 0) throw new Exception("Scegli prima l'uscita audio verso la radio, nella scheda FT8-FT4-FT2 → Trasmissione");
            var (x, rate) = Wav.Read(File.ReadAllBytes(VoiceFile(slot)));
            var sink = AudioSink(Cfg("tx.device")); IPtt? ptt = null;
            try
            {
                var y = Wav.Resample(x, rate, sink.Rate); ptt = OpenPtt(); ptt.Set(true); _rig.NoteTx(true);
                _voiceOn = true; _voiceSlot = slot; _voiceSink = sink; _voicePtt = ptt; var cts = _voiceStop = new CancellationTokenSource();
                double lead = Math.Clamp(CfgInt("tx.delay", 200), 50, 500) / 1000.0;
                sink.Failed += m => { Log("Messaggio vocale: " + m); VoiceEnd(cts, "Uscita audio: " + m); };
                sink.Play(y, TxEngine.Now() + lead, () => (float)Math.Pow(Math.Clamp(CfgInt("voice.level", 50), 0, 100) / 100.0, 1.5));
                double secs = y.Length / (double)sink.Rate + lead + 0.35;
                _ = Task.Delay(TimeSpan.FromSeconds(secs), cts.Token).ContinueWith(t => { if (!t.IsCanceled) VoiceEnd(cts, ""); }, TaskScheduler.Default);
            }
            catch { try { ptt?.Set(false); } catch { } ptt?.Dispose(); sink.Dispose(); _voiceOn = false; _rig.NoteTx(false); throw; }
        }
        Log($"Messaggio vocale F{slot}"); Emit("voice", VoiceStatus());
    }

    private void VoiceEnd(CancellationTokenSource? cts, string why)
    {
        lock (_moxLock)
        {
            if (!_voiceOn || cts != _voiceStop) return;
            _voiceStop?.Cancel(); try { _voiceSink?.Dispose(); } catch { }
            for (int i = 0; ; i++)
                try { _voicePtt?.Set(false); break; }
                catch (Exception ex) { if (i < 3) { Thread.Sleep(150); continue; } Log("PTT del messaggio vocale: " + ex.Message); Emit("toast", new { kind = "error", text = "ATTENZIONE: la radio non conferma la fine della trasmissione. Spegnila o ferma la trasmissione a mano." }); break; }
            try { _voicePtt?.Dispose(); } catch { }
            _voiceSink = null; _voicePtt = null; _voiceOn = false; _rig.NoteTx(false);
        }
        if (why.Length > 0) Emit("toast", new { kind = "error", text = why });
        Emit("voice", VoiceStatus());
    }
    private void VoiceStop() { try { VoiceEnd(_voiceStop, ""); } catch { } }

    // ================= propagazione =================
    private readonly Dictionary<(string Day, int Hour, string Band, string Dxcc, string Src), int> _prop = new(); private readonly HashSet<string> _propSeen = new(); private DateTime _propFlushed = DateTime.UtcNow; private string _propHour = "";
    /// <summary>Peso delle fonti: le stazioni ricevute qui e chi riceve noi contano più degli spot degli altri.</summary>
    private static readonly Dictionary<string, int> PropWeight = new() { ["rx"] = 3, ["psk"] = 3, ["spot"] = 1 };

    /// <summary>Annota una stazione sentita: una volta per ora, fonte e banda.</summary>
    private void PropNote(string call, string dxcc, string band, string src, DateTime t)
    {
        if (dxcc.Length == 0 || dxcc == "0" || band.Length == 0 || call.Length == 0) return;
        var day = t.ToString("yyyyMMdd"); var hourKey = day + t.Hour;
        lock (_prop)
        {
            if (_propHour != hourKey && t >= DateTime.UtcNow.AddMinutes(-70)) { if (_propSeen.Count > 50000) _propSeen.Clear(); _propHour = hourKey; }
            if (!_propSeen.Add($"{src}|{call}|{band}|{hourKey}")) return;
            var k = (day, t.Hour, band, dxcc, src); _prop[k] = _prop.GetValueOrDefault(k) + 1;
        }
    }

    private void PropFlush(bool force = false)
    {
        List<KeyValuePair<(string, int, string, string, string), int>> rows;
        lock (_prop)
        {
            if (_prop.Count == 0 || !force && (DateTime.UtcNow - _propFlushed).TotalSeconds < 60) return;
            rows = _prop.ToList(); _prop.Clear(); _propFlushed = DateTime.UtcNow;
        }
        try { _db.AddProp(rows); } catch (Exception ex) { Log("Propagazione: " + ex.Message); }
    }

    private string MyCont => _cty.Lookup(Cfg("callsign").Trim())?.Cont ?? "";

    private object PropQuery(JsonNode? a)
    {
        PropFlush(true);
        var target = S(a, "target").Trim().ToUpperInvariant(); int days = Math.Clamp(I(a, "days", 30), 1, 120);
        var ent = target.Length == 0 ? null : _cty.Lookup(target) ?? throw new Exception("Nominativo o prefisso non riconosciuto: " + target);
        var rows = _db.Prop(ent?.Dxcc.ToString() ?? "", DateTime.UtcNow.AddDays(-days).ToString("yyyyMMdd"));
        string[] bands = ["160m", "80m", "60m", "40m", "30m", "20m", "17m", "15m", "12m", "10m", "6m"];
        var score = bands.ToDictionary(b => b, _ => new double[24]); var src = new Dictionary<string, long>();
        foreach (var (h, b, s, n) in rows)
        {
            src[s] = src.GetValueOrDefault(s) + n;
            if (score.TryGetValue(b, out var v) && h is >= 0 and < 24) v[h] += n * PropWeight.GetValueOrDefault(s, 1);
        }
        double max = score.Values.SelectMany(v => v).DefaultIfEmpty(0).Max();
        return new
        {
            entity = ent == null ? null : new { name = ent.Name, dxcc = ent.Dxcc, cont = ent.Cont },
            days, since = _db.PropSince() ?? "", hour = DateTime.UtcNow.Hour, sources = src, max,
            bands = bands.Select(b =>
            {
                var v = score[b]; double top = v.Max();
                var best = Enumerable.Range(0, 24).Where(h => v[h] > 0 && v[h] >= top * 0.6).OrderByDescending(h => v[h]).Take(4).OrderBy(h => h).ToArray();
                return new { band = b, cells = v.Select(x => max > 0 ? Math.Round(x / max, 3) : 0).ToArray(), raw = v.Select(x => Math.Round(x)).ToArray(), best, total = Math.Round(v.Sum()) };
            }).ToList(),
        };
    }

    // ================= QSL mancanti =================
    private object Missing(JsonNode? a)
    {
        var code = S(a, "award").ToUpperInvariant(); if (code.Length == 0) code = "DXCC"; var band = S(a, "band").ToLowerInvariant();
        var def = Awards.Def(code); string Q(Dictionary<string, string> q, string k) => q.GetValueOrDefault(k, "");
        var refs = new Dictionary<string, (bool Ok, string Group, List<Dictionary<string, string>> Qsos)>(StringComparer.OrdinalIgnoreCase);
        foreach (var q in _db.All())
        {
            var b = Q(q, "band"); if (band.Length > 0 && b != band || def.Bands.Length > 0 && !def.Bands.Split(' ').Contains(b)) continue;
            var conf = Awards.Conferma(q);
            foreach (var x in Awards.Of(q, _cty))
            {
                if (!x.Code.Equals(code, StringComparison.OrdinalIgnoreCase)) continue;
                refs.TryGetValue(x.Ref, out var r); r.Qsos ??= new(); if (r.Group is null or "") r.Group = x.Group;
                if (conf.Length > 0 || x.Status is "CONFIRMED" or "VALIDATED") r.Ok = true; else r.Qsos.Add(q);
                refs[x.Ref] = r;
            }
        }
        var list = refs.Where(r => !r.Value.Ok && r.Value.Qsos.Count > 0).Select(r => (Ref: r.Key, Name: RefName(code, r.Key, r.Value.Group ?? ""), r.Value.Qsos))
            .OrderBy(r => r.Name.Length > 0 ? r.Name : r.Ref, StringComparer.OrdinalIgnoreCase).ToList();
        static string St(bool c, bool s) => c ? "C" : s ? "S" : "";
        return new
        {
            award = code, name = def.Name, worked = refs.Count, confirmed = refs.Count(r => r.Value.Ok), total = list.Count, qsos = list.Sum(x => x.Qsos.Count),
            refs = list.Select(x => new
            {
                @ref = x.Ref, name = x.Name.Length > 0 && !x.Name.Equals(x.Ref, StringComparison.OrdinalIgnoreCase) ? x.Name : "",
                qsos = x.Qsos.OrderByDescending(q => Q(q, "lotw_qsl_sent") == "Y").ThenByDescending(q => Q(q, "qso_date")).Take(12).Select(q => new
                {
                    id = Q(q, "id"), call = Q(q, "call"), date = Q(q, "qso_date"), time = Q(q, "time_on"), band = Q(q, "band"), mode = Db.DisplayMode(q),
                    lotw = St(Q(q, "lotw_qsl_rcvd") == "Y", Q(q, "lotw_qsl_sent") == "Y"), eqsl = St(Q(q, "eqsl_qsl_rcvd") == "Y", Q(q, "eqsl_qsl_sent") == "Y"),
                    qrz = St(Q(q, "qrzcom_qso_download_status") == "Y", Q(q, "qrzcom_qso_upload_status") == "Y"), card = St(Q(q, "qsl_rcvd") == "Y", Q(q, "qsl_sent") == "Y"),
                }),
                more = Math.Max(0, x.Qsos.Count - 12),
            }),
        };
    }

    // ================= ROS dell'antenna =================
    // letture del ROS di una trasmissione: la radio avvisa solo quando un valore cambia, quindi ogni lettura vale fino alla successiva
    private readonly List<(double Swr, DateTime At)> _swrSamples = new(); private DateTime _swrFirst, _swrLast; private string _swrBand = ""; private double _swrWatt; private readonly Dictionary<string, DateTime> _swrWarned = new();

    private void SwrWatch()
    {
        var m = _rig.Meters; var now = DateTime.UtcNow;
        lock (_swrSamples)
        {
            if (m.Swr is double s && m.Watt is double w && w >= 3)
            {
                if (_swrSamples.Count == 0 || (now - _swrLast).TotalSeconds > 3) { if (_swrSamples.Count > 0) SwrEnd(_swrLast); _swrFirst = now; _swrWatt = 0; _swrBand = Geo.BandFromMHz(_rig.FreqMHz); }
                _swrSamples.Add((s, now)); _swrLast = now; _swrWatt = Math.Max(_swrWatt, w);
            }
            else if (_swrSamples.Count > 0) SwrEnd(now);
        }
    }

    private void SwrEnd(DateTime end)
    {
        var l = _swrSamples.ToList(); _swrSamples.Clear();
        if (_swrBand.Length == 0 || Cfg("swr.on") == "false") return;
        // si salta il primo istante (l'accordatore e la potenza si assestano), poi mediana pesata sulla durata
        var from = _swrFirst.AddSeconds(0.8); var seg = new List<(double Swr, double Secs)>();
        for (int i = 0; i < l.Count; i++) { var a = l[i].At < from ? from : l[i].At; var b = i + 1 < l.Count ? l[i + 1].At : end; if (b > a) seg.Add((l[i].Swr, (b - a).TotalSeconds)); }
        double tot = seg.Sum(x => x.Secs); if (tot < 0.6) return;
        double acc = 0, med = 0; foreach (var x in seg.OrderBy(x => x.Swr)) { acc += x.Secs; if (acc >= tot / 2) { med = x.Swr; break; } }
        double watt = _swrWatt; var band = _swrBand;
        _ = Task.Run(() => { try { _db.AddSwr(DateTime.UtcNow, band, med, watt); SwrCompare(band, med); } catch (Exception ex) { Log("ROS: " + ex.Message); } });
    }

    /// <summary>Valore abituale della banda: mediana dei giorni precedenti (servono almeno due giorni).</summary>
    private double? SwrRef(string band, IEnumerable<(DateTime At, string Band, double Swr, double Watt)> h)
    {
        var today = DateTime.UtcNow.Date;
        var days = h.Where(x => x.Band == band && x.At < today).GroupBy(x => x.At.Date).Select(g => { var l = g.Select(x => x.Swr).OrderBy(x => x).ToList(); return l[l.Count / 2]; }).OrderBy(x => x).ToList();
        return days.Count >= 2 ? days[days.Count / 2] : null;
    }

    private void SwrCompare(string band, double now)
    {
        var r = SwrRef(band, _db.Swr(DateTime.UtcNow.AddDays(-30)));
        string? text = null;
        if (r is double rf && Math.Abs(now - rf) >= Math.Max(0.4, rf * 0.25)) text = $"ROS in {band}: {now:0.0} adesso, {rf:0.0} nei giorni scorsi. Controlla antenna, cavo e accordatore.";
        else if (now >= 3) text = $"ROS alto in {band}: {now:0.0}. Controlla antenna, cavo e accordatore.";
        if (text == null) return;
        lock (_swrWarned) { if (_swrWarned.TryGetValue(band, out var t) && (DateTime.UtcNow - t).TotalHours < 3) return; _swrWarned[band] = DateTime.UtcNow; }
        Log(text); Emit("toast", new { kind = "warn", text, ms = 15000 }); Emit("swr", SwrStatus());
    }

    private object SwrStatus()
    {
        var h = _db.Swr(DateTime.UtcNow.AddDays(-30));
        return new
        {
            on = Cfg("swr.on") != "false",
            bands = h.GroupBy(x => x.Band).OrderBy(g => Geo.BandNames.ToList().IndexOf(g.Key)).Select(g =>
            {
                var last = g.Last(); var rf = SwrRef(g.Key, g);
                return new { band = g.Key, swr = Math.Round(last.Swr, 2), watt = Math.Round(last.Watt), at = new DateTimeOffset(last.At, TimeSpan.Zero).ToUnixTimeSeconds(), @ref = rf.HasValue ? Math.Round(rf.Value, 2) : (double?)null,
                    warn = rf is double x ? Math.Abs(last.Swr - x) >= Math.Max(0.4, x * 0.25) : last.Swr >= 3, n = g.Count() };
            }),
        };
    }

    // ================= copie di sicurezza complete =================
    private DateTime _backupAt = DateTime.MinValue, _logChangedAt = DateTime.MinValue; private readonly SemaphoreSlim _backupLock = new(1, 1);
    private string BackupDir => Path.Combine(_dataDir, "backup");
    private string CloudDir => Cfg("backup.cloud").Trim() is { Length: > 0 } c ? Path.Combine(c, "DxStation") : "";

    /// <summary>Crea la copia completa e la mette anche nella cartella del cloud, se scelta.</summary>
    private async Task<object> FullNow(string why, bool small = false)
    {
        await _backupLock.WaitAsync();
        try
        {
            PropFlush(true);
            var file = Path.Combine(BackupDir, $"{FullBackup.Prefix}{DateTime.UtcNow:yyyyMMdd_HHmmss}.zip"); bool rec = Cfg("backup.rec") != "false";
            if (small && rec && Directory.Exists(RecDir) && Directory.EnumerateFiles(RecDir, "*", SearchOption.AllDirectories).Sum(f => new FileInfo(f).Length) > 150_000_000) rec = false; // alla chiusura non si aspetta troppo
            var info = await Task.Run(() => FullBackup.Create(_dataDir, _db.BackupTo, file, rec, _db.Count(), Cfg("callsign"), AppInfo.Version));
            int keep = Math.Clamp(CfgInt("backup.keep", 10), 1, 100); FullBackup.Prune(BackupDir, keep);
            string cloud = "", cloudError = "";
            if (CloudDir.Length > 0)
                try
                {
                    if (!Directory.Exists(Path.GetDirectoryName(CloudDir))) throw new Exception("la cartella non esiste più");
                    Directory.CreateDirectory(CloudDir); cloud = Path.Combine(CloudDir, Path.GetFileName(file)); await Task.Run(() => File.Copy(file, cloud + ".part", true)); File.Move(cloud + ".part", cloud, true); FullBackup.Prune(CloudDir, keep);
                }
                catch (Exception ex) { cloudError = ex.Message; cloud = ""; Log("Copia nel cloud non riuscita: " + ex.Message); }
            _backupAt = DateTime.UtcNow; _db.SetSetting("backup.last", _backupAt.ToString("o"));
            Log($"Copia completa ({why}): {file} ({info.Size / 1024} kB){(cloud.Length > 0 ? ", anche in " + cloud : "")}");
            return new { file, cloud, cloudError, size = info.Size, qsos = info.Qsos, withRec = info.WithRec };
        }
        finally { _backupLock.Release(); }
    }

    /// <summary>Dopo una sessione: log cambiato e nessun QSO da venti minuti.</summary>
    private void BackupTick()
    {
        if (Cfg("backup.auto") == "false" || _logChangedAt <= _backupAt || (DateTime.UtcNow - _logChangedAt).TotalMinutes < 20 || _backupLock.CurrentCount == 0) return;
        _ = Task.Run(async () => { try { var r = await FullNow("fine sessione"); Emit("backup", r); } catch (Exception ex) { Log("Copia automatica non riuscita: " + ex.Message); } });
    }

    private object BackupList()
    {
        var l = FullBackup.List(BackupDir).Select(i => (i, cloud: false)).ToList();
        if (CloudDir.Length > 0) l.AddRange(FullBackup.List(CloudDir).Where(c => !l.Any(x => Path.GetFileName(x.i.File) == Path.GetFileName(c.File))).Select(i => (i, cloud: true)));
        return new
        {
            settings = _settings["backup"], dir = BackupDir, cloudDir = CloudDir, last = _backupAt == DateTime.MinValue ? 0 : new DateTimeOffset(_backupAt, TimeSpan.Zero).ToUnixTimeSeconds(),
            found = FullBackup.CloudDirs().Select(c => new { name = c.Name, path = c.Path }),
            items = l.OrderByDescending(x => x.i.Created).Select(x => new { file = x.i.File, name = Path.GetFileName(x.i.File), at = new DateTimeOffset(x.i.Created, TimeSpan.Zero).ToUnixTimeSeconds(), qsos = x.i.Qsos, call = x.i.Callsign, version = x.i.Version, rec = x.i.WithRec, size = x.i.Size, x.cloud }),
        };
    }

    private async Task<object?> HandleExtras(string cmd, JsonNode? a)
    {
        switch (cmd)
        {
            case "contest.state": return ContestState(a);
            case "contest.set": SetSection("contest", a, "on", "name", "start", "exch", "cut", "macros"); Emit("contest", null); return ContestState(a);

            case "rec.has":
            {
                var ids = (a?["ids"] as JsonArray)?.Select(n => n?.ToString() ?? "") ?? [];
                return ids.Where(i => long.TryParse(i, out var x) && File.Exists(RecFile(x))).ToList();
            }
            case "rec.get":
            {
                var f = RecFile(I(a, "id", 0)); if (!File.Exists(f)) throw new Exception("Questo QSO non ha una registrazione");
                var b = await File.ReadAllBytesAsync(f); return new { data = Convert.ToBase64String(b), seconds = Math.Round((b.Length - 44) / (2.0 * RecRate)) };
            }
            case "rec.delete": { var f = RecFile(I(a, "id", 0)); if (File.Exists(f)) File.Delete(f); return true; }
            case "rec.set": SetSection("rec", a, "on"); return _settings["rec"];

            case "voice.status": return VoiceStatus();
            case "voice.set": SetSection("voice", a, "level", "names"); return VoiceStatus();
            case "voice.upload": VoiceSave(Slot(a), Convert.FromBase64String(S(a, "data"))); return VoiceStatus();
            case "voice.import":
            {
                int slot = Slot(a); var f = PickWav?.Invoke(); if (string.IsNullOrEmpty(f)) return VoiceStatus();
                VoiceSave(slot, await File.ReadAllBytesAsync(f)); return VoiceStatus();
            }
            case "voice.get": { var f = VoiceFile(Slot(a)); if (!File.Exists(f)) throw new Exception("Messaggio non registrato"); return new { data = Convert.ToBase64String(await File.ReadAllBytesAsync(f)) }; }
            case "voice.delete": { var f = VoiceFile(Slot(a)); if (File.Exists(f)) File.Delete(f); return VoiceStatus(); }
            case "voice.play": { int s = Slot(a); await Task.Run(() => VoicePlay(s)); return VoiceStatus(); }
            case "voice.stop": await Task.Run(VoiceStop); return VoiceStatus();

            case "prop.query": return PropQuery(a);
            case "awards.missing": return Missing(a);
            case "sync.enqueue":
            {
                var svc = S(a, "service"); if (!Online.StatusCol.ContainsKey(svc)) throw new Exception("Servizio sconosciuto");
                var ids = ((a as JsonObject)?["ids"] as JsonArray)?.Select(n => long.TryParse(n?.ToString(), out var x) ? x : 0).Where(x => x > 0).ToList() ?? [];
                foreach (var id in ids) _db.Enqueue(id, svc);
                _ = Task.Run(ProcessQueue); return new { queued = ids.Count };
            }

            case "swr.status": return SwrStatus();
            case "swr.set": SetSection("swr", a, "on"); return SwrStatus();

            case "backup.full": { var r = await FullNow("a mano"); return r; }
            case "backup.list": return BackupList();
            case "backup.set": SetSection("backup", a, "auto", "cloud", "rec", "keep"); return BackupList();
            case "backup.pickFolder": return new { folder = PickFolder?.Invoke() ?? "" };
            case "backup.pickFile": return new { file = PickFile?.Invoke("Copia di sicurezza di DxStation|*.zip") ?? "" };
            case "backup.restore":
            {
                var f = S(a, "file"); if (!File.Exists(f)) throw new Exception("File non trovato");
                PanicStop(); var info = await Task.Run(() => FullBackup.Stage(_dataDir, f));
                Log($"Ripristino preparato da {f}: {info.Qsos} QSO del {info.Created:yyyy-MM-dd HH:mm} UTC");
                if (Restart != null) _ = Task.Delay(400).ContinueWith(_ => Restart());
                return new { staged = true, qsos = info.Qsos, restart = Restart != null };
            }
            default: return null;
        }
    }
}
