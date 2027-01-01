using System.Globalization;
using Raffica.Sheets.Editing;
using Raffica.Sheets.Editing.Clipboard;
using Raffica.Sheets.Model;
using Raffica.Sheets.Tests.Editing;

namespace Raffica.Sheets.Tests.Support;

/// <summary>Everything the editor can do to a workbook, but for undo and redo.</summary>
internal enum StepKind
{
    Values,
    Entry,
    Formula,
    Style,
    ClearContents,
    ClearFormats,
    ClearAll,
    InsertRows,
    InsertColumns,
    InsertCellsDown,
    InsertCellsRight,
    DeleteRows,
    DeleteColumns,
    DeleteCellsUp,
    DeleteCellsLeft,
    HideRows,
    ShowRows,
    HideColumns,
    ShowColumns,
    FillDown,
    FillRight,
    Fill,
    CopyAll,
    CopyValues,
    CopyFormulas,
    CopyFormats,
    CopyTransposed,
    Move,
    MoveToAnotherSheet,
    PasteCells,
    PasteCellsOfAnotherWorkbook,
    PasteText,
    RenameHeader,
    EntryInRanges,
    AddSheet,
    RenameSheet,
    DeleteSheet,
    MoveSheet,
}

/// <summary>One edit. <paramref name="Make"/> does the same in every workbook with the same content. <paramref name="Where"/> has places and no content.</summary>
internal sealed record PlannedStep(StepKind Kind, string Where, Func<EditBook, EditOutcome> Make);

/// <summary>
/// Makes edits of every kind that have something to do in a workbook: mostly in and beside cells that are filled. Everything comes from the random numbers and the workbook
/// as it is.
/// </summary>
internal sealed class EditSteps(EditBook book, Random random)
{
    /// <summary>What is used of a large sheet.</summary>
    private const int Rows = 200;
    private const int Columns = 40;

    /// <summary>The kinds that change the list of the sheets. A workbook cannot be saved after all of them yet, so a caller that saves takes the others.</summary>
    public static StepKind[] OfSheets { get; } = [StepKind.AddSheet, StepKind.RenameSheet, StepKind.DeleteSheet, StepKind.MoveSheet];

    public static StepKind[] OfCells { get; } = [.. Enum.GetValues<StepKind>().Except(OfSheets)];

    private static readonly CultureInfo[] s_cultures = [CultureInfo.InvariantCulture, CultureInfo.GetCultureInfo("de-DE"), CultureInfo.GetCultureInfo("en-US")];

    private static readonly string[] s_entries =
    [
        "12", "-3.5", "1,5", "50%", "2026-12-24", "24.12.2026", "9:05", "abc", "'007", "1234567890123456", "TRUE", "#N/A", "=1+", "=LAMBDA(x,x)", "Item 9", " ", "",
    ];

    private static readonly Lazy<byte[][]> s_foreign = new(() =>
    [
        .. new[] { "A1:B3", "E1:F7", "G1:H2", "B2:B4", "A1:A8" }.Select(range =>
        {
            var other = EditBook.Sample();
            return CellFragment.Write(other.Workbook, other.Calculator, Nth(0), EditBook.Range(range))!;
        }),
    ]);

    /// <summary>An edit of a kind; null when the workbook has nothing that it is about.</summary>
    public PlannedStep? Next(StepKind kind)
    {
        if (OfSheets.Contains(kind))
        {
            return OfSheet(kind);
        }

        var sheets = book.Workbook.Sheets.Where(sheet => sheet.Kind == SheetKind.Cells).ToList();
        if (kind == StepKind.RenameHeader)
        {
            return RenamedHeader(sheets);
        }

        var sheet = sheets[random.Next(Math.Min(sheets.Count, 3))];
        var other = sheets[random.Next(Math.Min(sheets.Count, 3))];
        var (id, used) = (sheet.Id, Used(sheet));
        var (area, small) = (Area(sheet, used, 5, 3), Area(sheet, used, 3, 3));
        var (to, at) = (Anywhere(Used(other)), At(sheet, used));
        if (kind is StepKind.ClearFormats or StepKind.CopyFormats && sheet.Cells.CellsInRowOrder().Where(cell => sheet.Cells.Style(cell.Row, cell.Col) > 0).Take(500).ToList() is { Count: > 0 } styledCells)
        {
            var first = One(styledCells);
            area = new CellRange(first, new CellRef(Math.Min(CellRef.MaxRows - 1, first.Row + area.Rows - 1), Math.Min(CellRef.MaxColumns - 1, first.Col + area.Columns - 1)));
        }

        switch (kind)
        {
            case StepKind.Values:
                var values = new CellValue[small.Rows, small.Columns];
                for (var i = 0; i < values.Length; i++)
                {
                    values[i / small.Columns, i % small.Columns] = Value();
                }

                return Step($"{small}", each => each.Editor.SetValues(id, small.First, values));
            case StepKind.Entry:
                var (typed, culture) = (random.Next(3) == 0 ? "=" + Formula(sheet, sheets) : One(s_entries), One(s_cultures));
                return Step($"{at}", each => each.Editor.Enter(id, at, typed, culture));
            case StepKind.EntryInRanges:
                var (everywhere, reading) = (random.Next(3) == 0 ? "=" + Formula(sheet, sheets) : One(s_entries), One(s_cultures));
                CellRange[] ranges = random.Next(2) == 0 ? [area] : [small, area];
                return Step($"{string.Join(' ', ranges)} from {at}", each => each.Editor.Enter(id, ranges, at, everywhere, reading));
            case StepKind.Formula:
                var text = Formula(sheet, sheets);
                return Step($"{at}", each => each.Editor.SetFormula(id, at, text));
            case StepKind.Style:
                var (styled, style) = (Lines(area), random.Next(Math.Max(1, book.Workbook.Styles.CellFormats.Count)));
                return Step($"{styled}", each => each.Editor.SetStyle(id, styled, style));
            case StepKind.ClearContents or StepKind.ClearFormats or StepKind.ClearAll:
                var (cleared, clear) = (Lines(area), kind switch { StepKind.ClearContents => ClearWhat.Contents, StepKind.ClearFormats => ClearWhat.Formats, _ => ClearWhat.All });
                return Step($"{cleared}", each => each.Editor.Clear(id, cleared, clear));
            case >= StepKind.InsertRows and <= StepKind.InsertCellsRight:
                var inserted = Enum.Parse<ShiftKind>(kind.ToString());
                return Step($"{small}", each => each.Editor.Insert(id, small, inserted));
            case >= StepKind.DeleteRows and <= StepKind.DeleteCellsLeft:
                var deleted = Enum.Parse<ShiftKind>(kind.ToString());
                return Step($"{small}", each => each.Editor.Delete(id, small, deleted));
            case StepKind.HideRows or StepKind.HideColumns:
                var isRow = kind == StepKind.HideRows;
                return Step($"{small}", each => each.Editor.SetHidden(id, isRow ? small.First.Row : small.First.Col, isRow ? small.Rows : small.Columns, isRow, hidden: true));
            case StepKind.ShowRows:
                var hiddenRows = sheets.SelectMany(each => each.RowInfos.Where(row => row.Value.Hidden).Take(1_000).Select(row => (each, row.Key))).ToList();
                if (hiddenRows.Count == 0)
                {
                    return null;
                }

                var (rowsOf, rows) = One(hiddenRows);
                return new PlannedStep(kind, $"sheet {rowsOf.Index + 1}: {kind} {rows + 1}", each => each.Editor.SetHidden(rowsOf.Id, rows, 1 + (rows % 3), rows: true, hidden: false));
            case StepKind.ShowColumns:
                var hiddenColumns = sheets.SelectMany(each => each.Columns.Where(column => column.Hidden).Select(column => (each, column.Min))).ToList();
                if (hiddenColumns.Count == 0)
                {
                    return null;
                }

                var (columnsOf, columns) = One(hiddenColumns);
                return new PlannedStep(kind, $"sheet {columnsOf.Index + 1}: {kind} {columns + 1}", each => each.Editor.SetHidden(columnsOf.Id, columns, 1, rows: false, hidden: false));
            case StepKind.FillDown:
                return Step($"{area}", each => each.Editor.FillDown(id, area));
            case StepKind.FillRight:
                return Step($"{area}", each => each.Editor.FillRight(id, area));
            case StepKind.Fill:
                var by = 1 + random.Next(6);
                var target = random.Next(4) switch
                {
                    0 => small with { Last = small.Last with { Row = Math.Min(CellRef.MaxRows - 1, small.Last.Row + by) } },
                    1 => small with { Last = small.Last with { Col = Math.Min(CellRef.MaxColumns - 1, small.Last.Col + by) } },
                    2 => small with { First = small.First with { Row = Math.Max(0, small.First.Row - by) } },
                    _ => small with { First = small.First with { Col = Math.Max(0, small.First.Col - by) } },
                };
                var language = One(s_cultures);
                return Step($"{small} to {target}", each => each.Editor.Fill(id, small, target, language));
            case >= StepKind.CopyAll and <= StepKind.CopyTransposed:
                var what = Enum.Parse<PasteWhat>(kind.ToString()["Copy".Length..]);

                // One in three is a multiple of the copied cells.
                var copies = random.Next(3) > 0 || what == PasteWhat.Transposed ? new CellRange(to, to)
                    : new CellRange(to, new CellRef(to.Row + (area.Rows * (1 + random.Next(2))) - 1, to.Col + (area.Columns * (1 + random.Next(2))) - 1));
                return Step($"{area} to {copies} of sheet {other.Index + 1}", each => each.Editor.Copy(id, area, other.Id, copies, what));
            case StepKind.Move:
                var (moved, place) = random.Next(6) switch
                {
                    0 => (area with { First = area.First with { Col = 0 }, Last = area.Last with { Col = CellRef.MaxColumns - 1 } }, to with { Col = 0 }),
                    1 => (area with { First = area.First with { Row = 0 }, Last = area.Last with { Row = CellRef.MaxRows - 1 } }, to with { Row = 0 }),
                    _ => (area, to),
                };
                return Step($"{moved} to {place}", each => each.Editor.Move(id, moved, id, place));
            case StepKind.MoveToAnotherSheet:
                if (sheets.Count == 1)
                {
                    return null;
                }

                var next = sheets[(sheets.IndexOf(sheet) + 1) % sheets.Count];
                return Step($"{area} to {to} of sheet {next.Index + 1}", each => each.Editor.Move(id, area, next.Id, to));
            case StepKind.PasteCells:
                var some = random.Next(5) == 0 ? One(Enum.GetValues<PasteWhat>()) : PasteWhat.All;
                return Step($"{some} {area} at {to} of sheet {other.Index + 1}", each => each.Editor.Paste(other.Id, to, Fragment(CellFragment.Write(each.Workbook, each.Calculator, id, area)), some));
            case StepKind.PasteCellsOfAnotherWorkbook:
                var (bytes, part) = (One(s_foreign.Value), One(Enum.GetValues<PasteWhat>()));
                return Step($"{part} at {at}", each => each.Editor.Paste(id, at, Fragment(bytes), part));
            case StepKind.PasteText:
                var (pasted, read) = (string.Join('\n', Enumerable.Range(0, 1 + random.Next(3)).Select(_ => string.Join('\t', Enumerable.Range(0, 1 + random.Next(3)).Select(_ => One(s_entries))))), One(s_cultures));
                return Step($"at {at}", each => each.Editor.PasteText(id, at, pasted, read));
            default:
                throw new ArgumentOutOfRangeException(nameof(kind));
        }

        PlannedStep Step(string where, Func<EditBook, EditOutcome> make) => new(kind, string.Create(CultureInfo.InvariantCulture, $"sheet {sheet.Index + 1}: {kind} {where}"), make);
    }

    private static CellFragment Fragment(byte[]? bytes) => CellFragment.TryRead(bytes, out var fragment) ? fragment : throw new InvalidOperationException("Copied cells cannot be read.");

    private static (int Row, int Col) Used(Worksheet sheet) =>
        sheet.Cells.CellsInRowOrder().Aggregate((Row: 6, Col: 4), (most, cell) => (Math.Max(most.Row, Math.Min(cell.Row, Rows)), Math.Max(most.Col, Math.Min(cell.Col, Columns))));

    private PlannedStep? RenamedHeader(List<Worksheet> sheets)
    {
        var tables = sheets.SelectMany(sheet => sheet.Tables.Where(table => table.HasHeader).Select(table => (Sheet: sheet, Table: table))).ToList();
        if (tables.Count == 0)
        {
            return null;
        }

        var (sheet, table) = One(tables);
        var at = table.Range.First with { Col = table.Range.First.Col + random.Next(table.Columns.Count) };
        var name = random.Next(6) == 0 ? table.Columns[0] : "Column " + random.Next(1_000).ToString(CultureInfo.InvariantCulture);
        return new PlannedStep(StepKind.RenameHeader, $"sheet {sheet.Index + 1}: {StepKind.RenameHeader} {at}", each => each.Editor.Enter(sheet.Id, at, name, CultureInfo.InvariantCulture));
    }

    private PlannedStep OfSheet(StepKind kind)
    {
        // A name is a new one, mostly, or one that a sheet or a formula may have already.
        var (sheets, number) = (book.Workbook.Sheets, random.Next(1_000).ToString(CultureInfo.InvariantCulture));
        var (sheet, name) = (One(sheets), random.Next(8) switch { 0 => One(sheets).Name, 1 => "Sheet" + random.Next(6).ToString(CultureInfo.InvariantCulture), 2 => "It's " + number, _ => "New " + number });
        var (id, place, last) = (sheet.Id, random.Next(sheets.Count), random.Next(sheets.Count + 1));
        return kind switch
        {
            StepKind.AddSheet => new PlannedStep(kind, $"{kind} at {last + 1}", each => each.Editor.AddSheet(last, name)),
            StepKind.RenameSheet => new PlannedStep(kind, $"sheet {sheet.Index + 1}: {kind}", each => each.Editor.RenameSheet(id, name)),
            StepKind.DeleteSheet => new PlannedStep(kind, $"sheet {sheet.Index + 1}: {kind}", each => each.Editor.DeleteSheet(id)),
            _ => new PlannedStep(kind, $"sheet {sheet.Index + 1}: {kind} to {place + 1}", each => each.Editor.MoveSheet(id, place)),
        };
    }

    private T One<T>(IReadOnlyList<T> of) => of[random.Next(of.Count)];

    // Whole columns or rows now and then.
    private CellRange Lines(CellRange area) => random.Next(8) switch
    {
        0 => new CellRange(area.First with { Row = 0 }, area.Last with { Row = CellRef.MaxRows - 1 }),
        1 => new CellRange(area.First with { Col = 0 }, area.Last with { Col = CellRef.MaxColumns - 1 }),
        _ => area,
    };

    private CellRef Anywhere((int Row, int Col) used) => new(random.Next(used.Row + 3), random.Next(used.Col + 3));

    // A filled cell, mostly.
    private CellRef At(Worksheet sheet, (int Row, int Col) used)
    {
        var filled = random.Next(3) == 0 ? [] : sheet.Cells.CellsInRowOrder().Take(2_000).ToList();
        return filled.Count == 0 ? Anywhere(used) : One(filled);
    }

    private CellRange Area(Worksheet sheet, (int Row, int Col) used, int rows, int columns)
    {
        var at = At(sheet, used);
        return new CellRange(at, new CellRef(Math.Min(CellRef.MaxRows - 1, at.Row + random.Next(rows)), Math.Min(CellRef.MaxColumns - 1, at.Col + random.Next(columns))));
    }

    private CellValue Value() => random.Next(8) switch
    {
        0 => default,
        1 => CellValue.Str("text"),
        2 => CellValue.Bool(random.Next(2) == 0),
        3 => CellValue.Err(CellError.NA),
        4 => CellValue.Num(random.Next(-1000, 60_000) / 8.0),
        _ => CellValue.Num(random.Next(-3, 13)),
    };

    private string Formula(Worksheet sheet, List<Worksheet> sheets)
    {
        var (used, other) = (Used(sheet), One(sheets));
        var (a, b, range) = (At(sheet, used), At(sheet, used), Area(sheet, used, 6, 3));
        var name = "'" + other.Name.Replace("'", "''", StringComparison.Ordinal) + "'!";
        return random.Next(12) switch
        {
            0 => $"{a}+{b}",
            1 => $"SUM({range.First}:{range.Last})",
            2 => $"SUM({name}{range.First}:{range.Last})+{name}{a}",
            3 => $"IF({a}>{b},{a},\"x\")",
            4 => $"SUBTOTAL(109,{range.First}:{range.Last})",
            5 => $"IFERROR({a}/{b},0)&\"\"",
            6 => $"ROW()+COUNT(${range.First}:{range.Last})".Replace("$", string.Empty, StringComparison.Ordinal),
            7 => $"SUM({a}:INDEX({range.First}:{range.Last},1,1))",
            8 => $"COUNTIF({range.First}:{range.Last},\">2\")",
            9 => $"SUM(OFFSET({a},1,0,2,1))",
            10 => $"INDIRECT(\"{a}\")",
            _ => $"SEQUENCE({1 + random.Next(4)})",
        };
    }
}
