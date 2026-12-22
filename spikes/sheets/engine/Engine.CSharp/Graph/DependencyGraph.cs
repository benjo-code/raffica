using Engine.CSharp.Functions;

namespace Engine.CSharp.Graph;

/// <summary>
/// Who reads what. A formula's single-cell references are one sorted key array (sheet, column, row); its ranges are
/// one entry per formula in a list per (sheet, column), so <c>$M$2:M2</c> is one range node and not a fan of single
/// edges; ranges wider than 64 columns live in one list per sheet. A second index lists the formula cells per
/// (sheet, column) in row order, for the edges from a formula to the formulas inside its ranges.
/// </summary>
public sealed class DependencyGraph
{
    public const int WideColumns = 64;

    public readonly struct RangeDep(int r1, int c1, int r2, int c2, int fid)
    {
        public readonly int R1 = r1, C1 = c1, R2 = r2, C2 = c2, Fid = fid;
    }

    sealed class ColumnFormulas
    {
        public readonly List<int> RowsList = [], FidsList = [];
        public int[] Rows = [], Fids = [];
    }

    readonly List<long> _singleKeys = [];
    readonly List<int> _singleFidList = [];
    long[] _sKeys = [];
    int[] _sFids = [];
    readonly Dictionary<long, List<RangeDep>> _ranges = [];
    readonly Dictionary<int, List<RangeDep>> _wide = [];
    readonly Dictionary<long, ColumnFormulas> _formulas = [];
    bool[] _sheetHasFormulas = [];

    public static long Key(int sheet, int col, int row) => ((long)sheet << 40) | ((long)col << 20) | (uint)row;
    static long ColKey(int sheet, int col) => ((long)sheet << 20) | (uint)col;

    public int SingleCount => _sKeys.Length;
    public int RangeCount { get; private set; }

    // ---- building ----------------------------------------------------------------------------------------------------

    public void AddFormula(int sheet, int row, int col, int fid)
    {
        if (sheet >= _sheetHasFormulas.Length) Array.Resize(ref _sheetHasFormulas, sheet + 1);
        _sheetHasFormulas[sheet] = true;
        var key = ColKey(sheet, col);
        if (!_formulas.TryGetValue(key, out var cf)) _formulas[key] = cf = new ColumnFormulas();
        cf.RowsList.Add(row);
        cf.FidsList.Add(fid);
    }

    public void AddPrecedent(in Area a, int fid)
    {
        if (a.IsSingle)
        {
            _singleKeys.Add(Key(a.Sheet, a.C1, a.R1));
            _singleFidList.Add(fid);
            return;
        }
        RangeCount++;
        var dep = new RangeDep(a.R1, a.C1, a.R2, a.C2, fid);
        if (a.Cols > WideColumns)
        {
            if (!_wide.TryGetValue(a.Sheet, out var wl)) _wide[a.Sheet] = wl = [];
            wl.Add(dep);
            return;
        }
        for (int c = a.C1; c <= a.C2; c++)
        {
            var key = ColKey(a.Sheet, c);
            if (!_ranges.TryGetValue(key, out var list)) _ranges[key] = list = [];
            list.Add(dep);
        }
    }

    /// <summary>Sorts the indexes once everything is added.</summary>
    public void Freeze()
    {
        _sKeys = [.. _singleKeys];
        _sFids = [.. _singleFidList];
        Array.Sort(_sKeys, _sFids);
        _singleKeys.Clear(); _singleKeys.TrimExcess();
        _singleFidList.Clear(); _singleFidList.TrimExcess();
        foreach (var cf in _formulas.Values)
        {
            cf.Rows = [.. cf.RowsList];
            cf.Fids = [.. cf.FidsList];
            Array.Sort(cf.Rows, cf.Fids);
            cf.RowsList.Clear(); cf.FidsList.Clear();
        }
    }

    public bool SheetHasFormulas(int sheet) => sheet < _sheetHasFormulas.Length && _sheetHasFormulas[sheet];

    // ---- queries -----------------------------------------------------------------------------------------------------

    /// <summary>Every formula whose static references touch the area (with repeats).</summary>
    public void Dependents(in Area a, List<int> into)
    {
        for (int c = a.C1; c <= a.C2; c++)
        {
            long lo = Key(a.Sheet, c, a.R1), hi = Key(a.Sheet, c, a.R2);
            int i = LowerBound(_sKeys, lo);
            while (i < _sKeys.Length && _sKeys[i] <= hi) into.Add(_sFids[i++]);
            if (_ranges.TryGetValue(ColKey(a.Sheet, c), out var list))
            {
                var span = System.Runtime.InteropServices.CollectionsMarshal.AsSpan(list);
                foreach (ref readonly var d in span)
                    if (d.R1 <= a.R2 && d.R2 >= a.R1) into.Add(d.Fid);
            }
        }
        if (_wide.TryGetValue(a.Sheet, out var wide))
            foreach (var d in wide)
                if (d.R1 <= a.R2 && d.R2 >= a.R1 && d.C1 <= a.C2 && d.C2 >= a.C1) into.Add(d.Fid);
    }

    /// <summary>Every formula cell inside the area.</summary>
    public void FormulasIn(in Area a, List<int> into)
    {
        if (!SheetHasFormulas(a.Sheet)) return;
        if (a.Cols > 4096)
        {
            foreach (var (key, cf) in _formulas)
            {
                int sheet = (int)(key >> 20), col = (int)(key & 0xFFFFF);
                if (sheet == a.Sheet && col >= a.C1 && col <= a.C2) Collect(cf, a.R1, a.R2, into);
            }
            return;
        }
        for (int c = a.C1; c <= a.C2; c++)
            if (_formulas.TryGetValue(ColKey(a.Sheet, c), out var cf)) Collect(cf, a.R1, a.R2, into);
    }

    static void Collect(ColumnFormulas cf, int r1, int r2, List<int> into)
    {
        int i = Array.BinarySearch(cf.Rows, r1);
        if (i < 0) i = ~i;
        else while (i > 0 && cf.Rows[i - 1] == r1) i--;
        for (; i < cf.Rows.Length && cf.Rows[i] <= r2; i++) into.Add(cf.Fids[i]);
    }

    static int LowerBound(long[] keys, long value)
    {
        int lo = 0, hi = keys.Length;
        while (lo < hi)
        {
            int mid = (lo + hi) >>> 1;
            if (keys[mid] < value) lo = mid + 1; else hi = mid;
        }
        return lo;
    }
}
