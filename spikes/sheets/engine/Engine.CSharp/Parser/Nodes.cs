using Engine.Common;
using Engine.CSharp.Functions;

namespace Engine.CSharp.Parser;

/// <summary>A node of a parsed formula. The tree is position-independent (relative references are offsets), so every cell of a shared formula uses the same tree.</summary>
public abstract class Node
{
    public abstract Val Eval(Evaluator ev, in Ctx ctx);
}

public sealed class ConstNode(Val value) : Node
{
    public readonly Val Value = value;
    public override Val Eval(Evaluator ev, in Ctx ctx) => Value;
}

public sealed class MissingNode : Node
{
    public static readonly MissingNode Instance = new();
    public override Val Eval(Evaluator ev, in Ctx ctx) => Val.Missing;
}

/// <summary>A static reference: a cell, a rectangle, whole columns or whole rows, on an explicit sheet or the formula's own (-1).</summary>
public sealed class RefNode(int sheet, RefPart a, RefPart b) : Node
{
    public readonly int Sheet = sheet;
    public readonly RefPart A = a, B = b;

    public bool TryResolve(int sheet, int row, int col, out Area area)
    {
        int r1 = A.RowAt(row), c1 = A.ColAt(col), r2 = B.RowAt(row), c2 = B.ColAt(col);
        int s = Sheet < 0 ? sheet : Sheet;
        if (r1 < 0 || r2 < 0 || c1 < 0 || c2 < 0 || r1 >= A1.MaxRows || r2 >= A1.MaxRows || c1 >= A1.MaxCols || c2 >= A1.MaxCols) { area = default; return false; }
        area = new Area(s, Math.Min(r1, r2), Math.Min(c1, c2), Math.Max(r1, r2), Math.Max(c1, c2));
        return true;
    }

    public override Val Eval(Evaluator ev, in Ctx ctx) =>
        TryResolve(ctx.Sheet, ctx.Row, ctx.Col, out var a) ? Val.Ref(a) : Val.Err(ErrorKind.Ref);
}

public sealed class UnaryNode(bool negate, Node x) : Node
{
    public override Val Eval(Evaluator ev, in Ctx ctx) => ev.Unary(negate, x.Eval(ev, ctx), ctx);
}

public sealed class PercentNode(Node x) : Node
{
    public override Val Eval(Evaluator ev, in Ctx ctx) => ev.Percent(x.Eval(ev, ctx), ctx);
}

public enum BinOp : byte { Add, Sub, Mul, Div, Pow, Concat, Eq, Ne, Lt, Le, Gt, Ge }

public sealed class BinaryNode(BinOp op, Node l, Node r) : Node
{
    public override Val Eval(Evaluator ev, in Ctx ctx) => ev.Binary(op, l.Eval(ev, ctx), r.Eval(ev, ctx), ctx);
}

/// <summary>The ':' operator between two results that are references only at run time (A1:INDEX(...)).</summary>
public sealed class RangeNode(Node l, Node r) : Node
{
    public override Val Eval(Evaluator ev, in Ctx ctx) => ev.RangeOp(l.Eval(ev, ctx), r.Eval(ev, ctx));
}

/// <summary>A1#: the spill range of the formula in A1 (ANCHORARRAY).</summary>
public sealed class SpillRefNode(Node x) : Node
{
    public override Val Eval(Evaluator ev, in Ctx ctx) => ev.SpillOf(x.Eval(ev, ctx));
}

/// <summary>@x: implicit intersection.</summary>
public sealed class AtNode(Node x) : Node
{
    public override Val Eval(Evaluator ev, in Ctx ctx) => Val.Of(ev.Intersect(x.Eval(ev, ctx), ctx));
}

public sealed class FuncNode(FunctionDef def, Node[] args) : Node
{
    public readonly FunctionDef Def = def;
    public readonly Node[] Args = args;
    public override Val Eval(Evaluator ev, in Ctx ctx) => Def.Impl(ev, Args, ctx);
}

/// <summary>A function the candidate does not have: #NAME?, and the formula counts as not computed.</summary>
public sealed class UnknownFuncNode(string name) : Node
{
    public readonly string Name = name;
    public override Val Eval(Evaluator ev, in Ctx ctx) => Val.Err(ErrorKind.Name);
}

public sealed class LetNode(int[] slots, Node[] values, Node body) : Node
{
    public override Val Eval(Evaluator ev, in Ctx ctx)
    {
        var locals = ctx.Locals!;
        for (int i = 0; i < slots.Length; i++) locals[slots[i]] = values[i].Eval(ev, ctx);
        return body.Eval(ev, ctx);
    }
}

public sealed class LocalNode(int slot) : Node
{
    public override Val Eval(Evaluator ev, in Ctx ctx) => ctx.Locals![slot];
}

/// <summary>A parsed formula, shared by every cell with the same tokens.</summary>
public sealed class FormulaDef
{
    public required Node Root { get; init; }
    public required RefNode[] Refs { get; init; }       // the static references, for the dependency graph
    public bool Volatile { get; init; }
    public string? Unsupported { get; init; }           // the first function or feature the engine lacks
    public int Locals { get; init; }
}
