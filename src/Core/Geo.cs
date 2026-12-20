using System.Globalization;
using System.Text.RegularExpressions;

namespace DxStation.Core;

/// <summary>Locatori Maidenhead, distanze, bande.</summary>
public static partial class Geo
{
    [GeneratedRegex("^[A-Ra-r]{2}[0-9]{2}([A-Xa-x]{2}([0-9]{2})?)?$")]
    private static partial Regex GridRx();

    public static bool IsGrid(string? g) => !string.IsNullOrEmpty(g) && GridRx().IsMatch(g);

    /// <summary>Centro del quadrato del locatore (4, 6 o 8 caratteri).</summary>
    public static (double Lat, double Lon)? GridToLatLon(string? grid)
    {
        if (!IsGrid(grid)) return null;
        var g = grid!.ToUpperInvariant();
        double lon = (g[0] - 'A') * 20.0 - 180.0 + (g[2] - '0') * 2.0;
        double lat = (g[1] - 'A') * 10.0 - 90.0 + (g[3] - '0') * 1.0;
        double dLon = 2.0, dLat = 1.0;
        if (g.Length >= 6)
        {
            lon += (g[4] - 'A') * (5.0 / 60.0);
            lat += (g[5] - 'A') * (2.5 / 60.0);
            dLon = 5.0 / 60.0; dLat = 2.5 / 60.0;
        }
        if (g.Length >= 8)
        {
            lon += (g[6] - '0') * (0.5 / 60.0);
            lat += (g[7] - '0') * (0.25 / 60.0);
            dLon = 0.5 / 60.0; dLat = 0.25 / 60.0;
        }
        return (lat + dLat / 2, lon + dLon / 2);
    }

    /// <summary>Coordinata nel formato ADIF, es. «N042 46.249».</summary>
    public static string AdifLoc(double v, bool lat)
    {
        double a = Math.Round(Math.Abs(v) * 60000) / 60000; int d = (int)a; double m = (a - d) * 60; if (m > 59.9995) { d++; m = 0; }
        return (lat ? v < 0 ? "S" : "N" : v < 0 ? "W" : "E") + d.ToString("000") + " " + m.ToString("00.000", System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>Legge una coppia LAT/LON ADIF. 0,0 significa «posizione non indicata» (così la scrive Log4OM).</summary>
    public static (double Lat, double Lon)? ParseLoc(string? lat, string? lon)
    {
        static double? One(string? s)
        {
            if (string.IsNullOrWhiteSpace(s)) return null; s = s.Trim().ToUpperInvariant();
            if ("NSEW".IndexOf(s[0]) < 0) return double.TryParse(s, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var x) ? x : null;
            var p = s[1..].Split(' ', StringSplitOptions.RemoveEmptyEntries); if (p.Length != 2) return null;
            double v = ParseDouble(p[0]) + ParseDouble(p[1]) / 60; return s[0] is 'S' or 'W' ? -v : v;
        }
        return One(lat) is { } a && One(lon) is { } b && (a != 0 || b != 0) && Math.Abs(a) <= 90 && Math.Abs(b) <= 180 ? (a, b) : null;
    }

    public static string LatLonToGrid(double lat, double lon)
    {
        lon += 180; lat += 90;
        lon = Math.Clamp(lon, 0, 359.9999); lat = Math.Clamp(lat, 0, 179.9999);
        var c = new char[6];
        c[0] = (char)('A' + (int)(lon / 20)); c[1] = (char)('A' + (int)(lat / 10));
        c[2] = (char)('0' + (int)(lon % 20 / 2)); c[3] = (char)('0' + (int)(lat % 10));
        c[4] = (char)('a' + (int)(lon % 2 * 12)); c[5] = (char)('a' + (int)(lat % 1 * 24));
        return new string(c);
    }

    private static double Rad(double d) => d * Math.PI / 180.0;

    public static double DistanceKm(double lat1, double lon1, double lat2, double lon2)
    {
        double dLat = Rad(lat2 - lat1), dLon = Rad(lon2 - lon1);
        double a = Math.Sin(dLat / 2) * Math.Sin(dLat / 2) +
                   Math.Cos(Rad(lat1)) * Math.Cos(Rad(lat2)) * Math.Sin(dLon / 2) * Math.Sin(dLon / 2);
        return 6371.0 * 2 * Math.Atan2(Math.Sqrt(a), Math.Sqrt(1 - a));
    }

    /// <summary>Azimut short path in gradi (0-360).</summary>
    public static double Bearing(double lat1, double lon1, double lat2, double lon2)
    {
        double dLon = Rad(lon2 - lon1);
        double y = Math.Sin(dLon) * Math.Cos(Rad(lat2));
        double x = Math.Cos(Rad(lat1)) * Math.Sin(Rad(lat2)) - Math.Sin(Rad(lat1)) * Math.Cos(Rad(lat2)) * Math.Cos(dLon);
        return (Math.Atan2(y, x) * 180.0 / Math.PI + 360.0) % 360.0;
    }

    private static readonly (string Name, double Lo, double Hi)[] BandTable =
    [
        ("2190m", 0.1357, 0.1378), ("630m", 0.472, 0.479), ("160m", 1.8, 2.0), ("80m", 3.5, 4.0),
        ("60m", 5.06, 5.45), ("40m", 7.0, 7.3), ("30m", 10.1, 10.15), ("20m", 14.0, 14.35),
        ("17m", 18.068, 18.168), ("15m", 21.0, 21.45), ("12m", 24.89, 24.99), ("10m", 28.0, 29.7),
        ("6m", 50.0, 54.0), ("4m", 70.0, 71.0), ("2m", 144.0, 148.0), ("1.25m", 222.0, 225.0),
        ("70cm", 420.0, 450.0), ("33cm", 902.0, 928.0), ("23cm", 1240.0, 1300.0), ("13cm", 2300.0, 2450.0),
    ];

    public static IEnumerable<string> BandNames => BandTable.Select(b => b.Name);

    public static string BandFromMHz(double mhz)
    {
        foreach (var b in BandTable) if (mhz >= b.Lo && mhz <= b.Hi) return b.Name;
        return "";
    }

    /// <summary>Limiti di banda della regione IARU (1 Europa e Africa, 2 Americhe, 3 Asia e Oceania); 0 = limiti più larghi.</summary>
    public static (double Lo, double Hi)? BandLimits(string band, int region)
    {
        var b = BandTable.FirstOrDefault(x => x.Name == band); if (b.Name == null) return null;
        return (band, region) switch
        {
            ("160m", 1) => (1.81, 2.0), ("80m", 1) => (3.5, 3.8), ("80m", 3) => (3.5, 3.9), ("40m", 1 or 3) => (7.0, 7.2), ("2m", 1) => (144, 146),
            ("4m", 2 or 3) => null, ("1.25m", 1 or 3) => null, ("33cm", 1 or 3) => null, ("70cm", 1) => (430, 440), ("70cm", 3) => (430, 450),
            _ => (b.Lo, b.Hi),
        };
    }

    /// <summary>Vero se tutto il segnale, largo width MHz, sta dentro una banda della regione.</summary>
    public static bool InBand(double mhz, double width, int region) => BandLimits(BandFromMHz(mhz), region) is { } l && mhz >= l.Lo - 1e-9 && mhz + width <= l.Hi + 1e-9;

    public static double ParseDouble(string? s) =>
        double.TryParse((s ?? "").Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : 0;

    /// <summary>Converte i modi di WSJT-X/JTDX nella coppia MODE/SUBMODE di ADIF.</summary>
    public static (string Mode, string Submode) AdifMode(string mode)
    {
        var m = (mode ?? "").Trim().ToUpperInvariant();
        return m switch
        {
            "FT4" or "FST4" or "FST4W" or "Q65" or "JS8" or "FT2" => ("MFSK", m),
            "USB" or "LSB" => ("SSB", m),
            _ => (m, ""),
        };
    }

    /// <summary>Prefisso WPX di un nominativo (regola semplificata).</summary>
    public static string WpxPrefix(string call)
    {
        var c = call.ToUpperInvariant();
        var parts = c.Split('/');
        if (parts.Length > 1)
        {
            // usa la parte più corta che non sia un suffisso (P, M, QRP...)
            var cand = parts.Where(p => p.Length > 0 && p is not ("P" or "M" or "MM" or "AM" or "QRP" or "A")
                                        && !p.All(char.IsDigit)).OrderBy(p => p.Length).FirstOrDefault();
            if (cand != null && cand != parts.OrderByDescending(p => p.Length).First())
                return cand.Any(char.IsDigit) ? cand : cand + "0";
            c = parts.OrderByDescending(p => p.Length).First();
        }
        int last = -1;
        for (int i = 0; i < c.Length; i++)
        {
            if (char.IsDigit(c[i])) last = i;
            else if (last >= 0 && i > 1) break;
        }
        return last < 0 ? (c.Length >= 2 ? c[..2] + "0" : c) : c[..(last + 1)];
    }
}
