using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Raffica.Sheets.Editing.Structure;
using Raffica.Sheets.Engine.Calculation;
using Raffica.Sheets.Engine.Formulas;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Editing.Clipboard;

/// <summary>
/// Copied cells in a form of Sheets' own, for a clipboard: values, formulas, styles, merged cells, validations, and what rows and columns have of their own. Not among
/// them are colour rules, links, protected ranges, notes and pictures. <see cref="WorkbookEditor.Copy"/> takes the first three along; a fragment notes that it has left them
/// out, and <see cref="EditOutcome.LeftOut"/> of a paste says so. The bytes may come from any program, so <see cref="TryRead"/> takes nothing for granted.
/// </summary>
public sealed class CellFragment
{
    /// <summary>The most bytes of a fragment.</summary>
    public const int MaxBytes = 8 << 20;

    /// <summary>The most cells of one. A row with something of its own counts as one.</summary>
    public const int MaxCells = 200_000;

    // Each is memory for 1,024 cells, so few cells far from each other are as much as many.
    private const int MostBlocks = 16_384;
    private const int MostMerges = 100_000;
    private const int MostValidations = 16_384;
    private const int MostRangesOfOne = 4_096;
    private const int MaxName = 255;
    private const double MaxHeight = 409.5;
    private const double MaxWidth = 255;
    private const int MaxLevel = 7;
    private const string LevelAttribute = "outlineLevel";

    private const byte HasFormula = 1 << 3;
    private const byte HasShared = 1 << 4;
    private const byte HasTextId = 1 << 5;
    private const byte KindBits = 7;

    private const byte HasHeight = 1;
    private const byte IsCustom = 1 << 1;
    private const byte IsHidden = 1 << 2;
    private const byte HasStyle = 1 << 3;

    private CellFragment()
    {
    }

    /// <summary>The first bytes of every fragment; the last one is the version of the form.</summary>
    internal static ReadOnlySpan<byte> Mark => "RafficaCells\u0002"u8;

    /// <summary>The cells, as the sheet they come from has them.</summary>
    public CellRange Range { get; private init; }

    /// <summary>The workbook, for as long as it is open.</summary>
    internal Guid Source { get; private init; }

    /// <summary><see cref="Workbook.Places"/> when they were copied.</summary>
    internal long Places { get; private init; }

    /// <summary>The sheet in <see cref="Source"/>, whatever it is called when the cells are pasted.</summary>
    internal SheetId Sheet { get; private init; }

    internal string SheetName { get; private init; } = string.Empty;

    /// <summary>What the names in the formulas stood for.</summary>
    internal FragmentNames Names { get; private init; } = new();

    internal FragmentFlags Flags { get; private init; }

    /// <summary>The first one is that of a cell without a style.</summary>
    internal List<FragmentStyle> Styles { get; private init; } = [];

    /// <summary>The rows with something of their own. Their styles, and those of the columns, are places in <see cref="Styles"/>.</summary>
    internal List<(int Row, RowInfo Info)> Rows { get; private init; } = [];

    internal List<ColumnInfo> Columns { get; private init; } = [];

    /// <summary>The merged ranges and array formulas with a cell of the range, as a whole.</summary>
    internal List<CellRange> Merges { get; private init; } = [];

    internal List<FragmentArray> Arrays { get; private init; } = [];

    internal List<SharedText> Shared { get; private init; } = [];

    /// <summary>Column by column.</summary>
    internal List<FragmentCell> Cells { get; private init; } = [];

    internal List<DataValidation> Validations { get; private init; } = [];

    /// <summary>
    /// Copies cells of a sheet. Null when the sheet is not read to its end, for more than <see cref="MaxCells"/> or <see cref="MaxBytes"/>, and for what a fragment cannot
    /// say; the cells can be copied as a text then.
    /// </summary>
    /// <param name="workbook">The workbook.</param>
    /// <param name="calculator">Its calculator, which knows the results that are not right.</param>
    /// <param name="sheet">The id of the sheet.</param>
    /// <param name="range">The cells.</param>
    public static byte[]? Write(Workbook workbook, Calculator calculator, SheetId sheet, CellRange range)
    {
        ArgumentNullException.ThrowIfNull(workbook);
        ArgumentNullException.ThrowIfNull(calculator);
        var worksheet = WorkbookEditor.SheetAt(workbook, sheet, range);
        return worksheet.IsLoaded && Of(workbook, calculator, worksheet, range) is { } fragment && fragment.ToBytes() is var bytes && TryRead(bytes, out _) ? bytes : null;
    }

    /// <summary>Reads a fragment. False for one that is cut off, too large, or anything else than what <see cref="Write"/> can have written.</summary>
    public static bool TryRead(ReadOnlySpan<byte> data, [NotNullWhen(true)] out CellFragment? fragment)
    {
        fragment = null;
        var start = Mark.Length + sizeof(int);
        if (data.Length < start || data.Length > MaxBytes || !data.StartsWith(Mark) || BinaryPrimitives.ReadInt32LittleEndian(data[Mark.Length..]) != data.Length)
        {
            return false;
        }

        var reader = new FragmentReader(data[start..]);
        var read = Read(ref reader);
        fragment = reader.IsAtEnd ? read : null;
        return fragment is not null;
    }

    /// <summary>
    /// The same cells as if they came from another workbook. For bytes that only say where they come from: what means something in the workbook alone, a name or another
    /// sheet in a formula, is refused then.
    /// </summary>
    public CellFragment AsForeign() => With(FragmentFlags.None, Guid.Empty);

    private static CellFragment? Of(Workbook workbook, Calculator calculator, Worksheet sheet, CellRange range)
    {
        var copied = new CopiedCells(sheet, range);
        var stored = copied.Stored().Take(MaxCells + 1).ToList();
        if (stored.Count + copied.Rows.Count > MaxCells)
        {
            return null;
        }

        var (styles, shared) = (new Dictionary<int, int> { [0] = 0 }, new Dictionary<int, int>());
        var (cells, sharedTexts) = (new List<FragmentCell>(stored.Count), new List<SharedText>());
        var isKnown = Fill.CopySource.KnownIn(calculator, sheet.Id);
        var hasUnknown = false;
        foreach (var at in stored)
        {
            var id = copied.Formula(at);
            var formula = id < 0 ? null : sheet.Formulas[id];
            hasUnknown |= formula is not null && !isKnown(at);
            var place = -1;
            if (formula?.Kind == FormulaKind.Shared && !shared.TryGetValue(id, out place))
            {
                shared[id] = place = shared.Count;
                sharedTexts.Add(new SharedText(formula.Anchor, formula.Text));
            }

            var text = copied.TextId(at);
            cells.Add(new FragmentCell(at, copied.Get(at), PlaceOf(copied.StyleOf(at)), formula?.Kind == FormulaKind.Normal ? formula.Text : null, place,
                text >= 0 && workbook.Strings.RichXmlOf(text) is not null ? text : -1));
        }

        var (arrays, hasTable) = (new List<FragmentArray>(), false);
        foreach (var (id, filled) in sheet.ArrayRanges().Where(array => array.Range.Overlaps(range)))
        {
            hasUnknown |= !isKnown(filled.First);
            var formula = sheet.Formulas[id];
            hasTable |= formula.Kind == FormulaKind.DataTable;
            if (formula.Kind == FormulaKind.Array)
            {
                arrays.Add(new FragmentArray(filled, formula.Text, sheet.IsDynamicArray(filled.First) ? sheet.ExtraItems[filled.First].CellMetadata : null));
            }
        }

        var columns = copied.Columns.OrderBy(column => column.Min).ToList();
        if (columns.Zip(columns.Skip(1)).Any(pair => pair.First.Max >= pair.Second.Min))
        {
            return null;
        }

        var validations = sheet.Validations.Where(validation => validation.Ranges.Any(range.Overlaps)).ToList();
        var fragment = new CellFragment
        {
            Range = range,
            Source = workbook.Id,
            Places = workbook.Places,
            Sheet = sheet.Id,
            SheetName = sheet.Name,
            Rows = [.. copied.Rows.Select(row => (row.Key, row.Value with { Style = row.Value.Style is { } style ? PlaceOf(style) : null }))],
            Columns = [.. columns.Select(column => column with { Min = Math.Max(column.Min, range.First.Col), Max = Math.Min(column.Max, range.Last.Col), Style = PlaceOf(column.Style) })],
            Merges = [.. sheet.Merges.Where(range.Overlaps)],
            Arrays = arrays,
            Shared = sharedTexts,
            Cells = cells,
            Validations = [.. validations.Where(FragmentRules.IsKnown)],
            Styles = FragmentStyles.Of(workbook.Styles, styles.Keys) ?? [],
            Flags = FlagIf(FragmentFlags.Date1904, workbook.Date1904) | FlagIf(FragmentFlags.LostFormulas, sheet.HasLostFormulas)
                | FlagIf(FragmentFlags.HiddenByFilter, FilteredRows.AreIn(sheet, range)) | FlagIf(FragmentFlags.Table, sheet.Tables.Any(table => range.Contains(table.Range)))
                | FlagIf(FragmentFlags.KeptRules, ExtensionRules.HasIn(sheet, range))
                | FlagIf(FragmentFlags.KeptParts, ExtensionRules.HasIn(sheet, range, withSparklines: true) || !validations.TrueForAll(FragmentRules.IsKnown))
                | FlagIf(FragmentFlags.OtherValues, copied.Extras.Any(extra => IsOther(extra.Value) && !(extra.Value is { ValueMetadata: null, RawType: null, RawValue: null } && sheet.IsDynamicArray(extra.Key))))
                | FlagIf(FragmentFlags.DataTable, hasTable) | FlagIf(FragmentFlags.UnknownResults, hasUnknown)
                | FlagIf(FragmentFlags.ColorRules, sheet.ConditionalFormats.Any(format => format.Ranges.Any(range.Overlaps)))
                | FlagIf(FragmentFlags.Links, sheet.Hyperlinks.Any(link => link.Range.Overlaps(range)))
                | FlagIf(FragmentFlags.ProtectedRanges, Fill.CopiedElements.HasProtected(sheet, range))
                | FlagIf(FragmentFlags.OwnPalette, FragmentRules.HasOwnPalette(workbook.Styles)),
        };

        // Without the first style some could not be said.
        return fragment.Styles.Count == 0 || FragmentNames.Of(FragmentRules.FormulasOf(fragment, withValidations: true), workbook) is not { } names ? null
            : fragment.With(FragmentRules.CallNames(fragment, workbook) ? FragmentFlags.CallsNames : FragmentFlags.None, names: names);

        int PlaceOf(int style)
        {
            if (!styles.TryGetValue(style, out var place))
            {
                styles[style] = place = styles.Count;
            }

            return place;
        }

        static FragmentFlags FlagIf(FragmentFlags flag, bool isSet) => isSet ? flag : FragmentFlags.None;

        static bool IsOther(CellExtra extra) => extra is not { CellMetadata: null, ValueMetadata: null, RawType: null, RawValue: null };
    }

    private CellFragment With(FragmentFlags flag, Guid? source = null, FragmentNames? names = null) => new()
    {
        Range = Range,
        Source = source ?? Source,
        Places = Places,
        Sheet = Sheet,
        SheetName = SheetName,
        Names = names ?? Names,
        Flags = Flags | flag,
        Styles = Styles,
        Rows = Rows,
        Columns = Columns,
        Merges = Merges,
        Arrays = Arrays,
        Shared = Shared,
        Cells = Cells,
        Validations = Validations,
    };

    private byte[] ToBytes()
    {
        var writer = new FragmentWriter();
        writer.Raw(Mark);
        writer.Raw([0, 0, 0, 0]);
        writer.Raw(Source.ToByteArray());
        writer.Number(Places);
        writer.Number(Sheet.Value);
        writer.Text(SheetName);
        Names.Write(writer);
        writer.Number((int)Flags);
        writer.Range(Range);
        writer.Text(FragmentStyles.Write(Styles));

        writer.Number(Rows.Count);
        var last = Range.First.Row - 1;
        foreach (var (row, info) in Rows)
        {
            writer.Number(row - last - 1);
            last = row;
            writer.Byte((byte)((info.Height is null ? 0 : HasHeight) | (info.CustomHeight ? IsCustom : 0) | (info.Hidden ? IsHidden : 0) | (info.Style is null ? 0 : HasStyle)));
            writer.Number(Math.Clamp(info.OutlineLevel, 0, MaxLevel));
            if (info.Height is { } height)
            {
                writer.Double(height);
            }

            if (info.Style is { } style)
            {
                writer.Number(style);
            }
        }

        writer.Number(Columns.Count);
        last = Range.First.Col - 1;
        foreach (var column in Columns)
        {
            writer.Number(column.Min - last - 1);
            writer.Number(column.Max - column.Min);
            last = column.Max;
            writer.Byte((byte)((column.Width is null ? 0 : HasHeight) | (column.CustomWidth ? IsCustom : 0) | (column.Hidden ? IsHidden : 0)));
            writer.Number(int.TryParse(column.OtherAttributes.FirstOrDefault(a => a.LocalName == LevelAttribute).Value, NumberStyles.None, CultureInfo.InvariantCulture, out var level)
                ? Math.Clamp(level, 0, MaxLevel) : 0);
            writer.Number(column.Style);
            if (column.Width is { } width)
            {
                writer.Double(width);
            }
        }

        writer.Number(Merges.Count);
        Merges.ForEach(writer.Range);
        writer.Number(Arrays.Count);
        foreach (var array in Arrays)
        {
            writer.Range(array.Range);
            writer.Text(array.Text);
            writer.Text(array.Metadata ?? string.Empty);
        }

        writer.Number(Shared.Count);
        foreach (var shared in Shared)
        {
            writer.Cell(shared.At);
            writer.Text(shared.Text);
        }

        writer.Number(Cells.Count);
        var place = -1L;
        foreach (var cell in Cells)
        {
            var here = ((long)(cell.At.Col - Range.First.Col) * Range.Rows) + cell.At.Row - Range.First.Row;
            writer.Number(here - place - 1);
            place = here;
            Write(writer, cell);
        }

        writer.Number(Validations.Count);
        Validations.ForEach(validation => FragmentRules.Write(writer, validation));

        var bytes = writer.Written.ToArray();
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(Mark.Length), bytes.Length);
        return bytes;
    }

    private static void Write(FragmentWriter writer, in FragmentCell cell)
    {
        var value = cell.Value;
        writer.Byte((byte)((int)value.Kind | (cell.Formula is null ? 0 : HasFormula) | (cell.Shared < 0 ? 0 : HasShared) | (cell.TextId < 0 ? 0 : HasTextId)));
        writer.Number(cell.Style);
        switch (value.Kind)
        {
            case CellKind.Number:
                writer.Double(value.Number);
                break;
            case CellKind.Bool:
                writer.Byte(value.Number != 0 ? (byte)1 : (byte)0);
                break;
            case CellKind.Error:
                writer.Byte((byte)value.Error);
                break;
            case CellKind.Text:
                writer.Text(value.Text!);
                break;
        }

        if (cell.Formula is not null)
        {
            writer.Text(cell.Formula);
        }

        if (cell.Shared >= 0)
        {
            writer.Number(cell.Shared);
        }

        if (cell.TextId >= 0)
        {
            writer.Number(cell.TextId);
        }
    }

    // What follows reads the same again. A reader that has met something bad gives nothing more, so the loops end by themselves.
    private static CellFragment? Read(ref FragmentReader reader)
    {
        var id = reader.Raw(16);
        if (reader.IsBad)
        {
            return null;
        }

        var (source, places, sheet, name) = (new Guid(id), reader.Number(long.MaxValue), new SheetId(reader.Number(int.MaxValue)), reader.Word(MaxName));
        var (names, flags, range) = (FragmentNames.Read(ref reader), (FragmentFlags)reader.Number((int)FragmentFlags.All), reader.Range());
        if (reader.IsBad || FragmentStyles.Read(reader.Word(FragmentStyles.MaxLength)) is not { Count: > 0 } styles)
        {
            return null;
        }

        var rows = ReadRows(ref reader, range, styles.Count);
        var columns = ReadColumns(ref reader, range, styles.Count);
        var merges = ReadMerges(ref reader, range);
        var arrays = ReadArrays(ref reader, range);
        var shared = new List<SharedText>();
        for (var i = reader.Count(MaxCells, 3); i > 0 && !reader.IsBad; i--)
        {
            shared.Add(new SharedText(reader.Cell(), FragmentRules.ReadFormula(ref reader)));
        }

        var cells = ReadCells(ref reader, range, styles.Count, shared.Count, arrays);
        reader.Expect(cells.Count + rows.Count <= MaxCells);
        var validations = new List<DataValidation>();
        for (var i = reader.Count(MostValidations, 4); i > 0 && !reader.IsBad; i--)
        {
            validations.Add(FragmentRules.ReadValidation(ref reader, MostRangesOfOne));
        }

        return reader.IsBad ? null : new CellFragment
        {
            Source = source,
            Places = places,
            Sheet = sheet,
            SheetName = name,
            Names = names,
            Flags = flags,
            Range = range,
            Styles = styles,
            Rows = rows,
            Columns = columns,
            Merges = merges,
            Arrays = arrays,
            Shared = shared,
            Cells = cells,
            Validations = validations,
        };
    }

    private static List<(int Row, RowInfo Info)> ReadRows(ref FragmentReader reader, CellRange range, int styles)
    {
        var rows = new List<(int, RowInfo)>();
        var row = range.First.Row - 1;
        for (var i = reader.Count(MaxCells, 3); i > 0 && reader.Expect(row < range.Last.Row); i--)
        {
            row += 1 + reader.Number(range.Last.Row - row - 1);
            var (flags, level) = (reader.Byte(), reader.Number(MaxLevel));
            double? height = (flags & HasHeight) != 0 ? reader.Double() : null;
            int? style = (flags & HasStyle) != 0 ? reader.Number(styles - 1) : null;
            reader.Expect(flags <= (HasHeight | IsCustom | IsHidden | HasStyle) && height is null or (>= 0 and <= MaxHeight));
            rows.Add((row, new RowInfo(height, (flags & IsCustom) != 0, (flags & IsHidden) != 0, style, level, false, [])));
        }

        return rows;
    }

    private static List<ColumnInfo> ReadColumns(ref FragmentReader reader, CellRange range, int styles)
    {
        var columns = new List<ColumnInfo>();
        var last = range.First.Col - 1;
        for (var i = reader.Count(CellRef.MaxColumns, 5); i > 0 && reader.Expect(last < range.Last.Col); i--)
        {
            var first = last + 1 + reader.Number(range.Last.Col - last - 1);
            last = first + reader.Number(range.Last.Col - first);
            var (flags, level, style) = (reader.Byte(), reader.Number(MaxLevel), reader.Number(styles - 1));
            double? width = (flags & HasHeight) != 0 ? reader.Double() : null;
            reader.Expect(flags <= (HasHeight | IsCustom | IsHidden) && width is null or (>= 0 and <= MaxWidth));
            columns.Add(new ColumnInfo(first, last, width, (flags & IsCustom) != 0, (flags & IsHidden) != 0, style,
                level == 0 ? [] : [new RawAttr(string.Empty, LevelAttribute, string.Empty, level.ToString(CultureInfo.InvariantCulture))]));
        }

        return columns;
    }

    private static List<CellRange> ReadMerges(ref FragmentReader reader, CellRange range)
    {
        var merges = new List<CellRange>();
        for (var i = reader.Count(MostMerges, 4); i > 0 && !reader.IsBad; i--)
        {
            merges.Add(reader.Range());
            reader.Expect(merges[^1] is var merge && merge.First != merge.Last && merge.Overlaps(range));
        }

        // Excel repairs a file with others.
        reader.Expect(Rectangles.AreApart(merges));
        return merges;
    }

    private static List<FragmentArray> ReadArrays(ref FragmentReader reader, CellRange range)
    {
        var arrays = new List<FragmentArray>();
        var cells = 0L;
        for (var i = reader.Count(MaxCells, 6); i > 0 && !reader.IsBad; i--)
        {
            var filled = reader.Range();
            var (text, metadata) = (FragmentRules.ReadFormula(ref reader), reader.Word(MaxName));
            cells += Rectangles.Common(filled, range) is { } part ? (long)part.Rows * part.Columns : MaxCells + 1L;
            reader.Expect(cells <= MaxCells);
            arrays.Add(new FragmentArray(filled, text, metadata.Length == 0 ? null : metadata));
        }

        reader.Expect(Rectangles.AreApart(arrays.ConvertAll(array => array.Range)));
        return arrays;
    }

    private static List<FragmentCell> ReadCells(ref FragmentReader reader, CellRange range, int styles, int shared, List<FragmentArray> arrays)
    {
        // An array formula has its own cells, and what they hold are its results.
        var filled = new HashSet<CellRef>();
        foreach (var array in reader.IsBad ? [] : arrays)
        {
            var part = Rectangles.Common(array.Range, range)!.Value;
            for (var row = part.First.Row; row <= part.Last.Row; row++)
            {
                for (var col = part.First.Col; col <= part.Last.Col; col++)
                {
                    filled.Add(new CellRef(row, col));
                }
            }
        }

        var cells = new List<FragmentCell>();
        var (all, place) = ((long)range.Rows * range.Columns, -1L);
        var blocks = arrays.Count(array => !range.Contains(array.Range.First));
        var block = (-1, -1);
        for (var i = reader.Count(MaxCells, 3); i > 0 && reader.Expect(place < all - 1); i--)
        {
            place += 1 + reader.Number(all - place - 2);
            var at = new CellRef(range.First.Row + (int)(place % range.Rows), range.First.Col + (int)(place / range.Rows));
            var cell = ReadCell(ref reader, at, styles, shared);
            if (block != (at.Row >> CellBlock.Shift, at.Col))
            {
                blocks++;
                block = (at.Row >> CellBlock.Shift, at.Col);
            }

            reader.Expect(blocks <= MostBlocks && !((cell.Formula is not null || cell.Shared >= 0) && filled.Contains(at)));
            cells.Add(cell);
        }

        return cells;
    }

    private static FragmentCell ReadCell(ref FragmentReader reader, CellRef at, int styles, int shared)
    {
        var bits = reader.Byte();
        var (kind, style) = ((CellKind)(bits & KindBits), reader.Number(styles - 1));
        var (hasFormula, hasShared, hasTextId) = ((bits & HasFormula) != 0, (bits & HasShared) != 0, (bits & HasTextId) != 0);
        reader.Expect(kind <= CellKind.Error && bits < HasTextId << 1 && !(hasFormula && hasShared) && (!hasTextId || kind == CellKind.Text));
        var value = kind switch
        {
            CellKind.Number => CellValue.Num(reader.Double()),
            CellKind.Bool => CellValue.Bool(reader.Number(1) == 1),
            CellKind.Error => reader.Number((int)CellError.Calc) is var error && reader.Expect(error != 0) ? CellValue.Err((CellError)error) : default,
            CellKind.Text => CellValue.Str(reader.Text(SheetLimits.MaxText)),
            _ => default,
        };
        var formula = hasFormula ? FragmentRules.ReadFormula(ref reader) : null;
        return new FragmentCell(at, value, style, formula, hasShared && reader.Expect(shared > 0) ? reader.Number(shared - 1) : -1, hasTextId ? reader.Number(int.MaxValue) : -1);
    }
}
