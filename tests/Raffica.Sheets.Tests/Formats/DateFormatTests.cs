using System.Globalization;
using System.Text;
using Raffica.Sheets.Engine.Formats;
using Raffica.Sheets.Model;
using Xunit;

namespace Raffica.Sheets.Tests.Formats;

public sealed class DateFormatTests
{
    private const uint Red = 0xFFFF0000;

    /// <summary>15 March 2023, 18:56:15, a Wednesday.</summary>
    private const double SomeDay = 45000.7890625;

    private static readonly string[] s_quickCodes = ["[$-407]dddd, d. mmmm yyyy", "[h]:mm:ss", "h:mm AM/PM", "[$-F800]d", "mmm"];
    private static readonly CultureInfo s_english = CultureInfo.GetCultureInfo("en-US");

    private static FormattedValue Show(string code, double value, bool date1904 = false, CultureInfo? culture = null) =>
        NumberFormat.Parse(code).Format(CellValue.Num(value), new FormatContext(date1904, culture ?? s_english));

    private static FormattedValue Show(string code, string text) => Show(code, CellValue.Str(text));

    private static FormattedValue Show(string code, CellValue value) =>
        NumberFormat.Parse(code).Format(value, new FormatContext(false, s_english));

    [Theory]
    [InlineData("yyyy-mm-dd", 45000, "2023-03-15")]
    [InlineData("d-mmm-yy", 60, "29-Feb-00")]
    [InlineData("[h]:mm", 1.5, "36:00")]
    [InlineData("h:mm AM/PM", 0.75, "6:00 PM")]
    public void FormatsDates(string code, double value, string expected)
    {
        var format = NumberFormat.Parse(code);

        Assert.True(format.IsSupported);
        Assert.True(format.IsDate);
        Assert.Equal(new FormattedValue(expected, null, -1, '\0', false), Show(code, value));
    }

    [Fact]
    public void Date1904ShiftsBy1462Days()
    {
        Assert.Equal("1904-01-01", Show("yyyy-mm-dd", 0, date1904: true).Text);
        Assert.Equal(Show("yyyy-mm-dd ddd", 1462).Text, Show("yyyy-mm-dd ddd", 0, date1904: true).Text);
    }

    [Fact]
    public void ANegativeDateCannotBeShown()
    {
        Assert.True(Show("yyyy-mm-dd", -1).IsOverflow);
        Assert.Equal("-36:00", Show("[h]:mm", -1.5, date1904: true).Text);
        Assert.Equal("-36", Show("[h]", -1.5).Text); // the time passed alone may be negative
    }

    [Fact]
    public void The1904SystemShowsANegativeDateMirroredWithASign() =>
        Assert.Equal("-1904-01-02", Show("yyyy-mm-dd", -1, date1904: true).Text);

    [Theory]
    [InlineData(2958465.99, false, false)]
    [InlineData(2958466, false, true)]
    [InlineData(2958465.999999, false, true)] // rounded to midnight
    [InlineData(2957003.99, true, false)]
    [InlineData(2957004, true, true)]
    [InlineData(1e300, false, true)]
    public void ADateBehindTheLastDayCannotBeShown(double value, bool date1904, bool isOverflow) =>
        Assert.Equal(isOverflow, Show("yyyy-mm-dd", value, date1904).IsOverflow);

    [Fact]
    public void AnOverflowKeepsTheColourOfTheSection() =>
        Assert.Equal(new FormattedValue("####", Red, -1, '\0', true), Show("[Red]yyyy", -1));

    [Fact]
    public void EveryDayUpTo9999IsTheOneOfTheCalendar()
    {
        var format = NumberFormat.Parse("yyyy-mm-dd");
        var context = new FormatContext(false, s_english);
        for (var serial = 61; serial < 2958466; serial += 13)
        {
            var expected = new DateOnly(1899, 12, 30).AddDays(serial).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            Assert.Equal(expected, format.Format(CellValue.Num(serial), context).Text);
        }
    }

    [Theory]
    [InlineData("d/m/yyyy", "en-US", "15/3/2023")]
    [InlineData("d/m/yyyy", "de-DE", "15.3.2023")]
    [InlineData("ss.00", "de-DE", "15,00")]
    [InlineData("mmm", "de-DE", "Mrz")]
    [InlineData("mmm", "de-CH", "Mär")]
    [InlineData("[$-409]mmm", "de-DE", "Mar")]
    [InlineData("[$-407]mmmm", "en-US", "März")]
    [InlineData("0;0;0;[$-407]@", "en-US", "45001")]
    public void NamesAndSeparatorsAreThoseOfTheLanguage(string code, string culture, string expected)
    {
        var info = (CultureInfo)CultureInfo.GetCultureInfo(culture).Clone();
        info.DateTimeFormat.DateSeparator = culture == "en-US" ? "/" : ".";

        Assert.Equal(expected, Show(code, SomeDay, culture: info).Text);
    }

    [Fact]
    public void ACultureThatWasNotReadFromExcelHasTheNamesOfDotNet()
    {
        var greek = (CultureInfo)CultureInfo.GetCultureInfo("el-GR").Clone();
        greek.DateTimeFormat.MonthNames = [.. Enumerable.Range(1, 13).Select(i => $"month {i}")];

        Assert.Equal("month 3", Show("mmmm", SomeDay, culture: greek).Text);
    }

    /// <summary>These cultures count the years of another calendar in .NET; Excel shows the Gregorian date in every region.</summary>
    [Theory]
    [InlineData("fa-IR")]
    [InlineData("ar-SA")]
    [InlineData("ps-AF")]
    [InlineData("ckb-IR")]
    public void ACultureWithAnotherCalendarHasTheGregorianMonths(string name)
    {
        // The usual calendar is set by hand: it depends on the language data of the system.
        var culture = (CultureInfo)CultureInfo.GetCultureInfo(name).Clone();
        culture.DateTimeFormat.Calendar = culture.OptionalCalendars.First(calendar => calendar is not GregorianCalendar);
        var gregorian = (CultureInfo)culture.Clone();
        gregorian.DateTimeFormat.Calendar = culture.OptionalCalendars.OfType<GregorianCalendar>().First();
        var march = gregorian.DateTimeFormat.MonthNames[2];

        Assert.NotEqual(culture.DateTimeFormat.MonthNames[2], march);
        Assert.Equal($"15 {march} 2023", Show("d mmmm yyyy", 45000, culture: culture).Text);
        var system = Show("[$-F800]d", 45000, culture: culture).Text;
        Assert.Contains(march, system, StringComparison.Ordinal);
        Assert.Contains("2023", system, StringComparison.Ordinal);
        Assert.Equal(Show(BuiltInFormats.CodeOf(14, gregorian)!, 45000, culture: gregorian).Text, Show(BuiltInFormats.CodeOf(14, culture)!, 45000, culture: culture).Text);
    }

    [Theory]
    [InlineData("\U0001E900bc", "\U0001E900")] // two code units
    [InlineData("", "")]
    public void TheFirstLetterOfAMonthIsAWholeCharacter(string month, string expected)
    {
        var culture = (CultureInfo)CultureInfo.GetCultureInfo("el-GR").Clone();
        culture.DateTimeFormat.MonthNames = [.. Enumerable.Repeat(month, 13)];

        Assert.Equal(expected, Show("mmmmm", SomeDay, culture: culture).Text);
    }

    [Fact]
    public void TimePassedWithMoreDigitsThanAColumnTakesCannotBeShown()
    {
        Assert.Equal(new FormattedValue("####", null, -1, '\0', true), Show("[h]" + string.Concat(Enumerable.Repeat(" h", 126)), 1e300));
        Assert.True(Show("[h]", 1e300).IsOverflow);
        Assert.Equal(202, Show("[h]", 1e200).Text.Length);
    }

    [Fact]
    public void TheFormsOfTheSystemAreThoseOfTheCulture()
    {
        var culture = (CultureInfo)s_english.Clone();
        culture.DateTimeFormat.LongDatePattern = "dddd, MMMM d, yyyy";
        culture.DateTimeFormat.LongTimePattern = "h:mm:ss\u202Ftt";

        Assert.Equal("Wednesday, March 15, 2023", Show("[$-F800]yyyy", SomeDay, culture: culture).Text);
        Assert.Equal("6:56:15 PM", Show("[$-x-systime]h:mm", SomeDay, culture: culture).Text);
        Assert.True(NumberFormat.Parse("[$-F800]").IsDate);

        culture = (CultureInfo)s_english.Clone();
        culture.DateTimeFormat.LongDatePattern = "'unfinished";
        Assert.Equal("2023-03-15", Show("[$-F800]yyyy", SomeDay, culture: culture).Text);
    }

    [Theory]
    [InlineData("[m] h")]
    [InlineData("d [h]")]
    [InlineData("h[h]")]
    [InlineData("[h] d h")]
    [InlineData("[h][m]")]
    [InlineData("[h] AM/PM")]
    [InlineData("AM/PMA/P")]
    [InlineData("b yyyy")]
    [InlineData("e")]
    [InlineData("n")]
    [InlineData("ss.0000")]
    [InlineData("/d")]
    [InlineData(".d")]
    [InlineData("yyyy 0")]
    [InlineData("d5")]
    [InlineData("d%")]
    [InlineData("General d")]
    [InlineData("d@")]
    [InlineData("0;0;0;d")]
    [InlineData("[$-1060409]d")] // another calendar
    [InlineData("[$-2000409]d")] // other digits
    [InlineData("[$-419]mmm")] // a language whose names were not read from Excel
    [InlineData("[$-409][$-407]d")]
    [InlineData("[$-F400]d h [m]")]
    [InlineData("[>5]d;0;0")]
    [InlineData(":.")]
    public void AnUnsupportedCodeShowsTheGeneralForm(string code)
    {
        Assert.False(NumberFormat.Parse(code).IsSupported);
        Assert.Equal(new FormattedValue("1.5", null, -1, '\0', false), Show(code, 1.5));
        Assert.Equal(new FormattedValue("a", null, -1, '\0', false), Show(code, "a"));
    }

    [Fact]
    public void ALanguageWithoutKnownNamesShowsNumbers() => Assert.Equal("15.03.23", Show("[$-419]dd\".\"mm\".\"yy", SomeDay).Text);

    [Theory]
    [InlineData("0;yyyy", true)]
    [InlineData("[ss]", true)]
    [InlineData("A/P", true)]
    [InlineData("[$-F400]", true)]
    [InlineData("0\"d\"", false)]
    [InlineData("[$-409]0", false)]
    [InlineData("@", false)]
    [InlineData("General", false)]
    public void IsDateIsForCodesWithAPartOfADate(string code, bool isDate) => Assert.Equal(isDate, NumberFormat.Parse(code).IsDate);

    [Fact]
    public void TextUsesItsSection() => Assert.Equal("<a>", Show("0;0;0;\"<\"@\">\"", "a").Text);

    [Fact]
    public void LogicalValuesUseTheSectionOfTextsAndErrorsNone()
    {
        Assert.Equal("<TRUE>", Show("0;0;0;[Red]\"<\"@\">\"", CellValue.Bool(true)).Text);
        Assert.Equal(new FormattedValue("FALSE", null, -1, '\0', false), Show("yyyy", CellValue.Bool(false)));
        Assert.Equal(new FormattedValue("#N/A", null, -1, '\0', false), Show("[Red]0;0;0;[Red]\"<\"@", CellValue.Err(CellError.NA)));
        Assert.Equal(string.Empty, Show("0;0;0;\"<\"@", default(CellValue)).Text);
    }

    // The colours were read from a PDF that Excel exported: Range.Text has none.
    [Theory]
    [InlineData("0;0;0;[Red]@", true)]
    [InlineData("[Red]@", true)]
    [InlineData("[Red]", true)]
    [InlineData("[Red]General", true)]
    [InlineData("[Red]0", false)]
    [InlineData("[Red]General\"x\"", false)]
    [InlineData("[Red][$-409]", false)]
    [InlineData("[Red]yyyy", false)]
    public void ATextHasTheColourOfItsSectionOrOfAPlainFirstOne(string code, bool isRed) =>
        Assert.Equal(new FormattedValue("a", isRed ? Red : null, -1, '\0', false), Show(code, "a"));

    [Fact]
    public void ATextLongerThan255CharactersIsShownOnlyAlone()
    {
        var text = new string('a', 253);

        Assert.Equal($"<{text}>", Show("0;0;0;\"<\"@\">\"", text).Text);
        Assert.True(Show("0;0;0;\"<\"@\">\"", text + "a").IsOverflow);
        Assert.Equal(new string('a', 40_000), Show("0;0;0;[Red]@", new string('a', 40_000)).Text);
        Assert.Equal(new string('a', 40_000), Show("yyyy", new string('a', 40_000)).Text);
    }

    [Fact]
    public void ATextKeepsTheFillOfItsSection() => Assert.Equal(new FormattedValue("ab", null, 1, '-', false), Show("0;0;0;@*-\"b\"", "a"));

    [Fact]
    public void OnlyTheTextIsAllocated()
    {
        var formats = Array.ConvertAll(s_quickCodes, NumberFormat.Parse);
        var context = new FormatContext(false, s_english);
        long texts = 0;
        for (var round = 0; round < 2; round++)
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            texts = 0;
            foreach (var format in formats)
            {
                for (var i = 0; i < 100; i++)
                {
                    texts += 24 + (2 * format.Format(CellValue.Num(SomeDay + i), context).Text.Length) + 6;
                }
            }

            if (round == 1)
            {
                Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, texts);
            }
        }
    }

    [Fact]
    public void NoDateCodeAndNoNumberThrows()
    {
        string[] parts =
        [
            "y", "yyyy", "m", "mm", "mmmmm", "d", "dddd", "h", "ss", ".0", ".000", "AM/PM", "a/p", "[h]", "[mm]", "[s]", ":", "/", ".", ",", ";", ";", "@", "*-",
            "[$-409]", "[$-F800]", "[$-x-systime]", "[$-de]", "[$-419]", "[>=5]", "[Red]", "\"x\"", "_)", "0", "General", "\0", "\uD83D",
        ];
        CellValue[] values =
        [
            CellValue.Num(0), CellValue.Num(-0.3), CellValue.Num(SomeDay), CellValue.Num(2958465.9999999), CellValue.Num(double.MaxValue), CellValue.Num(-double.Epsilon),
            CellValue.Str("a"), CellValue.Bool(true),
        ];
        var random = new Random(4242);
        var code = new StringBuilder();
        var supported = 0;
        for (var n = 0; n < 100_000; n++)
        {
            code.Clear();
            for (var i = random.Next(1, 7); i > 0; i--)
            {
                code.Append(parts[random.Next(parts.Length)]);
            }

            var format = NumberFormat.Parse(code.ToString());
            supported += format.IsSupported ? 1 : 0;
            foreach (var value in values)
            {
                var shown = format.Format(value, new FormatContext(n % 2 == 0, s_english));
                Assert.True(shown.FillAt >= -1 && shown.FillAt <= shown.Text.Length);
            }
        }

        Assert.True(supported > 10_000);
    }
}
