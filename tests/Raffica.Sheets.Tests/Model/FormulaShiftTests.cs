using Raffica.Sheets.Model;
using Xunit;

namespace Raffica.Sheets.Tests.Model;

public sealed class FormulaShiftTests
{
    [Theory]
    [InlineData("A1+$B$2", 1, 1, "B2+$B$2")]
    [InlineData("$A1", 2, 3, "$A3")]
    [InlineData("A$1", 2, 3, "D$1")]
    [InlineData("SUM(A:B)", 0, 1, "SUM(B:C)")]
    [InlineData("SUM($A:B)", 0, 1, "SUM($A:C)")]
    [InlineData("SUM(1:2)", 3, 0, "SUM(4:5)")]
    [InlineData("SUM($1:2)", 3, 0, "SUM($1:5)")]
    [InlineData("'My Sheet'!A1:C3", 1, 0, "'My Sheet'!A2:C4")]
    [InlineData("'It''s A1'!A1", 1, 0, "'It''s A1'!A2")]
    [InlineData("\"A1\"&A1", 1, 0, "\"A1\"&A2")]
    [InlineData("\"a \"\"A1\"\"\"&A1", 1, 0, "\"a \"\"A1\"\"\"&A2")]
    [InlineData("LOG10(A1)", 1, 0, "LOG10(A2)")]
    [InlineData("Table1[Col]+A1", 1, 0, "Table1[Col]+A2")]
    [InlineData("Table1[[#This Row],[A1]]+A1", 1, 0, "Table1[[#This Row],[A1]]+A2")]
    [InlineData("Table1['[A1]+A1", 1, 0, "Table1['[A1]+A2")]
    [InlineData("A1", -1, 0, "#REF!")]
    [InlineData("A1", 0, -1, "#REF!")]
    [InlineData("XFD1048576", 1, 0, "#REF!")]
    [InlineData("SUM(A1:B2)", -1, 0, "SUM(#REF!)")]
    [InlineData("Sheet2!A1", -1, 0, "Sheet2!#REF!")]
    [InlineData("SUM(A:B)", 0, -1, "SUM(#REF!)")]
    [InlineData("SUM(1:2)", -1, 0, "SUM(#REF!)")]
    [InlineData("Name1+A1", 1, 0, "Name1+A2")]
    [InlineData("_xlfn.XLOOKUP(A1,B:B,C:C)", 1, 0, "_xlfn.XLOOKUP(A2,B:B,C:C)")]
    [InlineData("Jan1:Mar1!A1", 1, 0, "Jan1:Mar1!A2")]
    [InlineData("LOG10!A1", 1, 0, "LOG10!A2")]
    [InlineData("[1]Sheet1!A1", 1, 0, "[1]Sheet1!A2")]
    [InlineData("XFE1+A1048577+ABCD1+A0", 1, 1, "XFE1+A1048577+ABCD1+A0")]
    [InlineData("1.5E+3*A1+1E5", 1, 0, "1.5E+3*A2+1E5")]
    [InlineData("#REF!+#DIV/0!+#N/A+TRUE+a1#", 1, 0, "#REF!+#DIV/0!+#N/A+TRUE+A2#")]
    [InlineData("\"A1", 1, 0, "\"A1")]
    [InlineData("Table1[Col", 1, 0, "Table1[Col")]
    [InlineData("Sheet1!A1:Sheet1!B2", 1, 0, "Sheet1!A2:Sheet1!B3")]
    [InlineData("'S 1'!A1:Sheet1!B2", 1, 0, "'S 1'!A2:Sheet1!B3")]
    [InlineData("SUM(A1:Sheet1!B2)", 1, 0, "SUM(A2:Sheet1!B3)")]
    [InlineData("Sheet1!A1:LOG10!B2", 1, 0, "Sheet1!A2:LOG10!B3")]
    [InlineData("First:Last!A1", 1, 0, "First:Last!A2")]
    [InlineData("A1\u2013x!A1+\u00BD!A1+x\u2013A1!A1", 1, 0, "A1\u2013x!A2+\u00BD!A2+x\u2013A1!A2")]
    [InlineData("A1\u00A0B2", 1, 0, "A2\u00A0B3")]
    [InlineData("A1\u2009+\u3000B2", 1, 0, "A2\u2009+\u3000B3")]
    [InlineData("\u00DCbersicht!A1+Cafe\u0301A1+\U00020000A1", 1, 0, "\u00DCbersicht!A2+Cafe\u0301A1+\U00020000A1")]
    public void ShiftsRelativeParts(string formula, int rows, int cols, string expected) =>
        Assert.Equal(expected, FormulaShift.Shift(formula, rows, cols));

    [Fact]
    public void NoOffsetGivesTheTextAsItIs() => Assert.Equal("a1+b:b", FormulaShift.Shift("a1+b:b", 0, 0));
}
