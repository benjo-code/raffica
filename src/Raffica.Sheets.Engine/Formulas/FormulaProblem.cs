namespace Raffica.Sheets.Engine.Formulas;

/// <summary>Why a typed formula is refused.</summary>
public enum FormulaProblem
{
    None,
    Syntax,

    /// <summary>More than <see cref="FormulaLimits.Length"/> characters.</summary>
    TooLong,

    /// <summary>More functions or parentheses inside each other than Excel takes.</summary>
    TooDeep,
}

/// <summary>Why a formula that was read cannot be calculated, so that its cached result stays.</summary>
public enum NotSupported
{
    None,
    UnknownFunction,
    ExternalReference,
    StructuredReference,
    SheetSpan,
    DataTable,
    Unreadable,
}

/// <summary>
/// What a typed formula says. <paramref name="Text"/> is its file form without "=", null when there is a <paramref name="Problem"/>;
/// <paramref name="Position"/> is the zero-based place of the problem in the typed string.
/// </summary>
public readonly record struct TypedFormula(string? Text, FormulaProblem Problem, int Position, string? UnknownFunction);

/// <summary>Excel's limits of a formula.</summary>
internal static class FormulaLimits
{
    /// <summary>The most characters of a formula in a file; the prefixes of newer functions do not count.</summary>
    public const int Length = 8_192;

    /// <summary>The most characters behind the "=" of a typed formula (probed 2026-12-27: Excel takes 8,192 with the "=").</summary>
    public const int TypedLength = Length - 1;

    /// <summary>The most functions inside each other (probed 2026-12-23).</summary>
    public const int FunctionDepth = 65;

    /// <summary>The most open parentheses of any kind (probed 2026-12-23).</summary>
    public const int ParenthesisDepth = 256;
}

/// <summary>A formula that cannot be read. The message never holds anything of the formula.</summary>
internal sealed class FormulaException(FormulaProblem problem, int position) : Exception("The formula cannot be read.")
{
    public FormulaProblem Problem { get; } = problem;

    /// <summary>The zero-based place in the text without "=".</summary>
    public int Position { get; } = position;
}
