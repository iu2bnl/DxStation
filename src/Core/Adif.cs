using System.Text;

namespace DxStation.Core;

/// <summary>Lettura e scrittura ADIF (.adi). I nomi dei campi sono sempre in minuscolo.</summary>
public static class Adif
{
    public sealed class ParseResult
    {
        public List<Dictionary<string, string>> Records { get; } = new();
        public List<string> Errors { get; } = new();
    }

    public static ParseResult Parse(string text)
    {
        var res = new ParseResult();
        int i = 0, n = text.Length;
        // Header: se il file non inizia con '<', tutto fino a <eoh> è intestazione
        int eoh = text.IndexOf("<eoh>", StringComparison.OrdinalIgnoreCase);
        if (eoh >= 0) i = eoh + 5;
        var rec = new Dictionary<string, string>();
        while (i < n)
        {
            int lt = text.IndexOf('<', i);
            if (lt < 0) break;
            int gt = text.IndexOf('>', lt + 1);
            if (gt < 0) break;
            var tag = text.Substring(lt + 1, gt - lt - 1);
            i = gt + 1;
            if (tag.Equals("eor", StringComparison.OrdinalIgnoreCase))
            {
                if (rec.Count > 0)
                {
                    if (!rec.ContainsKey("call") || !rec.ContainsKey("qso_date"))
                        res.Errors.Add($"Record {res.Records.Count + res.Errors.Count + 1}: manca CALL o QSO_DATE, ignorato");
                    else res.Records.Add(rec);
                }
                rec = new Dictionary<string, string>();
                continue;
            }
            var p = tag.Split(':');
            if (p.Length < 2 || !int.TryParse(p[1], out int len) || len < 0) continue;
            if (i + len > n) { res.Errors.Add($"Campo {p[0]} troncato alla fine del file"); break; }
            var value = text.Substring(i, len).Trim();
            i += len;
            if (value.Length > 0) rec[p[0].Trim().ToLowerInvariant()] = value;
        }
        return res;
    }

    public static string Field(string name, string? value)
    {
        if (string.IsNullOrEmpty(value)) return "";
        // La lunghezza ADIF è in caratteri per i file testuali che scriviamo (UTF-8 senza multibyte nei campi standard)
        return $"<{name.ToUpperInvariant()}:{value.Length}>{value} ";
    }

    private static readonly HashSet<string> Internal = new() { "id", "ts", "source", "extra" };

    public static string Record(IReadOnlyDictionary<string, string> q)
    {
        var sb = new StringBuilder();
        foreach (var kv in q)
        {
            if (Internal.Contains(kv.Key)) continue;
            sb.Append(Field(kv.Key, kv.Value));
        }
        sb.Append("<EOR>");
        return sb.ToString();
    }

    public static string Write(IEnumerable<IReadOnlyDictionary<string, string>> qsos)
    {
        var sb = new StringBuilder();
        sb.Append("ADIF export da DxStation\r\n");
        sb.Append(Field("adif_ver", "3.1.4")).Append("\r\n");
        sb.Append(Field("programid", "DxStation")).Append("\r\n");
        sb.Append(Field("programversion", AppInfo.Version)).Append("\r\n");
        sb.Append("<EOH>\r\n");
        foreach (var q in qsos) sb.Append(Record(q)).Append("\r\n");
        return sb.ToString();
    }
}

public static class AppInfo
{
    public const string Version = "2.10.0";
    public const string UserAgent = "DxStation/2.10.0";
}
