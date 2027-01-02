using System.Globalization;
using Raffica.Sheets.Engine.Calculation;
using Raffica.Sheets.Engine.Formulas;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Tests.Engine.Support;

/// <summary>
/// Makes edits that a calculation has something to do for: mostly in cells that a formula reads, in formulas, in cells that were edited before, and in and beside what an
/// array formula fills. Everything comes from the random numbers and the workbook as it is.
/// </summary>
internal sealed class EditMaker(Workbook workbook, Calculator calculator, Random random)
{
    private static readonly string[] s_texts = ["a", "12", "x*", "1.5", "TRUE", " ", "north"];

    private readonly TreeCache _trees = new(workbook);
    private readonly List<Worksheet> _sheets = [.. workbook.Sheets.Where(sheet => sheet.IsLoaded)];
    private readonly List<(SheetId Sheet, CellRef At)> _edited = [];

    public bool HasFormulas => Formulas().Count > 0;

    /// <summary>An edit that changes what the cell holds, but may be refused because the cell belongs to an array formula.</summary>
    public Edit Next()
    {
        while (true)
        {
            var (sheet, at) = Target();
            var cells = workbook.Sheet(sheet).Cells;
            var edit = random.Next(10) switch
            {
                < 5 => new Edit(sheet, at, Value(sheet)),
                < 8 => new Edit(sheet, at, default, Formula(sheet, at)),
                _ => new Edit(sheet, at, default),
            };
            if (edit.Kind == EditKind.Formula ? workbook.Sheet(sheet).FormulaText(at) != edit.Formula : cells.Formula(at.Row, at.Col) >= 0 || cells.Get(at.Row, at.Col) != edit.Value)
            {
                _edited.Add((sheet, at));
                return edit;
            }
        }
    }

    /// <summary>
    /// A formula that spills, which may be refused as above. Its size comes from other cells mostly, so later edits change it, and it stands where it gets into the way of
    /// another one or has that in its own as often as not.
    /// </summary>
    public Edit NextSpill()
    {
        var (sheet, at) = Target();
        var spills = Formulas().Where(cell => workbook.Sheet(cell.Sheet).IsDynamicArray(cell.At)).ToList();
        if (spills.Count > 0 && random.Next(2) == 0)
        {
            (sheet, at) = One(spills);
            var last = calculator.SpillOf(sheet, at)!.Value.Last;
            at = random.Next(3) switch
            {
                0 => new CellRef(random.Next(at.Row, last.Row + 1), Math.Max(0, at.Col - 1)),
                1 => new CellRef(Math.Max(0, at.Row - 1), random.Next(at.Col, last.Col + 1)),
                _ => Inside(new CellRange(at, last), 2),
            };
        }

        _edited.Add((sheet, at));
        return new Edit(sheet, at, default, Spill(sheet), Spills: true);
    }

    private T One<T>(IReadOnlyList<T> of) => of[random.Next(of.Count)];

    private List<(SheetId Sheet, CellRef At)> Formulas() =>
        [.. _sheets.SelectMany(sheet => sheet.Cells.CellsInRowOrder().Where(at => sheet.Cells.Formula(at.Row, at.Col) >= 0).Select(at => (sheet.Id, at)))];

    private (SheetId Sheet, CellRef At) Target()
    {
        if (random.Next(4) == 0 && InTheWay() is { } array)
        {
            return (random.Next(3) == 0 ? null : Read(array.Sheet, array.At)) ?? array;
        }

        var formulas = Formulas();
        var choice = random.Next(20);
        if (formulas.Count > 0 && choice < 15)
        {
            var (sheet, at) = One(formulas);
            switch (choice)
            {
                case < 9:
                    return Read(sheet, at) ?? (sheet, at);
                case < 12:
                    return (sheet, at);
                default:
                    var arrays = formulas.Where(cell => calculator.SpillOf(cell.Sheet, cell.At) is not null).ToList();
                    if (arrays.Count > 0)
                    {
                        // What it reads may give it another size.
                        (sheet, at) = One(arrays);
                        return (random.Next(2) == 0 ? Read(sheet, at) : null) ?? (sheet, Inside(calculator.SpillOf(sheet, at)!.Value, 1));
                    }

                    break;
            }
        }

        return choice < 17 && _edited.Count > 0 ? One(_edited) : Anywhere();
    }

    // The spill that is next to one without room, so that an edit of it or of what it reads may give the other one room.
    private (SheetId Sheet, CellRef At)? InTheWay()
    {
        var blocked = CalculationOracle.BlockedSpills(workbook, calculator);
        if (blocked.Count == 0)
        {
            return null;
        }

        var (sheet, at) = One(blocked);
        var formulas = workbook.Sheet(sheet).Formulas;
        var next = formulas.Ranged.Select(id => calculator.SpillOf(sheet, formulas[id].Anchor)).OfType<CellRange>().Where(range => range.First != range.Last)
            .OrderBy(range => Math.Max(Math.Max(range.First.Row - at.Row, at.Row - range.Last.Row), Math.Max(range.First.Col - at.Col, at.Col - range.Last.Col)))
            .Select(range => (CellRef?)range.First).FirstOrDefault();
        return next is { } first ? (sheet, first) : null;
    }

    // A cell of the used part of a sheet, or just outside of it.
    private (SheetId Sheet, CellRef At) Anywhere()
    {
        var sheet = One(_sheets);
        return (sheet.Id, Inside(new CellRange(default, new CellRef(Math.Max(1, sheet.Cells.RowCount), Math.Max(1, sheet.Cells.ColumnCount))), 1));
    }

    // A cell that a formula reads, in the part of the sheet that has cells.
    private (SheetId Sheet, CellRef At)? Read(SheetId sheet, CellRef at)
    {
        var references = _trees.OfFormula(sheet, workbook.Sheet(sheet).Cells.Formula(at.Row, at.Col)).References;
        if (references.Count == 0 || !One(references).TryResolve(sheet, at, out var target, out var range) || !workbook.Sheet(target).IsLoaded)
        {
            return null;
        }

        var cells = workbook.Sheet(target).Cells;
        var last = new CellRef(
            Math.Min(range.Last.Row, Math.Max(range.First.Row, cells.RowCount)), Math.Min(range.Last.Col, Math.Max(range.First.Col, cells.ColumnCount)));
        return (target, Inside(range with { Last = last }, 0));
    }

    private CellRef Inside(CellRange range, int more) => new(
        Math.Min(CellRef.MaxRows - 1, random.Next(range.First.Row, range.Last.Row + 1 + more)),
        Math.Min(CellRef.MaxColumns - 1, random.Next(range.First.Col, range.Last.Col + 1 + more)));

    private CellValue Value(SheetId sheet)
    {
        switch (random.Next(8))
        {
            case < 4:
                return CellValue.Num(random.Next(-3, 13));
            case 4:
                return CellValue.Num(random.Next(-1000, 60_000) / 8.0);
            case 5:
                return CellValue.Str(One(s_texts));
            case 6:
                return random.Next(3) == 0 ? CellValue.Err(CellError.NA) : CellValue.Bool(random.Next(2) == 0);
            default:
                // What another cell has, which a lookup or a criterion may be after.
                var at = Near(sheet);
                var value = workbook.Sheet(sheet).Cells.Get(at.Row, at.Col);
                return value.Kind switch
                {
                    CellKind.Number => CellValue.Num(value.Number),
                    CellKind.Text => CellValue.Str(value.Text!),
                    _ => CellValue.Num(1),
                };
        }
    }

    private CellRef Near(SheetId sheet)
    {
        var cells = workbook.Sheet(sheet).Cells;
        return Inside(new CellRange(default, new CellRef(Math.Max(1, cells.RowCount), Math.Max(1, cells.ColumnCount))), 0);
    }

    private string Range(SheetId sheet)
    {
        var (a, b) = (Near(sheet), Near(sheet));
        var last = new CellRef(Math.Min(Math.Max(a.Row, b.Row), Math.Min(a.Row, b.Row) + 50), Math.Max(a.Col, b.Col));
        return new CellRange(new CellRef(Math.Min(a.Row, b.Row), Math.Min(a.Col, b.Col)), last) is var range && range.First == range.Last
            ? range.First + ":" + range.First
            : range.ToString();
    }

    private string Spill(SheetId sheet)
    {
        var (a, b) = (Near(sheet), Near(sheet));
        var range = new CellRange(a, new CellRef(Math.Min(CellRef.MaxRows - 1, a.Row + random.Next(1, 5)), Math.Min(CellRef.MaxColumns - 1, a.Col + random.Next(3))));
        return random.Next(10) switch
        {
            < 4 => $"SEQUENCE(IFERROR(MOD(INT({a}),5)+1,3),{random.Next(1, 4)})",
            4 => $"SEQUENCE(1,IFERROR(MOD(INT({a}),4)+1,2),{b})",
            5 => $"SEQUENCE({a})",
            6 => $"{range}",
            7 => $"_xlfn._xlws.SORT({range})",
            8 => $"_xlfn.UNIQUE({range})&{b}",
            _ => $"_xlfn._xlws.FILTER({range},{range with { Last = range.Last with { Col = range.First.Col } }}<>{b},\"none\")",
        };
    }

    private string Formula(SheetId sheet, CellRef at)
    {
        var (a, b, range) = (Near(sheet), Near(sheet), Range(sheet));
        switch (random.Next(18))
        {
            case 0: return $"{a}+{b}";
            case 1: return $"SUM({range})";
            case 2: return $"IF({a}>{b},{a},\"x\")";
            case 3: return $"COUNTIF({range},\">2\")";
            case 4: return $"IFERROR({a}/{b},0)";
            case 5: return $"INDIRECT(\"{a}\")";
            case 6: return $"SUM(OFFSET({a},1,0,2,1))";
            case 7: return $"MATCH({a},{new CellRange(b with { Row = 0 }, b with { Row = 20 })},0)";
            case 8: return $"LEFT({a},2)&\"-\"&{b}";
            case 9: return $"SUBTOTAL(9,{range})";
            case 10: return random.Next(2) == 0 ? "NOW()" : $"MEDIAN({range})";
            case 11:
                var other = One(_sheets);
                return $"'{other.Name.Replace("'", "''", StringComparison.Ordinal)}'!{Near(other.Id)}&\"\"";
            case 12: return $"ISBLANK({a})";
            case 13:
                var arrays = Formulas().Where(cell => cell.Sheet == sheet && workbook.Sheet(sheet).IsDynamicArray(cell.At)).ToList();
                return arrays.Count == 0 ? $"MAX({range})" : string.Create(CultureInfo.InvariantCulture, $"SUM(_xlfn.ANCHORARRAY({One(arrays).At}))");
            default:
                // What another cell of the sheet has, as it would be pasted.
                var formulas = Formulas().Where(cell => cell.Sheet == sheet).ToList();
                return formulas.Count > 0 && One(formulas) is var source && workbook.Sheet(sheet).Formulas[workbook.Sheet(sheet).Cells.Formula(source.At.Row, source.At.Col)].Text.Length > 0
                    ? workbook.Sheet(sheet).Formulas.TextAt(workbook.Sheet(sheet).Cells.Formula(source.At.Row, source.At.Col), at)
                    : $"{a}*2";
        }
    }
}
