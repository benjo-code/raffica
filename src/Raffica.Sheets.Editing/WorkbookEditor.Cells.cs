using System.Globalization;
using System.Xml;
using Raffica.Sheets.Editing.Structure;
using Raffica.Sheets.Engine.Formulas;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Editing;

public sealed partial class WorkbookEditor
{
    // Each piece can become one of every rule that a range is cut out of.
    private const int MostParts = 1_000;

    private static readonly CellRange s_wholeSheet = new(default, new CellRef(CellRef.MaxRows - 1, CellRef.MaxColumns - 1));

    /// <summary>
    /// Puts values into cells, from <paramref name="at"/> on; an empty one empties its cell. Formulas there go, styles stay. Cells under a merged one are left out.
    /// One text for one cell in the header of a table gives the column another name, in the table and in every formula.
    /// </summary>
    /// <param name="sheet">The place of the sheet.</param>
    /// <param name="at">The first cell.</param>
    /// <param name="values">Rows and columns.</param>
    public EditOutcome SetValues(int sheet, CellRef at, CellValue[,] values)
    {
        ArgumentNullException.ThrowIfNull(values);
        var worksheet = SheetAt(sheet, new CellRange(at, at));
        var isTooLong = false;
        var filled = 0L;
        foreach (var value in values)
        {
            isTooLong |= Check(value);
            filled += value.Kind == CellKind.Empty ? 0 : 1;
        }

        var (rows, columns) = (values.GetLength(0), values.GetLength(1));
        if (!worksheet.IsLoaded || values.Length == 0)
        {
            return EditOutcome.Refused(worksheet.IsLoaded ? EditRefusal.Nothing : EditRefusal.SheetNotLoaded);
        }

        if (isTooLong || rows > CellRef.MaxRows - at.Row || columns > CellRef.MaxColumns - at.Col)
        {
            return EditOutcome.Refused(EditRefusal.TooLarge);
        }

        var range = new CellRange(at, new CellRef(at.Row + rows - 1, at.Col + columns - 1));
        if (values.Length == 1 && values[0, 0] is { Kind: CellKind.Text, Text: { } name } && HeaderRename.TableAt(worksheet, at) is { } table)
        {
            var rename = new HeaderRename(workbook, worksheet, table, at, name);
            return rename.Make() is var reason and not EditRefusal.None ? EditOutcome.Refused(reason)
                : !HasRoom(worksheet, range, 1, 1) ? EditOutcome.Refused(EditRefusal.TooLarge)
                : Edit([(sheet, range)], rename.Sheets, rename.Apply, told: rename.Told);
        }

        return RefusalForContents(worksheet, range) is var refusal and not EditRefusal.None ? EditOutcome.Refused(refusal)
            : !HasRoom(worksheet, range, filled, Math.Min(filled, BlocksOf(range))) ? EditOutcome.Refused(EditRefusal.TooLarge)
            : Edit([(sheet, range)], [sheet], () => worksheet.PutValues(at, values, CoveredIn(worksheet, range)));
    }

    /// <summary>Gives a cell a formula. The style stays.</summary>
    /// <param name="sheet">The place of the sheet.</param>
    /// <param name="at">The cell.</param>
    /// <param name="text">The formula in the form of the file, without "=": see <see cref="FormulaText.Read"/>.</param>
    public EditOutcome SetFormula(int sheet, CellRef at, string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var range = new CellRange(at, at);
        var worksheet = SheetAt(sheet, range);
        if (!worksheet.IsLoaded)
        {
            return EditOutcome.Refused(EditRefusal.SheetNotLoaded);
        }

        var refusal = FormulaText.Check(text) switch
        {
            FormulaProblem.None => RefusalForContents(worksheet, range),
            FormulaProblem.TooLong => EditRefusal.TooLarge,
            _ => EditRefusal.BadFormula,
        };
        if (refusal != EditRefusal.None)
        {
            return EditOutcome.Refused(refusal);
        }

        if (CoveredIn(worksheet, range)(at) || HasFormula(worksheet, at, text))
        {
            return EditOutcome.Refused(EditRefusal.Nothing);
        }

        return HasRoom(worksheet, range, 1, 1) ? Edit([(sheet, range)], [sheet], () => worksheet.PutFormula(at, text)) : EditOutcome.Refused(EditRefusal.TooLarge);
    }

    /// <summary>
    /// Takes contents, formats or both out of a range. See <see cref="ClearWhat"/> for what belongs to each. Formats under a rule that Sheets cannot cut are refused with
    /// <see cref="EditRefusal.CannotMove"/>. Rows of the range that a filter hides stay as they are, unless there are no others; for formats in more than 1,000 pieces or in
    /// whole columns this is refused with <see cref="EditRefusal.HiddenByFilter"/>.
    /// </summary>
    public EditOutcome Clear(int sheet, CellRange range, ClearWhat what)
    {
        if (what is not (ClearWhat.Contents or ClearWhat.Formats or ClearWhat.All))
        {
            throw new ArgumentOutOfRangeException(nameof(what));
        }

        var worksheet = SheetAt(sheet, range);
        var (contents, formats) = (what != ClearWhat.Formats, what != ClearWhat.Contents);
        var unseen = FilteredRows.Unseen(worksheet, range);
        int[] unseenInOrder = [.. unseen.Order()];
        var refusal = !worksheet.IsLoaded ? EditRefusal.SheetNotLoaded : contents ? RefusalForContents(worksheet, range) : EditRefusal.None;
        if (refusal == EditRefusal.None && contents && unseen.Count > 0 && worksheet.ArrayRanges().Any(array => IsSeenInPart(array.Range)))
        {
            refusal = EditRefusal.PartOfArray;
        }

        var parts = formats ? SeenParts(range, unseen) : [];
        if (refusal == EditRefusal.None && formats)
        {
            refusal = parts is null ? EditRefusal.HiddenByFilter
                : worksheet.Merges.Any(merge => merge.Overlaps(range) && (!range.Contains(merge) || IsSeenInPart(merge))) ? EditRefusal.SplitsMerge
                : ExtensionRules.HasIn(worksheet, range) ? EditRefusal.CannotMove
                : !HasRoomForStyle(worksheet, range, parts, 0) ? EditRefusal.TooLarge
                : EditRefusal.None;
        }

        int UnseenIn(CellRange cells) => PlaceOf(cells.Last.Row + 1) - PlaceOf(cells.First.Row);
        int PlaceOf(int row) => Array.BinarySearch(unseenInOrder, row) is var at && at < 0 ? ~at : at;
        bool IsSeen(CellRange cells) => UnseenIn(cells) < cells.Rows;
        bool IsSeenInPart(CellRange cells) => cells.Overlaps(range) && UnseenIn(cells) is > 0 and var count && count < cells.Rows;

        return refusal != EditRefusal.None ? EditOutcome.Refused(refusal) : Edit([(sheet, range)], [sheet], () =>
        {
            if (contents)
            {
                worksheet.ClearContents(range, cell => unseen.Contains(cell.Row));

                // Excel takes a link away as a whole when one of its cells is cleared.
                RemoveAll(worksheet.Hyperlinks, link => Rectangles.Common(link.Range, range) is { } part && IsSeen(part));
            }

            if (formats)
            {
                // None is seen in part.
                worksheet.PutStyle(parts!, 0, DefaultWidth(worksheet));
                RemoveAll(worksheet.Merges, merge => range.Contains(merge) && IsSeen(merge));
                Cut(worksheet.ConditionalFormats, parts!, format => format.Ranges, Without);
            }

            if (what == ClearWhat.All)
            {
                Cut(worksheet.Validations, parts!, validation => validation.Ranges, Without);
            }
        });
    }

    /// <summary>
    /// Gives a range a style: 0 (the default) or an index of <see cref="StyleTable.CellFormats"/>. Whole columns and rows keep it themselves. The styles that an edit has
    /// added to the table stay there after an undo. For rows that a filter hides see <see cref="Clear"/>.
    /// </summary>
    public EditOutcome SetStyle(int sheet, CellRange range, int style)
    {
        var worksheet = SheetAt(sheet, range);
        if (style < 0 || (style > 0 && style >= workbook.Styles.CellFormats.Count))
        {
            throw new ArgumentOutOfRangeException(nameof(style), "The workbook has no such format.");
        }

        return !worksheet.IsLoaded ? EditOutcome.Refused(EditRefusal.SheetNotLoaded)
            : SeenParts(range, FilteredRows.Unseen(worksheet, range)) is not { } parts ? EditOutcome.Refused(EditRefusal.HiddenByFilter)
            : !HasRoomForStyle(worksheet, range, parts, style) ? EditOutcome.Refused(EditRefusal.TooLarge)
            : Edit([(sheet, range)], [sheet], () => worksheet.PutStyle(parts, style, DefaultWidth(worksheet)));
    }

    /// <summary>A range without some of its rows; null when that would be too many pieces, or as good as every row of a sheet.</summary>
    private static List<CellRange>? SeenParts(CellRange range, HashSet<int> unseen)
    {
        if (unseen.Count == 0)
        {
            return [range];
        }

        var (parts, first) = (new List<CellRange>(), range.First.Row);
        foreach (var row in unseen.Append(range.Last.Row + 1).Order())
        {
            if (row > first)
            {
                parts.Add(new CellRange(range.First with { Row = first }, range.Last with { Row = row - 1 }));
            }

            first = row + 1;
        }

        return parts.Count > MostParts || range.Rows == CellRef.MaxRows ? null : parts;
    }

    /// <summary>The sheet at a place; what is not on a sheet is an error of the caller and no refusal.</summary>
    private Worksheet SheetAt(int sheet, CellRange range) => SheetAt(workbook, sheet, range);

    internal static Worksheet SheetAt(Workbook workbook, int sheet, CellRange range)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)sheet, (uint)workbook.Sheets.Count, nameof(sheet));
        if (!s_wholeSheet.Contains(range) || range.First.Row > range.Last.Row || range.First.Col > range.Last.Col)
        {
            throw new ArgumentOutOfRangeException(nameof(range), "The range is not on a sheet.");
        }

        return workbook.Sheets[sheet];
    }

    /// <summary>Throws for what is no value of a cell, and gives whether a text is too long for one.</summary>
    private static bool Check(in CellValue value) => value.Kind switch
    {
        CellKind.Empty or CellKind.Bool => false,
        CellKind.Number when double.IsFinite(value.Number) => false,
        CellKind.Text => value.TextLength > SheetLimits.MaxText,
        CellKind.Error when value.Error != CellError.None => false,
        _ => throw new ArgumentException("Not a value that a cell can hold.", nameof(value)),
    };

    /// <summary>Why the values and formulas of a range cannot be changed.</summary>
    internal static EditRefusal RefusalForContents(Worksheet sheet, CellRange range) =>
        sheet.Tables.Any(table => table.HasHeader && range.Overlaps(new CellRange(table.Range.First, table.Range.Last with { Row = table.Range.First.Row }))) ? EditRefusal.TableHeader
        : sheet.CutsArray(range) ? EditRefusal.PartOfArray
        : EditRefusal.None;

    /// <summary>Whether a cell of a range is under a merged one, which shows its first cell only.</summary>
    internal static Func<CellRef, bool> CoveredIn(Worksheet sheet, CellRange range)
    {
        var merges = sheet.Merges.Where(merge => merge.Overlaps(range)).ToList();
        return cell => merges.Exists(merge => merge.Contains(cell) && merge.First != cell);
    }

    private static bool HasFormula(Worksheet sheet, CellRef at, string text) =>
        sheet.Cells.Formula(at.Row, at.Col) is >= 0 and var id && sheet.Formulas[id].Kind is FormulaKind.Normal or FormulaKind.Shared
        && string.Equals(sheet.FormulaText(at), text, StringComparison.Ordinal);

    private bool HasRoomForStyle(Worksheet sheet, CellRange range, List<CellRange> parts, int style)
    {
        var (cells, blocks) = sheet.CellsForStyle(parts, style);
        return HasRoom(sheet, range, cells, blocks);
    }

    /// <summary>Whether the workbook can take some more cells in a range. Both numbers may be too high by what is there already.</summary>
    private bool HasRoom(Worksheet sheet, CellRange range, long cells, long blocks)
    {
        var known = workbook.Sheets.Sum(s => (long)s.Cells.BlockCount);
        var rows = workbook.Sheets.Sum(s => (long)s.RowInfos.Count);
        if (known + blocks <= SheetLimits.MaxCellBlocks && (known * CellBlock.Rows) + rows + cells <= SheetLimits.MaxCells)
        {
            return true;
        }

        var used = workbook.Sheets.Select(s => s.Cells.CountUsed()).ToList();
        var area = (long)range.Rows * range.Columns;
        return used.Sum(u => (long)u.Blocks) + Math.Min(blocks, BlocksOf(range) - sheet.Cells.BlocksIn(range)) <= SheetLimits.MaxCellBlocks
            && used.Sum(u => u.Cells) + rows + Math.Min(cells, area - sheet.CountCells(range)) <= SheetLimits.MaxCells;
    }

    private static long BlocksOf(CellRange range) => ((range.Last.Row >> CellBlock.Shift) - (range.First.Row >> CellBlock.Shift) + 1L) * range.Columns;

    private static void RemoveAll<T>(TrackedList<T> list, Predicate<T> match)
    {
        var kept = list.Where(item => !match(item)).ToList();
        if (kept.Count < list.Count)
        {
            list.Replace(kept);
        }
    }

    /// <summary>Takes a range out of the ranges of rules. A rule without one goes.</summary>
    /// <param name="rules">The rules.</param>
    /// <param name="parts">The pieces of the range, which is cut between rows, from top to bottom.</param>
    /// <param name="rangesOf">The ranges of a rule.</param>
    /// <param name="with">The same rule for other ranges, whose first cell is so many rows and columns away.</param>
    private static void Cut<T>(TrackedList<T> rules, List<CellRange> parts, Func<T, IReadOnlyList<CellRange>> rangesOf, Func<T, List<CellRange>, int, int, T> with)
    {
        var range = parts[0] with { Last = parts[^1].Last };
        if (!rules.Any(rule => rangesOf(rule).Any(range.Overlaps)))
        {
            return;
        }

        var kept = new List<T>();
        foreach (var rule in rules)
        {
            var before = rangesOf(rule);
            if (!before.Any(range.Overlaps))
            {
                kept.Add(rule);
                continue;
            }

            var after = before.SelectMany(each => Rectangles.Without(each, parts)).ToList();
            if (after.SequenceEqual(before))
            {
                kept.Add(rule);
            }
            else if (after.Count > 0)
            {
                // The formulas are those of the first cell of all ranges together.
                kept.Add(with(rule, after, after.Min(r => r.First.Row) - before.Min(r => r.First.Row), after.Min(r => r.First.Col) - before.Min(r => r.First.Col)));
            }
        }

        rules.Replace(kept);
    }

    private static ConditionalFormat Without(ConditionalFormat format, List<CellRange> ranges, int rows, int columns) => format with
    {
        Ranges = ranges,
        Rules = rows == 0 && columns == 0 ? format.Rules : [.. format.Rules.Select(rule => rule with { Formulas = [.. rule.Formulas.Select(f => FormulaShift.Shift(f, rows, columns))] })],
    };

    private static DataValidation Without(DataValidation validation, List<CellRange> ranges, int rows, int columns) => validation with
    {
        Ranges = ranges,
        Formula1 = validation.Formula1 is { } first ? FormulaShift.Shift(first, rows, columns) : null,
        Formula2 = validation.Formula2 is { } second ? FormulaShift.Shift(second, rows, columns) : null,
    };

    /// <summary>
    /// The width that columns without one of their own have, in characters: what the sheet says, else that of so many characters (8 without a number) with Excel's
    /// margins, a multiple of 8 pixels, for its usual digits of 7 pixels.
    /// </summary>
    private static double DefaultWidth(Worksheet sheet)
    {
        var (width, characters) = ((double?)null, 8);
        if (sheet.Unknown.Elements.FirstOrDefault(e => e.LocalName == "sheetFormatPr") is { } format)
        {
            try
            {
                using var reader = UnknownXml.Open(format);
                if (double.TryParse(reader.GetAttribute("defaultColWidth"), NumberStyles.Float, CultureInfo.InvariantCulture, out var own) && own is >= 0 and <= 255)
                {
                    width = own;
                }

                if (int.TryParse(reader.GetAttribute("baseColWidth"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var count))
                {
                    characters = Math.Clamp(count, 0, 255);
                }
            }
            catch (XmlException)
            {
                // Then it says nothing.
            }
        }

        return width ?? Math.Truncate(Math.Ceiling(((characters * 7) + 5) / 8.0) * 8 / 7 * 256) / 256;
    }
}
