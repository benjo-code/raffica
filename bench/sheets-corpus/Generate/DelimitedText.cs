using System.Text;

namespace SheetsCorpus.Generate;

/// <summary>Writes delimited text as Excel does: a field is quoted when it holds the separator, a quote or a line break.</summary>
internal static class DelimitedText
{
    public static void Write(TextWriter writer, IEnumerable<IReadOnlyList<string>> rows, char separator, string lineEnd = "\r\n")
    {
        ReadOnlySpan<char> special = [separator, '"', '\r', '\n'];
        foreach (var row in rows)
        {
            for (var i = 0; i < row.Count; i++)
            {
                if (i > 0)
                {
                    writer.Write(separator);
                }

                var field = row[i];
                if (field.AsSpan().IndexOfAny(special) < 0)
                {
                    writer.Write(field);
                }
                else
                {
                    writer.Write('"');
                    writer.Write(field.Replace("\"", "\"\"", StringComparison.Ordinal));
                    writer.Write('"');
                }
            }

            writer.Write(lineEnd);
        }
    }

    public static byte[] Bytes(Encoding encoding, IEnumerable<IReadOnlyList<string>> rows, char separator, string lineEnd = "\r\n")
    {
        using var stream = new MemoryStream();
        using (var writer = new StreamWriter(stream, encoding, leaveOpen: true))
        {
            Write(writer, rows, separator, lineEnd);
        }

        return stream.ToArray();
    }
}
