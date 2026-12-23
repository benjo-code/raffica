using Raffica.Sheets.Model;
using Xunit;

namespace Raffica.Sheets.Tests.Model;

public sealed class StyleTableTests
{
    [Fact]
    public void AnEqualNumberFormatCodeGivesTheSameId()
    {
        var styles = new StyleTable();
        var id = styles.AddNumberFormat("0.0");
        var revision = styles.Revision;

        Assert.Equal(164, id);
        Assert.Equal(id, styles.AddNumberFormat("0.0"));
        Assert.Equal(revision, styles.Revision);
        Assert.Equal(165, styles.AddNumberFormat("0.0 \"A\""));
        Assert.Equal(166, styles.AddNumberFormat("0.0 \"a\""));
    }

    [Fact]
    public void ANewNumberFormatTakesAnIdTheFileDoesNotUse()
    {
        var styles = new StyleTable();
        styles.FillNumberFormat(164, "0.0");
        styles.FillNumberFormat(int.MaxValue, "0.00");
        styles.FillNumberFormat(165, "0.000");
        styles.FillNumberFormat(165, "second code of one id");
        styles.MarkClean();

        Assert.Equal(int.MaxValue, styles.AddNumberFormat("0.00"));
        Assert.False(styles.IsDirty);
        Assert.Equal(166, styles.AddNumberFormat("second code of one id"));
        Assert.True(styles.IsDirty);
        Assert.Equal("0.000", styles.NumberFormats[165]);
        Assert.Equal("second code of one id", styles.NumberFormats[166]);
    }

    [Fact]
    public void StyleIndicesNeverMove()
    {
        var styles = new StyleTable();
        styles.FillCellFormat(Format(0));
        styles.FillFont("f0");
        styles.FillFill("i0");
        styles.FillBorder("b0");
        styles.FillDifferential("d0");
        Assert.False(styles.IsDirty);

        for (var i = 1; i <= 50; i++)
        {
            // An equal entry gets an index of its own too.
            Assert.Equal(i, styles.AddCellFormat(Format(i / 2)));
            Assert.Equal(i, styles.AddFont("f" + (i / 2)));
            Assert.Equal(i, styles.AddFill("i" + (i / 2)));
            Assert.Equal(i, styles.AddBorder("b" + (i / 2)));
            Assert.Equal(i, styles.AddDifferential("d" + (i / 2)));
        }

        for (var i = 0; i <= 50; i++)
        {
            Assert.Equal(Format(i / 2), styles.CellFormats[i]);
            Assert.Equal("f" + (i / 2), styles.Fonts[i].Xml);
            Assert.Equal("i" + (i / 2), styles.Fills[i].Xml);
            Assert.Equal("b" + (i / 2), styles.Borders[i].Xml);
            Assert.Equal("d" + (i / 2), styles.Differentials[i].Xml);
        }
    }

    [Fact]
    public void EveryAddedEntryMakesTheStylesDirty()
    {
        var styles = new StyleTable();
        Action[] changes =
        [
            () => styles.AddNumberFormat("0"),
            () => styles.AddCellFormat(Format(0)),
            () => styles.AddFont("x"),
            () => styles.AddFill("x"),
            () => styles.AddBorder("x"),
            () => styles.AddDifferential("x"),
            () => styles.Unknown.Elements.Add(new UnknownElement("colors", "<colors/>")),
        ];
        Assert.All(changes, change =>
        {
            Assert.False(styles.IsDirty);
            change();
            Assert.True(styles.IsDirty);
            styles.MarkClean();
        });
    }

    private static CellFormat Format(int font) => new(0, font, 0, 0, 0, "<xf/>");
}
