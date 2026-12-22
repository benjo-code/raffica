using System.Text;
using System.Text.Unicode;

namespace ReadBench.Csv;

public enum CsvEncodingKind : byte { Utf8, Utf8Bom, Windows1252, Utf16LE, Utf16BE }

/// <summary>
/// What the sniffer decided from a file's head. <see cref="Encoding"/> is the encoding of the text (for UTF-8 with a BOM its
/// preamble is the BOM); <see cref="BomLength"/> the bytes to skip; <see cref="Provisional"/> is true for a head that is pure
/// ASCII, where UTF-8 is a guess that the whole read checks (see <see cref="CsvReader"/>).
/// </summary>
public sealed record CsvFormat(Encoding Encoding, char Separator, char Quote, char DecimalMark)
{
    public CsvEncodingKind Kind { get; init; }
    public int BomLength { get; init; }
    public bool Provisional { get; init; }

    public string Describe() =>
        $"{Kind}{(Provisional ? " (ASCII head)" : "")}, separator {Show(Separator)}, quote {Show(Quote)}, decimal mark {Show(DecimalMark)}";

    static string Show(char c) => c == '\t' ? "TAB" : "'" + c + "'";
}

/// <summary>The file is not a text file the reader takes (binary data, or an encoding it does not read). The message names no content.</summary>
public sealed class CsvFormatException(string message) : Exception(message);

/// <summary>
/// Encoding, separator, quote and decimal mark from the head of a file (the reader passes the first 64 KiB).
///
/// Encoding, in this order:
/// 1. A byte order mark decides: EF BB BF UTF-8, FF FE UTF-16 LE, FE FF UTF-16 BE (FF FE 00 00 is UTF-32: refused).
/// 2. Binary data is refused, never guessed: a NUL byte that is not the zero half of UTF-16 text, or more than 1 % C0 control
///    bytes other than TAB, LF, CR and FF.
/// 3. NUL bytes in every other position (and only there) without a BOM: UTF-16 without BOM, the side of the zeros decides LE or BE.
/// 4. A head that is valid UTF-8 (an incomplete sequence cut at its very end allowed) and holds a non-ASCII byte: UTF-8.
/// 5. A pure ASCII head: UTF-8, provisional (the whole read validates every chunk and falls back to Windows-1252 at the first
///    invalid sequence, see <see cref="CsvReader"/>).
/// 6. Anything else: Windows-1252, the ANSI code page of a Western Windows (a German Excel writes it). Other ANSI code pages are
///    not told apart (call: no test file, recorded as a limit).
///
/// Separator: of ',', ';', TAB and '|', the one whose quote-aware split of the first 50 records gives the most records with the
/// same field count (above 1); ties go in that order. Quote: '"', or '\'' when no field starts with '"' and some start with '\''.
/// Decimal mark: from the columns whose every head value is a plain number (digits, at most one '.' or ',', a leading '-'):
/// ',' when such a column shows a comma decimal and none a point, '.' the other way round; with no evidence ',' for ';' and
/// '.' for every other separator. A comma separator never takes a comma decimal unless the numbers are quoted.
/// </summary>
public static class CsvSniffer
{
    public const int HeadBytes = 64 * 1024;
    static readonly char[] Separators = [',', ';', '\t', '|'];

    static Encoding? s_1252;

    /// <summary>Windows-1252 through the code pages provider (part of .NET; registered on first use, never at start).</summary>
    public static Encoding Windows1252
    {
        get
        {
            if (s_1252 is null)
            {
                Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
                s_1252 = Encoding.GetEncoding(1252);
            }
            return s_1252;
        }
    }

    public static CsvFormat Detect(ReadOnlySpan<byte> head)
    {
        var (kind, bom, provisional) = DetectEncoding(head);
        Encoding enc = kind switch
        {
            CsvEncodingKind.Utf8 => new UTF8Encoding(false),
            CsvEncodingKind.Utf8Bom => new UTF8Encoding(true),
            CsvEncodingKind.Windows1252 => Windows1252,
            CsvEncodingKind.Utf16LE => new UnicodeEncoding(false, bom > 0),
            _ => new UnicodeEncoding(true, bom > 0),
        };
        ReadOnlySpan<byte> body = head[bom..];
        byte[]? transcoded = null;
        if (kind is CsvEncodingKind.Utf16LE or CsvEncodingKind.Utf16BE)
        {
            // the structure is read on UTF-8 bytes; the head is transcoded once (cut to whole characters)
            int even = body.Length & ~1;
            transcoded = Encoding.UTF8.GetBytes(enc.GetString(body[..even]));
            body = transcoded;
        }
        char quote = DetectQuote(body);
        char sep = DetectSeparator(body, (byte)quote);
        char mark = DetectDecimalMark(body, (byte)sep, (byte)quote);
        return new CsvFormat(enc, sep, quote, mark) { Kind = kind, BomLength = bom, Provisional = provisional };
    }

    static (CsvEncodingKind, int Bom, bool Provisional) DetectEncoding(ReadOnlySpan<byte> h)
    {
        if (h.Length >= 4 && h[0] == 0xFF && h[1] == 0xFE && h[2] == 0 && h[3] == 0) throw new CsvFormatException("UTF-32 text is not read");
        if (h.Length >= 4 && h[0] == 0 && h[1] == 0 && h[2] == 0xFE && h[3] == 0xFF) throw new CsvFormatException("UTF-32 text is not read");
        if (h.Length >= 3 && h[0] == 0xEF && h[1] == 0xBB && h[2] == 0xBF) return (CsvEncodingKind.Utf8Bom, 3, false);
        if (h.Length >= 2 && h[0] == 0xFF && h[1] == 0xFE) return (CsvEncodingKind.Utf16LE, 2, false);
        if (h.Length >= 2 && h[0] == 0xFE && h[1] == 0xFF) return (CsvEncodingKind.Utf16BE, 2, false);

        int nulEven = 0, nulOdd = 0, controls = 0;
        for (int i = 0; i < h.Length; i++)
        {
            byte b = h[i];
            if (b == 0) { if ((i & 1) == 0) nulEven++; else nulOdd++; }
            else if (b < 0x20 && b is not (9 or 10 or 12 or 13)) controls++;
        }
        if (nulEven + nulOdd > 0)
        {
            int pairs = h.Length / 2;
            // UTF-16 without BOM: zeros in one position of (nearly) every pair and never in the other
            if (nulOdd == 0 && nulEven >= pairs * 9 / 10) return (CsvEncodingKind.Utf16BE, 0, false);
            if (nulEven == 0 && nulOdd >= pairs * 9 / 10) return (CsvEncodingKind.Utf16LE, 0, false);
            throw new CsvFormatException("the file holds NUL bytes: not a text file");
        }
        if (h.Length > 0 && controls * 100 > h.Length) throw new CsvFormatException("the file holds control bytes: not a text file");

        bool ascii = System.Text.Ascii.IsValid(h);
        if (ascii) return (CsvEncodingKind.Utf8, 0, true);
        if (Utf8.IsValid(TrimIncompleteUtf8(h))) return (CsvEncodingKind.Utf8, 0, false);
        return (CsvEncodingKind.Windows1252, 0, false);
    }

    /// <summary>The head without an incomplete UTF-8 sequence that the cut at <see cref="HeadBytes"/> may have left at its end.</summary>
    static ReadOnlySpan<byte> TrimIncompleteUtf8(ReadOnlySpan<byte> h)
    {
        int n = h.Length;
        for (int back = 1; back <= 3 && back <= n; back++)
        {
            byte b = h[n - back];
            if ((b & 0xC0) == 0x80) continue;          // continuation byte: look further back
            int need = b >= 0xF0 ? 4 : b >= 0xE0 ? 3 : b >= 0xC0 ? 2 : 1;
            return need > back ? h[..(n - back)] : h;   // a lead byte whose sequence does not fit is cut off
        }
        return h;
    }

    static char DetectQuote(ReadOnlySpan<byte> body)
    {
        int dq = 0, sq = 0;
        bool atStart = true;
        foreach (byte b in body)
        {
            if (atStart) { if (b == '"') dq++; else if (b == '\'') sq++; }
            atStart = b is (byte)',' or (byte)';' or (byte)'\t' or (byte)'|' or (byte)'\n' or (byte)'\r';
        }
        return dq == 0 && sq > 0 ? '\'' : '"';
    }

    static char DetectSeparator(ReadOnlySpan<byte> body, byte quote)
    {
        char best = ',';
        int bestScore = -1;
        foreach (char sep in Separators)
        {
            var counts = new List<int>();
            CountFields(body, (byte)sep, quote, 50, counts);
            if (counts.Count == 0) continue;
            // the most frequent field count above 1 and how many records have it
            var byCount = new Dictionary<int, int>();
            foreach (int c in counts) if (c > 1) byCount[c] = byCount.GetValueOrDefault(c) + 1;
            int score = byCount.Count == 0 ? 0 : byCount.Values.Max();
            if (score > bestScore) { bestScore = score; best = sep; }
        }
        return best;
    }

    /// <summary>Field counts of the first <paramref name="maxRecords"/> complete records (quote-aware; a record cut at the end of the head is left out).</summary>
    static void CountFields(ReadOnlySpan<byte> body, byte sep, byte quote, int maxRecords, List<int> counts)
    {
        bool quoted = false;
        int fields = 1;
        for (int i = 0; i < body.Length && counts.Count < maxRecords; i++)
        {
            byte b = body[i];
            if (b == quote) quoted = !quoted;   // a doubled quote toggles twice
            else if (quoted) continue;
            else if (b == sep) fields++;
            else if (b == '\n' || b == '\r')
            {
                if (b == '\r' && i + 1 < body.Length && body[i + 1] == '\n') i++;
                counts.Add(fields);
                fields = 1;
            }
        }
    }

    static char DetectDecimalMark(ReadOnlySpan<byte> body, byte sep, byte quote)
    {
        // per column: still all plain numbers? saw a comma decimal? a point decimal?
        var plain = new List<bool>();
        var comma = new List<bool>();
        var point = new List<bool>();
        var seen = new List<bool>();
        int records = 0;
        var parser = new CsvRecordParser(body, sep, quote, final: false);
        var fields = new FieldList();
        while (records < 500)
        {
            fields.Clear();
            if (!parser.Next(fields, out bool complete) || !complete) break;
            if (records++ == 0) continue;   // the header
            int n = fields.Count;
            for (int c = 0; c < n; c++)
            {
                while (plain.Count <= c) { plain.Add(true); comma.Add(false); point.Add(false); seen.Add(false); }
                if (!plain[c]) continue;
                var f = fields.Items[c];
                var text = body.Slice(f.Start, f.Length);
                if (text.Length == 0) continue;
                seen[c] = true;
                int marks = 0, digits = 0;
                byte mark = 0;
                for (int k = 0; k < text.Length; k++)
                {
                    byte b = text[k];
                    if (b >= '0' && b <= '9') digits++;
                    else if ((b == '.' || b == ',') && k > 0) { marks++; mark = b; }
                    else if (b == '-' && k == 0) { }
                    else { marks = 99; break; }
                }
                if (marks > 1 || digits == 0 || (mark == ',' && sep == ',' && !f.Quoted)) { plain[c] = false; continue; }
                if (marks == 1 && text[^1] is (byte)'.' or (byte)',') { plain[c] = false; continue; }
                if (mark == ',') comma[c] = true;
                if (mark == '.') point[c] = true;
            }
        }
        bool anyComma = false, anyPoint = false;
        for (int c = 0; c < plain.Count; c++)
        {
            if (!plain[c] || !seen[c]) continue;
            anyComma |= comma[c];
            anyPoint |= point[c];
        }
        if (anyComma && !anyPoint) return ',';
        if (anyPoint && !anyComma) return '.';
        return sep == ';' ? ',' : '.';
    }
}
