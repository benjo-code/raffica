using Engine.Common;
using Engine.CSharp.Functions;
using Engine.CSharp.Graph;
using Engine.CSharp.Parser;
using Engine.CSharp.Store;

namespace Engine.CSharp;

/// <summary>
/// The C# candidate: the column store for values, one parsed tree per distinct formula (shared by every cell of a
/// shared formula), the dependency graph with its range index, and a recalculation of the dirty set in topological
/// order (see Recalc.cs).
/// </summary>
public sealed partial class CSharpEngine : ISheetEngine, IEvalHost
{
    const byte Clean = 0, Dirty = 1, Evaluating = 2, Deleted = 3;

    ColumnStore _store = new();
    DependencyGraph _graph = new();
    Evaluator _ev = null!;
    Dictionary<string, string> _names = new(StringComparer.OrdinalIgnoreCase);

    // the formula table, by formula id
    int _count;
    int[] _fs = [], _fr = [], _fc = [];
    FormulaDef[] _fd = [];
    byte[] _st = [];
    int[] _volatile = [];
    bool _neverCalculated;

    public string Name => "csharp";

    /// <summary>Distinct parsed trees after the last load (a shared formula is one).</summary>
    public int DistinctFormulas { get; private set; }

    public ColumnStore Store => _store;

    public void Load(WorkbookInput workbook)
    {
        _store = new ColumnStore();
        _graph = new DependencyGraph();
        _ev = new Evaluator(_store, this);
        _spills.Clear();
        _pending.Clear();
        _pendingAnchors.Clear();
        _names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (k, v) in workbook.Names) _names[k] = v;
        foreach (var sheet in workbook.Sheets) _store.AddSheet(sheet.Name);

        int total = 0;
        foreach (var sheet in workbook.Sheets)
            foreach (var c in sheet.Cells) if (c.Formula is not null) total++;
        _fs = new int[total]; _fr = new int[total]; _fc = new int[total];
        _fd = new FormulaDef[total];
        _st = new byte[total];
        _count = 0;
        var defs = new Dictionary<string, FormulaDef>(StringComparer.Ordinal);
        var volatiles = new List<int>();

        for (int s = 0; s < workbook.Sheets.Count; s++)
        {
            string prefix = s.ToString(System.Globalization.CultureInfo.InvariantCulture) + "\u0001";
            foreach (var c in workbook.Sheets[s].Cells)
            {
                if (c.Formula is null)
                {
                    if (!c.Value.IsEmpty) _store.Set(s, c.Row, c.Col, c.Value);
                    continue;
                }
                var def = Parse(defs, prefix, c.Formula, s, c.Row, c.Col);
                int fid = _count++;
                _fs[fid] = s; _fr[fid] = c.Row; _fc[fid] = c.Col; _fd[fid] = def;
                _st[fid] = Dirty;
                if (def.Volatile) volatiles.Add(fid);
                _store.SetFormula(s, c.Row, c.Col, fid);
                if (!c.Value.IsEmpty) _store.Set(s, c.Row, c.Col, c.Value);
            }
        }
        DistinctFormulas = defs.Count;
        _volatile = [.. volatiles];

        for (int fid = 0; fid < _count; fid++)
        {
            _graph.AddFormula(_fs[fid], _fr[fid], _fc[fid], fid);
            foreach (var rn in _fd[fid].Refs)
                if (rn.TryResolve(_fs[fid], _fr[fid], _fc[fid], out var area)) _graph.AddPrecedent(area, fid);
        }
        _graph.Freeze();
        EnsureStamps();
        _neverCalculated = true;
    }

    FormulaDef Parse(Dictionary<string, FormulaDef> defs, string prefix, string text, int sheet, int row, int col)
    {
        List<Tok> toks;
        try { toks = Lexer.Tokenize(text, row, col); }
        catch (FormatException) { return FormulaParser.Parse(text, this, sheet, row, col); }
        string key = prefix + Lexer.Key(toks);
        if (defs.TryGetValue(key, out var def)) return def;
        def = FormulaParser.Parse(toks, this, sheet);
        defs[key] = def;
        return def;
    }

    public CellValue Get(CellRef cell)
    {
        if ((uint)cell.Sheet >= (uint)_store.SheetCount) return default;
        return _store.Get(cell.Sheet, cell.Row, cell.Col);
    }

    public void ReadRange(int sheet, int row, int col, int rows, int cols, Span<CellValue> into) =>
        _store.ReadRange(sheet, row, col, rows, cols, into);

    public bool Computes(CellRef cell)
    {
        if ((uint)cell.Sheet >= (uint)_store.SheetCount) return true;
        int fid = _store.FormulaAt(cell.Sheet, cell.Row, cell.Col);
        return fid < 0 || _fd[fid].Unsupported is null;
    }

    /// <summary>Why a cell is not computed (the first function or feature the candidate lacks), or null.</summary>
    public string? UnsupportedReason(CellRef cell)
    {
        int fid = _store.FormulaAt(cell.Sheet, cell.Row, cell.Col);
        return fid < 0 ? null : _fd[fid].Unsupported;
    }

    public void Dispose() { }

    // ---- IParseHost and IEvalHost --------------------------------------------------------------------------------

    public int FindSheet(string name) => _store.FindSheet(name);

    public string? FindName(string name, int sheet)
    {
        if (sheet >= 0 && sheet < _store.SheetCount && _names.TryGetValue(_store.SheetName(sheet) + "!" + name, out var local)) return local;
        return _names.TryGetValue(name, out var global) ? global : null;
    }

    public DateTime Now { get; private set; } = DateTime.Now;
}
