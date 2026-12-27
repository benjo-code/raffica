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
        if (value is string formula && formula.StartsWith('='))
        {
            target.SetFormula(at, formula[1..]);
            target.SetResult(at, Evaluator.Evaluate(sheet, at, formula[1..], isArray: false)[0, 0]);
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

    public CellValue Value(string cell, int sheet = 0)
    {
        var at = At(cell);
        return Workbook.Sheets[sheet].Cells.Get(at.Row, at.Col);
    }

    /// <summary>What a formula gives in the cell <paramref name="at"/> of the first sheet.</summary>
    public CellValue[,] Evaluate(string formula, string at = "A1", bool isArray = true) =>
        Evaluator.Evaluate(0, At(at), formula.StartsWith('=') ? formula[1..] : formula, isArray);

    public CellValue One(string formula, string at = "A1", bool isArray = true)
    {
        var result = Evaluate(formula, at, isArray);
        Xunit.Assert.Equal((1, 1), (result.GetLength(0), result.GetLength(1)));
        return result[0, 0];
    }
}
