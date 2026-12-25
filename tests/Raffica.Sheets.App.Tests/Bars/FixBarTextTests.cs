using System.Text;
using Raffica.Sheets.Bars;
using Raffica.Sheets.Csv;
using Raffica.Sheets.Reading;
using Xunit;

namespace Raffica.SheetsApp.Tests.Bars;

/// <summary>What the fix bar says about a text file and about a change of a column.</summary>
public sealed class FixBarTextTests
{
    /// <summary>Columns by letters: n and d are typed, t is text and e has no values.</summary>
    private static CsvDetails Details(string columns, char separator = ';', char mark = ',', bool isComplete = true, long notLoaded = 0, CsvEncodingKind kind = CsvEncodingKind.Utf8) => new(
        new CsvFormat(Encoding.UTF8, separator, '"', mark, kind, 0, Provisional: false),
        [.. columns.Select(c => c switch
        {
            'n' => new CsvColumn(ColumnType.Number, DateStyle.None),
            'd' => new CsvColumn(ColumnType.Date, DateStyle.Iso),
            'b' => new CsvColumn(ColumnType.Bool, DateStyle.None),
            't' => new CsvColumn(ColumnType.Text, DateStyle.None),
            _ => new CsvColumn(ColumnType.Empty, DateStyle.None),
        })],
        isComplete,
        notLoaded,
        FellBackToWindows1252: false,
        HasInvalidBytes: false,
        new CsvOptions());

    [Theory]
    [InlineData("en", "nndbttttt", "UTF-8, separated by semicolons, decimal comma. 4 of 9 columns have a type, 5 are text.")]
    [InlineData("de", "nndbttttt", "UTF-8, durch Semikolons getrennt, Dezimalkomma. 4 von 9 Spalten haben einen Typ, 5 sind Text.")]
    [InlineData("en", "nt", "UTF-8, separated by semicolons, decimal comma. 1 of 2 columns has a type, 1 is text.")]
    [InlineData("de", "nt", "UTF-8, durch Semikolons getrennt, Dezimalkomma. 1 von 2 Spalten hat einen Typ, 1 ist Text.")]
    [InlineData("en", "nen", "UTF-8, separated by semicolons, decimal comma. 2 of 3 columns have a type.")]
    [InlineData("en", "tte", "UTF-8, separated by semicolons, decimal comma. No column has a type, 2 are text.")]
    [InlineData("de", "tte", "UTF-8, durch Semikolons getrennt, Dezimalkomma. Keine Spalte hat einen Typ, 2 sind Text.")]
    public void TheSentenceSaysWhatWasDetected(string language, string columns, string expected)
    {
        TestCulture.Use(language);
        Assert.Equal(expected, FixBarText.Of(Details(columns)));
    }

    [Theory]
    [InlineData(',', '.', "UTF-8, separated by commas, decimal point.")]
    [InlineData('\t', ',', "UTF-8, separated by tabs, decimal comma.")]
    [InlineData('|', '.', "UTF-8, separated by vertical bars, decimal point.")]
    public void EverySeparatorAndMarkHasItsWord(char separator, char mark, string expected) =>
        Assert.StartsWith(expected + " ", FixBarText.Of(Details("nt", separator, mark)), StringComparison.Ordinal);

    [Fact]
    public void TheEncodingIsNamed()
    {
        Assert.StartsWith("UTF-8, ", FixBarText.Of(Details("nt", kind: CsvEncodingKind.Utf8Bom)), StringComparison.Ordinal);
        Assert.StartsWith("Windows-1252, ", FixBarText.Of(Details("nt", kind: CsvEncodingKind.Windows1252)), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("en", "", "The file is empty.")]
    [InlineData("de", "", "Die Datei ist leer.")]
    [InlineData("en", "ee", "UTF-8, separated by semicolons, decimal comma. There are no values below the header.")]
    [InlineData("de", "ee", "UTF-8, durch Semikolons getrennt, Dezimalkomma. Unter der Kopfzeile stehen keine Werte.")]
    [InlineData("en", "n", "UTF-8, one column, decimal comma. The column has a type.")]
    [InlineData("en", "t", "UTF-8, one column, decimal comma. The column is text.")]
    [InlineData("de", "t", "UTF-8, eine Spalte, Dezimalkomma. Die Spalte ist Text.")]
    [InlineData("en", "e", "UTF-8, one column, decimal comma. There are no values below the header.")]
    public void AnEmptyFileAHeaderAloneAndOneColumnHaveAProperSentence(string language, string columns, string expected)
    {
        TestCulture.Use(language);
        Assert.Equal(expected, FixBarText.Of(Details(columns)));
    }

    // More lines can have more columns, so nothing is said that a later line could prove wrong.
    [Theory]
    [InlineData("nt", "UTF-8, separated by semicolons, decimal comma. ")]
    [InlineData("n", "UTF-8, decimal comma. ")]
    [InlineData("", "UTF-8, decimal comma. ")]
    public void AFileThatIsStillReadHasNoCounts(string columns, string start)
    {
        Assert.Equal(start + "Still reading.", FixBarText.Of(Details(columns, isComplete: false)));
        Assert.Equal(start + "The file could not be read to the end.", FixBarText.Of(Details(columns, isComplete: false), isBroken: true));
    }

    [Theory]
    [InlineData("en", 12, 1_048_576, "12 rows were not loaded: a sheet holds 1,048,576.")]
    [InlineData("de", 12, 1_048_576, "12 Zeilen wurden nicht geladen: Ein Blatt fasst 1.048.576.")]
    [InlineData("en", 1, 50, "1 row was not loaded: a sheet holds 50.")]
    [InlineData("de", 1, 50, "1 Zeile wurde nicht geladen: Ein Blatt fasst 50.")]
    [InlineData("en", 12_345, 50, "12,345 rows were not loaded: a sheet holds 50.")]
    public void RowsThatWereNotLoadedAreCounted(string language, long rows, int limit, string expected)
    {
        TestCulture.Use(language);
        var text = FixBarText.Of(Details("nt", notLoaded: rows) with { Options = new CsvOptions(MaxRows: limit) });
        Assert.EndsWith(". " + expected, text, StringComparison.Ordinal);
    }

    [Fact]
    public void BytesThatAreNoUtf8AreSaid()
    {
        var details = Details("nt");
        Assert.EndsWith(" 1 is text. Some bytes are not UTF-8 and are shown as \uFFFD.", FixBarText.Of(details with { HasInvalidBytes = true }), StringComparison.Ordinal);
        Assert.EndsWith(" 1 is text. Read as Windows-1252, because the file is not UTF-8.", FixBarText.Of(details with { FellBackToWindows1252 = true }), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("en", 2, 998, 2, "Column C: 998 values converted, 2 left as text.")]
    [InlineData("de", 2, 998, 2, "Spalte C: 998 Werte umgewandelt, 2 bleiben Text.")]
    [InlineData("en", 26, 1, 1, "Column AA: 1 value converted, 1 left as text.")]
    [InlineData("de", 26, 1, 1, "Spalte AA: 1 Wert umgewandelt, 1 bleibt Text.")]
    [InlineData("en", 0, 1_234_567, 0, "Column A: 1,234,567 values converted.")]
    [InlineData("de", 0, 1_234_567, 0, "Spalte A: 1.234.567 Werte umgewandelt.")]
    [InlineData("en", 0, 0, 3, "Column A: no value converted, 3 left as text.")]
    [InlineData("de", 0, 0, 3, "Spalte A: kein Wert umgewandelt, 3 bleiben Text.")]
    public void AChangeOfAColumnIsCounted(string language, int column, int converted, int left, string expected)
    {
        TestCulture.Use(language);
        Assert.Equal(expected, FixBarText.Of(new ColumnChange(column, converted, left)));
    }
}
