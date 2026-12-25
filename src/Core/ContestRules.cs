using System.Text.RegularExpressions;

namespace DxStation.Core;

/// <summary>Dove vale un moltiplicatore: una volta sola, per banda, per modo oppure per banda e modo.</summary>
public enum MultScope { Once, Band, Mode, BandMode }

/// <summary>Un collegamento visto dalle regole di un contest.</summary>
public sealed class ContestQso
{
    public required string Call { get; init; }
    public required string Band { get; init; }
    /// <summary>CW, PH, RY oppure DG.</summary>
    public required string Kind { get; init; }
    public Entity? Me { get; init; }
    public Entity? Dx { get; init; }
    /// <summary>Prefisso del paese DXCC, senza le divisioni della lista WAE.</summary>
    public string Dxcc { get; init; } = "";
    public string MyExch { get; init; } = "";
    public string MyGrid { get; init; } = "";
    /// <summary>Pezzi dello scambio ricevuto, per tipo (nr, cq, itu, prov…).</summary>
    public Dictionary<string, string> Got { get; init; } = new();
    public bool Mm => Call.EndsWith("/MM");
    public string G(string k) => Got.GetValueOrDefault(k, "");
    public bool SameCountry => Me != null && Dx != null && Me.Name == Dx.Name;
    public bool SameCont => Me != null && Dx != null && Me.Cont == Dx.Cont;
}

/// <summary>Regolamento di un contest: scambio, punti e moltiplicatori.</summary>
public sealed class ContestRule
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    /// <summary>Nome per Cabrillo e per CONTEST_ID.</summary>
    public required string Cabrillo { get; init; }
    /// <summary>Nome nel calendario dei contest, per date e orari.</summary>
    public string Catalog { get; init; } = "";
    public string[] Bands { get; init; } = Hf;
    /// <summary>Modi ammessi: CW, PH, RY, DG.</summary>
    public string[] Kinds { get; init; } = ["CW", "PH"];
    /// <summary>Che cosa si trasmette dopo il rapporto: nr, cq, itu, prov, asc, pwr, age, grid, text oppure due insieme («nr grid»).</summary>
    public string Sent { get; init; } = "nr";
    public bool DupeByMode { get; init; }
    public MultScope Scope { get; init; } = MultScope.Band;
    /// <summary>Pezzi che la stazione collegata deve mandare; con «?» in fondo sono facoltativi.</summary>
    public required Func<ContestQso, string[]> Need { get; init; }
    public required Func<ContestQso, int> Points { get; init; }
    public required Func<ContestQso, IEnumerable<(string Type, string Key)>> Mults { get; init; }
    public string Note { get; init; } = "";

    public static readonly string[] Hf = ["160m", "80m", "40m", "20m", "15m", "10m"];
    public static readonly string[] Hf5 = ["80m", "40m", "20m", "15m", "10m"];
}

/// <summary>I contest conosciuti, dai regolamenti pubblicati dagli organizzatori.</summary>
public static class ContestRules
{
    public const string Zone = "Zone", Country = "Paesi", Prefix = "Prefissi", Prov = "Province", Section = "Sezioni", State = "Stati", Oblast = "Oblast", Island = "IOTA", Hq = "HQ";

    private static readonly HashSet<string> Low = ["160m", "80m", "40m"];
    private static bool Ve(ContestQso q) => q.Dx?.Dxcc == 1;
    private static bool W(ContestQso q) => q.Dx?.Dxcc == 291;
    private static bool Italian(ContestQso q) => q.Dx?.Dxcc is 248 or 225;
    private static bool Russian(ContestQso q) => q.Dx?.Dxcc is 54 or 15 or 126 or 61;
    private static bool BothNa(ContestQso q) => q.Me?.Cont == "NA" && q.Dx?.Cont == "NA";
    private static string CqZone(ContestQso q) => int.TryParse(q.G("cq"), out var z) ? z.ToString("00") : q.Dx is { } e ? e.Cq.ToString("00") : "";
    private static IEnumerable<(string, string)> One(string type, string key) => key.Length > 0 ? [(type, key)] : [];
    private static IEnumerable<(string, string)> CountryOf(ContestQso q) => q.Mm || q.Dx == null ? [] : [(Country, q.Dx.Prefix)];

    /// <summary>Prefisso secondo il regolamento WPX: IK1ABC/3 vale IK3.</summary>
    public static string Wpx(string call)
    {
        var p = call.ToUpperInvariant().Split('/');
        if (p.Length == 2 && p[1].Length == 1 && char.IsDigit(p[1][0]))
        {
            var b = Geo.WpxPrefix(p[0]); int i = b.Length; while (i > 0 && char.IsDigit(b[i - 1])) i--;
            return b[..i] + p[1];
        }
        return Geo.WpxPrefix(call);
    }

    private static ContestRule CqWw(string id, string kind, string catalog)
    {
        bool rtty = kind == "RY";
        return new()
        {
            Id = id, Name = "CQ World Wide DX " + (kind == "PH" ? "SSB" : rtty ? "RTTY" : "CW"), Cabrillo = id, Catalog = catalog, Bands = rtty ? ContestRule.Hf5 : ContestRule.Hf, Kinds = [kind], Sent = "cq",
            Need = q => rtty && (W(q) || Ve(q)) ? ["cq", "state"] : ["cq"],
            Points = q => q.Mm ? 3 : q.Dx == null ? 0 : q.SameCountry ? (rtty ? 1 : 0) : !q.SameCont ? 3 : rtty || BothNa(q) ? 2 : 1,
            Mults = q => One(Zone, CqZone(q)).Concat(CountryOf(q)).Concat(rtty && (W(q) || Ve(q)) ? One(State, q.G("state")) : []),
        };
    }

    private static ContestRule CqWpx(string id, string kind, string catalog)
    {
        bool rtty = kind == "RY";
        return new()
        {
            Id = id, Name = "CQ WW WPX " + (kind == "PH" ? "SSB" : rtty ? "RTTY" : "CW"), Cabrillo = id, Catalog = catalog, Bands = rtty ? ContestRule.Hf5 : ContestRule.Hf, Kinds = [kind], Sent = "nr", Scope = MultScope.Once,
            Need = _ => ["nr"],
            Points = q =>
            {
                int low = Low.Contains(q.Band) ? 2 : 1;
                if (q.SameCountry) return rtty ? low : 1;
                return (!q.SameCont ? 3 : rtty || BothNa(q) ? 2 : 1) * low;
            },
            Mults = q => One(Prefix, Wpx(q.Call)),
        };
    }

    private static ContestRule Cq160(string id, string kind, string catalog) => new()
    {
        Id = id, Name = "CQ 160 metri " + (kind == "PH" ? "SSB" : "CW"), Cabrillo = id, Catalog = catalog, Bands = ["160m"], Kinds = [kind], Sent = "cq",
        Need = q => W(q) || Ve(q) ? ["state"] : ["cq?"],
        Points = q => q.Mm ? 5 : q.Dx == null ? 0 : q.SameCountry ? 2 : q.SameCont ? 5 : 10,
        Mults = q => W(q) || Ve(q) ? One(State, q.G("state")) : CountryOf(q),
    };

    private static ContestRule ArrlDx(string id, string kind, string catalog) => new()
    {
        Id = id, Name = "ARRL International DX " + (kind == "PH" ? "SSB" : "CW"), Cabrillo = id, Catalog = catalog, Kinds = [kind], Sent = "pwr",
        Need = q => W(q) || Ve(q) ? ["state"] : ["text?"],
        Points = q => W(q) || Ve(q) ? 3 : 0,
        Mults = q => W(q) || Ve(q) ? One(State, q.G("state")) : [],
        Note = "Valgono solo i collegamenti con Stati Uniti e Canada (Alaska e Hawaii esclusi).",
    };

    private static ContestRule AllAsian(string id, string kind, string catalog) => new()
    {
        Id = id, Name = "All Asian DX " + (kind == "PH" ? "SSB" : "CW"), Cabrillo = id, Catalog = catalog, Kinds = [kind], Sent = "age",
        Need = _ => ["age"],
        Points = q => q.Dx?.Cont != "AS" ? 0 : q.Band switch { "160m" => 3, "80m" or "10m" => 2, _ => 1 },
        Mults = q => q.Dx?.Cont == "AS" ? One(Prefix, Wpx(q.Call)) : [],
        Note = "Valgono solo i collegamenti con l'Asia. Il nome Cabrillo non è nel regolamento: controllalo prima di inviare il log.",
    };

    public static readonly IReadOnlyList<ContestRule> All =
    [
        CqWw("CQ-WW-SSB", "PH", "CQ Worldwide DX Contest, SSB"), CqWw("CQ-WW-CW", "CW", "CQ Worldwide DX Contest, CW"), CqWw("CQ-WW-RTTY", "RY", "CQ Worldwide DX Contest, RTTY"),
        CqWpx("CQ-WPX-SSB", "PH", "CQ WW WPX Contest, SSB"), CqWpx("CQ-WPX-CW", "CW", "CQ WW WPX Contest, CW"), CqWpx("CQ-WPX-RTTY", "RY", "CQ WW WPX Contest, RTTY"),
        Cq160("CQ-160-CW", "CW", "CQ 160-Meter Contest, CW"), Cq160("CQ-160-SSB", "PH", "CQ 160-Meter Contest, SSB"),
        new()
        {
            Id = "ARI-DX", Name = "ARI International DX", Cabrillo = "ARI-DX", Catalog = "ARI International DX Contest", Kinds = ["CW", "PH", "RY"], Sent = "prov", DupeByMode = true,
            Need = q => Italian(q) ? ["prov"] : ["nr"],
            Points = q => Italian(q) ? 10 : q.Dx == null || q.SameCountry ? 0 : q.SameCont ? 1 : 3,
            Mults = q => Italian(q) ? One(Prov, q.G("prov")) : q.Mm || q.Dx == null ? [] : [(Country, q.Dxcc)],
            Note = "Punti e moltiplicatori dal calendario WA7BNM: confrontali con il regolamento ARI dell'anno.",
        },
        new()
        {
            Id = "ARI-SEZIONI", Name = "Contest delle Sezioni ARI", Cabrillo = "ARI-SEZIONI", Catalog = "Contest Sezioni ARI HF", Kinds = ["CW", "PH", "RY"], Sent = "asc", DupeByMode = true, Scope = MultScope.BandMode,
            Need = _ => ["asc"],
            Points = q => !Italian(q) ? 0 : q.Band switch { "40m" => 1, "80m" or "20m" => 2, "160m" or "15m" => 3, "10m" => 4, _ => 0 },
            Mults = q => Italian(q) ? One(Section, q.G("asc")) : [],
            Note = "Valgono solo le stazioni italiane. Il nome Cabrillo non è nel regolamento: controllalo prima di inviare il log. In LOCATION va il codice della tua sezione.",
        },
        new()
        {
            Id = "ARI-40-80", Name = "Contest 40/80", Cabrillo = "ARI-40-80", Catalog = "Contest ARI 40/80", Bands = ["80m", "40m"], Kinds = ["CW", "PH", "RY"], Sent = "prov", DupeByMode = true, Scope = MultScope.BandMode,
            Need = _ => ["prov"],
            Points = q => !Italian(q) ? 0 : q.Kind switch { "CW" => 3, "RY" => 2, _ => 1 },
            Mults = q => Italian(q) ? One(Prov, q.G("prov")) : [],
            Note = "Valgono solo le stazioni italiane. In LOCATION va il codice della tua sezione, oppure NM se non sei iscritto.",
        },
        new()
        {
            Id = "IARU-HF", Name = "IARU HF World Championship", Cabrillo = "IARU-HF", Catalog = "IARU HF World Championship", Sent = "itu", DupeByMode = true,
            Need = _ => ["ituhq"],
            Points = q => q.G("hq").Length > 0 ? 1 : MyItu(q) == Itu(q) ? 1 : q.SameCont ? 3 : 5,
            Mults = q => q.G("hq").Length > 0 ? One(Hq, q.G("hq")) : One(Zone, Itu(q)),
            Note = "Le stazioni HQ mandano la sigla della loro associazione al posto della zona ITU.",
        },
        ArrlDx("ARRL-DX-CW", "CW", "ARRL International DX Contest, CW"), ArrlDx("ARRL-DX-SSB", "PH", "ARRL International DX Contest, SSB"),
        new()
        {
            Id = "ARRL-10", Name = "ARRL 10 metri", Cabrillo = "ARRL-10", Catalog = "ARRL 10-Meter Contest", Bands = ["10m"], Sent = "nr", DupeByMode = true, Scope = MultScope.Mode,
            Need = q => q.Mm ? ["text"] : StateSide(q) ? ["state"] : ["nr"],
            Points = q => q.Kind == "CW" ? 4 : 2,
            Mults = q => q.Mm ? One("ITU", q.G("text")) : StateSide(q) ? One(State, q.G("state")) : q.Dx == null ? [] : [(Country, q.Dxcc)],
        },
        new()
        {
            Id = "RDXC", Name = "Russian DX Contest", Cabrillo = "RDXC", Catalog = "Russian DX Contest", Sent = "nr", DupeByMode = true,
            Need = q => Russian(q) ? ["obl"] : ["nr"],
            Points = q => q.Mm ? 5 : q.Dx == null ? 0 : Russian(q) ? 10 : q.SameCountry ? 2 : q.SameCont ? 3 : 5,
            Mults = q => (Russian(q) ? One(Oblast, q.G("obl")) : []).Concat(CountryOf(q)),
        },
        new()
        {
            Id = "RSGB-IOTA", Name = "RSGB IOTA", Cabrillo = "RSGB-IOTA", Catalog = "RSGB IOTA Contest", Bands = ContestRule.Hf5, Sent = "nr iota", DupeByMode = true, Scope = MultScope.BandMode,
            Need = _ => ["nr", "iota?"],
            Points = q => q.G("iota") is { Length: > 0 } i ? (i == IotaRef(q.MyExch) ? 5 : 15) : IotaRef(q.MyExch).Length > 0 ? 5 : 2,
            Mults = q => One(Island, q.G("iota")),
            Note = "Se operi da un'isola scrivi il riferimento IOTA nello scambio (es. EU025): cambiano anche i punti.",
        },
        AllAsian("AA-CW", "CW", "All Asian DX Contest, CW"), AllAsian("AA-SSB", "PH", "All Asian DX Contest, SSB"),
        new()
        {
            Id = "VHF", Name = "Contest VHF e UHF (un punto per km)", Cabrillo = "VHF", Bands = ["6m", "4m", "2m", "70cm", "23cm"], Kinds = ["CW", "PH"], Sent = "nr grid",
            Need = _ => ["nr", "grid"], Points = Km, Mults = _ => [],
            Note = "Un punto per chilometro, senza bonus. Scrivi nel nome quello chiesto dal regolamento.",
        },
        new()
        {
            Id = "IAC", Name = "Italian Activity Contest", Cabrillo = "IAC", Bands = ["6m", "4m", "2m", "70cm", "23cm"], Kinds = ["CW", "PH", "DG"], Sent = "grid",
            Need = _ => ["grid"], Points = Km, Mults = _ => [],
            Note = "Contati solo i chilometri: i bonus per i quadratoni nuovi non sono compresi. L'ARI chiede il log in formato EDI, che DxStation non scrive.",
        },
    ];

    private static bool StateSide(ContestQso q) => q.Dx?.Dxcc is 291 or 1 or 6 or 110 or 50;
    private static string Itu(ContestQso q) => int.TryParse(q.G("itu"), out var z) ? z.ToString("00") : q.Dx is { } e ? e.Itu.ToString("00") : "";
    private static string MyItu(ContestQso q) => int.TryParse(q.MyExch, out var z) ? z.ToString("00") : q.Me is { } e ? e.Itu.ToString("00") : "?";
    private static string IotaRef(string s) => Regex.Match(s.ToUpperInvariant(), @"^(AF|AN|AS|EU|NA|OC|SA)-?(\d{1,3})$") is { Success: true } m ? m.Groups[1].Value + "-" + m.Groups[2].Value.PadLeft(3, '0') : "";
    private static int Km(ContestQso q) => Geo.GridToLatLon(q.MyGrid) is { } a && Geo.GridToLatLon(q.G("grid")) is { } b ? Math.Max(1, (int)Math.Ceiling(Geo.DistanceKm(a.Lat, a.Lon, b.Lat, b.Lon))) : 0;

    /// <summary>Contest non in elenco: un punto (o quelli scelti) per QSO e il moltiplicatore scelto.</summary>
    public static ContestRule Generic(string name, int points, string mult, string scope, string sent, bool dupeByMode) => new()
    {
        Id = "", Name = name, Cabrillo = name, Bands = [], Kinds = [], Sent = sent.Length > 0 ? sent : "nr text", DupeByMode = dupeByMode,
        Scope = scope switch { "once" => MultScope.Once, "mode" => MultScope.Mode, "bandmode" => MultScope.BandMode, _ => MultScope.Band },
        Need = _ => ["text?"], Points = _ => points,
        Mults = q => mult switch
        {
            "dxcc" => CountryOf(q), "cq" => One(Zone, q.Dx?.Cq.ToString("00") ?? ""), "wpx" => One(Prefix, Wpx(q.Call)),
            "exch" => One("Scambi", Regex.IsMatch(q.G("text"), "[A-Z]") ? string.Join(' ', q.G("text").Split(' ').Where(x => !x.All(char.IsDigit))) : q.G("text")), _ => [],
        },
    };

    public static ContestRule? ById(string id) => All.FirstOrDefault(r => r.Id == id);

    // ---------- lettura dello scambio ricevuto ----------
    private static readonly HashSet<string> Provinces = [.. ("AG AL AN AO AP AQ AR AT AV BA BG BI BL BN BO BR BS BT BZ CA CB CE CH CI CL CN CO CR CS CT CZ EN FC FE FG FI FM FR GE GO GR IM IS KR LC LE LI LO LT LU MB MC ME MI MN MO MS MT NA NO NU OG OR OT PA PC PD PE PG PI PN PO PR PT PU PV PZ RA RC RE RG RI RM RN RO SA SI SO SP SR SS SU SV TA TE TN TO TP TR TS TV UD VA VB VC VE VI VR VS VT VV").Split(' ')];
    private static readonly HashSet<string> States = [.. ("AL AR AZ CA CO CT DC DE FL GA IA ID IL IN KS KY LA MA MD ME MI MN MO MS MT NC ND NE NH NJ NM NV NY OH OK OR PA RI SC SD TN TX UT VA VT WA WI WV WY AK HI " +
        "NS QC ON MB SK AB BC NT NB NL LB NU YT PE").Split(' ')];
    /// <summary>Tutti i moltiplicatori possibili di un tipo, quando si conoscono; altrimenti vuoto.</summary>
    public static string[] Universe(ContestRule r, string type) => type switch
    {
        Zone when r.Id.StartsWith("CQ-WW") => [.. Enumerable.Range(1, 40).Select(i => i.ToString("00"))],
        Prov => [.. Provinces.Except(["CI", "OG", "OT", "VS"]).Order()], // senza le province sarde soppresse nel 2016
        State when r.Id != "ARRL-10" => [.. States.Except(["AK", "HI"]).Order()], State => [.. States.Order()], _ => [],
    };
    private static readonly Dictionary<string, string> Alias = new() { ["NF"] = "NL", ["PEI"] = "PE", ["NWT"] = "NT", ["QUE"] = "QC", ["PQ"] = "QC", ["LAB"] = "LB", ["VO1"] = "NL", ["VO2"] = "LB", ["ONT"] = "ON" };
    private static readonly Dictionary<string, string> What = new()
    {
        ["nr"] = "il numero progressivo", ["cq"] = "la zona CQ", ["itu"] = "la zona ITU", ["ituhq"] = "la zona ITU o la sigla HQ", ["prov"] = "la provincia", ["asc"] = "il codice della sezione (es. R01)",
        ["state"] = "lo stato o la provincia", ["iota"] = "il riferimento IOTA", ["age"] = "l'età", ["grid"] = "il locatore a 6 caratteri", ["obl"] = "l'oblast", ["text"] = "lo scambio",
    };
    public static string WhatIs(string kind) => What.GetValueOrDefault(kind.TrimEnd('?'), "lo scambio");

    private static bool One(string kind, string x, ContestQso q, Dictionary<string, string> got)
    {
        bool Ok(string k, string v) { got[k] = v; return true; }
        switch (kind)
        {
            case "nr": return x.Length <= 6 && x.All(char.IsDigit) && int.Parse(x) > 0 && Ok("nr", int.Parse(x).ToString());
            case "cq": return int.TryParse(x, out var z) && z is >= 1 and <= 40 && Ok("cq", z.ToString("00"));
            case "itu": return int.TryParse(x, out var i) && i is >= 1 and <= 90 && Ok("itu", i.ToString("00"));
            case "ituhq": return x.All(char.IsDigit) ? One("itu", x, q, got) : Regex.IsMatch(x, "^([A-Z]{2,8}|R[123])$") && Ok("hq", x);
            case "prov": return Provinces.Contains(x) && Ok("prov", x);
            case "asc": return Regex.IsMatch(x, @"^[A-Z]\d\d$") && Ok("asc", x);
            case "state": x = Alias.GetValueOrDefault(x, x); return (q.Dx?.Dxcc == 50 ? Regex.IsMatch(x, "^[A-Z]{2,5}$") : States.Contains(x)) && Ok("state", x);
            case "iota": return IotaRef(x) is { Length: > 0 } r && Ok("iota", r);
            case "age": return Regex.IsMatch(x, @"^\d\d$") && Ok("age", x);
            case "grid": return Regex.IsMatch(x, @"^[A-R]{2}\d\d[A-X]{2}(\d\d)?$") && Ok("grid", x);
            case "obl": return Regex.IsMatch(x, "^[A-Z]{2}$") && Ok("obl", x);
            default: return Ok("text", got.TryGetValue("text", out var t) ? t + " " + x : x);
        }
    }

    /// <summary>Divide lo scambio ricevuto nei pezzi chiesti dal regolamento. Restituisce il motivo se manca o avanza qualcosa.</summary>
    public static string Parse(ContestRule r, ContestQso q, string text)
    {
        q.Got.Clear(); var need = r.Need(q).ToList();
        foreach (var x in text.ToUpperInvariant().Split((char[])[' ', ',', ';'], StringSplitOptions.RemoveEmptyEntries))
        {
            int i = need.FindIndex(k => One(k.TrimEnd('?'), x, q, q.Got));
            if (i < 0) return need.Count == 0 ? $"«{x}» è di troppo" : $"«{x}» non è {WhatIs(need[0])}";
            if (need[i].TrimEnd('?') != "text") need.RemoveAt(i); else need[i] = "text?";
        }
        return need.FirstOrDefault(k => !k.EndsWith('?')) is { } m ? "Manca " + WhatIs(m) : "";
    }
}

/// <summary>Punteggio di un contest: si rifà da capo dai QSO nel log, così correzioni e cancellazioni contano subito.</summary>
public sealed class ContestScore(ContestRule rule, Cty cty, string myCall, string myExch, string myGrid)
{
    public sealed record Row(Dictionary<string, string> Q, string Call, string Band, string Kind, DateTime At, int Points, bool Dupe, string Problem, List<(string Type, string Key)> New);
    public sealed record Verdict(bool Dupe, string Problem, int Points, List<(string Type, string Key)> New, ContestQso Q);

    public ContestRule Rule => rule;
    public List<Row> Rows { get; } = new();
    private readonly HashSet<string> _worked = new(), _mults = new();
    /// <summary>Moltiplicatori presi: tipo, banda (vuota se vale una volta sola), chiave.</summary>
    public List<(string Type, string Band, string Kind, string Key)> Mults { get; } = new();
    public int Points { get; private set; }
    public int Dupes { get; private set; }
    /// <summary>Senza moltiplicatori previsti dal regolamento il punteggio è la somma dei punti.</summary>
    public long Score => Mults.Count > 0 ? (long)Points * Mults.Count : NoMults ? Points : 0;
    private bool NoMults => rule.Id is "VHF" or "IAC" || rule.Id == "" && !Rows.Any(r => rule.Mults(Make(r.Call, r.Band, r.Kind)).Any());
    private readonly Entity? _me = cty.Lookup(myCall);

    public static string KindOf(string mode) => Backend.CabrilloMode(mode) is var m && m == "FM" ? "PH" : m;
    private ContestQso Make(string call, string band, string kind)
    {
        call = call.Trim().ToUpperInvariant(); var dx = call.EndsWith("/MM") ? null : cty.Lookup(call);
        return new() { Call = call, Band = band.ToLowerInvariant(), Kind = kind, Me = _me, Dx = dx, Dxcc = dx == null ? "" : cty.ByDxcc(dx.Dxcc)?.Prefix ?? dx.Prefix, MyExch = myExch, MyGrid = myGrid };
    }
    private string DupeKey(ContestQso q) => q.Call + "|" + q.Band + (rule.DupeByMode ? "|" + q.Kind : "");
    private string MultKey((string Type, string Key) m, ContestQso q) => m.Type + "|" + m.Key + rule.Scope switch { MultScope.Band => "|" + q.Band, MultScope.Mode => "|" + q.Kind, MultScope.BandMode => "|" + q.Band + "|" + q.Kind, _ => "" };

    /// <summary>Che cosa varrebbe adesso questo collegamento.</summary>
    public Verdict Check(string call, string band, string mode, string exch)
    {
        var q = Make(call, band, KindOf(mode)); var why = ContestRules.Parse(rule, q, exch);
        if (rule.Bands.Length > 0 && !rule.Bands.Contains(q.Band)) why = $"{band} non vale in questo contest"; else if (rule.Kinds.Length > 0 && !rule.Kinds.Contains(q.Kind)) why = $"{mode} non vale in questo contest";
        bool dupe = _worked.Contains(DupeKey(q)), off = why.EndsWith("in questo contest");
        if (dupe || off) return new(dupe, why, 0, new(), q);
        int pts = rule.Points(q); List<(string Type, string Key)> l = pts == 0 && rule.Id is not ("CQ-WW-SSB" or "CQ-WW-CW") ? [] : rule.Mults(q).Distinct().Where(m => !_mults.Contains(MultKey(m, q))).ToList();
        return new(false, why, pts, l, q);
    }

    /// <summary>Lo scambio ricevuto come sta nel log.</summary>
    public static string Received(Dictionary<string, string> q) => q.GetValueOrDefault("srx_string", "") is { Length: > 0 } s ? s : q.GetValueOrDefault("srx", "");

    public Row Add(Dictionary<string, string> q)
    {
        string G(string k) => q.GetValueOrDefault(k, ""); var mode = Db.DisplayMode(q);
        var v = Check(G("call"), G("band"), mode, Received(q));
        DateTime.TryParseExact(G("qso_date") + (G("time_on") + "000000")[..6], "yyyyMMddHHmmss", null, System.Globalization.DateTimeStyles.AssumeUniversal | System.Globalization.DateTimeStyles.AdjustToUniversal, out var at);
        var row = new Row(q, v.Q.Call, v.Q.Band, v.Q.Kind, at, v.Points, v.Dupe, v.Problem, v.New); Rows.Add(row);
        if (v.Dupe) { Dupes++; return row; }
        _worked.Add(DupeKey(v.Q)); Points += v.Points;
        foreach (var m in v.New) { _mults.Add(MultKey(m, v.Q)); Mults.Add((m.Type, rule.Scope is MultScope.Band or MultScope.BandMode ? v.Q.Band : "", rule.Scope is MultScope.Mode or MultScope.BandMode ? v.Q.Kind : "", m.Key)); }
        return row;
    }
}
