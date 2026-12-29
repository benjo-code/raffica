using Raffica.Sheets.Engine.Formulas;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Editing.Structure;

/// <summary>Defined names that a formula would not find again on another sheet, or find another one of: they are limited to a sheet.</summary>
internal sealed class SheetNames
{
    private readonly HashSet<string> _names;

    public SheetNames(IEnumerable<string> names) => _names = names.ToHashSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>The names of the two sheets that cells go between; none when these are the same.</summary>
    public SheetNames(Workbook workbook, Worksheet from, Worksheet to)
        : this(from == to ? [] : ReferenceRewrite.NamesOf(workbook, from.Index).Concat(ReferenceRewrite.NamesOf(workbook, to.Index)))
    {
    }

    public bool IsEmpty => _names.Count == 0;

    /// <summary>Whether a formula has one of them without its sheet. One that cannot be read counts as one that does.</summary>
    public bool AreIn(string? formula)
    {
        if (formula is null || IsEmpty)
        {
            return false;
        }

        try
        {
            return Lexer.Read(formula).Exists(token => token.Kind is TokenKind.Name or TokenKind.Function && token.Sheet is null && _names.Contains(token.Text));
        }
        catch (FormulaException)
        {
            return true;
        }
    }
}
