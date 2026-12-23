using System.Globalization;
using System.Text;
using Raffica.Sheets.Csv;
using Raffica.Sheets.Model;

namespace SheetsCorpus;

/// <summary>
/// Proves that every cell of an imported file stands for the characters the file has: the file is read a second time by a plain reader and each value is printed by
/// code of its own, so a fault of the library does not hide itself.
/// </summary>
internal static class CsvProof
{
    /// <summary>What is wrong, a fixed sentence with at most the place of a cell, or null.</summary>
    public static string? Check(string path, CsvImport import)
    {
        ArgumentNullException.ThrowIfNull(import);
        if (!import.Complete || import.RowsNotLoaded != 0)
        {
            return "the file was not read to its end";
        }

        var format = import.Format;
        var sheet = import.Workbook.Sheets[0];
        using var stream = File.OpenRead(path);
        stream.Position = format.BomLength;
        using var reader = new StreamReader(stream, format.Encoding, detectEncodingFromByteOrderMarks: false);
        var rows = 0;
        foreach (var record in Records(reader, format.Separator, format.Quote))
        {
            for (var col = 0; col < Math.Max(record.Count, import.Columns.Count); col++)
            {
                if (Shown(import, sheet.Cells.Get(rows, col), col) != (col < record.Count ? record[col] : string.Empty))
                {
                    return $"the cell {new CellRef(rows, col)} does not print back";
                }
            }

            rows++;
        }

        // The last records of a file may be empty ones, which make no cell.
        return sheet.Cells.RowCount > rows ? "there are more rows than records" : null;
    }

    private static string Shown(CsvImport import, CellValue value, int col) => value.Kind switch
    {
        CellKind.Empty => string.Empty,
        CellKind.Text => value.Text!,
        CellKind.Bool => value.Number != 0 ? "TRUE" : "FALSE",
        CellKind.Number when import.Columns[col] is { Type: ColumnType.Date, Style: var style } =>
            new DateTime(1899, 12, 30, 0, 0, 0, DateTimeKind.Unspecified).AddDays(value.Number).ToString(style == DateStyle.Iso ? "yyyy-MM-dd" : "dd.MM.yyyy", CultureInfo.InvariantCulture),
        CellKind.Number => value.Number.ToString(CultureInfo.InvariantCulture).Replace('.', import.Format.DecimalMark),
        _ => "\0",
    };

    /// <summary>The records of RFC 4180 with any line end; a line with nothing in it is none.</summary>
    private static IEnumerable<List<string>> Records(StreamReader reader, char separator, char quote)
    {
        var fields = new List<string>();
        var field = new StringBuilder();
        var isBlank = true;
        while (reader.Read() is >= 0 and var next)
        {
            var c = (char)next;
            if (c == quote && field.Length == 0)
            {
                ReadQuoted(reader, quote, field);
                isBlank = false;
            }
            else if (c == separator)
            {
                Take();
                isBlank = false;
            }
            else if (c is '\r' or '\n')
            {
                if (c == '\r' && reader.Peek() == '\n')
                {
                    reader.Read();
                }

                if (!isBlank)
                {
                    Take();
                    yield return fields;
                    fields = [];
                    isBlank = true;
                }
            }
            else
            {
                field.Append(c);
                isBlank = false;
            }
        }

        if (!isBlank)
        {
            Take();
            yield return fields;
        }

        void Take()
        {
            fields.Add(field.ToString());
            field.Clear();
        }
    }

    private static void ReadQuoted(StreamReader reader, char quote, StringBuilder field)
    {
        while (reader.Read() is >= 0 and var next)
        {
            if (next != quote)
            {
                field.Append((char)next);
            }
            else if (reader.Peek() == quote)
            {
                field.Append((char)reader.Read());
            }
            else
            {
                return;
            }
        }
    }
}
