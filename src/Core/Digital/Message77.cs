using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace DxStation.Core.Digital;

/// <summary>Nominativi già sentiti, per risolvere quelli trasmessi solo come codice (hash a 10, 12 o 22 bit).</summary>
public sealed class CallHashes
{
    private readonly Dictionary<int, string> _h22 = new(), _h12 = new(), _h10 = new();

    public static int Hash22(string call)
    {
        ulong n = 0;
        var c = call.PadRight(11);
        for (int i = 0; i < 11; i++) n = n * 38 + (ulong)Math.Max(0, Message77.A38.IndexOf(c[i]));
        return (int)((47055833459UL * n) >> (64 - 22) & 0x3FFFFF);
    }

    public void Add(string call)
    {
        call = call.Trim('<', '>', ' ');
        if (call.Length is < 3 or > 11 || call.Contains('.')) return;
        int h = Hash22(call);
        lock (_h22)
        {
            if (_h22.Count > 20000) { _h22.Clear(); _h12.Clear(); _h10.Clear(); }
            _h22[h] = call; _h12[h >> 10] = call; _h10[h >> 12] = call;
        }
    }

    public string Find(int bits, int hash)
    {
        lock (_h22)
            return (bits switch { 22 => _h22, 12 => _h12, _ => _h10 }).TryGetValue(hash, out var c) ? "<" + c + ">" : "<...>";
    }
}

/// <summary>Messaggi a 77 bit di FT8, FT4 e FT2: da bit a testo e, per i tipi principali, da testo a bit.</summary>
public static partial class Message77
{
    internal const string A38 = " 0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ/";
    private const string A37 = " 0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ", A36 = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ", A27 = " ABCDEFGHIJKLMNOPQRSTUVWXYZ";
    private const string A42 = " 0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ+-./?";
    private const int NTokens = 2063592, Max22 = 4194304, MaxGrid4 = 32400;

    private static readonly string[] Sections =
    [
        "AB", "AK", "AL", "AR", "AZ", "BC", "CO", "CT", "DE", "EB", "EMA", "ENY", "EPA", "EWA", "GA", "GTA", "IA", "ID", "IL", "IN", "KS", "KY", "LA", "LAX",
        "MAR", "MB", "MDC", "ME", "MI", "MN", "MO", "MS", "MT", "NC", "ND", "NE", "NFL", "NH", "NL", "NLI", "NM", "NNJ", "NNY", "NT", "NTX", "NV", "OH", "OK",
        "ONE", "ONN", "ONS", "OR", "ORG", "PAC", "PR", "QC", "RI", "SB", "SC", "SCV", "SD", "SDG", "SF", "SFL", "SJV", "SK", "SNJ", "STX", "SV", "TN", "UT",
        "VA", "VI", "VT", "WCF", "WI", "WMA", "WNY", "WPA", "WTX", "WV", "WWA", "WY", "DX", "PE", "NB",
    ];
    private static readonly string[] States =
    [
        "AL", "AK", "AZ", "AR", "CA", "CO", "CT", "DE", "FL", "GA", "HI", "ID", "IL", "IN", "IA", "KS", "KY", "LA", "ME", "MD", "MA", "MI", "MN", "MS", "MO",
        "MT", "NE", "NV", "NH", "NJ", "NM", "NY", "NC", "ND", "OH", "OK", "OR", "PA", "RI", "SC", "SD", "TN", "TX", "UT", "VT", "VA", "WA", "WV", "WI", "WY",
        "NB", "NS", "QC", "ON", "MB", "SK", "AB", "BC", "NWT", "NF", "LB", "NU", "YT", "PEI", "DC",
    ];

    private static long Bits(ReadOnlySpan<byte> b, int start, int n)
    {
        long v = 0;
        for (int i = 0; i < n; i++) v = v << 1 | b[start + i];
        return v;
    }

    // ================= da bit a testo =================
    /// <summary>Testo del messaggio, oppure null se i bit non formano un messaggio valido.</summary>
    public static string? Unpack(ReadOnlySpan<byte> b, CallHashes h)
    {
        int i3 = (int)Bits(b, 74, 3), n3 = (int)Bits(b, 71, 3);
        switch (i3)
        {
            case 0:
                switch (n3)
                {
                    case 0: return FreeText(b);
                    case 1:
                    {
                        // Fox: "K1ABC RR73; W9XYZ <KH1/KH7Z> -08"
                        var c1 = Call28((int)Bits(b, 0, 28), h); var c2 = Call28((int)Bits(b, 28, 28), h);
                        if (c1 == null || c2 == null || c1.StartsWith("CQ") || c2.StartsWith("CQ")) return null;
                        return $"{c1} RR73; {c2} {h.Find(10, (int)Bits(b, 56, 10))} {Report(2 * (int)Bits(b, 66, 5) - 30)}";
                    }
                    case 3 or 4:
                    {
                        var c1 = Call28((int)Bits(b, 0, 28), h); var c2 = Call28((int)Bits(b, 28, 28), h);
                        int tx = (int)Bits(b, 57, 4) + 1 + (n3 == 4 ? 16 : 0), cls = (int)Bits(b, 61, 3), sec = (int)Bits(b, 64, 7);
                        if (c1 == null || c2 == null || sec < 1 || sec > Sections.Length || cls > 5) return null;
                        return $"{c1} {c2} {(b[56] == 1 ? "R " : "")}{tx}{(char)('A' + cls)} {Sections[sec - 1]}";
                    }
                    case 5:
                        return (Bits(b, 0, 23).ToString("X6") + Bits(b, 23, 24).ToString("X6") + Bits(b, 47, 24).ToString("X6")).TrimStart('0') is { Length: > 0 } t ? t : null;
                    default: return null;
                }
            case 1 or 2:
            {
                var c1 = Call28((int)Bits(b, 0, 28), h); var c2 = Call28((int)Bits(b, 29, 28), h);
                if (c1 == null || c2 == null) return null;
                var suffix = i3 == 1 ? "/R" : "/P";
                bool Std(string c) => c[0] != '<' && !c.StartsWith("CQ") && c is not ("DE" or "QRZ");
                if (b[28] == 1) { if (!Std(c1)) return null; c1 += suffix; h.Add(c1); }
                if (b[57] == 1) { if (!Std(c2)) return null; c2 += suffix; h.Add(c2); }
                if (c2.StartsWith("CQ") || c2 is "DE" or "QRZ") return null;
                bool r = b[58] == 1;
                int g = (int)Bits(b, 59, 15);
                string x;
                if (g < MaxGrid4)
                {
                    x = $"{(r ? "R " : "")}{(char)('A' + g / 1800)}{(char)('A' + g / 100 % 18)}{g / 10 % 10}{g % 10}";
                    if (r && c1.StartsWith("CQ")) return null;
                }
                else
                {
                    int n = g - MaxGrid4;
                    if (n is < 1 or > 135) return null;
                    x = n switch { 1 => "", 2 => "RRR", 3 => "RR73", 4 => "73", _ => (r ? "R" : "") + Report(n - 35) };
                    if (n >= 2 && c1.StartsWith("CQ")) return null;
                }
                return $"{c1} {c2} {x}".TrimEnd();
            }
            case 3:
            {
                // ARRL RTTY Roundup: "TU; W9XYZ K1ABC R 579 MA"
                var c1 = Call28((int)Bits(b, 1, 28), h); var c2 = Call28((int)Bits(b, 29, 28), h);
                int rst = 52 + (int)Bits(b, 58, 3), ex = (int)Bits(b, 61, 13);
                if (c1 == null || c2 == null || c2.StartsWith("CQ")) return null;
                string e;
                if (ex is >= 1 and <= 7999) e = ex.ToString("0000");
                else if (ex >= 8001 && ex - 8001 < States.Length) e = States[ex - 8001];
                else return null;
                return $"{(b[0] == 1 ? "TU; " : "")}{c1} {c2} {(b[57] == 1 ? "R " : "")}{rst * 10 + 9} {e}";
            }
            case 4:
            {
                ulong n58 = (ulong)Bits(b, 12, 58);
                var sb = new char[11];
                for (int i = 10; i >= 0; i--) { sb[i] = A38[(int)(n58 % 38)]; n58 /= 38; }
                var full = new string(sb).Trim();
                if (full.Length < 3 || full.Contains(' ') || !full.Any(char.IsDigit) || !full.Any(char.IsLetter)) return null;
                var hashed = h.Find(12, (int)Bits(b, 0, 12));
                h.Add(full);
                bool flip = b[70] == 1, cq = b[73] == 1;
                if (cq) return "CQ " + full;
                var tail = Bits(b, 71, 2) switch { 1 => " RRR", 2 => " RR73", 3 => " 73", _ => "" };
                return (flip ? full + " " + hashed : hashed + " " + full) + tail;
            }
            default: return null;
        }
    }

    private static string Report(int r) => (r < 0 ? "-" : "+") + Math.Abs(r).ToString("00");

    internal static string? FreeText(ReadOnlySpan<byte> b)
    {
        var n = System.Numerics.BigInteger.Zero;
        for (int i = 0; i < 71; i++) n = n * 2 + b[i];
        var c = new char[13];
        for (int i = 12; i >= 0; i--) { c[i] = A42[(int)(n % 42)]; n /= 42; }
        if (!n.IsZero) return null;
        var s = new string(c).Trim();
        return s.Length == 0 ? null : s;
    }

    /// <summary>Locatore di 4 caratteri da 15 bit; null se è un rapporto o altro.</summary>
    internal static string? Grid15(int g) => g < MaxGrid4 ? $"{(char)('A' + g / 1800)}{(char)('A' + g / 100 % 18)}{g / 10 % 10}{g % 10}" : null;

    internal static string? Call28(int n, CallHashes h)
    {
        if (n < NTokens)
        {
            if (n == 0) return "DE";
            if (n == 1) return "QRZ";
            if (n == 2) return "CQ";
            if (n <= 1002) return "CQ " + (n - 3).ToString("000");
            if (n > 532443) return null;
            n -= 1003;
            var a = new char[4];
            for (int i = 3; i >= 0; i--) { a[i] = A27[n % 27]; n /= 27; }
            var m = new string(a).TrimStart();
            return m.Length == 0 || m.Contains(' ') ? null : "CQ " + m;
        }
        n -= NTokens;
        if (n < Max22) return h.Find(22, n);
        n -= Max22;
        var c = new char[6];
        c[5] = A27[n % 27]; n /= 27; c[4] = A27[n % 27]; n /= 27; c[3] = A27[n % 27]; n /= 27;
        c[2] = (char)('0' + n % 10); n /= 10; c[1] = A36[n % 36]; n /= 36;
        if (n > 36) return null;
        c[0] = A37[n];
        var s = new string(c);
        if (s.StartsWith("3D0") && s[3] != ' ') s = "3DA0" + s[3..];
        else if (s[0] == 'Q' && char.IsLetter(s[1])) s = "3X" + s[1..];
        s = s.Trim();
        if (s.Length < 3 || s.Contains(' ')) return null;
        h.Add(s);
        return s;
    }

    // ================= da testo a bit (messaggi normali, nominativi speciali, testo libero) =================
    [GeneratedRegex(@"^(?:[A-Z0-9]?[A-Z0-9][0-9][A-Z]{0,3}|3DA0[A-Z]{1,3}|3X[A-Z][0-9][A-Z]{1,3})$")] private static partial Regex StdCall();
    [GeneratedRegex(@"^[A-R]{2}\d\d$")] private static partial Regex Grid4();
    [GeneratedRegex(@"^(\S+) RR73; (\S+) <([A-Z0-9/]+)> ([+-]\d\d)$")] private static partial Regex FoxMsg();

    public static bool IsStandardCall(string c) => IsStd(c);
    private static bool IsStd(string c) => StdCall().IsMatch(c) && c.Any(char.IsLetter);

    private static int Pack28(string c)
    {
        if (c == "DE") return 0;
        if (c == "QRZ") return 1;
        if (c == "CQ") return 2;
        if (c.StartsWith("CQ "))
        {
            var m = c[3..];
            if (m.Length == 3 && m.All(char.IsDigit)) return 3 + int.Parse(m, CultureInfo.InvariantCulture);
            int v = 0; foreach (var ch in m.PadLeft(4)) v = v * 27 + A27.IndexOf(ch);
            return 1003 + v;
        }
        if (c[0] == '<') return NTokens + CallHashes.Hash22(c.Trim('<', '>'));
        if (c.StartsWith("3DA0")) c = "3D0" + c[4..];
        else if (c.StartsWith("3X") && char.IsLetter(c[2])) c = "Q" + c[2..];
        if (c.Length < 3 || !char.IsDigit(c[2]) || (char.IsDigit(c[1]) && c.Length <= 5 && !char.IsDigit(c[2]))) c = " " + c;
        c = c.PadRight(6);
        int n = A37.IndexOf(c[0]);
        n = n * 36 + A36.IndexOf(c[1]); n = n * 10 + (c[2] - '0');
        n = n * 27 + A27.IndexOf(c[3]); n = n * 27 + A27.IndexOf(c[4]); n = n * 27 + A27.IndexOf(c[5]);
        return NTokens + Max22 + n;
    }

    /// <summary>Bit del messaggio. I testi non riconosciuti diventano testo libero (13 caratteri).</summary>
    public static byte[] Pack(string text)
    {
        var b = new byte[77];
        void Put(int start, int n, long v) { for (int i = n - 1; i >= 0; i--) { b[start + i] = (byte)(v & 1); v >>= 1; } }
        text = text.Trim().ToUpperInvariant();
        // Fox: "K1ABC RR73; W9XYZ <KH1> -08" (i3=0, n3=1): RR73 a una stazione e rapporto (pari, da -30 a +32) alla successiva
        if (FoxMsg().Match(text) is { Success: true } fx && IsStd(fx.Groups[1].Value) && IsStd(fx.Groups[2].Value) && int.TryParse(fx.Groups[4].Value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var frpt) && frpt is >= -30 and <= 32 && frpt % 2 == 0)
        {
            Put(0, 28, Pack28(fx.Groups[1].Value)); Put(28, 28, Pack28(fx.Groups[2].Value)); Put(56, 10, CallHashes.Hash22(fx.Groups[3].Value) >> 12);
            Put(66, 5, (frpt + 30) / 2); Put(71, 3, 1); Put(74, 3, 0);
            return b;
        }
        var w = text.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
        if (w.Count >= 3 && w[0] == "CQ" && (w[1].All(char.IsDigit) && w[1].Length == 3 || w[1].All(char.IsLetter) && w[1].Length <= 4))
        { w[0] = "CQ " + w[1]; w.RemoveAt(1); }
        static string Base(string c, out int suf) { suf = c.EndsWith("/R") ? 1 : c.EndsWith("/P") ? 2 : 0; return suf > 0 ? c[..^2] : c; }
        if (w.Count is 2 or 3 or 4)
        {
            var b1 = Base(w[0], out int s1); var b2 = Base(w[1], out int s2);
            bool tok = w[0].StartsWith("CQ") || w[0] is "DE" or "QRZ";
            bool ok1 = tok || IsStd(b1) || w[0][0] == '<', ok2 = IsStd(b2) || w[1][0] == '<';
            if (ok1 && ok2 && !(w[0][0] == '<' && w[1][0] == '<') && (s1 == 0 || s2 == 0 || s1 == s2))
            {
                bool r = false; int g = -1;
                var x = w.Count == 2 ? "" : w[^1];
                if (w.Count == 4) { if (w[2] != "R") goto free; r = true; }
                if (x == "") g = MaxGrid4 + 1;
                else if (x == "RRR") g = MaxGrid4 + 2;
                else if (x == "RR73") g = MaxGrid4 + 3;
                else if (x == "73") g = MaxGrid4 + 4;
                else if (Grid4().IsMatch(x)) g = ((x[0] - 'A') * 18 + x[1] - 'A') * 100 + (x[2] - '0') * 10 + x[3] - '0';
                else if (Regex.IsMatch(x, @"^R?[+-]\d\d$")) { r = x[0] == 'R'; g = MaxGrid4 + 35 + int.Parse(x.TrimStart('R'), CultureInfo.InvariantCulture); }
                if (g >= 0)
                {
                    Put(0, 28, Pack28(tok ? w[0] : b1)); b[28] = (byte)(s1 > 0 ? 1 : 0); Put(29, 28, Pack28(b2)); b[57] = (byte)(s2 > 0 ? 1 : 0);
                    b[58] = (byte)(r ? 1 : 0); Put(59, 15, g); Put(74, 3, Math.Max(s1, s2) == 2 ? 2 : 1);
                    return b;
                }
            }
            // un nominativo speciale per intero, l'altro come codice
            if (w.Count <= 3)
            {
                bool cq = w[0] == "CQ", flip = !cq && w[1][0] == '<';
                var full = flip ? w[0] : w[1]; var other = flip ? w[1] : w[0];
                int tail = w.Count == 2 ? 0 : Array.IndexOf(new[] { "", "RRR", "RR73", "73" }, w[2]);
                if (full[0] != '<' && full.Length <= 11 && full.All(ch => A38.IndexOf(ch) > 0) && (cq || other[0] == '<') && tail >= 0)
                {
                    long n58 = 0; foreach (var ch in full.PadLeft(11)) n58 = n58 * 38 + A38.IndexOf(ch);
                    Put(0, 12, cq ? 0 : CallHashes.Hash22(other.Trim('<', '>')) >> 10); Put(12, 58, n58);
                    b[70] = (byte)(flip ? 1 : 0); Put(71, 2, tail); b[73] = (byte)(cq ? 1 : 0); Put(74, 3, 4);
                    return b;
                }
            }
        }
    free:
        var big = System.Numerics.BigInteger.Zero;
        foreach (var ch in (text.Length > 13 ? text[..13] : text).PadLeft(13)) big = big * 42 + Math.Max(0, A42.IndexOf(ch));
        for (int i = 70; i >= 0; i--) { b[i] = (byte)(int)(big % 2); big /= 2; }
        return b;
    }
}
