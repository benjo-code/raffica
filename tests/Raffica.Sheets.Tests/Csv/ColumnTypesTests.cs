using System.Diagnostics;
using System.Globalization;
using System.Text;
using Raffica.Sheets.Csv;
using Raffica.Sheets.Model;
using Raffica.Sheets.Tests.Support;
using Raffica.TestSupport;
using SheetsCorpus;
using Xunit;

namespace Raffica.Sheets.Tests.Csv;

[Collection(WallClockGroup.Name)]
public sealed class ColumnTypesTests : IDisposable
{
    private static readonly ColumnType[] s_types = [ColumnType.Text, ColumnType.Number, ColumnType.Date, ColumnType.Bool];

    private readonly CsvFixture _files = new();

    public void Dispose() => _files.Dispose();

    private static CsvRetype Set(CsvImport import, int column, ColumnType type) => ColumnTypes.Set(import, column, type, TestContext.Current.CancellationToken);

    private static CellStore Cells(CsvImport import) => import.Workbook.Sheets[0].Cells;

    /// <summary>The kinds and texts of the first cells of the first column below the header.</summary>
    private static (CellKind, string)[] Values(CsvImport import, int count) =>
        [.. Enumerable.Range(1, count).Select(row => (Cells(import).Get(row, 0).Kind, CsvFixture.Shown(import, row, 0)))];

    private CsvImport Numbers(int count)
    {
        var text = new StringBuilder("n\n");
        for (var i = 0; i < count; i++)
        {
            text.Append(CultureInfo.InvariantCulture, $"{(i + 0.5) / 2}\n");
        }

        return _files.ReadText(text.ToString());
    }

    [Theory]
    [InlineData('.')]
    [InlineData(',')]
    public void NumberToTextGivesTheWrittenText(char mark)
    {
        string[] written = ["1" + mark + "5", "2", "-3"];
        var import = _files.ReadText("n;x\n" + string.Concat(written.Select(w => w + ";\n")), new CsvOptions { DecimalMark = mark });
        Assert.Equal(ColumnType.Number, import.Columns[0].Type);

        var (changed, converted, left) = Set(import, 0, ColumnType.Text);

        Assert.Equal((3, 0), (converted, left));
        Assert.Equal(new CsvColumn(ColumnType.Text, DateStyle.None), changed.Columns[0]);
        Assert.Equal(written.Select(w => (CellKind.Text, w)), Values(changed, 3));
        Assert.Same(import.Workbook, changed.Workbook);

        // It would not print back, so it was text from the start.
        Assert.Equal(ColumnType.Text, _files.ReadText("n\n1.50\n").Columns[0].Type);
    }

    [Fact]
    public void TextToNumberLeavesWhatDoesNotPrintBack()
    {
        var import = _files.ReadText("n,m\n1,5\nx,6\n0443,7\n2.5,8\n");

        var (changed, converted, left) = Set(import, 0, ColumnType.Number);

        Assert.Equal((2, 2), (converted, left));
        Assert.Equal([new CsvColumn(ColumnType.Number, DateStyle.None), import.Columns[1]], changed.Columns);
        Assert.Equal([(CellKind.Number, "1"), (CellKind.Text, "x"), (CellKind.Text, "0443"), (CellKind.Number, "2.5")], Values(changed, 4));
        Assert.Equal(2.5, Cells(changed).Get(4, 0).Number);

        // The import that was given keeps its list, and the other column its cells.
        Assert.Equal(ColumnType.Text, import.Columns[0].Type);
        Assert.Equal(["2.5", "8"], CsvFixture.Row(changed, 4));
    }

    [Theory]
    [InlineData("generated-csv-german")]
    [InlineData("generated-csv-rules")]
    public void TypeAndBackIsLossless(string id)
    {
        var converted = ThroughAllTypesAndBack(Path.Combine(TestData.Root, "testdata", "sheets-corpus", id, id + ".csv"));

        Assert.Superset(new HashSet<ColumnType> { ColumnType.Text, ColumnType.Number, ColumnType.Date }, converted);
    }

    [Fact]
    public void LogicalValuesAreLosslessToo() =>
        Assert.Equal([ColumnType.Text, ColumnType.Bool], ThroughAllTypesAndBack(_files.Write("b,c\nTRUE,TRUE\ntrue,\nFALSE,FALSE\n")).Order());

    /// <summary>
    /// Gives every column all types in turn and makes it text again. The proof reads the file again with a reader of its own and compares every cell after each
    /// change. Gives the types a value was converted to.
    /// </summary>
    private static HashSet<ColumnType> ThroughAllTypesAndBack(string path)
    {
        var import = CsvFixture.Read(path);
        var converted = new HashSet<ColumnType>();
        for (var col = 0; col < import.Columns.Count; col++)
        {
            var values = Enumerable.Range(1, Cells(import).RowCount - 1).Count(row => Cells(import).Contains(row, col));
            foreach (var type in s_types.Concat(s_types.Reverse()))
            {
                var retype = Set(import, col, type);
                import = retype.Import;

                Assert.Equal(values, retype.Converted + retype.LeftAsText);
                Assert.Null(CsvProof.Check(path, import));
                if (retype.Converted > 0)
                {
                    converted.Add(type);
                }
            }

            Assert.Equal(ColumnType.Text, import.Columns[col].Type);
            Assert.All(Enumerable.Range(0, Cells(import).RowCount), row => Assert.True(Cells(import).Get(row, col).Kind is CellKind.Text or CellKind.Empty));
        }

        return converted;
    }

    [Fact]
    public void DatesTakeTheStyleThatFitsMoreCells()
    {
        var import = _files.ReadText("d\n14.03.2026\n15.03.2026\n2026-03-16\n");

        var (german, converted, left) = Set(import, 0, ColumnType.Date);

        Assert.Equal((2, 1), (converted, left));
        Assert.Equal(new CsvColumn(ColumnType.Date, DateStyle.German), german.Columns[0]);
        Assert.Equal([(CellKind.Number, "14.03.2026"), (CellKind.Number, "15.03.2026"), (CellKind.Text, "2026-03-16")], Values(german, 3));
        Assert.Equal(46095, Cells(german).Get(1, 0).Number);

        // As many of both, and none of any.
        Assert.Equal(DateStyle.Iso, Set(_files.ReadText("d\n14.03.2026\n2026-03-16\n"), 0, ColumnType.Date).Import.Columns[0].Style);
        Assert.Equal(DateStyle.Iso, Set(_files.ReadText("d\nx\n"), 0, ColumnType.Date).Import.Columns[0].Style);
    }

    [Fact]
    public void ADateColumnGetsAndLosesTheStyleOfAnImportedOne()
    {
        var import = _files.ReadText("a,b,c\n2026-03-14,x,14.03.2026\nx,y,15.03.2026\n");
        var (workbook, sheet) = (import.Workbook, import.Workbook.Sheets[0]);
        var formats = workbook.Styles.CellFormats.Count;
        string? CodeOf(int style) => workbook.Styles.NumberFormats.GetValueOrDefault(workbook.Styles.CellFormats[style].NumberFormatId);

        var dates = Set(import, 0, ColumnType.Date).Import;

        Assert.Equal(["yyyy-mm-dd", null, "dd.mm.yyyy"], Enumerable.Range(0, 3).Select(sheet.ColumnStyle).Select(CodeOf));
        Assert.Equal((0, sheet.ColumnStyle(0), 0), (sheet.Cells.Style(0, 0), sheet.Cells.Style(1, 0), sheet.Cells.Style(2, 0)));
        Assert.Equal([0, 2], sheet.Columns.Select(c => c.Min));

        var texts = Set(Set(dates, 0, ColumnType.Text).Import, 2, ColumnType.Text).Import;

        Assert.Empty(sheet.Columns);
        Assert.Equal((0, 0), (sheet.Cells.Style(1, 0), sheet.Cells.Style(1, 2)));
        Assert.Equal(["2026-03-14", "x", "14.03.2026"], CsvFixture.Row(texts, 1));
        Assert.Equal(formats, workbook.Styles.CellFormats.Count);
    }

    [Fact]
    public void LogicalValuesAreConverted()
    {
        var (changed, converted, left) = Set(_files.ReadText("b\nTRUE\nfalse\nFALSE\n"), 0, ColumnType.Bool);

        Assert.Equal((2, 1), (converted, left));
        Assert.Equal([(CellKind.Bool, "TRUE"), (CellKind.Text, "false"), (CellKind.Bool, "FALSE")], Values(changed, 3));
    }

    [Fact]
    public void TheHeaderIsNeverConverted()
    {
        var import = _files.ReadText("2026\n1\n2\n");
        foreach (var type in s_types.Append(ColumnType.Number))
        {
            import = Set(import, 0, type).Import;

            Assert.Equal((CellKind.Text, "2026", 0), (Cells(import).Get(0, 0).Kind, Cells(import).Get(0, 0).Text, Cells(import).Style(0, 0)));
        }

        Assert.Equal([(CellKind.Number, "1"), (CellKind.Number, "2")], Values(import, 2));
    }

    [Fact]
    public void AColumnWithoutValuesTakesTheType()
    {
        var import = _files.ReadText("a,b,\n1,,\n");

        for (var col = 1; col < 3; col++)
        {
            var (changed, converted, left) = Set(import, col, ColumnType.Date);

            Assert.Equal((0, 0), (converted, left));
            Assert.Equal(new CsvColumn(ColumnType.Date, DateStyle.Iso), changed.Columns[col]);
            Assert.Equal(["a", "b", ""], CsvFixture.Row(changed, 0));
            import = changed;
        }
    }

    [Fact]
    public void ACancelledChangeLeavesTheColumnAsItWas()
    {
        const int Rows = 5000;
        var import = Numbers(Rows);
        var (cells, texts) = (Cells(import), import.Workbook.Strings.Count);
        var revision = cells.Revision;
        using var early = new CancellationTokenSource();
        early.Cancel();

        Assert.ThrowsAny<OperationCanceledException>(() => ColumnTypes.Set(import, 0, ColumnType.Text, early.Token));
        AssertIsAsItWas();

        // In the middle of the work and before the last of the five blocks.
        foreach (var at in new[] { 2, 4 })
        {
            using var late = new CancellationTokenSource();
            Action<int> cancel = block =>
            {
                if (block == at)
                {
                    late.Cancel();
                }
            };
            Assert.ThrowsAny<OperationCanceledException>(() => ColumnTypes.Set(import, 0, ColumnType.Text, cancel, late.Token));
            Assert.Equal(texts + (at * 1024) - 1, import.Workbook.Strings.Count);
            AssertIsAsItWas();
        }

        // The import is still the one of the workbook.
        Assert.Equal(Rows, Set(import, 0, ColumnType.Text).Converted);

        void AssertIsAsItWas()
        {
            Assert.Equal((revision, ColumnType.Number), (cells.Revision, import.Columns[0].Type));
            Assert.All(Enumerable.Range(1, Rows), row => Assert.Equal((row - 0.5) / 2, cells.Get(row, 0).Number));
        }
    }

    // Its list of columns would read the day 46095 as a number.
    [Fact]
    public void AnImportFromBeforeAChangeIsRefused()
    {
        var import = _files.ReadText("d\n14.03.2026\n15\n");
        var numbers = Set(import, 0, ColumnType.Number).Import;
        var dates = Set(numbers, 0, ColumnType.Date).Import;
        var revision = Cells(dates).Revision;

        // One with another type of values, and one with text over values.
        Assert.Throws<InvalidOperationException>(() => Set(numbers, 0, ColumnType.Text));
        Assert.Throws<InvalidOperationException>(() => Set(import, 0, ColumnType.Text));

        Assert.Equal(revision, Cells(dates).Revision);
        Assert.Equal([(CellKind.Text, "14.03.2026"), (CellKind.Text, "15")], Values(Set(dates, 0, ColumnType.Text).Import, 2));
    }

    [Fact]
    public void ASnapshotFromBeforeStaysAsItWas()
    {
        var import = _files.ReadText("n\n" + string.Concat(Enumerable.Repeat("1\n2.5\n", 1500)));
        var cells = Cells(import);
        var numbers = cells.Snapshot();

        var texts = Set(import, 0, ColumnType.Text).Import;
        var after = cells.Snapshot();
        Set(texts, 0, ColumnType.Number);

        Assert.NotEqual(numbers.Revision, after.Revision);
        foreach (var row in new[] { 1, 1025, 2999 })
        {
            Assert.Equal((CellKind.Number, 1.0), (numbers.Get(row, 0).Kind, numbers.Get(row, 0).Number));
            Assert.Equal((CellKind.Text, "1"), (after.Get(row, 0).Kind, after.Get(row, 0).Text));
            Assert.Equal((CellKind.Number, 1.0), (cells.Get(row, 0).Kind, cells.Get(row, 0).Number));
        }

        // An edit afterwards does not reach a snapshot either.
        var last = cells.Snapshot();
        import.Workbook.Sheets[0].SetValue(new CellRef(1, 0), CellValue.Num(7));
        Assert.Equal((1.0, 7.0), (last.Get(1, 0).Number, cells.Get(1, 0).Number));
    }

    [Fact]
    public void TheWorkbookStaysClean()
    {
        var import = _files.ReadText("d\n14.03.2026\nx\n");
        var (workbook, sheet) = (import.Workbook, import.Workbook.Sheets[0]);
        var (styles, revision) = (workbook.Styles.Revision, sheet.Cells.Revision);

        import = Set(import, 0, ColumnType.Date).Import;
        Set(import, 0, ColumnType.Text);

        Assert.False(workbook.IsDirty || workbook.ChangedCells || workbook.Styles.IsDirty || sheet.IsDirty || sheet.FormulasChanged);
        Assert.Equal((styles, revision + 2), (workbook.Styles.Revision, sheet.Cells.Revision));
    }

    [Fact]
    public void ATextThatComesBackIsNotKeptTwice()
    {
        var import = Numbers(3000);
        import = Set(import, 0, ColumnType.Text).Import;
        var texts = import.Workbook.Strings.Count;

        import = Set(import, 0, ColumnType.Number).Import;
        Set(import, 0, ColumnType.Text);

        Assert.Equal(texts, import.Workbook.Strings.Count);
    }

    [Fact]
    public void ATypeIsAskedOfTextsWithoutAStringForEach()
    {
        const int Rows = 100_000;
        var text = new StringBuilder("n\n");
        for (var i = 0; i < Rows; i++)
        {
            text.Append(CultureInfo.InvariantCulture, $"text {i}\n");
        }

        var import = _files.ReadText(text.ToString());

        // Dates, so that the pass that finds their style runs too.
        var before = GC.GetAllocatedBytesForCurrentThread();
        var retype = Set(import, 0, ColumnType.Date);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Equal((0, Rows), (retype.Converted, retype.LeftAsText));

        // The new blocks of the column; a string for each text would add about 7 times as much.
        Assert.InRange(allocated, 0, 4 * 1024 * 1024);
    }

    [Fact]
    public void WhatCannotBeChangedIsRefused()
    {
        var import = _files.ReadText("n\n1\n2\n");

        Assert.Throws<ArgumentOutOfRangeException>(() => Set(import, -1, ColumnType.Text));
        Assert.Throws<ArgumentOutOfRangeException>(() => Set(import, 1, ColumnType.Text));
        Assert.Throws<ArgumentOutOfRangeException>(() => Set(import, 0, ColumnType.Empty));
        Assert.Throws<ArgumentOutOfRangeException>(() => Set(import, 0, (ColumnType)9));

        using var file = CsvFile.Open(_files.Write("n\n1\n2\n"), new CsvOptions(FirstRows: 1));
        var first = file.ReadFirstScreen();
        Assert.False(first.Complete);
        Assert.Throws<InvalidOperationException>(() => Set(first, 0, ColumnType.Text));

        // The list of columns says nothing of a cell that was edited, not even after a save.
        import.Workbook.Sheets[0].SetValue(new CellRef(1, 0), CellValue.Bool(true));
        Assert.Throws<InvalidOperationException>(() => Set(import, 0, ColumnType.Text));
        import.Workbook.MarkClean();
        Assert.Throws<InvalidOperationException>(() => Set(import, 0, ColumnType.Text));
    }

    [Fact]
    public void AMillionRowsChangeTypeInUnderThreeSeconds()
    {
        var import = Numbers(1_000_000);
        foreach (var type in new[] { ColumnType.Text, ColumnType.Number, ColumnType.Date })
        {
            var best = long.MaxValue;
            for (var run = 0; run < 3; run++)
            {
                var watch = Stopwatch.StartNew();
                var retype = Set(import, 0, type);
                watch.Stop();

                Assert.Equal(1_000_000, retype.Converted + retype.LeftAsText);
                best = Math.Min(best, watch.ElapsedMilliseconds);
                if (run < 2)
                {
                    // Back to what it was, so that every run does the same work.
                    import = Set(retype.Import, 0, type == ColumnType.Number ? ColumnType.Text : ColumnType.Number).Import;
                }
                else
                {
                    import = retype.Import;
                }
            }

            TestContext.Current.TestOutputHelper?.WriteLine($"{type}: {best} ms");
            Assert.InRange(best, 0, 3000);
        }
    }
}
