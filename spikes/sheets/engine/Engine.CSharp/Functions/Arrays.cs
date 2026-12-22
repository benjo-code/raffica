using Engine.Common;
using Engine.CSharp.Parser;

namespace Engine.CSharp.Functions;

public static partial class Registry
{
    /// <summary>A cell value inside a dynamic-array result: a reference to an empty cell becomes 0, as Excel shows it.</summary>
    static CellValue Out(in CellValue v) => v.Kind == CellKind.Empty ? CellValue.Num(0) : v;

    static Val Filter(Evaluator ev, Node[] args, in Ctx ctx)
    {
        var src = args[0].Eval(ev, ctx);
        if (src.IsError) return src;
        var inc = args[1].Eval(ev, ctx);
        if (inc.IsError) return inc;
        var arr = ev.ToArray(src, ctx);
        var keep = ev.ToArray(inc, ctx);
        bool byRow;
        if (keep.Cols == 1 && keep.Rows == arr.Rows) byRow = true;
        else if (keep.Rows == 1 && keep.Cols == arr.Cols) byRow = false;
        else return Val.Err(ErrorKind.Value);
        var picked = new List<int>();
        for (int i = 0; i < keep.Items.Length; i++)
        {
            var k = keep.Items[i];
            switch (k.Kind)
            {
                case CellKind.Error: return Val.Of(k);
                case CellKind.Text: return Val.Err(ErrorKind.Value);
                case CellKind.Number: case CellKind.Bool: if (k.Number != 0) picked.Add(i); break;
            }
        }
        if (picked.Count == 0) return Present(args, 2) ? args[2].Eval(ev, ctx) : Val.Err(ErrorKind.Calc);
        ArrayVal res;
        if (byRow)
        {
            res = ArrayVal.Of(picked.Count, arr.Cols);
            for (int r = 0; r < picked.Count; r++)
                for (int c = 0; c < arr.Cols; c++) res.Items[r * arr.Cols + c] = Out(arr[picked[r], c]);
        }
        else
        {
            res = ArrayVal.Of(arr.Rows, picked.Count);
            for (int r = 0; r < arr.Rows; r++)
                for (int c = 0; c < picked.Count; c++) res.Items[r * picked.Count + c] = Out(arr[r, picked[c]]);
        }
        return Val.Arr(res);
    }

    /// <summary>Rows (or columns) of an array compared the way UNIQUE compares them: same type, texts ignoring case.</summary>
    sealed class LineComparer(ArrayVal a, bool byCol) : IEqualityComparer<int>
    {
        int Len => byCol ? a.Rows : a.Cols;
        CellValue Item(int line, int k) => byCol ? a[k, line] : a[line, k];

        public bool Equals(int x, int y)
        {
            for (int k = 0; k < Len; k++)
            {
                var p = Item(x, k); var q = Item(y, k);
                if (p.Kind != q.Kind) return false;
                if (!Coerce.LookupEquals(p, q)) return false;
            }
            return true;
        }

        public int GetHashCode(int x)
        {
            var h = new HashCode();
            for (int k = 0; k < Len; k++)
            {
                var p = Item(x, k);
                h.Add(p.Kind);
                if (p.Kind == CellKind.Text) h.Add(p.Text!, StringComparer.OrdinalIgnoreCase);
                else h.Add(p.Number);
            }
            return h.ToHashCode();
        }
    }

    static Val Unique(Evaluator ev, Node[] args, in Ctx ctx)
    {
        var src = args[0].Eval(ev, ctx);
        if (src.IsError) return src;
        if (!ev.OptBool(args, 1, false, ctx, out bool byCol, out var err)) return Val.Of(err);
        if (!ev.OptBool(args, 2, false, ctx, out bool once, out err)) return Val.Of(err);
        var arr = ev.ToArray(src, ctx);
        int lines = byCol ? arr.Cols : arr.Rows;
        var counts = new Dictionary<int, int>(new LineComparer(arr, byCol));
        var order = new List<int>();
        for (int i = 0; i < lines; i++)
        {
            if (counts.TryGetValue(i, out int n)) { counts[i] = n + 1; continue; }
            counts[i] = 1;
            order.Add(i);
        }
        var keep = once ? order.Where(i => counts[i] == 1).ToList() : order;
        if (keep.Count == 0) return Val.Err(ErrorKind.Calc);
        return Val.Arr(Pick(arr, keep, byCol));
    }

    static ArrayVal Pick(ArrayVal arr, List<int> lines, bool byCol)
    {
        if (!byCol)
        {
            var res = ArrayVal.Of(lines.Count, arr.Cols);
            for (int r = 0; r < lines.Count; r++)
                for (int c = 0; c < arr.Cols; c++) res.Items[r * arr.Cols + c] = Out(arr[lines[r], c]);
            return res;
        }
        var cres = ArrayVal.Of(arr.Rows, lines.Count);
        for (int r = 0; r < arr.Rows; r++)
            for (int c = 0; c < lines.Count; c++) cres.Items[r * lines.Count + c] = Out(arr[r, lines[c]]);
        return cres;
    }

    /// <summary>Sort order of SORT and SORTBY: numbers, texts (ignoring case), logicals, errors; empty cells last in either direction.</summary>
    static int SortCompare(in CellValue a, in CellValue b, bool descending)
    {
        bool ea = a.Kind == CellKind.Empty, eb = b.Kind == CellKind.Empty;
        if (ea || eb) return ea == eb ? 0 : ea ? 1 : -1;
        static int Rank(CellKind k) => k switch { CellKind.Number => 0, CellKind.Text => 1, CellKind.Bool => 2, _ => 3 };
        int c;
        int ra = Rank(a.Kind), rb = Rank(b.Kind);
        if (ra != rb) c = ra.CompareTo(rb);
        else c = a.Kind switch
        {
            CellKind.Text => Coerce.Text(a.Text!, b.Text!),
            CellKind.Error => ((int)a.Error).CompareTo((int)b.Error),
            _ => a.Number.CompareTo(b.Number),
        };
        return descending ? -c : c;
    }

    static Val Sort(Evaluator ev, Node[] args, in Ctx ctx)
    {
        var src = args[0].Eval(ev, ctx);
        if (src.IsError) return src;
        var arr = ev.ToArray(src, ctx);
        if (!ev.OptNumber(args, 1, 1, ctx, out double idx, out var err)) return Val.Of(err);
        if (!ev.OptNumber(args, 2, 1, ctx, out double order, out err)) return Val.Of(err);
        if (!ev.OptBool(args, 3, false, ctx, out bool byCol, out err)) return Val.Of(err);
        int k = (int)Math.Truncate(idx) - 1;
        if (k < 0 || k >= (byCol ? arr.Rows : arr.Cols) || order is not (1 or -1)) return Val.Err(ErrorKind.Value);
        int lines = byCol ? arr.Cols : arr.Rows;
        var keys = new CellValue[lines];
        for (int i = 0; i < lines; i++) keys[i] = byCol ? arr[k, i] : arr[i, k];
        var perm = StableOrder(lines, (x, y) => SortCompare(keys[x], keys[y], order < 0));
        return Val.Arr(Pick(arr, perm, byCol));
    }

    static Val SortBy(Evaluator ev, Node[] args, in Ctx ctx)
    {
        var src = args[0].Eval(ev, ctx);
        if (src.IsError) return src;
        var arr = ev.ToArray(src, ctx);
        var keys = new List<(CellValue[] Values, bool Desc)>();
        bool? byCol = null;
        for (int i = 1; i < args.Length; i += 2)
        {
            var by = args[i].Eval(ev, ctx);
            if (by.IsError) return by;
            var b = ev.ToArray(by, ctx);
            bool col;
            if (b.Cols == 1 && b.Rows == arr.Rows) col = false;
            else if (b.Rows == 1 && b.Cols == arr.Cols) col = true;
            else return Val.Err(ErrorKind.Value);
            if (byCol is not null && byCol != col) return Val.Err(ErrorKind.Value);
            byCol = col;
            if (!ev.OptNumber(args, i + 1, 1, ctx, out double order, out var err)) return Val.Of(err);
            if (order is not (1 or -1)) return Val.Err(ErrorKind.Value);
            keys.Add((b.Items, order < 0));
        }
        int lines = byCol == true ? arr.Cols : arr.Rows;
        var perm = StableOrder(lines, (x, y) =>
        {
            foreach (var (values, desc) in keys)
            {
                int c = SortCompare(values[x], values[y], desc);
                if (c != 0) return c;
            }
            return 0;
        });
        return Val.Arr(Pick(arr, perm, byCol == true));
    }

    /// <summary>A stable sort of 0..n-1 (ties keep their order, as Excel's sorts do).</summary>
    static List<int> StableOrder(int n, Comparison<int> cmp)
    {
        var idx = Enumerable.Range(0, n).ToArray();
        Array.Sort(idx, (x, y) => { int c = cmp(x, y); return c != 0 ? c : x.CompareTo(y); });
        return [.. idx];
    }

    static Val Sequence(Evaluator ev, Node[] args, in Ctx ctx)
    {
        if (!ev.ArgNumber(args[0], ctx, out double rd, out var err)) return Val.Of(err);
        if (!ev.OptNumber(args, 1, 1, ctx, out double cd, out err)) return Val.Of(err);
        if (!ev.OptNumber(args, 2, 1, ctx, out double start, out err)) return Val.Of(err);
        if (!ev.OptNumber(args, 3, 1, ctx, out double step, out err)) return Val.Of(err);
        int rows = (int)Math.Truncate(rd), cols = (int)Math.Truncate(cd);
        if (rows < 0 || cols < 0) return Val.Err(ErrorKind.Value);
        if (rows == 0 || cols == 0) return Val.Err(ErrorKind.Calc);
        if ((long)rows * cols > A1.MaxRows * 16L) return Val.Err(ErrorKind.Num);
        var res = ArrayVal.Of(rows, cols);
        for (int i = 0; i < res.Items.Length; i++) res.Items[i] = CellValue.Num(start + i * step);
        return Val.Arr(res);
    }
}
