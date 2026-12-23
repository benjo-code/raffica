using System.Text;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Csv;

/// <summary>How a field is written.</summary>
[Flags]
internal enum CsvFieldForms : byte
{
    Plain = 0,

    /// <summary>In quotes, which are not in the slice.</summary>
    Quoted = 1,

    /// <summary>With doubled quotes inside.</summary>
    Escaped = 2,

    /// <summary>With more text behind the closing quote; the slice starts at the opening quote.</summary>
    Raw = 4,
}

/// <summary>A field as a slice of the bytes it was read from.</summary>
internal readonly record struct CsvField(int Start, int Length, CsvFieldForms Forms)
{
    /// <summary>Whether the bytes of the slice are the text of the field.</summary>
    public bool IsVerbatim => (Forms & (CsvFieldForms.Escaped | CsvFieldForms.Raw)) == 0;
}

/// <summary>The fields of some records. The array is kept when the list is cleared.</summary>
internal sealed class CsvFieldList
{
    public CsvField[] Items { get; private set; } = new CsvField[64];

    public int Count { get; private set; }

    public void Clear() => Count = 0;

    public void CutTo(int count) => Count = count;

    public void Add(int start, int length, CsvFieldForms forms)
    {
        if (Count == Items.Length)
        {
            var longer = new CsvField[Items.Length * 2];
            Items.CopyTo(longer, 0);
            Items = longer;
        }

        Items[Count++] = new CsvField(start, length, forms);
    }
}

/// <summary>
/// Splits bytes of an encoding that contains ASCII into records and fields. As RFC 4180 says, and lenient as Excel is: a quote opens a quoted field only at the
/// start of a field and is a character elsewhere, text behind the closing quote belongs to the field as it is, and a record ends with CR LF, LF or CR.
/// Nothing is trimmed.
/// </summary>
internal ref struct CsvRecordParser(ReadOnlySpan<byte> data, byte separator, byte quote, bool isFinal)
{
    private readonly ReadOnlySpan<byte> _data = data;

    /// <summary>One past the last record that was read.</summary>
    public int Position { get; private set; }

    /// <summary>
    /// Adds the fields of the next record. False when no record is left, or when the last one may go on behind the data (never when it is final);
    /// then nothing was added and <see cref="Position"/> is where that record starts.
    /// </summary>
    public bool TryRead(CsvFieldList fields)
    {
        var count = fields.Count;
        if (Position < _data.Length && ReadRecord(fields) is >= 0 and var end)
        {
            Position = end;
            return true;
        }

        fields.CutTo(count);
        return false;
    }

    /// <summary>The text of a field, in <paramref name="buffer"/>, which is replaced when it is too small.</summary>
    public static ReadOnlySpan<char> Decode(ReadOnlySpan<byte> data, CsvField field, Encoding encoding, byte quote, ref char[] buffer)
    {
        var bytes = data.Slice(field.Start, field.Length);
        if (buffer.Length < encoding.GetMaxCharCount(bytes.Length))
        {
            buffer = new char[encoding.GetMaxCharCount(bytes.Length)];
        }

        var chars = buffer.AsSpan(0, encoding.GetChars(bytes, buffer));
        return field.IsVerbatim ? chars : Unquote(chars, (char)quote, (field.Forms & CsvFieldForms.Raw) != 0);
    }

    /// <summary>Makes doubled quotes single in place, in a raw field up to its closing quote, which goes with the opening one.</summary>
    private static Span<char> Unquote(Span<char> chars, char quote, bool isRaw)
    {
        var (from, to) = (isRaw ? 1 : 0, 0);
        while (from < chars.Length)
        {
            var c = chars[from++];
            if (c == quote)
            {
                if (from == chars.Length || chars[from] != quote)
                {
                    chars[from..].CopyTo(chars[to..]);
                    return chars[..(to + chars.Length - from)];
                }

                from++;
            }

            chars[to++] = c;
        }

        return chars[..to];
    }

    /// <summary>The end of the record at <see cref="Position"/>, -1 when it may go on behind the data.</summary>
    private readonly int ReadRecord(CsvFieldList fields)
    {
        var at = Position;
        for (var columns = 1; ; columns++)
        {
            if (columns > CellRef.MaxColumns)
            {
                throw new CsvFormatException(CsvProblem.TooManyColumns);
            }

            at = at < _data.Length && _data[at] == quote ? ReadQuoted(at, fields) : ReadPlain(at, fields);
            if (at < 0 || at == _data.Length)
            {
                return isFinal ? at : -1;
            }

            var end = _data[at++];
            if (end == separator)
            {
                continue;
            }

            if (end == '\r')
            {
                if (at == _data.Length && !isFinal)
                {
                    return -1;
                }

                at += at < _data.Length && _data[at] == '\n' ? 1 : 0;
            }

            return at;
        }
    }

    private readonly int ReadPlain(int start, CsvFieldList fields)
    {
        var end = EndOfText(start);
        fields.Add(start, end - start, CsvFieldForms.Plain);
        return end;
    }

    /// <summary>The place behind a field that starts with a quote, -1 when its closing quote may still come.</summary>
    private readonly int ReadQuoted(int open, CsvFieldList fields)
    {
        var start = open + 1;
        var forms = CsvFieldForms.Quoted;
        for (var from = start; ;)
        {
            var found = _data[from..].IndexOf(quote);
            if (found < 0)
            {
                // Never closed: the rest of the file is the field.
                fields.Add(start, _data.Length - start, forms);
                return isFinal ? _data.Length : -1;
            }

            var close = from + found;
            var next = close + 1;
            if (next < _data.Length && _data[next] == quote)
            {
                forms |= CsvFieldForms.Escaped;
                from = next + 1;
                continue;
            }

            if (next == _data.Length || _data[next] == separator || _data[next] is (byte)'\r' or (byte)'\n')
            {
                fields.Add(start, close - start, forms);
                return next;
            }

            var end = EndOfText(next);
            fields.Add(open, end - open, forms | CsvFieldForms.Raw);
            return end;
        }
    }

    private readonly int EndOfText(int start)
    {
        var length = _data[start..].IndexOfAny(separator, (byte)'\r', (byte)'\n');
        return length < 0 ? _data.Length : start + length;
    }
}
