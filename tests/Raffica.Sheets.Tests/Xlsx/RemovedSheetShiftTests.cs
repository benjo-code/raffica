using System.Xml;
using Raffica.Sheets.Editing;
using Raffica.Sheets.Model;
using Raffica.Sheets.Tests.Editing;
using Raffica.Sheets.Tests.Support;
using Raffica.Sheets.Xlsx;
using Raffica.TestSupport;
using Xunit;
using static Raffica.Sheets.Tests.Editing.EditBook;
using static Raffica.Sheets.Tests.Support.ObjectBook;

namespace Raffica.Sheets.Tests.Xlsx;

/// <summary>
/// What belongs to cells is followed again from the start after several undos. A sheet whose cells moved can be gone by then, and its shifts count all the same: what
/// reads it stands on another sheet, and the sheet itself can come back.
/// </summary>
public sealed class RemovedSheetShiftTests : IDisposable
{
    private const string OtherDrawing = "xl/drawings/drawing2.xml";
    private const string OtherChart = "xl/charts/chart2.xml";

    private static readonly SheetId s_removed = Nth(0);
    private static readonly SheetId s_other = Nth(1);

    private readonly TempFolder _folder = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private string BookPath => Path.Combine(_folder.Path, "book.xlsx");

    public void Dispose() => _folder.Dispose();

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ShiftsOfARemovedSheetAreFollowedAgain(bool movesCellsToTheOther)
    {
        // The chart of the second sheet reads the first one, with series that stay when it goes. The first one has a picture in its header too.
        var content = Builder(
                (Sheet1, "<autoFilter ref=\"A1:C5\"/>", string.Empty),
                (Sheet1, "<legacyDrawing r:id=\"rId2\"/>", "<legacyDrawing r:id=\"rId2\"/><legacyDrawingHF r:id=\"rId5\"/>"))
            .Part("xl/drawings/vmlDrawing2.vml", "<xml xmlns:v=\"urn:schemas-microsoft-com:vml\"><v:shape id=\"LH\"><v:imagedata/></v:shape></xml>", ShapesType, Sheet1, XlsxBuilder.Rel + "/vmlDrawing")
            .Part(OtherDrawing, "<xdr:wsDr xmlns:xdr=\"http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing\"/>", DrawingType, "xl/worksheets/sheet2.xml", XlsxBuilder.Rel + "/drawing")
            .Part(
                OtherChart,
                "<c:chartSpace xmlns:c=\"http://schemas.openxmlformats.org/drawingml/2006/chart\">"
                    + string.Concat(((string[])["Sheet1!$A$2:$A$5", "Sheet1!$C$1", "Sheet2!$A$1"]).Select(formula => $"<c:ser><c:val><c:numRef><c:f>{formula}</c:f></c:numRef></c:val></c:ser>"))
                    + "</c:chartSpace>",
                ChartType,
                OtherDrawing,
                XlsxBuilder.Rel + "/chart")
            .Build();
        await File.WriteAllBytesAsync(BookPath, content, Token);
        using var file = XlsxFile.Open(BookPath);
        file.ReadAll(Token);
        var book = new EditBook(file.Workbook);

        Done(book.Editor.Insert(s_removed, Range("A2"), ShiftKind.InsertRows));
        if (movesCellsToTheOther)
        {
            Done(book.Editor.Move(s_removed, Range("C1"), s_other, At("D9")));
        }

        Done(book.Editor.DeleteSheet(s_removed));
        for (var i = 0; i < 2; i++)
        {
            Done(book.Editor.Insert(s_other, Range("A1"), ShiftKind.InsertRows));
        }

        Done(book.Editor.Undo());
        Done(book.Editor.Undo());
        Done(book.Editor.Insert(s_other, Range("A1"), ShiftKind.InsertRows));

        // With the sheet back, what was found out without it is still the base of the next answer.
        Done(book.Editor.Undo());
        Done(book.Editor.Undo());
        Done(book.Editor.Insert(s_other, Range("A1"), ShiftKind.InsertRows));
        await file.SaveAsync(BookPath, new XlsxSaveOptions(CachedValues: CachedValues.NotCurrent), Token);
        var saved = new SavedPackage(await File.ReadAllBytesAsync(BookPath, Token));

        Assert.Equal(["Sheet1!$A$3:$A$6", movesCellsToTheOther ? "Sheet2!$D$10" : "Sheet1!$C$1", "Sheet2!$A$2"], Texts(saved, OtherChart, "f"));
        Assert.Equal(["B3", "H1"], saved.Load(Comments).GetElementsByTagName("comment").OfType<XmlElement>().Select(each => each.GetAttribute("ref")));
        Assert.Equal(["2", "0"], Texts(saved, Shapes, "Row"));
        Assert.Equal(["Sheet1!$A$3:$A$6", "Sheet1!$B$3:$B$6"], Texts(saved, Chart, "f")[..2]);
        Assert.DoesNotContain("xl/drawings/vmlDrawing2.vml", saved.ChangedSince(content));
        saved.AssertHolds(file.Workbook);
        Assert.Equal(0, book.Editor.Failures);
    }

    // A shift gives the same whenever it is followed, so what the sheet is called by then is no matter.
    [Fact]
    public async Task AShiftIsFollowedWithTheNamesOfItsTime()
    {
        await File.WriteAllBytesAsync(BookPath, Build(), Token);
        using var file = XlsxFile.Open(BookPath);
        file.ReadAll(Token);
        var book = new EditBook(file.Workbook);

        Done(book.Editor.Insert(s_removed, Range("A2"), ShiftKind.InsertRows));
        Done(book.Editor.RenameSheet(s_removed, "Other"));
        for (var i = 0; i < 2; i++)
        {
            Done(book.Editor.Insert(s_other, Range("A1"), ShiftKind.InsertRows));
        }

        Done(book.Editor.Undo());
        Done(book.Editor.Undo());
        Done(book.Editor.Insert(s_other, Range("A1"), ShiftKind.InsertRows));
        Done(book.Editor.Undo());
        Done(book.Editor.Undo());
        await file.SaveAsync(BookPath, new XlsxSaveOptions(CachedValues: CachedValues.NotCurrent), Token);

        Assert.Equal(["Sheet1!$A$3:$A$6", "Sheet1!$B$3:$B$6"], Texts(new SavedPackage(await File.ReadAllBytesAsync(BookPath, Token)), Chart, "f")[..2]);
    }

    [Theory]
    [InlineData("generated-notes-chart-filter")]
    [InlineData("generated-objects")]
    [InlineData("generated-sheets")]
    [InlineData("poi-57838")]
    [InlineData("poi-60509")]
    public void NoFileOfTheCorpusLosesItsAnswer(string id)
    {
        var content = File.ReadAllBytes(Path.Combine(TestData.Root, "testdata", "sheets-corpus", id, id + ".xlsx"));
        var (ran, count) = (0, 1);
        for (var i = 0; i < count * 3; i++)
        {
            using var file = XlsxFile.Open(content);
            file.ReadAll(Token);
            var book = new EditBook(file.Workbook);
            var removed = file.Workbook.Sheets[i / 3];
            count = file.Workbook.Sheets.Count;

            // Some of the files have one sheet only.
            var added = book.Editor.AddSheet(count, "Added");
            Done(added);
            if (removed.Kind != SheetKind.Cells
                || book.Editor.Insert(removed.Id, Range(((string[])["A1", "A3", "A40"])[i % 3]), ShiftKind.InsertRows).Refusal != EditRefusal.None
                || book.Editor.DeleteSheet(removed.Id).Refusal != EditRefusal.None)
            {
                continue;
            }

            Insert();
            Insert();
            Done(book.Editor.Undo());
            Done(book.Editor.Undo());
            Insert();
            Assert.Equal(0, book.Editor.Failures);
            ran++;

            void Insert() => Done(book.Editor.Insert(added.Sheet!.Value, Range("A1"), ShiftKind.InsertRows));
        }

        Assert.NotEqual(0, ran);
    }

    private static string[] Texts(SavedPackage saved, string part, string name) =>
        [.. saved.Load(part).GetElementsByTagName("*").OfType<XmlElement>().Where(each => each.LocalName == name).Select(each => each.InnerText)];
}
