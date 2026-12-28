using System.Globalization;
using System.Text.Json.Nodes;

namespace DxStation.Core;

/// <summary>
/// Sincronizzazione automatica: a intervalli scelti dall'operatore mette in coda i QSO non ancora inviati ai servizi attivi
/// e ne scarica le conferme (e da QRZ i QSO che mancano nel log). Senza messaggi a ogni giro: l'esito si legge nella pagina Sincronizzazione.
/// </summary>
public sealed partial class Backend
{
    /// <summary>Intervalli fra un giro e l'altro, in minuti. Non meno di mezz'ora, per non pesare sui servizi.</summary>
    public static readonly int[] AutoSyncChoices = [30, 60, 120, 360, 720, 1440];
    private static readonly string[] Downloadable = ["lotw", "eqsl", "qrz", "clublog"];
    private int _autoSyncBusy;

    private (bool Up, bool Down, int Every) AutoSyncCfg()
    {
        try
        {
            var o = JsonNode.Parse(_db.GetSetting("sync.auto") ?? "{}") as JsonObject;
            int every = (int?)o?["every"] ?? 60;
            return ((bool?)o?["up"] ?? false, (bool?)o?["down"] ?? false, AutoSyncChoices.Contains(every) ? every : 60);
        }
        catch { return (false, false, 60); }
    }

    private DateTime? AutoSyncLast() =>
        DateTime.TryParse(_db.GetSetting("sync.autoLast"), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var d) ? d : null;

    /// <summary>È ora del prossimo giro? Il timer passa ogni 5 minuti: un minuto di margine evita di saltare un giro intero.</summary>
    public static bool AutoSyncDue(DateTime? last, DateTime now, int every) => last == null || (now - last.Value).TotalMinutes >= every - 1;

    private object AutoSyncSet(JsonNode? a)
    {
        var (up, down, every) = AutoSyncCfg();
        if ((a as JsonObject)?["up"] is JsonValue u) up = (bool)u;
        if ((a as JsonObject)?["down"] is JsonValue d) down = (bool)d;
        if (int.TryParse(S(a, "every"), out var e) && AutoSyncChoices.Contains(e)) every = e;
        _db.SetSetting("sync.auto", new JsonObject { ["up"] = up, ["down"] = down, ["every"] = every }.ToJsonString());
        Log($"Sincronizzazione automatica: carica {(up ? "sì" : "no")}, scarica {(down ? "sì" : "no")}, ogni {every} minuti");
        if (up || down) _ = Task.Run(() => AutoSync(false));
        return SyncStatus();
    }

    private object AutoSyncStatus()
    {
        var (up, down, every) = AutoSyncCfg(); var last = AutoSyncLast();
        return new
        {
            up, down, every, choices = AutoSyncChoices, busy = _autoSyncBusy == 1,
            last = last?.ToString("o") ?? "", next = up || down ? (last ?? DateTime.UtcNow).AddMinutes(every).ToString("o") : "",
            result = _db.GetSetting("sync.autoResult") ?? "",
        };
    }

    /// <summary>Un giro di sincronizzazione, se è ora (o subito con force).</summary>
    private async Task AutoSync(bool force)
    {
        if (Environment.GetEnvironmentVariable("DXSTATION_OFFLINE") == "1") return;
        var (up, down, every) = AutoSyncCfg();
        if (!up && !down || !force && !AutoSyncDue(AutoSyncLast(), DateTime.UtcNow, every)) return;
        if (Interlocked.Exchange(ref _autoSyncBusy, 1) == 1) return;
        var notes = new List<string>();
        try
        {
            _db.SetSetting("sync.autoLast", DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture));
            Emit("sync", SyncStatus(_queueLock.CurrentCount == 0));
            if (up)
            {
                foreach (var (svc, col) in Online.StatusCol)
                {
                    if (!CfgBool(svc + ".enabled") || _blocked.Contains(svc)) continue;
                    var ids = _db.NotSent(col); foreach (var id in ids) _db.Enqueue(id, svc);
                    if (ids.Count > 0) notes.Add($"{ServiceName(svc)}: {ids.Count} QSO da caricare");
                }
                await ProcessQueue();
            }
            if (down)
                foreach (var s in Downloadable.Where(s => CfgBool(s + ".enabled")))
                {
                    try
                    {
                        var r = await DownloadConfirmations(s, quiet: true);
                        int N(string k) => r.GetType().GetProperty(k)?.GetValue(r) is { } v ? Convert.ToInt32(v, CultureInfo.InvariantCulture) : 0;
                        notes.Add(s == "qrz" ? $"QRZ.com: {N("added")} QSO aggiunti, {N("confirmed")} confermati"
                            : s == "clublog" ? $"Club Log: {N("lotw")} conferme LoTW nuove" : $"{ServiceName(s)}: {N("matched")} conferme");
                    }
                    catch (Exception ex) { notes.Add($"{ServiceName(s)}: {ex.Message}"); }
                }
            if (notes.Count == 0) notes.Add("niente da fare");
        }
        catch (Exception ex) { notes.Add("errore: " + ex.Message); }
        finally
        {
            var text = DateTime.UtcNow.ToString("HH:mm", CultureInfo.InvariantCulture) + " UTC · " + string.Join(" · ", notes);
            _db.SetSetting("sync.autoResult", text); Log("Sincronizzazione automatica: " + text);
            Interlocked.Exchange(ref _autoSyncBusy, 0);
            Emit("sync", SyncStatus(_queueLock.CurrentCount == 0));
        }
    }
}
