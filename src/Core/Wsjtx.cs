using System.Buffers.Binary;
using System.Text;
using System.Text.RegularExpressions;

namespace DxStation.Core;

/// <summary>Messaggio del protocollo UDP usato da GridTracker, JTAlert e programmi simili (nato con WSJT-X): serve per l'uscita verso di loro.</summary>
public sealed class WsjtxMessage
{
    public uint Type; public string Id = "";
    // Heartbeat
    public string Version = "";
    // Status
    public ulong DialFreq; public string Mode = "", DxCall = "", DeCall = "", DeGrid = "", DxGrid = "", SubMode = "";
    public bool TxEnabled, Transmitting, Decoding;
    // Decode
    public bool IsNew; public uint TimeMs; public int Snr; public double Dt; public uint Df; public string Message = "";
    // QSO Logged
    public DateTime TimeOff, TimeOn; public ulong TxFreq; public string ReportSent = "", ReportRcvd = "", TxPower = "",
        Comments = "", Name = "", OperatorCall = "", MyCall = "", MyGrid = "", PropMode = "";
    // Logged ADIF
    public string AdifText = "";
}

public static partial class WsjtxProtocol
{
    public const uint Magic = 0xADBCCBDA;

    private ref struct Reader(ReadOnlySpan<byte> data)
    {
        private ReadOnlySpan<byte> _d = data;
        public bool End => _d.Length == 0;
        private ReadOnlySpan<byte> Take(int n)
        {
            if (n > _d.Length) throw new EndOfStreamException();
            var s = _d[..n]; _d = _d[n..]; return s;
        }
        public uint U32() => BinaryPrimitives.ReadUInt32BigEndian(Take(4));
        public int I32() => BinaryPrimitives.ReadInt32BigEndian(Take(4));
        public ulong U64() => BinaryPrimitives.ReadUInt64BigEndian(Take(8));
        public long I64() => BinaryPrimitives.ReadInt64BigEndian(Take(8));
        public double F64() => BinaryPrimitives.ReadDoubleBigEndian(Take(8));
        public byte U8() => Take(1)[0];
        public bool Bool() => U8() != 0;
        public string Str()
        {
            uint len = U32();
            if (len == 0xFFFFFFFF || len == 0) return "";
            return Encoding.UTF8.GetString(Take((int)len));
        }
        public DateTime DateTime()
        {
            long jd = I64(); uint ms = U32(); byte spec = U8();
            int offset = 0;
            if (spec == 2) offset = I32();
            // Giorno giuliano 2440588 = 1 gennaio 1970
            var dt = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddDays(jd - 2440588).AddMilliseconds(ms);
            if (spec == 2) dt = dt.AddSeconds(-offset);
            else if (spec == 0) dt = System.DateTime.SpecifyKind(dt, DateTimeKind.Local).ToUniversalTime();
            return dt;
        }
    }

    /// <summary>Decodifica un datagramma. Restituisce null se non è un pacchetto WSJT-X valido.</summary>
    public static WsjtxMessage? Parse(ReadOnlySpan<byte> data)
    {
        try
        {
            var r = new Reader(data);
            if (r.U32() != Magic) return null;
            uint schema = r.U32();
            if (schema < 1 || schema > 9) return null;
            var m = new WsjtxMessage { Type = r.U32(), Id = r.Str() };
            // I campi in coda sono letti in modo tollerante: JTDX e versioni vecchie ne inviano meno.
            try
            {
                switch (m.Type)
                {
                    case 0: r.U32(); m.Version = r.Str(); break;
                    case 1:
                        m.DialFreq = r.U64(); m.Mode = r.Str(); m.DxCall = r.Str(); r.Str(); r.Str();
                        m.TxEnabled = r.Bool(); m.Transmitting = r.Bool(); m.Decoding = r.Bool();
                        r.U32(); r.U32(); m.DeCall = r.Str(); m.DeGrid = r.Str(); m.DxGrid = r.Str();
                        r.Bool(); m.SubMode = r.Str();
                        break;
                    case 2:
                        m.IsNew = r.Bool(); m.TimeMs = r.U32(); m.Snr = r.I32(); m.Dt = r.F64(); m.Df = r.U32();
                        m.Mode = r.Str(); m.Message = r.Str();
                        break;
                    case 4:
                        m.TimeMs = r.U32(); m.Snr = r.I32(); m.Dt = r.F64(); m.Df = r.U32(); m.Mode = r.Str(); m.Message = r.Str();
                        break;
                    case 5:
                        m.TimeOff = r.DateTime(); m.DxCall = r.Str(); m.DxGrid = r.Str(); m.TxFreq = r.U64();
                        m.Mode = r.Str(); m.ReportSent = r.Str(); m.ReportRcvd = r.Str(); m.TxPower = r.Str();
                        m.Comments = r.Str(); m.Name = r.Str(); m.TimeOn = r.DateTime();
                        m.OperatorCall = r.Str(); m.MyCall = r.Str(); m.MyGrid = r.Str();
                        r.Str(); r.Str(); m.PropMode = r.Str();
                        break;
                    case 12: m.AdifText = r.Str(); break;
                }
            }
            catch (EndOfStreamException) when (m.Type is 1 or 5) { /* campi opzionali assenti */ }
            return m;
        }
        catch { return null; }
    }

    [GeneratedRegex(@"^[A-R]{2}\d{2}$")] private static partial Regex Grid4Rx();
    [GeneratedRegex(@"^(?=.*[A-Z])(?=.*\d)[A-Z0-9/]{3,}$")] private static partial Regex CallRx();

    /// <summary>Estrae chi trasmette, il locatore e se è un CQ dal testo di una decodifica FT8/FT4.</summary>
    public static (string Call, string Grid, bool IsCq) ParseDecodeText(string message)
    {
        var t = message.Replace("<", "").Replace(">", "").Trim().ToUpperInvariant()
            .Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (t.Length > 0 && t[0] == "TU;") t = t[1..]; // scambio dei contest: «TU; W9XYZ K1ABC 579 MA»
        if (t.Length < 2) return ("", "", false);
        // messaggio doppio del Fox (DXpedition o contest): «K1ABC RR73; W9XYZ <KH1> -08», chi trasmette è il terzo
        if (t.Length == 5 && t[1] == "RR73;" && CallRx().IsMatch(t[3])) return (t[3], "", false);
        bool cq = t[0] is "CQ" or "QRZ";
        string call = "";
        if (cq)
        {
            // CQ [DX|EU|POTA|123] CALL [GRID]
            for (int i = 1; i < t.Length; i++)
                if (CallRx().IsMatch(t[i]) && !(i == 1 && t.Length > 2 && t[i].Length <= 3 && t[i].All(char.IsDigit))) { call = t[i]; break; }
        }
        else if (CallRx().IsMatch(t[1])) call = t[1];
        if (call == "..." ) call = "";
        var last = t[^1];
        string grid = t.Length >= 3 && Grid4Rx().IsMatch(last) && last != "RR73" ? last : "";
        return (call, grid, cq);
    }

    /// <summary>Vero se il messaggio è da contest: CQ TEST e simili, oppure uno scambio che esiste solo nei contest.</summary>
    public static bool IsContestText(string message) => ContestRx().IsMatch(message.Replace("<", "").Replace(">", "").Trim().ToUpperInvariant());
    // CQ TEST/RU/WW/FD/CONTEST · scambio RTTY Roundup (579 MA, 559 0013) · R + locatore (VHF, WW Digi) · Field Day (2A EMA) · contest VHF europei (570123 IO91NP)
    [System.Text.RegularExpressions.GeneratedRegex(@"^(CQ (TEST|RU|WW|FD|CONT|WAE|CQWW)\s|TU; |\S+ \S+ (R )?5[2-9]9 (\d{4}|[A-Z]{2,3})$|\S+ \S+ R [A-R]{2}\d\d$|\S+ \S+ (R )?\d{1,2}[A-F] [A-Z]{2,3}$|\S+ \S+ (R )?5\d{5} [A-R]{2}\d\d[A-X]{2}$)")]
    private static partial System.Text.RegularExpressions.Regex ContestRx();

    // ---------- costruzione dei pacchetti (usata dal simulatore e dai test) ----------
    public sealed class Writer
    {
        private readonly MemoryStream _s = new();
        public Writer(uint type, string id) { U32(Magic); U32(2); U32(type); Str(id); }
        public Writer U32(uint v) { Span<byte> b = stackalloc byte[4]; BinaryPrimitives.WriteUInt32BigEndian(b, v); _s.Write(b); return this; }
        public Writer I32(int v) => U32(unchecked((uint)v));
        public Writer U64(ulong v) { Span<byte> b = stackalloc byte[8]; BinaryPrimitives.WriteUInt64BigEndian(b, v); _s.Write(b); return this; }
        public Writer F64(double v) { Span<byte> b = stackalloc byte[8]; BinaryPrimitives.WriteDoubleBigEndian(b, v); _s.Write(b); return this; }
        public Writer Bool(bool v) { _s.WriteByte((byte)(v ? 1 : 0)); return this; }
        public Writer U8(byte v) { _s.WriteByte(v); return this; }
        public Writer Str(string? s)
        {
            if (s == null) return U32(0xFFFFFFFF);
            var b = Encoding.UTF8.GetBytes(s); U32((uint)b.Length); _s.Write(b); return this;
        }
        public Writer DateTime(DateTime utc)
        {
            long jd = (long)Math.Floor((utc.Date - new DateTime(1970, 1, 1)).TotalDays) + 2440588;
            U64(unchecked((ulong)jd)); U32((uint)utc.TimeOfDay.TotalMilliseconds); return U8(1);
        }
        public byte[] ToArray() => _s.ToArray();
    }

    public static byte[] BuildHeartbeat(string id, string version = "2.7.0") => new Writer(0, id).U32(3).Str(version).Str("").ToArray();

    /// <summary>Stato completo, inviato dal ricevitore di DxStation ad altri programmi.</summary>
    public static byte[] BuildFullStatus(string id, ulong dialHz, string mode, string dxCall, string report, bool txEnabled, bool transmitting, uint rxDf, uint txDf, string deCall, string deGrid, string dxGrid, uint period, string txMessage) =>
        new Writer(1, id).U64(dialHz).Str(mode).Str(dxCall).Str(report).Str(mode).Bool(txEnabled).Bool(transmitting).Bool(false)
            .U32(rxDf).U32(txDf).Str(deCall).Str(deGrid).Str(dxGrid).Bool(false).Str("").Bool(false).U8(0)
            .U32(0xFFFFFFFF).U32(period).Str("Default").Str(txMessage).ToArray();

    public static byte[] BuildStatus(string id, ulong dialHz, string mode, string deCall, string deGrid, string dxCall = "", bool txEnabled = false) =>
        new Writer(1, id).U64(dialHz).Str(mode).Str(dxCall).Str("-10").Str(mode).Bool(txEnabled).Bool(false).Bool(true)
            .U32(1500).U32(1500).Str(deCall).Str(deGrid).Str("").Bool(false).Str("").Bool(false).U8(0)
            .U32(0xFFFFFFFF).U32(0xFFFFFFFF).Str("Default").Str("").ToArray();

    public static byte[] BuildDecode(string id, DateTime utc, int snr, double dt, uint df, string mode, string message) =>
        new Writer(2, id).Bool(true).U32((uint)utc.TimeOfDay.TotalMilliseconds).I32(snr).F64(dt).U32(df)
            .Str(mode).Str(message).Bool(false).Bool(false).ToArray();

    public static byte[] BuildQsoLogged(string id, DateTime on, DateTime off, string dxCall, string dxGrid, ulong freqHz,
        string mode, string sent, string rcvd, string myCall, string myGrid) =>
        new Writer(5, id).DateTime(off).Str(dxCall).Str(dxGrid).U64(freqHz).Str(mode).Str(sent).Str(rcvd).Str("50")
            .Str("").Str("").DateTime(on).Str("").Str(myCall).Str(myGrid).Str("").Str("").Str("").ToArray();

    /// <summary>
    /// Messaggio "Reply" (tipo 4): chiede a JTDX/WSJT-X di comportarsi come se l'utente avesse fatto doppio clic
    /// su quella decodifica. I campi devono essere identici a quelli ricevuti, altrimenti viene ignorato.
    /// </summary>
    public static byte[] BuildReply(string id, WsjtxMessage d) =>
        new Writer(4, id).U32(d.TimeMs).I32(d.Snr).F64(d.Dt).U32(d.Df).Str(d.Mode).Str(d.Message).Bool(false).U8(0).ToArray();

    public static byte[] BuildLoggedAdif(string id, string adif) => new Writer(12, id).Str(adif).ToArray();
}
