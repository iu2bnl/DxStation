using System.Text.Json;

namespace DxStation.Core.Dx;

public enum DxStatus { Planned, Active, Ended, Undated }

/// <summary>Una DXpedition annunciata da una o più fonti.</summary>
public sealed class Dxpedition
{
    public string Callsign { get; set; } = "";
    /// <summary>Nome dell'entità come scritto dalla fonte.</summary>
    public string EntityName { get; set; } = "";
    public DateTime? StartUtc { get; set; }
    public DateTime? EndUtc { get; set; }
    public string Bands { get; set; } = "";
    public string Modes { get; set; } = "";
    public string QslVia { get; set; } = "";
    public string Url { get; set; } = "";
    public string Iota { get; set; } = "";
    public string Info { get; set; } = "";
    public bool IsSpecialEvent { get; set; }
    public List<string> Sources { get; set; } = new();

    /// <summary>Entità DXCC risolta dal nominativo (non serializzata nella cache).</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public Entity? Entity { get; set; }

    public DxStatus StatusAt(DateTime nowUtc)
    {
        if (StartUtc is null && EndUtc is null) return DxStatus.Undated;
        var today = nowUtc.Date;
        if (EndUtc is { } e && e.Date < today) return DxStatus.Ended;
        if (StartUtc is { } s && s.Date > today) return DxStatus.Planned;
        return DxStatus.Active;
    }
}

public interface IDxpeditionSource
{
    string Name { get; }
    Task<IReadOnlyList<Dxpedition>> FetchAsync(HttpClient http, CancellationToken ct);
}

public sealed record SourceStatus(string Name, bool Ok, bool FromCache, DateTime? FetchedUtc, int Count, string Error);

/// <summary>Interroga le fonti, usa l'ultima copia se una non risponde, unisce gli annunci e riconosce le entità.</summary>
public sealed class DxpeditionService(HttpClient http, string cacheDir, Action<string> log, IDxpeditionSource[]? sources = null)
{
    // l'ordine è la priorità dei campi nell'unione
    private readonly IDxpeditionSource[] _sources = sources ?? [new DxZoneSource(), new Dx425Source(), new Ng3kSource(), new DxWorldSource()];
    private readonly Dictionary<string, string> _logged = new();
    private sealed record Cached(DateTime FetchedUtc, List<Dxpedition> Items);
    private string FileOf(string name) => Path.Combine(cacheDir, "dx-" + string.Concat(name.Where(char.IsLetterOrDigit)).ToLowerInvariant() + ".json");

    private void LogOnce(string source, string msg) { if (_logged.GetValueOrDefault(source) == msg) return; _logged[source] = msg; log(msg); }

    public async Task<(List<Dxpedition> Items, List<SourceStatus> Sources, List<string> Fresh)> Refresh(Cty cty, bool offline, CancellationToken ct = default)
    {
        Directory.CreateDirectory(cacheDir);
        var results = await Task.WhenAll(_sources.Select(async src =>
        {
            string error = "";
            if (!offline)
                try
                {
                    var got = await src.FetchAsync(http, ct);
                    if (got.Count == 0) throw new InvalidDataException("nessuna voce riconosciuta (formato cambiato?)");
                    var c = new Cached(DateTime.UtcNow, got.ToList());
                    await File.WriteAllTextAsync(FileOf(src.Name), JsonSerializer.Serialize(c), ct);
                    LogOnce(src.Name, $"Fonte {src.Name}: {got.Count} voci");
                    return (c.Items, new SourceStatus(src.Name, true, false, c.FetchedUtc, got.Count, ""));
                }
                catch (Exception ex) when (!ct.IsCancellationRequested) { error = ex.Message; LogOnce(src.Name, $"Fonte {src.Name} non disponibile: {ex.Message}"); }
            Cached? old = null;
            try { if (File.Exists(FileOf(src.Name))) old = JsonSerializer.Deserialize<Cached>(await File.ReadAllTextAsync(FileOf(src.Name), ct)); } catch (JsonException) { }
            return (old?.Items ?? [], new SourceStatus(src.Name, false, old != null, old?.FetchedUtc, old?.Items.Count ?? 0, error));
        }));
        var merged = DxpeditionMerger.Merge(results.Select(r => r.Item1));
        foreach (var d in merged) d.Entity = Resolve(cty, d.Callsign, d.EntityName);

        // annunciate da poco: mai viste prima (la prima volta si registra tutto senza segnalarlo)
        var known = Path.Combine(cacheDir, "dx-known.json"); var seen = new HashSet<string>(); bool first = !File.Exists(known);
        try { if (!first) seen = JsonSerializer.Deserialize<HashSet<string>>(await File.ReadAllTextAsync(known, ct)) ?? []; } catch (JsonException) { first = true; }
        var fresh = new List<string>(); int before = seen.Count; var now = DateTime.UtcNow;
        foreach (var d in merged.Where(d => !d.IsSpecialEvent))
            if (seen.Add(d.Callsign + "|" + ((d.StartUtc ?? d.EndUtc)?.Year.ToString() ?? "")) && !first && d.StatusAt(now) is DxStatus.Planned or DxStatus.Undated) fresh.Add(d.Callsign);
        if (seen.Count != before && merged.Count > 0) await File.WriteAllTextAsync(known, JsonSerializer.Serialize(seen), ct);
        return (merged, results.Select(r => r.Item2).ToList(), fresh);
    }

    private static readonly HashSet<string> Noise = ["island", "islands", "is", "i", "1", "and", "the", "of"];
    private static string NameKey(string? s) => string.Join(" ", System.Text.RegularExpressions.Regex.Split((s ?? "").ToLowerInvariant(), "[^a-z0-9]+").Where(t => t.Length > 0 && !Noise.Contains(t)));

    /// <summary>Se la fonte scrive il nome di un'entità DXCC vale quello: i nominativi nuovi (3Y0L, VP0SG…) spesso non sono ancora nel file dei paesi.</summary>
    public static Entity? Resolve(Cty cty, string call, string name)
    {
        var key = NameKey(name);
        if (key.Length > 0 && cty.Entities.Where(e => NameKey(e.Name) == key).Take(2).ToList() is { Count: 1 } one) return one[0];
        return cty.Lookup(call);
    }
}

/// <summary>Un solo avviso quando una DXpedition compare on air: si ripete solo dopo una pausa più lunga di <see cref="Window"/>.</summary>
public sealed class AlertEngine
{
    public static readonly TimeSpan Window = TimeSpan.FromMinutes(15);
    private readonly Dictionary<string, DateTime> _last = new(StringComparer.Ordinal);

    public bool IsNew(string call, DateTime now)
    {
        var key = CallsignUtil.Normalize(call);
        bool on = _last.TryGetValue(key, out var last) && now - last <= Window;
        _last[key] = now; return !on;
    }
    public static bool IsFavorite(Dxpedition d, IEnumerable<string> favorites) => favorites.Any(f =>
        f.Equals(d.Callsign, StringComparison.OrdinalIgnoreCase) || f.Equals(d.EntityName, StringComparison.OrdinalIgnoreCase) ||
        (d.Entity is { } e && (f.Equals(e.Name, StringComparison.OrdinalIgnoreCase) || f.Equals(e.Prefix, StringComparison.OrdinalIgnoreCase))));
}

/// <summary>Suoni dell'avviso, generati dal programma come WAV mono a 16 bit.</summary>
public static class AlertSounds
{
    public static byte[] Morse() => MorseWav("-.. -..-", 750, 22);
    public static byte[] Chime() => Tones((660, 120), (0, 40), (880, 120), (0, 40), (1175, 260));

    public static byte[] MorseWav(string code, int tone, int wpm)
    {
        int unit = 1200 / wpm; var p = new List<(int, int)>();
        foreach (var c in code) { if (c == ' ') { p.Add((0, unit * 2)); continue; } p.Add((tone, c == '-' ? unit * 3 : unit)); p.Add((0, unit)); }
        return Tones([.. p]);
    }

    public static byte[] Tones(params (int Hz, int Ms)[] parts)
    {
        const int rate = 22050; var s = new List<short>();
        foreach (var (hz, ms) in parts)
        {
            int n = rate * ms / 1000, ramp = Math.Max(1, Math.Min(n / 4, rate * 4 / 1000));
            for (int i = 0; i < n; i++) s.Add(hz == 0 ? (short)0 : (short)(Math.Sin(2 * Math.PI * hz * i / rate) * Math.Min(1.0, Math.Min(i, n - 1 - i) / (double)ramp) * 0.55 * short.MaxValue));
        }
        using var ms2 = new MemoryStream(); using var w = new BinaryWriter(ms2); int len = s.Count * 2;
        w.Write("RIFF"u8); w.Write(36 + len); w.Write("WAVEfmt "u8); w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16);
        w.Write("data"u8); w.Write(len); foreach (var x in s) w.Write(x);
        w.Flush(); return ms2.ToArray();
    }
}

/// <summary>Riserva per gli spot quando nessun nodo è collegato: l'elenco pubblico di DXSummit.</summary>
public static class DxSummit
{
    public const string Url = "http://www.dxsummit.fi/api/v1/spots?limit=50";
    public static List<(DateTime Time, Spot Spot)> Parse(string json, ref long lastId)
    {
        var list = new List<(long Id, DateTime T, Spot S)>(); using var doc = JsonDocument.Parse(json); long last = lastId;
        string G(JsonElement e, string k) => e.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";
        foreach (var e in doc.RootElement.EnumerateArray())
        {
            long id = e.TryGetProperty("id", out var i) && i.TryGetInt64(out var v) ? v : 0;
            if (id <= last || G(e, "dx_call").Length == 0 || !e.TryGetProperty("frequency", out var f) || f.ValueKind != JsonValueKind.Number) continue;
            var t = DateTime.TryParse(G(e, "time"), System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeUniversal | System.Globalization.DateTimeStyles.AdjustToUniversal, out var p) ? p : DateTime.UtcNow;
            list.Add((id, t, new Spot(G(e, "de_call").ToUpperInvariant(), f.GetDouble(), G(e, "dx_call").ToUpperInvariant(), G(e, "info"), t.ToString("HHmm"))));
        }
        list.Sort((a, b) => a.Id.CompareTo(b.Id)); if (list.Count > 0) lastId = list[^1].Id;
        return list.Select(x => (x.T, x.S)).ToList();
    }
}

/// <summary>Contest della settimana dal WA7BNM Contest Calendar: il feed si scarica al più ogni 6 ore e se ne tiene una copia.</summary>
public static class ContestFeed
{
    public const string Url = "https://www.contestcalendar.com/weeklycontcustom.php";
    public static async Task<(List<IcsEvent> Events, DateTime? Fetched)> Load(HttpClient http, string cacheDir, bool offline, Action<string> log)
    {
        var file = Path.Combine(cacheDir, "wa7bnm-week.ics");
        if (!offline && (!File.Exists(file) || DateTime.UtcNow - File.GetLastWriteTimeUtc(file) > TimeSpan.FromHours(6)))
            try
            {
                var text = await http.GetStringAsync(Url);
                if (text.Contains("BEGIN:VCALENDAR", StringComparison.OrdinalIgnoreCase)) { Directory.CreateDirectory(cacheDir); await File.WriteAllTextAsync(file, text); }
            }
            catch (Exception ex) { log("WA7BNM non raggiungibile: " + ex.Message); }
        return File.Exists(file) ? (IcsParser.Parse(await File.ReadAllTextAsync(file)), File.GetLastWriteTimeUtc(file)) : ([], null);
    }
}
