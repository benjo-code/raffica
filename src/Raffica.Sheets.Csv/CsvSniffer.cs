using System.Runtime.InteropServices;
using System.Text;
using System.Text.Unicode;

namespace Raffica.Sheets.Csv;

/// <summary>
/// Finds encoding, separator, quote and decimal mark from the first bytes of a file.
/// A byte order mark decides the encoding. Without one, zero bytes mean UTF-16 when they stand in every other place, UTF-32 when only one or two bytes of every
/// four are none, and no text otherwise, as do many control characters; valid UTF-8 is UTF-8, provisionally when it is all ASCII; anything else is Windows-1252, the only other code page there is a guess for.
/// </summary>
internal static class CsvSniffer
{
    public const int HeadBytes = 64 * 1024;

    private const int SeparatorRecords = 50;
    private const int DecimalRecords = 500;

    // In the order in which they win a draw: in 10,5;20,5 the commas are decimal marks.
    private static ReadOnlySpan<byte> Separators => ";,\t|"u8;

    /// <summary>The format of a file; what <paramref name="options"/> give is taken as it is, and the rest detected for it.</summary>
    public static CsvFormat Detect(ReadOnlySpan<byte> head, bool isWholeFile, CsvOptions? options = null)
    {
        var (kind, isProvisional) = DetectEncoding(head);
        var bomLength = kind == CsvEncodingKind.Utf8Bom ? 3 : 0;
        var text = head[bomLength..];
        var quote = DetectQuote(text, isWholeFile);
        var separator = (byte?)options?.Separator ?? DetectSeparator(text, quote, isWholeFile);
        var decimalMark = options?.DecimalMark ?? DetectDecimalMark(text, separator, quote, isWholeFile);
        var format = new CsvFormat(new UTF8Encoding(kind == CsvEncodingKind.Utf8Bom), (char)separator, (char)quote, decimalMark, kind, bomLength, isProvisional);
        return kind == CsvEncodingKind.Windows1252 ? AsWindows1252(format) : format;
    }

    public static CsvFormat AsWindows1252(CsvFormat format) => format with
    {
        // Asked for directly: the provider is not registered for the whole process.
        Encoding = CodePagesEncodingProvider.Instance.GetEncoding(1252) ?? throw new NotSupportedException("The code page 1252 is missing."),
        Kind = CsvEncodingKind.Windows1252,
        Provisional = false,
    };

    private static (CsvEncodingKind Kind, bool IsProvisional) DetectEncoding(ReadOnlySpan<byte> head)
    {
        // The mark of UTF-32 starts with that of UTF-16.
        if (head.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xFE, 0, 0]) || head.StartsWith((ReadOnlySpan<byte>)[0, 0, 0xFE, 0xFF]))
        {
            throw new CsvFormatException(CsvProblem.Utf32);
        }

        if (head.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xFE]) || head.StartsWith((ReadOnlySpan<byte>)[0xFE, 0xFF]))
        {
            throw new CsvFormatException(CsvProblem.Utf16);
        }

        CheckIsText(head);
        if (head.StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF]))
        {
            return (CsvEncodingKind.Utf8Bom, false);
        }

        return Ascii.IsValid(head) ? (CsvEncodingKind.Utf8, true)
            : Utf8.IsValid(WithoutCutCharacter(head)) ? (CsvEncodingKind.Utf8, false)
            : (CsvEncodingKind.Windows1252, false);
    }

    private static void CheckIsText(ReadOnlySpan<byte> head)
    {
        // By the place in a group of four bytes.
        Span<int> zeros = stackalloc int[4];
        var controls = 0;
        for (var i = 0; i < head.Length; i++)
        {
            if (head[i] == 0)
            {
                zeros[i & 3]++;
            }
            else if (head[i] < ' ' && head[i] is not ((byte)'\t' or (byte)'\n' or (byte)'\f' or (byte)'\r'))
            {
                controls++;
            }
        }

        var (evenZeros, oddZeros) = (zeros[0] + zeros[2], zeros[1] + zeros[3]);
        if (evenZeros + oddZeros > 0)
        {
            if (controls * 100 <= head.Length && (IsUtf32(zeros[3], zeros[2], zeros[0], head.Length) || IsUtf32(zeros[0], zeros[1], zeros[3], head.Length)))
            {
                throw new CsvFormatException(CsvProblem.Utf32);
            }

            var isUtf16 = Math.Min(evenZeros, oddZeros) == 0 && Math.Max(evenZeros, oddZeros) >= head.Length / 2 * 9 / 10;
            throw new CsvFormatException(isUtf16 ? CsvProblem.Utf16 : CsvProblem.Binary);
        }

        if (controls * 100 > head.Length)
        {
            throw new CsvFormatException(CsvProblem.Binary);
        }
    }

    /// <summary>
    /// Of the four bytes of a character the highest is always zero, the next one in all but emoji and the like, and the lowest seldom. Without a zero in the next one it is
    /// a short UTF-16 text.
    /// </summary>
    private static bool IsUtf32(int highest, int next, int lowest, int length) =>
        length >= 4 && next > 0 && highest >= length / 4 && next >= length / 4 * 9 / 10 && lowest <= length / 40;

    /// <summary>The head without the first bytes of a character that goes on behind it.</summary>
    private static ReadOnlySpan<byte> WithoutCutCharacter(ReadOnlySpan<byte> head)
    {
        for (var back = 1; back <= Math.Min(3, head.Length); back++)
        {
            var c = head[^back];
            if ((c & 0xC0) != 0x80)
            {
                var length = c >= 0xF0 ? 4 : c >= 0xE0 ? 3 : c >= 0xC0 ? 2 : 1;
                return length > back ? head[..^back] : head;
            }
        }

        return head;
    }

    /// <summary>
    /// The apostrophe only when every field that starts with one also ends with one on the same line, and none starts with a quotation mark. Names and numbers
    /// start with a lone one ('s-Hertogenbosch, '0443), and taken for a quote it would swallow the rows up to the next.
    /// </summary>
    private static byte DetectQuote(ReadOnlySpan<byte> text, bool isWholeFile)
    {
        var quote = (byte)'"';
        var isStart = true;
        for (var i = 0; i < text.Length; i++)
        {
            if (isStart && text[i] == '"')
            {
                return (byte)'"';
            }

            if (isStart && text[i] == '\'')
            {
                var length = QuotedLength(text[i..]);
                if (length < 0 && !isWholeFile)
                {
                    // Cut by the end of the head: it says nothing.
                    return quote;
                }

                if (length <= 0)
                {
                    return (byte)'"';
                }

                quote = (byte)'\'';
                i += length - 1;
            }

            isStart = IsFieldEnd(text[i]);
        }

        return quote;
    }

    /// <summary>The length of a field in apostrophes, 0 when it does not end with one on its line, -1 when the text ends before that shows.</summary>
    private static int QuotedLength(ReadOnlySpan<byte> text)
    {
        for (var i = 1; i < text.Length; i++)
        {
            if (text[i] is (byte)'\n' or (byte)'\r')
            {
                return 0;
            }

            if (text[i] == '\'')
            {
                if (i + 1 == text.Length || IsFieldEnd(text[i + 1]))
                {
                    return i + 1;
                }

                if (text[++i] != '\'')
                {
                    return 0;
                }
            }
        }

        return -1;
    }

    private static bool IsFieldEnd(byte c) => c is (byte)'\n' or (byte)'\r' || Separators.Contains(c);

    /// <summary>The separator that gives the most records the same number of fields, more than one; a comma when there is none.</summary>
    private static byte DetectSeparator(ReadOnlySpan<byte> text, byte quote, bool isWholeFile)
    {
        var (best, mostRecords) = ((byte)',', 0);
        foreach (var separator in Separators)
        {
            var records = new Dictionary<int, int>();
            foreach (var fields in FieldCounts(text, separator, quote, isWholeFile))
            {
                if (fields > 1)
                {
                    var count = CollectionsMarshal.GetValueRefOrAddDefault(records, fields, out _)++ + 1;
                    if (count > mostRecords)
                    {
                        (best, mostRecords) = (separator, count);
                    }
                }
            }
        }

        return best;
    }

    /// <summary>The number of fields of the first records. A quote opens a quoted part behind any of the separators, so that a comma in quotes never counts.</summary>
    private static List<int> FieldCounts(ReadOnlySpan<byte> text, byte separator, byte quote, bool isWholeFile)
    {
        var counts = new List<int>();
        var fields = 1;
        var (isQuoted, isStart, isRecord) = (false, true, false);
        for (var i = 0; i < text.Length && counts.Count < SeparatorRecords; i++)
        {
            var c = text[i];
            isRecord = true;
            if (isQuoted)
            {
                if (c == quote)
                {
                    var isDoubled = i + 1 < text.Length && text[i + 1] == quote;
                    i += isDoubled ? 1 : 0;
                    isQuoted = isDoubled;
                }

                continue;
            }

            isQuoted = isStart && c == quote;
            isStart = IsFieldEnd(c);
            if (c == separator)
            {
                fields++;
            }
            else if (c is (byte)'\n' or (byte)'\r')
            {
                i += c == '\r' && i + 1 < text.Length && text[i + 1] == '\n' ? 1 : 0;
                counts.Add(fields);
                (fields, isRecord) = (1, false);
            }
        }

        // A record that is cut by the end of the head says nothing.
        if (isWholeFile && isRecord && counts.Count < SeparatorRecords)
        {
            counts.Add(fields);
        }

        return counts;
    }

    /// <summary>The mark in the columns of plain numbers. When they show none or both, a comma for a file with semicolons and a point for any other.</summary>
    private static char DetectDecimalMark(ReadOnlySpan<byte> text, byte separator, byte quote, bool isWholeFile)
    {
        var columns = new List<Marks>();
        var parser = new CsvRecordParser(text, separator, quote, isWholeFile);
        var fields = new CsvFieldList();
        for (var record = 0; record < DecimalRecords && parser.TryRead(fields); record++)
        {
            // The first record is the header.
            for (var col = 0; record > 0 && col < fields.Count; col++)
            {
                if (col == columns.Count)
                {
                    columns.Add(Marks.None);
                }

                var field = fields.Items[col];
                columns[col] |= MarkOf(text.Slice(field.Start, field.Length));
            }

            fields.Clear();
        }

        var hasComma = columns.Contains(Marks.Comma | Marks.Decimal);
        var hasPoint = columns.Contains(Marks.Point | Marks.Decimal);
        return hasComma != hasPoint ? hasComma ? ',' : '.' : separator == ';' ? ',' : '.';
    }

    /// <summary>The decimal mark of a value; <see cref="Marks.NoNumber"/> for one that is no plain number.</summary>
    private static Marks MarkOf(ReadOnlySpan<byte> value)
    {
        if (value.IsEmpty)
        {
            return Marks.None;
        }

        var digits = value[0] == '-' ? value[1..] : value;
        var at = digits.IndexOfAnyExceptInRange((byte)'0', (byte)'9');
        if (at < 0 && digits.Length > 0)
        {
            return Marks.None;
        }

        var isNumber = at > 0 && at < digits.Length - 1 && digits[at] is (byte)',' or (byte)'.' && !digits[(at + 1)..].ContainsAnyExceptInRange((byte)'0', (byte)'9');
        if (!isNumber)
        {
            return Marks.NoNumber;
        }

        // 1,234 and 22.500 may be whole numbers with a thousands separator.
        var isAmbiguous = at <= 3 && digits[0] != '0' && digits.Length - at - 1 == 3;
        return (digits[at] == ',' ? Marks.Comma : Marks.Point) | (isAmbiguous ? Marks.None : Marks.Decimal);
    }

    /// <summary>What the values of a column show. Only a column with exactly one of the two marks is evidence, and only when a value of it cannot be a whole number with a thousands separator.</summary>
    [Flags]
    private enum Marks : byte
    {
        None = 0,
        Comma = 1,
        Point = 2,
        NoNumber = 4,

        /// <summary>The mark of a value can only be a decimal mark.</summary>
        Decimal = 8,
    }
}
