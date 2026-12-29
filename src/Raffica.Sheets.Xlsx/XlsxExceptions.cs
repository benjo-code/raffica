using Raffica.Sheets.Model;

namespace Raffica.Sheets.Xlsx;

/// <summary>Which limit a workbook went over.</summary>
public enum XlsxLimitKind
{
    /// <summary>More entries than <see cref="XlsxLimits.MaxEntries"/>.</summary>
    Entries,

    /// <summary>One entry inflates to more than <see cref="XlsxLimits.MaxPartBytes"/> (a relationships or content types part: 64 MiB).</summary>
    PartSize,

    /// <summary>All entries together inflate to more than <see cref="XlsxLimits.MaxTotalBytes"/>.</summary>
    TotalSize,

    /// <summary>An entry over the floor inflates to more than <see cref="XlsxLimits.MaxRatio"/> times its compressed size.</summary>
    Ratio,

    /// <summary>An entry name that is not a plain relative name (absolute, a <c>..</c> segment, a backslash) or one that appears twice (case ignored).</summary>
    Names,

    /// <summary>An XML part nests deeper than <see cref="XlsxLimits.MaxXmlDepth"/>.</summary>
    Depth,

    /// <summary>More shared strings than <see cref="XlsxLimits.MaxSharedStrings"/>.</summary>
    SharedStrings,

    /// <summary>More cells than <see cref="XlsxLimits.MaxCells"/> or more blocks of cells than <see cref="XlsxLimits.MaxCellBlocks"/>.</summary>
    Cells,

    /// <summary>More cell formats than <see cref="XlsxLimits.MaxCellFormats"/>.</summary>
    CellFormats,

    /// <summary>More things outside the cells than <see cref="XlsxLimits.MaxItems"/>.</summary>
    Items,

    /// <summary>A row past the last row of a sheet.</summary>
    Row,

    /// <summary>A column past the last column of a sheet.</summary>
    Column,

    /// <summary>A cell text longer than a cell holds.</summary>
    CellText,

    /// <summary>A formula longer than Excel allows.</summary>
    FormulaLength,

    /// <summary>A formula nested deeper than Excel allows.</summary>
    FormulaDepth,
}

/// <summary>A workbook is larger, more deeply nested or more oddly built than the limits allow. The message names the kind and the part name only, never bytes or text of the file.</summary>
public sealed class XlsxLimitException : Exception
{
    public XlsxLimitException(XlsxLimitKind kind, string partName)
        : base(Describe(kind, Printable(partName)))
    {
        Kind = kind;
        PartName = Printable(partName);
    }

    /// <summary>The limit that was exceeded.</summary>
    public XlsxLimitKind Kind { get; }

    /// <summary>The part the limit was exceeded on (cut to at most 120 printable ASCII characters; anything else is ?); empty when it applies to the package.</summary>
    public string PartName { get; }

    /// <summary>A part name made safe to put into a message: at most 120 characters, printable ASCII only (anything else becomes <c>?</c>).</summary>
    internal static string Printable(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        return string.Create(Math.Min(name.Length, 120), name, static (span, source) =>
        {
            for (var i = 0; i < span.Length; i++)
            {
                var c = source[i];
                span[i] = c is >= ' ' and <= '~' ? c : '?';
            }
        });
    }

    private static string Describe(XlsxLimitKind kind, string partName) =>
        partName.Length == 0 ? $"The package is over a limit ({kind})." : $"The part '{partName}' is over a limit ({kind}).";
}

/// <summary>
/// The file is not a workbook Sheets can read: not a package, no workbook, Strict OOXML, encrypted or broken XML. The message is a fixed sentence,
/// with at most a part name; it never holds content, and the exception has no inner one, whose message could.
/// </summary>
public sealed class XlsxFormatException : Exception
{
    public XlsxFormatException()
        : this("The file is not a usable XLSX package.")
    {
    }

    public XlsxFormatException(string message)
        : base(message)
    {
    }

    internal static XlsxFormatException ForPart(string partName) => new($"The part '{XlsxLimitException.Printable(partName)}' cannot be read.");
}

/// <summary>Why a workbook was not saved.</summary>
public enum XlsxSaveProblem
{
    /// <summary>The header cell of a table does not hold the name of its column as text. Excel refuses such a file (Excel 16, probed 2026-12-23).</summary>
    TableHeader,

    /// <summary>The written file differs from the opened one in something the save was not to change.</summary>
    PartsChanged,

    /// <summary>A part written from the workbook cannot be read back, or holds something else than the workbook.</summary>
    ModelNotReadable,

    /// <summary>
    /// Rows, columns or cells came or went, and something that belongs to them cannot follow: a picture of a fixed size among them or without any cell left, a note that
    /// leaves its sheet or whose place is taken, a chart whose cells are all gone, a control, a part that cannot be read. Such a workbook cannot be saved, not under another
    /// name either, until the edit is taken back.
    /// </summary>
    CellsMoved,

    /// <summary>
    /// The workbook would take the place of another file, one with content that is no zip package. That can be the text file the workbook was once read from, whose
    /// content would be gone; a workbook with a password or in the format of Excel 97 is refused as well. It can be saved under another name.
    /// </summary>
    TargetIsNoWorkbook,
}

/// <summary>
/// The file would have been damaged or refused by Excel, so the target was left as it was. A <see cref="XlsxSaveProblem.TableHeader"/> can be put right by the user at
/// <see cref="Cell"/>, <see cref="XlsxSaveProblem.CellsMoved"/> by an undo and <see cref="XlsxSaveProblem.TargetIsNoWorkbook"/> by another name; the other problems were found in the written file before it took the place of the target, and name a part.
/// The message is a fixed sentence with at most a part name, and there is no inner exception, whose message could hold content.
/// </summary>
public sealed class XlsxSaveException : Exception
{
    public XlsxSaveException(XlsxSaveProblem problem, string partName)
        : base($"The written file failed its check ({problem}) at the part '{XlsxLimitException.Printable(partName)}'.") =>
        (Problem, PartName) = (problem, XlsxLimitException.Printable(partName));

    internal XlsxSaveException(XlsxSaveProblem problem)
        : base("The workbook cannot be saved as it is: " + problem + ".") => (Problem, PartName) = (problem, string.Empty);

    internal XlsxSaveException(XlsxSaveProblem problem, int sheetIndex, CellRef cell)
        : base("The workbook cannot be saved as it is: " + problem + ".") => (Problem, PartName, SheetIndex, Cell) = (problem, string.Empty, sheetIndex, cell);

    public XlsxSaveProblem Problem { get; }

    /// <summary>The entry of the package the check failed on (as <see cref="XlsxLimitException.PartName"/>); empty for the whole package and for a problem of a cell.</summary>
    public string PartName { get; }

    /// <summary>The zero-based index of the sheet of <see cref="Cell"/>, null for a problem of a part.</summary>
    public int? SheetIndex { get; }

    public CellRef? Cell { get; }
}
