namespace Raffica.Sheets.Model;

// Two records of this file with equal lists are not equal by ==, because a list is compared by reference: WorkbookComparer compares them by content.

/// <summary>A defined name. <paramref name="SheetIndex"/> is the zero-based sheet it is limited to, null for the whole workbook.</summary>
public sealed record DefinedName(string Name, int? SheetIndex, string Formula, bool Hidden, IReadOnlyList<RawAttr> OtherAttributes);

/// <summary>How the workbook is calculated.</summary>
public sealed record CalcSettings(bool Manual, bool FullCalcOnLoad, IReadOnlyList<RawAttr> OtherAttributes)
{
    /// <summary>
    /// Whether the stored results do not count when the file is opened: it asks for a calculation once, or for one each time (<c>forceFullCalc</c>). Excel takes no
    /// notice of <c>calcCompleted</c>.
    /// </summary>
    public bool AsksForCalculation => FullCalcOnLoad || OtherAttributes.Any(a => a.Prefix.Length == 0 && a.LocalName == "forceFullCalc" && a.Value is "1" or "true");
}

/// <summary>What a row has of its own. The height is in points.</summary>
public sealed record RowInfo(double? Height, bool CustomHeight, bool Hidden, int? Style, int OutlineLevel, bool Collapsed, IReadOnlyList<RawAttr> OtherAttributes)
{
    /// <summary>The children that are no cells (an extension).</summary>
    public string? ChildXml { get; init; }

    /// <summary>Whether it says nothing a row without one does not have.</summary>
    internal bool IsDefault =>
        this is { Height: null, CustomHeight: false, Hidden: false, Style: null, OutlineLevel: 0, Collapsed: false, ChildXml: null, OtherAttributes.Count: 0 };
}

/// <summary>What the columns from <paramref name="Min"/> to <paramref name="Max"/> (zero-based, both inside) have in common. The width is in characters of the default font.</summary>
public sealed record ColumnInfo(int Min, int Max, double? Width, bool CustomWidth, bool Hidden, int Style, IReadOnlyList<RawAttr> OtherAttributes);

/// <summary>How a sheet is shown. <paramref name="Xml"/> is the <c>sheetViews</c> element as the file has it.</summary>
public sealed record SheetView(int FrozenRows, int FrozenColumns, int ZoomPercent, bool ShowGridLines, bool RightToLeft, string? Xml)
{
    // The three places follow from the XML. A save takes them from there again, so setting one alone changes nothing in a file.

    /// <summary>
    /// The first frozen row and column of panes that were frozen while the sheet was scrolled, else the first cell. In a direction without frozen cells it
    /// says where the sheet was scrolled to, and <see cref="ScrollStart"/> does not count there.
    /// </summary>
    public CellRef FrozenFrom { get; init; }

    /// <summary>The first cell of the part that scrolls, as the sheet was left. Null when the file does not say it.</summary>
    public CellRef? ScrollStart { get; init; }

    /// <summary>The cell for the input, as the sheet was left. Null when the file does not say it.</summary>
    public CellRef? ActiveCell { get; init; }
}

/// <summary>The colour rules of some ranges.</summary>
public sealed record ConditionalFormat(IReadOnlyList<CellRange> Ranges, IReadOnlyList<ConditionalRule> Rules)
{
    /// <summary>What the element has besides its ranges, for example that it belongs to a pivot table.</summary>
    public IReadOnlyList<RawAttr> OtherAttributes { get; init; } = [];

    /// <summary>The children that are no rules (an extension).</summary>
    public string? ChildXml { get; init; }
}

/// <summary>One colour rule. <paramref name="ChildXml"/> keeps its colour scale, data bar, icon set and extension.</summary>
public sealed record ConditionalRule(
    string Type,
    int Priority,
    int? DxfId,
    bool StopIfTrue,
    string? Operator,
    IReadOnlyList<string> Formulas,
    IReadOnlyList<RawAttr> OtherAttributes,
    string? ChildXml);

/// <summary>What may be entered into some ranges.</summary>
public sealed record DataValidation(
    IReadOnlyList<CellRange> Ranges,
    string Type,
    string? Operator,
    string? Formula1,
    string? Formula2,
    IReadOnlyList<RawAttr> OtherAttributes)
{
    /// <summary>The children that are no formulas: Excel keeps some lists in an extension with an alternative.</summary>
    public string? ChildXml { get; init; }
}

/// <summary>A link: <paramref name="Target"/> is an address outside the workbook, <paramref name="Location"/> a place inside it or inside the target.</summary>
public sealed record Hyperlink(CellRange Range, string? Target, string? Location, string? Display, string? Tooltip)
{
    public IReadOnlyList<RawAttr> OtherAttributes { get; init; } = [];
}

/// <summary>A table of a sheet. <paramref name="Xml"/> is its part as the file has it.</summary>
public sealed record SheetTable(int Id, string Name, CellRange Range, bool HasHeader, bool HasTotals, IReadOnlyList<string> Columns, string? StyleName, string Xml);

/// <summary>What a cell has besides value, style and formula: the metadata indices (cm, vm), the phonetic flag, a type or value the model has no form for, and unknown children.</summary>
public sealed record CellExtra(string? CellMetadata, string? ValueMetadata, bool Phonetic, string? RawType, string? RawValue, string? ChildXml);
