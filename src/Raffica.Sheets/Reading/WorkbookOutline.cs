using System.Diagnostics.CodeAnalysis;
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
/// <param name="Sheets">The sheets in their order.</param>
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
    // Where each sheet stands, made by whoever asks first; two threads can make the same one.
    private Dictionary<SheetId, int>? _places;

    public static WorkbookOutline Empty { get; } = new([], [], [], [], 0, false);

    /// <summary>The sheets in their order.</summary>
    public IReadOnlyList<SheetEntry> Sheets
    {
        get;
        init => (field, _places) = (value, null);
    } = Sheets;

    /// <summary>What is shown in the place of a sheet that is gone: the active sheet of the workbook, or the first one of cells. <see cref="SheetId.None"/> for none.</summary>
    public SheetId SheetToShow { get; private init; }

    /// <summary>The sheet with this id.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The workbook has no such sheet.</exception>
    public SheetEntry Sheet(SheetId id) => TrySheet(id, out var sheet) ? sheet : throw new ArgumentOutOfRangeException(nameof(id));

    /// <summary>The sheet with this id. False for one that was deleted.</summary>
    public bool TrySheet(SheetId id, [NotNullWhen(true)] out SheetEntry? sheet)
    {
        sheet = PlaceOf(id) is >= 0 and var at ? Sheets[at] : null;
        return sheet is not null;
    }

    /// <summary>Where a sheet stands in <see cref="Sheets"/>, -1 when it is not there.</summary>
    public int PlaceOf(SheetId id)
    {
        if (_places is not { } places)
        {
            places = new Dictionary<SheetId, int>(Sheets.Count);
            for (var at = 0; at < Sheets.Count; at++)
            {
                places[Sheets[at].Id] = at;
            }

            _places = places;
        }

        return places.TryGetValue(id, out var place) ? place : -1;
    }

    /// <summary>The visible sheet directly to the right (1) or left (-1) of one, <see cref="SheetId.None"/> for none. To the right of a sheet that is not there is the first one.</summary>
    public SheetId NeighborOf(SheetId id, int step)
    {
        for (var at = PlaceOf(id) + step; at >= 0 && at < Sheets.Count; at += step)
        {
            if (Sheets[at].Visibility == SheetVisibility.Visible)
            {
                return Sheets[at].Id;
            }
        }

        return SheetId.None;
    }

    /// <summary>The outline of a workbook of which no sheet was read yet.</summary>
    public static WorkbookOutline Of(Workbook workbook) => new(
        [.. workbook.Sheets.Select(EntryOf)],
        NamesOf(workbook),
        [],
        [],
        workbook.Unknown.Elements.Where(e => e.LocalName == "externalReferences").Sum(e => ReferencesIn(e.Xml)),
        !workbook.Sheets.Any(s => s.Kind == SheetKind.Cells))
    {
        SheetToShow = workbook.FirstSheetToShow(),
    };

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
            var before = Sheets.Take(PlaceOf(sheet.Id)).Select(s => s.Id).ToHashSet();
            var others = Tables.Where(t => t.Sheet != sheet.Id).ToLookup(t => before.Contains(t.Sheet));
            outline = outline with { Tables = [.. others[true], .. TablesOf(sheet), .. others[false]] };
        }

        if (HasDrawing(sheet))
        {
            var drawn = SheetsWithDrawings.Append(sheet.Id).ToHashSet();
            outline = outline with { SheetsWithDrawings = [.. Sheets.Select(s => s.Id).Where(drawn.Contains)] };
        }

        return outline.IsComplete == isComplete ? outline : outline with { IsComplete = isComplete };
    }

    /// <summary>Whether the sheets of the workbook are these, in this order and with these names.</summary>
    public bool HasSheetsOf(Workbook workbook) => workbook.Sheets.Select(EntryOf).SequenceEqual(Sheets);

    /// <summary>The outline after an edit that changed the sheets, names or tables.</summary>
    /// <param name="isComplete">As <see cref="IsComplete"/>.</param>
    public WorkbookOutline After(Workbook workbook, bool isComplete) => this with
    {
        Sheets = HasSheetsOf(workbook) ? Sheets : [.. workbook.Sheets.Select(EntryOf)],
        Names = NamesOf(workbook),
        Tables = [.. workbook.Sheets.Where(sheet => sheet.IsLoaded).SelectMany(TablesOf)],
        SheetsWithDrawings = [.. workbook.Sheets.Where(HasDrawing).Select(sheet => sheet.Id)],
        SheetToShow = SheetToShowOf(workbook),
        IsComplete = isComplete,
    };

    /// <summary>The active sheet when it is visible, also one without cells, as the user can have been there; else the first one that a viewer shows.</summary>
    public static SheetId SheetToShowOf(Workbook workbook) =>
        workbook.TrySheet(workbook.ActiveSheet, out var active) && active.Visibility == SheetVisibility.Visible ? active.Id : workbook.FirstSheetToShow();

    private static bool HasDrawing(Worksheet sheet) => sheet is { Kind: SheetKind.Cells, IsLoaded: true } && sheet.Unknown.Elements.Any(e => e.LocalName == "drawing");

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
