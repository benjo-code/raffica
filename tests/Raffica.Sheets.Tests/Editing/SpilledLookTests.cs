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
            ["delete", var column] => book.Editor.Delete(0, Range(column + "1"), ShiftKind.DeleteColumns),
            ["insert", var column] => book.Editor.Insert(0, Range(column + "1"), ShiftKind.InsertColumns),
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
        AssertLooksGoBack(book, () => book.Editor.Delete(0, Range("A" + row), ShiftKind.DeleteRows));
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
        Done(book.Editor.SetStyle(0, Columns("B1:D1"), 0));
        Done(book.Editor.SetStyle(0, Columns("B1:B1"), Bold));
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
