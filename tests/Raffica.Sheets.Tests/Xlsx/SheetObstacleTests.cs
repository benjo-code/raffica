using System.Diagnostics.CodeAnalysis;
using Raffica.Sheets.Editing;
using Raffica.Sheets.Model;
using Raffica.Sheets.Tests.Editing;
using Raffica.Sheets.Tests.Support;
using Raffica.Sheets.Xlsx;
using Xunit;
using static Raffica.Sheets.Tests.Editing.EditBook;

namespace Raffica.Sheets.Tests.Xlsx;

/// <summary>What of a file names a sheet and cannot follow when it gets another name or goes: then neither is done. A new sheet and another order are nothing to it.</summary>
public sealed class SheetObstacleTests
{
    private const string Microsoft = "http://schemas.microsoft.com/office/";
    private const string Controls = "<xml xmlns:v=\"urn:schemas-microsoft-com:vml\" xmlns:x=\"urn:schemas-microsoft-com:office:excel\"><v:shape><x:ClientData ObjectType=\"Drop\"><x:FmlaRange>Data!$A$1:$A$3</x:FmlaRange></x:ClientData></v:shape></xml>";
    private const string Sparklines =
        $"<extLst><ext uri=\"{{05C60535-1F16-4fd2-B633-F4F36F0B64E0}}\" xmlns:x14=\"{Microsoft}spreadsheetml/2009/9/main\"><x14:sparklineGroups xmlns:xm=\"{Microsoft}excel/2006/main\"><x14:sparklineGroup><x14:sparklines><x14:sparkline><xm:f>Data!A1:A3</xm:f><xm:sqref>B1</xm:sqref></x14:sparkline></x14:sparklines></x14:sparklineGroup></x14:sparklineGroups></ext></extLst>";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>A part besides those of the book: what it is, whose it is, and what it says; then the answer for Data and for Home.</summary>
    public static TheoryData<string, string, string, string, MoveObstacle, MoveObstacle> Parts => new()
    {
        // Form controls, ActiveX and programs of others, wherever they are.
        { "application/vnd.ms-excel.controlproperties+xml", SheetBook.Home, XlsxBuilder.Rel + "/ctrlProp", "<formControlPr/>", MoveObstacle.Controls, MoveObstacle.Controls },
        { "application/vnd.ms-office.activeX+xml", SheetBook.Home, XlsxBuilder.Rel + "/control", "<x/>", MoveObstacle.Controls, MoveObstacle.Controls },
        { "application/vnd.ms-office.webextension+xml", "", "urn:x", "<x/>", MoveObstacle.Controls, MoveObstacle.Controls },
        { ObjectBook.ShapesType, SheetBook.Home, XlsxBuilder.Rel + "/vmlDrawing", Controls, MoveObstacle.Controls, MoveObstacle.Controls },

        // A pivot table that stands on the sheet or reads it, and one that does not say what it reads.
        { "application/xml", SheetBook.Data, XlsxBuilder.Rel + "/pivotTable", "<x/>", MoveObstacle.PivotTable, MoveObstacle.None },
        { "application/xml", SheetBook.WorkbookPart, XlsxBuilder.Rel + "/pivotCacheDefinition", Cache("ref=\"A1:B3\" sheet=\"Data\""), MoveObstacle.PivotTable, MoveObstacle.None },
        { "application/xml", SheetBook.WorkbookPart, XlsxBuilder.Rel + "/pivotCacheDefinition", Cache("ref=\"A1:B3\" sheet=\"DATA\""), MoveObstacle.PivotTable, MoveObstacle.None },
        { "application/xml", SheetBook.WorkbookPart, XlsxBuilder.Rel + "/pivotCacheDefinition", Cache("name=\"Sales\""), MoveObstacle.PivotTable, MoveObstacle.PivotTable },
        { "application/xml", SheetBook.WorkbookPart, XlsxBuilder.Rel + "/pivotCacheDefinition", Cache("name=\"own\" sheet=\"Last\""), MoveObstacle.PivotTable, MoveObstacle.PivotTable },
        { "application/xml", SheetBook.WorkbookPart, XlsxBuilder.Rel + "/pivotCacheDefinition", "<x", MoveObstacle.Other, MoveObstacle.Other },

        // Cells of other programs and queries that read cells.
        { "application/xml", SheetBook.WorkbookPart, XlsxBuilder.Rel + "/volatileDependencies", "<x/>", MoveObstacle.Other, MoveObstacle.Other },
        { "application/xml", SheetBook.WorkbookPart, XlsxBuilder.Rel + "/connections", "<x><parameter cell=\"Data!A1\"/></x>", MoveObstacle.Other, MoveObstacle.Other },
        { "application/xml", SheetBook.WorkbookPart, XlsxBuilder.Rel + "/connections", "<x><rangePr sourceName=\"g_data\"/></x>", MoveObstacle.Other, MoveObstacle.Other },
        { "application/xml", SheetBook.WorkbookPart, XlsxBuilder.Rel + "/connections", "<x><parameter/></x>", MoveObstacle.None, MoveObstacle.None },

        // What nobody knows here, on any sheet.
        { "application/xml", SheetBook.Home, Microsoft + "2007/relationships/slicer", "<x/>", MoveObstacle.Other, MoveObstacle.Other },
        { "application/xml", SheetBook.Home, Microsoft + "2011/relationships/timeline", "<x/>", MoveObstacle.Other, MoveObstacle.Other },
        { "application/xml", SheetBook.Home, XlsxBuilder.Rel + "/printerSettings", "<x/>", MoveObstacle.None, MoveObstacle.None },
    };

    [Theory]
    [MemberData(nameof(Parts))]
    public void WhatNamesASheetAndCannotFollowStandsInTheWay(string type, string owner, string relationship, string content, MoveObstacle data, MoveObstacle home)
    {
        using var file = Open(SheetBook.Builder().Part("xl/x/part1.xml", content, type, owner, relationship), out var book);

        foreach (var (sheet, obstacle) in ((int, MoveObstacle)[])[(0, data), (1, home)])
        {
            AssertAnswer(book, obstacle, () => book.Editor.RenameSheet(Nth(sheet), "New"));
            AssertAnswer(book, obstacle, () => book.Editor.DeleteSheet(Nth(sheet)));
        }

        AddAndMove(book);
    }

    [Fact]
    public void AddAndMoveIgnoreThem()
    {
        using var file = Open(
            SheetBook.Builder()
                .Part("xl/x/part1.xml", "<formControlPr/>", "application/vnd.ms-excel.controlproperties+xml", SheetBook.Home, XlsxBuilder.Rel + "/ctrlProp")
                .Part("xl/x/part2.xml", Cache("name=\"Sales\""), "application/xml", SheetBook.WorkbookPart, XlsxBuilder.Rel + "/pivotCacheDefinition")
                .Part("xl/x/part3.xml", "<x/>", "application/xml", SheetBook.WorkbookPart, XlsxBuilder.Rel + "/volatileDependencies")
                .Part(SheetBook.Chart, "<damaged", ObjectBook.ChartType),
            out var book);
        file.Workbook.ObstacleToSheetChange = _ => throw new InvalidOperationException("Nobody has to ask.");

        AddAndMove(book);
        Assert.Empty(file.Workbook.Changes);
    }

    // A pivot table that reads a sheet that is not there would begin to read the renamed one.
    [Fact]
    public void ANameThatAPivotTableReadsIsNotGiven()
    {
        using var file = Open(SheetBook.Builder().Part("xl/x/part1.xml", Cache("ref=\"A1:B3\" sheet=\"Former\""), "application/xml", SheetBook.WorkbookPart, XlsxBuilder.Rel + "/pivotCacheDefinition"), out var book);

        AssertAnswer(book, MoveObstacle.PivotTable, () => book.Editor.RenameSheet(Nth(0), "former"));
        AssertAnswer(book, MoveObstacle.None, () => book.Editor.RenameSheet(Nth(0), "New"));
    }

    // Any other formula in an extension is not followed, and a sparkline would show the cells of nobody. Those of a deleted sheet go with it.
    [Theory]
    [InlineData(Sparklines)]
    [InlineData("<extLst><ext uri=\"{1}\" xmlns:x=\"urn:x\"><x:formula1>1</x:formula1></ext></extLst>")]
    public void AnExtensionWithFormulasStandsInTheWay(string extension)
    {
        using var file = Open(SheetBook.Builder().Sheet(name: "More", after: extension), out var book);

        foreach (var sheet in (int[])[0, 1])
        {
            AssertAnswer(book, MoveObstacle.NewerRules, () => book.Editor.RenameSheet(Nth(sheet), "New"));
            AssertAnswer(book, MoveObstacle.NewerRules, () => book.Editor.DeleteSheet(Nth(sheet)));
        }

        AssertAnswer(book, MoveObstacle.NewerRules, () => book.Editor.RenameSheet(Nth(3), "New"));
        AddAndMove(book);
        Done(book.Editor.DeleteSheet(Nth(3)));
        Done(book.Editor.RenameSheet(Nth(0), "New"));
    }

    [Theory]
    [InlineData("<dataConsolidate><dataRefs count=\"1\"><dataRef ref=\"A1:B2\" sheet=\"Data\"/></dataRefs></dataConsolidate>", true)]
    [InlineData("<dataConsolidate><dataRefs count=\"1\"><dataRef ref=\"A1:B2\" sheet=\"New\"/></dataRefs></dataConsolidate>", false)]
    [InlineData("<dataConsolidate/>", false)]
    public void CellsThatAreConsolidatedStandInTheWay(string xml, bool isRefused)
    {
        using var file = Open(SheetBook.Builder().Sheet(name: "More", after: xml), out var book);

        AssertAnswer(book, isRefused ? MoveObstacle.Other : MoveObstacle.None, () => book.Editor.RenameSheet(Nth(0), "Fresh"));
        AssertAnswer(book, isRefused ? MoveObstacle.Other : MoveObstacle.None, () => book.Editor.DeleteSheet(Nth(0)));
        AssertAnswer(book, xml.Contains("New", StringComparison.Ordinal) ? MoveObstacle.Other : MoveObstacle.None, () => book.Editor.RenameSheet(Nth(2), "New"));
    }

    // What Excel makes of these was not asked. In a rename all of them follow.
    [Theory]
    [InlineData("<c:cat><c:strRef><c:f>Data!$A$1:$A$3</c:f></c:strRef></c:cat>", MoveObstacle.Chart, "'N w'!$A$1:$A$3")]
    [InlineData("<c:yVal><c:numRef><c:f>Data!$A$1:$A$3</c:f></c:numRef></c:yVal>", MoveObstacle.Chart, "'N w'!$A$1:$A$3")]
    [InlineData("<c:extLst><c:f>[0]!g_data</c:f></c:extLst>", MoveObstacle.Chart, null)]
    [InlineData("<c:tx><c:strRef><c:f>Data!own</c:f></c:strRef></c:tx>", MoveObstacle.Chart, "'N w'!own")]
    [InlineData("<c:tx><c:strRef><c:f>$A$1</c:f></c:strRef></c:tx>", MoveObstacle.Chart, null)]
    [InlineData("<c:tx><c:strRef><c:f>Data!$A$1+(</c:f></c:strRef></c:tx>", MoveObstacle.Chart, "")]
    [InlineData("<c:tx><c:strRef><c:f>Last!$A$1+(</c:f></c:strRef></c:tx>", MoveObstacle.None, null)]
    [InlineData("<c:tx><c:strRef><c:f>Data:Last!$A$1</c:f></c:strRef></c:tx>", MoveObstacle.Chart, "")]
    [InlineData("<c:tx><c:strRef><c:f>'N w'!$A$1</c:f></c:strRef></c:tx>", MoveObstacle.None, "")]
    public void AFormulaOfAChartThatCannotFollowStandsInTheWay(string series, MoveObstacle deleted, string? renamed)
    {
        var builder = SheetBook.Builder(series);
        using var file = Open(builder, out var book);

        AssertAnswer(book, deleted, () => book.Editor.DeleteSheet(Nth(0)));
        AssertAnswer(book, renamed is { Length: 0 } ? MoveObstacle.Chart : MoveObstacle.None, () => book.Editor.RenameSheet(Nth(0), "N w"));
        if (renamed is { Length: > 0 })
        {
            Done(book.Editor.RenameSheet(Nth(0), "N w"));
            Assert.Equal(renamed, new MovedParts(builder.Build(), file.Workbook).Texts(SheetBook.Chart, "f")[^1]);
        }
    }

    // Of a formula that cannot be read only its words are known.
    [Theory]
    [InlineData("[0]!RATE+(", MoveObstacle.Chart)]
    [InlineData("1+(rate", MoveObstacle.Chart)]
    [InlineData("[0]!rate2+(", MoveObstacle.None)]
    [InlineData("[0]!my.rate+(", MoveObstacle.None)]
    public void ALostNameInAFormulaThatCannotBeReadStandsInTheWay(string formula, MoveObstacle deleted)
    {
        using var file = Open(SheetBook.Builder($"<c:tx><c:strRef><c:f>{formula}</c:f></c:strRef></c:tx>", names: "<definedName name=\"rate\">Data!$A$1</definedName>"), out var book);

        AssertAnswer(book, deleted, () => book.Editor.DeleteSheet(Nth(0)));
        AssertAnswer(book, MoveObstacle.None, () => book.Editor.RenameSheet(Nth(0), "New"));
    }

    [Theory]
    [InlineData("cellRange=\"Data!$A$1:$B$2\"")]
    [InlineData("cellRange=\"g_data\"")]
    public void APictureOfCellsStandsInTheWay(string camera)
    {
        using var file = Open(SheetBook.Builder(shape: $"><xdr:cameraTool {camera}/></xdr:sp><xdr:sp"), out var book);

        AssertAnswer(book, MoveObstacle.Picture, () => book.Editor.DeleteSheet(Nth(0)));
        AssertAnswer(book, MoveObstacle.None, () => book.Editor.RenameSheet(Nth(0), "New"));
    }

    [Theory]
    [InlineData(SheetBook.Chart, ObjectBook.ChartType, MoveObstacle.Chart)]
    [InlineData(SheetBook.Drawing, ObjectBook.DrawingType, MoveObstacle.Picture)]
    public void ADamagedPartStandsInTheWay(string part, string type, MoveObstacle obstacle)
    {
        using var file = Open(SheetBook.Builder().Part(part, "<damaged", type), out var book);

        AssertAnswer(book, obstacle, () => book.Editor.RenameSheet(Nth(2), "New"));
        AssertAnswer(book, obstacle, () => book.Editor.DeleteSheet(Nth(2)));
    }

    // A macro sheet has formulas in its cells, and a sheet of a kind nobody knows may have them. A dialog has none but those of its controls, which are found for themselves.
    [Theory]
    [InlineData("http://schemas.microsoft.com/office/2006/relationships/xlMacrosheet", true)]
    [InlineData("http://schemas.microsoft.com/office/2006/relationships/xlIntlMacrosheet", true)]
    [InlineData("urn:raffica:test", true)]
    [InlineData(XlsxBuilder.Rel + "/dialogsheet", false)]
    [InlineData(XlsxBuilder.Rel + "/chartsheet", false)]
    public void ASheetWhoseFormulasAreNotReadStandsInTheWayAsLongAsItIsThere(string type, bool isRefused)
    {
        var obstacle = isRefused ? MoveObstacle.Other : MoveObstacle.None;
        using var file = Open(WithSheets(type), out var book);

        foreach (var sheet in (int[])[0, 1])
        {
            AssertAnswer(book, obstacle, () => book.Editor.RenameSheet(Nth(sheet), "New"));
            AssertAnswer(book, obstacle, () => book.Editor.DeleteSheet(Nth(sheet)));
        }

        // Its own formulas can say its name.
        AssertAnswer(book, obstacle, () => book.Editor.RenameSheet(Nth(2), "New"));
        AddAndMove(book);

        // One that goes takes its formulas along, but not those of another one.
        Done(book.Editor.DeleteSheet(Nth(2)));
        AssertAnswer(book, MoveObstacle.None, () => book.Editor.RenameSheet(Nth(0), "New"));
        AssertAnswer(book, MoveObstacle.None, () => book.Editor.DeleteSheet(Nth(0)));
        Done(book.Editor.Undo());
        AssertAnswer(book, obstacle, () => book.Editor.RenameSheet(Nth(0), "New"));

        using var other = Open(WithSheets(type, type), out var second);
        AssertAnswer(second, obstacle, () => second.Editor.DeleteSheet(Nth(2)));
    }

    // A file that is closed asks nobody any more.
    [Fact]
    public void AnAddedSheetHasNoPartsAndAClosedFileNoAnswer()
    {
        var file = Open(SheetBook.Builder(), out var book);
        Done(book.Editor.AddSheet(3, "Added"));
        Done(book.Editor.RenameSheet(Nth(3), "New"));
        Done(book.Editor.DeleteSheet(Nth(3)));
        Assert.NotNull(file.Workbook.ObstacleToSheetChange);

        file.Dispose();
        Assert.Null(file.Workbook.ObstacleToSheetChange);
    }

    /// <summary>Two sheets of cells and behind them one of each type, which reads the first.</summary>
    private static XlsxBuilder WithSheets(params string[] types)
    {
        var builder = new XlsxBuilder().Sheet().Sheet().Part(
            SheetBook.WorkbookPart,
            $"<workbook xmlns=\"{XlsxBuilder.Main}\" xmlns:r=\"{XlsxBuilder.Rel}\"><sheets><sheet name=\"Data\" sheetId=\"1\" r:id=\"rId1\"/><sheet name=\"Home\" sheetId=\"2\" r:id=\"rId2\"/>"
            + string.Concat(types.Select((_, i) => $"<sheet name=\"Other{i}\" sheetId=\"{i + 3}\" r:id=\"rId{i + 3}\"/>")) + "</sheets></workbook>",
            "application/vnd.ms-excel.sheet.macroEnabled.main+xml");
        foreach (var (i, type) in types.Index())
        {
            builder.Part($"xl/macrosheets/sheet{i + 1}.xml", "<x><sheetData><row r=\"1\"><c r=\"A1\"><f>Data!A1</f></c></row></sheetData></x>", "application/xml", SheetBook.WorkbookPart, type);
        }

        return builder;
    }

    private static string Cache(string source) => $"<pivotCacheDefinition xmlns=\"{XlsxBuilder.Main}\"><cacheSource type=\"worksheet\"><worksheetSource {source}/></cacheSource></pivotCacheDefinition>";

    private static XlsxFile Open(XlsxBuilder builder, [NotNull] out EditBook? book)
    {
        var file = XlsxFile.Open(builder.Build());
        file.ReadAll(Token);
        book = new EditBook(file.Workbook);
        return file;
    }

    private static void AssertAnswer(EditBook book, MoveObstacle obstacle, Func<EditOutcome> edit)
    {
        var (marks, changes) = (book.Marks(), book.Workbook.Changes.Count);
        var outcome = edit();
        Assert.Equal((obstacle == MoveObstacle.None ? EditRefusal.None : EditRefusal.CannotChangeSheet, obstacle), (outcome.Refusal, outcome.Obstacle));
        if (outcome.Refusal == EditRefusal.None)
        {
            Done(book.Editor.Undo());
        }
        else
        {
            Assert.Equal(marks, book.Marks());
        }

        Assert.Equal(changes, book.Workbook.Changes.Count);
        Assert.Equal(0, book.Editor.Failures);
    }

    private static void AddAndMove(EditBook book)
    {
        Done(book.Editor.AddSheet(1, "Added"));
        Done(book.Editor.MoveSheet(Nth(0), book.Workbook.Sheets.Count - 1));
        Done(book.Editor.Undo());
        Done(book.Editor.Undo());
    }
}
