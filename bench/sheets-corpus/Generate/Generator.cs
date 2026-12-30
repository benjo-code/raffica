using System.Text;

namespace SheetsCorpus.Generate;

/// <summary>A file the generator makes.</summary>
/// <param name="Path">Its path in the corpus.</param>
/// <param name="Build">Makes its bytes, the same ones on every call and every system.</param>
internal sealed record GeneratedFile(string Path, Func<byte[]> Build);

/// <summary>The generated files of the corpus. Every text in them is made up.</summary>
internal static class Generator
{
    private const int GermanRows = 400;
    private const int CsvRows = 2000;
    private const int WorkbookRows = 400;

    public static IReadOnlyList<GeneratedFile> Files { get; } =
    [
        Workbook("generated-values", CellBooks.Values),
        Workbook("generated-inline-strings", CellBooks.InlineStrings),
        Workbook("generated-formulas", CellBooks.Formulas),
        Workbook("generated-dynamic-arrays", CellBooks.DynamicArrays),
        Workbook("generated-unsupported", FormulaBooks.Unsupported),
        Workbook("generated-date1904", CellBooks.Date1904),
        Workbook("generated-styles", LayoutBooks.Styles),
        Workbook("generated-conditions", LayoutBooks.Conditions),
        Workbook("generated-extensions", LayoutBooks.Extensions),
        Workbook("generated-excel-mac-view", LayoutBooks.ExcelForMac),
        Workbook("generated-sheets", LayoutBooks.Sheets),
        Workbook("generated-objects", ObjectBooks.Objects),
        Workbook("generated-notes-chart-filter", ObjectBooks.OnFilteredRows),
        Workbook("generated-pivot", ObjectBooks.Pivot),
        Workbook("generated-rules", () => RuleBooks.WithFormulas(WorkbookRows)),
        Csv("generated-csv-rules", () => DelimitedText.Bytes(new UTF8Encoding(false), RuleBooks.Records(CsvRows), ',')),
        Csv("generated-csv-german", () => DelimitedText.Bytes(Encoding.Latin1, RuleBooks.GermanRecords(GermanRows).Select(WithoutEmoji), ';')),
        Csv("generated-csv-tabs", () => DelimitedText.Bytes(new UTF8Encoding(true), UnevenRecords(), '\t', "\n")),
    ];

    private static GeneratedFile Workbook(string id, Func<BookBuilder> make) => new($"{id}/{id}.xlsx", () => make().Build());

    private static GeneratedFile Csv(string id, Func<byte[]> make) => new($"{id}/{id}.csv", make);

    /// <summary>A question mark for what Windows-1252 does not have. The other characters of the rules have the same bytes there as in Latin-1.</summary>
    private static string[] WithoutEmoji(IReadOnlyList<string> record) =>
        [.. record.Select(field => string.Concat(field.EnumerateRunes().Select(r => r.Value < 0x100 ? r.ToString() : "?")))];

    /// <summary>Records of different lengths, with line ends and white space in their fields.</summary>
    private static IEnumerable<IReadOnlyList<string>> UnevenRecords() =>
    [
        ["key", "value", "note"],
        ["a", "1"],
        ["b", "2.5", "first line\r\nsecond line\nthird", "one more"],
        ["c", "", " spaces "],
        ["d", "-0", "'quoted'"],
        ["e", "1e3", "a \"quote\""],
        ["f", "2024-02-29", "2023-02-29"],
        ["ä ö ü ß", "€ 5", "日本語 😀"],
        ["h"],
    ];
}
