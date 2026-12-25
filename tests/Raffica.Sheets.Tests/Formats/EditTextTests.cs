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
        Assert.Equal(expected.EndsWith('%'), NumberFormat.Parse(code).IsPercent);
    }

    // 25 December 2026 is 46381.
    [Theory]
    [InlineData("mmm-yy", 46381, "12/25/2026", "25.12.2026")]
    [InlineData("yyyy", 46381.5625, "12/25/2026 1:30:00 PM", "25.12.2026 13:30:00")]
    [InlineData("h:mm", 0.75, "6:00:00 PM", "18:00:00")]
    [InlineData("[h]:mm", 1.5, "1/1/1900 12:00:00 PM", "01.01.1900 12:00:00")]
    [InlineData("d", 0, "12:00:00 AM", "00:00:00")]
    [InlineData("d", 46380.999999, "12/25/2026", "25.12.2026")]
    [InlineData("d", -1.5, "-1.5", "-1,5")]
    [InlineData("d", 3000000, "3000000", "3000000")]
    public void ADateIsADateWithItsTimeWhenItHasOne(string code, double value, string english, string german)
    {
        Assert.Equal(english, Of(code, value));
        Assert.Equal(german, Of(code, value, "de-DE"));
    }

    [Fact]
    public void TheCultureGivesTheDecimalMarkAndTheWorkbookTheFirstDay()
    {
        Assert.Equal("-1234,5", Of("#,##0.00", -1234.5, "de-DE"));
        Assert.Equal("12,5%", Of("0%", 0.125, "de-DE"));
        Assert.Equal("12/25/2026", Of("d", 46381 - 1462, date1904: true));
        Assert.Equal("####", Of("General", double.NaN));
    }
}
