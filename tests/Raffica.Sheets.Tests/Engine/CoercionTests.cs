using System.Globalization;
using Raffica.Sheets.Engine.Values;
using Raffica.Sheets.Model;
using Xunit;

namespace Raffica.Sheets.Tests.Engine;

/// <summary>
/// The texts follow what Excel answered on a German system (Docs/sheets-excel-check.md, "The engine (5.3a)"); the en-US forms are inferred from those
/// answers. Not asked of Excel: the 1904 system, TRUE and FALSE in English, and how errors and empty values are passed on.
/// </summary>
public sealed class CoercionTests
{
    private static readonly CultureInfo s_english = CultureInfo.GetCultureInfo("en-US");
    private static readonly CultureInfo s_german = CultureInfo.GetCultureInfo("de-DE");

    /// <summary>Excel reads the number of a percentage at once and has 0.011 for 1.1%, where 1.1 / 100 is the next number above it (probed).</summary>
    [Theory]
    [InlineData("1.1%", 0.011)]
    [InlineData("-0.57%", -0.0057)]
    [InlineData("1234.56%", 12.3456)]
    [InlineData("%4.35", 0.0435)]
    [InlineData("11e-1%", 0.011)]
    [InlineData("0e999999999999%", 0)]
    [InlineData("0%", 0)]
    public void APercentageIsTheNearestNumber(string text, double number)
    {
        Assert.True(Coercion.TryNumber(text, CultureInfo.GetCultureInfo("en-US"), date1904: false, out var read));
        Assert.Equal(number, read);
    }

    [Theory]
    [InlineData("1", 1)]
    [InlineData(" 1 ", 1)]
    [InlineData("1.5", 1.5)]
    [InlineData("1,234", 1234)]
    [InlineData("1e2", 100)]
    [InlineData("5%", 0.05)]
    [InlineData("2026-01-02", 46024)]
    [InlineData("12:30", 0.520833333333333)]
    [InlineData("1,2345", 12345)]
    [InlineData("1234,567", 1234567)]
    [InlineData("-1,234", -1234)]
    [InlineData("1,000.", 1000)]
    [InlineData(".5", 0.5)]
    [InlineData("5.", 5)]
    [InlineData("+1", 1)]
    [InlineData("- 1", -1)]
    [InlineData("(1)", -1)]
    [InlineData("( 1 )", -1)]
    [InlineData("(1%)", -0.01)]
    [InlineData("-5%", -0.05)]
    [InlineData("5 %", 0.05)]
    [InlineData("%5", 0.05)]
    [InlineData("1e2%", 1)]
    [InlineData("1,234e2", 123400)]
    [InlineData("00012", 12)]
    [InlineData("$1", 1)]
    [InlineData("-$1", -1)]
    [InlineData("$-1", -1)]
    [InlineData("($1)", -1)]
    [InlineData("123456789012345678", 123456789012345000d)]
    [InlineData("0.1234567890123456789", 0.123456789012345)]
    [InlineData("0 1/2", 0.5)]
    [InlineData("1 1/2", 1.5)]
    [InlineData("-1 1/2", -1.5)]
    [InlineData("1 3/2", 2.5)]
    [InlineData("12:30:45", 0.521354166666667)]
    [InlineData("12:30:45.5", 0.521359953703704)]
    [InlineData("12:30.5", 0.00868634259259259)]
    [InlineData("1:2:3", 0.0430902777777778)]
    [InlineData("12 : 30", 0.520833333333333)]
    [InlineData("12:", 0.5)]
    [InlineData("12 :", 0.5)]
    [InlineData("12:30:", 0.520833333333333)]
    [InlineData("12:30 :", 0.520833333333333)]
    [InlineData("1:2:", 0.0430555555555556)]
    [InlineData("1:2:3:", 0.0430902777777778)]
    [InlineData("25:2:", 1.04305555555556)]
    [InlineData("12:99:", 0.56875)]
    [InlineData("2026-01-02 1:2:", 46024.0430555556)]
    [InlineData("12:30.", 0.520833333333333)]
    [InlineData("12:30:45.", 0.521354166666667)]
    [InlineData("2026-01-02 12:30.", 46024.5208333333)]
    [InlineData("12:30.5 PM", 0.508686342592593)]
    [InlineData("12:30.5 AM", 0.00868634259259259)]
    [InlineData("1 0/2", 1)]
    [InlineData("1 00001/2", 1.5)]
    [InlineData("1 1/00002", 1.5)]
    [InlineData("1 1/32767", 1.00003051850948)]
    [InlineData("1 32767/2", 16384.5)]
    [InlineData("0000001 1/2", 1.5)]
    [InlineData("32768 1/2", 32768.5)]
    [InlineData("1,234 1/2", 1234.5)]
    [InlineData("2147483648 1/2", 2147483648.5)]
    [InlineData("1234567890123456789 1/2", 1234567890123450000d)]
    [InlineData("25:00", 1.04166666666667)]
    [InlineData("12:99", 0.56875)]
    [InlineData("1:60:00", 0.0833333333333333)]
    [InlineData("1000:00", 41.6666666666667)]
    [InlineData("12:30 PM", 0.520833333333333)]
    [InlineData("0:30 PM", 0.520833333333333)]
    [InlineData("12:30 a", 0.0208333333333333)]
    [InlineData("12:00 AM", 0)]
    [InlineData("1 PM", 0.541666666666667)]
    [InlineData("2026-1-2", 46024)]
    [InlineData("2026/01/02", 46024)]
    [InlineData("1/2/2026", 46024)]
    [InlineData("1/2/26", 46024)]
    [InlineData("1/2/30", 10960)]
    [InlineData("2026-01-02 12:30", 46024.5208333333)]
    [InlineData("12:30  2026-01-02", 46024.5208333333)]
    [InlineData("1900-01-01", 1)]
    [InlineData("1900-02-29", 60)]
    [InlineData("1900-03-01", 61)]
    [InlineData("9999-12-31", 2958465)]
    public void ATextBecomesTheNumberExcelReads(string text, double expected)
    {
        Assert.True(Coercion.TryNumber(text, s_english, false, out var number));
        Assert.Equal(expected, number, Math.Max(Math.Abs(expected), 1) * 1e-13);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("TRUE")]
    [InlineData("abc")]
    [InlineData("1,23")]
    [InlineData("12,34")]
    [InlineData("1,,234")]
    [InlineData("1,234,56")]
    [InlineData("1,234,")]
    [InlineData(",5")]
    [InlineData("1 e2")]
    [InlineData("\t1")]
    [InlineData("1\t")]
    [InlineData("0x1A")]
    [InlineData("Infinity")]
    [InlineData("NaN")]
    [InlineData("1e308")]
    [InlineData("1e309")]
    [InlineData("1e-400")]
    [InlineData("1.5.")]
    [InlineData("-")]
    [InlineData("..")]
    [InlineData("+-1")]
    [InlineData("--1")]
    [InlineData("1-")]
    [InlineData("5%%")]
    [InlineData("(-1)")]
    [InlineData("-(1)")]
    [InlineData("(1")]
    [InlineData("1 2/0")]
    [InlineData("1 1/32768")]
    [InlineData("1 1/100000")]
    [InlineData("1 32768/2")]
    [InlineData("1 100000/7")]
    [InlineData("1 000001/2")]
    [InlineData("1 1/000002")]
    [InlineData("0 1/032767")]
    [InlineData("1  1/2")]
    [InlineData("1 1 /2")]
    [InlineData("1 1/ 2")]
    [InlineData("1e2 1/2")]
    [InlineData("1.5 1/2")]
    [InlineData("12:.")]
    [InlineData("12:.5")]
    [InlineData("1:.")]
    [InlineData("5:.")]
    [InlineData("12:30:.")]
    [InlineData("12.:30")]
    [InlineData("12:30..5")]
    [InlineData("12:30. PM")]
    [InlineData("12:.5 PM")]
    [InlineData("12::")]
    [InlineData("12::30")]
    [InlineData("1::")]
    [InlineData(":30")]
    [InlineData("12: PM")]
    [InlineData("1:2: PM")]
    [InlineData("12:30: PM")]
    [InlineData("1:2:3: PM")]
    [InlineData("1:2:3::")]
    [InlineData("1:2:3:4")]
    [InlineData("1:2.:")]
    [InlineData("12:30:45.:")]
    [InlineData("99:99")]
    [InlineData("10000:00")]
    [InlineData("-12:30")]
    [InlineData("12:30PM")]
    [InlineData("13:00 PM")]
    [InlineData("24:30 PM")]
    [InlineData("2026-13-01")]
    [InlineData("2026-02-29")]
    [InlineData("1899-12-31")]
    [InlineData("1/2/202")]
    [InlineData("2026-01-02T12:30")]
    [InlineData("1.2.2026")]
    public void ATextThatIsNoNumber(string text) => Assert.False(Coercion.TryNumber(text, s_english, false, out _));

    [Theory]
    [InlineData("1/2/2026", 46054)]
    [InlineData("2.1.2026", 46024)]
    [InlineData("2-1/2026", 46024)]
    [InlineData("2026.01.02", 46024)]
    [InlineData("1,5", 1.5)]
    [InlineData("1.234,5", 1234.5)]
    [InlineData("1.234", 1234)]
    [InlineData("1.2345", 12345)]
    [InlineData("12:30:45,5", 0.521359953703704)]
    [InlineData("12:30,", 0.520833333333333)]
    [InlineData("12:30:45,", 0.521354166666667)]
    [InlineData("12:30,5 PM", 0.508686342592593)]
    [InlineData("1.234 1/2", 1234.5)]
    [InlineData("1 \u20AC", 1)]
    [InlineData("-\u20AC1", -1)]
    [InlineData("\u20AC 1", 1)]
    public void AGermanTextBecomesTheNumberExcelReads(string text, double expected)
    {
        Assert.True(Coercion.TryNumber(text, s_german, false, out var number));
        Assert.Equal(expected, number, Math.Max(Math.Abs(expected), 1) * 1e-13);
    }

    [Theory]
    [InlineData("12:,")]
    [InlineData("12:,5")]
    [InlineData("12:30, PM")]
    [InlineData("1,5 1/2")]
    public void AGermanTextThatIsNoNumber(string text) => Assert.False(Coercion.TryNumber(text, s_german, false, out _));

    [Fact]
    public void TheDollarIsNoNumberInGerman() => Assert.False(Coercion.TryNumber("$1", s_german, false, out _));

    [Fact]
    public void The1904SystemCountsFrom1904()
    {
        Assert.True(Coercion.TryNumber("2026-01-02", s_english, true, out var number));
        Assert.Equal(46024 - 1462, number);
        Assert.False(Coercion.TryNumber("1903-12-31", s_english, true, out _));
    }

    [Fact]
    public void NumbersCompareWith15Digits()
    {
        Assert.Equal(0, Compare(CellValue.Num(0.1 + 0.2), CellValue.Num(0.3)));
        Assert.True(Compare(CellValue.Num(1), CellValue.Num(2)) < 0);
    }

    [Theory]
    [InlineData("a", "B")]
    [InlineData("\u00E4", "b")]
    [InlineData("\u00E4", "z")]
    [InlineData("ab", "a-b")]
    [InlineData("_", "0")]
    [InlineData("a b", "ab")]
    [InlineData("10", "9")]
    public void TextsCompareAsExcel(string lower, string higher)
    {
        Assert.True(Compare(CellValue.Str(lower), CellValue.Str(higher)) < 0);
        Assert.True(Compare(CellValue.Str(higher), CellValue.Str(lower)) > 0);
    }

    [Fact]
    public void TextsThatAreEqualToExcel()
    {
        Assert.Equal(0, Compare(CellValue.Str("\u00DF"), CellValue.Str("SS")));
        Assert.NotEqual(0, Compare(CellValue.Str("\u00E9"), CellValue.Str("e")));
    }

    [Fact]
    public void NumbersComeBeforeTextsAndTextsBeforeLogicals()
    {
        Assert.True(Compare(CellValue.Num(1e300), CellValue.Str("")) < 0);
        Assert.True(Compare(CellValue.Bool(true), CellValue.Str("z")) > 0);
        Assert.True(Compare(CellValue.Str("a"), CellValue.Num(1)) > 0);
        Assert.True(Compare(CellValue.Bool(false), CellValue.Bool(true)) < 0);
    }

    [Fact]
    public void AnEmptyValueTakesTheKindOfTheOtherSide()
    {
        Assert.Equal(0, Compare(default, CellValue.Num(0)));
        Assert.Equal(0, Compare(CellValue.Str(""), default));
        Assert.Equal(0, Compare(default, CellValue.Bool(false)));
        Assert.Equal(0, Compare(default, default));
        Assert.True(Compare(default, CellValue.Num(-1)) > 0);
        Assert.True(Compare(default, CellValue.Str("a")) < 0);
    }

    [Fact]
    public void AnErrorHasNoOrder() => Assert.Throws<ArgumentException>(() => Compare(CellValue.Err(CellError.NA), CellValue.Num(1)));

    [Theory]
    [InlineData(1.0 / 3, "0.333333333333333")]
    [InlineData(1e20, "1E+20")]
    [InlineData(0.00001, "0.00001")]
    public void ANumberBecomesTheTextExcelMakes(double number, string expected) => Assert.Equal(expected, TextOf(CellValue.Num(number)));

    [Fact]
    public void ALongNumberKeeps15DigitsAsExcelReadsIt()
    {
        Assert.True(Coercion.TryNumber("123456789012345678", s_english, false, out var number));
        Assert.Equal("123456789012345000", TextOf(CellValue.Num(number)));
    }

    [Fact]
    public void ToNumberTakesEveryKind()
    {
        Assert.Equal((CellError.None, 0d), Number(default));
        Assert.Equal((CellError.None, 2.5), Number(CellValue.Num(2.5)));
        Assert.Equal((CellError.None, 1d), Number(CellValue.Bool(true)));
        Assert.Equal((CellError.None, 5d), Number(CellValue.Str("5")));
        Assert.Equal((CellError.Value, 0d), Number(CellValue.Str("TRUE")));
        Assert.Equal((CellError.Value, 0d), Number(CellValue.Str("")));
        Assert.Equal((CellError.Div0, 0d), Number(CellValue.Err(CellError.Div0)));
    }

    [Fact]
    public void ToBoolTakesEveryKind()
    {
        Assert.Equal((CellError.None, false), Bool(default));
        Assert.Equal((CellError.None, true), Bool(CellValue.Num(-2)));
        Assert.Equal((CellError.None, false), Bool(CellValue.Num(0)));
        Assert.Equal((CellError.None, true), Bool(CellValue.Bool(true)));
        Assert.Equal((CellError.None, true), Bool(CellValue.Str("true")));
        Assert.Equal((CellError.None, false), Bool(CellValue.Str("False")));
        Assert.Equal((CellError.Value, false), Bool(CellValue.Str("1")));
        Assert.Equal((CellError.Value, false), Bool(CellValue.Str("")));
        Assert.Equal((CellError.Value, false), Bool(CellValue.Str(" true")));
        Assert.Equal((CellError.NA, false), Bool(CellValue.Err(CellError.NA)));
    }

    [Fact]
    public void ToTextTakesEveryKind()
    {
        Assert.Equal("", TextOf(default));
        Assert.Equal("TRUE", TextOf(CellValue.Bool(true)));
        Assert.Equal("x", TextOf(CellValue.Str("x")));
        Assert.Equal(CellError.Ref, Coercion.ToText(CellValue.Err(CellError.Ref), s_english, out var text));
        Assert.Equal("", text);
        Assert.Equal(CellError.None, Coercion.ToText(CellValue.Num(1.5), s_german, out text));
        Assert.Equal("1,5", text);
    }

    private static int Compare(CellValue a, CellValue b) => Coercion.Compare(a, b, s_english);

    private static string TextOf(CellValue value)
    {
        Assert.Equal(CellError.None, Coercion.ToText(value, s_english, out var text));
        return text;
    }

    private static (CellError, double) Number(CellValue value) => (Coercion.ToNumber(value, s_english, false, out var number), number);

    private static (CellError, bool) Bool(CellValue value) => (Coercion.ToBool(value, out var result), result);
}
