using System.Text;

namespace ReadBench.Csv;

/// <summary>
/// One field of a record as a slice of the byte buffer it was read from. A clean quoted field (the closing quote right before a
/// separator or a line end) points at its content without the quotes; <see cref="Escaped"/> says it holds doubled quotes. A
/// field with text after its closing quote (<c>"ab"c</c>, read leniently) is <see cref="Raw"/>: the slice is the whole field
/// with its quotes and is unquoted on decoding.
/// </summary>
public readonly record struct FieldSlice(int Start, int Length, byte Flags)
{
    public const byte QuotedFlag = 1, EscapedFlag = 2, RawFlag = 4;
    public bool Quoted => (Flags & QuotedFlag) != 0;
    public bool Escaped => (Flags & EscapedFlag) != 0;
    public bool Raw => (Flags & RawFlag) != 0;
}

/// <summary>A growable list of fields (one record, or all records of a chunk).</summary>
public sealed class FieldList
{
    public FieldSlice[] Items = new FieldSlice[64];
    public int Count;

    public void Clear() => Count = 0;

    public void Add(int start, int length, byte flags)
    {
        if (Count == Items.Length) Array.Resize(ref Items, Items.Length * 2);
        Items[Count++] = new FieldSlice(start, length, flags);
    }
}

/// <summary>
/// The record parser on bytes of an ASCII-compatible encoding (UTF-8 or Windows-1252; UTF-16 is transcoded to UTF-8 first).
/// RFC 4180 with Excel's leniency: a quote starts a quoted field only at the start of a field (elsewhere it is a character),
/// a doubled quote inside is one quote, line breaks inside quotes belong to the field, records end at CRLF, LF or a lone CR.
/// Nothing is trimmed and nothing is interpreted: a field is the bytes between its separators.
/// </summary>
public ref struct CsvRecordParser(ReadOnlySpan<byte> data, byte sep, byte quote, bool final = true)
{
    readonly ReadOnlySpan<byte> _d = data;
    int _pos;

    public int Position { readonly get => _pos; set => _pos = value; }

    /// <summary>
    /// Reads the next record into <paramref name="fields"/> (appended; positions are into the data). False when the data is used
    /// up. <paramref name="complete"/> is false when the data ended inside the record and more may follow (only when not
    /// final): then nothing was added and the position did not move.
    /// </summary>
    public bool Next(FieldList fields, out bool complete)
    {
        int mark = fields.Count;
        var d = _d;
        int p = _pos;
        complete = false;
        if (p >= d.Length) return false;
        Span<byte> stops = [sep, (byte)'\r', (byte)'\n'];
        while (true)
        {
            if (p < d.Length && d[p] == quote)
            {
                int start = p + 1, q = start;
                byte flags = FieldSlice.QuotedFlag;
                int close;
                while (true)
                {
                    int k = d[q..].IndexOf(quote);
                    if (k < 0) { close = -1; break; }
                    if (q + k + 1 < d.Length && d[q + k + 1] == quote) { flags |= FieldSlice.EscapedFlag; q += k + 2; continue; }
                    if (q + k + 1 == d.Length && !final) { close = -2; break; }   // a quote at the very end: doubled or closing, unknown yet
                    close = q + k;
                    break;
                }
                if (close < 0)
                {
                    if (!final) { fields.Count = mark; return true; }
                    // unterminated at the end of the file: the rest is the field
                    fields.Add(start, d.Length - start, flags);
                    _pos = d.Length;
                    complete = true;
                    return true;
                }
                p = close + 1;
                if (p < d.Length && d[p] != sep && d[p] != '\r' && d[p] != '\n')
                {
                    // text after the closing quote: the whole field raw, up to the next separator or line end outside quotes
                    int e = p;
                    bool inQuote = false;
                    while (e < d.Length && (inQuote || (d[e] != sep && d[e] != '\r' && d[e] != '\n'))) { if (d[e] == quote) inQuote = !inQuote; e++; }
                    if (e == d.Length && !final) { fields.Count = mark; return true; }
                    fields.Add(start - 1, e - (start - 1), FieldSlice.RawFlag | FieldSlice.QuotedFlag);
                    p = e;
                }
                else fields.Add(start, close - start, flags);
            }
            else
            {
                int k = d[p..].IndexOfAny(stops);
                int end = k < 0 ? d.Length : p + k;
                if (k < 0 && !final) { fields.Count = mark; return true; }
                fields.Add(p, end - p, 0);
                p = end;
            }

            if (p >= d.Length)
            {
                if (!final) { fields.Count = mark; return true; }
                _pos = p;
                complete = true;
                return true;
            }
            byte b = d[p];
            if (b == sep)
            {
                p++;
                if (p == d.Length)
                {
                    if (!final) { fields.Count = mark; return true; }
                    fields.Add(p, 0, 0);
                    _pos = p;
                    complete = true;
                    return true;
                }
                continue;
            }
            // a line end
            if (b == '\r')
            {
                if (p + 1 == d.Length && !final) { fields.Count = mark; return true; }   // the LF may follow in the next read
                p += p + 1 < d.Length && d[p + 1] == '\n' ? 2 : 1;
            }
            else p++;
            _pos = p;
            complete = true;
            return true;
        }
    }

    /// <summary>The text of a field: decoded, quotes removed, doubled quotes made single.</summary>
    public static string Decode(ReadOnlySpan<byte> data, FieldSlice f, Encoding enc, byte quote)
    {
        if (f.Length == 0) return "";
        var s = enc.GetString(data.Slice(f.Start, f.Length));
        if (f.Raw) return Unquote(s, (char)quote);
        if (f.Escaped) return s.Replace(new string((char)quote, 2), new string((char)quote, 1));
        return s;
    }

    /// <summary>Decodes into <paramref name="buffer"/> (grown when too small) and returns the characters.</summary>
    public static ReadOnlySpan<char> DecodeInto(ReadOnlySpan<byte> data, FieldSlice f, Encoding enc, byte quote, ref char[] buffer)
    {
        if (f.Length == 0) return [];
        var bytes = data.Slice(f.Start, f.Length);
        int max = enc.GetMaxCharCount(bytes.Length);
        if (buffer.Length < max) buffer = new char[Math.Max(max, buffer.Length * 2)];
        int n = enc.GetChars(bytes, buffer);
        Span<char> chars = buffer.AsSpan(0, n);
        if (!f.Escaped && !f.Raw) return chars;
        if (f.Raw) { var u = Unquote(new string(chars), (char)quote); u.CopyTo(buffer); return buffer.AsSpan(0, u.Length); }
        // doubled quotes to one, in place
        char qc = (char)quote;
        int w = 0;
        for (int r = 0; r < n; r++)
        {
            chars[w++] = chars[r];
            if (chars[r] == qc && r + 1 < n && chars[r + 1] == qc) r++;
        }
        return buffer.AsSpan(0, w);
    }

    static string Unquote(string raw, char q)
    {
        var sb = new StringBuilder(raw.Length);
        bool inQuote = false;
        for (int i = 0; i < raw.Length; i++)
        {
            char c = raw[i];
            if (c == q)
            {
                if (inQuote && i + 1 < raw.Length && raw[i + 1] == q) { sb.Append(q); i++; }
                else inQuote = !inQuote;
            }
            else sb.Append(c);
        }
        return sb.ToString();
    }
}
