using Raffica.Sheets.Editing;
using Raffica.Sheets.Editing.Clipboard;
using Raffica.Sheets.Model;
using Xunit;
using static Raffica.Sheets.Tests.Editing.EditBook;

namespace Raffica.Sheets.Tests.Editing;

// Cells on a clipboard keep the formulas they were copied with. The names in them may be those of other sheets when they are pasted.
public sealed partial class SheetEditTests
{
    private static EditOutcome Paste(EditBook book, CellFragment cells, PasteWhat what = PasteWhat.All, string to = "C1") =>
        book.Editor.Paste(book.Workbook.Sheets[0].Id, At(to), cells, what);

    [Theory]
    [InlineData("Data!$A$1")]
    [InlineData("SUM(1,'data'!$A$1:$A$2)")]
    [InlineData("SUM(Data:Last!$A$1)")]
    [InlineData("SUM(Last:Data!$A$1)")]
    public void CopiedCellsDoNotReadAnotherSheetThatHasTheNameNow(string formula)
    {
        var book = Book("*Home/Data/Other/Last");
        Named(book, "Home").SetFormula(At("A1"), formula);
        var cells = ClipboardTests.Fragment(book, Range("A1"));

        // The formula itself goes, or it would keep the sheets from being renamed.
        Done(book.Clear("A1"));
        Done(Rename(book, "Data", "Old"));
        AssertRefused(book, EditRefusal.CannotMove, () => Paste(book, cells), MoveObstacle.Formula);
        Done(Rename(book, "Other", "Data"));
        AssertRefused(book, EditRefusal.CannotMove, () => Paste(book, cells), MoveObstacle.Formula);
        AssertRefused(book, EditRefusal.CannotMove, () => Paste(book, cells, PasteWhat.Formulas), MoveObstacle.Formula);

        Done(book.Editor.Undo());
        Done(book.Editor.Undo());
        Done(Paste(book, cells));
        Assert.Equal(formula, Named(book, "Home").FormulaText(At("C1")));
        AssertSound(book);
    }

    [Fact]
    public void CopiedValidationsDoNotReadAnotherSheetThatHasTheNameNow()
    {
        var book = Book("*Home/Data/Other");
        Named(book, "Home").Validations.Add(new DataValidation([Range("A1")], "list", null, "Data!$A$1:$A$3", null, []));
        Done(book.Set("A1", 1));
        var cells = ClipboardTests.Fragment(book, Range("A1"));
        Done(Rename(book, "Data", "Old"));
        Done(Rename(book, "Other", "Data"));

        AssertRefused(book, EditRefusal.CannotMove, () => Paste(book, cells), MoveObstacle.Rule);
        Done(Paste(book, cells, PasteWhat.Formulas));
    }

    [Fact]
    public void ASheetThatCameLaterIsNotTheOneThatACopiedFormulaMissed()
    {
        var book = Book("*Home/Data");
        Named(book, "Home").SetFormula(At("A1"), "Gone!A1");
        var cells = ClipboardTests.Fragment(book, Range("A1"));
        Done(Paste(book, cells));
        Done(book.Editor.Undo());
        Done(book.Clear("A1"));
        Done(Rename(book, "Data", "Gone"));

        AssertRefused(book, EditRefusal.CannotMove, () => Paste(book, cells), MoveObstacle.Formula);
    }

    [Fact]
    public void CopiedCellsGoOnWhenOtherSheetsChangeOrTheirOwnGetsANewName()
    {
        var book = Book("*Home/Data/Other");
        Done(book.Formula("A1", "SUM(Data!$A$1,A2)"));
        var cells = ClipboardTests.Fragment(book, Range("A1"));
        Done(book.Editor.AddSheet(0, "New"));
        Done(Rename(book, "Home", "Start"));
        Done(Rename(book, "Other", "Home"));
        Done(book.Editor.MoveSheet(Id(book, "Start"), 0));

        var pasted = Paste(book, cells);

        Done(pasted);
        Assert.Equal(LeftOut.None, pasted.LeftOut);
        Assert.Equal("SUM(Data!$A$1,C2)", Named(book, "Start").FormulaText(At("C1")));
        AssertSound(book);
    }

    [Fact]
    public void CellsOfADeletedSheetAreThoseOfAnotherWorkbook()
    {
        var book = Book("*Home/Data/Last");
        Done(book.Set("A1", 7));
        Done(book.Formula("B1", "Data!$A$1"));
        Done(book.Formula("B2", "A1*2"));
        var (plain, naming) = (ClipboardTests.Fragment(book, Range("A1:B2"), "A1"), ClipboardTests.Fragment(book, Range("A1:B2"), "B1"));
        Done(Delete(book, "Home"));
        Done(book.Editor.AddSheet(0, "Home"));

        Done(Paste(book, plain));
        Assert.Equal(CellValue.Num(7), Named(book, "Home").Cells.Get(0, 2));
        AssertRefused(book, EditRefusal.CannotMove, () => Paste(book, naming), MoveObstacle.Formula);

        Done(book.Editor.Undo());
        Done(book.Editor.Undo());
        Done(book.Editor.Undo());
        Done(Paste(book, naming));
        Assert.Equal("Data!$A$1", Named(book, "Home").FormulaText(At("C1")));
    }

    [Theory]
    [InlineData("SUM(Goods)")]
    [InlineData("SUM(Goods[Qty])")]
    public void ATableOfADeletedSheetIsNotReadByCopiedCells(string formula)
    {
        var book = Book("*Home/Data");
        Named(book, "Data").Tables.Add(Table("Goods", "A1:A3", "Qty"));
        Named(book, "Home").SetFormula(At("A1"), formula);
        var cells = ClipboardTests.Fragment(book, Range("A1"));
        Done(Paste(book, cells));
        Done(book.Editor.Undo());
        Done(Delete(book, "Data"));

        AssertRefused(book, EditRefusal.CannotMove, () => Paste(book, cells), MoveObstacle.Formula);
    }
}
