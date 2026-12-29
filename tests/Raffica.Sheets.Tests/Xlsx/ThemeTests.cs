using System.Globalization;
using System.Text;
using Raffica.Sheets.Model;
using Raffica.Sheets.Tests.Support;
using Raffica.Sheets.Xlsx;
using Xunit;

namespace Raffica.Sheets.Tests.Xlsx;

/// <summary>The theme part gives the colours a style names by number and the two fonts of the theme.</summary>
public sealed class ThemeTests
{
    private const string PartName = "xl/theme/theme1.xml";
    private const string ContentType = "application/vnd.openxmlformats-officedocument.theme+xml";

    // In the order of the file: the dark colour of a pair comes before the light one.
    private static readonly string[] s_slots = ["dk1", "lt1", "dk2", "lt2", "accent1", "accent2", "accent3", "accent4", "accent5", "accent6", "hlink", "folHlink"];

    private static string Theme(Func<string, string?>? colour = null, string fonts = "<a:fontScheme name=\"F\"><a:majorFont><a:latin typeface=\"Major One\"/></a:majorFont><a:minorFont><a:latin typeface=\"Minor One\"/></a:minorFont></a:fontScheme>")
    {
        var colours = new StringBuilder();
        for (var i = 0; i < s_slots.Length; i++)
        {
            var inner = colour?.Invoke(s_slots[i]) ?? $"<a:srgbClr val=\"{i + 1:X6}\"/>";
            colours.Append(CultureInfo.InvariantCulture, $"<a:{s_slots[i]}>{inner}</a:{s_slots[i]}>");
        }

        return $"<a:theme xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\" name=\"T\"><a:themeElements><a:clrScheme name=\"C\">{colours}</a:clrScheme>{fonts}</a:themeElements>"
            + "<a:extraClrSchemeLst><a:extraClrScheme><a:clrScheme name=\"X\"><a:dk1><a:srgbClr val=\"ABCDEF\"/></a:dk1></a:clrScheme></a:extraClrScheme></a:extraClrSchemeLst></a:theme>";
    }

    private static XlsxBuilder With(string theme) =>
        new XlsxBuilder().Sheet().Part(PartName, theme, ContentType, "xl/workbook.xml", XlsxBuilder.Rel + "/theme");

    private static WorkbookTheme? Read(XlsxBuilder builder)
    {
        using var file = XlsxFile.Open(builder.Build());
        return file.Workbook.Theme;
    }

    [Fact]
    public void TheThemeColoursComeInIndexOrder()
    {
        var theme = Read(With(Theme(slot => slot == "dk1" ? "<a:sysClr val=\"windowText\" lastClr=\"0A0B0C\"/>" : slot == "lt1" ? "<a:sysClr val=\"window\" lastClr=\"FFFFFF\"/>" : null)));

        Assert.NotNull(theme);
        Assert.Equal(
            [0xFFFFFFFFu, 0xFF0A0B0Cu, 0xFF000004u, 0xFF000003u, 0xFF000005u, 0xFF000006u, 0xFF000007u, 0xFF000008u, 0xFF000009u, 0xFF00000Au, 0xFF00000Bu, 0xFF00000Cu],
            theme.Colors);
        Assert.Equal("Major One", theme.MajorFont);
        Assert.Equal("Minor One", theme.MinorFont);
    }

    [Fact]
    public void AThemeWithoutFontsKeepsItsColours()
    {
        var theme = Read(With(Theme(fonts: string.Empty)));

        Assert.NotNull(theme);
        Assert.Equal(12, theme.Colors.Count);
        Assert.Equal(string.Empty, theme.MajorFont);
        Assert.Equal(string.Empty, theme.MinorFont);
    }

    [Fact]
    public void AFileWithoutThemeHasNone() => Assert.Null(Read(new XlsxBuilder().Sheet()));

    public static TheoryData<string> BrokenThemes => [.. s_broken.Keys];

    private static readonly Dictionary<string, string> s_broken = new()
    {
        ["not XML"] = "no theme <",
        ["cut off"] = Theme()[..^20],
        ["another root"] = "<a/>",
        ["no colours"] = "<a:theme xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\"/>",
        ["a colour that is no number"] = Theme(slot => slot == "accent3" ? "<a:srgbClr val=\"red\"/>" : null),
        ["a colour of five digits"] = Theme(slot => slot == "accent3" ? "<a:srgbClr val=\"12345\"/>" : null),
        ["a colour of a kind that is not read"] = Theme(slot => slot == "accent3" ? "<a:prstClr val=\"red\"/>" : null),
        ["a colour that is changed"] = Theme(slot => slot == "accent3" ? "<a:srgbClr val=\"102030\"><a:lumMod val=\"50000\"/></a:srgbClr>" : null),
        ["a system colour without its last value"] = Theme(slot => slot == "dk1" ? "<a:sysClr val=\"windowText\"/>" : null),
        ["an empty slot"] = Theme(slot => slot == "hlink" ? string.Empty : null),
        ["too deep"] = Theme(fonts: string.Concat(Enumerable.Repeat("<a:x>", 300)) + string.Concat(Enumerable.Repeat("</a:x>", 300))),
    };

    [Theory]
    [MemberData(nameof(BrokenThemes))]
    public void ABrokenThemeIsNoReasonToRefuse(string broken)
    {
        using var file = XlsxFile.Open(With(s_broken[broken]).Build());
        file.ReadAll(TestContext.Current.CancellationToken);

        Assert.Null(file.Workbook.Theme);
        Assert.Single(file.Workbook.Sheets);
    }

    [Fact]
    public void AThemeRelationshipWithoutAPartIsNoReasonToRefuse() =>
        Assert.Null(Read(new XlsxBuilder().Sheet().Relationship("xl/workbook.xml", XlsxBuilder.Rel + "/theme", "theme/missing.xml")));

    [Fact]
    public async Task TheThemePartIsCopiedByASave()
    {
        var bytes = With(Theme()).Build();
        using var file = XlsxFile.Open(bytes);
        file.ReadAll(TestContext.Current.CancellationToken);

        // A new name makes the workbook part be written, so the guard compares the theme as well.
        file.Workbook.Names.Add(new DefinedName("Neu", null, "1", false, []));
        file.Workbook.Sheets[0].SetValue(new CellRef(0, 0), CellValue.Num(1));
        var saved = await SavedPackage.SaveAsync(file);

        Assert.Equal(new SavedPackage(bytes)[PartName], saved[PartName]);
        saved.AssertHolds(file.Workbook);
    }

    [Theory]
    [InlineData("accent1")]
    [InlineData("none")]
    [InlineData("font")]
    public void TheComparerSeesAnotherTheme(string other)
    {
        var builder = other switch
        {
            "accent1" => With(Theme(slot => slot == "accent1" ? "<a:srgbClr val=\"123456\"/>" : null)),
            "font" => With(Theme().Replace("Minor One", "Minor Two", StringComparison.Ordinal)),
            _ => new XlsxBuilder().Sheet(),
        };
        using var expected = XlsxFile.Open(With(Theme()).Build());
        using var same = XlsxFile.Open(With(Theme()).Build());
        using var actual = XlsxFile.Open(builder.Build());
        foreach (var file in new[] { expected, same, actual })
        {
            file.ReadAll(TestContext.Current.CancellationToken);
        }

        Assert.Empty(WorkbookComparer.Differences(expected.Workbook, same.Workbook));
        Assert.Equal(["workbook: theme"], WorkbookComparer.Differences(expected.Workbook, actual.Workbook));
    }
}
