using Engine.Common;
using Engine.CSharp.Parser;

namespace Engine.CSharp.Functions;

public static partial class Registry
{
    /// <summary>A one-dimensional lookup range: a column or row of a reference, or of an array.</summary>
    readonly struct Vec
    {
        readonly Evaluator _ev;
        readonly Area _area;
        readonly ArrayVal? _arr;
        public readonly int Count;
        public readonly bool Vertical;

        Vec(Evaluator ev, Area area, ArrayVal? arr, int count, bool vertical) { _ev = ev; _area = area; _arr = arr; Count = count; Vertical = vertical; }

        public static bool TryOf(Evaluator ev, in Val v, in Ctx ctx, out Vec vec)
        {
            vec = default;
            var (rows, cols) = Evaluator.Dims(v);
            if (rows != 1 && cols != 1) return false;
            bool vertical = cols == 1 && rows > 1 || rows == 1 && cols == 1;
            if (v.Tag == VTag.Ref) { ev.Touch(v.R); vec = new Vec(ev, v.R, null, rows * cols, vertical); }
            else vec = new Vec(ev, default, ev.ToArray(v, ctx), rows * cols, vertical);
            return true;
        }

        public CellValue this[int i] => _arr is not null ? _arr.Items[i]
            : Vertical ? _ev.Store.Get(_area.Sheet, _area.R1 + i, _area.C1) : _ev.Store.Get(_area.Sheet, _area.R1, _area.C1 + i);
    }

    /// <summary>Match modes of XLOOKUP and XMATCH: 0 exact, -1 exact or next smaller, 1 exact or next larger, 2 wildcard.</summary>
    static int FindIn(in Vec vec, in CellValue needle, int mode, int search)
    {
        bool wild = mode == 2 && needle.Kind == CellKind.Text && Coerce.HasWildcards(needle.Text!);
        int best = -1;
        bool reverse = search < 0;
        for (int k = 0; k < vec.Count; k++)
        {
            int i = reverse ? vec.Count - 1 - k : k;
            var item = vec[i];
            if (wild)
            {
                if (item.Kind == CellKind.Text && Coerce.WildcardMatch(needle.Text!, item.Text!)) return i;
                continue;
            }
            if (Coerce.LookupEquals(needle, item)) return i;
            if (mode is -1 or 1 && item.Kind == needle.Kind && item.Kind is not CellKind.Empty and not CellKind.Error)
            {
                int c = Coerce.Compare(item, needle);
                if (mode == -1 && c < 0 && (best < 0 || Coerce.Compare(item, vec[best]) > 0)) best = i;
                if (mode == 1 && c > 0 && (best < 0 || Coerce.Compare(item, vec[best]) < 0)) best = i;
            }
        }
        return best;
    }

    /// <summary>The approximate match of VLOOKUP and MATCH type 1: the last item not greater than the value, in data sorted ascending.</summary>
    static int Approximate(in Vec vec, in CellValue needle, bool descending)
    {
        int best = -1;
        for (int i = 0; i < vec.Count; i++)
        {
            var item = vec[i];
            if (item.Kind != needle.Kind || item.Kind is CellKind.Empty or CellKind.Error) continue;
            int c = Coerce.Compare(item, needle);
            if (!descending)
            {
                if (c <= 0) best = i;
                else break;
            }
            else
            {
                if (c >= 0) best = i;
                else break;
            }
        }
        return best;
    }

    static int ExactOrWild(in Vec vec, in CellValue needle)
    {
        bool wild = needle.Kind == CellKind.Text && Coerce.HasWildcards(needle.Text!);
        for (int i = 0; i < vec.Count; i++)
        {
            var item = vec[i];
            if (wild ? item.Kind == CellKind.Text && Coerce.WildcardMatch(needle.Text!, item.Text!) : Coerce.LookupEquals(needle, item)) return i;
        }
        return -1;
    }

    /// <summary>Row (vertical) or column i of a value: a reference keeps being a reference.</summary>
    static Val Slice(Evaluator ev, in Val v, int i, bool vertical, in Ctx ctx)
    {
        if (v.Tag == VTag.Ref)
        {
            var a = v.R;
            return vertical ? Val.Ref(a with { R1 = a.R1 + i, R2 = a.R1 + i }) : Val.Ref(a with { C1 = a.C1 + i, C2 = a.C1 + i });
        }
        var arr = ev.ToArray(v, ctx);
        if (vertical)
        {
            if (arr.Cols == 1) return Val.Of(arr[i, 0]);
            var row = ArrayVal.Of(1, arr.Cols);
            for (int c = 0; c < arr.Cols; c++) row.Items[c] = arr[i, c];
            return Val.Arr(row);
        }
        if (arr.Rows == 1) return Val.Of(arr[0, i]);
        var col = ArrayVal.Of(arr.Rows, 1);
        for (int r = 0; r < arr.Rows; r++) col.Items[r] = arr[r, i];
        return Val.Arr(col);
    }

    static Val XLookup(Evaluator ev, Node[] args, in Ctx ctx)
    {
        var needleVal = args[0].Eval(ev, ctx);
        if (Evaluator.IsMulti(needleVal)) return Val.Err(ErrorKind.Value);   // a lifted XLOOKUP is not in the spike
        var needle = ev.Scalar(needleVal, ctx);
        if (needle.Kind == CellKind.Error) return Val.Of(needle);
        var look = args[1].Eval(ev, ctx);
        if (look.IsError) return look;
        if (!Vec.TryOf(ev, look, ctx, out var vec)) return Val.Err(ErrorKind.Value);
        var ret = args[2].Eval(ev, ctx);
        if (ret.IsError) return ret;
        var (rr, rc) = Evaluator.Dims(ret);
        if (vec.Vertical ? rr != vec.Count : rc != vec.Count) return Val.Err(ErrorKind.Value);
        if (!ev.OptNumber(args, 4, 0, ctx, out double mode, out var err)) return Val.Of(err);
        if (!ev.OptNumber(args, 5, 1, ctx, out double search, out err)) return Val.Of(err);
        int i = FindIn(vec, needle, (int)mode, (int)search);
        if (i < 0) return Present(args, 3) ? args[3].Eval(ev, ctx) : Val.Err(ErrorKind.NA);
        return Slice(ev, ret, i, vec.Vertical, ctx);
    }

    static Val XMatch(Evaluator ev, Node[] args, in Ctx ctx)
    {
        var needle = ev.ArgScalar(args[0], ctx);
        if (needle.Kind == CellKind.Error) return Val.Of(needle);
        var look = args[1].Eval(ev, ctx);
        if (look.IsError) return look;
        if (!Vec.TryOf(ev, look, ctx, out var vec)) return Val.Err(ErrorKind.Value);
        if (!ev.OptNumber(args, 2, 0, ctx, out double mode, out var err)) return Val.Of(err);
        if (!ev.OptNumber(args, 3, 1, ctx, out double search, out err)) return Val.Of(err);
        int i = FindIn(vec, needle, (int)mode, (int)search);
        return i < 0 ? Val.Err(ErrorKind.NA) : Val.Num(i + 1);
    }

    static Val Match(Evaluator ev, Node[] args, in Ctx ctx)
    {
        var needle = ev.ArgScalar(args[0], ctx);
        if (needle.Kind == CellKind.Error) return Val.Of(needle);
        var look = args[1].Eval(ev, ctx);
        if (look.IsError) return look;
        if (!Vec.TryOf(ev, look, ctx, out var vec)) return Val.Err(ErrorKind.NA);
        if (!ev.OptNumber(args, 2, 1, ctx, out double type, out var err)) return Val.Of(err);
        int i = type == 0 ? ExactOrWild(vec, needle) : Approximate(vec, needle, type < 0);
        return i < 0 ? Val.Err(ErrorKind.NA) : Val.Num(i + 1);
    }

    static Val VLookup(Evaluator ev, Node[] args, in Ctx ctx)
    {
        var needle = ev.ArgScalar(args[0], ctx);
        if (needle.Kind == CellKind.Error) return Val.Of(needle);
        var table = args[1].Eval(ev, ctx);
        if (table.IsError) return table;
        if (table.Tag == VTag.Scalar) return Val.Err(ErrorKind.NA);
        if (!ev.ArgNumber(args[2], ctx, out double colD, out var err)) return Val.Of(err);
        int col = (int)Math.Truncate(colD);
        var (rows, cols) = Evaluator.Dims(table);
        if (col < 1) return Val.Err(ErrorKind.Value);
        if (col > cols) return Val.Err(ErrorKind.Ref);
        if (!ev.OptBool(args, 3, true, ctx, out bool approx, out err)) return Val.Of(err);
        Val first = table.Tag == VTag.Ref ? Val.Ref(table.R with { C2 = table.R.C1 }) : Slice(ev, table, 0, false, ctx);
        if (!Vec.TryOf(ev, first, ctx, out var vec)) return Val.Err(ErrorKind.NA);
        int i = approx ? Approximate(vec, needle, false) : ExactOrWild(vec, needle);
        if (i < 0) return Val.Err(ErrorKind.NA);
        if (table.Tag == VTag.Ref) return Val.Ref(new Area(table.R.Sheet, table.R.R1 + i, table.R.C1 + col - 1, table.R.R1 + i, table.R.C1 + col - 1, table.R.Dynamic));
        return Val.Of(table.A![i, col - 1]);
    }

    static Val Index(Evaluator ev, Node[] args, in Ctx ctx)
    {
        var src = args[0].Eval(ev, ctx);
        if (src.IsError) return src;
        if (!ev.OptNumber(args, 1, 0, ctx, out double rd, out var err)) return Val.Of(err);
        bool hasCol = Present(args, 2);
        if (!ev.OptNumber(args, 2, 0, ctx, out double cd, out err)) return Val.Of(err);
        int r = (int)Math.Truncate(rd), c = (int)Math.Truncate(cd);
        var (rows, cols) = Evaluator.Dims(src);
        if (!hasCol && rows == 1 && cols > 1) { c = r; r = 1; }   // one index into a single row counts along the row
        if (!hasCol && cols == 1) c = 1;
        if (r < 0 || c < 0 || r > rows || c > cols) return Val.Err(ErrorKind.Ref);
        if (src.Tag == VTag.Ref)
        {
            var a = src.R;
            int r1 = r == 0 ? a.R1 : a.R1 + r - 1, r2 = r == 0 ? a.R2 : r1;
            int c1 = c == 0 ? a.C1 : a.C1 + c - 1, c2 = c == 0 ? a.C2 : c1;
            return Val.Ref(new Area(a.Sheet, r1, c1, r2, c2, a.Dynamic));
        }
        var arr = ev.ToArray(src, ctx);
        if (r > 0 && c > 0) return Val.Of(arr[r - 1, c - 1]);
        if (r > 0) return Slice(ev, src, r - 1, true, ctx);
        if (c > 0) return Slice(ev, src, c - 1, false, ctx);
        return src;
    }

    static Val Offset(Evaluator ev, Node[] args, in Ctx ctx)
    {
        var src = args[0].Eval(ev, ctx);
        if (src.IsError) return src;
        if (src.Tag != VTag.Ref) return Val.Err(ErrorKind.Value);
        if (!ev.ArgNumber(args[1], ctx, out double dr, out var err)) return Val.Of(err);
        if (!ev.ArgNumber(args[2], ctx, out double dc, out err)) return Val.Of(err);
        var a = src.R;
        if (!ev.OptNumber(args, 3, a.Rows, ctx, out double h, out err)) return Val.Of(err);
        if (!ev.OptNumber(args, 4, a.Cols, ctx, out double w, out err)) return Val.Of(err);
        int r1 = a.R1 + (int)Math.Truncate(dr), c1 = a.C1 + (int)Math.Truncate(dc);
        int hh = (int)Math.Truncate(h), ww = (int)Math.Truncate(w);
        if (hh == 0 || ww == 0) return Val.Err(ErrorKind.Ref);
        int r2 = hh > 0 ? r1 + hh - 1 : r1, c2 = ww > 0 ? c1 + ww - 1 : c1;
        if (hh < 0) r1 = r1 + hh + 1;
        if (ww < 0) c1 = c1 + ww + 1;
        if (r1 < 0 || c1 < 0 || r2 >= A1.MaxRows || c2 >= A1.MaxCols) return Val.Err(ErrorKind.Ref);
        return Val.Ref(new Area(a.Sheet, r1, c1, r2, c2, true));
    }

    static Val Indirect(Evaluator ev, Node[] args, in Ctx ctx)
    {
        if (!ev.ArgText(args[0], ctx, out var text, out var err)) return Val.Of(err);
        if (!ev.OptBool(args, 1, true, ctx, out bool a1, out err)) return Val.Of(err);
        List<Tok> toks;
        try { toks = Lexer.Tokenize(text.Trim(), ctx.Row, ctx.Col, !a1); }
        catch (FormatException) { return Val.Err(ErrorKind.Ref); }
        var def = FormulaParser.Parse(toks, ev.Host, ctx.Sheet);
        if (def.Unsupported is not null || def.Root is not (RefNode or RangeNode or ConstNode)) return Val.Err(ErrorKind.Ref);
        var v = def.Root.Eval(ev, ctx);
        if (v.Tag != VTag.Ref) return Val.Err(ErrorKind.Ref);
        return Val.Ref(v.R with { Dynamic = true });
    }

    static Val RowCol(Evaluator ev, Node[] args, in Ctx ctx, bool row)
    {
        if (args.Length == 0 || args[0] is MissingNode) return Val.Num((row ? ctx.Row : ctx.Col) + 1);
        var v = args[0].Eval(ev, ctx);
        if (v.IsError) return v;
        if (v.Tag != VTag.Ref) return Val.Err(ErrorKind.Value);
        return Val.Num((row ? v.R.R1 : v.R.C1) + 1);
    }
}
