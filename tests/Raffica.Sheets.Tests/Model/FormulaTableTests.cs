using System.Globalization;
using System.Runtime.CompilerServices;
using Raffica.Sheets.Model;
using Xunit;

namespace Raffica.Sheets.Tests.Model;

/// <summary>The formulas of a sheet let go of what nothing refers to any more, and of nothing else.</summary>
public sealed class FormulaTableTests
{
    private const int Chunk = FormulaTable.ChunkSize;

    private static Worksheet Sheet() => Book().Sheets[0];

    private static Workbook Book()
    {
        var workbook = new Workbook();
        workbook.AddSheet("Sheet1").IsLoaded = true;
        return workbook;
    }

    private static CellRef Place(int id) => new(id, 3);

    private static string Text(int id) => "A" + (id + 1).ToString(CultureInfo.InvariantCulture) + "*2";

    private static FormulaTable Filled(Worksheet sheet, int count)
    {
        for (var id = sheet.Formulas.Count; id < count; id++)
        {
            Assert.Equal(id, sheet.Formulas.Add(new CellFormula(FormulaKind.Normal, Text(id), Place(id), null, [])));
        }

        return sheet.Formulas;
    }

    private static void AssertWhole(Func<int, string?> textOf, IEnumerable<int> ids) => Assert.All(ids, id => Assert.Equal(Text(id), textOf(id)));

    [Fact]
    public void OnlyWholeChunksWithoutAnyUseAreLetGoOf()
    {
        var table = Filled(Sheet(), (4 * Chunk) + 7);

        // One formula at each end of a chunk is enough to keep it. The last chunk takes the next formulas.
        var kept = new HashSet<int> { Chunk, (4 * Chunk) - 1 };
        Assert.Equal(2 * Chunk, table.Release(kept.Contains));

        AssertWhole(id => table[id].Text, [.. Enumerable.Range(Chunk, Chunk), .. Enumerable.Range(3 * Chunk, Chunk + 7)]);
        Assert.All((int[])[0, Chunk - 1, 2 * Chunk, (3 * Chunk) - 1], id =>
        {
            Assert.Throws<InvalidOperationException>(() => table[id]);
            Assert.Throws<InvalidOperationException>(() => table.TextAt(id, Place(id)));
            Assert.Throws<InvalidOperationException>(() => table.SetAnchor(id, new CellRef(1, 1)));
        });

        // Ids go on where they were, and what is gone is not counted again.
        Assert.Equal((4 * Chunk) + 7, table.Count);
        Assert.Equal(0, table.Release(kept.Contains));
        Assert.Equal((4 * Chunk) + 7, table.Add(new CellFormula(FormulaKind.Normal, Text((4 * Chunk) + 7), Place((4 * Chunk) + 7), null, [])));
        Assert.Equal(Text((4 * Chunk) + 7), table[(4 * Chunk) + 7].Text);
    }

    [Fact]
    public void AQuestionThatFailsLetsGoOfNothing()
    {
        var table = Filled(Sheet(), 3 * Chunk);
        Assert.Throws<ArgumentException>(() => table.Release(id => id >= Chunk ? throw new ArgumentException("A fault.") : false));
        AssertWhole(id => table[id].Text, Enumerable.Range(0, 3 * Chunk));
    }

    [Fact]
    public void WhatIsLetGoOfIsGivenBack()
    {
        var table = Sheet().Formulas;
        var text = Fill(table);
        Assert.Equal(Chunk, table.Release(id => id >= Chunk));
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        Assert.False(text.IsAlive, "Something goes on to hold the formulas.");
        GC.KeepAlive(table);

        // Not in the test itself, where a local would hold it.
        [MethodImpl(MethodImplOptions.NoInlining)]
        static WeakReference Fill(FormulaTable table)
        {
            var first = new string('1', 3);
            for (var id = 0; id < 2 * Chunk; id++)
            {
                table.Add(new CellFormula(FormulaKind.Normal, id == 0 ? first : "1", Place(id), null, []));
            }

            // The table keeps its last snapshot for the next one that asks.
            table.Snapshot();
            return new WeakReference(first);
        }
    }

    /// <summary>The UI thread reads the first and another thread writes the second one to a file while the table lets go of the formulas.</summary>
    [Fact]
    public void ASnapshotAndAFrozenWorkbookStayWhole()
    {
        var workbook = Book();
        var sheet = workbook.Sheets[0];
        var table = Filled(sheet, (3 * Chunk) + 5);
        for (var id = 0; id < table.Count; id++)
        {
            sheet.Cells.SetFormula(id, 3, id);
        }

        var (snapshot, frozen) = (table.Snapshot(), workbook.Freeze());
        var every = Enumerable.Range(0, table.Count).ToList();
        Assert.Equal(2 * Chunk, table.Release(id => id is >= Chunk and < 2 * Chunk));

        // What comes after it is not for them either.
        table.SetAnchor(Chunk, new CellRef(9, 9));
        table.Add(new CellFormula(FormulaKind.Normal, "1", new CellRef(0, 0), null, []));
        var after = table.Snapshot();

        AssertWhole(id => snapshot.TextAt(id, Place(id)), every);
        AssertWhole(id => frozen.Sheets[0].Formulas[id].Text, every);
        AssertWhole(id => frozen.Sheets[0].FormulaText(Place(id)), every);
        Assert.Equal((every.Count, every.Count, Place(Chunk)), (snapshot.Count, frozen.Sheets[0].Formulas.Count, frozen.Sheets[0].Formulas[Chunk].Anchor));

        // The table that comes after it says that it has none, and the frozen one lets go of its own without a word to the others.
        Assert.Equal((null, Text(Chunk), Text(3 * Chunk)), (after.TextAt(0, Place(0)), after.TextAt(Chunk, Place(Chunk)), after.TextAt(3 * Chunk, Place(3 * Chunk))));
        Assert.Equal(3 * Chunk, frozen.Sheets[0].Formulas.Release(_ => false));
        AssertWhole(id => snapshot.TextAt(id, Place(id)), every);
        AssertWhole(id => table[id].Text, Enumerable.Range(Chunk, Chunk));
    }

    [Fact]
    public void AFrozenTableOfOneWithGapsHasTheSameGaps()
    {
        var workbook = Book();
        var table = Filled(workbook.Sheets[0], 3 * Chunk);
        table.Release(id => id >= Chunk);
        var frozen = workbook.Freeze().Sheets[0].Formulas;
        Assert.Throws<InvalidOperationException>(() => frozen[0]);
        AssertWhole(id => frozen[id].Text, Enumerable.Range(Chunk, 2 * Chunk));
        Assert.Equal(3 * Chunk, frozen.Add(new CellFormula(FormulaKind.Normal, "1", new CellRef(0, 0), null, [])));
        Assert.Equal(3 * Chunk, table.Count);

        // A reader lets go of the texts of all that are there.
        table.DropPlain();
        Assert.Null(table[Chunk].Text);
        Assert.Equal(Text(Chunk), frozen[Chunk].Text);
    }

    [Fact]
    public void ArrayFormulasOfAChunkThatIsGoneAreNotLookedFor()
    {
        var table = Filled(Sheet(), Chunk - 1);
        var first = table.Add(new CellFormula(FormulaKind.Array, "A1:A2", new CellRef(0, 0), new CellRange(new CellRef(0, 0), new CellRef(1, 0)), []));
        var second = table.Add(new CellFormula(FormulaKind.Array, "A1:A2", new CellRef(4, 0), new CellRange(new CellRef(4, 0), new CellRef(5, 0)), []));
        Assert.Equal([first, second], table.Ranged);
        Assert.Equal(Chunk, table.Release(id => id == second));
        Assert.Equal([second], table.Ranged);
    }

    /// <summary>Released ids are not given again, so a sheet can run out of them after very many shifts. What was added until then can still be taken back.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(500)]
    [InlineData(Chunk)]
    [InlineData(Chunk + 1)]
    public void TheLastIdsCanBeTakenBack(int left)
    {
        var table = Filled(Sheet(), 10);
        table.SkipTo(FormulaTable.MaxCount - left);
        for (var i = 0; i < left; i++)
        {
            table.Add(new CellFormula(FormulaKind.Normal, "1", default, null, []));
        }

        Assert.Throws<NoFormulaIdException>(() => table.Add(new CellFormula(FormulaKind.Normal, "1", default, null, [])));
        Assert.Equal(FormulaTable.MaxCount, table.Count);
        table.TrimTo(FormulaTable.MaxCount - left);
        Assert.Equal(FormulaTable.MaxCount - left, table.Count);
        AssertWhole(id => table[id].Text, Enumerable.Range(0, 10));
    }

    /// <summary>An edit that is taken back gives its ids back, also when formulas before it were let go of.</summary>
    [Theory]
    [InlineData(2 * Chunk)]
    [InlineData((2 * Chunk) + 100)]
    public void TheIdsOfAnUndoneEditAreGivenAgain(int count)
    {
        var sheet = Sheet();
        var table = Filled(sheet, count);
        Assert.Equal(Chunk, table.Release(id => id >= Chunk));
        var snapshot = table.Snapshot();

        var state = sheet.Capture();
        for (var i = 0; i < 2 * Chunk; i++)
        {
            sheet.PutFormula(new CellRef(i, 5), "1");
        }

        state.Shrink();
        state.Revert();
        Assert.Equal(count, table.Count);
        Assert.Equal(count, table.Add(new CellFormula(FormulaKind.Normal, Text(count), Place(count), null, [])));
        AssertWhole(id => table[id].Text, Enumerable.Range(Chunk, count + 1 - Chunk));
        AssertWhole(id => snapshot.TextAt(id, Place(id)), Enumerable.Range(Chunk, count - Chunk));
        Assert.Null(snapshot.TextAt(count, Place(count)));
        Assert.Throws<InvalidOperationException>(() => table[0]);
    }
}
