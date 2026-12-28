using Raffica.Sheets.Engine.Formulas;

namespace SheetsCorpus;

/// <summary>The functions a formula names.</summary>
internal static class FunctionNames
{
    // What a file writes in front of a newer function.
    private static readonly string[] s_prefixes = ["_xlfn.", "_xlws."];

    /// <summary>Each name once, without prefixes, in any case of letters; null for a formula that cannot be read.</summary>
    public static HashSet<string>? Of(string formula)
    {
        List<Token> tokens;
        try
        {
            tokens = Lexer.Read(formula);
        }
        catch (FormulaException)
        {
            return null;
        }

        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var token in tokens.Where(t => t.Kind == TokenKind.Function))
        {
            var name = token.Text;
            while (s_prefixes.FirstOrDefault(p => name.StartsWith(p, StringComparison.OrdinalIgnoreCase)) is { } prefix)
            {
                name = name[prefix.Length..];
            }

            names.Add(name);
        }

        return names;
    }
}
