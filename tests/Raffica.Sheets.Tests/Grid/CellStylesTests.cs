using System.Globalization;
using Raffica.Sheets.Grid;
using Raffica.Sheets.Model;
using Raffica.Sheets.Tests.Support;
using Raffica.Sheets.Xlsx;
using Xunit;

namespace Raffica.Sheets.Tests.Grid;

public sealed class CellStylesTests
{
    private const uint Black = 0xFF000000;

    private static readonly CultureInfo s_english = CultureInfo.GetCultureInfo("en-US");

    // accent1 is the fifth colour in the order of the theme index.
    private static readonly WorkbookTheme s_theme = new(
        [0xFFFFFFFF, 0xFF000000, 0xFFE7E6E6, 0xFF44546A, 0xFF4472C4, 0xFFED7D31, 0xFFA5A5A5, 0xFFFFC000, 0xFF5B9BD5, 0xFF70AD47, 0xFF0563C1, 0xFF954F72],
        "Calibri Light",
        "Minor One");

    /// <summary>A workbook whose cell format 1 uses the given entries; format 0 is plain.</summary>
    private static StyleTable Table(
        string font = "<font/>",
        string fill = "<fill/>",
        string border = "<border/>",
        string xf = "<xf/>",
        int numberFormat = 0,
        string dxf = "<dxf/>",
        string extra = "")
    {
        var xml = $"<styleSheet xmlns=\"{XlsxBuilder.Main}\">"
            + "<numFmts count=\"1\"><numFmt numFmtId=\"164\" formatCode=\"0.000\"/></numFmts>"
            + $"<fonts><font><sz val=\"11\"/><name val=\"Calibri\"/></font>{font}</fonts>"
            + $"<fills><fill/>{fill}</fills><borders><border/>{border}</borders>"
            + $"<cellXfs><xf/>{xf.Replace("<xf", $"<xf numFmtId=\"{numberFormat}\" fontId=\"1\" fillId=\"1\" borderId=\"1\"", StringComparison.Ordinal)}</cellXfs>"
            + $"<dxfs>{dxf}</dxfs>{extra}</styleSheet>";
        using var file = XlsxFile.Open(new XlsxBuilder().Sheet().Styles(xml).Build());
        return file.Workbook.Styles;
    }

    private static CellStyles Styles(StyleTable table, WorkbookTheme? theme = null) => new(table, theme ?? s_theme, s_english);

    private static CellLook Look(
        string font = "<font/>",
        string fill = "<fill/>",
        string border = "<border/>",
        string xf = "<xf/>",
        int numberFormat = 0,
        string extra = "") => Styles(Table(font, fill, border, xf, numberFormat, extra: extra)).Look(1);

    private static void AssertNear(uint expected, uint actual)
    {
        for (var shift = 0; shift < 32; shift += 8)
        {
            Assert.InRange((int)((actual >> shift) & 0xFF) - (int)((expected >> shift) & 0xFF), -1, 1);
        }
    }

    [Fact]
    public void AFontWithAThemeColourAndTintResolves()
    {
        var font = Look("<font><b/><i val=\"1\"/><u/><strike val=\"0\"/><sz val=\"14\"/><color theme=\"4\" tint=\"-0.25\"/><name val=\"Arial\"/></font>").Font;

        AssertNear(0xFF2F5597, font.Color);
        Assert.Equal(("Arial", 14d, true, true, true, false), (font.Family, font.SizePt, font.Bold, font.Italic, font.Underline, font.Strike));
    }

    [Fact]
    public void APositiveTintLightens()
    {
        AssertNear(0xFFDAE3F3, Look("<font><color theme=\"4\" tint=\"0.7999816888943144\"/></font>").Font.Color);
    }

    [Fact]
    public void ASchemeFontTakesTheNameOfTheTheme()
    {
        Assert.Equal("Minor One", Look("<font><name val=\"Calibri\"/><scheme val=\"minor\"/></font>").Font.Family);
        Assert.Equal("Calibri Light", Look("<font><name val=\"Calibri\"/><scheme val=\"major\"/></font>").Font.Family);
    }

    [Fact]
    public void AnIndexedColourUsesTheFilesPalette()
    {
        const string Palette = "<colors><indexedColors><rgbColor rgb=\"00000000\"/><rgbColor rgb=\"00123456\"/></indexedColors></colors>";

        Assert.Equal(0xFF123456, Look("<font><color indexed=\"1\"/></font>", extra: Palette).Font.Color);

        // Behind the end of the file's palette and without one the default palette holds.
        Assert.Equal(0xFFFF0000, Look("<font><color indexed=\"10\"/></font>", extra: Palette).Font.Color);
        Assert.Equal(0xFF333333, Look("<font><color indexed=\"63\"/></font>").Font.Color);
        Assert.Equal(Black, Look("<font><color indexed=\"64\"/></font>").Font.Color);
        Assert.Equal(Black, Look("<font><color indexed=\"999\"/></font>").Font.Color);
    }

    [Theory]
    [InlineData("<color rgb=\"FF102030\"/>", 0xFF102030)]
    [InlineData("<color rgb=\"00102030\"/>", 0xFF102030)]
    [InlineData("<color rgb=\"102030\"/>", 0xFF102030)]
    [InlineData("<color auto=\"1\"/>", Black)]
    [InlineData("<color rgb=\"nonsense\"/>", Black)]
    [InlineData("<color theme=\"99\"/>", Black)]
    [InlineData("<color theme=\"4\" tint=\"NaN\"/>", 0xFF4472C4)]
    public void AFontColourIsOpaqueOrBlack(string colour, uint expected)
    {
        AssertNear(expected, Look($"<font>{colour}</font>").Font.Color);
    }

    [Fact]
    public void WithoutAThemeAThemeColourIsAutomatic()
    {
        var table = Table("<font><color theme=\"4\"/></font>", "<fill><patternFill patternType=\"solid\"><fgColor theme=\"4\"/></patternFill></fill>");

        var look = new CellStyles(table, null, s_english).Look(1);

        Assert.Equal(Black, look.Font.Color);
        Assert.Null(look.Fill);
    }

    [Fact]
    public void ASolidFillUsesTheForegroundColour()
    {
        Assert.Equal(0xFFFF0000, Look(fill: "<fill><patternFill patternType=\"solid\"><fgColor rgb=\"FFFF0000\"/><bgColor indexed=\"64\"/></patternFill></fill>").Fill);
        Assert.Null(Look(fill: "<fill><patternFill patternType=\"solid\"><fgColor auto=\"1\"/></patternFill></fill>").Fill);
        Assert.Null(Look(fill: "<fill><patternFill patternType=\"none\"><fgColor rgb=\"FFFF0000\"/></patternFill></fill>").Fill);
    }

    [Fact]
    public void APatternBlendsTheTwoColoursByItsDensity()
    {
        AssertNear(0xFFBFBFBF, Look(fill: "<fill><patternFill patternType=\"lightGray\"/></fill>").Fill!.Value);
        AssertNear(0xFF800080, Look(fill: "<fill><patternFill patternType=\"mediumGray\"><fgColor rgb=\"FFFF0000\"/><bgColor rgb=\"FF0000FF\"/></patternFill></fill>").Fill!.Value);
        Assert.Null(Look(fill: "<fill><patternFill patternType=\"noSuchPattern\"><fgColor rgb=\"FFFF0000\"/></patternFill></fill>").Fill);
    }

    [Fact]
    public void AGradientUsesItsFirstStop()
    {
        Assert.Equal(0xFF00FF00, Look(fill: "<fill><gradientFill><stop position=\"0\"><color rgb=\"FF00FF00\"/></stop><stop position=\"1\"><color rgb=\"FFFF0000\"/></stop></gradientFill></fill>").Fill);
    }

    [Fact]
    public void BordersAndAlignmentAreRead()
    {
        var look = Look(
            border: "<border><left style=\"thin\"/><right style=\"mediumDashDotDot\"><color rgb=\"FFFF0000\"/></right><top style=\"none\"/><bottom style=\"slantDashDot\"><color theme=\"4\"/></bottom></border>",
            xf: "<xf><alignment horizontal=\"centerContinuous\" vertical=\"top\" wrapText=\"1\" indent=\"2\" shrinkToFit=\"true\"/></xf>");

        Assert.Equal(
            new CellBorders(new(BorderStyle.Thin, Black), default, new(BorderStyle.MediumDashDotDot, 0xFFFF0000), new(BorderStyle.SlantDashDot, 0xFF4472C4)),
            look.Borders);
        Assert.Equal((HAlign.CenterAcross, VAlign.Top, true, 2, true), (look.Horizontal, look.Vertical, look.Wrap, look.Indent, look.Shrink));
    }

    [Fact]
    public void ACustomNumberFormatIdIsParsed()
    {
        var value = CellValue.Num(1.5);
        var context = new Raffica.Sheets.Engine.Formats.FormatContext(false, s_english);

        Assert.Equal("1.500", Look(numberFormat: 164).Format.Format(value, context).Text);
        Assert.Equal("150%", Look(numberFormat: 9).Format.Format(value, context).Text);
        Assert.Equal("1.5", Look(numberFormat: 999).Format.Format(value, context).Text);
        Assert.True(Look(numberFormat: 14).Format.IsDate);
    }

    [Fact]
    public void WithoutAStylesPartTheDefaultIsCalibri()
    {
        using var file = XlsxFile.Open(new XlsxBuilder().Sheet().Build());
        var styles = new CellStyles(file.Workbook.Styles, file.Workbook.Theme, s_english);

        var look = styles.Default;

        Assert.Equal(new FontSpec("Calibri", 11, false, false, false, false, Black), look.Font);
        Assert.Null(look.Fill);
        Assert.Equal(default, look.Borders);
        Assert.Equal((HAlign.General, VAlign.Bottom, false, 0, false), (look.Horizontal, look.Vertical, look.Wrap, look.Indent, look.Shrink));
        Assert.Same(Raffica.Sheets.Engine.Formats.NumberFormat.General, look.Format);
        Assert.Same(s_english, styles.Culture);
    }

    [Fact]
    public void ALookIsReadOnceAndAnIndexOutOfRangeGivesTheDefault()
    {
        var styles = Styles(Table("<font><b/></font>"));

        Assert.Same(styles.Look(1), styles.Look(1));
        Assert.Same(styles.Default, styles.Look(0));
        Assert.Same(styles.Default, styles.Look(-1));
        Assert.Same(styles.Default, styles.Look(2));

        var looks = new CellLook[64];
        var fresh = Styles(Table("<font><b/></font>"));
        Parallel.For(0, looks.Length, i => looks[i] = fresh.Look(1));
        Assert.All(looks, look => Assert.Same(looks[0], look));
    }

    [Theory]
    [InlineData("<font><b/>")]
    [InlineData("<!DOCTYPE font [<!ENTITY a \"b\">]><font><b/></font>")]
    [InlineData("")]
    public void BrokenStyleXmlGivesTheDefault(string broken)
    {
        using var file = XlsxFile.Open(new XlsxBuilder().Sheet().Build());
        var table = file.Workbook.Styles;
        table.AddCellFormat(new CellFormat(0, table.AddFont(broken), table.AddFill(broken), table.AddBorder(broken), 0, broken));
        table.AddDifferential(broken);
        var styles = Styles(table);

        Assert.Equal(styles.Default, styles.Look(0));
        Assert.Equal(styles.Default, styles.WithDifferential(styles.Default, 0));
    }

    [Fact]
    public void AGradientOfADifferentialUsesItsFirstStop()
    {
        var styles = Styles(Table(dxf: "<dxf><fill><gradientFill><stop position=\"0\"><color rgb=\"FF00FF00\"/></stop></gradientFill></fill></dxf>"));

        Assert.Equal(0xFF00FF00, styles.WithDifferential(styles.Default, 0).Fill);
    }

    [Fact]
    public void ADifferentialOverridesOnlyWhatItSays()
    {
        var styles = Styles(Table(
            "<font><b/><sz val=\"14\"/><name val=\"Arial\"/></font>",
            border: "<border><left style=\"thin\"/></border>",
            xf: "<xf><alignment horizontal=\"right\" wrapText=\"1\"/></xf>",
            numberFormat: 164,
            dxf: "<dxf><fill><patternFill><bgColor rgb=\"FFFFC7CE\"/></patternFill></fill></dxf>"
                + "<dxf><font><b val=\"0\"/><i/><color rgb=\"FF9C0006\"/></font><numFmt numFmtId=\"165\" formatCode=\"0%\"/><border><left/><bottom style=\"thick\"/></border></dxf>"
                + "<dxf><fill><patternFill patternType=\"solid\"><fgColor rgb=\"FF000001\"/><bgColor rgb=\"FF000002\"/></patternFill></fill></dxf>"
                + "<dxf><fill><patternFill patternType=\"none\"/></fill></dxf>"));
        var look = styles.Look(1);

        var filled = styles.WithDifferential(look, 0);
        var changed = styles.WithDifferential(filled, 1);

        Assert.Equal(look with { Fill = 0xFFFFC7CE }, filled);
        Assert.Equal(look.Font with { Bold = false, Italic = true, Color = 0xFF9C0006 }, changed.Font);
        Assert.Equal(filled.Fill, changed.Fill);
        Assert.Equal(look.Borders with { Bottom = new(BorderStyle.Thick, Black) }, changed.Borders);
        Assert.Equal("150%", changed.Format.Format(CellValue.Num(1.5), new(false, s_english)).Text);
        Assert.Equal((look.Horizontal, look.Wrap), (changed.Horizontal, changed.Wrap));

        // The fill of a differential is its background colour.
        Assert.Equal(0xFF000002, styles.WithDifferential(look, 2).Fill);
        Assert.Null(styles.WithDifferential(filled, 3).Fill);
        Assert.Same(look, styles.WithDifferential(look, -1));
        Assert.Same(look, styles.WithDifferential(look, 4));
    }

    [Fact]
    public void ADifferentialThatSaysNothingUsableKeepsWhatTheCellHas()
    {
        const string Fill = "<fill><patternFill patternType=\"solid\"><fgColor rgb=\"FFABCDEF\"/></patternFill></fill>";
        var table = Table(
            "<font><color rgb=\"FF112233\"/></font>",
            Fill,
            dxf: "<dxf><fill/></dxf>"
                + "<dxf><font><color theme=\"4\"/></font><fill><patternFill><bgColor theme=\"4\"/></patternFill></fill></dxf>"
                + "<dxf><font><color indexed=\"999\"/></font></dxf>"
                + "<dxf><font><color auto=\"1\"/></font><fill><patternFill><bgColor auto=\"1\"/></patternFill></fill></dxf>"
                + "<dxf><fill><patternFill patternType=\"gray125\"><fgColor theme=\"4\"/></patternFill></fill></dxf>"
                + "<dxf><fill><patternFill patternType=\"none\"/></fill></dxf>");
        var styles = new CellStyles(table, null, s_english);
        var look = styles.Look(1);

        for (var id = 0; id < 3; id++)
        {
            var changed = styles.WithDifferential(look, id);
            Assert.Equal((0xFF112233, 0xFFABCDEF), (changed.Font.Color, changed.Fill));
        }

        Assert.Equal(0xFFABCDEF, styles.WithDifferential(look, 4).Fill);
        Assert.Null(styles.WithDifferential(look, 5).Fill);

        // An automatic colour is said.
        var automatic = styles.WithDifferential(look, 3);
        Assert.Equal((Black, null), (automatic.Font.Color, automatic.Fill));
    }

    [Fact]
    public void AStyleThatIsAddedIsKnownOnceItIsTaken()
    {
        var workbook = new Workbook();
        workbook.Styles.AddFont("<font/>");
        workbook.Styles.AddCellFormat(new CellFormat(0, 0, 0, 0, 0, "<xf/>"));
        var bold = workbook.Styles.AddFont("<font><b/></font>");
        var styles = new CellStyles(workbook.Styles, s_theme, s_english);
        var plain = styles.Look(0);
        var added = workbook.Styles.AddCellFormat(new CellFormat(0, bold, 0, 0, 0, "<xf/>"));

        Assert.False(styles.Look(added).Font.Bold);
        styles.Take();

        Assert.True(styles.Look(added).Font.Bold);
        Assert.Same(plain, styles.Look(0));
    }

    [Fact]
    public void TheSameChangeOfALookIsOneInstance()
    {
        var styles = Styles(Table(dxf: "<dxf><font><b/></font></dxf><dxf><font><i/></font></dxf>"));
        var look = styles.Look(1);

        Assert.Same(styles.WithDifferential(look, 0), styles.WithDifferential(look, 0));
        Assert.Same(styles.WithDifferential(styles.WithDifferential(look, 0), 1), styles.WithDifferential(styles.WithDifferential(look, 0), 1));
        Assert.NotSame(styles.WithDifferential(look, 0), styles.WithDifferential(look, 1));
    }
}
