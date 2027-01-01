using System.Diagnostics;
using Raffica.Sheets.Editing;
using Raffica.Sheets.Editing.Structure;
using Raffica.Sheets.Model;
using Raffica.Sheets.Tests.Engine.Support;
using Xunit;
using static Raffica.Sheets.Tests.Editing.EditBook;

namespace Raffica.Sheets.Tests.Editing;

public sealed partial class SheetEditTests
{
    /// <summary>Home, Data and Last with names (<c>sheet!name</c> or <c>name</c>) and formulas in the cells A1, A2 and so on of Home.</summary>
    private static EditBook WithNames((string Name, string Formula)[] names, params string[] formulas)
    {
        var book = Book("*Home/Data/Last");
        foreach (var (name, formula) in names)
        {
            var at = name.IndexOf('!', StringComparison.Ordinal);
            book.Workbook.Names.Add(new DefinedName(name[(at + 1)..], at < 0 ? null : Id(book, name[..at]), formula, false, []));
        }

        for (var i = 0; i < formulas.Length; i++)
        {
            Named(book, "Home").SetFormula(new CellRef(i, 0), formulas[i]);
        }

        return new EditBook(book.Workbook);
    }

    private static string NamesOf(EditBook book) => string.Join(", ", book.Workbook.Names.Select(name =>
        (name.Sheet is { } sheet ? book.Workbook.Sheet(sheet).Name + "!" : string.Empty) + name.Name + "=" + name.Formula));

    private static string FormulasOf(EditBook book) => string.Join(", ", Enumerable.Range(1, 9).Select(row => Named(book, "Home").FormulaText(new CellRef(row - 1, 0))).OfType<string>());

    // Excel's answers of the set "local" and of "file definedNames".
    [Fact]
    public void AReadNameOfADeletedSheetBecomesOneOfTheWorkbook()
    {
        var book = WithNames(
            [("Data!rate", "Data!$A$1"), ("Data!unused", "Data!$A$2"), ("Data!_xlnm.Print_Titles", "Data!$1:$1"), ("Home!own", "Data!$A$1"), ("all", "Data!$A$1,Last!$B$1")],
            "Data!rate*2", "SUM(Data!rate,1)");

        DoUndoRedo(book, () => Delete(book, "Data"));

        Assert.Equal("rate=#REF!, Home!own=#REF!, all=#REF!,Last!$B$1", NamesOf(book));
        Assert.Equal("rate*2, SUM(rate,1)", FormulasOf(book));
        book.Run();
        Assert.Equal(CellValue.Err(CellError.Ref), book["A1"]);
        AssertSound(book);
    }

    [Fact]
    public void AReadNameThatReadsAnotherTakesItAlong()
    {
        var book = WithNames(
            [("Data!first", "second*2"), ("Data!second", "Data!third+1"), ("Data!third", "Last!$A$1"), ("Data!fourth", "Last!$A$1")],
            "Data!first");
        Named(book, "Last").SetValue(At("A1"), CellValue.Num(4));
        book = new EditBook(book.Workbook);
        book.Run();

        DoUndoRedo(book, () => Delete(book, "Data"));

        Assert.Equal("first=second*2, second=third+1, third=Last!$A$1", NamesOf(book));
        book.Run();
        Assert.Equal(CellValue.Num(10), book["A1"]);
    }

    [Fact]
    public void ANameThatIsReadByAnotherNameOrARuleStaysToo()
    {
        var book = WithNames([("Data!rate", "Last!$A$1"), ("Data!limit", "Last!$A$2"), ("Data!list", "Last!$A$3"), ("twice", "Data!rate*2")]);
        var home = Named(book, "Home");
        home.Validations.Add(new DataValidation([EditBook.Range("B1")], "whole", "equal", "Data!limit", null, []));
        home.Unknown.Elements.Add(new UnknownElement("extLst", Extension("Data!list")));
        book = new EditBook(book.Workbook);

        DoUndoRedo(book, () => Delete(book, "Data"));

        Assert.Equal("rate=Last!$A$1, limit=Last!$A$2, list=Last!$A$3, twice=rate*2", NamesOf(book));
        Assert.Equal("limit", home.Validations[0].Formula1);
        Assert.Contains("<xm:f>list</xm:f>", home.Unknown.Elements[0].Xml, StringComparison.Ordinal);
    }

    // The formula would read another name from then on.
    [Theory]
    [InlineData("rate", "Data!rate", "the workbook has one")]
    [InlineData("RATE", "Data!rate", "in another case")]
    [InlineData("Home!rate", "Data!rate", "the sheet that reads it has one")]
    [InlineData("rate", "Data!first", "a name that comes along needs it")]
    public void ANameThatIsTakenRefusesTheDelete(string other, string formula, string why)
    {
        var book = WithNames([("Data!rate", "Data!$A$1"), ("Data!first", "rate+1"), (other, "Last!$A$1")], formula);

        AssertRefused(book, EditRefusal.NameTaken, () => Delete(book, "Data"));
        Assert.NotEmpty(why);
    }

    [Fact]
    public void AReadNameThatAnyOtherSheetHasIsTakenWhenANameReadsIt()
    {
        // A name of the workbook is read from every sheet, and there "rate" would be the one of Last.
        var book = WithNames([("Data!rate", "Data!$A$1"), ("Last!rate", "1"), ("twice", "Data!rate*2")]);
        AssertRefused(book, EditRefusal.NameTaken, () => Delete(book, "Data"));

        // Home has none, and only Home reads it.
        book = WithNames([("Data!rate", "Data!$A$1"), ("Last!rate", "1")], "Data!rate");
        DoUndoRedo(book, () => Delete(book, "Data"));
    }

    // "Data!rate" without a name of Data means the one of the workbook, and "rate" on Home the one of Home.
    [Fact]
    public void ANameOfTheWorkbookThatIsReadThroughTheSheetIsTakenByOneOfTheReader()
    {
        var book = WithNames([("rate", "1"), ("Home!rate", "2")], "Data!rate");
        AssertRefused(book, EditRefusal.NameTaken, () => Delete(book, "Data"));

        book = WithNames([("rate", "1")], "Data!rate");
        DoUndoRedo(book, () => Delete(book, "Data"));
        Assert.Equal("rate", FormulasOf(book));
    }

    [Fact]
    public void ATableOfAnotherSheetCanHaveTheWord()
    {
        var book = WithNames([("Data!rate", "Data!$A$1")], "Data!rate");
        Named(book, "Last").Tables.Add(Table("Rate", "A1:B2", "one", "two"));
        book = new EditBook(book.Workbook);

        AssertRefused(book, EditRefusal.NameTaken, () => Delete(book, "Data"));
    }

    [Fact]
    public void AnUnusedNameThatTheWorkbookHasTooGoes()
    {
        var book = WithNames([("Data!rate", "Data!$A$1"), ("rate", "Last!$A$1")], "rate");

        DoUndoRedo(book, () => Delete(book, "Data"));

        Assert.Equal("rate=Last!$A$1", NamesOf(book));
    }

    // The name of an area to print is one of its sheet in every version of Excel, and a reference without a sheet in a name means the sheet that reads it.
    [Theory]
    [InlineData("Data!_xlnm.Print_Area", "Data!$A$1:$B$2", "SUM(Data!_xlnm.Print_Area)")]
    [InlineData("Data!_xlnm.Print_Area", "Data!$A$1:$B$2", "SUM(Data!Print_Area)")]
    [InlineData("Data!rate", "$A$1", "Data!rate")]
    [InlineData("Data!rate", "Data!$A$1+", "Data!rate")]
    public void ANameThatCannotBecomeOneOfTheWorkbookRefusesTheDelete(string name, string stands, string formula)
    {
        var book = WithNames([(name, stands)], formula);

        AssertRefused(book, EditRefusal.CannotChangeSheet, () => Delete(book, "Data"), MoveObstacle.Name);
    }

    [Fact]
    public void ManyNamesOfADeletedSheetAreAllFollowed()
    {
        var names = Enumerable.Range(0, 60).Select(i => ($"Data!n_{i}", $"Last!$A${i + 1}")).ToArray();
        var book = WithNames(names, [.. Enumerable.Range(0, 60).Select(i => $"Data!n_{i}")]);
        for (var row = 0; row < 60; row++)
        {
            Named(book, "Last").SetValue(new CellRef(row, 0), CellValue.Num(row));
        }

        book = new EditBook(book.Workbook);
        DoUndoRedo(book, () => Delete(book, "Data"));
        book.Run();

        Assert.Equal(60, book.Workbook.Names.Count);
        Assert.Equal(CellValue.Num(59), book["A60"]);
    }

    [Fact]
    public void ARenamedSheetKeepsItsNames()
    {
        var book = WithNames([("Data!rate", "Data!$A$1")], "Data!rate");

        DoUndoRedo(book, () => Rename(book, "Data", "New data"));

        Assert.Equal("New data!rate='New data'!$A$1", NamesOf(book));
        Assert.Equal("'New data'!rate", FormulasOf(book));
    }

    // A file can have a million formulas that cannot be read, and as many names. To look for each name in each formula takes the product of the two.
    [Fact]
    public void AFormulaThatCannotBeReadIsNotComparedWithEveryLostName()
    {
        const int Count = 200_000;
        var book = Book("*A/Data");
        book.Workbook.Names.Replace([.. Enumerable.Range(0, Count).Select(i => new DefinedName("rate_" + i, null, "Data!$A$1", false, []))]);

        var clock = Stopwatch.StartNew();
        var removal = SheetRecords.OfRemoval(book.Workbook, Named(book, "Data"));
        for (var i = 0; i < Count; i++)
        {
            Assert.NotNull(removal.Rewrite("other_" + i + "+(", null));
            Assert.True(clock.Elapsed < TimeSpan.FromSeconds(60), $"Only {i} formulas in a minute.");
        }

        Assert.Null(removal.Rewrite("1+(RATE_7", null));
        Assert.NotNull(removal.Rewrite("1+(rate_7x", null));
    }
}
