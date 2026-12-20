using System.Text.RegularExpressions;

namespace DxStation.Core.Dx;

/// <summary>Provincia cinese di un QSO: le 31 province e regioni della Cina continentale più Taiwan, Hong Kong e Macao.</summary>
public static class ChinaProvinces
{
    public static readonly IReadOnlySet<string> Codes = new HashSet<string>
    {
        "AH", "BJ", "CQ", "FJ", "GD", "GS", "GX", "GZ", "HA", "HB", "HE", "HI", "HL", "HN", "JL", "JS", "JX", "LN",
        "NM", "NX", "QH", "SC", "SD", "SH", "SN", "SX", "TJ", "XJ", "XZ", "YN", "ZJ", "TW", "HK", "MO",
    };

    // Distretto (cifra del nominativo) e prima lettera del suffisso -> provincia, secondo lo schema dei nominativi
    // cinesi. Tabella non verificata su un documento ufficiale: le province ricavate così sono segnalate come stima.
    private static readonly Dictionary<char, (char From, char To, string Code)[]> Areas = new()
    {
        ['1'] = new[] { ('A', 'Z', "BJ") },
        ['2'] = new[] { ('A', 'H', "HL"), ('I', 'P', "JL"), ('Q', 'X', "LN") },
        ['3'] = new[] { ('A', 'F', "TJ"), ('G', 'L', "NM"), ('M', 'R', "HE"), ('S', 'X', "SX") },
        ['4'] = new[] { ('A', 'H', "SH"), ('I', 'P', "SD"), ('Q', 'X', "JS") },
        ['5'] = new[] { ('A', 'H', "ZJ"), ('I', 'P', "JX"), ('Q', 'X', "FJ") },
        ['6'] = new[] { ('A', 'H', "AH"), ('I', 'P', "HA"), ('Q', 'X', "HB") },
        ['7'] = new[] { ('A', 'H', "HN"), ('I', 'P', "GD"), ('Q', 'X', "GX"), ('Y', 'Z', "HI") },
        ['8'] = new[] { ('A', 'F', "SC"), ('G', 'L', "CQ"), ('M', 'R', "GZ"), ('S', 'X', "YN") },
        ['9'] = new[] { ('A', 'F', "SN"), ('G', 'L', "GS"), ('M', 'R', "NX"), ('S', 'X', "QH") },
        ['0'] = new[] { ('A', 'F', "XJ"), ('G', 'L', "XZ") },
    };

    private static readonly Regex ChinaCall = new(@"^B[A-Z]?(\d)([A-Z])[A-Z]*$", RegexOptions.Compiled);

    /// <summary>Provincia e se è stata ricavata dal solo nominativo (stima). Null se non si può sapere.</summary>
    public static (string Code, bool FromCall)? Of(string callsign, string state, string dxcc, List<AwardHit> refs)
    {
        switch (dxcc)
        {
            case "386": case "505": return ("TW", false);
            case "321": return ("HK", false);
            case "152": return ("MO", false);
            case "318": break;
            default: return null;
        }
        state = state.Trim().ToUpperInvariant(); if (Codes.Contains(state)) return (state, false);
        foreach (var r in refs) if (r.Code is "WAPC" or "CNPA" or "CHINA" && Codes.Contains(r.Ref.ToUpperInvariant())) return (r.Ref.ToUpperInvariant(), false);

        var call = callsign.ToUpperInvariant().Split('/').OrderByDescending(p => p.Length).First();
        var m = ChinaCall.Match(call);
        if (!m.Success || !Areas.TryGetValue(m.Groups[1].Value[0], out var ranges)) return null;
        var letter = m.Groups[2].Value[0];
        foreach (var (from, to, code) in ranges)
            if (letter >= from && letter <= to) return (code, true);
        return null;
    }
}
