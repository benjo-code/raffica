using System.Globalization;
using System.Text;
using Raffica.Sheets.Engine.Formats;
using Raffica.Sheets.Model;
using Xunit;

namespace Raffica.Sheets.Tests.Formats;

public sealed class NumberFormatTests
{
    private const uint Red = 0xFFFF0000;

    private static readonly CultureInfo s_english = CultureInfo.GetCultureInfo("en-US");
    private static readonly CultureInfo s_german = CultureInfo.GetCultureInfo("de-DE");

    private static FormattedValue Show(string code, double value, CultureInfo? culture = null, int width = 11) =>
        NumberFormat.Parse(code).Format(CellValue.Num(value), new FormatContext(false, culture ?? s_english, width));

    [Theory]
    [InlineData("General", 1234.5, "1234.5")]
    [InlineData("General", 123456789012.0, "1.23457E+11")]
    [InlineData("General", 0.1, "0.1")]
    [InlineData("#,##0.00", -1234.5, "-1,234.50")]
    [InlineData("0%", 0.125, "13%")]
    [InlineData("#,##0;[Red](#,##0)", -5, "(5)")]
    [InlineData("# ??/??", 0.3, "  3/10")]
    [InlineData("0.00E+00", 12345, "1.23E+04")]
    public void FormatsAsExcel(string code, double value, string expected)
    {
        var format = NumberFormat.Parse(code);

        Assert.True(format.IsSupported);
        Assert.False(format.IsDate);
        Assert.Equal(expected, Show(code, value).Text);
    }

    [Theory]
    [InlineData("#,##0.00", 1234.5, "1.234,50")]
    [InlineData("General", 1234.5, "1234,5")]
    [InlineData("0.0E+0", 1234.5, "1,2E+3")]
    [InlineData("General", -1.234567e-7, "-1,23457E-07")]
    public void TheSeparatorsAreThoseOfTheCulture(string code, double value, string expected) =>
        Assert.Equal(expected, Show(code, value, s_german).Text);

    [Theory]
    [InlineData("0;0;0;0;0")]
    [InlineData("\"open")]
    [InlineData("[Red")]
    [InlineData("0\\")]
    [InlineData("0_")]
    [InlineData("0*")]
    [InlineData("0@")]
    [InlineData("@;0")]
    [InlineData("0;0;0;0")]
    [InlineData("0;0;[>5]0")]
    [InlineData("0E")]
    [InlineData("0E+")]
    [InlineData("0/")]
    [InlineData("/0")]
    [InlineData("0.0 ?/?")]
    [InlineData("0:0")]
    [InlineData("General0")]
    [InlineData("[]0")]
    [InlineData("[Grey]0")]
    [InlineData("[Color 0]0")]
    [InlineData("[Color 57]0")]
    [InlineData("[Red][Blue]0")]
    [InlineData("[>=1][<5]0;0.0")]
    [InlineData("[$-D000000]0")]
    [InlineData("[DBNum1]0")]
    [InlineData("5,0")]
    [InlineData("0.5,")]
    [InlineData("0E+5")]
    [InlineData("0 5/8")]
    [InlineData("[>5]0;5,0")]
    [InlineData("General 5")]
    [InlineData("General\\ m2")]
    [InlineData("5 General")]
    public void AnUnsupportedOrBrokenCodeShowsTheGeneralForm(string code)
    {
        Assert.False(NumberFormat.Parse(code).IsSupported);
        Assert.Equal(new FormattedValue("-1234.5", null, -1, '\0', false), Show(code, -1234.5));
    }

    [Fact]
    public void ACodeLongerThanExcelTakesShowsTheGeneralForm()
    {
        Assert.False(NumberFormat.Parse(new string('0', 8000)).IsSupported);
        Assert.False(NumberFormat.Parse(new string('0', 256)).IsSupported);
        Assert.True(NumberFormat.Parse(new string('0', 255)).IsSupported);
        Assert.Equal("5", Show(new string('0', 8000), 5).Text);
    }

    [Fact]
    public void NoCodeAndNoNumberThrows()
    {
        // Every code of up to four characters over the characters that mean something, and a few numbers at the edges.
        const string Alphabet = "0#?.,%/E+-;@*_\\\"[]$G:y1 ";
        double[] values = [0, -0.0, 0.5, -12345.678, double.MaxValue, -double.Epsilon];
        var context = new FormatContext(false, s_english, 3);
        var code = new char[4];
        for (var n = 0; n < Alphabet.Length * Alphabet.Length * Alphabet.Length * Alphabet.Length; n++)
        {
            for (int i = 0, rest = n; i < code.Length; i++, rest /= Alphabet.Length)
            {
                code[i] = Alphabet[rest % Alphabet.Length];
            }

            var format = NumberFormat.Parse(new string(code));
            foreach (var value in values)
            {
                Assert.NotNull(format.Format(CellValue.Num(value), context).Text);
            }
        }
    }

    [Fact]
    public void NoLongMixedCodeThrows()
    {
        string[] parts =
        [
            "0", "#", "?", "#,##0", ".", ",", "%", "/", "# ??/??", "/8", "E+00", "General", "@", ";", ";", "[>=5]", "[<-0.5]", "[=1E300]", "[>", "[Red]",
            "[Color 56]", "[Color 999]", "[$€-407]", "[$-F800]", "[DBNum1]", "\"text\"", "\"", "\\x", "\\", "_)", "_", "*-", "*", "y", "h:mm", "AM/PM", "[h]", "5",
            "\uD83D\uDE00", "\uD83D", "\0", "\t", "]", "$", " ",
        ];
        double[] values = [0, 0.5, -0.3, -12345.678, 999999999999999.9, double.MaxValue, -double.Epsilon];
        var random = new Random(4242);
        var context = new FormatContext(false, s_english);
        var code = new StringBuilder();
        var supported = 0;
        for (var n = 0; n < 20_000; n++)
        {
            // Up to all parts and lengths around the 255 characters Excel takes; every second code of the harmless parts, or few would be supported.
            var count = n % 2 == 0 ? parts.Length : 4;
            var length = random.Next(200, 260);
            code.Clear();
            while (code.Length < length)
            {
                code.Append(parts[random.Next(count)]);
            }

            var format = NumberFormat.Parse(code.ToString());
            supported += format.IsSupported ? 1 : 0;
            foreach (var value in values)
            {
                var shown = format.Format(CellValue.Num(value), context);
                Assert.True(shown.FillAt >= -1 && shown.FillAt <= shown.Text.Length);
                Assert.True(format.IsSupported || shown == NumberFormat.General.Format(CellValue.Num(value), context));
            }
        }

        Assert.True(supported > 1000);
    }

    // What Excel shows. A sign that is missing here would be a wrong value.
    [Theory]
    [InlineData("[<=-5]0;@", -9, "-9")]
    [InlineData("[<0]General", -9, "-9")]
    [InlineData("[<0]0;0;@", -9, "9")]
    [InlineData("[=-5]_)?;0;\\x#0 0x", -10, "-10")] // the third section is as long as the first: Excel overlooks it
    [InlineData("[=-5]_)?;0;\\x#0 0", -10, "10")]
    [InlineData("[=-5]_)?;0;\\x#0 0", 10, "x1 0")]
    [InlineData("[>0.2]0.00;0", -0.3, "0.30")] // Excel does show it without a sign
    [InlineData("[>0.2]0.00;0", -0.6, "-1")]
    [InlineData("0 ??/60", 99999999999999.98, "100000000000000 59/60")]
    [InlineData("?/?", 2147483646.6, "4294967293/2")]
    [InlineData("?/100", 12.165, "1217/100")]
    public void ANumberKeepsTheValueExcelShows(string code, double value, string expected) =>
        Assert.Equal(expected, Show(code, value).Text);

    // Just below the half between two numerators Excel goes up for some numbers and down for others, by no rule that was found.
    [Theory]
    [InlineData("0 ?/1000", 4.7665, "4.7665")] // Excel: 4 767/1000
    [InlineData("0 ?/1000", 27.6495, "27.6495")] // Excel: 27 649/1000
    [InlineData("0 ?/1000", -7.8995, "-7.8995")]
    [InlineData("0 ?/1000;(0 ?/1000)", -7.8995, "-7.8995")]
    [InlineData("0 ?/1000", 4.7664, "4 766/1000")]
    [InlineData("0 ?/1000", 4.76649999, "4 766/1000")]
    [InlineData("0 ?/8", 1.0625, "1 1/8")] // the half itself goes up
    [InlineData("?/1000", 4.7665, "4767/1000")]
    public void AFractionThatExcelMayShowOtherwiseShowsTheGeneralForm(string code, double value, string expected)
    {
        Assert.Equal(expected, Show(code, value).Text);
        Assert.Equal(new FormattedValue(expected, Red, -1, '\0', false), Show("[Red]" + code.Replace(";", ";[Red]", StringComparison.Ordinal), value));
    }

    [Theory]
    [InlineData("[Red][$-409]", 3, "")]
    [InlineData("[Red][$-409]", -9, "-")]
    [InlineData("[>5][$-409]", 1234567.5, "")]
    [InlineData("[>5][$-409]", 3, "3")]
    [InlineData("General\" m2\"", 5, "5 m2")]
    public void ACodeOfFewPartsShowsWhatExcelShows(string code, double value, string expected)
    {
        Assert.True(NumberFormat.Parse(code).IsSupported);
        Assert.Equal(expected, Show(code, value).Text);
    }

    [Fact]
    public void AConditionBehindAnEmptySectionShowsNoNumber()
    {
        Assert.True(Show(";[<=0.5]0", -3).IsOverflow);
        Assert.Equal(string.Empty, Show(";[<=0.5]0", 3).Text);
        Assert.Equal("-3", Show("\"\";[<=0.5]0", -3).Text);
    }

    // The widths and the answers are those of Excel in a column of so many characters of a monospaced font.
    [Theory]
    [InlineData(3.14159265, 4, "3.14")]
    [InlineData(3.14159265, 1, "3")]
    [InlineData(1234.5, 5, "1235")]
    [InlineData(-1234.5, 5, "-1235")]
    [InlineData(1234567.891, 5, "1E+06")]
    [InlineData(1234567.891, 9, "1234567.9")]
    [InlineData(123456789012.0, 7, "1.2E+11")]
    [InlineData(-12345678901.0, 6, "-1E+10")]
    [InlineData(0.123456789, 3, "0.1")]
    [InlineData(-0.123456789, 3, "-0")]
    [InlineData(0.000123456, 4, "0")]
    [InlineData(0.000123456, 5, "1E-04")]
    [InlineData(0.000123456, 6, "0.0001")]
    [InlineData(0.00001, 6, "1E-05")]
    [InlineData(0.00001, 7, "0.00001")]
    [InlineData(0.96, 2, "1")]
    [InlineData(99.96, 4, "100")]
    [InlineData(99.96, 5, "99.96")]
    public void GeneralShrinksToTheWidthGiven(double value, int width, string expected)
    {
        var shown = Show("General", value, width: width);

        Assert.False(shown.IsOverflow);
        Assert.Equal(expected, shown.Text);
    }

    [Theory]
    [InlineData(123456, 4)]
    [InlineData(-1234.5, 4)]
    [InlineData(99.96, 2 - 1)]
    [InlineData(0, 0)]
    public void ANumberWiderThanTheWidthGivenOverflows(double value, int width)
    {
        var shown = Show("General", value, width: width);

        Assert.True(shown.IsOverflow);
        Assert.Equal("####", shown.Text);
    }

    [Theory]
    [InlineData("[Red]0", 5, Red)]
    [InlineData("[red]0", 5, Red)]
    [InlineData("#,##0;[Red](#,##0)", -5, Red)]
    [InlineData("#,##0;[Red](#,##0)", 5, null)]
    [InlineData("0[Red]", 5, Red)]
    [InlineData("[Red]General", 5, Red)]
    [InlineData("[Color 10]0", 5, 0xFF008000)]
    [InlineData("[Color56]0", 5, 0xFF333333)]
    [InlineData("[Color 1]0", 5, 0xFF000000)]
    [InlineData("[Green]0", 5, 0xFF00FF00)]
    [InlineData("[Black]0", 5, 0xFF000000)]
    [InlineData("[Blue]0", 5, 0xFF0000FF)]
    [InlineData("[Cyan]0", 5, 0xFF00FFFF)]
    [InlineData("[Magenta]0", 5, 0xFFFF00FF)]
    [InlineData("[White]0", 5, 0xFFFFFFFF)]
    [InlineData("[Yellow]0", 5, 0xFFFFFF00)]
    [InlineData("[Red]@", 5, null)]
    [InlineData("[>5][Red]0", 1, null)]
    public void ASectionGivesItsColour(string code, double value, uint? expected) =>
        Assert.Equal(expected, Show(code, value).Color);

    [Fact]
    public void TheFillIsAPlaceInTheText()
    {
        Assert.Equal(new FormattedValue("$5", null, 1, ' ', false), Show("\\$* 0", 5));
        Assert.Equal(new FormattedValue("-$5", null, 2, ' ', false), Show("\\$* 0", -5));

        // Excel fills at the last one only.
        Assert.Equal(new FormattedValue("5a", null, 2, 'x', false), Show("0*-\"a\"*x", 5));
        Assert.Equal(-1, Show("0", 5).FillAt);
    }

    [Fact]
    public void AValueNoSectionTakesOverflows()
    {
        Assert.True(Show("[>100]0.0;[<5]0.00", 50).IsOverflow);
        Assert.False(Show("[>100]0.0;[<5]0.00", 3).IsOverflow);
    }

    [Fact]
    public void OtherValuesDoNotAskTheNumberSections()
    {
        var format = NumberFormat.Parse("[Red]0.00");
        var context = new FormatContext(false, s_german);

        Assert.Equal("TRUE", format.Format(CellValue.Bool(true), context).Text);
        Assert.Equal("FALSE", format.Format(CellValue.Bool(false), context).Text);
        Assert.Equal("text", format.Format(CellValue.Str("text"), context).Text);
        Assert.Equal(new FormattedValue(string.Empty, null, -1, '\0', false), format.Format(default, context));
        Assert.True(format.Format(new CellValue(CellKind.Number, double.NaN, null, CellError.None), context).IsOverflow);
    }

    [Theory]
    [InlineData(CellError.Null, "#NULL!")]
    [InlineData(CellError.Div0, "#DIV/0!")]
    [InlineData(CellError.Value, "#VALUE!")]
    [InlineData(CellError.Ref, "#REF!")]
    [InlineData(CellError.Name, "#NAME?")]
    [InlineData(CellError.Num, "#NUM!")]
    [InlineData(CellError.NA, "#N/A")]
    [InlineData(CellError.Spill, "#SPILL!")]
    [InlineData(CellError.Calc, "#CALC!")]
    public void AnErrorShowsItsExcelText(CellError error, string expected) =>
        Assert.Equal(expected, NumberFormat.General.Format(CellValue.Err(error), new FormatContext(false, s_english)).Text);

    [Theory]
    [InlineData("yyyy-mm-dd")]
    [InlineData("[h]:mm")]
    [InlineData("h:mm AM/PM")]
    public void ADateCodeIsKnownAsOne(string code) => Assert.True(NumberFormat.Parse(code).IsDate);

    [Fact]
    public void FormattingAllocatesTheTextOnly()
    {
        var format = NumberFormat.Parse("_(* #,##0.00_);_(* \\(#,##0.00\\);_(* \"-\"??_);_(@_)");
        var context = new FormatContext(false, s_english);
        var value = CellValue.Num(-1234567.891);
        var text = format.Format(value, context).Text;

        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 1000; i++)
        {
            format.Format(value, context);
        }

        // A string is 22 bytes and two for each character, rounded up to eight.
        Assert.Equal(1000 * ((22 + (2 * text.Length) + 7) / 8 * 8), GC.GetAllocatedBytesForCurrentThread() - before);
    }

    [Fact]
    public void TheBuiltInCodesAreThoseOfTheStandard()
    {
        string?[] expected =
        [
            "General", "0", "0.00", "#,##0", "#,##0.00", null, null, null, null, "0%", "0.00%", "0.00E+00", "# ?/?", "# ??/??",
            null, "d-mmm-yy", "d-mmm", "mmm-yy", "h:mm AM/PM", "h:mm:ss AM/PM", "h:mm", "h:mm:ss", null,
        ];
        for (var id = 0; id < expected.Length; id++)
        {
            if (expected[id] is { } code)
            {
                Assert.Equal(code, BuiltInFormats.CodeOf(id, s_german));
            }
        }

        Assert.Equal("#,##0 ;(#,##0)", BuiltInFormats.CodeOf(37, s_english));
        Assert.Equal("#,##0 ;[Red](#,##0)", BuiltInFormats.CodeOf(38, s_english));
        Assert.Equal("#,##0.00;(#,##0.00)", BuiltInFormats.CodeOf(39, s_english));
        Assert.Equal("#,##0.00;[Red](#,##0.00)", BuiltInFormats.CodeOf(40, s_english));
        Assert.Equal("mm:ss", BuiltInFormats.CodeOf(45, s_english));
        Assert.Equal("[h]:mm:ss", BuiltInFormats.CodeOf(46, s_english));
        Assert.Equal("mmss.0", BuiltInFormats.CodeOf(47, s_english));
        Assert.Equal("##0.0E+0", BuiltInFormats.CodeOf(48, s_english));
        Assert.Equal("@", BuiltInFormats.CodeOf(49, s_english));
        Assert.Null(BuiltInFormats.CodeOf(-1, s_english));
        Assert.Null(BuiltInFormats.CodeOf(23, s_english));
        Assert.Null(BuiltInFormats.CodeOf(50, s_english));
        Assert.Null(BuiltInFormats.CodeOf(164, s_english));
    }

    [Fact]
    public void TheBuiltInCodesOfARegionFollowTheCulture()
    {
        var french = CultureInfo.GetCultureInfo("fr-FR");

        Assert.Equal("m/d/yyyy", BuiltInFormats.CodeOf(14, s_english));
        Assert.Equal("dd.mm.yyyy", BuiltInFormats.CodeOf(14, s_german));
        Assert.Equal("dd.mm.yyyy h:mm", BuiltInFormats.CodeOf(22, s_german));
        foreach (var id in new[] { 5, 6, 7, 8, 41, 42, 43, 44 })
        {
            Assert.Null(BuiltInFormats.CodeOf(id, french));
            Assert.True(NumberFormat.Parse(BuiltInFormats.CodeOf(id, s_english)!).IsSupported);
            Assert.True(NumberFormat.Parse(BuiltInFormats.CodeOf(id, s_german)!).IsSupported);
        }

        Assert.Equal("($1,235)", Show(BuiltInFormats.CodeOf(5, s_english)!, -1234.5).Text);
        Assert.Equal("-1.234,50 €", Show(BuiltInFormats.CodeOf(8, s_german)!, -1234.5, s_german).Text);
        Assert.Equal(Red, Show(BuiltInFormats.CodeOf(8, s_german)!, -1234.5, s_german).Color);
        Assert.Equal(new FormattedValue(" $1,234.50 ", null, 2, ' ', false), Show(BuiltInFormats.CodeOf(44, s_english)!, 1234.5));
        Assert.Equal(new FormattedValue("-1.235 ", null, 1, ' ', false), Show(BuiltInFormats.CodeOf(41, s_german)!, -1234.5, s_german));
    }
}
