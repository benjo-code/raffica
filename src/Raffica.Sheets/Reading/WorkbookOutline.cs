using System.Xml;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Reading;

/// <param name="Index">Its place among the sheets, from 0.</param>
/// <param name="RightToLeft">Whether the file shows the sheet from right to left. False until its first rows were read.</param>
internal sealed record SheetEntry(SheetId Id, int Index, string Name, SheetKind Kind, SheetVisibility Visibility, bool RightToLeft);

internal sealed record TableEntry(SheetId Sheet, string Name, CellRange Range);

/// <param name="Sheet">The sheet the name is limited to, null for the whole workbook.</param>
internal sealed record NameEntry(string Name, SheetId? Sheet, string Formula, bool IsHidden);

/// <summary>What a workbook consists of. Immutable: any thread may read it. Sheets, names and external links are there from the start.</summary>
/// <param name="Tables">The tables of the sheets that were read to their end, in the order of the sheets.</param>
/// <param name="SheetsWithDrawings">The sheets of cells, of those read to their end, that hold a chart, picture or shape. Notes are none, and a chart sheet is told by its kind.</param>
/// <param name="ExternalLinks">The number of other workbooks this one refers to.</param>
/// <param name="IsComplete">Whether every sheet of cells was read to its end. Stays false when one of them cannot be read.</param>
internal sealed record WorkbookOutline(
    IReadOnlyList<SheetEntry> Sheets,
    IReadOnlyList<NameEntry> Names,
    IReadOnlyList<TableEntry> Tables,
    IReadOnlyList<SheetId> SheetsWithDrawings,
    int ExternalLinks,
    bool IsComplete)
{
    public static WorkbookOutline Empty { get; } = new([], [], [], [], 0, false);

    /// <summary>The sheet with this id.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The workbook has no such sheet.</exception>
    public SheetEntry Sheet(SheetId id) => Sheets.FirstOrDefault(sheet => sheet.Id == id) ?? throw new ArgumentOutOfRangeException(nameof(id));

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
        if (EntryOf(sheet) is var entry && entry != Sheet(sheet.Id))
        {
            outline = outline with { Sheets = [.. Sheets.Select(s => s.Id == entry.Id ? entry : s)] };
        }

        if (sheet.IsLoaded && sheet.Tables.Count > 0)
        {
            var before = Sheets.Take(sheet.Index).Select(s => s.Id).ToHashSet();
            var others = Tables.Where(t => t.Sheet != sheet.Id).ToLookup(t => before.Contains(t.Sheet));
            outline = outline with { Tables = [.. others[true], .. TablesOf(sheet), .. others[false]] };
        }

        if (sheet.IsLoaded && sheet.Unknown.Elements.Any(e => e.LocalName == "drawing"))
        {
            var drawn = SheetsWithDrawings.Append(sheet.Id).ToHashSet();
            outline = outline with { SheetsWithDrawings = [.. Sheets.Select(s => s.Id).Where(drawn.Contains)] };
        }

        return outline.IsComplete == isComplete ? outline : outline with { IsComplete = isComplete };
    }

    /// <summary>The outline after an edit that changed names or tables. The sheets and what lies on them stay.</summary>
    public WorkbookOutline After(Workbook workbook) => this with
    {
        Names = NamesOf(workbook),
        Tables = [.. workbook.Sheets.Where(sheet => sheet.IsLoaded).SelectMany(TablesOf)],
    };

    private static IReadOnlyList<NameEntry> NamesOf(Workbook workbook) => [.. workbook.Names.Select(n => new NameEntry(n.Name, n.Sheet, n.Formula, n.Hidden))];

    private static IEnumerable<TableEntry> TablesOf(Worksheet sheet) => sheet.Tables.Select(t => new TableEntry(sheet.Id, t.Name, t.Range));

    private static SheetEntry EntryOf(Worksheet sheet) => new(sheet.Id, sheet.Index, sheet.Name, sheet.Kind, sheet.Visibility, sheet.View.RightToLeft);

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
