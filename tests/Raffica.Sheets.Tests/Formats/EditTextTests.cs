using System.Globalization;
using Raffica.Sheets.Engine.Formats;
using Xunit;

namespace Raffica.Sheets.Tests.Formats;

/// <summary>The whole value of a number, as a formula bar shows it and as it is typed.</summary>
public sealed class EditTextTests
{
    private static string Of(string code, double value, string culture = "en-US", bool date1904 = false) =>
        NumberFormat.Parse(code).EditText(value, new FormatContext(date1904, CultureInfo.GetCultureInfo(culture)));

    [Theory]
    [InlineData("General", 0, "0")]
    [InlineData("General", 0.30000000000000004, "0.3")]
    [InlineData("0", 0.3333333333333333, "0.333333333333333")]
    [InlineData("0.00", 10.555, "10.555")]
    [InlineData("#,##0.00", -1234567.891, "-1234567.891")]
    [InlineData("0.00E+00", 1230000, "1230000")]
    [InlineData("# ?/?", 0.5, "0.5")]
    [InlineData("\"about\" 0", 7.25, "7.25")]
    [InlineData("0;;", 0, "0")]
    [InlineData("@", 1.5, "1.5")]
    [InlineData("General", 1234567890123456789, "1234567890123460000")]
    [InlineData("General", 1E+20, "100000000000000000000")]
    [InlineData("General", 1E+21, "1E+21")]
    [InlineData("General", -1.5E+300, "-1.5E+300")]
    [InlineData("General", 0.0000012, "0.0000012")]
    [InlineData("General", 1.23456789012345E-10, "1.23456789012345E-10")]
    public void ANumberHasAllItsDigitsWhateverTheFormatShows(string code, double value, string expected) => Assert.Equal(expected, Of(code, value));

    [Theory]
    [InlineData("0%", 0.125, "12.5%")]
    [InlineData("0%", 0.07, "7%")]
    [InlineData("0.00%", -0.3333333333333333, "-33.3333333333333%")]
    [InlineData("0\\%", 5, "5")]
    [InlineData("0\"%\"", 5, "5")]
    public void APercentageHasItsSign(string code, double value, string expected)
    {
        Assert.Equal(expected, Of(code, value));
        Assert.Equal(expected.EndsWith('%') ? NumberKind.Percentage : NumberKind.Number, NumberFormat.Parse(code).KindOf(value));
    }

    // Read from the formula bar of Excel: Docs/sheets-excel-check.md, "The formula bar and the figures".
    [Theory]
    [InlineData("General", 123456789012345, "123456789012345")]
    [InlineData("General", 1234567890123456789, "1234567890123460000")]
    [InlineData("General", 1E+19, "10000000000000000000")]
    [InlineData("General", 1E+20, "100000000000000000000")]
    [InlineData("General", 1E+21, "1E+21")]
    [InlineData("General", 1.5E+25, "1,5E+25")]
    [InlineData("General", 12345678901.2345, "12345678901,2345")]
    [InlineData("General", 0.1, "0,1")]
    [InlineData("General", 0.0001, "0,0001")]
    [InlineData("General", 0.00001234, "0,00001234")]
    [InlineData("General", 1.23456789012345E-9, "1,23456789012345E-09")]
    [InlineData("General", 1E-10, "0,0000000001")]
    [InlineData("General", 1.5E-19, "1,5E-19")]
    [InlineData("General", 1.5E-20, "1,5E-20")]
    [InlineData("General", -0.000123456789012345, "-0,000123456789012345")]
    [InlineData("0.00", 1E+21, "1E+21")]
    [InlineData("0.00", 0.00001234, "0,00001234")]
    [InlineData("#,##0.00", 1234.5, "1234,5")]
    [InlineData("0.00E+00", 12345, "12345")]
    [InlineData("# ?/?", 0.5, "0,5")]
    [InlineData("0%", 0.125, "12,5%")]
    [InlineData("0%", 0.123456789, "12,3456789%")]
    [InlineData("0.00%", 12.5, "1250%")]
    [InlineData("0%", 0.000001, "0,0001%")]
    [InlineData("0%", -0.5, "-50%")]
    [InlineData("yyyy-mm-dd", 45000, "15.03.2023")]
    [InlineData("yyyy-mm-dd", 45000.25, "15.03.2023  06:00:00")]
    [InlineData("yyyy-mm-dd hh:mm", 45000.25, "15.03.2023  06:00:00")]
    [InlineData("yyyy-mm-dd hh:mm", 45000, "15.03.2023  00:00:00")]
    [InlineData("hh:mm", 0.5, "12:00:00")]
    [InlineData("hh:mm:ss", 0.123456789, "02:57:47")]
    [InlineData("[h]:mm", 1.5, "01.01.1900  12:00:00")]
    [InlineData("[h]:mm:ss", 30.25, "30.01.1900  06:00:00")]
    [InlineData("yyyy-mm-dd", 59, "28.02.1900")]
    [InlineData("yyyy-mm-dd", 60, "29.02.1900")]
    [InlineData("yyyy-mm-dd", 0, "00.01.1900")]
    [InlineData("yyyy-mm-dd", -1, "-1")]
    [InlineData("mmm yy", 45000.5, "15.03.2023  12:00:00")]
    [InlineData("hh:mm", 1.5, "01.01.1900  12:00:00")]
    public void AValueReadsAsInTheFormulaBarOfExcel(string code, double value, string expected) => Assert.Equal(expected, Of(code, value, "de-DE"));

    // Excel shows 15 March with a clock at midnight here, a day too early.
    [Fact]
    public void ATimeRightBeforeMidnightIsRoundedToTheNextDay() => Assert.Equal("16.03.2023  00:00:00", Of("yyyy-mm-dd hh:mm", 45000.999999, "de-DE"));

    // 25 December 2026 is 46381.
    [Theory]
    [InlineData("mmm-yy", 46381, "12/25/2026")]
    [InlineData("yyyy", 46381.5625, "12/25/2026  1:30:00 PM")]
    [InlineData("h:mm", 0.75, "6:00:00 PM")]
    [InlineData("h:mm", 0, "12:00:00 AM")]
    [InlineData("d", 0, "1/0/1900")]
    [InlineData("d", 0.5, "1/0/1900  12:00:00 PM")]
    [InlineData("d", 46380.999999, "12/25/2026")]
    [InlineData("AM/PM", 2, "1/2/1900  12:00:00 AM")]
    [InlineData("[$-F400]h:mm:ss AM/PM", 0, "12:00:00 AM")]
    [InlineData("[$-F800]dddd", 46381, "12/25/2026")]
    [InlineData("d", 3000000, "3000000")]
    public void ADateHasTheTimeWhenTheValueOrTheFormatHasOne(string code, double value, string expected) => Assert.Equal(expected, Of(code, value));

    // What the format is for another number does not matter.
    [Theory]
    [InlineData("[<1]h:mm;0.00", 1234.5, "1234.5", NumberKind.Number)]
    [InlineData("[<1]h:mm;0.00", 0.5, "12:00:00 PM", NumberKind.Date)]
    [InlineData("[<1]0%;0", 5, "5", NumberKind.Number)]
    [InlineData("[<1]0%;0", 0.5, "50%", NumberKind.Percentage)]
    [InlineData("0;0%", -0.5, "-50%", NumberKind.Percentage)]
    [InlineData("0;0%", 0.5, "0.5", NumberKind.Number)]
    [InlineData("@", 0.5, "0.5", NumberKind.Number)]
    public void OnlyTheSectionOfTheNumberCounts(string code, double value, string expected, NumberKind kind)
    {
        Assert.Equal(expected, Of(code, value));
        Assert.Equal(kind, NumberFormat.Parse(code).KindOf(value));
    }

    // Read from the status bar of Excel: Docs/sheets-excel-check.md, "The formula bar and the figures".
    [Theory]
    [InlineData("yyyy-mm-dd", 45002.5, "2023-03-17")]
    [InlineData("yyyy-mm-dd", 180010, "2392-11-05")]
    [InlineData("0%", 0.3125, "31%")]
    [InlineData("0%", 1.25, "125%")]
    [InlineData("#,##0.00 \"EUR\"", 3086.25, "3.086,25 EUR")]
    [InlineData("#,##0.00 \"EUR\"", 12345, "12.345,00 EUR")]
    [InlineData("General", 3086419.7275, "3086419,728")]
    [InlineData("General", 12345678.91, "12345678,91")]
    [InlineData("0.0", 2500.0 / 3, "833,3")]
    [InlineData("0.0", 10000.0 / 3, "3333,3")]
    [InlineData("[h]:mm", 0.75, "18:00:00")]
    [InlineData("[h]:mm", 3, "72:00:00")]
    [InlineData("yyyy-mm-dd", 22501.40625, "1961-08-08")]
    [InlineData("0%", 180011.25, "18001125%")]
    [InlineData("0.00;(0.00)", -61.5, "(61,50)")]
    [InlineData("0.00;(0.00)", -123, "(123,00)")]
    [InlineData("0.00;[Red]-0.00", -61.5, "-61,50")]
    [InlineData("0.00;[Red]-0.00", -123, "-123,00")]
    [InlineData("hh:mm", 0.375, "9:00:00")]
    [InlineData("hh:mm", 1.5, "36:00:00")]
    [InlineData("[h]", 2, "48:00:00")]
    [InlineData("[h]", 4, "96:00:00")]
    [InlineData("mm:ss", 0.015, "0:21:36")]
    [InlineData("mm:ss", 0.03, "0:43:12")]
    [InlineData("@", 1.875, "1,875")]
    [InlineData("@", 3.75, "3,75")]
    [InlineData("0.0,", 17900.5, "17,9")]
    [InlineData("0.0,", 35801, "35,8")]
    [InlineData("0.00E+00", 6173, "6,17E+03")]
    [InlineData("0.00E+00", 12346, "1,23E+04")]
    [InlineData("General", 1111111110, "1111111110")]
    [InlineData("General", 1.5E+15, "1,5E+15")]
    [InlineData("General", 0.5000061725, "0,500006173")]
    [InlineData("General", 1.000012345, "1,000012345")]
    [InlineData("0.000", 1.5, "1,500")]
    public void AFigureReadsAsInTheStatusBarOfExcel(string code, double value, string expected) => Assert.Equal(expected, FigureOf(code, value));

    // Excel leaves the sign to the colour, which a figure does not have.
    [Theory]
    [InlineData("0.00;[Red]0.00", -61.5, "-61,50")]
    [InlineData("0.00;[Red]0.00", -123, "-123,00")]
    [InlineData("0.00;[Red]0.00", 123, "123,00")]
    [InlineData("#,##0;[Red]#,##0", -1234, "-1.234")]
    [InlineData("0;0", -61.5, "-62")]
    [InlineData("0;0", -123, "-123")]
    [InlineData("0;0.00", -100, "-100,00")]
    [InlineData("0;0%", -5, "-500%")]
    [InlineData("0_);[Red]0", -5, "-5")]
    [InlineData("0 \\€;[Red]0 \\€", -5, "-5 €")]
    [InlineData("[>0.2]0.00;0", -0.3, "-0,30")]
    [InlineData("0;[Red]0;\\-", -5, "-5")]
    [InlineData("0;\\-0", -5, "-5")]
    [InlineData("0 \"up\";0 \"down\"", -5, "5 down")]
    [InlineData("0;(0)", -5, "(5)")]
    [InlineData("0.00", -0.001, "0,00")]
    [InlineData("0.00;[Red]0.00", -0.001, "0,00")]
    [InlineData("0%;[Red]0%", -0.05, "-5%")]
    [InlineData("€ #,##0;[Red]#,##0", -123, "-123")]
    [InlineData("#,##0 \"net\" \\€;[Red]#,##0 \\€", -123, "-123 €")]
    [InlineData("0;0 \"EUR\"", -5, "5 EUR")]
    [InlineData("0 \"credit\";0 \"direct\"", -5, "5 direct")]
    [InlineData("€ 0;[Red]€ -0", -5, "€ -5")]
    [InlineData("0;[Red]0-", -5, "5-")]
    [InlineData("[<0]0;[>10]0", -5, "-5")]
    [InlineData("0.00\\ €;[Red]0.00\\ €;\"-\"", -0.001, "0,00 €")]
    [InlineData("0 \"m2\";[Red]0 \"m2\";\"-\"", -0.001, "0 m2")]
    [InlineData("0;[Red]0;\"5\"", -5, "-5")]
    public void ANegativeFigureNeverReadsAsAPositiveOne(string code, double value, string expected) => Assert.Equal(expected, FigureOf(code, value));

    // Excel was asked about a negative date, ";;;" and "0;;", which have no figure there, and about a word alone, which is the figure there. The other rows are our own.
    [Theory]
    [InlineData("yyyy-mm-dd", -5, "-5")]
    [InlineData("yyyy-mm-dd", 3000000, "3000000")]
    [InlineData("[h]:mm", -1.5, "-1,5")]
    [InlineData("hh:mm", -1.5, "-1,5")]
    [InlineData(";;;", 1234.5, "1234,5")]
    [InlineData("0;;", -3, "-3")]
    [InlineData("\"none\"", 7, "7")]
    [InlineData("0;\"-\"", -7, "-7")]
    public void AFigureThatTheFormatDoesNotShowIsWrittenAsGeneral(string code, double value, string expected) => Assert.Equal(expected, FigureOf(code, value));

    // Excel has the room of the format in front of it.
    [Theory]
    [InlineData("# ?/?", 0.375, "3/8")]
    [InlineData("# ?/?", 0.75, "3/4")]
    [InlineData("_-* #,##0.00\\ \"€\"_-", 1234.5, "1.234,50 €")]
    public void AFigureHasNoSpaceAroundIt(string code, double value, string expected) => Assert.Equal(expected, FigureOf(code, value));

    private static string FigureOf(string code, double value) => NumberFormat.Parse(code).FigureText(value, new FormatContext(false, CultureInfo.GetCultureInfo("de-DE")));

    // Read from the formula bar of Excel.
    [Theory]
    [InlineData("yyyy-mm-dd", 0, "01.01.1904")]
    [InlineData("yyyy-mm-dd", 0.5, "01.01.1904  12:00:00")]
    [InlineData("hh:mm", 0.5, "12:00:00")]
    [InlineData("hh:mm", 1.5, "02.01.1904  12:00:00")]
    public void AWorkbookThatCountsFrom1904HasItsOwnFirstDay(string code, double value, string expected) => Assert.Equal(expected, Of(code, value, "de-DE", date1904: true));

    [Fact]
    public void TheCultureGivesTheDecimalMarkAndTheWorkbookTheFirstDay()
    {
        Assert.Equal("-1234,5", Of("#,##0.00", -1234.5, "de-DE"));
        Assert.Equal("12,5%", Of("0%", 0.125, "de-DE"));
        Assert.Equal("12/25/2026", Of("d", 46381 - 1462, date1904: true));
        Assert.Equal("####", Of("General", double.NaN));
    }
}
