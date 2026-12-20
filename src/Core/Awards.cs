using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace DxStation.Core;

/// <summary>Un diploma: codice (gli stessi di Log4OM), nome, quante voci ha (0 = non fissato) e bande ammesse (vuoto = tutte).</summary>
public sealed record AwardDef(string Code, string Name, int Total = 0, string Bands = "", string Url = "", string How = "");
public sealed record AwardHit(string Code, string Ref, string Group, string Status, bool Computed);

/// <summary>
/// Riferimenti dei diplomi di un QSO. Quelli scritti da Log4OM nel campo APP_L4ONG_QSO_AWARD_REFERENCES si tengono come sono;
/// quelli che si ricavano dai campi del QSO li calcola DxStation con gli stessi codici.
/// </summary>
public static partial class Awards
{
    public const string Field = "app_l4ong_qso_award_references";
    private const string FfmaList = "CM:79,86,87,88,89,93,94,95,96,97,98,99 CN:70,71,72,73,74,75,76,77,78,80,81,82,83,84,85,86,87,88,90,91,92,93,94,95,96,97,98 DL:79,88,89,98,99 DM:02,03,04,05,06,07,08,09,12,13,14,15,16,17,18,19,22,23,24,25,26,27,28,29,31,32,33,34,35,36,37,38,39,41,42,43,44,45,46,47,48,49,51,52,53,54,55,56,57,58,59,61,62,63,64,65,66,67,68,69,70,71,72,73,74,75,76,77,78,79,80,81,82,83,84,85,86,87,88,89,90,91,92,93,94,95,96,97,98,99 DN:00,01,02,03,04,05,06,07,08,10,11,12,13,14,15,16,17,18,20,21,22,23,24,25,26,27,28,30,31,32,33,34,35,36,37,38,40,41,42,43,44,45,46,47,48,50,51,52,53,54,55,56,57,58,60,61,62,63,64,65,66,67,68,70,71,72,73,74,75,76,77,78,80,81,82,83,84,85,86,87,88,90,91,92,93,94,95,96,97,98 EL:06,07,08,09,15,16,17,18,19,28,29,39,49,58,59,79,84,86,87,88,89,94,95,96,97,98,99 EM:00,01,02,03,04,05,06,07,08,09,10,11,12,13,14,15,16,17,18,19,20,21,22,23,24,25,26,27,28,29,30,31,32,33,34,35,36,37,38,39,40,41,42,43,44,45,46,47,48,49,50,51,52,53,54,55,56,57,58,59,60,61,62,63,64,65,66,67,68,69,70,71,72,73,74,75,76,77,78,79,80,81,82,83,84,85,86,87,88,89,90,91,92,93,94,95,96,97,98,99 EN:00,01,02,03,04,05,06,07,08,10,11,12,13,14,15,16,17,18,20,21,22,23,24,25,26,27,28,29,30,31,32,33,34,35,36,37,38,40,41,42,43,44,45,46,47,48,50,51,52,53,54,55,56,57,58,60,61,62,63,64,65,66,67,70,71,72,73,74,75,76,80,81,82,83,84,85,86,90,91,92 FM:02,03,04,05,06,07,08,09,13,14,15,16,17,18,19,25,26,27,28,29 FN:00,01,02,03,10,11,12,13,14,20,21,22,23,24,25,30,31,32,33,34,35,41,42,43,44,45,46,51,53,54,55,56,57,64,65,66,67";
    private const string Region1List = "7 14 15 18 27 40 52 53 75 106 107 130 135 145 146 149 165 179 181 203 206 209 212 214 215 221 222 224 230 233 239 242 248 251 254 257 260 262 263 266 269 275 278 280 281 284 286 287 288 296 304 333 336 342 348 354 363 370 376 378 379 382 384 390 391 400 402 404 406 412 414 420 422 424 428 430 432 434 442 446 450 452 454 456 458 462 464 468 470 474 478 480 482 497 499 501 502 503 504 514 522";

    // dal campo del QSO: la regola è in Computed; "a mano": serve il riferimento (dal log importato o scritto nel QSO)
    public static readonly AwardDef[] All =
    [
        new("DXCC", "Paesi DXCC", 340, "160m 80m 40m 30m 20m 17m 15m 12m 10m 6m 2m 1.25m 70cm 23cm 13cm", "https://www.arrl.org/dxcc"), new("DXCC_QSL", "Paesi DXCC (QSL cartacee)", 340),
        new("WAZ", "Zone CQ", 40, "", "https://www.cq-amateur-radio.com"), new("WITUZ", "Zone ITU", 75, "160m 80m 40m 30m 20m 17m 15m 12m 10m", "https://rsgb.org"), new("WAC", "Continenti", 6, "", "https://www.iaru.org"),
        new("WPX", "Prefissi WPX"), new("VUCC", "Locatori VUCC", 0, "", "https://www.arrl.org/vucc"), new("FFMA", "Fred Fish Memorial Award (488 locatori USA, 6 metri)", 488, "6m", "https://www.arrl.org/ffma"),
        new("WAS", "Stati USA", 50, "", "https://www.arrl.org/was"), new("USA-CA", "Contee USA", 3077, "", "https://marac.org"), new("WUST", "Territori degli Stati Uniti", 13),
        new("WAE", "Worked All Europe", 0, "", "https://www.darc.de"), new("IARUR1", "Paesi della IARU Regione 1", 101, "160m 80m 40m 30m 20m 17m 15m 12m 10m", "https://rsgb.org"),
        new("CDM", "Coupe de la Méditerranée", 0, "", "https://www.r-e-f.org"), new("CCC", "Commonwealth Century Club", 0, "", "https://rsgb.org"),
        new("MARATHON", "CQ DX Marathon", 0, "", "https://www.dxmarathon.com"),
        new("WAIP", "Province italiane", 110, "", "https://www.ari.it"), new("WAJA", "Prefetture giapponesi", 47, "", "https://www.jarl.org"), new("JCC", "Città giapponesi", 0, "", "https://www.jarl.org"),
        new("ELK", "Aree di chiamata della Finlandia"), new("IOTA", "Isole IOTA", 0, "", "https://www.iota-world.org"),
        new("POTA", "Parchi POTA", 0, "", "https://pota.app"), new("SOTA", "Vette SOTA", 0, "", "https://www.sota.org.uk"), new("WWFF", "Riserve naturali WWFF", 0, "", "https://wwff.co"),
        new("IIA", "Isole italiane"), new("WAIL", "Fari italiani"), new("DLI", "Laghi italiani"), new("WCA", "Castelli del mondo"), new("ECA", "Castelli inglesi"),
        new("DDFM", "Dipartimenti francesi", 96, "", "https://www.r-e-f.org"), new("SPPA", "Distretti polacchi"), new("WANCA", "Comuni norvegesi"), new("WAP_WADA", "Basi antartiche", 0, "", "https://www.waponline.it"), new("ARM", "Diploma ARM"),
    ];
    private static readonly Dictionary<string, AwardDef> ByCode = All.ToDictionary(a => a.Code);
    /// <summary>Diplomi che DxStation assegna da solo.</summary>
    public static readonly HashSet<string> Automatic = ["DXCC", "DXCC_QSL", "MARATHON", "WAZ", "WITUZ", "WAC", "WPX", "VUCC", "FFMA", "WAS", "USA-CA", "WUST", "WAE", "IARUR1", "CDM", "CCC", "WAIP", "WAJA", "JCC", "ELK", "IOTA", "POTA", "SOTA", "WWFF"];
    public static AwardDef Def(string code) => ByCode.GetValueOrDefault(code) ?? new AwardDef(code, code);

    private static readonly HashSet<string> Ffma = FfmaList.Split(' ').SelectMany(x => x[3..].Split(',').Select(n => x[..2] + n)).ToHashSet();
    private static readonly HashSet<string> Region1 = [.. Region1List.Split(' ')];
    private static readonly HashSet<string> Usa = ["291", "110", "6"];
    private static readonly HashSet<string> UsStates = [.. "AL AK AZ AR CA CO CT DE FL GA HI ID IL IN IA KS KY LA ME MD MA MI MN MS MO MT NE NV NH NJ NM NY NC ND OH OK OR PA RI SC SD TN TX UT VT VA WA WV WI WY".Split(' ')];
    private static readonly HashSet<string> Territories = ["9", "20", "43", "103", "123", "138", "166", "174", "182", "197", "202", "285", "297"];
    private static readonly HashSet<string> Mediterranean = [.. "3A 3V 4O 4X 5A 5B 7X 9A 9H CN E7 EA EA6 EA9 F I IS IT9 OD S5 SU SV SV/a SV5 SV9 TA TA1 TK YK ZA ZB ZC4".Split(' ')];
    private static readonly HashSet<string> Commonwealth = [.. ("3B6 3B8 3B9 3D2 3D2/c 3D2/r 3DA 4S 5B 5H 5N 5W 5X 5Z 6Y 7P 7Q 8P 8Q 8R 9G 9H 9J 9L 9M2 9M6 9V 9X 9Y A2 A3 AP C2 C5 C6 C9 CY0 CY9 E5/n E5/s E6 G GD GI GJ GM GU GW H4 H40 " +
        "J3 J6 J7 J8 P2 S2 S7 T2 T30 T31 T32 T33 TJ V2 V3 V4 V5 V8 VE VK VK0H VK0M VK9C VK9L VK9M VK9N VK9W VK9X VP2E VP2M VP2V VP5 VP6 VP6/d VP8 VP8/g VP8/h VP8/o VP8/s VP9 VQ9 VU VU4 VU7 YJ ZB ZC4 ZD7 ZD8 ZD9 ZF ZK3 ZL ZL7 ZL8 ZL9 ZS ZS8").Split(' ')];
    private static readonly Dictionary<string, string> Continents = new() { ["AF"] = "AFRICA", ["AS"] = "ASIA", ["EU"] = "EUROPE", ["NA"] = "NORTH AMERICA", ["SA"] = "SOUTH AMERICA", ["OC"] = "OCEANIA", ["AN"] = "ANTARCTICA" };

    [GeneratedRegex(@"^[A-R]{2}\d{2}")] private static partial Regex Grid4();
    [GeneratedRegex(@"^(AF|AN|AS|EU|NA|OC|SA)-\d{3}$")] private static partial Regex IotaRx();
    private static string Alnum(string s) => string.Concat(s.Normalize(System.Text.NormalizationForm.FormD).Where(char.IsAsciiLetterOrDigit)).ToUpperInvariant();

    /// <summary>Riferimenti che si ricavano dai campi del QSO.</summary>
    public static List<AwardHit> Computed(IReadOnlyDictionary<string, string> q, Cty? cty)
    {
        var l = new List<AwardHit>(); string G(string k) => q.GetValueOrDefault(k, "").Trim();
        void Add(string code, string r, string group = "") { if (r.Length > 0) l.Add(new AwardHit(code, r, group, "", true)); }
        string dxcc = G("dxcc"), cont = G("cont").ToUpperInvariant(), state = G("state").ToUpperInvariant(), call = G("call").ToUpperInvariant(), grid = Grid4().Match(G("gridsquare").ToUpperInvariant()).Value;
        bool hasDx = int.TryParse(dxcc, out var dn) && dn > 0;
        if (hasDx) { Add("DXCC", dxcc, cont); if (G("qsl_rcvd") is "Y" or "V") Add("DXCC_QSL", dxcc, cont); }
        if (int.TryParse(G("cqz"), out var cq) && cq is >= 1 and <= 40) Add("WAZ", cq.ToString());
        if (int.TryParse(G("ituz"), out var itu) && itu is >= 1 and <= 90) Add("WITUZ", itu.ToString());
        if (cont.Length == 2 && cont != "AN" && Continents.ContainsKey(cont)) Add("WAC", cont);
        if (call.Length > 0 && !call.EndsWith("/MM") && !call.EndsWith("/AM")) Add("WPX", G("pfx").Length > 0 ? G("pfx").ToUpperInvariant() : Geo.WpxPrefix(call), dxcc);
        if (grid.Length == 4) Add("VUCC", grid, dxcc);
        if (grid.Length == 4 && dxcc is "291" or "1" or "50" && Ffma.Contains(grid)) Add("FFMA", grid);
        if (Usa.Contains(dxcc))
        {
            var c = G("cnty").Split(',', 2); var st = c.Length == 2 && c[0].Trim().Length == 2 ? c[0].Trim().ToUpperInvariant() : state; var name = c[^1].Trim();
            if (UsStates.Contains(state.Length == 2 ? state : st)) Add("WAS", state.Length == 2 ? state : st);
            if (name.Length > 1 && UsStates.Contains(st)) Add("USA-CA", st + "-" + Alnum(name));
        }
        if (Territories.Contains(dxcc)) Add("WUST", dxcc);
        if (Region1.Contains(dxcc)) Add("IARUR1", dxcc.PadLeft(3, '0'));
        // il prefisso dell'entità: dal nominativo se concorda con il DXCC del QSO (distingue Sicilia, Shetland…), altrimenti dal numero DXCC
        var byCall = cty?.Lookup(call); var ent = hasDx ? byCall?.Dxcc == dn ? byCall : cty?.ByDxcc(dn) : null;
        if (ent != null)
        {
            var area = Regex.Match(Geo.WpxPrefix(call), @"\d+$").Value; bool special = cty!.ByDxcc(ent.Dxcc) is { } main && main.Prefix != ent.Prefix;
            if (ent.Cont == "EU" && ent.Prefix != "IG9") Add("WAE", special ? ent.Prefix.ToUpperInvariant() : dxcc, ent.Prefix);
            if (Mediterranean.Contains(ent.Prefix)) Add("CDM", ent.Prefix switch { "IS" => "IS0", "ZB" => "ZB2", "TA1" => "TA", var p => p.ToUpperInvariant() } + "*");
            if (Commonwealth.Contains(ent.Prefix) || ent.Prefix == "GM/s")
            {
                var p = ent.Prefix switch { "GM/s" => "GM", "ZB" => "ZB2", var x => x.ToUpperInvariant() };
                if (p is "VK" or "ZL" or "ZS") p = area.Length > 0 ? p + area[^1] : "";
                if (p == "VE") p = Regex.IsMatch(Geo.WpxPrefix(call), @"^(VO|VY)\d$") ? Geo.WpxPrefix(call) : area.Length > 0 ? "VE" + area[^1] : "";
                if (p.Length > 0) Add("CCC", p + "*", Continents.GetValueOrDefault(ent.Cont, ""));
            }
            if (ent.Prefix == "OH" && area.Length > 0) Add("ELK", $"OH{area[^1]}*", "CALL AREA " + area[^1]);
        }
        if (dxcc is "248" or "225") { var p = Provinces.GetValueOrDefault(state, state); if (p.Length == 2 && p.All(char.IsLetter)) Add("WAIP", p); }
        if (dxcc == "339")
        {
            var jcc = Regex.Match(G("cnty"), @"^\d{4,6}$").Value; Add("JCC", jcc);
            var pref = int.TryParse(state, out var n) && n is >= 1 and <= 47 ? n : jcc.Length > 0 && int.TryParse(jcc[..2], out var m) && m is >= 1 and <= 47 ? m : Regex.IsMatch(call.Split('/').MaxBy(x => x.Length)!, "^J[A-S]8[A-Z]") ? 1 : 0;
            if (pref > 0) Add("WAJA", pref.ToString("00"));
        }
        if (IotaRx().IsMatch(G("iota").ToUpperInvariant())) Add("IOTA", G("iota").ToUpperInvariant());
        foreach (var (k, code) in new[] { ("pota_ref", "POTA"), ("sota_ref", "SOTA"), ("wwff_ref", "WWFF") })
            foreach (var r in G(k).ToUpperInvariant().Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)) Add(code, r.Split('@')[0]);
        var sig = G("sig").ToUpperInvariant(); if (sig.Length > 0 && G("sig_info").Length > 0) Add(sig, G("sig_info").ToUpperInvariant());
        return l.DistinctBy(x => (x.Code, x.Ref)).ToList();
    }
    private static readonly Dictionary<string, string> Provinces = new() { ["ROMA"] = "RM", ["FO"] = "FC", ["PS"] = "PU", ["AOSTA"] = "AO" };

    /// <summary>Riferimenti già scritti nel QSO (da Log4OM o da DxStation).</summary>
    public static List<AwardHit> Stored(string? json)
    {
        var l = new List<AwardHit>(); if (string.IsNullOrEmpty(json)) return l;
        try
        {
            using var d = JsonDocument.Parse(json);
            foreach (var e in d.RootElement.EnumerateArray())
            {
                string S(string k) => e.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";
                if (S("AC").Length > 0 && S("R").Length > 0 && S("R") != "BLANK") l.Add(new AwardHit(S("AC"), S("R"), S("G"), S("S"), false));
            }
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException) { /* formato sconosciuto: si lascia com'è */ }
        return l;
    }

    /// <summary>Aggiunge al QSO i riferimenti che mancano, senza toccare quelli presenti: se un diploma ha già un riferimento vale quello. Restituisce quanti ne ha aggiunti.</summary>
    public static int Fill(Dictionary<string, string> q, Cty cty)
    {
        JsonArray arr; var old = q.GetValueOrDefault(Field, "");
        try { arr = old.Length > 0 ? JsonNode.Parse(old) as JsonArray ?? new() : new(); }
        catch (JsonException) { return 0; }
        var have = Stored(old).Select(x => x.Code).ToHashSet(); int n = 0;
        foreach (var h in Computed(q, cty).Where(h => !have.Contains(h.Code)))
        {
            var o = new JsonObject { ["AC"] = h.Code, ["R"] = h.Ref }; if (h.Group.Length > 0) o["G"] = h.Group;
            arr.Add(o); n++;
        }
        if (n > 0) q[Field] = arr.ToJsonString(new JsonSerializerOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
        return n;
    }

    /// <summary>Dopo una modifica toglie i riferimenti ricavati dai valori vecchi (Fill li ricalcola); quelli scritti a mano restano.</summary>
    public static void DropStale(Dictionary<string, string> q, IReadOnlyDictionary<string, string> was, Cty cty)
    {
        if (q.GetValueOrDefault(Field, "").Length == 0) return;
        var now = Computed(q, cty).Select(h => (h.Code, h.Ref)).ToHashSet(); var gone = Computed(was, cty).Select(h => (h.Code, h.Ref)).Where(h => !now.Contains(h)).ToHashSet();
        if (gone.Count == 0) return;
        try
        {
            var arr = (JsonArray)JsonNode.Parse(q[Field])!;
            for (int i = arr.Count - 1; i >= 0; i--) if (gone.Contains((arr[i]?["AC"]?.ToString() ?? "", arr[i]?["R"]?.ToString() ?? ""))) arr.RemoveAt(i);
            if (arr.Count == 0) q.Remove(Field); else q[Field] = arr.ToJsonString(new JsonSerializerOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
        }
        catch (Exception ex) when (ex is JsonException or InvalidCastException or InvalidOperationException) { }
    }

    /// <summary>I riferimenti che valgono per i conteggi: quelli scritti, più quelli calcolati per i diplomi che non ne hanno.</summary>
    public static List<AwardHit> Of(IReadOnlyDictionary<string, string> q, Cty? cty)
    {
        var l = Stored(q.GetValueOrDefault(Field)); var have = l.Select(x => x.Code).ToHashSet();
        l.AddRange(Computed(q, cty).Where(h => !have.Contains(h.Code))); return l;
    }

    public static string Conferma(IReadOnlyDictionary<string, string> q) => string.Concat(
        q.GetValueOrDefault("lotw_qsl_rcvd") is "Y" or "V" ? "L" : "", q.GetValueOrDefault("qsl_rcvd") is "Y" or "V" ? "Q" : "", q.GetValueOrDefault("eqsl_qsl_rcvd") is "Y" or "V" ? "E" : "");
}
