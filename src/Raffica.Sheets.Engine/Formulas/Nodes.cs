using Raffica.Sheets.Engine.Values;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Engine.Formulas;

/// <summary>A part of a parsed formula. A tree never changes and serves every cell its formula was filled into.</summary>
internal abstract class Node;

/// <summary>A number, text, logical value or error.</summary>
internal sealed class ConstantNode(CellValue value) : Node
{
    public CellValue Value { get; } = value;
}

/// <summary>An argument that was left out, as the second one of "IF(A1,,1)".</summary>
internal sealed class OmittedNode : Node
{
    public static readonly OmittedNode Instance = new();

    private OmittedNode()
    {
    }
}

/// <summary>An array constant. Its values are not to be changed.</summary>
internal sealed class ArrayNode(ValueArray values) : Node
{
    public ValueArray Values { get; } = values;
}

internal sealed class ReferenceNode(Reference reference) : Node
{
    public Reference Reference { get; } = reference;
}

/// <summary>A name of a LET, by its slot in <see cref="FormulaTree.LocalCount"/> slots.</summary>
internal sealed class LocalNode(int slot) : Node
{
    public int Slot { get; } = slot;
}

/// <summary>LET: each value is calculated in turn into the slot of the same place in <see cref="Slots"/>, then the body.</summary>
internal sealed class LetNode(IReadOnlyList<int> slots, IReadOnlyList<Node> values, Node body) : Node
{
    public IReadOnlyList<int> Slots { get; } = slots;

    public IReadOnlyList<Node> Values { get; } = values;

    public Node Body { get; } = body;
}

/// <summary>A function of <see cref="FunctionTable"/> other than LET, with as many arguments as it takes.</summary>
internal sealed class FunctionNode(FunctionInfo function, IReadOnlyList<Node> arguments) : Node
{
    private readonly Node[] _arguments = [.. arguments];

    public FunctionInfo Function { get; } = function;

    public IReadOnlyList<Node> Arguments => _arguments;

    /// <summary><see cref="Arguments"/> as the body of the function takes them.</summary>
    public ReadOnlySpan<Node> ArgumentSpan => _arguments;
}

internal enum UnaryOperator
{
    Plus,
    Minus,

    /// <summary>"@", the implicit intersection.</summary>
    Implicit,
}

/// <summary>The signs in front of an operand, in the order they are written: the last one is applied first.</summary>
internal sealed class UnaryNode(IReadOnlyList<UnaryOperator> operators, Node operand) : Node
{
    public IReadOnlyList<UnaryOperator> Operators { get; } = operators;

    public Node Operand { get; } = operand;
}

/// <summary>An operand with <see cref="Count"/> percent signs.</summary>
internal sealed class PercentNode(Node operand, int count) : Node
{
    public Node Operand { get; } = operand;

    public int Count { get; } = count;
}

/// <summary>An operand with <see cref="Count"/> "#", the range that the formula of its cell has spilled into.</summary>
internal sealed class SpillNode(Node operand, int count) : Node
{
    public Node Operand { get; } = operand;

    public int Count { get; } = count;
}

internal enum Operator
{
    Equal,
    NotEqual,
    Less,
    LessOrEqual,
    Greater,
    GreaterOrEqual,
    Concatenate,
    Add,
    Subtract,
    Multiply,
    Divide,
    Power,
    Union,
    Intersect,
    Range,
}

/// <summary>A chain of operators of one level, taken from the left: Operands[0] Operators[0] Operands[1] Operators[1] and so on.</summary>
internal sealed class OperatorNode(IReadOnlyList<Node> operands, IReadOnlyList<Operator> operators) : Node
{
    public IReadOnlyList<Node> Operands { get; } = operands;

    public IReadOnlyList<Operator> Operators { get; } = operators;
}
