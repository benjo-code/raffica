using Engine.Common;
using Engine.CSharp.Parser;

namespace Engine.CSharp.Functions;

/// <summary>A function gets its argument nodes unevaluated, so IF, IFERROR and LET evaluate only what they need and the reference functions see references.</summary>
public delegate Val Fn(Evaluator ev, Node[] args, in Ctx ctx);

public sealed record FunctionDef(string Name, int Min, int Max, Fn Impl, bool Volatile = false);

/// <summary>The functions of the C# candidate, by Excel's name without prefixes.</summary>
public static partial class Registry
{
    static readonly Dictionary<string, FunctionDef> s_all = Build();

    public static FunctionDef? Find(string name) => s_all.GetValueOrDefault(name);

    public static IEnumerable<string> Names => s_all.Keys.Order(StringComparer.Ordinal);

    static Dictionary<string, FunctionDef> Build()
    {
        var d = new Dictionary<string, FunctionDef>(StringComparer.Ordinal);
        void Add(string name, int min, int max, Fn f, bool vol = false) => d[name] = new FunctionDef(name, min, max, f, vol);
        const int Many = 255;

        // logical
        Add("IF", 1, 3, If);
        Add("IFERROR", 2, 2, IfError);
        Add("IFNA", 2, 2, IfNa);
        Add("AND", 1, Many, (ev, a, in c) => AndOr(ev, a, c, true));
        Add("OR", 1, Many, (ev, a, in c) => AndOr(ev, a, c, false));
        Add("NOT", 1, 1, Not);
        // text
        Add("LEFT", 1, 2, Left);
        Add("RIGHT", 1, 2, Right);
        Add("MID", 3, 3, Mid);
        Add("FIND", 2, 3, Find);
        Add("TRIM", 1, 1, Trim);
        Add("SUBSTITUTE", 3, 4, Substitute);
        Add("LEN", 1, 1, Len);
        Add("UPPER", 1, 1, (ev, a, in c) => Lift(ev, a, c, v => Txt(v[0], s => CellValue.Str(s.ToUpperInvariant()))));
        Add("LOWER", 1, 1, (ev, a, in c) => Lift(ev, a, c, v => Txt(v[0], s => CellValue.Str(s.ToLowerInvariant()))));
        Add("CONCAT", 1, Many, Concat);
        Add("CONCATENATE", 1, Many, Concat);
        // math and statistics
        Add("SUM", 1, Many, Sum);
        Add("MOD", 2, 2, Mod);
        Add("ABS", 1, 1, (ev, a, in c) => Lift(ev, a, c, v => Num(v[0], x => CellValue.Num(Math.Abs(x)))));
        Add("INT", 1, 1, (ev, a, in c) => Lift(ev, a, c, v => Num(v[0], x => CellValue.Num(Math.Floor(x)))));
        Add("ROUND", 2, 2, Round);
        Add("MIN", 1, Many, (ev, a, in c) => Aggregate(ev, a, c, Agg.Min));
        Add("MAX", 1, Many, (ev, a, in c) => Aggregate(ev, a, c, Agg.Max));
        Add("COUNT", 1, Many, (ev, a, in c) => Aggregate(ev, a, c, Agg.Count));
        Add("COUNTA", 1, Many, (ev, a, in c) => Aggregate(ev, a, c, Agg.CountA));
        Add("AVERAGE", 1, Many, (ev, a, in c) => Aggregate(ev, a, c, Agg.Average));
        // conditional aggregates
        Add("COUNTIFS", 2, Many, CountIfs);
        Add("SUMIFS", 3, Many, SumIfs);
        Add("COUNTIF", 2, 2, CountIfs);
        Add("SUMIF", 2, 3, SumIf);
        // lookup and reference
        Add("XLOOKUP", 3, 6, XLookup);
        Add("VLOOKUP", 3, 4, VLookup);
        Add("INDEX", 2, 3, Index);
        Add("MATCH", 2, 3, Match);
        Add("XMATCH", 2, 4, XMatch);
        Add("OFFSET", 3, 5, Offset, true);
        Add("INDIRECT", 1, 2, Indirect, true);
        Add("ROW", 0, 1, (ev, a, in c) => RowCol(ev, a, c, true));
        Add("COLUMN", 0, 1, (ev, a, in c) => RowCol(ev, a, c, false));
        Add("ROWS", 1, 1, (ev, a, in c) => { var v = a[0].Eval(ev, c); return v.IsError ? v : Val.Num(Evaluator.Dims(v).Rows); });
        Add("COLUMNS", 1, 1, (ev, a, in c) => { var v = a[0].Eval(ev, c); return v.IsError ? v : Val.Num(Evaluator.Dims(v).Cols); });
        // information
        Add("ISBLANK", 1, 1, (ev, a, in c) => Lift(ev, a, c, v => CellValue.Bool(v[0].Kind == CellKind.Empty)));
        Add("ISNUMBER", 1, 1, (ev, a, in c) => Lift(ev, a, c, v => CellValue.Bool(v[0].Kind == CellKind.Number)));
        Add("ISTEXT", 1, 1, (ev, a, in c) => Lift(ev, a, c, v => CellValue.Bool(v[0].Kind == CellKind.Text)));
        Add("ISERROR", 1, 1, (ev, a, in c) => Lift(ev, a, c, v => CellValue.Bool(v[0].Kind == CellKind.Error)));
        // date and time
        Add("NOW", 0, 0, (ev, a, in c) => Val.Num(Coerce.Serial(ev.Host.Now)), true);
        Add("TODAY", 0, 0, (ev, a, in c) => Val.Num(Math.Floor(Coerce.Serial(ev.Host.Now))), true);
        Add("YEAR", 1, 1, (ev, a, in c) => Lift(ev, a, c, v => DatePart(v[0], 0)));
        Add("MONTH", 1, 1, (ev, a, in c) => Lift(ev, a, c, v => DatePart(v[0], 1)));
        Add("DAY", 1, 1, (ev, a, in c) => Lift(ev, a, c, v => DatePart(v[0], 2)));
        Add("HOUR", 1, 1, (ev, a, in c) => Lift(ev, a, c, v => TimePart(v[0], 0)));
        Add("MINUTE", 1, 1, (ev, a, in c) => Lift(ev, a, c, v => TimePart(v[0], 1)));
        Add("SECOND", 1, 1, (ev, a, in c) => Lift(ev, a, c, v => TimePart(v[0], 2)));
        Add("DATE", 3, 3, Date);
        // dynamic arrays
        Add("FILTER", 2, 3, Filter);
        Add("UNIQUE", 1, 3, Unique);
        Add("SORT", 1, 4, Sort);
        Add("SORTBY", 2, Many, SortBy);
        Add("SEQUENCE", 1, 4, Sequence);
        return d;
    }

    // ---- shared helpers ------------------------------------------------------------------------------------------

    /// <summary>A scalar function over its evaluated arguments, lifted over arrays and ranges element by element (missing arguments read as empty).</summary>
    public static Val Lift(Evaluator ev, Node[] args, in Ctx ctx, Func<CellValue[], CellValue> f)
    {
        var vals = new Val[args.Length];
        bool multi = false;
        for (int i = 0; i < args.Length; i++)
        {
            vals[i] = args[i].Eval(ev, ctx);
            multi |= Evaluator.IsMulti(vals[i]);
        }
        var scalars = new CellValue[args.Length];
        if (!multi)
        {
            for (int i = 0; i < args.Length; i++) scalars[i] = ev.Scalar(vals[i], ctx);
            return Val.Of(f(scalars));
        }
        var arrays = new ArrayVal[args.Length];
        int rows = 1, cols = 1;
        for (int i = 0; i < args.Length; i++)
        {
            arrays[i] = ev.ToArray(vals[i], ctx);
            rows = Math.Max(rows, arrays[i].Rows);
            cols = Math.Max(cols, arrays[i].Cols);
        }
        var res = ArrayVal.Of(rows, cols);
        for (int r = 0; r < rows; r++)
            for (int c = 0; c < cols; c++)
            {
                bool ok = true;
                for (int i = 0; i < args.Length && ok; i++) ok = Evaluator.At(arrays[i], r, c, out scalars[i]);
                res.Items[r * cols + c] = ok ? f(scalars) : CellValue.Err(ErrorKind.NA);
            }
        return Val.Arr(res);
    }

    static CellValue Txt(in CellValue v, Func<string, CellValue> f) => Coerce.ToText(v, out var s, out var e) ? f(s) : CellValue.Err(e);

    static CellValue Num(in CellValue v, Func<double, CellValue> f) => Coerce.ToNumber(v, out var d, out var e) ? f(d) : CellValue.Err(e);

    static bool Present(Node[] args, int i) => i < args.Length && args[i] is not MissingNode;
}
