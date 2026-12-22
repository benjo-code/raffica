using Engine.Common;
using Engine.CSharp.Parser;
using Engine.CSharp.Store;

namespace Engine.CSharp.Functions;

/// <summary>What the evaluator needs from the engine: on-demand calculation of cells reached at run time, spill ranges, sheets and names.</summary>
public interface IEvalHost : IParseHost
{
    /// <summary>Calculates the formula cells of a run-time area that are still dirty (OFFSET, INDIRECT, a spill range).</summary>
    void EnsureComputed(in Area area);
    /// <summary>The spill range of the formula at a cell: false when the cell holds no formula; an error when its spill is blocked or it does not spill.</summary>
    bool TrySpill(int sheet, int row, int col, out Area area, out ErrorKind error);
    DateTime Now { get; }
}

/// <summary>Evaluates parsed formulas over the column store: references, operators with array lifting, the helpers the functions use.</summary>
public sealed class Evaluator(ColumnStore store, IEvalHost host)
{
    public readonly ColumnStore Store = store;
    public readonly IEvalHost Host = host;

    // ---- reading -----------------------------------------------------------------------------------------------------

    public CellValue Cell(int sheet, int row, int col) => Store.Get(sheet, row, col);

    public void Touch(in Area a)
    {
        if (a.Dynamic) Host.EnsureComputed(a);
    }

    /// <summary>A value where a scalar is wanted: a single cell's value, implicit intersection for a larger reference, the first element of an array.</summary>
    public CellValue Scalar(in Val v, in Ctx ctx)
    {
        switch (v.Tag)
        {
            case VTag.Scalar: return v.S;
            case VTag.Ref:
                if (v.R.IsSingle) { Touch(v.R); return Store.Get(v.R.Sheet, v.R.R1, v.R.C1); }
                return Intersect(v, ctx);
            case VTag.Array: return v.A!.Items.Length > 0 ? v.A.Items[0] : CellValue.Err(ErrorKind.Value);
            default: return default;
        }
    }

    public CellValue Intersect(in Val v, in Ctx ctx)
    {
        if (v.Tag == VTag.Array) return v.A!.Items.Length > 0 ? v.A.Items[0] : CellValue.Err(ErrorKind.Value);
        if (v.Tag != VTag.Ref) return v.S;
        var a = v.R;
        Touch(a);
        if (a.IsSingle) return Store.Get(a.Sheet, a.R1, a.C1);
        if (a.Sheet != ctx.Sheet) return CellValue.Err(ErrorKind.Value);
        int r = a.Rows == 1 ? a.R1 : ctx.Row, c = a.Cols == 1 ? a.C1 : ctx.Col;
        if (r < a.R1 || r > a.R2 || c < a.C1 || c > a.C2) return CellValue.Err(ErrorKind.Value);
        return Store.Get(a.Sheet, r, c);
    }

    public ArrayVal ReadArea(in Area a)
    {
        Touch(a);
        var arr = ArrayVal.Of(a.Rows, a.Cols);
        Store.ReadRange(a.Sheet, a.R1, a.C1, a.Rows, a.Cols, arr.Items);
        return arr;
    }

    /// <summary>Any value as an array: a reference read, a scalar as 1 by 1.</summary>
    public ArrayVal ToArray(in Val v, in Ctx ctx)
    {
        switch (v.Tag)
        {
            case VTag.Array: return v.A!;
            case VTag.Ref: return ReadArea(v.R);
            default: return new ArrayVal(1, 1, [v.S]);
        }
    }

    public static (int Rows, int Cols) Dims(in Val v) => v.Tag switch
    {
        VTag.Array => (v.A!.Rows, v.A.Cols),
        VTag.Ref => (v.R.Rows, v.R.Cols),
        _ => (1, 1),
    };

    public static bool IsMulti(in Val v) => v.Tag == VTag.Array ? v.A!.Items.Length != 1 : v.Tag == VTag.Ref && !v.R.IsSingle;

    // ---- operators ---------------------------------------------------------------------------------------------------

    public Val Unary(bool negate, in Val x, in Ctx ctx)
    {
        if (IsMulti(x)) return Map(ToArray(x, ctx), v => UnaryScalar(negate, v));
        return Val.Of(UnaryScalar(negate, Scalar(x, ctx)));
    }

    static CellValue UnaryScalar(bool negate, in CellValue v)
    {
        if (!negate) return v;
        return Coerce.ToNumber(v, out double d, out var err) ? CellValue.Num(-d) : CellValue.Err(err);
    }

    public Val Percent(in Val x, in Ctx ctx)
    {
        if (IsMulti(x)) return Map(ToArray(x, ctx), v => Coerce.ToNumber(v, out double d, out var e) ? CellValue.Num(d / 100) : CellValue.Err(e));
        var s = Scalar(x, ctx);
        return Coerce.ToNumber(s, out double n, out var err) ? Val.Num(n / 100) : Val.Err(err);
    }

    public Val Binary(BinOp op, in Val l, in Val r, in Ctx ctx)
    {
        if (!IsMulti(l) && !IsMulti(r)) return Val.Of(BinScalar(op, Scalar(l, ctx), Scalar(r, ctx)));
        var a = ToArray(l, ctx);
        var b = ToArray(r, ctx);
        int rows = Math.Max(a.Rows, b.Rows), cols = Math.Max(a.Cols, b.Cols);
        var res = ArrayVal.Of(rows, cols);
        for (int i = 0; i < rows; i++)
            for (int j = 0; j < cols; j++)
            {
                if (!At(a, i, j, out var x) || !At(b, i, j, out var y)) { res.Items[i * cols + j] = CellValue.Err(ErrorKind.NA); continue; }
                res.Items[i * cols + j] = BinScalar(op, x, y);
            }
        return Val.Arr(res);
    }

    /// <summary>Element (i, j) of an array broadcast to a larger size: a single row or column repeats; outside it is #N/A.</summary>
    public static bool At(ArrayVal a, int i, int j, out CellValue v)
    {
        int ri = a.Rows == 1 ? 0 : i, cj = a.Cols == 1 ? 0 : j;
        if (ri >= a.Rows || cj >= a.Cols) { v = default; return false; }
        v = a.Items[ri * a.Cols + cj];
        return true;
    }

    public static CellValue BinScalar(BinOp op, in CellValue a, in CellValue b)
    {
        if (a.Kind == CellKind.Error) return a;
        if (b.Kind == CellKind.Error) return b;
        switch (op)
        {
            case BinOp.Concat:
                Coerce.ToText(a, out var sa, out _);
                Coerce.ToText(b, out var sb, out _);
                return CellValue.Str(string.Concat(sa, sb));
            case BinOp.Eq: return CellValue.Bool(Coerce.Compare(a, b) == 0);
            case BinOp.Ne: return CellValue.Bool(Coerce.Compare(a, b) != 0);
            case BinOp.Lt: return CellValue.Bool(Coerce.Compare(a, b) < 0);
            case BinOp.Le: return CellValue.Bool(Coerce.Compare(a, b) <= 0);
            case BinOp.Gt: return CellValue.Bool(Coerce.Compare(a, b) > 0);
            case BinOp.Ge: return CellValue.Bool(Coerce.Compare(a, b) >= 0);
        }
        if (!Coerce.ToNumber(a, out double x, out var e1)) return CellValue.Err(e1);
        if (!Coerce.ToNumber(b, out double y, out var e2)) return CellValue.Err(e2);
        double z;
        switch (op)
        {
            case BinOp.Add: z = x + y; break;
            case BinOp.Sub: z = x - y; break;
            case BinOp.Mul: z = x * y; break;
            case BinOp.Div:
                if (y == 0) return CellValue.Err(ErrorKind.Div0);
                z = x / y; break;
            case BinOp.Pow:
                if (x == 0 && y == 0) return CellValue.Err(ErrorKind.Num);
                if (x == 0 && y < 0) return CellValue.Err(ErrorKind.Div0);
                z = Math.Pow(x, y); break;
            default: return CellValue.Err(ErrorKind.Value);
        }
        return Number(z);
    }

    public static CellValue Number(double z) => double.IsNaN(z) || double.IsInfinity(z) ? CellValue.Err(ErrorKind.Num) : CellValue.Num(z);

    public static Val Map(ArrayVal a, Func<CellValue, CellValue> f)
    {
        var res = ArrayVal.Of(a.Rows, a.Cols);
        for (int i = 0; i < a.Items.Length; i++) res.Items[i] = f(a.Items[i]);
        return Val.Arr(res);
    }

    public Val RangeOp(in Val l, in Val r)
    {
        if (l.IsError) return l;
        if (r.IsError) return r;
        if (l.Tag != VTag.Ref || r.Tag != VTag.Ref || l.R.Sheet != r.R.Sheet) return Val.Err(ErrorKind.Value);
        return Val.Ref(new Area(l.R.Sheet, Math.Min(l.R.R1, r.R.R1), Math.Min(l.R.C1, r.R.C1), Math.Max(l.R.R2, r.R.R2), Math.Max(l.R.C2, r.R.C2), true));
    }

    public Val SpillOf(in Val x)
    {
        if (x.IsError) return x;
        if (x.Tag != VTag.Ref) return Val.Err(ErrorKind.Value);
        var a = x.R;
        if (!Host.TrySpill(a.Sheet, a.R1, a.C1, out var area, out var err)) return Val.Err(ErrorKind.Ref);
        return err != ErrorKind.None ? Val.Err(err) : Val.Ref(area);
    }

    // ---- argument helpers for the functions --------------------------------------------------------------------------

    public CellValue ArgScalar(Node n, in Ctx ctx) => Scalar(n.Eval(this, ctx), ctx);

    public bool ArgNumber(Node n, in Ctx ctx, out double d, out CellValue error)
    {
        var v = ArgScalar(n, ctx);
        if (Coerce.ToNumber(v, out d, out var err)) { error = default; return true; }
        error = CellValue.Err(err);
        return false;
    }

    public bool ArgText(Node n, in Ctx ctx, out string s, out CellValue error)
    {
        var v = ArgScalar(n, ctx);
        if (Coerce.ToText(v, out s, out var err)) { error = default; return true; }
        error = CellValue.Err(err);
        return false;
    }

    /// <summary>An optional argument: missing or empty gives the default.</summary>
    public bool OptNumber(Node[] args, int i, double dflt, in Ctx ctx, out double d, out CellValue error)
    {
        error = default;
        if (i >= args.Length || args[i] is MissingNode) { d = dflt; return true; }
        return ArgNumber(args[i], ctx, out d, out error);
    }

    public bool OptBool(Node[] args, int i, bool dflt, in Ctx ctx, out bool b, out CellValue error)
    {
        error = default;
        if (i >= args.Length || args[i] is MissingNode) { b = dflt; return true; }
        var v = ArgScalar(args[i], ctx);
        if (Coerce.ToBool(v, out b, out var err)) return true;
        error = CellValue.Err(err);
        return false;
    }

    /// <summary>Sum of the numbers in an area (texts, logicals and empty cells skipped), block by block; the first error wins.</summary>
    public double SumArea(in Area a, out ErrorKind err)
    {
        Touch(a);
        err = ErrorKind.None;
        double sum = 0;
        for (int c = a.C1; c <= a.C2; c++)
        {
            var column = Store.ColumnAt(a.Sheet, c);
            if (column is null) continue;
            int r = a.R1;
            int end = Math.Min(a.R2, Store.RowCount(a.Sheet) - 1);
            while (r <= end)
            {
                int bi = r >> ColumnStore.Shift, off = r & ColumnStore.Mask;
                int n = Math.Min(end - r + 1, ColumnStore.BlockSize - off);
                var b = column.BlockAt(bi);
                if (b is not null)
                {
                    var kinds = b.Kinds;
                    var nums = b.Numbers;
                    for (int k = off; k < off + n; k++)
                    {
                        int kind = kinds[k] & ColumnStore.KindMask;
                        if (kind == (int)CellKind.Number) sum += nums![k];
                        else if (kind == (int)CellKind.Error && err == ErrorKind.None) err = (ErrorKind)b.Ints![k];
                    }
                }
                r += n;
            }
        }
        return sum;
    }
}
