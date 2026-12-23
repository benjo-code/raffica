using System.IO.Compression;

namespace SheetsCorpus.Generate;

/// <summary>The files the first screen is measured with. They are made when they are needed and never committed.</summary>
internal static class LargeFiles
{
    public const int Rows = 1_000_000;
    public const string CsvName = "firewall-1m.csv";
    public const string WorkbookName = "formulas-1m.xlsx";

    public static void Write(string folder, int rows)
    {
        Directory.CreateDirectory(folder);
        using (var writer = new StreamWriter(Path.Combine(folder, CsvName), append: false))
        {
            DelimitedText.Write(writer, RuleBooks.Records(rows), ',');
        }

        using var stream = File.Create(Path.Combine(folder, WorkbookName));
        RuleBooks.WithFormulas(rows).Write(stream, CompressionLevel.Fastest);
    }
}
