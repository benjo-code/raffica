using System.Text;
using Raffica.Sheets.Csv;
using Raffica.Sheets.Model;
using Raffica.Sheets.Tests.Support;
using Xunit;

namespace Raffica.Sheets.Tests.Csv;

/// <summary>Delimited files made in code (their line ends matter) and what an import of them shows.</summary>
internal sealed class CsvFixture : IDisposable
{
    private readonly TempFolder _folder = new();
    private int _files;

    public void Dispose() => _folder.Dispose();

    public string Write(ReadOnlySpan<byte> bytes)
    {
        var path = Path.Combine(_folder.Path, $"{_files++}.csv");
        File.WriteAllBytes(path, bytes);
        return path;
    }

    public string Write(string text) => Write(Encoding.UTF8.GetBytes(text));

    public static CsvImport Read(string path, CsvOptions? options = null)
    {
        using var file = CsvFile.Open(path, options);
        return file.ReadRest(TestContext.Current.CancellationToken);
    }

    public CsvImport ReadText(string text, CsvOptions? options = null) => Read(Write(text), options);

    /// <summary>The characters a cell stands for in the file; the empty text for no cell.</summary>
    public static string Shown(CsvImport import, int row, int col)
    {
        var value = import.Workbook.Sheets[0].Cells.Get(row, col);
        return value.Kind switch
        {
            CellKind.Empty => string.Empty,
            CellKind.Text => value.Text!,
            _ => ColumnTyper.Show(import.Columns[col], value.Number, import.Format.DecimalMark),
        };
    }

    public static string[] Row(CsvImport import, int row) =>
        [.. Enumerable.Range(0, import.Columns.Count).Select(col => Shown(import, row, col))];

    /// <summary>The record as a file has it: a field is quoted when it has to be.</summary>
    public static string Line(IEnumerable<string> fields, char separator, string lineEnd) =>
        string.Join(separator, fields.Select(f => f.AsSpan().IndexOfAny([separator, '"', '\r', '\n']) < 0 ? f : '"' + f.Replace("\"", "\"\"", StringComparison.Ordinal) + '"')) + lineEnd;
}
