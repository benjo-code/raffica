using Raffica.Sheets.Engine.Formulas;
using Xunit;

namespace Raffica.Sheets.Tests.Engine;

public sealed class FormulaTextTests
{
    // The file forms are what Excel 16 wrote for the typed ones (2026-12-27).
    [Theory]
    [InlineData("XLOOKUP(1,A1,A1)", "_xlfn.XLOOKUP(1,A1,A1)")]
    [InlineData("SORT(A1)", "_xlfn._xlws.SORT(A1)")]
    [InlineData("FILTER(A1,1)", "_xlfn._xlws.FILTER(A1,1)")]
    [InlineData("LET(x,1,y,x+1,y)", "_xlfn.LET(_xlpm.x,1,_xlpm.y,_xlpm.x+1,_xlpm.y)")]
    [InlineData("LET(a1,1,a1)", "_xlfn.LET(_xlpm.a1,1,_xlpm.a1)")]
    [InlineData("A1#", "_xlfn.ANCHORARRAY(A1)")]
    [InlineData("SUM(Sheet1!A1#)", "SUM(_xlfn.ANCHORARRAY(Sheet1!A1))")]
    [InlineData("A1##", "_xlfn.ANCHORARRAY(_xlfn.ANCHORARRAY(A1))")]
    [InlineData("SUM(@A:A)", "SUM(_xlfn.SINGLE(A:A))")]
    [InlineData("@@A1", "_xlfn.SINGLE(_xlfn.SINGLE(A1))")]
    [InlineData("LET(x,A1,@x#)", "_xlfn.LET(_xlpm.x,A1,_xlfn.SINGLE(_xlfn.ANCHORARRAY(_xlpm.x)))")]
    [InlineData("-@A1%", "-_xlfn.SINGLE(A1)%")]
    [InlineData("IFNA(\"_xlfn.\",'_xlpm.'!A1)", "_xlfn.IFNA(\"_xlfn.\",'_xlpm.'!A1)")]
    public void ShownAndReadAreInverseForExcelsForms(string shown, string file)
    {
        Assert.Equal(shown, FormulaText.Shown(file));
        Assert.Equal(new TypedFormula(file, FormulaProblem.None, 0, null), FormulaText.Read("=" + shown));
        Assert.Equal(file, FormulaText.Read(shown).Text);
    }

    [Theory]
    [InlineData("=sum(a1:b2, $c$3)", "SUM(A1:B2, $C$3)")]
    [InlineData("=true", "TRUE")]
    [InlineData("=#n/a", "#N/A")]
    [InlineData("=a01+xfd1:xfd2+b:a+3:1", "A1+XFD1:XFD2+B:A+3:1")]
    [InlineData("=sheet1!a1+rate", "sheet1!A1+rate")]
    [InlineData("=Table1[Qty]+[1]Sheet1!a1", "Table1[Qty]+[1]Sheet1!a1")]
    public void ReadWritesTheFileForm(string typed, string file) => Assert.Equal(file, FormulaText.Read(typed).Text);

    [Fact]
    public void ShownAndReadAreInverse()
    {
        var count = 0;
        foreach (var file in CorpusFormulas.Texts())
        {
            var read = FormulaText.Read(FormulaText.Shown(file));

            Assert.Equal(FormulaProblem.None, read.Problem);
            Assert.Equal(file, read.Text);
            count++;
        }

        Assert.True(count > 100, $"only {count} formulas");
    }

    [Fact]
    public void ShownKeepsWhatCannotBeRead() => Assert.Equal("_xlfn.XLOOKUP(\"a", FormulaText.Shown("_xlfn.XLOOKUP(\"a"));

    [Fact]
    public void ReadNamesTheUnknownFunction() =>
        Assert.Equal(new TypedFormula("FOO(1)", FormulaProblem.None, 0, "FOO"), FormulaText.Read("=foo(1)"));

    [Theory]
    [InlineData("=SUM(A1", 7)]
    [InlineData("=1+*2", 3)]
    [InlineData("=", 1)]
    [InlineData("=1 2", 3)]
    [InlineData("=SUM (A1)", 5)]
    [InlineData("=A1,", 4)]
    [InlineData("=(1))", 4)]
    [InlineData("=\"a", 1)]
    [InlineData("={1+2}", 3)]
    [InlineData("={1,2;3}", 7)]
    [InlineData("={}", 2)]
    [InlineData("={- 1}", 2)]
    [InlineData("=SUM(A1)#", 8)]
    [InlineData("=1#", 2)]
    [InlineData("=1:B", 2)]
    [InlineData("=A1::B2", 4)]
    [InlineData("=$1", 1)]
    [InlineData("=$A", 1)]
    [InlineData("=1e", 1)]
    [InlineData("=.", 1)]
    [InlineData("=%1", 1)]
    [InlineData("=1< >2", 4)]
    [InlineData("=Sheet1!(A1)", 1)]
    [InlineData("=SUM(1;2)", 6)]
    [InlineData("=#REF!A1", 1)]
    [InlineData("=1E999", 1)]
    public void ABrokenFormulaSaysWhere(string typed, int position) =>
        Assert.Equal(new TypedFormula(null, FormulaProblem.Syntax, position, null), FormulaText.Read(typed));

    // Excel takes "=" with 8,191 characters behind it and refuses one more (probed 2026-12-27).
    [Theory]
    [InlineData(8191, FormulaProblem.None)]
    [InlineData(8192, FormulaProblem.TooLong)]
    public void TheLengthOfATypedFormulaIsLimited(int length, FormulaProblem expected) =>
        Assert.Equal(expected, FormulaText.Read("=1" + new string(' ', length - 3) + "+1").Problem);

    [Theory]
    [InlineData(256, FormulaProblem.None)]
    [InlineData(257, FormulaProblem.TooDeep)]
    public void NestingBeyondExcelsLimitIsTooDeep(int depth, FormulaProblem expected)
    {
        Assert.Equal(expected, FormulaText.Read("=" + new string('(', depth) + "1" + new string(')', depth)).Problem);

        var calls = depth - 191;
        Assert.Equal(expected, FormulaText.Read("=" + string.Concat(Enumerable.Repeat("ABS(", calls)) + "1" + new string(')', calls)).Problem);
    }

    [Fact]
    public void LongRunsOfSignsDoNotOverflow()
    {
        Assert.Equal(FormulaProblem.TooDeep, FormulaText.Read("=" + new string('@', 8000) + "A1").Problem);
        Assert.Equal(FormulaProblem.TooDeep, FormulaText.Read("=A1" + new string('#', 8000)).Problem);
        Assert.Equal(FormulaProblem.TooDeep, FormulaText.Read("=" + new string('(', 8190)).Problem);
        Assert.Equal(FormulaProblem.None, FormulaText.Read("=1" + new string('%', 8000)).Problem);
    }
}
