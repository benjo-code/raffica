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
    [InlineData("LET(x,B1,x#)", "_xlfn.LET(_xlpm.x,B1,_xlfn.ANCHORARRAY(_xlpm.x))")]
    [InlineData("LET(p,B1,q,B5,SUM(p:q))", "_xlfn.LET(_xlpm.p,B1,_xlpm.q,B5,SUM(_xlpm.p:_xlpm.q))")]
    [InlineData("LET(x,B1,SUM(x : x))", "_xlfn.LET(_xlpm.x,B1,SUM(_xlpm.x : _xlpm.x))")]
    [InlineData("LET(p,B1,SUM(p:q))", "_xlfn.LET(_xlpm.p,B1,SUM(_xlpm.p:q))")]
    [InlineData("LET(q,B1,SUM(P:Q))", "_xlfn.LET(_xlpm.q,B1,SUM(P:Q))")]
    [InlineData("LET(x,B1,SUM($X:X))", "_xlfn.LET(_xlpm.x,B1,SUM($X:X))")]
    [InlineData("SUM(A1:@INDEX(B:B,3))", "SUM(A1:_xlfn.SINGLE(INDEX(B:B,3)))")]
    [InlineData("A1:A3 @A:A", "A1:A3 _xlfn.SINGLE(A:A)")]
    [InlineData("A1:@B1:C1", "A1:_xlfn.SINGLE(B1:C1)")]
    [InlineData("A1 @B1 @C1", "A1 _xlfn.SINGLE(B1 _xlfn.SINGLE(C1))")]
    [InlineData("A1,@B1 C1", "A1,_xlfn.SINGLE(B1 C1)")]
    [InlineData("@A1,B1", "_xlfn.SINGLE(A1),B1")]
    [InlineData("A1:@-B1", "A1:_xlfn.SINGLE(-B1)")]
    [InlineData("A1:@B1%", "A1:_xlfn.SINGLE(B1)%")]
    [InlineData("#REF!#", "_xlfn.ANCHORARRAY(#REF!)")]
    [InlineData("Sheet1!#REF!##", "_xlfn.ANCHORARRAY(_xlfn.ANCHORARRAY(Sheet1!#REF!))")]
    [InlineData("ROWS(Print_Area)", "ROWS(_xlnm.Print_Area)")]
    [InlineData("ROWS(Sheet1!Print_Titles)+ROWS(_FilterDatabase)", "ROWS(Sheet1!_xlnm.Print_Titles)+ROWS(_xlnm._FilterDatabase)")]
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

    // Excel does not take a cell for a name of LET; what Range.Formula2 makes of one is its reading of R1C1 (Docs/sheets-excel-check.md).
    [Theory]
    [InlineData("=LET(a1,1,a1)")]
    [InlineData("=LET(a1,B1,a1#)")]
    [InlineData("=LET(a1,B1,a2,B5,SUM(a1:a2))")]
    [InlineData("=LET(x,1,a1,2,x)")]
    [InlineData("=LET(_xlpm.a1,1,a1)")]
    [InlineData("=SUM(A1:-B1)")]
    [InlineData("=#N/A#")]
    public void WhatExcelDoesNotTakeAsTypedIsRefused(string typed) => Assert.Equal(FormulaProblem.Syntax, FormulaText.Read(typed).Problem);

    [Fact]
    public void ImplicitSignsBehindRangesNestOnlySoFar() =>
        Assert.Equal(FormulaProblem.TooDeep, FormulaText.Read("=A1" + string.Concat(Enumerable.Repeat(":@A1", 2000))).Problem);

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

    /// <summary>Excel writes the prefix, and shows #NAME? for a file without it.</summary>
    [Theory]
    [InlineData("=stdev.s(1)", "_xlfn.STDEV.S(1)", "STDEV.S")]
    [InlineData("=_xlfn.stdev.s(1)", "_xlfn.STDEV.S(1)", "STDEV.S")]
    [InlineData("=_xlws.ifs(1)", "_xlws.IFS(1)", "IFS")]
    [InlineData("=SUM(textjoin(1),median(1))", "SUM(_xlfn.TEXTJOIN(1),MEDIAN(1))", "TEXTJOIN")]
    public void ANewerFunctionGetsItsPrefixAlsoWhenItIsNotCalculated(string typed, string file, string unknown)
    {
        Assert.Equal(new TypedFormula(file, FormulaProblem.None, 0, unknown), FormulaText.Read(typed));
        Assert.DoesNotContain("_xl", FormulaText.Shown(file), StringComparison.Ordinal);
    }

    /// <summary>A file marks every parameter of a LAMBDA, which is not read yet, so a typed one would be lost. One of a file is good as it is.</summary>
    [Theory]
    [InlineData("=LAMBDA(x,x+1)(1)", 1)]
    [InlineData("=1+_xlfn.lambda(x,x)", 3)]
    [InlineData("=LET(f,1,f(1))", 9)]
    [InlineData("=LET(f,1,LET(g,2,F(1)))", 17)]
    [InlineData("=_xlpm.f(1)", 1)]
    public void ATypedLambdaAndTheCallOfANameOfLetAreRefused(string typed, int position) =>
        Assert.Equal(new TypedFormula(null, FormulaProblem.Syntax, position, null), FormulaText.Read(typed));

    [Fact]
    public void ALambdaOfAFileIsGood()
    {
        Assert.Equal(FormulaProblem.None, FormulaText.Check("_xlfn.LET(_xlpm.f,_xlfn.LAMBDA(_xlpm.x,_xlpm.x+1),_xlpm.f(1))"));
        Assert.Equal(FormulaProblem.None, FormulaText.Check("_xlfn.MAP(A1:A3,_xlfn.LAMBDA(_xlpm.x,_xlpm.x))"));
    }

    /// <summary>A word of a function with "(" behind it is the function in Excel, also where a name of LET is written like it (probed).</summary>
    [Theory]
    [InlineData("=LET(sum,5,SUM(1,2)+sum)", "_xlfn.LET(_xlpm.sum,5,SUM(1,2)+_xlpm.sum)")]
    [InlineData("=LET(ifs,5,IFS(TRUE,2)+ifs)", "_xlfn.LET(_xlpm.ifs,5,_xlfn.IFS(TRUE,2)+_xlpm.ifs)")]
    [InlineData("=LET(f,1,f)+f(1)", "_xlfn.LET(_xlpm.f,1,_xlpm.f)+F(1)")]
    public void AFunctionIsNoCallOfANameThatIsWrittenLikeIt(string typed, string file) => Assert.Equal(file, FormulaText.Read(typed).Text);

    [Fact]
    public void HalfOfACharacterIsRefused()
    {
        Assert.Equal(new TypedFormula(null, FormulaProblem.Syntax, 3, null), FormulaText.Read("=\"a\uD83D\""));
        Assert.Equal(new TypedFormula(null, FormulaProblem.Syntax, 4, null), FormulaText.Read("=\"\U0001F600\uDE00\""));
        Assert.Equal(FormulaProblem.Syntax, FormulaText.Check("\uDE00\uD83D"));
        Assert.Equal(FormulaProblem.None, FormulaText.Read("=\"\U0001F600\U0001F600\"").Problem);
        Assert.Equal(FormulaProblem.None, FormulaText.Check("\"\U0001F600\""));
    }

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

    /// <summary>What Excel leaves of a reference when its sheet is deleted. It reads the text of a file and takes it from nobody who types it.</summary>
    [Theory]
    [InlineData("#REF!A1")]
    [InlineData("SUM(#REF!$A$1:B2)+1")]
    public void AReferenceToADeletedSheetIsReadFromAFile(string formula)
    {
        Assert.Equal(FormulaProblem.None, FormulaText.Check(formula));
        Assert.Equal(FormulaProblem.Syntax, FormulaText.Read("=" + formula).Problem);
    }

    /// <summary>Sheet names that Excel writes without quotes though they hold no letters, digits or points only (testdata/sheets-shifts).</summary>
    [Theory]
    [InlineData("½")]
    [InlineData("x–y")]
    [InlineData("x²")]
    [InlineData("C5–x")]
    [InlineData("x–")]
    [InlineData("😀")]
    public void ASheetNameWithOtherSignsNeedsNoQuotes(string name)
    {
        foreach (var target in new[] { "F9", "$A:B", "some_name", "#REF!" })
        {
            var formula = $"SUM({name}!{target},1)";
            Assert.Equal(FormulaProblem.None, FormulaText.Check(formula));
            var isWord = name == "😀";
            Assert.Equal(isWord ? formula : $"SUM('{name}'!{target},1)", FormulaText.Read("=" + formula).Text);
        }

        Assert.Equal(FormulaProblem.None, FormulaText.Check($"[1]{name}!F9+{name}:Last!F9"));
        var token = Lexer.Read($"{name}!F9")[0];
        Assert.Equal((TokenKind.Reference, name), (token.Kind, token.Sheet));
        Assert.Equal(NotSupported.SheetSpan, Lexer.Read($"Data:{name}!F9")[0].Unsupported);
    }

    [Theory]
    [InlineData("½")]
    [InlineData("A1–B2")]
    [InlineData("1+x–y")]
    [InlineData("½(1)")]
    [InlineData("x–y !F9")]
    [InlineData("x–\u00A0y!F9")]
    public void SuchSignsAreReadInFrontOfAnExclamationMarkOnly(string formula) => Assert.Equal(FormulaProblem.Syntax, FormulaText.Check(formula));

    [Fact]
    public void LongRunsOfSignsDoNotOverflow()
    {
        Assert.Equal(FormulaProblem.TooDeep, FormulaText.Read("=" + new string('@', 8000) + "A1").Problem);
        Assert.Equal(FormulaProblem.TooDeep, FormulaText.Read("=A1" + new string('#', 8000)).Problem);
        Assert.Equal(FormulaProblem.TooDeep, FormulaText.Read("=" + new string('(', 8190)).Problem);
        Assert.Equal(FormulaProblem.None, FormulaText.Read("=1" + new string('%', 8000)).Problem);
    }
}
