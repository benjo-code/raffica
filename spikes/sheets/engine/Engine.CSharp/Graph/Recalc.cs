using Engine.Common;
using Engine.CSharp.Functions;
using Engine.CSharp.Store;

namespace Engine.CSharp;

/// <summary>
/// Recalculation: an edit marks its cell changed; the dirty closure walks the dependency graph from the changed cells
/// (and the spill ranges of dirty anchors); an iterative Tarjan pass over the dirty formulas gives them in topological
/// order and finds cycles (every formula of a cycle is #CALC!); run-time references (OFFSET, INDIRECT, a spill range)
/// calculate what they reach on demand. A spill that changes its range starts one more pass for its readers.
/// </summary>
public sealed partial class CSharpEngine
{
    sealed class SpillState
    {
        public Area? Active;     // the range the formula spills into now
        public Area Wanted;      // the range it wanted at its last calculation
        public bool Blocked;
    }

    readonly Dictionary<int, SpillState> _spills = [];
    readonly List<Area> _pending = [];
    readonly List<int> _pendingAnchors = [];
    readonly List<int> _dirty = [];
    readonly List<Area> _spillChanged = [];
    readonly List<int> _depBuf = [];
    readonly List<int> _edgeBuf = [];
    readonly List<int> _areaBuf = [];
    readonly List<int> _scc = [];
    readonly Queue<Area> _queue = new();

    int[] _visit = [], _index = [], _low = [], _onStack = [], _self = [];
    int _gen;
    Frame[] _frames = new Frame[256];

    struct Frame
    {
        public int Fid, EdgeStart, EdgeEnd, Pos;
    }

    void EnsureStamps()
    {
        _visit = new int[_count]; _index = new int[_count]; _low = new int[_count];
        _onStack = new int[_count]; _self = new int[_count];
        _gen = 0;
    }

    // ---- the public calls ----------------------------------------------------------------------------------------

    public void RecalculateAll()
    {
        Now = DateTime.Now;
        _pending.Clear();
        _pendingAnchors.Clear();
        _dirty.Clear();
        for (int fid = 0; fid < _count; fid++)
        {
            if (_st[fid] == Deleted) continue;
            _st[fid] = Dirty;
            _dirty.Add(fid);
        }
        _neverCalculated = false;
        RunPasses();
    }

    public void SetValue(CellRef cell, CellValue value)
    {
        int s = cell.Sheet, r = cell.Row, c = cell.Col;
        int fid = _store.FormulaAt(s, r, c);
        if (fid >= 0)
        {
            _st[fid] = Deleted;
            _store.SetFormula(s, r, c, -1);
            if (_spills.Remove(fid, out var sp) && sp.Active is { } old)
            {
                ClearSpillCells(old);
                _pending.Add(old);
            }
        }
        _store.Set(s, r, c, value);
        _pending.Add(new Area(s, r, c, r, c));
        foreach (var (anchor, sp) in _spills)
        {
            if (_fs[anchor] == s && _fr[anchor] == r && _fc[anchor] == c) continue;
            if (sp.Active is { } a && a.Contains(s, r, c) || sp.Blocked && sp.Wanted.Contains(s, r, c)) _pendingAnchors.Add(anchor);
        }
    }

    public void Recalculate()
    {
        if (_neverCalculated) { RecalculateAll(); return; }
        Now = DateTime.Now;
        var q = _queue;
        q.Clear();
        foreach (var a in _pending) q.Enqueue(a);
        _pending.Clear();
        foreach (var anchor in _pendingAnchors) MarkDirty(anchor, q);
        _pendingAnchors.Clear();
        foreach (var v in _volatile) MarkDirty(v, q);
        Propagate(q);
        RunPasses();
    }

    // ---- dirty marking -------------------------------------------------------------------------------------------

    void MarkDirty(int fid, Queue<Area> q)
    {
        if (_st[fid] != Clean) return;
        _st[fid] = Dirty;
        _dirty.Add(fid);
        q.Enqueue(new Area(_fs[fid], _fr[fid], _fc[fid], _fr[fid], _fc[fid]));
        if (_spills.TryGetValue(fid, out var sp) && sp.Active is { } a) q.Enqueue(a);
    }

    void Propagate(Queue<Area> q)
    {
        var buf = _depBuf;
        while (q.TryDequeue(out var a))
        {
            buf.Clear();
            _graph.Dependents(a, buf);
            foreach (var fid in buf) MarkDirty(fid, q);
        }
    }

    void RunPasses()
    {
        for (int pass = 0; pass < 32 && _dirty.Count > 0; pass++)
        {
            OrderAndEvaluate();
            _dirty.Clear();
            if (_spillChanged.Count == 0) break;
            var q = _queue;
            q.Clear();
            foreach (var a in _spillChanged)
            {
                q.Enqueue(a);
                foreach (var (anchor, sp) in _spills)
                    if (sp.Blocked && sp.Wanted.Intersects(a)) MarkDirty(anchor, q);
            }
            _spillChanged.Clear();
            Propagate(q);
        }
        _spillChanged.Clear();
    }

    // ---- ordering: iterative Tarjan over the dirty formulas -----------------------------------------------------

    void OrderAndEvaluate()
    {
        if (++_gen == int.MaxValue) { EnsureStamps(); _gen = 1; }
        int gen = _gen, counter = 0, depth = 0;
        var roots = _dirty.ToArray();
        foreach (var root in roots)
        {
            if (_st[root] != Dirty || _visit[root] == gen) continue;
            Push(root, ref depth, ref counter, gen);
            while (depth > 0)
            {
                ref var f = ref _frames[depth - 1];
                int v = f.Fid;
                if (f.Pos < f.EdgeEnd)
                {
                    int w = _edgeBuf[f.Pos++];
                    if (_st[w] != Dirty) continue;
                    if (_visit[w] != gen) Push(w, ref depth, ref counter, gen);
                    else if (_onStack[w] == gen && _index[w] < _low[v]) _low[v] = _index[w];
                    continue;
                }
                _edgeBuf.RemoveRange(f.EdgeStart, _edgeBuf.Count - f.EdgeStart);
                depth--;
                if (_low[v] == _index[v]) EmitComponent(v, gen);
                if (depth > 0)
                {
                    int parent = _frames[depth - 1].Fid;
                    if (_low[v] < _low[parent]) _low[parent] = _low[v];
                }
            }
        }
    }

    void Push(int v, ref int depth, ref int counter, int gen)
    {
        _visit[v] = gen;
        _index[v] = _low[v] = counter++;
        _onStack[v] = gen;
        _scc.Add(v);
        int es = _edgeBuf.Count;
        CollectEdges(v, gen);
        if (depth == _frames.Length) Array.Resize(ref _frames, depth * 2);
        _frames[depth++] = new Frame { Fid = v, EdgeStart = es, EdgeEnd = _edgeBuf.Count, Pos = es };
    }

    void EmitComponent(int v, int gen)
    {
        int start = _scc.LastIndexOf(v);
        int size = _scc.Count - start;
        if (size == 1 && _self[v] != gen)
        {
            _onStack[v] = 0;
            _scc.RemoveAt(start);
            if (_st[v] == Dirty) Evaluate(v);
            return;
        }
        for (int i = start; i < _scc.Count; i++)
        {
            int w = _scc[i];
            _onStack[w] = 0;
            if (_st[w] != Dirty) continue;
            SetResult(w, CellValue.Err(ErrorKind.Calc));
            _st[w] = Clean;
        }
        _scc.RemoveRange(start, size);
    }

    /// <summary>Appends the dirty formulas the formula reads through its static references (and dirty spill anchors whose range it reads).</summary>
    void CollectEdges(int v, int gen)
    {
        var def = _fd[v];
        int s = _fs[v], r = _fr[v], c = _fc[v];
        foreach (var rn in def.Refs)
        {
            if (!rn.TryResolve(s, r, c, out var a)) continue;
            if (_graph.SheetHasFormulas(a.Sheet))
            {
                if (a.IsSingle)
                {
                    int w = _store.FormulaAt(a.Sheet, a.R1, a.C1);
                    if (w >= 0) AddEdge(v, w, gen);
                }
                else
                {
                    _areaBuf.Clear();
                    _graph.FormulasIn(a, _areaBuf);
                    foreach (var w in _areaBuf) AddEdge(v, w, gen);
                }
            }
            if (_spills.Count > 0)
                foreach (var (anchor, sp) in _spills)
                {
                    if (anchor == v || _st[anchor] != Dirty) continue;
                    if (sp.Active is { } act && act.Intersects(a) || sp.Wanted.Intersects(a)) _edgeBuf.Add(anchor);
                }
        }
    }

    void AddEdge(int v, int w, int gen)
    {
        if (_st[w] != Dirty && _st[w] != Evaluating) return;
        if (w == v) { _self[v] = gen; return; }
        _edgeBuf.Add(w);
    }

    // ---- on-demand calculation for run-time references -----------------------------------------------------------

    public void EnsureComputed(in Area area)
    {
        if (_graph.SheetHasFormulas(area.Sheet))
        {
            var list = new List<int>();
            _graph.FormulasIn(area, list);
            foreach (var w in list) if (_st[w] == Dirty) Pull(w);
        }
        if (_spills.Count > 0)
        {
            List<int>? anchors = null;
            foreach (var (anchor, sp) in _spills)
                if (_st[anchor] == Dirty && (sp.Active is { } act && act.Intersects(area) || sp.Wanted.Intersects(area))) (anchors ??= []).Add(anchor);
            if (anchors is not null) foreach (var a in anchors) Pull(a);
        }
    }

    /// <summary>Calculates a dirty formula and, first, the dirty formulas it reads. A formula met again while it is being calculated is a cycle and keeps its old value.</summary>
    void Pull(int v)
    {
        if (_st[v] != Dirty) return;
        _st[v] = Evaluating;
        int es = _edgeBuf.Count;
        CollectEdges(v, 0);
        int ee = _edgeBuf.Count;
        for (int i = es; i < ee; i++)
        {
            int w = _edgeBuf[i];
            if (_st[w] == Dirty) Pull(w);
        }
        _edgeBuf.RemoveRange(es, _edgeBuf.Count - es);
        Evaluate(v);
    }

    public bool TrySpill(int sheet, int row, int col, out Area area, out ErrorKind error)
    {
        area = default;
        error = ErrorKind.None;
        if ((uint)sheet >= (uint)_store.SheetCount) return false;
        int fid = _store.FormulaAt(sheet, row, col);
        if (fid < 0 || _st[fid] == Deleted) return false;
        if (_st[fid] == Dirty) Pull(fid);
        if (_spills.TryGetValue(fid, out var sp))
        {
            if (sp.Active is { } a) { area = a; return true; }
            if (sp.Blocked) { error = ErrorKind.Spill; return true; }
        }
        area = new Area(sheet, row, col, row, col);
        return true;
    }

    // ---- evaluation and results ----------------------------------------------------------------------------------

#if PROFILE
    /// <summary>Time spent in formula evaluation and the number of evaluations, for the profile command. Only in a build with -p:SheetsProfile=true: they sit in the path of every evaluation, so the timed build has none.</summary>
    public long EvaluateTicks, Evaluations;
#endif

    void Evaluate(int v)
    {
#if PROFILE
        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        Evaluations++;
#endif
        _st[v] = Evaluating;
        var def = _fd[v];
        var ctx = new Ctx(_fs[v], _fr[v], _fc[v], def.Locals > 0 ? new Val[def.Locals] : null);
        var res = def.Root.Eval(_ev, ctx);
        switch (res.Tag)
        {
            case VTag.Ref:
                if (res.R.IsSingle)
                {
                    _ev.Touch(res.R);
                    SetResult(v, _store.Get(res.R.Sheet, res.R.R1, res.R.C1));
                }
                else SpillTo(v, _ev.ReadArea(res.R));
                break;
            case VTag.Array:
                if (res.A!.Items.Length == 1) SetResult(v, res.A.Items[0]);
                else if (res.A.Items.Length == 0) SetResult(v, CellValue.Err(ErrorKind.Calc));
                else SpillTo(v, res.A);
                break;
            case VTag.Missing:
                SetResult(v, CellValue.Num(0));
                break;
            default:
                SetResult(v, res.S);
                break;
        }
        _st[v] = Clean;
#if PROFILE
        EvaluateTicks += System.Diagnostics.Stopwatch.GetTimestamp() - t0;
#endif
    }

    static CellValue Shown(in CellValue v) => v.Kind == CellKind.Empty ? CellValue.Num(0) : v;

    /// <summary>A single value for a formula: an empty result shows as 0, and a former spill range is cleared.</summary>
    void SetResult(int v, in CellValue value)
    {
        if (_spills.Remove(v, out var sp) && sp.Active is { } old)
        {
            ClearSpillCells(old);
            _spillChanged.Add(old);
        }
        _store.Set(_fs[v], _fr[v], _fc[v], Shown(value));
    }

    void SpillTo(int v, ArrayVal arr)
    {
        int s = _fs[v], r = _fr[v], c = _fc[v];
        if (!_spills.TryGetValue(v, out var sp)) _spills[v] = sp = new SpillState();
        var old = sp.Active;
        bool fits = r + arr.Rows <= A1.MaxRows && c + arr.Cols <= A1.MaxCols;
        var want = fits ? new Area(s, r, c, r + arr.Rows - 1, c + arr.Cols - 1) : new Area(s, r, c, r, c);
        sp.Wanted = want;
        if (!fits || IsBlocked(want, old))
        {
            if (old is { } o) { ClearSpillCells(o); _spillChanged.Add(o); }
            sp.Active = null;
            sp.Blocked = true;
            _store.Set(s, r, c, CellValue.Err(ErrorKind.Spill));
            return;
        }
        if (old is { } prev && prev != want) ClearSpillCells(prev, want);
        for (int i = 0; i < arr.Rows; i++)
            for (int j = 0; j < arr.Cols; j++)
                _store.Set(s, r + i, c + j, Shown(arr.Items[i * arr.Cols + j]), spilled: i != 0 || j != 0);
        sp.Active = want;
        sp.Blocked = false;
        if (old != want)
        {
            _spillChanged.Add(old is { } p
                ? new Area(s, Math.Min(p.R1, want.R1), Math.Min(p.C1, want.C1), Math.Max(p.R2, want.R2), Math.Max(p.C2, want.C2))
                : want);
        }
    }

    /// <summary>A spill is blocked by any value or formula in its range other than its anchor and its own former spill.</summary>
    bool IsBlocked(in Area want, Area? old)
    {
        for (int c = want.C1; c <= want.C2; c++)
        {
            var column = _store.ColumnAt(want.Sheet, c);
            if (column is null) continue;
            for (int r = want.R1; r <= want.R2; r++)
            {
                if (r == want.R1 && c == want.C1) continue;
                var b = column.BlockAt(r >> ColumnStore.Shift);
                if (b is null) { r |= ColumnStore.Mask; continue; }
                int i = r & ColumnStore.Mask;
                if (b.Formulas is { } f && f[i] != 0) return true;
                byte k = b.Kinds[i];
                if ((k & ColumnStore.KindMask) == 0) continue;
                if ((k & ColumnStore.SpillFlag) != 0 && old is { } o && o.Contains(want.Sheet, r, c)) continue;
                return true;
            }
        }
        return false;
    }

    /// <summary>Empties the spilled cells of a range (never its anchor, never a value typed over it), except those in <paramref name="keep"/>.</summary>
    void ClearSpillCells(in Area a, Area? keep = null)
    {
        for (int c = a.C1; c <= a.C2; c++)
        {
            var column = _store.ColumnAt(a.Sheet, c);
            if (column is null) continue;
            for (int r = a.R1; r <= a.R2; r++)
            {
                var b = column.BlockAt(r >> ColumnStore.Shift);
                if (b is null) { r |= ColumnStore.Mask; continue; }
                int i = r & ColumnStore.Mask;
                if ((b.Kinds[i] & ColumnStore.SpillFlag) == 0) continue;
                if (keep is { } k && k.Contains(a.Sheet, r, c)) continue;
                b.Kinds[i] = 0;
            }
        }
    }
}
