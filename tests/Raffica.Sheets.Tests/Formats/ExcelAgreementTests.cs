using System.Globalization;
using Raffica.Sheets.Engine.Formats;
using Raffica.Sheets.Model;
using Raffica.TestSupport;
using Xunit;

namespace Raffica.Sheets.Tests.Formats;

/// <summary>Compares the number formats with what Excel shows (testdata/sheets-formats, written by tools/excel-format-probe.ps1).</summary>
public sealed class ExcelAgreementTests
{
    private static string[] Lines(string name) => File.ReadAllLines(Path.Combine(TestData.Root, "testdata", "sheets-formats", name));

    /// <summary>
    /// The settings of the Excel that answered: German Windows, with the separators of numbers the script sets. The date and time forms are
    /// written out because the language data of .NET differs between the systems.
    /// </summary>
    private static CultureInfo CultureOfExcel()
    {
        var culture = (CultureInfo)CultureInfo.GetCultureInfo("de-DE").Clone();
        culture.NumberFormat.NumberDecimalSeparator = ".";
        culture.NumberFormat.NumberGroupSeparator = ",";
        culture.DateTimeFormat.DateSeparator = ".";
        culture.DateTimeFormat.TimeSeparator = ":";
        culture.DateTimeFormat.LongDatePattern = "dddd, d. MMMM yyyy";
        culture.DateTimeFormat.LongTimePattern = "HH:mm:ss";
        return culture;
    }

    [Fact]
    public void EveryProbedCaseEqualsExcel()
    {
        var context = new FormatContext(false, CultureOfExcel());
        var differences = new List<string>();
        var lines = Lines("excel.tsv");
        foreach (var line in lines)
        {
            var fields = line.Split('\t');
            var value = fields[0].StartsWith('\'')
                ? CellValue.Str(fields[0][1..])
                : CellValue.Num(double.Parse(fields[0], NumberStyles.Float, CultureInfo.InvariantCulture));
            var format = NumberFormat.Parse(fields[1]);
            var shown = format.Format(value, context with { Date1904 = fields[2] == "1" });
            if (!format.IsSupported || !IsEqual(shown, fields[3]))
            {
                differences.Add($"{fields[0]} as {fields[1]}: Excel |{fields[3]}|, Sheets |{shown.Text}|{(format.IsSupported ? string.Empty : ", not supported")}");
            }
        }

        Assert.True(lines.Length >= 3700);
        Assert.True(differences.Count == 0, $"{differences.Count} of {lines.Length} cases differ:\n" + string.Join('\n', differences));
    }

    [Fact]
    public void ExcelWasAskedForEveryCase()
    {
        Assert.Equal(Lines("cases.tsv"), Lines("excel.tsv").Select(line => line[..line.LastIndexOf('\t')]));
    }

    /// <summary>Excel fills a cell that cannot be shown with "#", and at a fill it repeats the character as often as the column takes it.</summary>
    private static bool IsEqual(FormattedValue shown, string excel)
    {
        if (shown.IsOverflow)
        {
            return excel.Length > 0 && excel.All(c => c == '#');
        }

        if (shown.FillAt < 0)
        {
            return excel == shown.Text;
        }

        var rest = shown.Text[shown.FillAt..];
        var filled = excel.Length - shown.Text.Length;
        return filled >= 0
            && excel.StartsWith(shown.Text[..shown.FillAt], StringComparison.Ordinal)
            && excel.EndsWith(rest, StringComparison.Ordinal)
            && excel.AsSpan(shown.FillAt, filled).IndexOfAnyExcept(shown.FillChar) < 0;
    }
}
