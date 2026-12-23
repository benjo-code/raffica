namespace Raffica.Sheets.Xlsx;

/// <summary>
/// What a workbook may hold before it is refused whole (a cut copy would lose content on the next save). The byte limits are judged on the central directory of the
/// zip (the sizes it declares) before anything is inflated; the others are enforced by whoever reads the parts.
/// </summary>
/// <param name="MaxEntries">The most entries (parts and folders) a package may have, and the most sheets a workbook may list.</param>
/// <param name="MaxPartBytes">The most bytes one entry may inflate to.</param>
/// <param name="MaxTotalBytes">The most bytes all entries together may inflate to.</param>
/// <param name="MaxRatio">The largest inflated-to-compressed ratio (judged only for an entry over <paramref name="RatioFloorBytes"/>).</param>
/// <param name="RatioFloorBytes">An entry of this many inflated bytes or fewer is never judged by its ratio (a small repetitive part is legitimate).</param>
/// <param name="MaxXmlDepth">The deepest element nesting an XML part may have: the root has depth 0 and an element is refused when its depth is more than this.</param>
/// <param name="MaxSharedStrings">The most shared strings a workbook may hold.</param>
/// <param name="MaxCells">The most cells a workbook may hold; a row with a height, style or other thing of its own counts as one.</param>
/// <param name="MaxCellBlocks">
/// The most blocks of cells (1,024 rows of one column) a workbook may fill, refused as <see cref="XlsxLimitKind.Cells"/>: a lone cell in a block costs about 9 KB,
/// so <paramref name="MaxCells"/> alone does not bound the memory.
/// </param>
/// <param name="MaxCellFormats">The most cell formats a workbook may hold; the default is Excel's own limit.</param>
/// <param name="MaxItems">
/// The most things a workbook may hold outside its cells, all of them together: fonts, fills, borders, rule formats, number formats, names, columns, merges, colour
/// rules, validations, links, the formulas and further ranges of rules, columns of tables, and elements that are kept as they are.
/// </param>
public sealed record XlsxLimits(
    int MaxEntries = 10_000,
    long MaxPartBytes = 2L * 1024 * 1024 * 1024,
    long MaxTotalBytes = 4L * 1024 * 1024 * 1024,
    int MaxRatio = 1000,
    long RatioFloorBytes = 1024L * 1024,
    int MaxXmlDepth = 256,
    int MaxSharedStrings = 8_000_000,
    long MaxCells = 50_000_000,
    int MaxCellBlocks = 250_000,
    int MaxCellFormats = 65_490,
    int MaxItems = 1_000_000)
{
    /// <summary>The limits of the app.</summary>
    public static XlsxLimits Default { get; } = new();
}
