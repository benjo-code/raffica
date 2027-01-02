using System.Diagnostics;
using Raffica.Sheets.Engine.Calculation;
using Raffica.Sheets.Engine.Formulas;
using Raffica.Sheets.Model;
using Raffica.Sheets.Tests.Support;
using Xunit;

namespace Raffica.Sheets.Tests.Engine;

[Collection(WallClockGroup.Name)]
public sealed class FormulaGraphTests
{
    private const int MaxRow = CellRef.MaxRows - 1;
    private const int MaxColumn = CellRef.MaxColumns - 1;

    private readonly Workbook _workbook = new();
    private readonly TreeCache _trees;
    private readonly FormulaGraph _graph = new();

    public FormulaGraphTests()
    {
        _workbook.AddSheet("Sheet1");
        _workbook.AddSheet("Sheet2");
        _trees = new TreeCache(_workbook);
    }

    // Puts the formula into the first cell of the range and fills it down.
    private FormulaTree Fill(string range, string formula, int sheet = 0)
    {
        var cells = Range(range);
        var tree = _trees.Of(Nth(sheet), cells.First, formula);
        Assert.Equal(NotSupported.None, tree.NotSupported);
        _graph.Add(new FormulaCells(Nth(sheet), cells.First.Col, cells.First.Row, cells.Last.Row), tree);
        return tree;
    }

    private static CellRange Range(string text)
    {
        Assert.True(CellRange.TryParse(text, out var range));
        return range;
    }

    private string[] Dependents(string changed, int sheet = 0)
    {
        var found = new List<FormulaCells>();
        _graph.Dependents(Nth(sheet), Range(changed), found);
        return Texts(found);
    }

    private string[] FormulasIn(string range, int sheet = 0)
    {
        var found = new List<FormulaCells>();
        _graph.FormulasIn(Nth(sheet), Range(range), found);
        return Texts(found);
    }

    private static string[] Texts(List<FormulaCells> cells) =>
        [.. cells.Select(c => $"{NumberOf(c.Sheet)}!{new CellRange(new CellRef(c.FirstRow, c.Col), new CellRef(c.LastRow, c.Col))}").Order(StringComparer.Ordinal)];

    [Fact]
    public void AFilledColumnIsOneRun()
    {
        var tree = _trees.Of(Nth(0), new CellRef(0, 2), "A1*2");
        for (var row = 0; row < 1_000_000; row++)
        {
            _graph.Add(new FormulaCells(Nth(0), 2, row, row), tree);
        }

        Assert.Equal(1, _graph.RunCount);
        Assert.Equal(["0!C1:C1000000"], FormulasIn("A1:Z1048576"));
        Assert.Equal(["0!C777777"], Dependents("A777777"));
    }

    [Fact]
    public void AColumnFilledFromTheBottomIsOneRunToo()
    {
        var tree = _trees.Of(Nth(0), new CellRef(0, 2), "SUM(A$1:A1)");
        for (var row = 99_999; row >= 0; row--)
        {
            _graph.Add(new FormulaCells(Nth(0), 2, row, row), tree);
        }

        Assert.Equal(1, _graph.RunCount);
        Assert.Equal(["0!C500:C100000"], Dependents("A500"));
    }

    [Fact]
    public void DependentsOfARunningSumAreTheRowsBelow()
    {
        Fill("N2:N50001", "SUM($M$2:M2)");

        Assert.Equal(["0!N5:N50001"], Dependents("M5"));
        Assert.Equal(["0!N2:N50001"], Dependents("M1:M2"));
        Assert.Equal(["0!N50001"], Dependents("M50001"));
        Assert.Empty(Dependents("M1"));
        Assert.Empty(Dependents("M50002"));
        Assert.Empty(Dependents("L5"));
        Assert.Empty(Dependents("M5", sheet: 1));
    }

    [Fact]
    public void ARunningSumFromBelowEndsWhereItsCornersMeet()
    {
        // In row 10 the range is A10:A10, below it A10:A11 and so on: the corners change places.
        Fill("B1:B20", "SUM(A1:A$10)");

        Assert.Equal(["0!B1:B5"], Dependents("A5"));
        Assert.Equal(["0!B1:B20"], Dependents("A10"));
        Assert.Equal(["0!B15:B20"], Dependents("A15"));
    }

    [Fact]
    public void RemovingAMiddleCellSplitsTheRun()
    {
        var tree = Fill("B1:B10", "A1+1");

        _graph.Remove(Nth(0), Range("B5"));

        Assert.Equal(2, _graph.RunCount);
        Assert.Equal(["0!B1:B4", "0!B6:B10"], FormulasIn("B1:B10"));
        Assert.Equal(["0!B4", "0!B6"], Dependents("A4:A6"));
        Assert.Null(_graph.TreeAt(Nth(0), new CellRef(4, 1)));
        Assert.Same(tree, _graph.TreeAt(Nth(0), new CellRef(5, 1)));
    }

    [Fact]
    public void AddingItBackJoinsIt()
    {
        Fill("B1:B10", "A1+1");
        _graph.Remove(Nth(0), Range("B5"));

        Fill("B5", "A5+1");

        Assert.Equal(1, _graph.RunCount);
        Assert.Equal(["0!B1:B10"], FormulasIn("A1:C20"));
        Assert.Equal(["0!B4:B6"], Dependents("A4:A6"));
    }

    [Fact]
    public void ARangeThatHasGrownAndOneWithTheCellsItHadAreTwo()
    {
        Fill("B1", "SUM($A1)");
        Fill("B2:B3", "SUM($A2)");
        Fill("C1", "SUM($A1)*2");
        Fill("D1", "SUM($A1)*3");
        Fill("E1:E3", "SUM($A1)*4");
        Assert.Equal(["0!B1", "0!C1", "0!D1", "0!E1"], Dependents("A1"));
        Assert.Equal(["0!B3", "0!E3"], Dependents("A3"));

        _graph.Remove(Nth(0), Range("B1:B3"));
        Assert.Equal(["0!C1", "0!D1", "0!E1"], Dependents("A1"));
        Assert.Equal(["0!E2"], Dependents("A2"));

        _graph.Remove(Nth(0), Range("C1:E1"));
        Assert.Empty(Dependents("A1"));
        Assert.Equal(["0!E2:E3"], Dependents("A1:A9"));
        Fill("E1", "SUM($A1)*4");
        Assert.Equal(["0!E1:E3"], Dependents("A1:A9"));
    }

    [Fact]
    public void AnotherFormulaTakesThePlaceOfTheOneThere()
    {
        Fill("B1:B10", "A1+1");

        var other = Fill("B4:B6", "$D$1");

        Assert.Equal(3, _graph.RunCount);
        Assert.Same(other, _graph.TreeAt(Nth(0), new CellRef(4, 1)));
        Assert.Equal(["0!B4:B6"], Dependents("D1"));
        Assert.Equal(["0!B3", "0!B7"], Dependents("A3:A7"));
    }

    [Fact]
    public void AWholeColumnReferenceIsFound()
    {
        Fill("H1:H5", "VLOOKUP(G1,Sheet2!A:C,3,FALSE)");
        Fill("I1:I5", "SUM(Sheet2!$2:$3)");

        Assert.Equal(["0!H1:H5"], Dependents("B1048576", sheet: 1));
        Assert.Equal(["0!H1:H5", "0!I1:I5"], Dependents("C2", sheet: 1));
        Assert.Equal(["0!I1:I5"], Dependents("XFD3", sheet: 1));
        Assert.Empty(Dependents("D1", sheet: 1));
        Assert.Empty(Dependents("C2"));
    }

    [Fact]
    public void AnAreaChangeFindsEveryReader()
    {
        Fill("F1:F9", "A1");
        Fill("G1:G9", "SUM($C$3:$D$4)");
        Fill("H1", "SUM(Sheet1!A1:XFD1048576)", sheet: 1);
        Fill("I1", "E100");

        Assert.Equal(["0!F2:F5", "0!G1:G9", "1!H1"], Dependents("A2:C5"));
        Assert.Equal(["0!F1:F9", "0!G1:G9", "0!I1", "1!H1"], Dependents("A1:XFD1048576"));
    }

    [Fact]
    public void AReferenceThatLeavesTheSheetReadsNothing()
    {
        Fill("B5", "A2");
        var tree = _trees.Of(Nth(0), new CellRef(4, 1), "A2");

        _graph.Add(new FormulaCells(Nth(0), 1, 0, 9), tree);

        // B1:B3 have #REF! in the place of the cell.
        Assert.Equal(["0!B4:B10"], Dependents("A1:A100"));
        Assert.Equal(["0!B4"], Dependents("A1"));
    }

    [Fact]
    public void ARelativeNameThatWrapsAroundTheSheetIsFoundAtBothEnds()
    {
        _workbook.Names.Add(new DefinedName("Above", null, "Sheet1!A1048575", false, []));
        Fill("B1:B10", "Above+1");

        Assert.Equal(["0!B1"], Dependents("B1048575"));
        Assert.Equal(["0!B1:B2"], Dependents("B1048575:B1048576"));
        Assert.Equal(["0!B3"], Dependents("B1"));
        Assert.Equal(["0!B3:B10"], Dependents("B1:B1048574"));
    }

    [Fact]
    public void AHalfMillionFormulasOfTheirOwnCostNoMoreThanTheirNumber()
    {
        const int Count = 500_000;
        var trees = new FormulaTree[Count];
        for (var i = 0; i < Count; i++)
        {
            trees[i] = Tree(
                new Reference(SheetId.None, new RefEnd(1, 4, true, true), new RefEnd(1, 4, true, true)),
                new Reference(SheetId.None, new RefEnd(1, 5, true, true), new RefEnd(50_000, 60, true, true)));
        }

        // From the bottom, and taken out one by one: neither the runs of a column nor the readers of one cell may be walked for each.
        var watch = Stopwatch.StartNew();
        for (var i = Count - 1; i >= 0; i--)
        {
            _graph.Add(new FormulaCells(Nth(0), 0, i, i), trees[i]);
        }

        Assert.Equal(Count, _graph.RunCount);
        for (var i = 0; i < Count; i++)
        {
            _graph.Remove(Nth(0), new CellRange(new CellRef(i, 0), new CellRef(i, 0)));
        }

        watch.Stop();
        Assert.Equal(0, _graph.RunCount);
        Assert.Empty(Dependents("A1:XFD1048576"));
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(10), $"{watch.Elapsed.TotalSeconds} s");
    }

    [Fact]
    public void AChangeBesideTablesThatHalfAMillionRunsReadLooksAtNoneOfTheRuns()
    {
        Fill("A1", "SUM($D$1:$F$60000,$H$3:$M$50,$P$100:$P$110)");
        var trees = new FormulaTree[2];
        for (var i = 0; i < 2; i++)
        {
            trees[i] = _trees.Of(Nth(0), new CellRef(1, 0), $"SUM($D$1:$F$60000,$H$3:$M$50,$P$100:$P$110)+{i}");
        }

        for (var row = 1; row < 500_000; row++)
        {
            _graph.Add(new FormulaCells(Nth(0), 0, row, row), trees[row % 2]);
        }

        Assert.Equal(500_000, _graph.RunCount);

        // Beside, below, between and above them, as near as can be.
        foreach (var beside in (string[])["C5", "G5", "D60001", "F65000", "H2", "N10", "H51", "P99", "P111", "O105", "G1:G60000", "D60001:Z60100"])
        {
            Assert.Empty(Dependents(beside));
        }

        Assert.True(_graph.Examined < 500, $"{_graph.Examined} looked at");
        Assert.Equal(500_000, Dependents("D60000").Length);
    }

    [Theory]
    [InlineData("$D$1:$F$60000")]
    [InlineData("$D1:$F1")]
    [InlineData("$D$1:$F1")]
    [InlineData("$D1:$F$60000")]
    [InlineData("$B$1:$B$60000")]
    [InlineData("$D$1:$XFD1")]
    public void AChainBesideTheTableItReadsIsFollowedInStepsThatCostTheSame(string table)
    {
        // Two formulas by turns, so that each row is a run of its own.
        const int Rows = 20_000;
        for (var row = 1; row < Rows; row++)
        {
            var at = new CellRef(row, 2);
            _graph.Add(new FormulaCells(Nth(0), 2, row, row), _trees.Of(Nth(0), at, $"C{row}+SUM({Filled(table, row)}){(row % 2 == 0 ? "" : "*2")}"));
        }

        Assert.Equal(Rows - 1, _graph.RunCount);
        var found = new List<FormulaCells>();
        for (var row = 0; row < Rows - 1; row++)
        {
            found.Clear();
            _graph.Dependents(Nth(0), new CellRange(new CellRef(row, 2), new CellRef(row, 2)), found);
            Assert.True(found.Count == 1 && found[0] == new FormulaCells(Nth(0), 2, row + 1, row + 1), $"after row {row}: {string.Join(' ', found)}");
        }

        // The 64 cells of a tile and a few more.
        Assert.True(_graph.Examined < 200L * Rows, $"{_graph.Examined / Rows} looked at in each step");
    }

    // The text of a reference of row 2 in the row below the given number of rows.
    private static string Filled(string table, int row) =>
        string.Join(':', table.Split(':').Select(end => end.EndsWith('1') && !end.Contains("$1", StringComparison.Ordinal) ? end[..^1] + (row + 1) : end));

    private static FormulaTree Tree(params Reference[] references) => new() { Root = OmittedNode.Instance, References = references };

    [Fact]
    public void RandomGraphsEqualABruteForceScan()
    {
        var random = new Random(4242);
        var seen = new Seen();
        for (var i = 0; i < 200; i++)
        {
            new RandomGraph(random, seen).Run(formulas: 300);
        }

        Assert.True(seen.Found > 100_000, $"{seen}");
        Assert.True(seen.Empty > 500, $"{seen}");
        Assert.True(seen.Splits > 500, $"{seen}");
        Assert.True(seen.Joins > 500, $"{seen}");
        Assert.True(seen.LeftTheSheet > 5_000, $"{seen}");
        Assert.True(seen.Reversed > 5_000, $"{seen}");
        Assert.True(seen.WrappedApart > 100, $"{seen}");
        Assert.True(seen.ManyRows > 5_000, $"{seen}");
        Assert.True(seen.ManyColumns > 5_000, $"{seen}");
        Assert.True(seen.OtherSheet > 5_000, $"{seen}");
    }

    [Fact]
    public void RunsAsLongAsASheetGiveTheVeryRowsThatRead()
    {
        var random = new Random(4242);
        var seen = new Seen();
        for (var i = 0; i < 2_000; i++)
        {
            new RandomGraph(random, seen).CompareLongRun();
        }

        Assert.True(seen.LongFound > 50_000, $"{seen}");
    }

    /// <summary>What the random graphs came across, so that a change of the generator cannot leave a shape out.</summary>
    private sealed record Seen
    {
        public long Found { get; set; }

        public long Empty { get; set; }

        public long Splits { get; set; }

        public long Joins { get; set; }

        public long LeftTheSheet { get; set; }

        public long Reversed { get; set; }

        public long WrappedApart { get; set; }

        public long ManyRows { get; set; }

        public long ManyColumns { get; set; }

        public long OtherSheet { get; set; }

        public long LongFound { get; set; }
    }

    private sealed class RandomGraph(Random random, Seen seen)
    {
        private const int Sheets = 3;

        private static readonly int[] s_rowCorners = [0, 60, 1_020, 1_024 * 64, 1_024 * 65, 300_000, 524_280, MaxRow - 30];
        private static readonly int[] s_columnCorners = [0, 0, 0, 60, 125, 8_190, MaxColumn - 5];

        private readonly FormulaGraph _graph = new();
        private readonly Dictionary<(int Sheet, int Col, int Row), FormulaTree> _cells = [];
        private readonly List<FormulaTree> _trees = [];
        private int _long = 1;

        public void Run(int formulas)
        {
            for (var i = 0; i < 40; i++)
            {
                _trees.Add(Tree([.. Enumerable.Range(0, random.Next(4)).Select(_ => RandomReference())]));
            }

            for (var i = 0; i < formulas; i++)
            {
                var before = _graph.RunCount;
                if (random.Next(4) == 0)
                {
                    RemoveSome();
                    seen.Splits += _graph.RunCount > before ? 1 : 0;
                }
                else
                {
                    AddSome();
                    seen.Joins += _graph.RunCount < before ? 1 : 0;
                }

                if (i % 30 == 29)
                {
                    Compare();
                }
            }
        }

        // Runs as long as a sheet are compared at their ends and at some rows between, since a scan of each would take too long.
        public void CompareLongRun()
        {
            var tree = Tree(RandomReference());
            var (from, to) = (random.Next(2) == 0 ? 0 : random.Next(CellRef.MaxRows), random.Next(2) == 0 ? MaxRow : random.Next(CellRef.MaxRows));
            var run = new FormulaCells(Nth(0), Column(), Math.Min(from, to), Math.Max(from, to));
            _graph.Remove(Nth(0), new CellRange(default, new CellRef(MaxRow, MaxColumn)));
            _graph.Add(run, tree);
            for (var i = 0; i < 10; i++)
            {
                var row = random.Next(2) == 0 ? Row() : random.Next(CellRef.MaxRows);
                var last = random.Next(2) == 0 ? row : random.Next(row, CellRef.MaxRows);
                var changed = new CellRange(new CellRef(row, random.Next(3)), new CellRef(last, MaxColumn));
                var found = new List<FormulaCells>();
                for (var sheet = 0; sheet < Sheets; sheet++)
                {
                    found.Clear();
                    _graph.Dependents(Nth(sheet), changed, found);
                    var rows = found.SelectMany(f => (int[])[f.FirstRow - 1, f.FirstRow, f.LastRow, f.LastRow + 1])
                        .Concat(Enumerable.Range(0, 20).Select(_ => random.Next(run.FirstRow, run.LastRow + 1)))
                        .Append(run.FirstRow)
                        .Append(run.LastRow);
                    foreach (var at in rows.Where(r => r >= run.FirstRow && r <= run.LastRow))
                    {
                        var reads = tree.References[0].TryResolve(Nth(0), new CellRef(at, run.Col), out var target, out var read)
                            && target == Nth(sheet) && read.First.Row <= last && read.Last.Row >= row && read.Last.Col >= changed.First.Col;
                        var times = found.Count(f => f.Sheet == Nth(0) && f.Col == run.Col && f.FirstRow <= at && f.LastRow >= at);
                        Assert.True(times == (reads ? 1 : 0), $"{tree.References[0]} of {run} for {sheet}!{changed}: row {at} {times} times");
                        seen.LongFound += times;
                    }
                }
            }
        }

        private int Row() => random.Next(3) == 0
            ? Math.Min(MaxRow, s_rowCorners[random.Next(s_rowCorners.Length)] + random.Next(31))
            : random.Next(40);

        private int Column() => Math.Min(MaxColumn, s_columnCorners[random.Next(s_columnCorners.Length)] + random.Next(6));

        private int Offset(int near, int far) => random.Next(5) switch
        {
            0 => random.Next(-far, far + 1),
            1 => 0,
            _ => random.Next(-near, near + 1),
        };

        private RefEnd End()
        {
            var (fixedRow, fixedColumn) = (random.Next(2) == 0, random.Next(2) == 0);
            return new RefEnd(fixedRow ? Row() : Offset(8, 70_000), fixedColumn ? Column() : Offset(4, 130), fixedRow, fixedColumn);
        }

        private Reference RandomReference()
        {
            var sheet = random.Next(3) == 0 ? Nth(random.Next(Sheets)) : SheetId.None;
            var first = End();
            var last = random.Next(3) == 0 ? first : End();
            switch (random.Next(10))
            {
                case 0:
                    (first, last) = (first with { Row = 0, FixedRow = true }, last with { Row = MaxRow, FixedRow = true });
                    break;
                case 1:
                    (first, last) = (first with { Col = 0, FixedColumn = true }, last with { Col = MaxColumn, FixedColumn = true });
                    break;
            }

            return new Reference(sheet, first, last) { Wraps = random.Next(5) == 0 };
        }

        private void AddSome()
        {
            var (sheet, col, row) = (random.Next(Sheets), Column(), Row());
            var tree = _trees[random.Next(_trees.Count)];

            // Now and then a formula that is there already goes on above or below, so that runs meet.
            if (random.Next(2) == 0 && _cells.Count > 0)
            {
                ((sheet, col, row), tree) = _cells.ElementAt(random.Next(Math.Min(_cells.Count, 200)));
                row = Math.Clamp(row + random.Next(-3, 4), 0, MaxRow);
            }

            var count = random.Next(20) == 0 && _long-- > 0 ? 2_500 : random.Next(1, 8);
            var last = Math.Min(MaxRow, row + count - 1);
            _graph.Add(new FormulaCells(Nth(sheet), col, row, last), tree);
            for (; row <= last; row++)
            {
                _cells[(sheet, col, row)] = tree;
            }
        }

        private void RemoveSome()
        {
            var sheet = random.Next(Sheets);
            var range = RandomRange(random.Next(40) == 0);
            if (random.Next(2) == 0 && _cells.Count > 0)
            {
                // One cell that has a formula, mostly in the middle of a run.
                (sheet, var col, var row) = _cells.Keys.ElementAt(random.Next(Math.Min(_cells.Count, 200)));
                range = new CellRange(new CellRef(row, col), new CellRef(row, col));
            }

            _graph.Remove(Nth(sheet), range);
            foreach (var cell in _cells.Keys.Where(c => c.Sheet == sheet && range.Contains(new CellRef(c.Row, c.Col))).ToList())
            {
                _cells.Remove(cell);
            }
        }

        private CellRange RandomRange(bool isLarge)
        {
            var (row, col) = (Row(), Column());
            if (!isLarge)
            {
                return new CellRange(
                    new CellRef(row, col),
                    new CellRef(Math.Min(MaxRow, row + (random.Next(3) * random.Next(6))), Math.Min(MaxColumn, col + (random.Next(3) * random.Next(3)))));
            }

            return random.Next(4) switch
            {
                0 => new CellRange(new CellRef(0, col), new CellRef(MaxRow, col)),
                1 => new CellRange(new CellRef(row, 0), new CellRef(row, MaxColumn)),
                2 => new CellRange(new CellRef(row, col), new CellRef(Math.Min(MaxRow, row + 80_000), Math.Min(MaxColumn, col + 90))),
                _ => new CellRange(new CellRef(0, 0), new CellRef(MaxRow, MaxColumn)),
            };
        }

        private void Compare()
        {
            Assert.Equal(_cells.Count(c => c.Key.Row == 0 || _cells.GetValueOrDefault((c.Key.Sheet, c.Key.Col, c.Key.Row - 1)) != c.Value), _graph.RunCount);

            var reads = Reads();
            var into = new List<FormulaCells>();
            for (var i = 0; i < 12; i++)
            {
                var (sheet, range) = (random.Next(Sheets), RandomRange(i > 8));

                into.Clear();
                _graph.Dependents(Nth(sheet), range, into);
                var expected = new Dictionary<(int, int, int), int>();
                foreach (var (cell, target, read) in reads)
                {
                    if (target == sheet && read.First.Row <= range.Last.Row && read.Last.Row >= range.First.Row
                        && read.First.Col <= range.Last.Col && read.Last.Col >= range.First.Col)
                    {
                        expected[cell] = expected.GetValueOrDefault(cell) + 1;
                    }
                }

                AssertSame(expected, into, $"dependents of {sheet}!{range}");
                seen.Found += expected.Count;
                seen.Empty += expected.Count == 0 ? 1 : 0;

                into.Clear();
                _graph.FormulasIn(Nth(sheet), range, into);
                AssertSame(
                    _cells.Keys.Where(c => c.Sheet == sheet && range.Contains(new CellRef(c.Row, c.Col))).ToDictionary(c => c, _ => 1),
                    into,
                    $"formulas in {sheet}!{range}");
                Assert.Same(_cells.GetValueOrDefault((sheet, range.First.Col, range.First.Row)), _graph.TreeAt(Nth(sheet), range.First));
            }
        }

        // Every formula cell with each range it reads, by the rule of the reference itself.
        private List<((int Sheet, int Col, int Row) Cell, int Target, CellRange Range)> Reads()
        {
            var reads = new List<((int, int, int), int, CellRange)>();
            foreach (var (cell, tree) in _cells)
            {
                foreach (var reference in tree.References)
                {
                    if (!reference.TryResolve(Nth(cell.Sheet), new CellRef(cell.Row, cell.Col), out var target, out var range))
                    {
                        seen.LeftTheSheet++;
                        continue;
                    }

                    reads.Add((cell, NumberOf(target), range));
                    seen.OtherSheet += target != Nth(cell.Sheet) ? 1 : 0;
                    seen.ManyRows += range.Last.Row - range.First.Row >= 64 * 1_024 ? 1 : 0;
                    seen.ManyColumns += range.Last.Col - range.First.Col >= 64 ? 1 : 0;
                    seen.Reversed += Row(reference.First, cell.Row) > Row(reference.Last, cell.Row) ? 1 : 0;
                    seen.WrappedApart += reference.Wraps && Row(reference.First, cell.Row) is < 0 or > MaxRow ? 1 : 0;
                }
            }

            return reads;
        }

        private static int Row(RefEnd end, int row) => end.FixedRow ? end.Row : row + end.Row;

        private static void AssertSame(Dictionary<(int, int, int), int> expected, List<FormulaCells> found, string what)
        {
            var actual = new Dictionary<(int, int, int), int>();
            foreach (var cells in found)
            {
                Assert.True(cells.FirstRow <= cells.LastRow, what);
                for (var row = cells.FirstRow; row <= cells.LastRow; row++)
                {
                    actual[(NumberOf(cells.Sheet), cells.Col, row)] = actual.GetValueOrDefault((NumberOf(cells.Sheet), cells.Col, row)) + 1;
                }
            }

            var missing = expected.Where(e => actual.GetValueOrDefault(e.Key) != e.Value).ToList();
            Assert.True(missing.Count == 0, $"{what}: {missing.Count} not as often as they are, the first {missing.FirstOrDefault()}");
            Assert.True(actual.Count == expected.Count, $"{what}: {actual.Count - expected.Count} too many");
        }
    }
}
