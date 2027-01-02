using System.Globalization;
using Raffica.Sheets.Engine.Calculation;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Tests.Engine.Support;

/// <summary>A workbook for the tests of the calculation. A formula that is put in is calculated at once, in the order given, and its result stored.</summary>
internal sealed class CalcBook
{
    public CalcBook(CultureInfo? culture = null, params string[] sheets)
    {
        Culture = culture ?? CultureInfo.InvariantCulture;
        Workbook = new Workbook();
        foreach (var name in sheets.Length == 0 ? ["Sheet1"] : sheets)
        {
            Workbook.AddSheet(name);
        }
    }

    public Workbook Workbook { get; }

    public CultureInfo Culture { get; }

    public FormulaEvaluator Evaluator => new(Workbook, new CalcOptions(Culture, () => new DateTime(2026, 6, 15, 12, 0, 0)));

    public static CalcBook With(params (string Cell, object Value)[] cells)
    {
        var book = new CalcBook();
        foreach (var (cell, value) in cells)
        {
            book.Set(cell, value);
        }

        return book;
    }

    public static CellRef At(string cell) => CellRef.TryParse(cell, out var at) ? at : throw new ArgumentException("No cell: " + cell, nameof(cell));

    public void Set(string cell, object value, int sheet = 0)
    {
        var target = Workbook.Sheets[sheet];
        var at = At(cell);
        if (value is string spilling && spilling.StartsWith("=SEQUENCE(", StringComparison.Ordinal))
        {
            Spill(target, sheet, at, spilling[1..]);
            return;
        }

        if (value is string formula && formula.StartsWith('='))
        {
            target.SetFormula(at, formula[1..]);
            target.SetResult(at, Result(Nth(sheet), at, formula[1..], isArray: false)[0, 0]);
            return;
        }

        target.SetValue(at, value switch
        {
            CellValue raw => raw,
            string text => CellValue.Str(text),
            bool logical => CellValue.Bool(logical),
            _ => CellValue.Num(Convert.ToDouble(value, CultureInfo.InvariantCulture)),
        });
    }

    // A dynamic array formula as a file has it: its range on the anchor, cell metadata, and the results in the range. #SPILL! when a cell of the range is taken.
    private void Spill(Worksheet target, int sheet, CellRef at, string formula)
    {
        var result = Result(Nth(sheet), at, formula, isArray: true);
        var range = new CellRange(at, new CellRef(at.Row + result.GetLength(0) - 1, at.Col + result.GetLength(1) - 1));
        var isBlocked = false;
        for (var row = range.First.Row; row <= range.Last.Row; row++)
        {
            for (var col = range.First.Col; col <= range.Last.Col; col++)
            {
                isBlocked |= (row, col) != (at.Row, at.Col) && target.Cells.Contains(row, col);
            }
        }

        range = isBlocked ? new CellRange(at, at) : range;
        target.Cells.SetFormula(at.Row, at.Col, target.Formulas.Add(new CellFormula(FormulaKind.Array, formula, at, range, [])));
        target.Extras[at] = new CellExtra("1", null, false, null, null, null);
        for (var row = range.First.Row; row <= range.Last.Row; row++)
        {
            for (var col = range.First.Col; col <= range.Last.Col; col++)
            {
                target.SetResult(new CellRef(row, col), isBlocked ? CellValue.Err(CellError.Spill) : result[row - at.Row, col - at.Col]);
            }
        }
    }

    public CellValue Value(string cell, int sheet = 0)
    {
        var at = At(cell);
        return Workbook.Sheets[sheet].Cells.Get(at.Row, at.Col);
    }

    /// <summary>What a formula gives in the cell <paramref name="at"/> of the first sheet.</summary>
    public CellValue[,] Evaluate(string formula, string at = "A1", bool isArray = true) =>
        Result(Nth(0), At(at), formula.StartsWith('=') ? formula[1..] : formula, isArray);

    private CellValue[,] Result(SheetId sheet, CellRef at, string formula, bool isArray)
    {
        var evaluator = Evaluator;
        var result = evaluator.Evaluate(sheet, at, formula, isArray);
        Xunit.Assert.Equal(0, evaluator.Failures);
        return result;
    }

    public CellValue One(string formula, string at = "A1", bool isArray = true)
    {
        var result = Evaluate(formula, at, isArray);
        Xunit.Assert.Equal((1, 1), (result.GetLength(0), result.GetLength(1)));
        return result[0, 0];
    }
}
