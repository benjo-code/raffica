using Raffica.Sheets.Editing;
using Raffica.Sheets.Model;
using Raffica.Sheets.Tests.Support;
using Raffica.Sheets.Xlsx;
using Xunit;
using static Raffica.Sheets.Tests.Editing.EditBook;

namespace Raffica.Sheets.Tests.Editing;

/// <summary>A save between an edit and its undo: every edited workbook can be saved, and the history does not depend on what a save does to the workbook.</summary>
public sealed class EditAndSaveTests
{
    private static readonly Dictionary<string, Func<EditBook, EditOutcome>> s_edits = new(StringComparer.Ordinal)
    {
        ["value"] = book => book.Set("C1", 99),
        ["value over a formula"] = book => book.Set("A3", 1),
        ["value over an extra"] = book => book.Set("C5", 1),
        ["values that empty cells"] = book => book.Set("A1", null, null, null, null, null),
        ["formula"] = book => book.Formula("C9", "C1+1"),
        ["formula in a styled row"] = book => book.Formula("J2", "C1+1"),
        ["contents"] = book => book.Clear("A1:C2"),
        ["contents of the sheet"] = book => book.Clear("M1:N9") is { IsDone: true } done ? done : book.Clear("A3:F9"),
        ["contents of rows"] = book => book.Editor.Clear(Nth(0), Rows("A2:A6"), ClearWhat.Contents),
        ["contents of columns"] = book => book.Editor.Clear(Nth(0), Columns("C1:F1"), ClearWhat.Contents),
        ["formats"] = book => book.Clear("A1:H5", ClearWhat.Formats) is { IsDone: true } done ? done : book.Clear("A1:F5", ClearWhat.Formats),
        ["formats of columns"] = book => book.Editor.Clear(Nth(0), Columns("C1:D1"), ClearWhat.Formats),
        ["formats of rows"] = book => book.Editor.Clear(Nth(0), Rows("A5"), ClearWhat.Formats) is { IsDone: true } done ? done : book.Editor.Clear(Nth(0), Columns("A1:F1"), ClearWhat.Formats),
        ["all"] = book => book.Clear("A3:F9", ClearWhat.All),
        ["all of columns"] = book => book.Editor.Clear(Nth(0), Columns("A1:F1"), ClearWhat.All),
        ["style"] = book => book.Style("A1:F9", 2),
        ["default style"] = book => book.Style("A1:F9", 0),
        ["style of a column"] = book => book.Editor.SetStyle(Nth(0), Columns("C1"), 2),
        ["same style of a column"] = book => book.Editor.SetStyle(Nth(0), Columns("C1:E1"), 1),
        ["default style of a column"] = book => book.Editor.SetStyle(Nth(0), Columns("C1"), 0),
        ["style of a row"] = book => book.Editor.SetStyle(Nth(0), Rows("A5"), 1),
        ["style of rows"] = book => book.Editor.SetStyle(Nth(0), Rows("A1:A6"), 2),
        ["default style of rows"] = book => book.Editor.SetStyle(Nth(0), Rows("A2:A6"), 0),
        ["style of the sheet"] = book => book.Editor.SetStyle(Nth(0), new CellRange(default, new CellRef(CellRef.MaxRows - 1, CellRef.MaxColumns - 1)), 1),
        ["default style of the sheet"] = book => book.Editor.SetStyle(Nth(0), new CellRange(default, new CellRef(CellRef.MaxRows - 1, CellRef.MaxColumns - 1)), 0),
    };

    // Each leaves a cell with the default style where neither its row nor its column has another one any more.
    private static readonly Dictionary<string, (string Cell, Action<EditBook> Before, Func<EditBook, EditOutcome> Edit)> s_blanks = new(StringComparer.Ordinal)
    {
        ["style of a column"] = ("T3", Column, book => book.Editor.SetStyle(Nth(0), Columns("T1"), 0)),
        ["formats of a column"] = ("T3", Column, book => book.Editor.Clear(Nth(0), Columns("T1"), ClearWhat.Formats)),
        ["all of a column"] = ("T3", Column, book => book.Editor.Clear(Nth(0), Columns("S1:U1"), ClearWhat.All)),
        ["style of a row"] = ("T30", Row, book => book.Editor.SetStyle(Nth(0), Rows("A30"), 0)),
        ["formats of a row"] = ("T30", Row, book => book.Editor.Clear(Nth(0), Rows("A30"), ClearWhat.Formats)),
        ["all of a row"] = ("T30", Row, book => book.Editor.Clear(Nth(0), Rows("A29:A31"), ClearWhat.All)),
        ["style of the sheet"] = ("T3", Column, book => book.Editor.SetStyle(Nth(0), new CellRange(default, new CellRef(CellRef.MaxRows - 1, CellRef.MaxColumns - 1)), 0)),
        ["contents after the style"] = ("T3", book =>
        {
            Column(book);
            Done(book.Set("T3", 5));
            Done(book.Editor.SetStyle(Nth(0), Columns("T1"), 0));
        }, book => book.Clear("T3")),
    };

    public static TheoryData<string> Edits() => [.. s_edits.Keys];

    public static TheoryData<string> Blanks() => [.. s_blanks.Keys];

    [Theory]
    [MemberData(nameof(Edits))]
    public async Task EveryEditCanBeSavedAndUndoneAfterIt(string edit)
    {
        using var folder = new TempFolder();
        using var original = FullFile();
        using var file = FullFile();
        var book = new EditBook(file.Workbook);

        Done(s_edits[edit](book));
        await SaveAndCompare(file, folder);

        // The undo leads to the file as it was, and once more after another save.
        for (var i = 0; i < 2; i++)
        {
            Done(book.Editor.Undo());
            AssertRestored(original, file);
            await SaveAndCompare(file, folder);
            Done(book.Editor.Redo());
            await SaveAndCompare(file, folder);
        }
    }

    [Theory]
    [MemberData(nameof(Blanks))]
    public async Task ASaveTakesNoCellFromTheHistory(string edit)
    {
        using var folder = new TempFolder();
        using var file = FullFile();
        var book = new EditBook(file.Workbook);
        var (cell, before, make) = s_blanks[edit];
        before(book);
        Done(make(book));
        await SaveAndCompare(file, folder);

        var shown = new List<int>();
        while (book.Editor.Undo().IsDone)
        {
            shown.Add(book.StyleOf(cell));
        }

        // The default style until the edit that gave it is undone.
        Assert.Equal([.. Enumerable.Repeat(0, shown.Count - 2), 1, 0], shown);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    [InlineData(8)]
    public async Task EditsWithSavesBetweenThemUndoToTheOriginal(int seed)
    {
        using var folder = new TempFolder();
        using var original = FullFile();
        using var file = FullFile();
        var (book, random, saves) = (new EditBook(file.Workbook), new Random(seed), 0);
        for (var i = 0; i < 60; i++)
        {
            var at = new CellRef(random.Next(7), random.Next(9));
            var range = new CellRange(at, new CellRef(at.Row + random.Next(3), at.Col + random.Next(3)));
            var columns = new CellRange(range.First with { Row = 0 }, range.Last with { Row = CellRef.MaxRows - 1 });
            var rows = new CellRange(range.First with { Col = 0 }, range.Last with { Col = CellRef.MaxColumns - 1 });
            var area = random.Next(3) switch { 0 => range, 1 => columns, _ => rows };
            _ = random.Next(8) switch
            {
                0 => book.Editor.SetValues(Nth(0), at, EditBook.Row(random.Next(9), null, "t")),
                1 => book.Editor.SetFormula(Nth(0), at, "K2+1"),
                2 => book.Editor.Clear(Nth(0), area, ClearWhat.Contents),
                3 => book.Editor.Clear(Nth(0), area, ClearWhat.Formats),
                4 => book.Editor.Clear(Nth(0), area, ClearWhat.All),
                5 => book.Editor.Undo(),
                _ => book.Editor.SetStyle(Nth(0), area, random.Next(3)),
            };
            if (random.Next(6) == 0)
            {
                await SaveAndCompare(file, folder);
                saves++;
            }
        }

        Assert.InRange(book.Editor.HistorySteps, 10, 60);
        Assert.InRange(saves, 3, 60);
        while (book.Editor.Undo().IsDone)
        {
        }

        AssertRestored(original, file);
        await SaveAndCompare(file, folder);
    }

    private static void Column(EditBook book)
    {
        Done(book.Editor.SetStyle(Nth(0), Columns("T1"), 1));
        Done(book.Style("T3", 0));
    }

    private static void Row(EditBook book)
    {
        Done(book.Editor.SetStyle(Nth(0), Rows("A30"), 1));
        Done(book.Style("T30", 0));
    }

    // A save after a change lets Excel calculate, and that stays asked for.
    private static void AssertRestored(XlsxFile original, XlsxFile file)
    {
        file.Workbook.Calc = original.Workbook.Calc;
        AssertSame(original.Workbook, file.Workbook);
    }

    private static async Task SaveAndCompare(XlsxFile file, TempFolder folder)
    {
        var path = Path.Combine(folder.Path, "book.xlsx");
        await file.SaveAsync(path, new XlsxSaveOptions(CachedValues: CachedValues.NotCurrent), TestContext.Current.CancellationToken);
        using var saved = XlsxFile.Open(path);
        saved.ReadAll(TestContext.Current.CancellationToken);
        AssertSame(file.Workbook, saved.Workbook);
    }
}
