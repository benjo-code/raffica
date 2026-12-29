using System.Xml;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Reading;

/// <param name="RightToLeft">Whether the file shows the sheet from right to left. False until its first rows were read.</param>
internal sealed record SheetEntry(int Index, string Name, SheetKind Kind, SheetVisibility Visibility, bool RightToLeft);

internal sealed record TableEntry(int Sheet, string Name, CellRange Range);

/// <param name="Sheet">The sheet the name is limited to, null for the whole workbook.</param>
internal sealed record NameEntry(string Name, int? Sheet, string Formula, bool IsHidden);

/// <summary>What a workbook consists of. Immutable: any thread may read it. Sheets, names and external links are there from the start.</summary>
/// <param name="Tables">The tables of the sheets that were read to their end, in the order of the sheets.</param>
/// <param name="SheetsWithDrawings">The sheets of cells, of those read to their end, that hold a chart, picture or shape. Notes are none, and a chart sheet is told by its kind.</param>
/// <param name="ExternalLinks">The number of other workbooks this one refers to.</param>
/// <param name="IsComplete">Whether every sheet of cells was read to its end. Stays false when one of them cannot be read.</param>
internal sealed record WorkbookOutline(
    IReadOnlyList<SheetEntry> Sheets,
    IReadOnlyList<NameEntry> Names,
    IReadOnlyList<TableEntry> Tables,
    IReadOnlyList<int> SheetsWithDrawings,
    int ExternalLinks,
    bool IsComplete)
{
    public static WorkbookOutline Empty { get; } = new([], [], [], [], 0, false);

    /// <summary>The outline of a workbook of which no sheet was read yet.</summary>
    public static WorkbookOutline Of(Workbook workbook) => new(
        [.. workbook.Sheets.Select(EntryOf)],
        NamesOf(workbook),
        [],
        [],
        workbook.Unknown.Elements.Where(e => e.LocalName == "externalReferences").Sum(e => ReferencesIn(e.Xml)),
        !workbook.Sheets.Any(s => s.Kind == SheetKind.Cells));

    /// <summary>The outline with what a read step found out about a sheet.</summary>
    public WorkbookOutline With(Worksheet sheet, bool isComplete)
    {
        var outline = this;
        if (EntryOf(sheet) is var entry && entry != Sheets[sheet.Index])
        {
            outline = outline with { Sheets = [.. Sheets.Select(s => s.Index == entry.Index ? entry : s)] };
        }

        if (sheet.IsLoaded && sheet.Tables.Count > 0)
        {
            outline = outline with { Tables = [.. Tables.Where(t => t.Sheet < sheet.Index), .. TablesOf(sheet), .. Tables.Where(t => t.Sheet > sheet.Index)] };
        }

        if (sheet.IsLoaded && sheet.Unknown.Elements.Any(e => e.LocalName == "drawing"))
        {
            outline = outline with { SheetsWithDrawings = [.. SheetsWithDrawings.Append(sheet.Index).Distinct().Order()] };
        }

        return outline.IsComplete == isComplete ? outline : outline with { IsComplete = isComplete };
    }

    /// <summary>The outline after an edit that changed names or tables. The sheets and what lies on them stay.</summary>
    public WorkbookOutline After(Workbook workbook) => this with
    {
        Names = NamesOf(workbook),
        Tables = [.. workbook.Sheets.Where(sheet => sheet.IsLoaded).SelectMany(TablesOf)],
    };

    private static IReadOnlyList<NameEntry> NamesOf(Workbook workbook) => [.. workbook.Names.Select(n => new NameEntry(n.Name, n.SheetIndex, n.Formula, n.Hidden))];

    private static IEnumerable<TableEntry> TablesOf(Worksheet sheet) => sheet.Tables.Select(t => new TableEntry(sheet.Index, t.Name, t.Range));

    private static SheetEntry EntryOf(Worksheet sheet) => new(sheet.Index, sheet.Name, sheet.Kind, sheet.Visibility, sheet.View.RightToLeft);

    /// <summary>The number of references in the list of them, which the model keeps as text.</summary>
    private static int ReferencesIn(string xml)
    {
        using var reader = XmlReader.Create(new StringReader(xml));
        var count = 0;
        while (reader.Read())
        {
            count += reader is { NodeType: XmlNodeType.Element, LocalName: "externalReference" } ? 1 : 0;
        }

        return count;
    }
}
