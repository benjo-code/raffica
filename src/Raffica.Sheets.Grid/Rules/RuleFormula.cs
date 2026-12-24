using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Grid;

/// <summary>
/// The formulas that Excel writes for its rules about texts, blanks and errors. Excel goes by the formula and takes no notice of the type and the
/// text attribute of such a rule, so the formula is what is read here.
/// </summary>
internal static partial class RuleFormula
{
    private const string Cell = @"(?<column>\$?[A-Z]{1,3})(?<row>\$?[0-9]{1,7})";
    private const string Text = @"""(?<text>(?>(?:[^""]|"""")*))""";

    /// <summary>The test of a formula, null when it is none of the known ones or asks about another cell than its own.</summary>
    /// <param name="formula">The formula as it is in the file.</param>
    /// <param name="bounds">The smallest range around the ranges of the rule: its first cell is the one the formula is written for.</param>
    public static RuleTest? Parse(string formula, CellRange bounds)
    {
        var text = WithoutSpaces(formula);
        var negated = text.StartsWith("NOT(", StringComparison.OrdinalIgnoreCase) && text.EndsWith(')');
        text = negated ? text[4..^1] : text;

        var match = Search().Match(text);
        if (match.Success)
        {
            return IsOwn(match, bounds) && Literal(match, "text") is { } part ? new ContainsTest(part, !negated) : null;
        }

        match = Error().Match(text);
        if (match.Success)
        {
            return IsOwn(match, bounds) ? new ErrorTest(negated) : null;
        }

        if (negated)
        {
            return null;
        }

        match = Blank().Match(text);
        if (match.Success)
        {
            return IsOwn(match, bounds) ? new BlankTest(match.Groups["sign"].ValueSpan is ">") : null;
        }

        match = Edge().Match(text);
        if (!match.Success || !IsOwn(match, bounds) || Literal(match, "edge") is not { } edge)
        {
            return null;
        }

        var length = match.Groups["text"].Success ? Literal(match, "text")?.Length : int.Parse(match.Groups["length"].ValueSpan, CultureInfo.InvariantCulture);
        return length is { } count ? new EdgeTest(edge, count, match.Groups["side"].Value.Equals("RIGHT", StringComparison.OrdinalIgnoreCase)) : null;
    }

    private static string? Literal(Match match, string group) => Operand.Unquote(match.Groups[group].ValueSpan);

    /// <summary>Whether the cell in the formula is the one the rule is asked about. A fixed row or column is that only where the rule has just the one.</summary>
    private static bool IsOwn(Match match, CellRange bounds)
    {
        var column = match.Groups["column"].ValueSpan;
        var row = match.Groups["row"].ValueSpan;
        return CellRef.TryParse(string.Concat(column.TrimStart('$'), row.TrimStart('$')), out var cell)
            && cell == bounds.First
            && (column[0] != '$' || bounds.First.Col == bounds.Last.Col)
            && (row[0] != '$' || bounds.First.Row == bounds.Last.Row);
    }

    private static string WithoutSpaces(string formula)
    {
        var text = new StringBuilder(formula.Length);
        var isQuoted = false;
        foreach (var c in formula)
        {
            isQuoted ^= c == '"';
            if (isQuoted || !char.IsWhiteSpace(c))
            {
                text.Append(c);
            }
        }

        return text.Length > 0 && text[0] == '=' ? text.ToString(1, text.Length - 1) : text.ToString();
    }

    [GeneratedRegex($@"\AISERROR\(SEARCH\({Text},{Cell}\)\)\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Search();

    [GeneratedRegex($@"\AISERROR\({Cell}\)\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Error();

    [GeneratedRegex($@"\ALEN\(TRIM\({Cell}\)\)(?<sign>[=>])0\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Blank();

    [GeneratedRegex($@"\A(?<side>LEFT|RIGHT)\({Cell},(?:LEN\({Text}\)|(?<length>[0-9]{{1,5}}))\)=""(?<edge>(?>(?:[^""]|"""")*))""\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Edge();
}
