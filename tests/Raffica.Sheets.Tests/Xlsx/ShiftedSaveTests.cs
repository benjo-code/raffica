using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using System.Xml;
using Raffica.Sheets.Editing;
using Raffica.Sheets.Model;
using Raffica.Sheets.Tests.Csv;
using Raffica.Sheets.Tests.Editing;
using Raffica.Sheets.Tests.Support;
using Raffica.Sheets.Xlsx;
using Raffica.TestSupport;
using Xunit;
using static Raffica.Sheets.Tests.Editing.EditBook;
using static Raffica.Sheets.Tests.Support.ObjectBook;

namespace Raffica.Sheets.Tests.Xlsx;

/// <summary>Notes, pictures and charts go with the cells they belong to, or the workbook is not saved: they are never left at the cells of before.</summary>
[Collection(WallClockGroup.Name)]
public sealed partial class ShiftedSaveTests : IDisposable
{
    private const string WorkbookPart = "xl/workbook.xml";

    private static readonly (string, string, string) s_noFilter = (Sheet1, "<autoFilter ref=\"A1:C5\"/>", string.Empty);

    // The drawing 40 columns away from the cells, where no edit of single cells meets it.
    private static readonly (string, string, string)[] s_far =
    [
        s_noFilter,
        (Drawing, "<xdr:col>0</xdr:col>", "<xdr:col>40</xdr:col>"),
        (Drawing, "<xdr:col>6</xdr:col>", "<xdr:col>46</xdr:col>"),
        (Drawing, "<xdr:col>7</xdr:col>", "<xdr:col>47</xdr:col>"),
        (Drawing, "<xdr:col>10</xdr:col>", "<xdr:col>50</xdr:col>"),
    ];

    private readonly TempFolder _folder = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static string CorpusFile => Path.Combine(TestData.Root, "testdata", "sheets-corpus", "generated-notes-chart-filter", "generated-notes-chart-filter.xlsx");

    private string BookPath => Path.Combine(_folder.Path, "book.xlsx");

    public void Dispose() => _folder.Dispose();

    [Fact]
    public async Task NotesPicturesAndChartsMoveWithTheirRows()
    {
        using var file = OpenBook();
        var book = new EditBook(file.Workbook);

        Done(book.Editor.Insert(Nth(0), Range("A2:A3"), ShiftKind.InsertRows));
        var saved = await Save(file);

        Assert.Equal(["B4", "H1"], Refs(saved, Comments, "comment"));
        Assert.Equal(["B4", "B4"], Refs(saved, Threads, "threadedComment"));
        Assert.Equal(["3,1 [2,15,3,2,4,31,7,1]", "0,7 [8,15,0,2,10,31,4,1]"], Boxes(saved));
        Assert.Equal(["7:0,4:5", "0:0,10:0 6:7,24:9", "7:0,10:0 10:0,14:3"], Anchors(saved));
        Assert.Equal(["Sheet1!$A$4:$A$7", "Sheet1!$B$4:$B$7", "(Sheet1!$A$5,Sheet1!$C$7)", "[1]Other!$A$2", "aName"], Formulas(saved));
        Assert.Equal("Sheet1!$B$5", TextLink(saved));
        Assert.Contains("<autoFilter ref=\"A1:C7\"", saved.Text(Sheet1), StringComparison.Ordinal);
        Assert.Equal(new[] { Sheet1, Drawing, Shapes, Chart, Comments, Threads }.Order(), saved.ChangedSince(Build()).Except([WorkbookPart]).Order());
        saved.AssertHolds(file.Workbook);

        // All that is no place is as it was, also how an element without content is written, and that there is no declaration.
        Assert.Contains("<t xml:space=\"preserve\"> a &amp; b\n</t>", saved.Text(Comments), StringComparison.Ordinal);
        Assert.StartsWith("<xml ", saved.Text(Shapes), StringComparison.Ordinal);
        Assert.Contains("<div style=\"text-align:left\"></div>", saved.Text(Shapes), StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheyMoveWithTheirColumns()
    {
        using var file = OpenBook();
        var book = new EditBook(file.Workbook);

        Done(book.Editor.Insert(Nth(0), Range("B1"), ShiftKind.InsertColumns));
        var saved = await Save(file);

        Assert.Equal(["C2", "I1"], Refs(saved, Comments, "comment"));
        Assert.Equal(["1,2 [3,15,1,2,5,31,5,1]", "0,8 [9,15,0,2,11,31,4,1]"], Boxes(saved));

        // The new column is one of those under the chart, which grows.
        Assert.Equal(["8:0,2:5", "0:0,8:0 7:7,22:9", "8:0,8:0 11:0,12:3"], Anchors(saved));
        Assert.Equal(["Sheet1!$A$2:$A$5", "Sheet1!$C$2:$C$5", "(Sheet1!$A$3,Sheet1!$D$5)", "[1]Other!$A$2", "aName"], Formulas(saved));
        saved.AssertHolds(file.Workbook);
    }

    // A chart gets smaller by the rows that go from under it. A note goes with its cell, with its thread and its box.
    [Theory]
    [InlineData("A2", "H1", "", "7:0,1:5|0:0,7:0 6:7,21:9|7:0,7:0 10:0,11:3", "Sheet1!$A$2:$A$4")]
    [InlineData("A18:A19", "B2,H1", "B2,B2", "7:0,2:5|0:0,8:0 6:7,20:9|7:0,8:0 10:0,12:3", "Sheet1!$A$2:$A$5")]
    [InlineData("A20:A30", "B2,H1", "B2,B2", "7:0,2:5|0:0,8:0 6:7,19:0|7:0,8:0 10:0,12:3", "Sheet1!$A$2:$A$5")]
    [InlineData("A24:A30", "B2,H1", "B2,B2", "7:0,2:5|0:0,8:0 6:7,22:9|7:0,8:0 10:0,12:3", "Sheet1!$A$2:$A$5")]
    public async Task WhatStandsOnDeletedRowsFollows(string area, string comments, string threads, string anchors, string formula)
    {
        using var file = OpenBook();
        var book = new EditBook(file.Workbook);

        Done(book.Editor.Delete(Nth(0), Range(area), ShiftKind.DeleteRows));
        var saved = await Save(file);

        Assert.Equal((comments, threads), (string.Join(',', Refs(saved, Comments, "comment")), string.Join(',', Refs(saved, Threads, "threadedComment"))));
        Assert.Equal(comments.Split(',').Length, Boxes(saved).Length);
        Assert.Equal((anchors, formula), (string.Join('|', Anchors(saved)), Formulas(saved)[0]));
        saved.AssertHolds(file.Workbook);
    }

    // Rows 9 to 13 without the shape of fixed size: the first of the rows under the chart go, and it begins where they were.
    [Theory]
    [InlineData("A7:A9", "0:0,6:0 6:7,19:9")]
    [InlineData("A9:A10", "0:0,8:0 6:7,20:9")]
    [InlineData("A23", "0:0,8:0 6:7,22:0")]
    public async Task AChartLosesTheRowsThatGo(string area, string chart)
    {
        using var file = OpenBook((Drawing, " editAs=\"oneCell\"", " editAs=\"twoCell\""));
        var book = new EditBook(file.Workbook);

        Done(book.Editor.Delete(Nth(0), Range(area), ShiftKind.DeleteRows));

        Assert.Equal(chart, Anchors(await Save(file))[1]);
    }

    // An edge that lies between two rows belongs to the row above: what comes in or is deleted just there is nothing to the picture, as in Excel (asked on 2026-12-29).
    [Fact]
    public async Task RowsAtTheLowerEdgeOfAPictureAreNotUnderIt()
    {
        using var file = OpenBook((Drawing, "<xdr:rowOff>9</xdr:rowOff>", "<xdr:rowOff>0</xdr:rowOff>"));
        var book = new EditBook(file.Workbook);

        Done(book.Editor.Insert(Nth(0), Range("A23"), ShiftKind.InsertRows));
        Done(book.Editor.Insert(Nth(0), Range("C23"), ShiftKind.InsertCellsDown));
        Done(book.Editor.Insert(Nth(0), Range("A24"), ShiftKind.InsertRows));
        Done(book.Editor.Delete(Nth(0), Range("A23:A40"), ShiftKind.DeleteRows));
        Done(book.Editor.Insert(Nth(0), Range("K1"), ShiftKind.InsertColumns));
        Done(book.Set("A30", 1));

        Assert.Equal("0:0,8:0 6:7,22:0", Anchors(await Save(file))[1]);
    }

    // Asked of Excel 16.0 build 20625 on 2026-12-29 with a picture that grows with its cells: as many single cells as it is wide, in front of it, take it along like whole
    // rows. The chart is on A9:G23 and the picture, which is one of that kind here, on H9:J13.
    [Theory]
    [InlineData(ShiftKind.InsertCellsDown, "A1:G2", "0:0,10:0 6:7,24:9", "7:0,8:0 10:0,12:3")]
    [InlineData(ShiftKind.InsertCellsDown, "A9:K9", "0:0,9:0 6:7,23:9", "7:0,9:0 10:0,13:3")]
    [InlineData(ShiftKind.InsertCellsRight, "A9:A23", "1:0,8:0 7:7,22:9", "8:0,8:0 11:0,12:3")]
    [InlineData(ShiftKind.InsertCellsRight, "H9:H13", "0:0,8:0 6:7,22:9", "8:0,8:0 11:0,12:3")]
    [InlineData(ShiftKind.DeleteCellsUp, "A7:J8", "0:0,6:0 6:7,20:9", "7:0,6:0 10:0,10:3")]
    [InlineData(ShiftKind.InsertCellsDown, "A2:F2", null, null)]
    [InlineData(ShiftKind.InsertCellsDown, "A12:J12", null, null)]
    [InlineData(ShiftKind.DeleteCellsUp, "A8:J9", null, null)]
    [InlineData(ShiftKind.DeleteCellsLeft, "G10:G11", null, null)]
    public async Task SingleCellsTakeAPictureAlongWhenTheyAreAsWideAsItIs(ShiftKind kind, string area, string? chart, string? picture)
    {
        using var file = OpenBook(s_noFilter, (Drawing, " editAs=\"oneCell\"", string.Empty), (Drawing, "<xdr:col>7</xdr:col><xdr:colOff>0</xdr:colOff><xdr:row>2</xdr:row>", "<xdr:col>40</xdr:col><xdr:colOff>0</xdr:colOff><xdr:row>2</xdr:row>"));
        var book = new EditBook(file.Workbook);
        EditOutcome Make() => kind is ShiftKind.InsertCellsDown or ShiftKind.InsertCellsRight ? book.Editor.Insert(Nth(0), Range(area), kind) : book.Editor.Delete(Nth(0), Range(area), kind);

        if (chart is null)
        {
            await AssertRefused(file, book, MoveObstacle.Picture, Make);
            return;
        }

        Done(Make());
        var saved = await Save(file);
        Assert.Equal((chart, picture), (Anchors(saved)[1], Anchors(saved)[2]));
        saved.AssertHolds(file.Workbook);
        Done(book.Editor.Undo());
        Assert.Equal("0:0,8:0 6:7,22:9", Anchors(await Save(file))[1]);
    }

    // Asked on the same day: it goes with cells that are moved when all of its own are among them, and stays when they are a part of its own or come onto it.
    [Theory]
    [InlineData("A9:G23", "C40", "2:0,39:0 8:7,53:9")]
    [InlineData("A8:G30", "A40", "0:0,40:0 6:7,54:9")]
    [InlineData("A9:G22", "A40", "0:0,8:0 6:7,22:9")]
    [InlineData("A15:B16", "M40", "0:0,8:0 6:7,22:9")]
    [InlineData("M40:N41", "G22", "0:0,8:0 6:7,22:9")]
    [InlineData("A30:G50", "A7", "0:0,8:0 6:7,22:9")]
    public async Task AChartGoesWithCellsThatAreMovedWhenAllOfItsOwnAre(string area, string to, string chart)
    {
        using var file = OpenBook(s_noFilter);
        var book = new EditBook(file.Workbook);

        Done(book.Editor.Move(Nth(0), Range(area), Nth(0), At(to)));
        var saved = await Save(file);
        Assert.Equal(["7:0,2:5", chart, "7:0,8:0 10:0,12:3"], Anchors(saved));
        saved.AssertHolds(file.Workbook);

        Done(book.Editor.Undo());
        Assert.Equal("0:0,8:0 6:7,22:9", Anchors(await Save(file))[1]);
    }

    // Excel keeps a series whose name or values are gone, and the values it had (asked on 2026-12-29). Categories go out of its chart, so these are refused.
    [Fact]
    public async Task ASeriesKeepsItsPlaceWithoutItsCells()
    {
        using var file = OpenBook(s_noFilter, (Drawing, "Sheet1!$B$3", "Sheet1!$K$3"), (Chart, "aName", "Sheet1!$B$1"));
        var book = new EditBook(file.Workbook);

        Done(book.Editor.Delete(Nth(0), Range("B1"), ShiftKind.DeleteColumns));
        var saved = await Save(file);
        Assert.Equal(["Sheet1!$A$2:$A$5", "Sheet1!#REF!", "(Sheet1!$A$3,Sheet1!$B$5)", "[1]Other!$A$2", "Sheet1!#REF!"], Formulas(saved));
        saved.AssertHolds(file.Workbook);

        // The lost ones stay as they are when others go on.
        Done(book.Editor.Insert(Nth(0), Range("A1"), ShiftKind.InsertRows));
        Assert.Equal(["Sheet1!$A$3:$A$6", "Sheet1!#REF!", "(Sheet1!$A$4,Sheet1!$B$6)", "[1]Other!$A$2", "Sheet1!#REF!"], Formulas(await Save(file)));

        Done(book.Editor.Undo());
        Done(book.Editor.Undo());
        Assert.Equal(["Sheet1!$A$2:$A$5", "Sheet1!$B$2:$B$5", "(Sheet1!$A$3,Sheet1!$C$5)", "[1]Other!$A$2", "Sheet1!$B$1"], Formulas(await Save(file)));
    }

    [Theory]
    [InlineData(ShiftKind.InsertCellsDown, "B1", "B3,H1", "Sheet1!$B$3:$B$6")]
    [InlineData(ShiftKind.InsertCellsRight, "B1:B5", "C2,I1", "Sheet1!$C$2:$C$5")]
    [InlineData(ShiftKind.DeleteCellsUp, "B1", "B1,H1", "Sheet1!$B$1:$B$4")]
    [InlineData(ShiftKind.DeleteCellsUp, "B2", "H1", "Sheet1!$B$2:$B$4")]
    [InlineData(ShiftKind.DeleteCellsLeft, "D1:F1", "B2,E1", "Sheet1!$B$2:$B$5")]
    public async Task NotesGoWithSingleCellsWhereNoPictureIs(ShiftKind kind, string area, string comments, string formula)
    {
        using var file = OpenBook(kind is ShiftKind.InsertCellsRight or ShiftKind.DeleteCellsLeft ? [s_noFilter, (Drawing, "<xdr:row>2</xdr:row>", "<xdr:row>9</xdr:row>")] : s_far);
        var book = new EditBook(file.Workbook);

        Done(kind is ShiftKind.InsertCellsDown or ShiftKind.InsertCellsRight ? book.Editor.Insert(Nth(0), Range(area), kind) : book.Editor.Delete(Nth(0), Range(area), kind));
        var saved = await Save(file);

        Assert.Equal((comments, formula), (string.Join(',', Refs(saved, Comments, "comment")), Formulas(saved)[1]));
        Assert.Equal(comments.Split(',').Length, Boxes(saved).Length);
        saved.AssertHolds(file.Workbook);
    }

    [Fact]
    public async Task NotesGoWithMovedCells()
    {
        using var file = OpenBook(s_noFilter);
        var book = new EditBook(file.Workbook);

        Done(book.Editor.Move(Nth(0), Range("B2"), Nth(0), At("E7")));
        var saved = await Save(file);

        Assert.Equal(["E7", "H1"], Refs(saved, Comments, "comment"));
        Assert.Equal(["E7", "E7"], Refs(saved, Threads, "threadedComment"));
        Assert.Equal("6,4 [5,15,6,2,7,31,10,1]", Boxes(saved)[0]);
        saved.AssertHolds(file.Workbook);

        // To another sheet it does not go.
        await AssertRefused(file, book, MoveObstacle.Notes, () => book.Editor.Move(Nth(0), Range("E7"), Nth(1), At("C3")));
        Assert.Equal(["E7", "H1"], Refs(await Save(file), Comments, "comment"));
    }

    // Whatever leaves everything where it is leaves the parts byte for byte, those of a sheet that is not the one of the edit too.
    [Theory]
    [InlineData(0, "A60", ShiftKind.InsertRows)]
    [InlineData(0, "AZ1", ShiftKind.InsertColumns)]
    [InlineData(0, "AZ1:AZ9", ShiftKind.InsertCellsDown)]
    [InlineData(0, "A60", ShiftKind.DeleteRows)]
    [InlineData(1, "A1", ShiftKind.InsertRows)]
    [InlineData(1, "A1", ShiftKind.DeleteRows)]
    public async Task AnUnchangedPartStaysByteIdentical(int sheet, string area, ShiftKind kind)
    {
        using var file = OpenBook();
        var book = new EditBook(file.Workbook);

        Done(kind is ShiftKind.DeleteRows ? book.Editor.Delete(Nth(sheet), Range(area), kind) : book.Editor.Insert(Nth(sheet), Range(area), kind));
        var saved = await Save(file);

        Assert.DoesNotContain(saved.ChangedSince(Build()), name => name.Contains("drawing", StringComparison.OrdinalIgnoreCase) || name.Contains("comment", StringComparison.OrdinalIgnoreCase) || name == Chart);
    }

    [Fact]
    public async Task OnlyWhatHoldsMovedCellsIsWritten()
    {
        using var file = OpenBook();
        var book = new EditBook(file.Workbook);

        // Below the cells of the chart and of the notes, above the picture of the chart.
        Done(book.Editor.Insert(Nth(0), Range("A8"), ShiftKind.InsertRows));

        Assert.Equal([Drawing], (await Save(file)).ChangedSince(Build()).Where(name => name is not Sheet1 and not WorkbookPart));
    }

    // Also after a save: what a deleted row took along is there again when the deletion is undone, and done again it is gone.
    [Theory]
    [InlineData(ShiftKind.InsertRows, "A2:A3", false)]
    [InlineData(ShiftKind.InsertRows, "A2:A3", true)]
    [InlineData(ShiftKind.DeleteRows, "A2", false)]
    [InlineData(ShiftKind.DeleteRows, "A2", true)]
    [InlineData(ShiftKind.DeleteRows, "A20:A30", true)]
    [InlineData(ShiftKind.InsertColumns, "C1", true)]
    public async Task SaveAfterUndoOfAShiftIsTheUnshiftedFile(ShiftKind kind, string area, bool isSavedBetween)
    {
        using var file = OpenBook();
        var book = new EditBook(file.Workbook);

        Done(kind == ShiftKind.DeleteRows ? book.Editor.Delete(Nth(0), Range(area), kind) : book.Editor.Insert(Nth(0), Range(area), kind));
        SavedPackage? shifted = null;
        if (isSavedBetween)
        {
            shifted = await SaveOver(file);
            Assert.Contains(Drawing, shifted.ChangedSince(Build()));
        }

        Done(book.Editor.Undo());
        var saved = await SaveOver(file);
        Assert.DoesNotContain(saved.ChangedSince(Build()), name => name is not Sheet1 and not WorkbookPart);
        saved.AssertHolds(file.Workbook);

        if (shifted is not null)
        {
            Done(book.Editor.Redo());
            var again = await SaveOver(file);
            Assert.All((string[])[Drawing, Comments, Threads, Shapes, Chart], name => Assert.Equal(shifted.Text(name), again.Text(name)));
        }
    }

    [Fact]
    public async Task ASaveAfterASaveAppliesOnlyTheNewShifts()
    {
        using var file = OpenBook();
        var book = new EditBook(file.Workbook);
        for (var i = 1; i <= 3; i++)
        {
            Done(book.Editor.Insert(Nth(0), Range("A2"), ShiftKind.InsertRows));

            // A copy elsewhere is no reason to count a shift as saved.
            await Save(file);
            var saved = await SaveOver(file);

            Assert.Equal([$"B{2 + i}", "H1"], Refs(saved, Comments, "comment"));
            Assert.Equal([$"Sheet1!$A${2 + i}:$A${5 + i}", $"7:0,{2 + i}:5"], (string[])[Formulas(saved)[0], Anchors(saved)[0]]);
        }

        // Undone one by one, with a save only in between: the first two were saved, and so is what is left of them.
        Done(book.Editor.Undo());
        Done(book.Editor.Undo());
        Assert.Equal(["B3", "H1"], Refs(await SaveOver(file), Comments, "comment"));
        Done(book.Editor.Undo());
        Assert.DoesNotContain((await SaveOver(file)).ChangedSince(Build()), name => name is not Sheet1 and not WorkbookPart);
        Assert.False(File.Exists(BookPath + ".tmp"));

        // What another reader finds in it is where a new edit begins.
        using var reopened = XlsxFile.Open(BookPath);
        reopened.ReadAll(Token);
        Done(new EditBook(reopened.Workbook).Editor.Insert(Nth(0), Range("A1"), ShiftKind.InsertRows));
        Assert.Equal(["B3", "H2"], Refs(await Save(reopened), Comments, "comment"));
    }

    public static TheoryData<string, string, ShiftKind, string, string, string, MoveObstacle> Refusals => new()
    {
        // A part that cannot be read, or says something else than it should.
        { "A2", "", ShiftKind.InsertRows, Comments, "</comments>", "", MoveObstacle.Notes },
        { "A2", "", ShiftKind.InsertRows, Comments, "<comments ", "<!DOCTYPE x><comments ", MoveObstacle.Notes },
        { "A2", "", ShiftKind.InsertRows, Comments, "ref=\"B2\"", "ref=\"B2:B3\"", MoveObstacle.Notes },
        { "A2", "", ShiftKind.InsertRows, Comments, "ref=\"B2\"", "ref=\"$B$2\"", MoveObstacle.Notes },
        { "A2", "", ShiftKind.InsertRows, Comments, "ref=\"H1\"", "", MoveObstacle.Notes },
        { "A2", "", ShiftKind.InsertRows, Comments, "</t></r></text>", "</t></r></text><commentPr><anchor/></commentPr>", MoveObstacle.Notes },
        { "A2", "", ShiftKind.InsertRows, Threads, " ref=\"B2\" dT=\"2026-01-01T00:00:01\"", "", MoveObstacle.Notes },
        { "A2", "", ShiftKind.InsertRows, Shapes, "</v:textbox>", "<br></v:textbox>", MoveObstacle.Notes },
        { "A2", "", ShiftKind.InsertRows, Shapes, "<x:Row>0</x:Row>", "", MoveObstacle.Notes },
        { "A2", "", ShiftKind.InsertRows, Shapes, "<x:Row>0</x:Row>", "<x:Row>0</x:Row><x:Row>0</x:Row>", MoveObstacle.Notes },
        { "A2", "", ShiftKind.InsertRows, Shapes, "<x:Row>0</x:Row>", "<x:Row>1048576</x:Row>", MoveObstacle.Notes },
        { "A2", "", ShiftKind.InsertRows, Shapes, "<x:Row>0</x:Row>", "<x:Row><b>0</b></x:Row>", MoveObstacle.Notes },
        { "A2", "", ShiftKind.InsertRows, Shapes, "2, 15, 1, 2, 4, 31, 5, 1", "2, 15, 1, 2", MoveObstacle.Notes },
        { "A2", "", ShiftKind.InsertRows, Drawing, "<xdr:row>2</xdr:row>", "", MoveObstacle.Picture },
        { "A2", "", ShiftKind.InsertRows, Drawing, "<xdr:row>2</xdr:row>", "<xdr:row>x</xdr:row>", MoveObstacle.Picture },
        { "A2", "", ShiftKind.InsertRows, Drawing, "<xdr:row>22</xdr:row>", "<xdr:row>3</xdr:row>", MoveObstacle.Picture },
        { "A2", "", ShiftKind.InsertRows, Drawing, "</xdr:wsDr>", "<xdr:otherAnchor/></xdr:wsDr>", MoveObstacle.Picture },
        { "A2", "", ShiftKind.InsertRows, Drawing, "<xdr:wsDr ", "<xdr:other/><xdr:wsDr ", MoveObstacle.Picture },
        { "A2", "", ShiftKind.InsertRows, Chart, "</c:chartSpace>", "", MoveObstacle.Chart },

        // Controls, whose links to cells are in other places too.
        { "A2", "", ShiftKind.InsertRows, Shapes, "ObjectType=\"Note\">\n", "ObjectType=\"Checkbox\">\n", MoveObstacle.Controls },
        { "A2", "", ShiftKind.InsertRows, Shapes, "<x:Row>0</x:Row>", "<x:Row>0</x:Row><x:FmlaLink>$A$1</x:FmlaLink>", MoveObstacle.Controls },
        { "A2", "", ShiftKind.InsertRows, Shapes, "<v:shape id=\"_x0000_s1026\" type=\"#_x0000_t202\"><x:ClientData ObjectType=\"Note\">", "<v:shape id=\"_x0000_s1026\"/><v:shape><x:ClientData ObjectType=\"Note\">", MoveObstacle.Controls },

        // A picture of which all rows go, one of fixed size of which some go or come, one that does not move, and one that single cells would pull along.
        { "A3", "", ShiftKind.DeleteRows, Drawing, "", "", MoveObstacle.Chart },
        { "A1:A30", "", ShiftKind.DeleteRows, Drawing, "", "", MoveObstacle.Chart },
        { "A10", "", ShiftKind.InsertRows, Drawing, "", "", MoveObstacle.Picture },
        { "A10", "", ShiftKind.DeleteRows, Drawing, "", "", MoveObstacle.Picture },
        { "A2", "", ShiftKind.InsertRows, Drawing, "editAs=\"oneCell\"", "editAs=\"absolute\"", MoveObstacle.Picture },
        { "A2", "", ShiftKind.InsertRows, Drawing, "editAs=\"oneCell\"", "editAs=\"other\"", MoveObstacle.Picture },
        { "H1", "", ShiftKind.InsertCellsDown, Drawing, "", "", MoveObstacle.Picture },
        { "A9", "", ShiftKind.InsertCellsRight, Drawing, "", "", MoveObstacle.Picture },
        { "H1", "", ShiftKind.DeleteCellsUp, Drawing, "", "", MoveObstacle.Picture },
        { "A15:B16", "Sheet2!M40", ShiftKind.Move, Drawing, "", "", MoveObstacle.Picture },
        { "G3:M30", "K40", ShiftKind.Move, Drawing, "", "", MoveObstacle.Picture },
        { "H3", "M40", ShiftKind.Move, Drawing, "", "", MoveObstacle.Picture },

        // A note under a cell that is moved there, and one that leaves its sheet.
        { "A5", "H1", ShiftKind.Move, Comments, "", "", MoveObstacle.Notes },
        { "B2", "Sheet2!C3", ShiftKind.Move, Comments, "", "", MoveObstacle.Notes },

        // A formula whose cells are all gone, or that does not say on which sheet they are.
        { "A2:A6", "", ShiftKind.DeleteRows, Chart, "", "", MoveObstacle.Chart },
        { "A2", "", ShiftKind.InsertRows, Chart, "Sheet1!$A$2:$A$5", "$A$2:$A$5", MoveObstacle.Chart },
        { "A2", "", ShiftKind.InsertRows, Chart, "Sheet1!$A$2:$A$5", "SUM(", MoveObstacle.Chart },
        { "A2", "", ShiftKind.InsertRows, Chart, "aName", "<b/>", MoveObstacle.Chart },
        { "A2", "", ShiftKind.InsertRows, Drawing, "textlink=\"Sheet1!$B$3\"", "textlink=\"SUM(\"", MoveObstacle.Picture },
        { "A3", "", ShiftKind.DeleteColumns, Chart, "", "", MoveObstacle.Chart },
    };

    [Theory]
    [MemberData(nameof(Refusals))]
    public async Task WhatCannotBeMovedIsNotDone(string area, string to, ShiftKind kind, string part, string old, string text, MoveObstacle obstacle)
    {
        using var file = OpenBook(old.Length == 0 ? [s_noFilter] : [s_noFilter, (part, old, text)]);
        var book = new EditBook(file.Workbook);
        var target = to.Split('!');

        await AssertRefused(file, book, obstacle, () => kind switch
        {
            ShiftKind.Move => book.Editor.Move(Nth(0), Range(area), Nth(target.Length - 1), At(target[^1])),
            ShiftKind.InsertRows or ShiftKind.InsertCellsDown or ShiftKind.InsertCellsRight => book.Editor.Insert(Nth(0), Range(area), kind),
            _ => book.Editor.Delete(Nth(0), Range(area), kind),
        });

        // Without the shift it can be saved, and nothing but the cell is another one.
        Done(book.Set("A40", 2));
        Assert.DoesNotContain((await Save(file)).ChangedSince(await File.ReadAllBytesAsync(BookPath, Token)), name => name != WorkbookPart && !name.StartsWith("xl/worksheets/", StringComparison.Ordinal));
    }

    // The part of a control, wherever it is, a link of an older one on another sheet, and one drawing for two sheets.
    [Theory]
    [InlineData("xl/ctrlProps/ctrlProp1.xml", "application/vnd.ms-excel.controlproperties+xml", "<formControlPr/>", "")]
    [InlineData("xl/drawings/vmlDrawing2.vml", ShapesType, "<xml xmlns:v=\"urn:schemas-microsoft-com:vml\" xmlns:x=\"urn:schemas-microsoft-com:office:excel\"><v:shape><x:ClientData ObjectType=\"Drop\"><x:FmlaRange>Sheet1!$A$1:$A$3</x:FmlaRange></x:ClientData></v:shape></xml>", "/vmlDrawing")]
    public async Task AControlOfAnotherSheetIsAReasonToo(string part, string type, string xml, string relationship)
    {
        var builder = Builder().Part(part, xml, type, "xl/worksheets/sheet2.xml", relationship.Length == 0 ? "urn:x" : XlsxBuilder.Rel + relationship);
        await File.WriteAllBytesAsync(BookPath, builder.Build(), Token);
        using var file = XlsxFile.Open(BookPath);
        file.ReadAll(Token);

        var book = new EditBook(file.Workbook);

        await AssertRefused(file, book, MoveObstacle.Controls, () => book.Editor.Insert(Nth(0), Range("A2"), ShiftKind.InsertRows));
    }

    [Fact]
    public async Task ADrawingOfTwoSheetsIsNotMovedForOne()
    {
        await File.WriteAllBytesAsync(BookPath, Builder().Relationship("xl/worksheets/sheet2.xml", XlsxBuilder.Rel + "/drawing", "/" + Drawing).Build(), Token);
        using var file = XlsxFile.Open(BookPath);
        file.ReadAll(Token);

        var book = new EditBook(file.Workbook);

        await AssertRefused(file, book, MoveObstacle.Picture, () => book.Editor.Insert(Nth(0), Range("A2"), ShiftKind.InsertRows));
    }

    // A reference without a sheet is about the sheet with the drawing, that of the chart for a shape in a chart. The cells of another one are nothing to it.
    [Theory]
    [InlineData(0, "A2", 0, "$B$4", "$A$1:$B$3")]
    [InlineData(0, "B3", 1, "Sheet2!$F$9", "$A$1:$B$2")]
    [InlineData(1, "A2", 1, "$B$3", "$A$1:$B$2")]
    [InlineData(1, "B3", 2, "$B$3", "$A$1:$B$2")]
    public async Task AReferenceWithoutASheetIsAboutTheSheetOfTheDrawing(int sheet, string cell, int toSheet, string link, string camera)
    {
        const string ChartShapes = "xl/drawings/drawing2.xml";
        const string Shape = "<c:userShapes xmlns:c=\"urn:c\"><c:sp textlink=\"$B$3\"/></c:userShapes>";
        var original = Builder((Drawing, "Sheet1!$B$3", "$B$3"), (Drawing, "<xdr:pic/>", "<xdr:pic><a:cameraTool cellRange=\"$A$1:$B$2\"/></xdr:pic>"))
            .Part(ChartShapes, Shape, "application/vnd.openxmlformats-officedocument.drawingml.chartshapes+xml", Chart, XlsxBuilder.Rel + "/chartUserShapes")
            .Build();
        await File.WriteAllBytesAsync(BookPath, original, Token);
        using var file = XlsxFile.Open(BookPath);
        file.ReadAll(Token);
        var book = new EditBook(file.Workbook);

        Done(sheet == toSheet ? book.Editor.Insert(Nth(sheet), Range(cell), ShiftKind.InsertRows) : book.Editor.Move(Nth(sheet), Range(cell), Nth(toSheet), At("F9")));
        var saved = await Save(file);

        Assert.Equal(link, TextLink(saved));
        Assert.Equal(camera, saved.Load(Drawing).GetElementsByTagName("a:cameraTool").OfType<XmlElement>().Single().GetAttribute("cellRange"));
        Assert.Equal(link, saved.Load(ChartShapes).DocumentElement!.FirstChild!.Attributes!["textlink"]!.Value);
        Assert.Equal(sheet != 0, !saved.ChangedSince(original).Any(name => name.Contains("drawing", StringComparison.Ordinal)));
    }

    // Whatever was done can be saved, also when the step has left the history. What is saved is the same whether the file was asked at each step, with saves between, or
    // once for everything at the end.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhatWasDoneCanBeSaved(bool isUnrecorded)
    {
        var options = isUnrecorded ? new EditOptions(MaxBytes: 1, AllowUnrecorded: true) : new EditOptions(MaxSteps: 3);
        var (made, refused, saves, undone) = (0, 0, 0, 0);
        for (var seed = 0; seed < 60; seed++)
        {
            var random = new Random(seed);
            using var file = OpenBook(seed % 3 == 0 ? [] : seed % 3 == 1 ? s_far : [s_noFilter, (Drawing, " editAs=\"oneCell\"", string.Empty)]);
            using var once = XlsxFile.Open(await File.ReadAllBytesAsync(BookPath, Token));
            once.ReadAll(Token);
            var (book, twin) = (new EditBook(file.Workbook, options), new EditBook(once.Workbook, options));
            once.Workbook.ObstacleTo = null;
            for (var step = 0; step < 25; step++)
            {
                var edit = NextEdit(random);
                var outcome = edit(book.Editor);
                if (outcome.IsDone)
                {
                    made++;
                    Done(edit(twin.Editor));
                }
                else
                {
                    refused += outcome.Refusal == EditRefusal.CannotMove ? 1 : 0;
                }

                if (random.Next(5) == 0)
                {
                    saves++;
                    await SaveOver(file);
                }
            }

            while (random.Next(4) != 0 && book.Editor.CanUndo)
            {
                undone++;
                Done(book.Editor.Undo());
                Done(twin.Editor.Undo());
                await SaveOver(file);
            }

            var (saved, expected) = (await SaveOver(file), await Save(once));
            foreach (var part in (string[])[Drawing, Comments, Threads, Shapes, Chart])
            {
                Assert.True(expected[part].AsSpan().SequenceEqual(saved[part]), $"seed {seed}: {part}");
            }
        }

        TestContext.Current.TestOutputHelper?.WriteLine($"{made} made, {refused} refused, {saves} saves between, {undone} undone");
        Assert.True(made > 500 && refused > 150 && saves > 200 && (isUnrecorded || undone > 40), "Too little was done to prove anything.");

        static Func<WorkbookEditor, EditOutcome> NextEdit(Random random)
        {
            var sheet = random.Next(4) == 0 ? 1 : 0;
            var at = new CellRef(random.Next(26), random.Next(12));
            var area = new CellRange(at, new CellRef(at.Row + random.Next(4), at.Col + random.Next(2)));
            var (kind, to, value) = (random.Next(12), new CellRef(random.Next(40), random.Next(20)), random.Next(100));
            var toSheet = random.Next(5) == 0 ? 1 - sheet : sheet;
            return kind switch
            {
                0 => editor => editor.Undo(),
                1 => editor => editor.Redo(),
                2 => editor => editor.SetValues(Nth(sheet), at, new[,] { { CellValue.Num(value) } }),
                3 => editor => editor.Move(Nth(sheet), area, Nth(toSheet), to),
                4 => editor => editor.Insert(Nth(sheet), area, ShiftKind.InsertCellsDown),
                5 => editor => editor.Delete(Nth(sheet), area, ShiftKind.DeleteCellsUp),
                6 => editor => editor.Insert(Nth(sheet), area, ShiftKind.InsertColumns),
                7 => editor => editor.Delete(Nth(sheet), area, ShiftKind.DeleteColumns),
                8 or 9 => editor => editor.Insert(Nth(sheet), area, ShiftKind.InsertRows),
                _ => editor => editor.Delete(Nth(sheet), area, ShiftKind.DeleteRows),
            };
        }
    }

    // Three files for Excel, made of one of the corpus: a note with a thread that went with its row, and lists with nothing left in them.
    [Theory]
    [InlineData(true, "threads")]
    [InlineData(false, "notes")]
    public async Task EmptyListsOfNotesAndThreadsForExcel(bool hasThread, string name)
    {
        await File.WriteAllBytesAsync(BookPath, NotesOfCorpus(hasThread), Token);
        using var file = XlsxFile.Open(BookPath);
        file.ReadAll(Token);
        var book = new EditBook(file.Workbook);
        Done(book.Editor.Insert(Nth(0), Range("A3:A4"), ShiftKind.InsertRows));
        var saved = await Save(file);
        Assert.Equal(["B6", "F1", "A15"], Refs(saved, Comments, "comment"));
        if (hasThread)
        {
            Assert.Equal(["B6", "B6"], Refs(saved, Threads, "threadedComment"));
            KeepForExcel(name + "-insert-3-4", saved.Bytes);
        }

        Done(book.Editor.Undo());
        Done(book.Editor.Delete(Nth(0), Range("A13"), ShiftKind.DeleteRows));
        Done(book.Editor.Delete(Nth(0), Range("A4"), ShiftKind.DeleteRows));
        Done(book.Editor.Delete(Nth(0), Range("F1"), ShiftKind.DeleteColumns));
        saved = await Save(file);
        KeepForExcel(name + "-all-deleted", saved.Bytes);
        Assert.Empty(Refs(saved, Comments, "comment").Concat(Boxes(saved)).Concat(hasThread ? Refs(saved, Threads, "threadedComment") : []));
        saved.AssertHolds(file.Workbook);
    }

    // Two files for Excel, made of the same one: the chart beside the cells it was moved with, and both charts after the column of their values is gone.
    [Fact]
    public async Task AMovedChartAndLostSeriesForExcel()
    {
        await File.WriteAllBytesAsync(BookPath, await File.ReadAllBytesAsync(CorpusFile, Token), Token);
        using var file = XlsxFile.Open(BookPath);
        file.ReadAll(Token);
        var book = new EditBook(file.Workbook);

        Done(book.Editor.Move(Nth(0), Range("A17:G31"), Nth(0), At("L20")));
        var saved = await Save(file);
        KeepForExcel("chart-moved-with-its-cells", saved.Bytes);
        Assert.Equal(["7:0,2:0", "11:0,19:0 17:0,33:0", "7:0,8:0 10:0,12:0"], Anchors(saved));

        // A shape shows C4, and it has to be somewhere.
        Done(book.Editor.Move(Nth(0), Range("C4"), Nth(0), At("E20")));
        Done(book.Editor.Delete(Nth(0), Range("C1"), ShiftKind.DeleteColumns));
        saved = await Save(file);
        KeepForExcel("series-without-cells", saved.Bytes);
        Assert.Equal(["Rules!$A$2:$A$13", "Rules!#REF!"], Formulas(saved));
        saved.AssertHolds(file.Workbook);
    }

    // The parts are read once, whatever comes after: edits, refusals, undos and saves.
    [Fact]
    public async Task AnEditDoesNotReadThePartsAgain()
    {
        using var file = OpenBook();
        var book = new EditBook(file.Workbook);
        Assert.Equal(0, file.MovingPartsRead);

        // The notes of a sheet are read when its own cells move.
        Done(book.Editor.Insert(Nth(1), Range("A1"), ShiftKind.InsertRows));
        Assert.Equal(3, file.MovingPartsRead);
        for (var i = 0; i < 4; i++)
        {
            Done(book.Editor.Insert(Nth(0), Range("A2"), ShiftKind.InsertRows));
            Assert.Equal(EditRefusal.CannotMove, book.Editor.Delete(Nth(0), Range("A1:A60"), ShiftKind.DeleteRows).Refusal);
            Done(book.Editor.Undo());
            Done(book.Editor.Redo());
            await SaveOver(file);
        }

        for (var i = 0; i < 5; i++)
        {
            Done(book.Editor.Undo());
        }

        Assert.DoesNotContain((await SaveOver(file)).ChangedSince(Build()), name => name is Drawing or Comments or Threads or Shapes or Chart);
        Assert.Equal(5, file.MovingPartsRead);
    }

    // Pictures of headers and footers stand on no cell. A reference without dollar signs means its cells in a chart, unlike in a name.
    [Fact]
    public async Task OtherPicturesAndRelativeReferences()
    {
        var bytes = Builder(
                (Sheet1, "<legacyDrawing r:id=\"rId2\"/>", "<legacyDrawing r:id=\"rId2\"/><legacyDrawingHF r:id=\"rId5\"/>"),
                (Chart, "Sheet1!$A$2:$A$5", "\n  Sheet1!A2:A5 "),
                (Chart, "Sheet1!$B$2:$B$5", "SHEET1!B$2:B$5"),
                (Drawing, "<xdr:oneCellAnchor>", "<mc:AlternateContent xmlns:mc=\"http://schemas.openxmlformats.org/markup-compatibility/2006\"><mc:Choice Requires=\"x\"><xdr:oneCellAnchor>"),
                (Drawing, "</xdr:oneCellAnchor>", "</xdr:oneCellAnchor></mc:Choice><mc:Fallback/></mc:AlternateContent><xdr:absoluteAnchor><xdr:pos x=\"1\" y=\"2\"/><xdr:ext cx=\"3\" cy=\"4\"/><xdr:pic/><xdr:clientData/></xdr:absoluteAnchor>"))
            .Part("xl/drawings/vmlDrawing2.vml", "<xml xmlns:v=\"urn:schemas-microsoft-com:vml\"><v:shape id=\"LH\"><v:imagedata/></v:shape></xml>", ShapesType, Sheet1, XlsxBuilder.Rel + "/vmlDrawing")
            .Build();
        await File.WriteAllBytesAsync(BookPath, bytes, Token);
        using var file = XlsxFile.Open(BookPath);
        file.ReadAll(Token);

        Done(new EditBook(file.Workbook).Editor.Insert(Nth(0), Range("A2"), ShiftKind.InsertRows));
        var saved = await Save(file);

        Assert.Equal(["\n  Sheet1!A3:A6 ", "SHEET1!B$3:B$6"], Formulas(saved)[..2]);
        Assert.Equal("7:0,3:5", Anchors(saved)[0]);
        Assert.Contains("<xdr:pos x=\"1\" y=\"2\" />", saved.Text(Drawing), StringComparison.Ordinal);
        Assert.DoesNotContain("xl/drawings/vmlDrawing2.vml", saved.ChangedSince(bytes));
    }

    [Theory]
    [InlineData(Comments, "ref=\"B3\"", "ref=\"B2\"")]
    [InlineData(Comments, "b\n</t>", "c\n</t>")]
    [InlineData(Comments, "<b />", "<i />")]
    [InlineData(Threads, "ref=\"B3\"", "ref=\"B4\"")]
    [InlineData(Threads, "parentId=\"{1}\"", "parentId=\"{3}\"")]
    [InlineData(Shapes, "<x:Row>2<", "<x:Row>1<")]
    [InlineData(Shapes, "2, 15, 2, 2, 4, 31, 6, 1", "2, 15, 2, 2, 4, 31, 6, 2")]
    [InlineData(Shapes, "<x:MoveWithCells />", "")]
    [InlineData(Drawing, "<xdr:row>23<", "<xdr:row>22<")]
    [InlineData(Drawing, "<xdr:colOff>7<", "<xdr:colOff>8<")]
    [InlineData(Drawing, "Sheet1!$B$4", "Sheet1!$B$3")]
    [InlineData(Drawing, "</xdr:wsDr>", "<xdr:oneCellAnchor /></xdr:wsDr>")]
    [InlineData(Chart, "Sheet1!$A$3:$A$6", "Sheet1!$A$2:$A$6")]
    [InlineData(Chart, "val=\"4\"", "val=\"5\"")]
    [InlineData(Chart, "</c:chartSpace>", "")]
    public async Task ADamagedPartStopsTheSave(string part, string old, string text)
    {
        using var file = OpenBook();
        Done(new EditBook(file.Workbook).Editor.Insert(Nth(0), Range("A2"), ShiftKind.InsertRows));
        Damage(file, part, old, text);
        var before = await File.ReadAllBytesAsync(BookPath, Token);

        var failure = await Assert.ThrowsAsync<XlsxSaveException>(() => file.SaveAsync(BookPath, null, Token));

        Assert.Equal((XlsxSaveProblem.PartsChanged, part), (failure.Problem, failure.PartName));
        Assert.Equal(before, await File.ReadAllBytesAsync(BookPath, Token));
        (file.WrapPartWrite, file.AfterPackageWritten) = (null, null);
        Assert.Equal(["B3", "H1"], Refs(await SaveOver(file), Comments, "comment"));
    }

    [Fact]
    public async Task ADamagedPartOfBeforeStopsTheSaveToo()
    {
        using var file = OpenBook();
        var book = new EditBook(file.Workbook);
        Done(book.Editor.Delete(Nth(0), Range("A2"), ShiftKind.DeleteRows));
        await SaveOver(file);
        Done(book.Editor.Undo());
        Damage(file, Comments, "ref=\"B2\"", "ref=\"B3\"");

        Assert.Equal(Comments, (await Assert.ThrowsAsync<XlsxSaveException>(() => file.SaveAsync(BookPath, null, Token))).PartName);
        (file.WrapPartWrite, file.AfterPackageWritten) = (null, null);

        // The save that failed has not made anything of it.
        Assert.DoesNotContain((await SaveOver(file)).ChangedSince(Build()), name => name is not Sheet1 and not WorkbookPart);
    }

    [Fact]
    public async Task RenamingAHeaderRenamesTheTableColumn()
    {
        const string Table = "xl/tables/table1.xml";
        var original = StructureTests.TableFile().Build();
        await File.WriteAllBytesAsync(BookPath, original, Token);
        using var file = XlsxFile.Open(BookPath);
        file.ReadAll(Token);
        var book = new EditBook(file.Workbook);

        Done(book.Set("B1", "Größe_1"));
        Done(book.Editor.Insert(Nth(0), Range("A1"), ShiftKind.InsertRows));
        var saved = await SaveOver(file);

        saved.AssertHolds(file.Workbook);
        KeepForExcel("header-renamed", saved.Bytes);
        var columns = saved.Load(Table).GetElementsByTagName("tableColumn").OfType<XmlElement>().Select(e => e.GetAttribute("name"));
        Assert.Equal(["one", "Größe_1"], columns);
        Assert.Contains("<f>SUM(Table1[Größe_1])</f>", saved.Text(Sheet1), StringComparison.Ordinal);

        // The line break of a header is written as Excel does it.
        Done(book.Set("A2", "a\nb_x0041_"));
        saved = await SaveOver(file);
        saved.AssertHolds(file.Workbook);
        KeepForExcel("header-renamed-line-break", saved.Bytes);
        Assert.Equal("a_x000a_b_x005F_x0041_", saved.Load(Table).GetElementsByTagName("tableColumn").OfType<XmlElement>().First().GetAttribute("name"), ignoreCase: true);

        for (var i = 0; i < 3; i++)
        {
            Done(book.Editor.Undo());
        }

        saved = await SaveOver(file);
        using var restored = saved.Open();
        StructureTests.AssertRestored(StructureTests.Open(original).Workbook, restored.Workbook);
    }

    // Files for Excel: in D1 the sum of the column is to be 60 with each of the names.
    [Theory]
    [InlineData("signs", "[a]#'b @c, \"d\"", "SUM(Table1['[a']'#''b @c, \"d\"])")]
    [InlineData("space", " a ", "SUM(Table1[[ a ]])")]
    [InlineData("lines", "a\nb_x000A_", "SUM(Table1[a\nb_x005F_x000A_])")]
    public async Task AHeaderWithSignsIsReadByItsFormulaForExcel(string kind, string name, string formula)
    {
        await File.WriteAllBytesAsync(BookPath, StructureTests.TableFile().Build(), Token);
        using var file = XlsxFile.Open(BookPath);
        file.ReadAll(Token);
        var book = new EditBook(file.Workbook);

        Done(book.Set("B1", name));
        var saved = await SaveOver(file);

        KeepForExcel("header-with-" + kind, saved.Bytes);
        saved.AssertHolds(file.Workbook);
        Assert.Equal(formula, saved.Load(Sheet1).GetElementsByTagName("f").OfType<XmlElement>().Single().InnerText);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ShiftsOfAWorkbookWithoutAFileAreDoneOnce(bool isConverted)
    {
        using var files = new CsvFixture();
        using var file = isConverted ? XlsxFile.From(files.ReadText("1\n2\n3\n").Workbook) : XlsxFile.New("Sheet1");
        var book = new EditBook(file.Workbook);
        for (var i = 0; i < 3; i++)
        {
            Done(book.Set("A1", 7 + i));
            Done(book.Editor.Insert(Nth(0), Range("A1"), ShiftKind.InsertRows));
            (await SaveOver(file)).AssertHolds(file.Workbook);
            Assert.Empty(file.Workbook.Changes);
        }

        Done(book.Editor.Undo());
        (await SaveOver(file)).AssertHolds(file.Workbook);
        Assert.Equal((CellValue.Num(9), CellValue.Num(8)), (book["A1"], book["A2"]));
    }

    // A file can have as many as it likes, and a row that is inserted meets them all.
    [Fact]
    public async Task ManyNotesPicturesAndFormulasMoveInOnePass()
    {
        const string Note = "  <comment ref=\"H1\" authorId=\"1\"><text><r><rPr><b/></rPr><t>two</t></r></text></comment>\n";
        const string Edge = "<xdr:col>1</xdr:col><xdr:colOff>0</xdr:colOff>";
        var notes = string.Concat(Enumerable.Range(0, 200_000).Select(i => $"<comment ref=\"{new CellRef(100 + (i / 20), 10 + (i % 20))}\" authorId=\"1\"><text><t>x</t></text></comment>"));
        var shapes = string.Concat(Enumerable.Range(0, 50_000).Select(i => $"<v:shape id=\"n{i}\"><x:ClientData ObjectType=\"Note\"><x:Anchor>8, 15, {i}, 2, 10, 31, {i + 4}, 1</x:Anchor><x:Row>{100 + (i / 20)}</x:Row><x:Column>{10 + (i % 20)}</x:Column></x:ClientData></v:shape>"));
        var pictures = string.Concat(Enumerable.Range(0, 100_000).Select(i => $"<xdr:oneCellAnchor><xdr:from>{Edge}<xdr:row>{100 + i}</xdr:row><xdr:rowOff>0</xdr:rowOff></xdr:from><xdr:ext cx=\"1\" cy=\"1\"/><xdr:pic/><xdr:clientData/></xdr:oneCellAnchor>"));
        var series = string.Concat(Enumerable.Range(0, 50_000).Select(i => $"<c:ser><c:val><c:numRef><c:f>Sheet1!$A${100 + i}</c:f></c:numRef></c:val></c:ser>"));
        using var file = OpenBook(
            (Comments, Note, Note + notes),
            (Shapes, "</v:shape></xml>", "</v:shape>" + shapes + "</xml>"),
            (Drawing, "</xdr:wsDr>", pictures + "</xdr:wsDr>"),
            (Chart, "</c:barChart>", series + "</c:barChart>"));
        var book = new EditBook(file.Workbook);
        var clock = Stopwatch.StartNew();
        Done(book.Editor.Insert(Nth(0), Range("A50"), ShiftKind.InsertRows));
        var first = clock.ElapsedMilliseconds;
        clock.Restart();
        for (var i = 1; i < 20; i++)
        {
            Done(book.Editor.Insert(Nth(0), Range($"A{50 + (i * 3)}"), ShiftKind.InsertRows));
        }

        var others = clock.ElapsedMilliseconds;
        clock.Restart();
        var saved = await SaveOver(file);
        clock.Stop();

        // Only the first edit reads the parts.
        TestContext.Current.TestOutputHelper?.WriteLine($"first edit {first} ms, 19 others {others} ms, save {clock.ElapsedMilliseconds} ms");
        Assert.Equal(5, file.MovingPartsRead);
        Assert.InRange(first + others, 0, 30_000);
        Assert.Equal((200_002, "AD10120"), (Refs(saved, Comments, "comment").Length, Refs(saved, Comments, "comment")[^1]));
        Assert.Equal("Sheet1!$A$50119", Formulas(saved)[^1]);
        Assert.InRange(clock.ElapsedMilliseconds, 0, 20_000);
    }

    /// <summary>
    /// The file of the corpus with a shape that shows another cell than the one of the first note. With a thread of two in the place of that note, as Excel keeps one: the
    /// note says who wrote it by the id of the thread.
    /// </summary>
    private static byte[] NotesOfCorpus(bool hasThread)
    {
        const string Id = "{5B1F0A52-6C1D-4E2B-9A57-0D4C8E1F2A01}";
        const string Person = "{9C2E7D10-31A4-4F6E-8B0C-6A5D3E2F1B02}";
        const string Office = "http://schemas.microsoft.com/office/";
        var stream = new MemoryStream();
        stream.Write(File.ReadAllBytes(CorpusFile));
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Update, leaveOpen: true))
        {
            Change(Drawing, ("Rules!$C$4", "Rules!$C$5"));
            if (hasThread)
            {
                Change(Comments, ("<authors>", $"<authors><author>tc={Id}</author>"), ("authorId=\"0\"", "authorId=\"1\""), ("ref=\"B4\" authorId=\"1\"", "ref=\"B4\" authorId=\"0\""), ("The third rule.", "[Threaded comment]\n\nComment:\n    The third rule.\nReply:\n    Yes."));
                Change("xl/worksheets/_rels/sheet1.xml.rels", ("</Relationships>", $"<Relationship Id=\"rId9\" Type=\"{Office}2017/10/relationships/threadedComment\" Target=\"/{Threads}\"/></Relationships>"));
                Change("xl/_rels/workbook.xml.rels", ("</Relationships>", $"<Relationship Id=\"rId9\" Type=\"{Office}2017/10/relationships/person\" Target=\"/xl/persons/person.xml\"/></Relationships>"));
                Change("[Content_Types].xml", ("</Types>", $"<Override PartName=\"/{Threads}\" ContentType=\"application/vnd.ms-excel.threadedcomments+xml\"/><Override PartName=\"/xl/persons/person.xml\" ContentType=\"application/vnd.ms-excel.person+xml\"/></Types>"));
                Write(Threads, $"<ThreadedComments xmlns=\"{Office}spreadsheetml/2018/threadedcomments\"><threadedComment ref=\"B4\" dT=\"2026-01-01T10:00:00.00\" personId=\"{Person}\" id=\"{Id}\"><text>The third rule.</text></threadedComment><threadedComment ref=\"B4\" dT=\"2026-01-01T10:05:00.00\" personId=\"{Person}\" id=\"{{5B1F0A52-6C1D-4E2B-9A57-0D4C8E1F2A03}}\" parentId=\"{Id}\"><text>Yes.</text></threadedComment></ThreadedComments>");
                Write("xl/persons/person.xml", $"<personList xmlns=\"{Office}spreadsheetml/2018/threadedcomments\"><person displayName=\"Reviewer\" id=\"{Person}\" userId=\"Reviewer\" providerId=\"None\"/></personList>");
            }

            void Change(string name, params (string Old, string New)[] changes)
            {
                string text;
                using (var reader = new StreamReader(zip.GetEntry(name)!.Open()))
                {
                    text = reader.ReadToEnd();
                }

                foreach (var (old, now) in changes)
                {
                    Assert.Contains(old, text, StringComparison.Ordinal);
                    text = text.Replace(old, now, StringComparison.Ordinal);
                }

                zip.GetEntry(name)!.Delete();
                Write(name, text);
            }

            void Write(string name, string text)
            {
                using var writer = new StreamWriter(zip.CreateEntry(name).Open());
                writer.Write(text);
            }
        }

        return stream.ToArray();
    }

    private static string[] Refs(SavedPackage saved, string part, string element) => [.. saved.Load(part).GetElementsByTagName(element).OfType<XmlElement>().Select(e => e.GetAttribute("ref"))];

    private static string[] Formulas(SavedPackage saved) =>
        [.. saved.Load(Chart).GetElementsByTagName("*").OfType<XmlElement>().Where(e => e.LocalName is "f" or "sqref").Select(e => e.InnerText)];

    private static string TextLink(SavedPackage saved) => saved.Load(Drawing).GetElementsByTagName("xdr:sp").OfType<XmlElement>().Single().GetAttribute("textlink");

    /// <summary>The cell and the box of each note.</summary>
    private static string[] Boxes(SavedPackage saved) =>
        [.. saved.Load(Shapes).GetElementsByTagName("x:ClientData").OfType<XmlElement>().Select(e => $"{e["x:Row"]!.InnerText},{e["x:Column"]!.InnerText} [{string.Concat(e["x:Anchor"]!.InnerText.Where(c => !char.IsWhiteSpace(c)))}]")];

    /// <summary>The places of the pictures: column and offset, row and offset, of one corner or both.</summary>
    private static string[] Anchors(SavedPackage saved)
    {
        return [.. saved.Load(Drawing).GetElementsByTagName("*").OfType<XmlElement>().Where(e => e.LocalName is "oneCellAnchor" or "twoCellAnchor").Select(e => string.Join(' ', e.ChildNodes.OfType<XmlElement>().Where(c => c.LocalName is "from" or "to").Select(Corner)))];

        static string Corner(XmlElement corner)
        {
            var parts = corner.ChildNodes.OfType<XmlElement>().Select(e => e.InnerText).ToList();
            return $"{parts[0]}:{parts[1]},{parts[2]}:{parts[3]}";
        }
    }

    private static Task<SavedPackage> Save(XlsxFile file) => SavedPackage.SaveAsync(file, new XlsxSaveOptions(CachedValues: CachedValues.NotCurrent));

    private static void Damage(XlsxFile file, string part, string old, string text)
    {
        var isDone = false;
        file.WrapPartWrite = (name, stream) => name != part ? stream : new Rewriting(stream, bytes =>
        {
            var before = Encoding.UTF8.GetString(bytes);
            Assert.Contains(old, before, StringComparison.Ordinal);
            isDone = true;
            return Encoding.UTF8.GetBytes(before.Replace(old, text, StringComparison.Ordinal));
        });
        file.AfterPackageWritten = _ => Assert.True(isDone, "The part was not written.");
    }

    private XlsxFile OpenBook(params (string Part, string Old, string New)[] changes)
    {
        File.WriteAllBytes(BookPath, Build(changes));
        var file = XlsxFile.Open(BookPath);
        file.ReadAll(Token);
        return file;
    }

    private async Task<SavedPackage> SaveOver(XlsxFile file)
    {
        await file.SaveAsync(BookPath, new XlsxSaveOptions(CachedValues: CachedValues.NotCurrent), Token);
        return new SavedPackage(await File.ReadAllBytesAsync(BookPath, Token));
    }

    /// <summary>The edit is refused and changes nothing. Made all the same, as if nobody had asked the file, it cannot be saved.</summary>
    private async Task AssertRefused(XlsxFile file, EditBook book, MoveObstacle obstacle, Func<EditOutcome> edit)
    {
        var (marks, shifts, ask) = (book.Marks(), file.Workbook.Changes.Count, file.Workbook.ObstacleTo);
        var outcome = edit();
        Assert.Equal((EditRefusal.CannotMove, obstacle, 0), (outcome.Refusal, outcome.Obstacle, outcome.Changed.Count));
        Assert.Equal((marks, shifts), (book.Marks(), file.Workbook.Changes.Count));

        file.Workbook.ObstacleTo = null;
        Done(edit());
        file.Workbook.ObstacleTo = ask;
        await AssertNotSaved(file);
        Done(book.Editor.Undo());
    }

    private async Task AssertNotSaved(XlsxFile file)
    {
        var path = Path.Combine(_folder.Path, "copy.xlsx");
        var before = await File.ReadAllBytesAsync(BookPath, Token);
        foreach (var target in (string[])[path, BookPath])
        {
            var failure = await Assert.ThrowsAsync<XlsxSaveException>(() => file.SaveAsync(target, null, Token));
            Assert.Equal((XlsxSaveProblem.CellsMoved, null), (failure.Problem, failure.InnerException));
        }

        Assert.False(File.Exists(path));
        Assert.Equal(before, await File.ReadAllBytesAsync(BookPath, Token));
    }
}
