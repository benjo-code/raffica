using Engine.Common;
using Engine.CSharp.Parser;
using Engine.CSharp.Store;

namespace Engine.CSharp.Functions;

/// <summary>A criterion of COUNTIF(S) and SUMIF(S): an operator and an operand read from a value such as "&gt;=100", "trust" or 5.</summary>
public sealed class Criterion
{
    enum Op : byte { Eq, Ne, Lt, Le, Gt, Ge }
    enum Kind : byte { Number, Text, Bool }

    readonly Op _op;
    readonly Kind _kind;
    readonly double _num;
    readonly string _text = "";
    readonly bool _wild;

    Criterion(Op op, Kind kind, double num, string text)
    {
        _op = op; _kind = kind; _num = num; _text = text;
        _wild = kind == Kind.Text && op is Op.Eq or Op.Ne && Coerce.HasWildcards(text);
    }

    public static Criterion Parse(in CellValue c)
    {
        switch (c.Kind)
        {
            case CellKind.Number: return new Criterion(Op.Eq, Kind.Number, c.Number, "");
            case CellKind.Bool: return new Criterion(Op.Eq, Kind.Bool, c.Number, "");
            case CellKind.Empty: return new Criterion(Op.Eq, Kind.Text, 0, "");
        }
        var t = c.Text!;
        Op op = Op.Eq;
        int skip = 0;
        if (t.StartsWith("<=", StringComparison.Ordinal)) { op = Op.Le; skip = 2; }
        else if (t.StartsWith(">=", StringComparison.Ordinal)) { op = Op.Ge; skip = 2; }
        else if (t.StartsWith("<>", StringComparison.Ordinal)) { op = Op.Ne; skip = 2; }
        else if (t.StartsWith('<')) { op = Op.Lt; skip = 1; }
        else if (t.StartsWith('>')) { op = Op.Gt; skip = 1; }
        else if (t.StartsWith('=')) { op = Op.Eq; skip = 1; }
        var rest = t[skip..];
        if (Coerce.TryParseNumber(rest, out double d)) return new Criterion(op, Kind.Number, d, rest);
        if (rest.Equals("TRUE", StringComparison.OrdinalIgnoreCase) || rest.Equals("FALSE", StringComparison.OrdinalIgnoreCase))
            return new Criterion(op, Kind.Bool, rest[0] is 'T' or 't' ? 1 : 0, rest);
        return new Criterion(op, Kind.Text, 0, rest);
    }

    /// <summary>True when a number cell can be judged by <see cref="MatchesNumber"/> alone.</summary>
    public bool IsNumeric => _kind == Kind.Number;

    /// <summary><see cref="Matches"/> for a number cell of a numeric criterion, without building a value.</summary>
    public bool MatchesNumber(double x) => _op switch
    {
        Op.Eq => x == _num,
        Op.Ne => x != _num,
        Op.Lt => x < _num,
        Op.Le => x <= _num,
        Op.Gt => x > _num,
        _ => x >= _num,
    };

    public bool Matches(in CellValue cell)
    {
        if (_op == Op.Eq) return Equal(cell);
        if (_op == Op.Ne) return !Equal(cell);
        int cmp;
        switch (_kind)
        {
            case Kind.Number:
                if (cell.Kind != CellKind.Number) return false;
                cmp = cell.Number.CompareTo(_num);
                break;
            case Kind.Bool:
                if (cell.Kind != CellKind.Bool) return false;
                cmp = cell.Number.CompareTo(_num);
                break;
            default:
                if (cell.Kind != CellKind.Text) return false;
                cmp = Coerce.Text(cell.Text!, _text);
                break;
        }
        return _op switch { Op.Lt => cmp < 0, Op.Le => cmp <= 0, Op.Gt => cmp > 0, _ => cmp >= 0 };
    }

    bool Equal(in CellValue cell)
    {
        switch (_kind)
        {
            case Kind.Number:
                if (cell.Kind == CellKind.Number) return cell.Number == _num;
                return cell.Kind == CellKind.Text && Coerce.TryParseNumber(cell.Text!, out double d) && d == _num;
            case Kind.Bool:
                return cell.Kind == CellKind.Bool && cell.Number == _num;
            default:
                if (_text.Length == 0) return cell.Kind == CellKind.Empty || cell.Kind == CellKind.Text && cell.Text!.Length == 0;
                if (cell.Kind != CellKind.Text) return false;
                return _wild ? Coerce.WildcardMatch(_text, cell.Text!) : Coerce.TextEquals(cell.Text!, _text);
        }
    }
}

public static partial class Registry
{
    /// <summary>A range argument of the conditional aggregates: a reference or an array, read element by element.</summary>
    readonly struct Cells
    {
        readonly Evaluator _ev;
        readonly Area _area;
        readonly ArrayVal? _arr;
        public readonly int Rows, Cols;

        public Cells(Evaluator ev, in Val v, in Ctx ctx)
        {
            _ev = ev;
            if (v.Tag == VTag.Ref) { _area = v.R; ev.Touch(v.R); Rows = v.R.Rows; Cols = v.R.Cols; _arr = null; }
            else { _arr = ev.ToArray(v, ctx); Rows = _arr.Rows; Cols = _arr.Cols; _area = default; }
        }

        public bool IsColumnRef => _arr is null && Cols == 1;
        public Area Area => _area;

        public CellValue this[int i] => _arr is not null ? _arr.Items[i] : _ev.Store.Get(_area.Sheet, _area.R1 + i / Cols, _area.C1 + i % Cols);
    }

    static Val CountIfs(Evaluator ev, Node[] args, in Ctx ctx) => Conditional(ev, args, ctx, -1, 0);

    static Val SumIfs(Evaluator ev, Node[] args, in Ctx ctx) => Conditional(ev, args, ctx, 0, 1);

    static Val SumIf(Evaluator ev, Node[] args, in Ctx ctx)
    {
        // SUMIF(range, criterion, [sum_range]): the sum range takes the size of the range from its top left cell
        var range = args[0].Eval(ev, ctx);
        if (range.IsError) return range;
        var crit = ev.ArgScalar(args[1], ctx);
        if (crit.Kind == CellKind.Error) return Val.Of(crit);
        var cells = new Cells(ev, range, ctx);
        Cells sums = cells;
        if (Present(args, 2))
        {
            var s = args[2].Eval(ev, ctx);
            if (s.IsError) return s;
            if (s.Tag == VTag.Ref) s = Val.Ref(new Area(s.R.Sheet, s.R.R1, s.R.C1, s.R.R1 + cells.Rows - 1, s.R.C1 + cells.Cols - 1, s.R.Dynamic));
            sums = new Cells(ev, s, ctx);
            if (sums.Rows != cells.Rows || sums.Cols != cells.Cols) return Val.Err(ErrorKind.Value);
        }
        var c = Criterion.Parse(crit);
        double sum = 0;
        int n = cells.Rows * cells.Cols;
        for (int i = 0; i < n; i++)
        {
            if (!c.Matches(cells[i])) continue;
            var x = sums[i];
            if (x.Kind == CellKind.Number) sum += x.Number;
            else if (x.Kind == CellKind.Error) return Val.Of(x);
        }
        return Val.Num(sum);
    }

    /// <summary>COUNTIFS (sumIndex -1, pairs from 0) and SUMIFS (sumIndex 0, pairs from 1): every pair's range must have the same size.</summary>
    static Val Conditional(Evaluator ev, Node[] args, in Ctx ctx, int sumIndex, int first)
    {
        if ((args.Length - first) % 2 != 0) return Val.Err(ErrorKind.Value);
        int pairs = (args.Length - first) / 2;
        var ranges = new Cells[pairs];
        var crits = new Criterion[pairs];
        int rows = -1, cols = -1;
        for (int p = 0; p < pairs; p++)
        {
            var r = args[first + 2 * p].Eval(ev, ctx);
            if (r.IsError) return r;
            ranges[p] = new Cells(ev, r, ctx);
            if (rows < 0) { rows = ranges[p].Rows; cols = ranges[p].Cols; }
            else if (ranges[p].Rows != rows || ranges[p].Cols != cols) return Val.Err(ErrorKind.Value);
            var c = ev.ArgScalar(args[first + 2 * p + 1], ctx);
            if (c.Kind == CellKind.Error) return Val.Of(c);
            crits[p] = Criterion.Parse(c);
        }
        Cells sums = default;
        if (sumIndex >= 0)
        {
            var s = args[sumIndex].Eval(ev, ctx);
            if (s.IsError) return s;
            sums = new Cells(ev, s, ctx);
            if (sums.Rows != rows || sums.Cols != cols) return Val.Err(ErrorKind.Value);
        }
        int n = rows * cols;
        if (cols == 1 && ranges.All(r => r.IsColumnRef) && (sumIndex < 0 || sums.IsColumnRef))
            return ColumnConditional(ev, ranges, crits, sumIndex >= 0 ? sums : null, n);
        double count = 0, sum = 0;
        for (int i = 0; i < n; i++)
        {
            bool all = true;
            for (int p = 0; p < pairs && all; p++) all = crits[p].Matches(ranges[p][i]);
            if (!all) continue;
            if (sumIndex < 0) { count++; continue; }
            var x = sums[i];
            if (x.Kind == CellKind.Number) sum += x.Number;
            else if (x.Kind == CellKind.Error) return Val.Of(x);
        }
        return Val.Num(sumIndex < 0 ? count : sum);
    }

    /// <summary>
    /// COUNTIFS and SUMIFS over single-column references, block by block on the store's arrays: one mask of the rows
    /// every criterion accepts, a text criterion judged once per distinct string (by its pool id), not once per cell.
    /// Same answers as the cell-by-cell loop (the same <see cref="Criterion.Matches"/> decides every value).
    /// </summary>
    static Val ColumnConditional(Evaluator ev, Cells[] ranges, Criterion[] crits, Cells? sums, int n)
    {
        var store = ev.Store;
        var mask = System.Buffers.ArrayPool<bool>.Shared.Rent(n);
        var verdicts = System.Buffers.ArrayPool<byte>.Shared.Rent(Math.Max(1, store.Strings.Count));
        try
        {
            for (int p = 0; p < ranges.Length; p++)
            {
                Array.Clear(verdicts, 0, store.Strings.Count);
                Apply(store, ranges[p].Area, crits[p], mask, n, p == 0, verdicts);
            }
            double count = 0, sum = 0;
            if (sums is not { } sumCells)
            {
                for (int i = 0; i < n; i++) if (mask[i]) count++;
                return Val.Num(count);
            }
            var a = sumCells.Area;
            var column = store.ColumnAt(a.Sheet, a.C1);
            if (column is null) return Val.Num(0);
            int end = Math.Min(a.R2, store.RowCount(a.Sheet) - 1);
            for (int r = a.R1; r <= end;)
            {
                int off = r & ColumnStore.Mask, len = Math.Min(end - r + 1, ColumnStore.BlockSize - off);
                var b = column.BlockAt(r >> ColumnStore.Shift);
                if (b is not null)
                {
                    int baseI = r - a.R1 - off;
                    for (int k = off; k < off + len; k++)
                    {
                        if (!mask[baseI + k]) continue;
                        int kind = b.Kinds[k] & ColumnStore.KindMask;
                        if (kind == (int)CellKind.Number) sum += b.Numbers![k];
                        else if (kind == (int)CellKind.Error) return Val.Err((ErrorKind)b.Ints![k]);
                    }
                }
                r += len;
            }
            return Val.Num(sum);
        }
        finally
        {
            System.Buffers.ArrayPool<bool>.Shared.Return(mask);
            System.Buffers.ArrayPool<byte>.Shared.Return(verdicts);
        }
    }

    /// <summary>Writes (first criterion) or narrows the mask with one criterion over one column. Verdicts per string id: 0 unknown, 1 match, 2 no match.</summary>
    static void Apply(ColumnStore store, in Area a, Criterion c, bool[] mask, int n, bool first, byte[] verdicts)
    {
        bool emptyMatches = c.Matches(default), numeric = c.IsNumeric;
        var column = store.ColumnAt(a.Sheet, a.C1);
        int r = a.R1, end = a.R2;
        while (r <= end)
        {
            int off = r & ColumnStore.Mask, len = Math.Min(end - r + 1, ColumnStore.BlockSize - off);
            int i0 = r - a.R1;
            var b = column?.BlockAt(r >> ColumnStore.Shift);
            if (b is null)
            {
                for (int k = 0; k < len; k++) mask[i0 + k] = (first || mask[i0 + k]) && emptyMatches;
            }
            else
            {
                var kinds = b.Kinds;
                for (int k = 0; k < len; k++)
                {
                    int i = i0 + k;
                    if (!first && !mask[i]) continue;
                    int at = off + k;
                    bool m;
                    switch ((CellKind)(kinds[at] & ColumnStore.KindMask))
                    {
                        case CellKind.Empty: m = emptyMatches; break;
                        case CellKind.Text:
                            int id = b.Ints![at];
                            byte v = verdicts[id];
                            if (v == 0) verdicts[id] = v = c.Matches(CellValue.Str(store.Strings[id])) ? (byte)1 : (byte)2;
                            m = v == 1;
                            break;
                        case CellKind.Number: m = numeric ? c.MatchesNumber(b.Numbers![at]) : c.Matches(CellValue.Num(b.Numbers![at])); break;
                        case CellKind.Bool: m = c.Matches(CellValue.Bool(b.Numbers![at] != 0)); break;
                        default: m = c.Matches(CellValue.Err((ErrorKind)b.Ints![at])); break;
                    }
                    mask[i] = m;
                }
            }
            r += len;
        }
    }
}
