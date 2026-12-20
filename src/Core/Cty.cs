using System.Text.RegularExpressions;

namespace DxStation.Core;

public sealed record Entity(string Prefix, string Name, int Dxcc, string Cont, int Cq, int Itu, double Lat, double Lon);

/// <summary>Risoluzione del paese DXCC dal nominativo usando cty.csv di country-files.com.</summary>
public sealed partial class Cty
{
    private readonly Dictionary<string, Entity> _prefixes = new();
    private readonly Dictionary<string, Entity> _exact = new();
    private readonly Dictionary<int, Entity> _byDxcc = new();
    public int EntityCount => _byDxcc.Count;
    public string Version { get; private set; } = "";

    [GeneratedRegex(@"\((\d+)\)")] private static partial Regex CqRx();
    [GeneratedRegex(@"\[(\d+)\]")] private static partial Regex ItuRx();
    [GeneratedRegex(@"<(-?[\d.]+)/(-?[\d.]+)>")] private static partial Regex LlRx();
    [GeneratedRegex(@"\{(\w\w)\}")] private static partial Regex ContRx();
    [GeneratedRegex(@"[\(\[<\{~].*$")] private static partial Regex TailRx();

    public static Cty Load(string path) => Parse(File.ReadAllText(path));

    public static Cty Parse(string csv)
    {
        var cty = new Cty();
        foreach (var raw in csv.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0) continue;
            var f = line.TrimEnd(';').Split(',', 10);
            if (f.Length < 10 || !int.TryParse(f[2], out int dxcc)) continue;
            bool waeOnly = f[0].StartsWith('*');
            var baseEnt = new Entity(f[0].TrimStart('*'), f[1], dxcc, f[3], (int)Geo.ParseDouble(f[4]),
                (int)Geo.ParseDouble(f[5]), Geo.ParseDouble(f[6]), -Geo.ParseDouble(f[7]));
            if (!waeOnly) cty._byDxcc.TryAdd(dxcc, baseEnt);
            foreach (var a in f[9].Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                var alias = a;
                bool exact = alias.StartsWith('=');
                if (exact) alias = alias[1..];
                var ent = baseEnt;
                var m = CqRx().Match(alias); if (m.Success) ent = ent with { Cq = int.Parse(m.Groups[1].Value) };
                m = ItuRx().Match(alias); if (m.Success) ent = ent with { Itu = int.Parse(m.Groups[1].Value) };
                m = LlRx().Match(alias);
                if (m.Success) ent = ent with { Lat = Geo.ParseDouble(m.Groups[1].Value), Lon = -Geo.ParseDouble(m.Groups[2].Value) };
                m = ContRx().Match(alias); if (m.Success) ent = ent with { Cont = m.Groups[1].Value };
                var key = TailRx().Replace(alias, "").ToUpperInvariant();
                if (key.Length == 0) continue;
                if (exact)
                {
                    if (key.StartsWith("VER") && key.Length == 11) { cty.Version = key[3..]; continue; }
                    if (key == "VERSION") continue;
                    cty._exact[key] = ent;
                }
                else cty._prefixes[key] = ent;
            }
        }
        return cty;
    }

    public Entity? ByDxcc(int dxcc) => _byDxcc.GetValueOrDefault(dxcc);
    public IEnumerable<Entity> Entities => _byDxcc.Values;

    private static readonly HashSet<string> Suffixes = new() { "P", "M", "QRP", "QRPP", "A", "B", "LH", "R", "J", "T" };

    public Entity? Lookup(string? callsign)
    {
        if (string.IsNullOrWhiteSpace(callsign)) return null;
        var call = callsign.Trim().ToUpperInvariant();
        if (_exact.TryGetValue(call, out var ex)) return ex;
        var target = call;
        if (call.Contains('/'))
        {
            var parts = call.Split('/', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Any(p => p is "MM" or "AM")) return null; // marittimo/aeronautico mobile: nessun paese
            var cands = parts.Where(p => !Suffixes.Contains(p) && !p.All(char.IsDigit)).ToList();
            if (cands.Count == 0) return null;
            // con due parti significative il prefisso del paese è quella più corta (EA8/IK1ABC, IK1ABC/EA8)
            target = cands.OrderBy(p => p.Length).First();
            if (_exact.TryGetValue(target, out ex)) return ex;
        }
        for (int len = target.Length; len >= 1; len--)
            if (_prefixes.TryGetValue(target[..len], out var e)) return e;
        return null;
    }
}
