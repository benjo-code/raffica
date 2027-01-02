using Raffica.Sheets.Engine.Formulas;
using Raffica.Sheets.Model;
using Xunit;

namespace Raffica.Sheets.Tests.Engine;

public sealed class FormulaParserTests
{
    private readonly Workbook _workbook = new();
    private readonly TreeCache _trees;

    public FormulaParserTests()
    {
        _workbook.AddSheet("Sheet1");
        _workbook.AddSheet("It's a sheet, too");
        _workbook.AddSheet("Sheet3");
        _trees = new TreeCache(_workbook);
    }

    private FormulaTree Parse(string text, string at = "H10") => _trees.Of(Nth(0), At(at), text);

    private static CellRef At(string a1)
    {
        Assert.True(CellRef.TryParse(a1, out var at));
        return at;
    }

    private void Name(string name, string formula, int? sheet = null) => _workbook.Names.Add(new DefinedName(name, sheet is { } own ? Nth(own) : null, formula, false, []));

    private static string Target(Reference reference, string at, int sheet = 0)
    {
        Assert.True(reference.TryResolve(Nth(sheet), At(at), out var target, out var range));
        return $"{NumberOf(target)}!{range}";
    }

    [Fact]
    public void AFormulaFilledDownIsOneTree()
    {
        var first = Parse("IF(D2=\"x\",M2,0)", "Q2");
        var second = Parse("IF(D3=\"x\",M3,0)", "Q3");

        Assert.Same(first, second);
        Assert.Equal(["0!D3", "0!M3"], second.References.Select(r => Target(r, "Q3")));
    }

    [Fact]
    public void AFixedReferenceKeepsTheTreesApart()
    {
        var first = Parse("$A$1", "B1");
        var second = Parse("$A$2", "B2");

        Assert.NotSame(first, second);
        Assert.Equal("0!A2", Target(second.References[0], "B2"));
    }

    [Fact]
    public void TheSameOffsetsOnAnotherSheetAreAnotherTree() => Assert.NotSame(_trees.Of(Nth(0), At("B1"), "A1"), _trees.Of(Nth(2), At("B1"), "A1"));

    [Fact]
    public void TextsThatDifferInCaseAreApart() => Assert.NotSame(Parse("\"a\""), Parse("\"A\""));

    // In a file only "_xlpm." words are names of a LET: Q1 is the cell, whatever a name is called.
    [Fact]
    public void ACellOfALetIsNotTheNameWrittenLikeIt()
    {
        var sum = Assert.IsType<OperatorNode>(Assert.IsType<LetNode>(Parse("_xlfn.LET(_xlpm.q1,5,_xlpm.q1+Q1)").Root).Body);

        Assert.IsType<LocalNode>(sum.Operands[0]);
        Assert.Equal("0!Q1", Target(Assert.IsType<ReferenceNode>(sum.Operands[1]).Reference, "H10"));
    }

    [Theory]
    [InlineData("H10", "_xlfn.LET(_xlpm.a1,5,_xlpm.a1+B1)", "0!B1")]
    [InlineData("G10", "_xlfn.LET(_xlpm.a1,5,_xlpm.a1+A1)", "0!A1")]
    public void ALetFilledAcrossReadsItsOwnCell(string at, string text, string cell)
    {
        // The other one first: the two are the same formula filled left, and each reads its own cell.
        Parse("_xlfn.LET(_xlpm.a1,5,_xlpm.a1+B1)", "H10");

        var tree = Parse(text, at);

        var sum = Assert.IsType<OperatorNode>(Assert.IsType<LetNode>(tree.Root).Body);
        Assert.IsType<LocalNode>(sum.Operands[0]);
        Assert.Equal(cell, Target(Assert.IsType<ReferenceNode>(sum.Operands[1]).Reference, at));
    }

    [Fact]
    public void ALetNameOfAFileWithoutItsMarkIsUnreadable() => Assert.Equal(NotSupported.Unreadable, Parse("_xlfn.LET(x,1,x)").NotSupported);

    // "@" takes the intersection behind it and ends at a union.
    [Fact]
    public void TheImplicitSignStandsAlsoBehindARangeAndASpace()
    {
        var range = Assert.IsType<OperatorNode>(Parse("A1:@B1:C1").Root);
        Assert.IsType<ReferenceNode>(Assert.IsType<UnaryNode>(range.Operands[1]).Operand);

        var space = Assert.IsType<OperatorNode>(Parse("A1 @B1 C1").Root);
        Assert.Equal([Operator.Intersect], Assert.IsType<OperatorNode>(Assert.IsType<UnaryNode>(space.Operands[1]).Operand).Operators);

        var union = Assert.IsType<OperatorNode>(Parse("@A1,B1").Root);
        Assert.Equal([Operator.Union], union.Operators);
        Assert.IsType<UnaryNode>(union.Operands[0]);
    }

    [Theory]
    [InlineData("A1", "0!A1")]
    [InlineData("$B$2:A1", "0!A1:B2")]
    [InlineData("A1 : B2", "0!A1:B2")]
    [InlineData("B:A", "0!A1:B1048576")]
    [InlineData("$3:1", "0!A1:XFD3")]
    [InlineData("Sheet3!A1:B2", "2!A1:B2")]
    [InlineData("sheet3!$A:$A", "2!A1:A1048576")]
    [InlineData("'Sheet3'!1:1", "2!A1:XFD1")]
    public void ReferencesAreRead(string text, string expected) => Assert.Equal(expected, Target(Assert.Single(Parse(text).References), "H10"));

    [Fact]
    public void AReferenceThatLeavesTheSheetDoesNotResolve()
    {
        var tree = Parse("A1", "B2");

        Assert.False(tree.References[0].TryResolve(Nth(0), At("A1"), out _, out _));
    }

    [Fact]
    public void ReferencesOfNamesAreListed()
    {
        Name("Rate", "Sheet1!$C$1");
        Name("Both", "Rate+Sheet3!$A$1:$A$3");

        var tree = Parse("B1*Both");

        Assert.Equal(["0!B1", "0!C1", "2!A1:A3"], tree.References.Select(r => Target(r, "H10")).Order(StringComparer.Ordinal));
        Assert.Equal(NotSupported.None, tree.NotSupported);
    }

    [Fact]
    public void TheNameOfTheSheetGoesFirst()
    {
        Name("Rate", "Sheet1!$C$1");
        Name("Rate", "Sheet1!$C$2", sheet: 0);

        Assert.Equal("0!C2", Target(Assert.Single(Parse("Rate").References), "H10"));
        Assert.Equal("0!C1", Target(Assert.Single(_trees.Of(Nth(2), At("A1"), "Rate").References), "A1", 2));
        Assert.Equal("0!C2", Target(Assert.Single(_trees.Of(Nth(2), At("A1"), "Sheet1!Rate").References), "A1", 2));
    }

    // Excel stores a relative reference of a name as seen from A1 and wraps it around the sheet (probed 2026-12-27).
    [Fact]
    public void ARelativeReferenceOfANameWrapsAroundTheSheet()
    {
        Name("Up", "Sheet1!A1048576");

        var reference = Assert.Single(Parse("Up", "B5").References);

        Assert.Equal("0!B4", Target(reference, "B5"));
        Assert.Equal("0!B1048576", Target(reference, "B1"));
    }

    [Fact]
    public void ANameThatNamesItselfIsUnreadable()
    {
        Name("Self", "Self+1");
        Name("One", "Two");
        Name("Two", "One");

        Assert.Equal(NotSupported.Unreadable, Parse("Self").NotSupported);
        Assert.Equal(NotSupported.Unreadable, Parse("One*2").NotSupported);
    }

    [Fact]
    public void NamesThatDoubleEachOtherStayBounded()
    {
        Name("v_0", "1");
        for (var i = 1; i < 60; i++)
        {
            Name($"v_{i}", $"v_{i - 1}+v_{i - 1}");
        }

        Assert.Equal(NotSupported.Unreadable, Parse("v_59").NotSupported);
    }

    [Fact]
    public void ASheetNameWithApostropheIsRead() =>
        Assert.Equal("1!B1", Target(Assert.Single(Parse("'It''s a sheet, too'!B1").References), "H10"));

    [Theory]
    [InlineData("[1]Sheet1!A1", NotSupported.ExternalReference)]
    [InlineData("SUM('[book.xlsx]Sheet 0'!A1:B1)", NotSupported.ExternalReference)]
    [InlineData("[1]!Rate*2", NotSupported.ExternalReference)]
    [InlineData("Table1[Qty]", NotSupported.StructuredReference)]
    [InlineData("Zones[[#This Row],[Rules]]*2", NotSupported.StructuredReference)]
    [InlineData("[@Qty]+1", NotSupported.StructuredReference)]
    [InlineData("Sheet1:Sheet3!A1", NotSupported.SheetSpan)]
    [InlineData("SUM('Sheet1:It''s a sheet, too'!A1:B2)", NotSupported.SheetSpan)]
    [InlineData("MEDIAN(A1)", NotSupported.UnknownFunction)]
    public void UnsupportedPartsAreNamed(string text, NotSupported expected)
    {
        var tree = Parse(text);

        Assert.Equal(expected, tree.NotSupported);
        Assert.Equal(expected == NotSupported.UnknownFunction ? "MEDIAN" : null, tree.UnknownFunction);
    }

    [Fact]
    public void ATableByItsNameIsAStructuredReference()
    {
        _workbook.Sheets[0].Tables.Add(new SheetTable(1, "Tickets", new CellRange(At("A1"), At("B3")), true, false, ["a", "b"], null, "<table/>"));

        Assert.Equal(NotSupported.StructuredReference, Parse("ROWS(Tickets)").NotSupported);
    }

    [Theory]
    [InlineData("A1+")]
    [InlineData("\"a")]
    [InlineData("IF(A1)")]
    [InlineData("LET(x,1,x,2,x)")]
    public void WhatCannotBeReadIsUnreadable(string text) => Assert.Equal(NotSupported.Unreadable, Parse(text).NotSupported);

    // Those cannot be calculated either, and any change may give them another value in Excel.
    [Theory]
    [InlineData("RAND()", true)]
    [InlineData("AVERAGEIF(A1:A3,1,B1)", true)]
    [InlineData("AVERAGEIF(A1:A3,1)", false)]
    [InlineData("SUM(Tickets[a])", true)]
    [InlineData("SUM(Data:Data!A1)", true)]
    [InlineData("MEDIAN(A1:A3)", false)]
    public void WhatReadsMoreThanItSaysIsVolatile(string text, bool expected)
    {
        var tree = Parse(text);
        Assert.NotEqual(NotSupported.None, tree.NotSupported);
        Assert.Equal(expected, tree.IsVolatile);
    }

    [Fact]
    public void ItsNamesAreKnownWhetherTheyAreThereOrNot()
    {
        _workbook.Names.Add(new DefinedName("Outer", null, "Inner*2", false, []));
        _workbook.Names.Add(new DefinedName("Inner", null, "Data!$A$1", false, []));

        Assert.Empty(Parse("SUM(A1)").Names);
        Assert.Equal(["Nothing", "Nowhere!"], Parse("SUM(Nothing)+Nowhere!A1").Names.Order(StringComparer.Ordinal));
        Assert.Equal(["Data!", "Inner", "MEDIAN", "Outer"], Parse("MEDIAN(Outer+OUTER)+Inner").Names.Order(StringComparer.Ordinal));
    }

    [Theory]
    [InlineData("OFFSET(A1,1,1)", true)]
    [InlineData("INDIRECT(\"A1\")", true)]
    [InlineData("1+NOW()", true)]
    [InlineData("TODAY()", true)]
    [InlineData("SUM(A1)", false)]
    public void VolatileFunctionsAreKnown(string text, bool expected) => Assert.Equal(expected, Parse(text).IsVolatile);

    [Fact]
    public void ASharedFormulaIsParsedOnceAtItsAnchor()
    {
        var sheet = _workbook.Sheets[0];
        var shared = sheet.Formulas.Add(new CellFormula(FormulaKind.Shared, "A2*2", At("B2"), CellRange.TryParse("B2:B9", out var range) ? range : default, []));
        var table = sheet.Formulas.Add(new CellFormula(FormulaKind.DataTable, "", At("C2"), null, []));

        var tree = _trees.OfFormula(Nth(0), shared);

        Assert.Same(tree, _trees.OfFormula(Nth(0), shared));
        Assert.Same(tree, Parse("A7*2", "B7"));
        Assert.Equal(NotSupported.DataTable, _trees.OfFormula(Nth(0), table).NotSupported);
    }

    [Fact]
    public void EveryFormulaOfTheCorpusParses()
    {
        var files = 0;
        foreach (var (id, workbook) in CorpusFormulas.Load())
        {
            var trees = new TreeCache(workbook);
            var any = false;
            foreach (var (sheet, at, formula) in CorpusFormulas.CellsOf(workbook))
            {
                var tree = trees.OfFormula(Nth(sheet), formula);
                Assert.True(tree.NotSupported != NotSupported.Unreadable, $"{id}: a formula at {sheet}!{at} is unreadable");
                any = true;
            }

            files += any ? 1 : 0;
        }

        Assert.True(files >= 15, $"only {files} files had formulas");
    }

    [Fact]
    public void AChainOf8192CharactersIsRead()
    {
        var text = "11" + string.Concat(Enumerable.Repeat("+1", 4095));
        Assert.Equal(8192, text.Length);

        var chain = Assert.IsType<OperatorNode>(Parse(text).Root);

        Assert.Equal(4096, chain.Operands.Count);
        Assert.Equal(4095, chain.Operators.Count);
    }

    [Theory]
    [InlineData("-")]
    [InlineData("+")]
    public void AChainOfSignsIsOneNode(string sign)
    {
        var node = Assert.IsType<UnaryNode>(Parse(string.Concat(Enumerable.Repeat(sign, 8000)) + "1").Root);

        Assert.Equal(8000, node.Operators.Count);
        Assert.IsType<ConstantNode>(node.Operand);
    }

    [Theory]
    [InlineData(256, 0, NotSupported.None)]
    [InlineData(257, 0, NotSupported.Unreadable)]
    [InlineData(0, 65, NotSupported.None)]
    [InlineData(0, 66, NotSupported.Unreadable)]
    public void ExcelsNestingLimitsHold(int parentheses, int functions, NotSupported expected)
    {
        var text = new string('(', parentheses) + string.Concat(Enumerable.Repeat("ABS(", functions)) + "1" + new string(')', parentheses + functions);

        Assert.Equal(expected, Parse(text).NotSupported);
    }

    // Also with every level of operators at every depth, on a thread with a small stack.
    [Theory]
    [InlineData("1=1&1+1*1^-(", ")%")]
    [InlineData("A1,A1 A1:(", ")#")]
    public void TheDeepestFormulaDoesNotOverflowTheStack(string open, string close)
    {
        var text = string.Concat(Enumerable.Repeat(open, 256)) + "A1" + string.Concat(Enumerable.Repeat(close, 256));
        FormulaTree? tree = null;
        var thread = new Thread(() => tree = Parse(text), 256 * 1024);

        thread.Start();
        thread.Join();

        Assert.NotNull(tree);
    }

    [Fact]
    public void OperatorsBindAsInExcel()
    {
        // -2^2 is 4: the sign belongs to the 2. 2^3^2 is 64: one chain from the left.
        var power = Assert.IsType<OperatorNode>(Parse("-2^2").Root);
        Assert.IsType<UnaryNode>(power.Operands[0]);
        Assert.Equal([Operator.Power, Operator.Power], Assert.IsType<OperatorNode>(Parse("2^3^2").Root).Operators);

        var sum = Assert.IsType<OperatorNode>(Parse("1+2*3&\"a\"=4").Root);
        Assert.Equal([Operator.Equal], sum.Operators);
        Assert.Equal([Operator.Concatenate], Assert.IsType<OperatorNode>(sum.Operands[0]).Operators);

        // The percent sign is taken before the power.
        Assert.IsType<PercentNode>(Assert.IsType<OperatorNode>(Parse("2^50%").Root).Operands[1]);

        // Range before intersection before union.
        var union = Assert.IsType<OperatorNode>(Parse("A1,B1 C1:(D1)").Root);
        Assert.Equal([Operator.Union], union.Operators);
        var intersection = Assert.IsType<OperatorNode>(union.Operands[1]);
        Assert.Equal([Operator.Intersect], intersection.Operators);
        Assert.Equal([Operator.Range], Assert.IsType<OperatorNode>(intersection.Operands[1]).Operators);
    }

    [Fact]
    public void ArgumentsAreSeparatedAndNotAUnion()
    {
        var call = Assert.IsType<FunctionNode>(Parse("SUM(A1,,(B1,C1))").Root);

        Assert.Equal(3, call.Arguments.Count);
        Assert.IsType<OmittedNode>(call.Arguments[1]);
        Assert.Equal([Operator.Union], Assert.IsType<OperatorNode>(call.Arguments[2]).Operators);
        Assert.Empty(Assert.IsType<FunctionNode>(Parse("NOW()").Root).Arguments);
    }

    [Fact]
    public void ConstantsAndArraysAreRead()
    {
        var array = Assert.IsType<ArrayNode>(Parse("{1,-2;\"a\",TRUE}").Root).Values;

        Assert.Equal((2, 2), (array.Rows, array.Columns));
        Assert.Equal(CellValue.Num(-2), array[0, 1]);
        Assert.Equal(CellValue.Str("a"), array[1, 0]);
        Assert.Equal(CellValue.Bool(true), array[1, 1]);
        Assert.Equal(CellValue.Str("a\"b"), Assert.IsType<ConstantNode>(Parse("\"a\"\"b\"").Root).Value);
        Assert.Equal(CellValue.Err(CellError.NA), Assert.IsType<ConstantNode>(Parse("#N/A").Root).Value);
        Assert.Equal(CellValue.Num(123456789012345000d), Assert.IsType<ConstantNode>(Parse("123456789012345678").Root).Value);
        Assert.Equal(CellValue.Bool(false), Assert.IsType<ConstantNode>(Parse("FALSE()").Root).Value);
        Assert.Equal(CellValue.Err(CellError.Name), Assert.IsType<ConstantNode>(Parse("NoSuchName").Root).Value);
        Assert.Equal(CellValue.Err(CellError.Ref), Assert.IsType<ConstantNode>(Parse("NoSheet!A1").Root).Value);
        Assert.Equal(CellValue.Err(CellError.Ref), Assert.IsType<ConstantNode>(Parse("Sheet1!#REF!").Root).Value);
        Assert.Equal(CellValue.Err(CellError.Ref), Assert.IsType<ConstantNode>(Parse("#REF!A1").Root).Value);
    }

    [Fact]
    public void LetNamesHaveSlots()
    {
        var tree = Parse("_xlfn.LET(_xlpm.x,A1,_xlpm.y,_xlpm.x+1,_xlfn.ANCHORARRAY(_xlpm.y))");

        var let = Assert.IsType<LetNode>(tree.Root);
        Assert.Equal(2, tree.LocalCount);
        Assert.Equal(2, let.Values.Count);
        Assert.Equal(let.Slots[0], Assert.IsType<LocalNode>(Assert.IsType<OperatorNode>(let.Values[1]).Operands[0]).Slot);
        Assert.Equal(let.Slots[1], Assert.IsType<LocalNode>(Assert.IsType<SpillNode>(let.Body).Operand).Slot);
    }

    [Fact]
    public void TheFileFormsOfTheSignsAreTheSigns()
    {
        var implicitOne = Assert.IsType<UnaryNode>(Parse("_xlfn.SINGLE(A:A)").Root);

        Assert.Equal([UnaryOperator.Implicit], implicitOne.Operators);
        Assert.IsType<ReferenceNode>(implicitOne.Operand);
        Assert.IsType<SpillNode>(Parse("_xlfn.ANCHORARRAY(A1)").Root);
        Assert.IsType<SpillNode>(Parse("A1#").Root);
    }

    [Fact]
    public void TheTableHoldsTheFunctions()
    {
        Assert.Equal(65, FunctionTable.All.Count);
        Assert.Equal(65, FunctionTable.All.Select(f => f.Name).Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(["INDIRECT", "NOW", "OFFSET", "TODAY"], FunctionTable.All.Where(f => f.IsVolatile).Select(f => f.Name).Order(StringComparer.Ordinal));
        Assert.Equal("_xlfn._xlws.", FunctionTable.Find("sort")!.Prefix);
        Assert.Null(FunctionTable.Find("MEDIAN"));
    }

    // What Excel 16 takes, asked with 0 to 8, 30, 31, 126 to 128 and 252 to 256 arguments (2026-12-27).
    [Theory]
    [InlineData("IF", "2,3")]
    [InlineData("AND", "1,2,3,4,5,6,7,8,30,31,126,127,128,252,253,254,255")]
    [InlineData("CONCAT", "1,2,3,4,5,6,7,8,30,31,126,127,128,252,253,254")]
    [InlineData("INDEX", "2,3,4")]
    [InlineData("COUNTIFS", "2,4,6,8,30,126,128,252,254")]
    [InlineData("SUMIFS", "3,5,7,31,127,253,255")]
    [InlineData("SUBTOTAL", "2,3,4,5,6,7,8,30,31,126,127,128,252,253,254,255")]
    [InlineData("SORTBY", "2,3,5,7,31,127,253")]
    [InlineData("LET", "3,5,7,31,127,253")]
    [InlineData("ROW", "0,1")]
    public void ArgumentCountsAreExcels(string name, string accepted)
    {
        int[] asked = [0, 1, 2, 3, 4, 5, 6, 7, 8, 30, 31, 126, 127, 128, 252, 253, 254, 255, 256];
        var taken = asked.Where(count =>
        {
            var arguments = name == "LET"
                ? Enumerable.Range(0, count).Select(i => i < count - 1 && i % 2 == 0 ? $"v_{i / 2}_" : "1")
                : Enumerable.Repeat("1", count);
            return FormulaText.Read($"={name}({string.Join(',', arguments)})").Problem == FormulaProblem.None;
        });

        Assert.Equal(accepted, string.Join(',', taken));
    }
}
