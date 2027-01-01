using System.Text;

namespace Raffica.Sheets.Engine.Formulas;

/// <summary>Between the formula a file holds and the one a user sees and types.</summary>
public static class FormulaText
{
    /// <summary>
    /// A formula of a file as it is shown, without "=": no prefixes, "#" for ANCHORARRAY and "@" for SINGLE. A text that cannot be read comes back as it is.
    /// </summary>
    public static string Shown(string fileText)
    {
        ArgumentNullException.ThrowIfNull(fileText);
        if (!fileText.Contains("_xl", StringComparison.OrdinalIgnoreCase))
        {
            return fileText;
        }

        List<Token> tokens;
        try
        {
            tokens = Lexer.Read(fileText);
        }
        catch (FormulaException)
        {
            return fileText;
        }

        var edits = new List<TextEdit>();
        var open = new Stack<Call>();
        for (var i = 0; i < tokens.Count; i++)
        {
            var token = tokens[i];
            switch (token.Kind)
            {
                case TokenKind.Function or TokenKind.Name:
                    var start = token.Kind == TokenKind.Name ? token.TargetStart : token.Start;
                    var word = fileText.AsSpan(start, token.End - start);
                    var bare = word;
                    while (bare.StartsWith("_xlfn.", StringComparison.OrdinalIgnoreCase) || bare.StartsWith("_xlws.", StringComparison.OrdinalIgnoreCase)
                        || bare.StartsWith("_xlpm.", StringComparison.OrdinalIgnoreCase))
                    {
                        bare = bare[6..];
                    }

                    if (token.Kind == TokenKind.Name && bare.StartsWith(BuiltInNames.Prefix, StringComparison.OrdinalIgnoreCase)
                        && BuiltInNames.Find(bare.ToString()) is not null)
                    {
                        bare = bare[BuiltInNames.Prefix.Length..];
                    }

                    var sign = token.Kind != TokenKind.Function ? '\0'
                        : bare.Equals("ANCHORARRAY", StringComparison.OrdinalIgnoreCase) ? '#'
                        : bare.Equals("SINGLE", StringComparison.OrdinalIgnoreCase) ? '@' : '\0';
                    if (sign == '\0')
                    {
                        edits.Add(new TextEdit(start, word.Length - bare.Length, ""));
                    }
                    else
                    {
                        // The "(" is the next token; what it becomes is known at the ")".
                        open.Push(new Call(sign, token.Start, tokens[++i].End));
                    }

                    break;
                case TokenKind.Open:
                    open.Push(default);
                    break;
                case TokenKind.Comma when open.TryPop(out var call):
                    open.Push(call.Sign == '\0' ? call : call with { HasComma = true });
                    break;
                case TokenKind.Operator when open.TryPop(out var around):
                    var binary = token.Text is not (":" or "#" or "%") && tokens[i - 1].Kind is not (TokenKind.Operator or TokenKind.Open);
                    open.Push(around with { HasOperator = around.HasOperator || binary });
                    break;
                case TokenKind.Close when open.TryPop(out var closed) && closed.Sign != '\0' && !closed.HasComma:
                    var parentheses = closed.Sign == '@' && closed.HasOperator;
                    edits.Add(new TextEdit(closed.Start, closed.Inside - closed.Start, closed.Sign == '@' ? parentheses ? "@(" : "@" : ""));
                    edits.Add(new TextEdit(token.Start, 1, closed.Sign == '#' ? "#" : parentheses ? ")" : ""));
                    break;
            }
        }

        return Apply(fileText, edits);
    }

    /// <summary>
    /// A typed formula, with or without "=", as a file holds it: upper-case names of functions and references, Excel's prefixes. A LAMBDA and a call of a name of LET
    /// are refused: a file marks each parameter, and Sheets does not read them.
    /// </summary>
    /// <remarks>
    /// The text must not be saved blindly. A structured reference such as "Table1[@Qty]" comes back as typed with no hint, although a file holds another form of it,
    /// and so does one to another workbook, which a file names by the number of its link. The editor refuses those that a file cannot hold.
    /// </remarks>
    public static TypedFormula Read(string typed)
    {
        ArgumentNullException.ThrowIfNull(typed);
        var skipped = typed.StartsWith('=') ? 1 : 0;
        var text = typed[skipped..];
        if (text.Length > FormulaLimits.TypedLength)
        {
            return new TypedFormula(null, FormulaProblem.TooLong, skipped + FormulaLimits.TypedLength, null);
        }

        if (LoneSurrogateIn(text) is >= 0 and var half)
        {
            return new TypedFormula(null, FormulaProblem.Syntax, skipped + half, null);
        }

        try
        {
            var tokens = Lexer.Read(text);
            var (edits, unknown) = Parser.Check(text, tokens, isTyped: true);
            var fileText = Apply(text, edits);
            var bare = tokens.Count(token => token.BareSheet > 0);
            return text.Length + (2 * bare) > FormulaLimits.TypedLength ? new TypedFormula(null, FormulaProblem.TooLong, skipped, null)
                : new TypedFormula(bare > 0 ? WithQuotes(fileText) : fileText, FormulaProblem.None, 0, unknown);
        }
        catch (FormulaException problem)
        {
            return new TypedFormula(null, problem.Problem, skipped + problem.Position, null);
        }
    }

    /// <summary>What keeps Excel from reading a formula in its file form, without "=". What it cannot calculate only is no problem here.</summary>
    public static FormulaProblem Check(string fileText)
    {
        ArgumentNullException.ThrowIfNull(fileText);
        if (fileText.Length > FormulaLimits.Length && Shown(fileText).Length > FormulaLimits.Length)
        {
            return FormulaProblem.TooLong;
        }

        if (LoneSurrogateIn(fileText) >= 0)
        {
            return FormulaProblem.Syntax;
        }

        try
        {
            Parser.Check(fileText, Lexer.Read(fileText), isTyped: false);
            return FormulaProblem.None;
        }
        catch (FormulaException problem)
        {
            return problem.Problem;
        }
    }

    // Excel reads "x–y!A1" and not "€!A1"; with quotes it reads both.
    private static string WithQuotes(string fileText) => Apply(fileText, [.. Lexer.Read(fileText).Where(token => token.BareSheet > 0)
        .SelectMany(token => new[] { new TextEdit(token.Start, 0, "'"), new TextEdit(token.Start + token.BareSheet, 0, "'") })]);

    /// <summary>The place of a half of a character that has two, -1 for none: no file can hold it as it is.</summary>
    private static int LoneSurrogateIn(string text)
    {
        for (var i = text.AsSpan().IndexOfAnyInRange('\uD800', '\uDFFF'); i >= 0 && i < text.Length; i++)
        {
            if (char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
            {
                i++;
            }
            else if (char.IsSurrogate(text[i]))
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>A text with changes that do not overlap; the same string without any.</summary>
    internal static string Apply(string text, List<TextEdit> edits)
    {
        if (edits.Count == 0)
        {
            return text;
        }

        var result = new StringBuilder(text.Length + 32);
        var done = 0;

        // At one place what is put in comes before what takes the place of the text there.
        foreach (var edit in edits.OrderBy(e => e.Position).ThenBy(e => e.Remove > 0))
        {
            result.Append(text, done, edit.Position - done).Append(edit.Insert);
            done = edit.Position + edit.Remove;
        }

        return result.Append(text, done, text.Length - done).ToString();
    }

    /// <summary>An open "(" of Shown: <paramref name="Sign"/> is what ANCHORARRAY or SINGLE become.</summary>
    private record struct Call(char Sign, int Start, int Inside)
    {
        public bool HasComma { get; init; }

        public bool HasOperator { get; init; }
    }
}
