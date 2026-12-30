using Raffica.Sheets.Editing;
using Raffica.Sheets.Model;
using Xunit;

namespace Raffica.SheetsApp.Tests.Editing;

// The caret is the bar in each text.
public sealed class ReferencePointerTests
{
    [Theory]
    [InlineData("=|")]
    [InlineData("= |")]
    [InlineData("=SUM(|")]
    [InlineData("=SUM(|)")]
    [InlineData("=SUM(A1,|)")]
    [InlineData("=A1+|")]
    [InlineData("=A1+ |")]
    [InlineData("=A1-|")]
    [InlineData("=A1*|")]
    [InlineData("=A1/|")]
    [InlineData("=A1^|")]
    [InlineData("=A1&|")]
    [InlineData("=A1<>|")]
    [InlineData("=A1:|")]
    [InlineData("=\"a(\"&|")]
    [InlineData("=|+A1")]
    [InlineData("=|\n+A1")]
    [InlineData("='It''s'!A1+|")]
    [InlineData("=Table[a]+|")]
    public void AReferenceIsWanted(string text) => Assert.True(IsWanted(text));

    [Theory]
    [InlineData("|")]
    [InlineData("|=")]
    [InlineData("12|")]
    [InlineData("a+|")]
    [InlineData("=A1|")]
    [InlineData("=A1 |")]
    [InlineData("=SUM(A1)|")]
    [InlineData("=5|")]
    [InlineData("=5%|")]
    [InlineData("=1E-|")]
    [InlineData("=\"a\"|")]
    [InlineData("=\"a,|")]
    [InlineData("=\"a,|\"")]
    [InlineData("='My+|")]
    [InlineData("=Table[a+|")]
    [InlineData("={1,|")]
    [InlineData("=|A1")]
    [InlineData("=|5")]
    [InlineData("=|(A1)")]
    [InlineData("=|\"a\"")]
    [InlineData("=|'S'!A1")]
    [InlineData("=|$A$1")]
    [InlineData("=TRUE|")]
    public void NoReferenceIsWanted(string text) => Assert.False(IsWanted(text));

    [Fact]
    public void AReferenceIsPutAtTheCaret()
    {
        var (text, caret) = Split("=SUM(|,2)");
        Assert.Equal("=SUM(B5:C7,2)", ReferencePointer.Put(text, ref caret, "B5:C7"));
        Assert.Equal("=SUM(B5:C7".Length, caret);
    }

    [Theory]
    [InlineData("=A1|", "=$A$1|", "=A$1|", "=$A1|")]
    [InlineData("=|A1", "=$A$1|", "=A$1|", "=$A1|")]
    [InlineData("=b|12*2", "=$b$12|*2", "=b$12|*2", "=$b12|*2")]
    [InlineData("=SUM(A1,X|FD9)", "=SUM(A1,$XFD$9|)", "=SUM(A1,XFD$9|)", "=SUM(A1,$XFD9|)")]
    [InlineData("='A1 b'!C3|", "='A1 b'!$C$3|", "='A1 b'!C$3|", "='A1 b'!$C3|")]
    [InlineData("=Q1!C3|", "=Q1!$C$3|", "=Q1!C$3|", "=Q1!$C3|")]
    [InlineData("=SUM(A1:B2|)", "=SUM(A1:$B$2|)", "=SUM(A1:B$2|)", "=SUM(A1:$B2|)")]
    public void F4CyclesTheReferenceAtTheCaret(string first, string second, string third, string fourth)
    {
        var (text, caret) = Split(first);
        foreach (var expected in new[] { second, third, fourth })
        {
            text = ReferencePointer.Cycle(text, ref caret);
            Assert.Equal(expected, text.Insert(caret, "|"));
        }

        Assert.Equal(Split(first).Text, ReferencePointer.Cycle(text, ref caret));
    }

    [Theory]
    [InlineData("=SUM(B:C|)", "=SUM($B:$C|)")]
    [InlineData("=SUM(3|:3)", "=SUM($3:$3|)")]
    public void WholeColumnsAndRowsAreEitherOrNeither(string first, string second)
    {
        var (text, caret) = Split(first);
        text = ReferencePointer.Cycle(text, ref caret);
        Assert.Equal(second, text.Insert(caret, "|"));
        Assert.Equal(Split(first).Text, ReferencePointer.Cycle(text, ref caret));
    }

    [Theory]
    [InlineData("A1|")]
    [InlineData("=LOG10|(5)")]
    [InlineData("=Q1|!A1")]
    [InlineData("=\"A1|\"")]
    [InlineData("='A1|'!B2")]
    [InlineData("=XFE1|")]
    [InlineData("=A1048577|")]
    [InlineData("=A0|")]
    [InlineData("=12|")]
    [InlineData("=A1 + |2")]
    [InlineData("=x.A1|")]
    [InlineData("=Table[A1|]")]
    [InlineData("|")]
    public void F4LeavesWhatIsNoReference(string marked)
    {
        var (text, caret) = Split(marked);
        Assert.Equal(marked, ReferencePointer.Cycle(text, ref caret).Insert(caret, "|"));
    }

    [Theory]
    [InlineData(4, 1, 4, 1, null, "B5")]
    [InlineData(4, 1, 6, 2, null, "B5:C7")]
    [InlineData(0, 1, CellRef.MaxRows - 1, 1, null, "B:B")]
    [InlineData(2, 0, 3, CellRef.MaxColumns - 1, null, "3:4")]
    [InlineData(0, 0, CellRef.MaxRows - 1, CellRef.MaxColumns - 1, null, "1:1048576")]
    [InlineData(0, 0, 0, 0, "Data", "Data!A1")]
    [InlineData(0, 0, 0, 0, "It's 1", "'It''s 1'!A1")]
    public void ARangeIsWrittenAsAReference(int row, int column, int lastRow, int lastColumn, string? sheet, string expected) =>
        Assert.Equal(expected, ReferencePointer.Of(new CellRange(new CellRef(row, column), new CellRef(lastRow, lastColumn)), sheet));

    [Fact]
    public void ASheetWhoseNameNoFormulaCanHoldHasNoReference() => Assert.Null(ReferencePointer.Of(default, "a/b"));

    private static bool IsWanted(string marked)
    {
        var (text, caret) = Split(marked);
        return ReferencePointer.IsWanted(text, caret);
    }

    private static (string Text, int Caret) Split(string marked) => (marked.Replace("|", string.Empty, StringComparison.Ordinal), marked.IndexOf('|', StringComparison.Ordinal));
}
