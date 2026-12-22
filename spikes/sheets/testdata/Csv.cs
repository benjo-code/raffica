using System.Text;

namespace SheetsTestData;

static class Csv
{
    /// <summary>Excel's rule: a field is quoted when it holds the separator, a quote or a line break.</summary>
    public static void Write(Stream target, IEnumerable<string[]> rows, char sep, bool decimalComma, Encoding encoding)
    {
        using var w = new StreamWriter(target, encoding, 1 << 16);
        char[] special = [sep, '"', '\n', '\r'];
        foreach (var row in rows)
        {
            for (int c = 0; c < row.Length; c++)
            {
                if (c > 0) w.Write(sep);
                var t = row[c];
                if (decimalComma && c == 12) t = DecimalComma(t);
                if (t.AsSpan().IndexOfAny(special) >= 0)
                {
                    w.Write('"');
                    w.Write(t.Replace("\"", "\"\""));
                    w.Write('"');
                }
                else w.Write(t);
            }
            w.Write("\r\n");
        }
    }

    /// <summary>The hit count column is the only decimal one: a number with a point is written with a comma.</summary>
    public static string DecimalComma(string t) => t.Length > 0 && t.All(ch => char.IsAsciiDigit(ch) || ch == '.') ? t.Replace('.', ',') : t;

    /// <summary>A small RFC 4180 reader: quoted fields, doubled quotes, CRLF or LF records, line breaks inside quotes.</summary>
    public static List<string[]> Parse(string text, char sep)
    {
        var rows = new List<string[]>();
        var row = new List<string>();
        var sb = new StringBuilder();
        bool quoted = false, any = false;
        for (int i = 0; i < text.Length; i++)
        {
            char ch = text[i];
            if (quoted)
            {
                if (ch == '"')
                {
                    if (i + 1 < text.Length && text[i + 1] == '"') { sb.Append('"'); i++; }
                    else quoted = false;
                }
                else sb.Append(ch);
                continue;
            }
            if (ch == '"' && sb.Length == 0) { quoted = true; any = true; }
            else if (ch == sep) { row.Add(sb.ToString()); sb.Clear(); any = true; }
            else if (ch == '\r' || ch == '\n')
            {
                if (ch == '\r' && i + 1 < text.Length && text[i + 1] == '\n') i++;
                row.Add(sb.ToString()); sb.Clear();
                rows.Add(row.ToArray()); row.Clear(); any = false;
            }
            else { sb.Append(ch); any = true; }
        }
        if (any || sb.Length > 0 || row.Count > 0) { row.Add(sb.ToString()); rows.Add(row.ToArray()); }
        return rows;
    }

    public static string Escape(string t) => t.Replace("\\", "\\\\").Replace("\t", "\\t").Replace("\n", "\\n");

    public static string Unescape(string t)
    {
        if (t.IndexOf('\\') < 0) return t;
        var sb = new StringBuilder(t.Length);
        for (int i = 0; i < t.Length; i++)
        {
            if (t[i] == '\\' && i + 1 < t.Length)
            {
                char n = t[++i];
                sb.Append(n switch { 't' => '\t', 'n' => '\n', _ => n });
            }
            else sb.Append(t[i]);
        }
        return sb.ToString();
    }

    public static List<string[]> ParseTsv(string text)
    {
        var rows = new List<string[]>();
        foreach (var line in text.Split('\n'))
        {
            if (line.Length == 0) continue; // the text ends with the last row's "\n"
            rows.Add(line.Split('\t').Select(Unescape).ToArray());
        }
        return rows;
    }
}
