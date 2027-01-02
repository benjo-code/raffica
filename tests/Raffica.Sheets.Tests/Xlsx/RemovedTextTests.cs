using System.Text;
using System.Xml;
using Raffica.Core.Saving;
using Raffica.Sheets.Editing;
using Raffica.Sheets.Model;
using Raffica.Sheets.Tests.Editing;
using Raffica.Sheets.Tests.Support;
using Raffica.Sheets.Xlsx;
using Raffica.TestSupport;
using SheetsCorpus;
using Xunit;
using static Raffica.Sheets.Tests.Editing.EditBook;

namespace Raffica.Sheets.Tests.Xlsx;

/// <summary>The shared strings after a sheet was removed: nothing is left of a text that no cell has any more, every other entry is where it was, and an undo brings all of them back.</summary>
public sealed class RemovedTextTests : IDisposable
{
    private const string Strings = "xl/sharedStrings.xml";

    // In every text that only the first sheet has.
    private const string Marker = "geheim";

    private const string Rich = "<r><rPr><b/></rPr><t>ge</t></r><r><t xml:space=\"preserve\">heim rich </t></r><rPh sb=\"0\" eb=\"2\"><t>" + Marker + " spoken</t></rPh><phoneticPr fontId=\"0\"/>";
    private const string RichElsewhere = "<r><rPr><i/></rPr><t xml:space=\"preserve\">both </t></r><r><t>&amp; &#13;here_x000D_</t></r>";

    private static readonly SheetId s_first = Nth(0);
    private static readonly SheetId s_second = Nth(1);

    private readonly TempFolder _folder = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private string BookPath => Path.Combine(_folder.Path, "book.xlsx");

    public void Dispose() => _folder.Dispose();

    [Fact]
    public async Task TheTextsOnlyTheRemovedSheetUsedAreGoneFromThePackage()
    {
        // A formula of the other sheet shows one of them, and then an error.
        using var file = Open(Book(null, Cells(0, 1, 2, 4, 5), $"<row r=\"1\">{Cell(0, 1)}<c r=\"B1\" t=\"str\"><f>Data!A1</f><v>{Marker} plain</v></c></row>"));
        var book = new EditBook(file.Workbook);
        Done(book.Editor.DeleteSheet(s_first));
        book.Run();

        var saved = await SaveAsync(file);

        AssertGone(saved);
        Assert.Contains(Strings, saved.Report!.Rewritten);

        // And it stays so, whatever is saved afterwards.
        Done(book.Editor.SetValues(s_second, At("C9"), Row("new")));
        AssertGone(await SaveAsync(file));
        AssertGone(await SavedPackage.SaveAsync(file));
    }

    [Fact]
    public async Task ATextAlsoUsedElsewhereStays()
    {
        var content = Book();
        using var file = Open(content);
        Done(new EditBook(file.Workbook).Editor.DeleteSheet(s_first));

        var saved = await SaveAsync(file);

        // The second sheet is not written anew, so its cells say the places they said.
        Assert.DoesNotContain("xl/worksheets/sheet2.xml", saved.ChangedSince(content));
        Assert.Equal(["", "both", "", "only here", "both & \rhere_x000D_", ""], Entries(saved).Select(entry => entry.InnerText));
        Assert.Equal(Entries(new SavedPackage(content))[4].OuterXml, Entries(saved)[4].OuterXml);
        using var again = saved.Open();
        Assert.Equal(["both", "only here", "both & \rhere\r"], again.Workbook.Sheets[0].Cells.CellsInRowOrder().Take(3).Select(at => again.Workbook.Sheets[0].Cells.Get(at.Row, at.Col).Text));
    }

    [Fact]
    public async Task WhatElseIsInTheTableStays()
    {
        const string Extension = "<extLst><ext uri=\"urn:x\"><x:si xmlns:x=\"urn:x\">a</x:si></ext></extLst>";
        var table = Table($"<!-- {Marker} -->" + Plain(Marker) + "<x:si xmlns:x=\"urn:x\"/>" + Plain("both") + Extension, " count=\"3\" uniqueCount=\"2\"");
        using var file = Open(Book(table, Cells(0, 1), Cells(1)));
        Done(new EditBook(file.Workbook).Editor.DeleteSheet(s_first));

        var saved = await SaveAsync(file);

        AssertGone(saved);
        var root = saved.Load(Strings).DocumentElement!;
        Assert.Equal(("3", "2"), (root.GetAttribute("count"), root.GetAttribute("uniqueCount")));
        Assert.Equal(["si", "x:si", "si", "extLst"], root.ChildNodes.OfType<XmlElement>().Select(each => each.Name));
        Assert.Contains(Extension, saved.Text(Strings), StringComparison.Ordinal);
    }

    [Fact]
    public async Task SaveUndoSaveBringsRichTextBack()
    {
        var content = Book();
        using var file = Open(content);
        var book = new EditBook(file.Workbook);
        var runs = RichTexts(file.Workbook);
        Assert.Equal(2, runs.Count);

        for (var i = 0; i < 2; i++)
        {
            Done(i == 0 ? book.Editor.DeleteSheet(s_first) : book.Editor.Redo());
            AssertGone(await SaveAsync(file));
            Done(book.Editor.Undo());

            var back = await SaveAsync(file);

            Assert.Equal(new SavedPackage(content)[Strings], back[Strings]);
            using var again = back.Open();
            Assert.Equal(runs, RichTexts(again.Workbook));
        }
    }

    [Fact]
    public async Task ATextTypedAfterwardsIsNotEmpty()
    {
        const string Text = Marker + " plain";
        using var file = Open(Book());

        // As the app does before the first edit: a text that is typed is then found among those of the file.
        Assert.True(file.Workbook.Strings.IndexTexts(() => false));
        var book = new EditBook(file.Workbook);
        Done(book.Editor.DeleteSheet(s_first));
        AssertGone(await SaveAsync(file));

        Done(book.Editor.SetValues(s_second, At("D4"), Row(Text)));
        Assert.Equal(0, file.Workbook.Strings.SharedIndexOf(file.Workbook.Sheet(s_second).Cells.TextId(3, 3)));
        var saved = await SaveAsync(file);

        Assert.Equal([Text, "both", "", "only here", "both & \rhere_x000D_", ""], Entries(saved).Select(entry => entry.InnerText));
        using (var again = saved.Open())
        {
            Assert.Equal(Text, again.Workbook.Sheets[0].Cells.Get(3, 3).Text);
        }

        // The cell is what keeps it.
        Done(book.Editor.Undo());
        AssertGone(await SaveAsync(file));
    }

    [Fact]
    public async Task WithoutARemovedSheetTheTableIsCopiedByteForByte()
    {
        var content = Book();
        using var file = Open(content);
        var book = new EditBook(file.Workbook);

        // A text that is gone from its cell, an added sheet, and one that came and went.
        Done(book.Editor.Clear(s_first, Range("A1"), ClearWhat.Contents));
        Done(book.Editor.AddSheet(1, "New"));
        Done(book.Editor.AddSheet(1, "Another"));
        Done(book.Editor.Undo());
        var saved = await SaveAsync(file);

        Assert.Equal(new SavedPackage(content)[Strings], saved[Strings]);
        Assert.DoesNotContain(Strings, saved.Report!.Rewritten);
    }

    [Fact]
    public async Task ARemovedSheetWithoutTextsOfItsOwnChangesNothing()
    {
        var content = Book(Table(Plain("both") + Plain("other")), Cells(1, 0), Cells(0, 1));
        using var file = Open(content);
        Done(new EditBook(file.Workbook).Editor.DeleteSheet(s_first));

        Assert.DoesNotContain(Strings, (await SaveAsync(file)).ChangedSince(content));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ATextThatTheSheetHadBeforeIsGoneToo(bool isMoved)
    {
        using var file = Open(Book());
        var book = new EditBook(file.Workbook);
        var all = Range("A1:F1");
        if (isMoved)
        {
            // Onto a sheet that no file ever has.
            var other = book.Editor.AddSheet(2, "Other").Sheet!.Value;
            Done(book.Editor.Move(s_first, all, other, At("A1")));
            Done(book.Editor.DeleteSheet(other));
        }
        else
        {
            // The file that the sheet is removed from has none of its texts in a cell.
            Done(book.Editor.Clear(s_first, all, ClearWhat.Contents));
            await SaveAsync(file);
            Done(book.Editor.DeleteSheet(s_first));
        }

        AssertGone(await SaveAsync(file));

        // Also in the save after that one, which knows of the sheet by the last one only.
        Done(book.Editor.SetValues(s_second, At("C9"), Row(1)));
        AssertGone(await SaveAsync(file));
        for (var i = isMoved ? 3 : 2; i >= 0; i--)
        {
            Done(book.Editor.Undo());
        }

        Assert.Contains(Marker, Encoding.UTF8.GetString((await SaveAsync(file))[Strings]), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ARecoveryCopyHasNoneOfTheTextsEither()
    {
        using var file = Open(Book());
        var book = new EditBook(file.Workbook);
        Done(book.Editor.DeleteSheet(s_first));
        AssertGone(await CopyAsync(file));

        await SaveAsync(file);
        AssertGone(await CopyAsync(file));

        // The copy of a workbook that has the sheet again has the texts, which its file has not.
        Done(book.Editor.Undo());
        var runs = RichTexts(file.Workbook);
        using var back = (await CopyAsync(file)).Open();
        Assert.Equal(runs, RichTexts(back.Workbook));
    }

    [Fact]
    public async Task ASheetThatWasNotReadKeepsItsTexts()
    {
        await File.WriteAllBytesAsync(BookPath, Book(), Token);
        using var file = XlsxFile.Open(BookPath);
        file.ReadSheet(file.Workbook.Sheets[0], Token);
        file.Workbook.RemoveSheet(s_first);

        await file.SaveAsync(BookPath, null, Token);
        await file.SaveAsync(BookPath, null, Token);

        var saved = new SavedPackage(await File.ReadAllBytesAsync(BookPath, Token));
        AssertGone(saved);
        file.ReadAll(Token);
        saved.AssertHolds(file.Workbook);
    }

    [Theory]
    [InlineData("<c r=\"A1\" t=\"s\"><v>1</v></c>", "both")]
    [InlineData("<c r=\"A1\" t=\"s\"><v xml:space=\"preserve\"> 1\n</v></c>", "both")]
    [InlineData("<c r=\"A1\" t=\"s\"><f>\"both\"</f><v>1</v></c>", "both")]
    [InlineData("<x:c xmlns:x=\"" + XlsxBuilder.Main + "\" t=\"s\"><x:v>1</x:v></x:c>", "both")]
    [InlineData("<c r=\"A1\" t=\"s\"/><c r=\"B1\"><v>1</v></c>", "")]
    [InlineData("<c r=\"A1\" t=\"str\"><v>1</v></c>", "")]
    public async Task ACellOfACopiedSheetIsFoundAsAReaderFindsIt(string cell, string expected)
    {
        var content = Book(Table(Plain(Marker) + Plain("both")), Cells(0, 1), $"<row r=\"1\">{cell}</row>");
        using var file = Open(content);
        Done(new EditBook(file.Workbook).Editor.DeleteSheet(s_first));

        var saved = await SaveAsync(file);

        Assert.DoesNotContain("xl/worksheets/sheet2.xml", saved.ChangedSince(content));
        Assert.Equal(["", expected], Entries(saved).Select(entry => entry.InnerText));
    }

    [Theory]
    [InlineData("only here", "only herf", false)]
    [InlineData("<t />", "<t>x</t>", false)]
    [InlineData("<si><t />", "<si><t /></si><si><t />", false)]
    [InlineData("<i />", "<b />", false)]
    [InlineData("only here", "only herf", true)]
    [InlineData("<t />", "<t>x</t>", true)]
    public async Task ADamagedTableStopsTheSave(string old, string text, bool isCopy)
    {
        var content = Book();
        using var file = Open(content);
        Done(new EditBook(file.Workbook).Editor.DeleteSheet(s_first));
        Stream Damage(string name, Stream stream) => name != Strings ? stream : new Rewriting(stream, bytes =>
        {
            var before = Encoding.UTF8.GetString(bytes);
            Assert.Contains(old, before, StringComparison.Ordinal);
            return Encoding.UTF8.GetBytes(before.Replace(old, text, StringComparison.Ordinal));
        });
        if (isCopy)
        {
            var frozen = file.Freeze();
            frozen.WrapPartWrite = Damage;
            AssertProblem(await Assert.ThrowsAsync<XlsxSaveException>(() => XlsxFile.WriteCopyAsync(frozen, BookPath, Token)));
        }
        else
        {
            file.WrapPartWrite = Damage;
            AssertProblem(await Assert.ThrowsAsync<XlsxSaveException>(() => file.SaveAsync(BookPath, null, Token)));
        }

        Assert.Equal(content, await File.ReadAllBytesAsync(BookPath, Token));
        file.WrapPartWrite = null;
        AssertGone(await SaveAsync(file));

        static void AssertProblem(XlsxSaveException failure) => Assert.Equal((XlsxSaveProblem.PartsChanged, Strings), (failure.Problem, failure.PartName));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AFailedOrCancelledSaveTakesNothingAway(bool isCancelled)
    {
        var content = Book();
        using var file = Open(content);
        var book = new EditBook(file.Workbook);
        Done(book.Editor.DeleteSheet(s_first));
        using var stop = new CancellationTokenSource();
        file.BeforeReplace = _ =>
        {
            if (!isCancelled)
            {
                throw new IOException("no");
            }

            stop.Cancel();
        };
        var failure = await Record.ExceptionAsync(() => file.SaveAsync(BookPath, null, stop.Token));

        Assert.True(isCancelled ? failure is OperationCanceledException : failure is SaveFailureException, failure?.ToString());
        Assert.Equal(content, await File.ReadAllBytesAsync(BookPath, Token));
        file.BeforeReplace = null;
        Done(book.Editor.Undo());
        Done(book.Editor.SetValues(s_second, At("C9"), Row(1)));
        Assert.Equal(new SavedPackage(content)[Strings], (await SaveAsync(file))[Strings]);
        Done(book.Editor.Undo());
        Done(book.Editor.DeleteSheet(s_first));
        AssertGone(await SaveAsync(file));
    }

    [Theory]
    [InlineData("row", false)]
    [InlineData("row", true)]
    [InlineData("rows of a row", true)]
    [InlineData("cell", false)]
    [InlineData("cell", true)]
    [InlineData("cell with a value", false)]
    [InlineData("cell with a value", true)]
    [InlineData("sheet", false)]
    [InlineData("sheet", true)]
    [InlineData("format", true)]
    [InlineData("rule", true)]
    [InlineData("validation", true)]
    [InlineData("view", true)]
    public async Task ATextThatOnlyKeptXmlSaysStays(string place, bool isWritten)
    {
        // What the model holds as XML, and a save writes back as it is.
        static string Alternative(string content) =>
            $"<mc:AlternateContent xmlns:mc=\"http://schemas.openxmlformats.org/markup-compatibility/2006\"><mc:Fallback>{content}</mc:Fallback></mc:AlternateContent>";
        const string Kept = "<c r=\"C1\" t=\"s\"><v>1</v></c>";
        var (row, before, after) = place switch
        {
            "row" => (Alternative(Kept), string.Empty, string.Empty),
            "rows of a row" => (Alternative(string.Empty) + Alternative(Kept), string.Empty, string.Empty),
            "cell" => ($"<c r=\"C1\" t=\"s\">{Alternative("<v>1</v>")}</c>", string.Empty, string.Empty),
            "cell with a value" => ($"<c r=\"C1\" t=\"s\"><v>2</v>{Alternative("<v>1</v>")}</c>", string.Empty, string.Empty),
            "sheet" => (string.Empty, string.Empty, Alternative($"<sheetData><row r=\"1\">{Kept}</row></sheetData>")),
            "format" => (string.Empty, string.Empty, $"<conditionalFormatting sqref=\"A1\"><cfRule type=\"expression\" priority=\"1\"><formula>TRUE</formula></cfRule>{Alternative(Kept)}</conditionalFormatting>"),
            "rule" => (string.Empty, string.Empty, $"<conditionalFormatting sqref=\"A1\"><cfRule type=\"expression\" priority=\"1\"><formula>TRUE</formula>{Alternative(Kept)}</cfRule></conditionalFormatting>"),
            "validation" => (string.Empty, string.Empty, $"<dataValidations count=\"1\"><dataValidation type=\"whole\" sqref=\"A1\">{Alternative(Kept)}<formula1>1</formula1></dataValidation></dataValidations>"),
            _ => (string.Empty, $"<sheetViews><sheetView workbookViewId=\"0\">{Alternative(Kept)}</sheetView></sheetViews>", string.Empty),
        };
        var table = Table(Plain(Marker) + Plain("kept") + Plain("both"));
        var content = new XlsxBuilder().Sheet(Cells(0, 1, 2), name: "Data").Sheet($"<row r=\"1\">{Cell(0, 2)}{row}</row>", before, after, "Home").SharedStrings().Part(Strings, table).Build();
        using var file = Open(content);
        var book = new EditBook(file.Workbook);
        Done(book.Editor.DeleteSheet(s_first));
        if (isWritten)
        {
            Done(book.Editor.SetValues(s_second, At("B9"), Row(1)));
        }

        var saved = await SaveAsync(file);

        Assert.Equal(isWritten, saved.ChangedSince(content).Contains("xl/worksheets/sheet2.xml"));
        Assert.Contains("<v>1</v>", saved.Text("xl/worksheets/sheet2.xml"), StringComparison.Ordinal);
        Assert.Equal(["", "kept", "both"], Entries(saved).Select(entry => entry.InnerText));
    }

    [Theory]
    [InlineData("<c r=\"A1\" t=\"s\"><v>3</v></c>", 2)]
    [InlineData("<c r=\"A1\" t=\"s\"><v>99999999999999999999</v></c>", 100)]
    [InlineData("<c r=\"A1\" t=\"s\"><v>1.0</v></c>", 100)]
    [InlineData("<c r=\"A1\" t=\"s\"><v>-1</v></c>", 100)]
    [InlineData("<c r=\"A1\" t=\"s\"><v>one</v></c>", 100)]
    public async Task AnEntryThatIsNotUnderstoodStopsTheSave(string cell, int max)
    {
        var content = Book(Table(Plain(Marker) + Plain("a") + Plain("b") + Plain("c")), Cells(0), $"<row r=\"1\">{cell}</row>");
        await File.WriteAllBytesAsync(BookPath, content, Token);
        using var file = XlsxFile.Open(BookPath, XlsxLimits.Default with { MaxSharedStrings = max });
        file.ReadSheet(file.Workbook.Sheets[0], Token);
        file.Workbook.RemoveSheet(s_first);

        var failure = await Assert.ThrowsAsync<SaveFailureException>(() => file.SaveAsync(BookPath, null, Token));

        Assert.Equal(SaveFailureReason.WriteFailed, failure.Reason);
        Assert.Equal(content, await File.ReadAllBytesAsync(BookPath, Token));
    }

    [Fact]
    public async Task AnEntryThatIsNotUnderstoodInKeptXmlStopsTheSaveToo()
    {
        const string Kept = "<x:a xmlns:x=\"urn:x\"><c r=\"C1\" t=\"s\"><v>1.0</v></c></x:a>";
        using var file = Open(Book(Table(Plain(Marker) + Plain("a")), Cells(0), $"<row r=\"1\">{Kept}</row>"));
        var book = new EditBook(file.Workbook);
        Done(book.Editor.DeleteSheet(s_first));
        Done(book.Editor.SetValues(s_second, At("B9"), Row(1)));

        Assert.Equal(SaveFailureReason.WriteFailed, (await Assert.ThrowsAsync<SaveFailureException>(() => file.SaveAsync(BookPath, null, Token))).Reason);
    }

    [Fact]
    public async Task WhereNobodyKnowsWhichTextsAreUsedNothingIsSaved()
    {
        // Behind the first sheet, which was read, is one whose cells cannot be.
        var content = Book(null, Cells(0), $"<row r=\"1\"><c r=\"A1\" t=\"s\"><v>1</v></c><{Marker}</row>");
        await File.WriteAllBytesAsync(BookPath, content, Token);
        using var file = XlsxFile.Open(BookPath);
        file.ReadSheet(file.Workbook.Sheets[0], Token);
        file.Workbook.RemoveSheet(s_first);

        var failure = await Assert.ThrowsAsync<SaveFailureException>(() => file.SaveAsync(BookPath, null, Token));

        Assert.DoesNotContain(Marker, failure.ToString(), StringComparison.Ordinal);
        Assert.Equal(content, await File.ReadAllBytesAsync(BookPath, Token));
    }

    [Fact]
    public async Task NoFileOfTheCorpusHasATextWithoutACellAfterASheetIsRemoved()
    {
        var root = Path.Combine(TestData.Root, "testdata", "sheets-corpus");
        var emptied = 0;
        foreach (var entry in CorpusManifest.Load(root).Files.Where(entry => !CorpusEntry.IsCsv(entry.Path)))
        {
            var content = await File.ReadAllBytesAsync(CorpusCheck.Resolve(root, entry.Path)!, Token);
            var original = new SavedPackage(content);
            using var file = Open(content);
            var book = new EditBook(file.Workbook);
            if (!original.Names.Contains(Strings) || file.Workbook.Sheets.FirstOrDefault(sheet => sheet.Cells.RowCount > 0 && book.Editor.DeleteSheet(sheet.Id).IsDone) is null)
            {
                continue;
            }

            var saved = await SaveAsync(file);
            KeepForExcel("texts " + entry.Id, saved.Bytes);
            using (var again = saved.Open())
            {
                var used = again.Workbook.Sheets
                    .SelectMany(sheet => sheet.Cells.CellsInRowOrder().Select(at => sheet.Cells.TextId(at.Row, at.Col)))
                    .Where(id => id >= 0).Select(again.Workbook.Strings.SharedIndexOf).ToHashSet();
                var (before, after) = (Entries(original), Entries(saved));
                Assert.Equal(before.Count, after.Count);
                for (var i = 0; i < before.Count; i++)
                {
                    if (before[i].LocalName == "si" && !used.Contains(i))
                    {
                        Assert.True(after[i].InnerXml.Length == 0 || after[i] is { InnerText: "", ChildNodes.Count: 1 }, $"{entry.Path}: {i}");
                        emptied += before[i].InnerText.Length > 0 ? 1 : 0;
                    }
                    else
                    {
                        Assert.Equal(before[i].OuterXml, after[i].OuterXml);
                    }
                }
            }

            Done(book.Editor.Undo());
            Assert.Equal(original[Strings], (await SaveAsync(file))[Strings]);
        }

        Assert.True(emptied > 50, $"{emptied} texts");
    }

    private XlsxFile Open(byte[] content)
    {
        File.WriteAllBytes(BookPath, content);
        var file = XlsxFile.Open(BookPath);
        file.ReadAll(Token);
        return file;
    }

    private async Task<SavedPackage> SaveAsync(XlsxFile file)
    {
        var report = await file.SaveAsync(BookPath, new XlsxSaveOptions(CachedValues: CachedValues.NotCurrent), Token);
        var saved = new SavedPackage(await File.ReadAllBytesAsync(BookPath, Token)) { Report = report };
        using var copy = saved.Open();
        SavedBook.AssertSame(file.Workbook, copy.Workbook, "saved");
        return saved;
    }

    private async Task<SavedPackage> CopyAsync(XlsxFile file)
    {
        var path = Path.Combine(_folder.Path, "copy.xlsx");
        await XlsxFile.WriteCopyAsync(file.Freeze(), path, Token);
        var saved = new SavedPackage(await File.ReadAllBytesAsync(path, Token));
        using var copy = saved.Open();
        SavedBook.AssertSame(file.Workbook, copy.Workbook, "copy");
        return saved;
    }

    private static void AssertGone(SavedPackage saved)
    {
        Assert.All(saved.Names, name => Assert.DoesNotContain(Marker, saved.Text(name), StringComparison.OrdinalIgnoreCase));

        // The marker in two runs.
        Assert.DoesNotContain("heim", saved.Text(Strings), StringComparison.Ordinal);
    }

    private static List<XmlElement> Entries(SavedPackage saved) => [.. saved.Load(Strings).DocumentElement!.ChildNodes.OfType<XmlElement>()];

    private static List<(CellRef At, string Text, string Xml)> RichTexts(Workbook workbook)
    {
        var sheet = workbook.Sheets[0];
        var texts = new List<(CellRef, string, string)>();
        foreach (var at in sheet.Cells.CellsInRowOrder())
        {
            if (sheet.Cells.TextId(at.Row, at.Col) is >= 0 and var id && workbook.Strings[id] is { RichXml: { } xml } text)
            {
                texts.Add((at, text.Text, xml));
            }
        }

        return texts;
    }

    /// <summary>The first sheet has every text but "only here", the second one the three without the marker.</summary>
    private static byte[] Book() => Book(null, Cells(0, 1, 2, 4, 5), Cells(1, 3, 4));

    private static byte[] Book(string? table, string first, string second)
    {
        table ??= Table(Plain(Marker + " plain") + Plain("both") + $"<si>{Rich}</si>" + Plain("only here") + $"<si>{RichElsewhere}</si>" + $"<si><t>{Marker} once more</t></si>");
        return new XlsxBuilder().Sheet(first, name: "Data").Sheet(second, name: "Home").SharedStrings().Part(Strings, table).Build();
    }

    private static string Table(string items, string attributes = "") => $"<sst xmlns=\"{XlsxBuilder.Main}\"{attributes}>{items}</sst>";

    private static string Plain(string text) => $"<si><t>{text}</t></si>";

    /// <summary>A row of cells with the entries of these places.</summary>
    private static string Cells(params int[] entries) => $"<row r=\"1\">{string.Concat(entries.Select((entry, col) => Cell(col, entry)))}</row>";

    private static string Cell(int col, int entry) => $"<c r=\"{(char)('A' + col)}1\" t=\"s\"><v>{entry}</v></c>";
}
