using Raffica.Sheets.Engine.Formulas;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Engine.Calculation;

/// <summary>
/// Ranges of a workbook, each with the cell it is known by on the same sheet, and found by the cells they have. It is a <see cref="FormulaGraph"/> in which a cell reads
/// nothing but its range, so finding one costs the same however many there are.
/// </summary>
internal sealed class RangeIndex
{
    private readonly FormulaGraph _graph = new();
    private readonly List<FormulaCells> _found = [];

    /// <summary>How many ranges were compared with the cells asked for so far.</summary>
    public long Examined => _graph.Examined;

    /// <summary>Puts the range of a cell in the place of the one it had.</summary>
    public void Set(SheetId sheet, CellRef key, CellRange range)
    {
        var reference = new Reference(SheetId.None, new RefEnd(range.First.Row, range.First.Col, true, true), new RefEnd(range.Last.Row, range.Last.Col, true, true));
        _graph.Add(new FormulaCells(sheet, key.Col, key.Row, key.Row), new FormulaTree { Root = new ReferenceNode(reference), References = [reference] });
    }

    public void Remove(SheetId sheet, CellRef key) => _graph.Remove(sheet, new CellRange(key, key));

    /// <summary>The cells whose ranges have a cell of <paramref name="range"/>, in no order.</summary>
    public List<CellRef> Keys(SheetId sheet, CellRange range)
    {
        _found.Clear();
        _graph.Dependents(sheet, range, _found);
        return _found.ConvertAll(cells => new CellRef(cells.FirstRow, cells.Col));
    }
}
