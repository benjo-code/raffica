using System.Text;
using Engine.Common;
using Engine.CSharp.Parser;
using Engine.CSharp.Store;

namespace Engine.CSharp.Functions;

public static partial class Registry
{
    // ---- logical -------------------------------------------------------------------------------------------------

    static Val If(Evaluator ev, Node[] args, in Ctx ctx)
    {
        var cond = args[0].Eval(ev, ctx);
        if (Evaluator.IsMulti(cond))
        {
            var c = ev.ToArray(cond, ctx);
            var t = args.Length > 1 ? Branch(ev, args, 1, ctx) : Val.Bool(true);
            var f = args.Length > 2 ? Branch(ev, args, 2, ctx) : Val.Bool(false);
            var ta = ev.ToArray(t, ctx);
            var fa = ev.ToArray(f, ctx);
            int rows = Math.Max(c.Rows, Math.Max(ta.Rows, fa.Rows)), cols = Math.Max(c.Cols, Math.Max(ta.Cols, fa.Cols));
            var res = ArrayVal.Of(rows, cols);
            for (int i = 0; i < rows; i++)
                for (int j = 0; j < cols; j++)
                {
                    if (!Evaluator.At(c, i, j, out var cv)) { res.Items[i * cols + j] = CellValue.Err(ErrorKind.NA); continue; }
                    if (!Coerce.ToBool(cv, out bool b, out var err)) { res.Items[i * cols + j] = CellValue.Err(err); continue; }
                    res.Items[i * cols + j] = Evaluator.At(b ? ta : fa, i, j, out var v) ? v : CellValue.Err(ErrorKind.NA);
                }
            return Val.Arr(res);
        }
        var s = ev.Scalar(cond, ctx);
        if (!Coerce.ToBool(s, out bool yes, out var e)) return Val.Err(e);
        int k = yes ? 1 : 2;
        if (k >= args.Length) return yes ? Val.Bool(true) : Val.Bool(false);
        return Branch(ev, args, k, ctx);
    }

    /// <summary>An IF branch: present but empty reads as 0.</summary>
    static Val Branch(Evaluator ev, Node[] args, int i, in Ctx ctx) => args[i] is MissingNode ? Val.Num(0) : args[i].Eval(ev, ctx);

    static Val IfError(Evaluator ev, Node[] args, in Ctx ctx) => Catch(ev, args, ctx, null);

    static Val IfNa(Evaluator ev, Node[] args, in Ctx ctx) => Catch(ev, args, ctx, ErrorKind.NA);

    static Val Catch(Evaluator ev, Node[] args, in Ctx ctx, ErrorKind? only)
    {
        var v = args[0].Eval(ev, ctx);
        if (Evaluator.IsMulti(v))
        {
            var a = ev.ToArray(v, ctx);
            CellValue? alt = null;
            var res = ArrayVal.Of(a.Rows, a.Cols);
            for (int i = 0; i < a.Items.Length; i++)
            {
                var x = a.Items[i];
                if (x.Kind == CellKind.Error && (only is null || x.Error == only))
                    x = alt ??= Fallback(ev, args, ctx);
                res.Items[i] = x;
            }
            return Val.Arr(res);
        }
        var s = ev.Scalar(v, ctx);
        if (s.Kind == CellKind.Error && (only is null || s.Error == only))
            return args[1] is MissingNode ? Val.Num(0) : args[1].Eval(ev, ctx);
        return v.Tag == VTag.Ref ? v : Val.Of(s);
    }

    static CellValue Fallback(Evaluator ev, Node[] args, in Ctx ctx) => args[1] is MissingNode ? CellValue.Num(0) : ev.ArgScalar(args[1], ctx);

    static Val AndOr(Evaluator ev, Node[] args, in Ctx ctx, bool and)
    {
        bool any = false, result = and;
        foreach (var n in args)
        {
            if (n is MissingNode) continue;
            var v = n.Eval(ev, ctx);
            switch (v.Tag)
            {
                case VTag.Scalar:
                    {
                        if (v.S.Kind == CellKind.Error) return v;
                        if (v.S.Kind == CellKind.Empty) continue;
                        if (!Coerce.ToBool(v.S, out bool b, out var err)) return Val.Err(err);
                        any = true;
                        result = and ? result && b : result || b;
                        break;
                    }
                default:
                    {
                        var a = ev.ToArray(v, ctx);
                        foreach (var x in a.Items)
                        {
                            if (x.Kind == CellKind.Error) return Val.Of(x);
                            if (x.Kind is CellKind.Number or CellKind.Bool)
                            {
                                any = true;
                                result = and ? result && x.Number != 0 : result || x.Number != 0;
                            }
                        }
                        break;
                    }
            }
        }
        return any ? Val.Bool(result) : Val.Err(ErrorKind.Value);
    }

    static Val Not(Evaluator ev, Node[] args, in Ctx ctx) =>
        Lift(ev, args, ctx, v => Coerce.ToBool(v[0], out bool b, out var e) ? CellValue.Bool(!b) : CellValue.Err(e));

    // ---- text ----------------------------------------------------------------------------------------------------

    /// <summary>A character count argument: truncated, empty is 0, negative is #VALUE!.</summary>
    static bool Count(CellValue[] v, int i, out int n, out CellValue err)
    {
        err = default;
        n = 0;
        if (!Coerce.ToNumber(v[i], out double d, out var e)) { err = CellValue.Err(e); return false; }
        if (d < 0) { err = CellValue.Err(ErrorKind.Value); return false; }
        n = d >= int.MaxValue ? int.MaxValue : (int)Math.Truncate(d);
        return true;
    }

    static Val Left(Evaluator ev, Node[] args, in Ctx ctx)
    {
        bool hasN = Present(args, 1);
        return Lift(ev, args, ctx, v =>
        {
            if (!Coerce.ToText(v[0], out var s, out var e)) return CellValue.Err(e);
            int n = 1;
            if (hasN && !Count(v, 1, out n, out var err)) return err;
            return CellValue.Str(n >= s.Length ? s : s[..n]);
        });
    }

    static Val Right(Evaluator ev, Node[] args, in Ctx ctx)
    {
        bool hasN = Present(args, 1);
        return Lift(ev, args, ctx, v =>
        {
            if (!Coerce.ToText(v[0], out var s, out var e)) return CellValue.Err(e);
            int n = 1;
            if (hasN && !Count(v, 1, out n, out var err)) return err;
            return CellValue.Str(n >= s.Length ? s : s[^n..]);
        });
    }

    static Val Mid(Evaluator ev, Node[] args, in Ctx ctx) => Lift(ev, args, ctx, v =>
    {
        if (!Coerce.ToText(v[0], out var s, out var e)) return CellValue.Err(e);
        if (!Coerce.ToNumber(v[1], out double start, out e)) return CellValue.Err(e);
        if (!Coerce.ToNumber(v[2], out double len, out e)) return CellValue.Err(e);
        long st = (long)Math.Truncate(start), n = (long)Math.Truncate(len);
        if (st < 1 || n < 0) return CellValue.Err(ErrorKind.Value);
        if (st > s.Length) return CellValue.Str("");
        int from = (int)st - 1;
        return CellValue.Str(s.Substring(from, (int)Math.Min(n, s.Length - from)));
    });

    static Val Find(Evaluator ev, Node[] args, in Ctx ctx)
    {
        bool hasStart = Present(args, 2);
        return Lift(ev, args, ctx, v =>
        {
            if (!Coerce.ToText(v[0], out var find, out var e)) return CellValue.Err(e);
            if (!Coerce.ToText(v[1], out var within, out e)) return CellValue.Err(e);
            double start = 1;
            if (hasStart && !Coerce.ToNumber(v[2], out start, out e)) return CellValue.Err(e);
            long st = (long)Math.Truncate(start);
            if (st < 1 || st > within.Length + 1) return CellValue.Err(ErrorKind.Value);
            if (find.Length == 0) return CellValue.Num(st);
            int i = within.IndexOf(find, (int)st - 1, StringComparison.Ordinal);
            return i < 0 ? CellValue.Err(ErrorKind.Value) : CellValue.Num(i + 1);
        });
    }

    /// <summary>Excel's TRIM: spaces (U+0020 only) at both ends removed, runs inside reduced to one.</summary>
    public static string TrimSpaces(string s)
    {
        int a = 0, b = s.Length;
        while (a < b && s[a] == ' ') a++;
        while (b > a && s[b - 1] == ' ') b--;
        if (s.AsSpan(a, b - a).IndexOf("  ", StringComparison.Ordinal) < 0) return a == 0 && b == s.Length ? s : s[a..b];
        var sb = new StringBuilder(b - a);
        for (int i = a; i < b; i++)
        {
            if (s[i] == ' ' && sb.Length > 0 && sb[^1] == ' ') continue;
            sb.Append(s[i]);
        }
        return sb.ToString();
    }

    static Val Trim(Evaluator ev, Node[] args, in Ctx ctx) => Lift(ev, args, ctx, v => Txt(v[0], s => CellValue.Str(TrimSpaces(s))));

    static Val Len(Evaluator ev, Node[] args, in Ctx ctx) => Lift(ev, args, ctx, v => Txt(v[0], s => CellValue.Num(s.Length)));

    static Val Substitute(Evaluator ev, Node[] args, in Ctx ctx)
    {
        bool hasInstance = Present(args, 3);
        return Lift(ev, args, ctx, v =>
        {
            if (!Coerce.ToText(v[0], out var text, out var e)) return CellValue.Err(e);
            if (!Coerce.ToText(v[1], out var old, out e)) return CellValue.Err(e);
            if (!Coerce.ToText(v[2], out var repl, out e)) return CellValue.Err(e);
            if (old.Length == 0) return CellValue.Str(text);
            if (!hasInstance) return CellValue.Str(text.Replace(old, repl, StringComparison.Ordinal));
            if (!Coerce.ToNumber(v[3], out double inst, out e)) return CellValue.Err(e);
            long k = (long)Math.Truncate(inst);
            if (k < 1) return CellValue.Err(ErrorKind.Value);
            int at = -1;
            for (long i = 0; i < k; i++)
            {
                at = text.IndexOf(old, at + 1, StringComparison.Ordinal);
                if (at < 0) return CellValue.Str(text);
            }
            return CellValue.Str(string.Concat(text.AsSpan(0, at), repl, text.AsSpan(at + old.Length)));
        });
    }

    static Val Concat(Evaluator ev, Node[] args, in Ctx ctx)
    {
        var sb = new StringBuilder();
        foreach (var n in args)
        {
            if (n is MissingNode) continue;
            var v = n.Eval(ev, ctx);
            if (v.Tag == VTag.Scalar)
            {
                if (!Coerce.ToText(v.S, out var s, out var e)) return Val.Err(e);
                sb.Append(s);
                continue;
            }
            foreach (var x in ev.ToArray(v, ctx).Items)
            {
                if (!Coerce.ToText(x, out var s, out var e)) return Val.Err(e);
                sb.Append(s);
            }
        }
        return Val.Str(sb.ToString());
    }

    // ---- math ----------------------------------------------------------------------------------------------------

    static Val Sum(Evaluator ev, Node[] args, in Ctx ctx)
    {
        double sum = 0;
        foreach (var n in args)
        {
            if (n is MissingNode) continue;
            var v = n.Eval(ev, ctx);
            switch (v.Tag)
            {
                case VTag.Ref:
                    sum += ev.SumArea(v.R, out var err);
                    if (err != ErrorKind.None) return Val.Err(err);
                    break;
                case VTag.Array:
                    foreach (var x in v.A!.Items)
                    {
                        if (x.Kind == CellKind.Number) sum += x.Number;
                        else if (x.Kind == CellKind.Error) return Val.Of(x);
                    }
                    break;
                default:
                    if (!Coerce.ToNumber(v.S, out double d, out var e)) return Val.Err(e);
                    sum += d;
                    break;
            }
        }
        return Val.Of(Evaluator.Number(sum));
    }

    static Val Mod(Evaluator ev, Node[] args, in Ctx ctx) => Lift(ev, args, ctx, v =>
    {
        if (!Coerce.ToNumber(v[0], out double n, out var e)) return CellValue.Err(e);
        if (!Coerce.ToNumber(v[1], out double d, out e)) return CellValue.Err(e);
        if (d == 0) return CellValue.Err(ErrorKind.Div0);
        return Evaluator.Number(n - d * Math.Floor(n / d));
    });

    static Val Round(Evaluator ev, Node[] args, in Ctx ctx) => Lift(ev, args, ctx, v =>
    {
        if (!Coerce.ToNumber(v[0], out double x, out var e)) return CellValue.Err(e);
        if (!Coerce.ToNumber(v[1], out double dg, out e)) return CellValue.Err(e);
        int digits = (int)Math.Truncate(dg);
        if (digits >= 0) return CellValue.Num(Math.Round(x, Math.Min(digits, 15), MidpointRounding.AwayFromZero));
        double f = Math.Pow(10, -digits);
        return CellValue.Num(Math.Round(x / f, MidpointRounding.AwayFromZero) * f);
    });

    enum Agg { Min, Max, Count, CountA, Average }

    static Val Aggregate(Evaluator ev, Node[] args, in Ctx ctx, Agg kind)
    {
        double acc = kind == Agg.Min ? double.PositiveInfinity : kind == Agg.Max ? double.NegativeInfinity : 0;
        long count = 0;
        void Take(double d)
        {
            count++;
            acc = kind switch { Agg.Min => Math.Min(acc, d), Agg.Max => Math.Max(acc, d), _ => acc + d };
        }
        foreach (var n in args)
        {
            if (n is MissingNode) { if (kind == Agg.CountA) count++; continue; }
            var v = n.Eval(ev, ctx);
            if (v.Tag == VTag.Scalar)
            {
                if (kind == Agg.CountA) { if (v.S.Kind != CellKind.Empty) count++; continue; }
                if (kind == Agg.Count) { if (v.S.Kind == CellKind.Number || v.S.Kind == CellKind.Text && Coerce.TryParseNumber(v.S.Text!, out _)) count++; continue; }
                if (!Coerce.ToNumber(v.S, out double d, out var e)) return Val.Err(e);
                Take(d);
                continue;
            }
            foreach (var x in ev.ToArray(v, ctx).Items)
            {
                if (kind == Agg.CountA) { if (x.Kind != CellKind.Empty) count++; continue; }
                if (x.Kind == CellKind.Error) { if (kind == Agg.Count) continue; return Val.Of(x); }
                if (x.Kind == CellKind.Number) Take(x.Number);
            }
        }
        return kind switch
        {
            Agg.Count or Agg.CountA => Val.Num(count),
            Agg.Average => count == 0 ? Val.Err(ErrorKind.Div0) : Val.Num(acc / count),
            _ => Val.Num(count == 0 ? 0 : acc),
        };
    }

    // ---- date and time -------------------------------------------------------------------------------------------

    /// <summary>Year (0), month (1) or day (2) of a serial date; serial 0 is Excel's 0 January 1900.</summary>
    static CellValue DatePart(in CellValue v, int which)
    {
        if (!Coerce.ToNumber(v, out double d, out var e)) return CellValue.Err(e);
        if (d >= 0 && d < 1) return CellValue.Num(which switch { 0 => 1900, 1 => 1, _ => 0 });
        if (d >= 60 && d < 61 && which > 0) return CellValue.Num(which == 1 ? 2 : 29);
        return Coerce.FromSerial(d, out var dt) ? CellValue.Num(which switch { 0 => dt.Year, 1 => dt.Month, _ => dt.Day }) : CellValue.Err(ErrorKind.Num);
    }

    /// <summary>Hour, minute or second of a serial, from its fraction rounded to the second.</summary>
    static CellValue TimePart(in CellValue v, int which)
    {
        if (!Coerce.ToNumber(v, out double d, out var e)) return CellValue.Err(e);
        if (d < 0) return CellValue.Err(ErrorKind.Num);
        double secs = Math.Round((d - Math.Floor(d)) * 86400, MidpointRounding.AwayFromZero);
        if (secs >= 86400) secs = 0;
        long s = (long)secs;
        return CellValue.Num(which switch { 0 => s / 3600, 1 => s / 60 % 60, _ => s % 60 });
    }

    static Val Date(Evaluator ev, Node[] args, in Ctx ctx) => Lift(ev, args, ctx, v =>
    {
        if (!Coerce.ToNumber(v[0], out double y, out var e)) return CellValue.Err(e);
        if (!Coerce.ToNumber(v[1], out double m, out e)) return CellValue.Err(e);
        if (!Coerce.ToNumber(v[2], out double d, out e)) return CellValue.Err(e);
        int year = (int)Math.Truncate(y);
        if (year < 1900) year += 1900;
        if (year < 1900 || year > 9999) return CellValue.Err(ErrorKind.Num);
        var dt = new DateTime(year, 1, 1).AddMonths((int)Math.Truncate(m) - 1).AddDays((int)Math.Truncate(d) - 1);
        double serial = Coerce.Serial(dt);
        if (serial < 61) serial -= 1;   // before 1 March 1900 Excel's serials are one lower
        return CellValue.Num(serial);
    });

    /// <summary>Iterates an area cell by cell through the column blocks.</summary>
    internal static CellValue At(ColumnStore store, in Area a, int i)
    {
        int cols = a.Cols;
        return store.Get(a.Sheet, a.R1 + i / cols, a.C1 + i % cols);
    }
}
