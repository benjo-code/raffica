using System.Globalization;
using Raffica.Sheets.Engine.Calculation;
using Raffica.Sheets.Engine.Formulas;
using Raffica.Sheets.Model;
using Raffica.TestSupport;
using Xunit;

namespace Raffica.Sheets.Tests.Engine;

/// <summary>
/// The dependency graph knows the references of a tree and no more. So a formula reads nothing outside them, or it is volatile: a cell that is missing would leave
/// a wrong value behind after an edit.
/// </summary>
public sealed class ReadsInsideReferencesTests
{
    private const int MaxRow = CellRef.MaxRows - 1;

    private readonly Workbook _workbook = new();

    // Made when it is first asked for, after the names of the test.
    private TreeCache Trees => field ??= new TreeCache(_workbook);

    private FormulaEvaluator Evaluator => field ??= new FormulaEvaluator(_workbook, new CalcOptions(CultureInfo.InvariantCulture, () => new DateTime(2026, 6, 15)));

    public ReadsInsideReferencesTests()
    {
        foreach (var name in (string[])["Inputs", "Case"])
        {
            var sheet = _workbook.AddSheet(name);
            for (var row = 0; row < 12; row++)
            {
                for (var col = 0; col < 8; col++)
                {
                    sheet.SetValue(new CellRef(row, col), CellValue.Num((row % 4) + col));
                }
            }
        }
    }

    private void Name(string name, string formula) => _workbook.Names.Add(new DefinedName(name, null, formula, false, []));

    private sealed class Watcher : IReadWatcher
    {
        public List<(SheetId Sheet, CellRange Range)> Seen { get; } = [];

        public bool IsInterrupted => false;

        public void Reads(SheetId sheet, CellRange range) => Seen.Add((sheet, range));
    }

    // The first range that is read and in no reference, and how many were read.
    private (string? Outside, int Reads) Check(FormulaTree tree, int sheet, CellRef at, bool isArray)
    {
        var watcher = new Watcher();
        Evaluator.Calculate(tree, Nth(sheet), at, isArray, watcher, out _);
        if (tree.IsVolatile)
        {
            return (null, watcher.Seen.Count);
        }

        var known = new List<(SheetId Sheet, CellRange Range)>();
        foreach (var reference in tree.References)
        {
            if (reference.TryResolve(Nth(sheet), at, out var target, out var range))
            {
                known.Add((target, range));
            }
        }

        foreach (var (target, range) in watcher.Seen)
        {
            if (!known.Any(k => k.Sheet == target && k.Range.Contains(range.First) && k.Range.Contains(range.Last)))
            {
                return ($"{target}!{range} of {string.Join(' ', known.Select(k => $"{k.Sheet}!{k.Range}"))}", watcher.Seen.Count);
            }
        }

        return (null, watcher.Seen.Count);
    }

    [Theory]
    [InlineData("SUMIF(A1:A10,\">0\",B1)", "B1:B10")]
    [InlineData("SUMIF(A1:B2,\">0\",$D$3)", "D3:E4")]
    [InlineData("SUMIF(A1:A3,\">0\",B1:G1)", "B1:B3")]
    [InlineData("SUMIF(A:A,\">0\",B3)", "B3:B1048576")]
    [InlineData("SUMIF($A$1:A5,\">0\",$B$1)", "B1:B5")]
    [InlineData("SUMIF((A1):(A4),\">0\",(C2))", "C2:C5")]
    [InlineData("_xlfn.LET(_xlpm.r,B1,SUMIF(A1:A3,\">0\",_xlpm.r))", "B1:B3")]
    [InlineData("SUMIF(A1:A3,\">0\",First)", "A1:A3")]
    [InlineData("SUM((A1):(C3))", "A1:C3")]
    [InlineData("SUM(A1:$C$3)", "A1:C3")]
    [InlineData("SUM((C3):(A1):(B9))", "A1:C9")]
    [InlineData("SUM(($A$5):(B2:C7))", "A2:C7")]
    [InlineData("SUM(C3:First)", "A1:C3")]
    [InlineData("SUM(C3:Box)", "B2:D5")]
    [InlineData("SUM(H20:UpLeft)", "G19:H20")]
    [InlineData("_xlfn.LET(_xlpm.x,A1,_xlpm.y,C3,SUM(_xlpm.x:_xlpm.y))", "A1:C3")]
    [InlineData("_xlfn.LET(_xlpm.x,A1:B2,_xlpm.y,_xlpm.x:D4,SUM(_xlpm.y:F1))", "A1:F4")]
    [InlineData("SUM((Case!A1):(C3))", "A1:C3")]
    [InlineData("SUM(A1:(B2:C3 C3:D4))", "A1:C3")]
    public void WhatTheTextTellsIsAReference(string formula, string read)
    {
        Name("First", "Case!$A$1");
        Name("Box", "Case!$B$2:Case!$D$5");
        Name("UpLeft", "Case!XFD1048576");
        Assert.True(CellRange.TryParse(read, out var expected));

        // H20 is a cell that none of them reads.
        var at = new CellRef(19, 7);
        var tree = Trees.Of(Nth(1), at, formula);
        Assert.Equal(NotSupported.None, tree.NotSupported);
        Assert.False(tree.IsVolatile);

        var watcher = new Watcher();
        Assert.Equal(Outcome.Calculated, Evaluator.Calculate(tree, Nth(1), at, true, watcher, out _));
        Assert.Contains((Nth(1), expected), watcher.Seen);
        Assert.Null(Check(tree, 1, at, isArray: true).Outside);
    }

    [Theory]
    [InlineData("SUM(A1:INDEX(C:C,5))")]
    [InlineData("SUM(INDEX(C:C,5):A1)")]
    [InlineData("SUM(A1:IF(B1>0,C3,D4))")]
    [InlineData("SUM(A1:_xlfn.XLOOKUP(1,A1:A3,C1:C3))")]
    [InlineData("SUM(A1:Moving)")]
    [InlineData("SUM(A1:_xlfn.ANCHORARRAY(C3))")]
    [InlineData("SUMIF(A1:A3,\">0\",INDEX(B:C,1,2))")]
    [InlineData("SUMIF(INDEX(A:B,0,1),\">0\",C1)")]
    [InlineData("SUMIF(A1:A3,\">0\",(B1:C5 B3:C9))")]
    [InlineData("SUMIF(A1:A3,\">0\",_xlfn.SINGLE(B1:B30))")]
    [InlineData("_xlfn.LET(_xlpm.x,INDEX(C:C,5),SUM(A1:_xlpm.x))")]
    public void AnEndThatIsCalculatedMakesAFormulaVolatile(string formula)
    {
        Name("Moving", "INDEX(Case!$C:$C,5)");

        Assert.True(Trees.Of(Nth(1), new CellRef(19, 7), formula).IsVolatile);
    }

    [Theory]
    [InlineData("SUM(A1:C3)")]
    [InlineData("INDEX(A1:C9,2,2)")]
    [InlineData("SUM(INDEX(A1:C9,0,2))")]
    [InlineData("SUMIF($A$1:A5,\">0\",$B$1:B5)")]
    [InlineData("SUMIF(A:A,\">0\",B:B)")]
    [InlineData("SUMIF($A$1:$A$9,\">0\",B1:B9)")]
    [InlineData("SUMIF(A1:A9,\">0\",B1:C20)")]
    [InlineData("SUMIF(A1:A9,\">0\")")]
    [InlineData("SUMIF(INDEX(A:B,0,1),\">0\")")]
    [InlineData("SUM(IF(A1>0,B1:B3,C1:C3))")]
    [InlineData("SUM(A1:B2 B2:C3)")]
    [InlineData("COUNTIFS(A1:A3,1,B1:B3,2)")]
    public void OtherFormulasKeepTheReferencesTheyAreWrittenWith(string formula)
    {
        var tree = Trees.Of(Nth(1), new CellRef(19, 7), formula);

        Assert.False(tree.IsVolatile);
        Assert.Equal(Lexer.Read(formula).Count(token => token.Kind == TokenKind.Reference), tree.References.Count);
    }

    [Fact]
    public void NamesThatDoubleTheRangesOfEachOtherStayBounded()
    {
        var text = "_xlfn.LET(_xlpm.n0,A1:B2,";
        for (var i = 1; i < 120; i++)
        {
            text += $"_xlpm.n{i},_xlpm.n{i - 1}:_xlpm.n{i - 1},";
        }

        var tree = Trees.Of(Nth(1), new CellRef(19, 7), text + "SUM(_xlpm.n119))");

        Assert.Equal(NotSupported.None, tree.NotSupported);
        Assert.False(tree.IsVolatile);
        Assert.True(tree.References.Count < 200);
    }

    [Fact]
    public void CornersWithoutAnOrderAreNotAllSpeltOut()
    {
        for (var i = 1; i <= 30; i++)
        {
            Name("w" + i + "_", $"Case!{new CellRef(i, i)}");
        }

        var tree = Trees.Of(Nth(1), new CellRef(19, 7), "SUM(" + string.Join(':', Enumerable.Range(1, 30).Select(i => $"w{i}_")) + ")");

        Assert.True(tree.IsVolatile);
        Assert.Equal(30, tree.References.Count);
    }

    [Fact]
    public void NoCaseOfTheFunctionsReadsOutsideItsReferences()
    {
        var (outside, reads, volatiles, spills) = (new List<string>(), 0, 0, 0);
        foreach (var line in File.ReadLines(Path.Combine(TestData.Root, "testdata", "sheets-functions", "cases.tsv")))
        {
            var text = line.StartsWith('=') ? line[1..] : line;
            if (text.Contains("ANCHORARRAY", StringComparison.OrdinalIgnoreCase))
            {
                // The range that a formula has spilled into is not in a text.
                spills++;
                continue;
            }

            // Where the case was asked, and in the middle of the values, where a range is intersected.
            foreach (var at in (CellRef[])[default, new CellRef(4, 2)])
            {
                var tree = Trees.Of(Nth(1), at, text);

                // OFFSET and INDIRECT always are.
                volatiles += tree.IsVolatile && !text.Contains("OFFSET(", StringComparison.Ordinal) && !text.Contains("INDIRECT(", StringComparison.Ordinal) ? 1 : 0;
                foreach (var isArray in (bool[])[true, false])
                {
                    var (found, count) = Check(tree, 1, at, isArray);
                    reads += count;
                    if (found is not null)
                    {
                        outside.Add($"{text}: {found}");
                    }
                }
            }
        }

        Assert.True(outside.Count == 0, $"{outside.Count} read outside:\n" + string.Join('\n', outside.Take(20)));
        Assert.True(reads > 5_000, $"{reads} reads");
        Assert.True(volatiles < 500, $"{volatiles} volatile");
        Assert.True(spills < 100, $"{spills} spills");
    }

    [Fact]
    public void RandomRangesReadNothingOutsideTheirReferences()
    {
        Name("Fixed_", "Case!$C$4");
        Name("Table_", "Case!$B$2:$E$9");
        Name("Up_", "Case!A1048575");
        Name("Here_", "Case!$C3");
        Name("Away_", "Case!C3:Case!XFD4");
        var random = new Random(4242);
        var (outside, reads, volatiles, calculated) = (new List<string>(), 0, 0, 0);
        for (var i = 0; i < 20_000; i++)
        {
            // Written in one cell and filled into others, the edges of the sheet among them.
            var from = new CellRef(random.Next(5, 15), random.Next(4, 10));
            var text = random.Next(2) == 0
                ? $"SUM({Range(random, 3)})"
                : $"SUMIF({Range(random, 1)},\">0\",{Range(random, 2)})";
            text = random.Next(4) == 0 ? $"_xlfn.LET(_xlpm.x,{Range(random, 1)},{text.Replace("Here_", "_xlpm.x", StringComparison.Ordinal)})" : text;
            var tree = Trees.Of(Nth(1), from, text);
            Assert.True(tree.NotSupported == NotSupported.None, text);
            volatiles += tree.IsVolatile ? 1 : 0;
            foreach (var row in (int[])[from.Row, random.Next(12), MaxRow - random.Next(12)])
            {
                var at = new CellRef(row, random.Next(3) == 0 ? CellRef.MaxColumns - 1 - random.Next(6) : from.Col);
                var (found, count) = Check(tree, 1, at, isArray: true);
                reads += count;
                calculated += count > 0 ? 1 : 0;
                if (found is not null)
                {
                    outside.Add($"{text} written in {from}, in {at}: {found}");
                }
            }
        }

        Assert.True(outside.Count == 0, $"{outside.Count} read outside:\n" + string.Join('\n', outside.Take(20)));
        Assert.True(calculated > 20_000, $"{calculated} calculated, {reads} reads");
        Assert.True(volatiles is > 500 and < 8_000, $"{volatiles} volatile");
    }

    private static string Range(Random random, int depth)
    {
        string Cell() => (random.Next(3) == 0 ? "$" : "") + (char)('A' + random.Next(7)) + (random.Next(3) == 0 ? "$" : "") + random.Next(1, 13);
        switch (depth == 0 ? random.Next(5) : random.Next(12))
        {
            case 0 or 1:
                return Cell();
            case 2 or 3:
                return Cell() + ":" + Cell();
            case 4:
                return ((string[])["B:C", "$D:F", "2:3", "$4:6", "Fixed_", "Table_", "Up_", "Away_", "Case!B3", "Here_"])[random.Next(10)];
            case 5:
                return $"({Range(random, depth - 1)} {Range(random, depth - 1)})";
            case 6:
                return $"INDEX({Cell()}:{Cell()},1,1)";
            case 7:
                return $"_xlfn.SINGLE({Range(random, depth - 1)})";
            default:
                return $"({Range(random, depth - 1)}):({Range(random, depth - 1)})";
        }
    }
}
