using System.Globalization;
using Raffica.Sheets.Engine.Calculation;
using Raffica.Sheets.Model;
using Xunit;

namespace Raffica.Sheets.Tests.Engine.Support;

/// <summary>A workbook with its calculator. Cells that are filled have the value a file would give them, those that are edited are told to the calculator.</summary>
internal sealed class CalculatedBook
{
    public CalculatedBook(params string[] sheets)
    {
        Workbook = new Workbook();
        foreach (var name in sheets.Length == 0 ? ["Sheet1"] : sheets)
        {
            Workbook.AddSheet(name);
        }

        Calculator = NewCalculator();
    }

    public Workbook Workbook { get; }

    public Calculator Calculator { get; private set; }

    public DateTime Now { get; set; } = new(2026, 6, 15, 12, 0, 0);

    /// <summary>A constant, or a formula with the value that the file has for it: null for none.</summary>
    public CalculatedBook Fill(string cell, object value, object? stored = null, int sheet = 0)
    {
        var (at, target) = (CalcBook.At(cell), Workbook.Sheets[sheet]);
        if (value is string text && text.StartsWith('='))
        {
            target.SetFormula(at, text[1..]);
            if (stored is not null)
            {
                target.SetResult(at, ValueOf(stored));
            }
        }
        else
        {
            target.SetValue(at, ValueOf(value));
        }

        return this;
    }

    /// <summary>An array formula with the range and the values of a file.</summary>
    public CalculatedBook FillArray(string range, string formula, params object[] stored)
    {
        Assert.True(CellRange.TryParse(range, out var cells));
        var target = Workbook.Sheets[0];
        target.Cells.SetFormula(cells.First.Row, cells.First.Col, target.Formulas.Add(new CellFormula(FormulaKind.Array, formula[1..], cells.First, cells, [])));
        for (var i = 0; i < stored.Length; i++)
        {
            target.SetResult(new CellRef(cells.First.Row + i, cells.First.Col), ValueOf(stored[i]));
        }

        return this;
    }

    /// <summary>What is there now counts as the content of a file that was opened, and its formulas are read.</summary>
    public CalculatedBook Open()
    {
        Workbook.MarkClean();
        Assert.True(Calculator.Prepare(() => false));
        return this;
    }

    /// <summary>As <see cref="Open"/> with another calculator, which knows nothing of what was done before.</summary>
    public CalculatedBook Reopen()
    {
        Calculator = NewCalculator();
        return Open();
    }

    public void Edit(string cell, object? value, int sheet = 0)
    {
        Fill(cell, value ?? default(CellValue), null, sheet);
        Changed(cell, sheet);
    }

    public void Changed(string range, int sheet = 0)
    {
        Assert.True(CellRange.TryParse(range, out var cells));
        Calculator.CellsChanged(sheet, cells);
    }

    public void Run() => Assert.True(Calculator.Run(() => false));

    public void EditAndRun(string cell, object? value, int sheet = 0)
    {
        Edit(cell, value, sheet);
        Run();
    }

    public CellValue this[string cell, int sheet = 0] => Workbook.Sheets[sheet].Cells.Get(CalcBook.At(cell).Row, CalcBook.At(cell).Col);

    public CellState State(string cell, int sheet = 0) => Calculator.StateOf(sheet, CalcBook.At(cell));

    /// <summary>The values and states of cells, for a comparison: "A1=0 Cycle".</summary>
    public string Show(params string[] cells) => string.Join(", ", cells.Select(cell => $"{cell}={Text(this[cell])} {State(cell)}"));

    public static string Text(CellValue value) => value.Kind switch
    {
        CellKind.Number => value.Number.ToString("R", CultureInfo.InvariantCulture),
        CellKind.Text => $"\"{value.Text}\"",
        CellKind.Bool => value.Number != 0 ? "TRUE" : "FALSE",
        CellKind.Error => "#" + value.Error,
        _ => "-",
    };

    private Calculator NewCalculator() => new(Workbook, new CalcOptions(CultureInfo.InvariantCulture, () => Now));

    private static CellValue ValueOf(object value) => value switch
    {
        CellValue raw => raw,
        string text => CellValue.Str(text),
        bool logical => CellValue.Bool(logical),
        _ => CellValue.Num(Convert.ToDouble(value, CultureInfo.InvariantCulture)),
    };
}
