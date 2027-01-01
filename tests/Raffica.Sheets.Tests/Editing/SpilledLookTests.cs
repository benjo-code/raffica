using Raffica.Sheets.Editing;
using Raffica.Sheets.Model;
using Raffica.Sheets.Tests.Engine.Support;
using Raffica.Sheets.Tests.Support;
using Xunit;
using static Raffica.Sheets.Tests.Editing.EditBook;

namespace Raffica.Sheets.Tests.Editing;

/// <summary>
/// A result that spills into a cell that was not there gets the style of the row or column there. The history does not know it, and an undo has to leave the look of before.
/// </summary>
public sealed class SpilledLookTests
{
    private static readonly ShiftKind[] s_inserts = [ShiftKind.InsertRows, ShiftKind.InsertColumns, ShiftKind.InsertCellsDown, ShiftKind.InsertCellsRight];
    private static readonly ShiftKind[] s_deletes = [ShiftKind.DeleteRows, ShiftKind.DeleteColumns, ShiftKind.DeleteCellsUp, ShiftKind.DeleteCellsLeft];

    // Column D is red.
    [Theory]
    [InlineData("=SEQUENCE(1,3)", null, "delete C")]
    [InlineData("=SEQUENCE(1,3)", null, "delete B")]
    [InlineData("=SEQUENCE(1,3)", "B1", "delete B")]
    [InlineData("=SEQUENCE(1,3)", "C1", "delete C")]
    [InlineData("=SEQUENCE(1,3)", null, "insert B")]
    [InlineData("=SEQUENCE(1,5)", null, "delete C")]
    [InlineData("=SEQUENCE(1,5)", "C1", "delete C")]
    [InlineData("=SEQUENCE(1,5)", "B1", "clear B1")]
    [InlineData("=SEQUENCE(1,E9)", null, "set E9")]
    public void AnUndoAfterASpillLeavesTheLookOfBefore(string formula, string? blocked, string edit)
    {
        var calculated = Styled(new CalculatedBook().FillDynamic("A1", formula).Fill("E9", 1), blocked);
        calculated.Workbook.Sheets[0].Columns.Add(new ColumnInfo(3, 3, 12, true, false, Red, []));
        var book = Calculated(calculated);

        AssertLooksGoBack(book, () => edit.Split(' ') switch
        {
            ["delete", var column] => book.Editor.Delete(Nth(0), Range(column + "1"), ShiftKind.DeleteColumns),
            ["insert", var column] => book.Editor.Insert(Nth(0), Range(column + "1"), ShiftKind.InsertColumns),
            ["clear", var cell] => book.Clear(cell),
            [_, var cell] => book.Set(cell, 6),
            _ => throw new ArgumentException("No edit.", nameof(edit)),
        });
    }

    // Row 4 is red, and row 5 has a height of its own.
    [Theory]
    [InlineData(null, 3)]
    [InlineData(null, 2)]
    [InlineData("A3", 3)]
    public void SoDoesTheUndoOfDeletedRows(string? blocked, int row)
    {
        var calculated = Styled(new CalculatedBook().FillDynamic("A1", "=SEQUENCE(3)"), blocked);
        calculated.Workbook.Sheets[0].SetRow(3, new RowInfo(null, false, false, Red, 0, false, []));
        calculated.Workbook.Sheets[0].SetRow(4, new RowInfo(30, true, false, null, 0, false, []));
        var book = Calculated(calculated);
        AssertLooksGoBack(book, () => book.Editor.Delete(Nth(0), Range("A" + row), ShiftKind.DeleteRows));
    }

    // Two steps back before anything is calculated: the result is still there when the column gets its style back.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AColumnFormattedUnderALaterSpillGetsItsOldLookBack(bool isCalculated)
    {
        var calculated = Styled(new CalculatedBook().FillDynamic("A1", "=SEQUENCE(1,F9)").Fill("F9", 1), null);
        calculated.Workbook.Sheets[0].Columns.Add(new ColumnInfo(3, 3, 12, true, false, Red, []));
        var book = Calculated(calculated);
        var looks = Looks(book);
        Done(book.Editor.SetStyle(Nth(0), Columns("B1:D1"), 0));
        Done(book.Editor.SetStyle(Nth(0), Columns("B1:B1"), Bold));
        Done(book.Set("F9", 5));
        book.Run();
        Assert.Equal("0 1 0 0 0 0 0 0", Looks(book)[..15]);

        for (var i = 0; i < 3; i++)
        {
            Done(book.Editor.Undo());
            if (isCalculated)
            {
                book.Run();
            }
        }

        book.Run();
        Assert.Equal(looks, Looks(book));
    }

    // Row 3 is red but for E3, which the array fills. What the deletion makes of the cells is other than what the array put there.
    [Theory]
    [InlineData("delete column")]
    [InlineData("delete cells")]
    [InlineData("insert column")]
    public void ACellOfItsOwnLookKeepsItWhenTheArrayComesBack(string edit)
    {
        var book = Calculated(Styled(new CalculatedBook().FillDynamic("A1", "=SEQUENCE(3,5)"), null));
        Done(book.Editor.SetStyle(Nth(0), Rows("A3:A3"), Red));
        Done(book.Clear("E3", ClearWhat.Formats));
        Assert.Equal("2 2 2 2 0 2 2", Looks(book).Substring(2 * 16, 13));
        AssertLooksGoBack(book, () => edit switch
        {
            "delete column" => book.Editor.Delete(Nth(0), Range("B1"), ShiftKind.DeleteColumns),
            "delete cells" => book.Editor.Delete(Nth(0), Range("E3"), ShiftKind.DeleteCellsLeft),
            _ => book.Editor.Insert(Nth(0), Range("F1"), ShiftKind.InsertColumns),
        });
    }

    // Column D is red. The result is still in D1 when the format of the cell goes.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ACellFormattedBeforeASpillGetsTheLookOfItsColumnBack(bool isCalculated)
    {
        var calculated = Styled(new CalculatedBook().FillDynamic("A1", "=SEQUENCE(1,F9)").Fill("F9", 1), null);
        calculated.Workbook.Sheets[0].Columns.Add(new ColumnInfo(3, 3, 12, true, false, Red, []));
        var book = Calculated(calculated);
        var looks = Looks(book);
        Done(book.Style("D1", Bold));
        Done(book.Set("F9", 5));
        book.Run();
        for (var i = 0; i < 2; i++)
        {
            Done(book.Editor.Undo());
            if (isCalculated)
            {
                book.Run();
            }
        }

        Assert.Equal(looks, Looks(book));
        book.Run();
        Assert.Equal(looks, Looks(book));
    }

    /// <summary>
    /// Edits around two arrays whose size changes, with steps back and forth. A calculation changes the look of no cell, and every step leads to the look that was there,
    /// whether something was calculated between two steps or not.
    /// </summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void EveryStepLeadsToTheLookThatWasThere(int seed)
    {
        var random = new Random(seed);
        var (undone, uncalculated) = (0, 0);
        for (var round = 0; round < 150; round++)
        {
            var calculated = Styled(new CalculatedBook().FillDynamic("B2", "=SEQUENCE(H8,2)").FillDynamic("A7", "=SEQUENCE(2,H9)").Fill("H8", 1 + random.Next(4)).Fill("H9", 1 + random.Next(5)), null);
            if (random.Next(2) == 0)
            {
                calculated.Workbook.Sheets[0].Columns.Add(new ColumnInfo(1 + random.Next(4), 5, 12, true, false, Red, []));
            }

            if (random.Next(2) == 0)
            {
                calculated.Workbook.Sheets[0].SetRow(1 + random.Next(7), new RowInfo(null, false, false, random.Next(3), 0, false, []));
            }

            var book = Calculated(calculated);
            var (looks, steps, at) = (new List<string> { Looks(book) }, new List<string>(), 0);
            for (var i = 0; i < 12; i++)
            {
                if (random.Next(3) > 0)
                {
                    var (name, edit) = NextEdit(book, random);
                    if (!edit().IsDone)
                    {
                        continue;
                    }

                    looks.RemoveRange(at + 1, looks.Count - at - 1);
                    steps.RemoveRange(at, steps.Count - at);
                    looks.Add(Looks(book));
                    steps.Add(name);
                    at++;
                    MayCalculate();
                    continue;
                }

                var isBack = random.Next(3) > 0;
                for (var count = 1 + random.Next(3); count > 0 && (isBack ? at > 0 : at < steps.Count); count--)
                {
                    Done(isBack ? book.Editor.Undo() : book.Editor.Redo());
                    at += isBack ? -1 : 1;
                    undone++;
                    MayCalculate();
                }
            }

            void MayCalculate()
            {
                AssertLook();
                if (random.Next(2) == 0)
                {
                    book.Run();
                    AssertLook();
                }
                else
                {
                    uncalculated++;
                }
            }

            void AssertLook() => Assert.True(looks[at] == Looks(book), $"seed {seed}, round {round}, at {at} of {string.Join("; ", steps)}:\n{looks[at]}\n{Looks(book)}");
        }

        Assert.True(undone > 300 && uncalculated > 300, "Too little was done.");
    }

    private static (string Name, Func<EditOutcome> Make) NextEdit(EditBook book, Random random)
    {
        var first = new CellRef(random.Next(8), random.Next(7));
        var area = new CellRange(first, new CellRef(first.Row + random.Next(3), first.Col + random.Next(3)));
        var (style, size) = (random.Next(3), 1 + random.Next(5));
        area = random.Next(3) switch
        {
            0 => Columns($"{area}"),
            1 => Rows($"{area}"),
            _ => area,
        };
        return random.Next(8) switch
        {
            0 => ("H8 " + size, () => book.Set("H8", size)),
            1 => ("H9 " + size, () => book.Set("H9", size)),
            2 => ($"style {style} {area}", () => book.Editor.SetStyle(Nth(0), area, style)),
            3 => ($"clear formats {area}", () => book.Editor.Clear(Nth(0), area, ClearWhat.Formats)),
            4 => ($"clear all {first}", () => book.Clear(first.ToString(), ClearWhat.All)),
            5 => ($"set {first}", () => book.Set(first.ToString(), size)),
            6 when random.Next(4) is var way => ($"insert {way} {first}", () => book.Editor.Insert(Nth(0), new CellRange(first, first), s_inserts[way])),
            _ when random.Next(4) is var way => ($"delete {way} {first}", () => book.Editor.Delete(Nth(0), new CellRange(first, first), s_deletes[way])),
            _ => throw new InvalidOperationException(),
        };
    }

    private static CalculatedBook Styled(CalculatedBook book, string? blocked)
    {
        for (var i = 0; i < 3; i++)
        {
            book.Workbook.Styles.AddCellFormat(new CellFormat(0, i, 0, 0, 0, "<xf/>"));
        }

        return blocked is null ? book : book.Fill(blocked, 9);
    }

    private static EditBook Calculated(CalculatedBook book)
    {
        book.Open();
        book.Calculator.MarkAll();
        book.Run();
        return new EditBook(book);
    }

    private static void AssertLooksGoBack(EditBook book, Func<EditOutcome> edit)
    {
        var looks = Looks(book);
        Done(edit());
        book.Run();
        var after = Looks(book);
        for (var i = 0; i < 2; i++)
        {
            Done(book.Editor.Undo());
            Assert.Equal(looks, Looks(book));
            book.Run();
            Assert.Equal(looks, Looks(book));
            Done(book.Editor.Redo());
            Assert.Equal(after, Looks(book));
            book.Run();
            Assert.Equal(after, Looks(book));
        }
    }

    private static string Looks(EditBook book) => string.Join(" ", Enumerable.Range(0, 64).Select(i => Shown(book.Sheet, new CellRef(i / 8, i % 8))));
}
