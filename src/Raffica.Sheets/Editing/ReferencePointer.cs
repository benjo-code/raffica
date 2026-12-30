using System.Globalization;
using System.Text.RegularExpressions;
using Raffica.Sheets.Engine.Formulas;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Editing;

/// <summary>
/// The references of a formula that is still typed, so of one that is mostly not complete: where one can be put, and which forms the one at the caret has. A caret counts
/// the characters in front of it.
/// </summary>
internal static partial class ReferencePointer
{
    // In place of what is no formula by itself: a text, a sheet name in quotes, the column of a table, an array.
    private const char Masked = '\u0001';

    /// <summary>Whether a reference can stand at the caret: in a formula, behind something that needs an operand, and not in front of one.</summary>
    public static bool IsWanted(string text, int caret)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (text.Length == 0 || text[0] != '=' || caret < 1 || caret > text.Length)
        {
            return false;
        }

        var formula = Mask(text, out var isInside, caret);
        if (isInside)
        {
            return false;
        }

        var before = formula.AsSpan(0, caret).TrimEnd();
        var after = formula.AsSpan(caret).TrimStart();
        return before[^1] switch
        {
            '+' or '-' when Exponent().IsMatch(before) => false,
            '=' or '(' or ',' or '+' or '-' or '*' or '/' or '^' or '&' or '<' or '>' or ':' or '@' => after.IsEmpty || after[0] is ')' or ',' or '+' or '-' or '*' or '/' or '^' or '&' or '=' or '<' or '>' or ':' or '%',
            _ => false,
        };
    }

    /// <summary>Puts a reference at the caret, which then stands behind it.</summary>
    public static string Put(string formula, ref int caret, string reference)
    {
        ArgumentNullException.ThrowIfNull(formula);
        ArgumentNullException.ThrowIfNull(reference);
        var text = formula.Insert(caret, reference);
        caret += reference.Length;
        return text;
    }

    /// <summary>
    /// F4: the next form of the reference that the caret is in or at, from A1 to $A$1, A$1, $A1 and back. The caret then stands behind it. Of a range that was typed this is
    /// one corner; whole columns and rows have two forms. Without a reference there nothing changes.
    /// </summary>
    public static string Cycle(string formula, ref int caret)
    {
        ArgumentNullException.ThrowIfNull(formula);
        if (formula.Length == 0 || formula[0] != '=')
        {
            return formula;
        }

        var masked = Mask(formula, out _, caret);
        for (var match = Reference().Match(masked); match.Success; match = match.NextMatch())
        {
            if (match.Index <= caret && caret <= match.Index + match.Length && IsOnSheet(match.ValueSpan))
            {
                var next = NextForm(match.Value, match.Value);
                caret = match.Index + next.Length;
                return string.Concat(formula.AsSpan(0, match.Index), next, formula.AsSpan(match.Index + match.Length));
            }
        }

        return formula;
    }

    /// <summary>The next form of a whole reference that was chosen, with its sheet: both corners of a range get the form that follows that of the first.</summary>
    public static string CycleAll(string reference)
    {
        ArgumentNullException.ThrowIfNull(reference);
        var start = reference.LastIndexOf('!') + 1;
        var corners = reference[start..];
        if (Lines().IsMatch(corners))
        {
            return reference[..start] + NextForm(corners, corners);
        }

        var parts = corners.Split(':');
        return reference[..start] + string.Join(':', parts.Select(part => NextForm(part, parts[0])));
    }

    /// <summary>A range as a formula has it, with the name of its sheet when it is on another one than the formula. Null when no formula can hold that name.</summary>
    public static string? Of(CellRange range, string? sheet)
    {
        var prefix = string.Empty;
        if (sheet is not null)
        {
            if (SheetPrefix.Of(sheet) is not { } written)
            {
                return null;
            }

            prefix = written;
        }

        var (first, last) = (range.First, range.Last);
        return prefix + (
            first.Col == 0 && last.Col == CellRef.MaxColumns - 1 ? string.Create(CultureInfo.InvariantCulture, $"{first.Row + 1}:{last.Row + 1}")
            : first.Row == 0 && last.Row == CellRef.MaxRows - 1 ? $"{ColumnOf(first)}:{ColumnOf(last)}"
            : first == last ? first.ToString()
            : $"{first}:{last}");

        static string ColumnOf(CellRef cell) => (cell with { Row = 0 }).ToString()[..^1];
    }

    private static string NextForm(string reference, string of)
    {
        var plain = reference.Replace("$", string.Empty, StringComparison.Ordinal);
        if (Lines().IsMatch(of))
        {
            return of.Contains('$', StringComparison.Ordinal) ? plain : "$" + plain.Replace(":", ":$", StringComparison.Ordinal);
        }

        var digit = plain.AsSpan().IndexOfAnyInRange('0', '9');
        var (isColumnFixed, isRowFixed) = (of[0] == '$', of.LastIndexOf('$') > 0);
        var (column, row) = (isColumnFixed, isRowFixed) switch
        {
            (false, false) => ("$", "$"),
            (true, true) => (string.Empty, "$"),
            (false, true) => ("$", string.Empty),
            _ => (string.Empty, string.Empty),
        };
        return column + plain[..digit] + row + plain[digit..];
    }

    private static bool IsOnSheet(ReadOnlySpan<char> reference)
    {
        var plain = reference.ToString().Replace("$", string.Empty, StringComparison.Ordinal);
        var colon = plain.IndexOf(':', StringComparison.Ordinal);
        if (colon < 0)
        {
            return CellRef.TryParse(plain, out _);
        }

        return IsLine(plain[..colon]) && IsLine(plain[(colon + 1)..]);

        static bool IsLine(string line) => CellRef.TryParse(char.IsAsciiDigit(line[0]) ? "A" + line : line + "1", out _);
    }

    /// <summary>The text with <see cref="Masked"/> for each character in quotes, brackets or braces, these included.</summary>
    /// <param name="isInside">Whether the caret is in such a part.</param>
    private static string Mask(string text, out bool isInside, int caret)
    {
        var masked = text.ToCharArray();
        var (quote, brackets, braces) = ('\0', 0, 0);
        isInside = false;
        for (var i = 1; i < masked.Length; i++)
        {
            isInside |= i == caret && (quote != '\0' || brackets > 0 || braces > 0);
            var c = masked[i];
            if (quote != '\0')
            {
                // Two quotes in a row stand for one: the part ends and begins again.
                quote = c == quote ? '\0' : quote;
            }
            else if (c is '"' || (c is '\'' && brackets == 0))
            {
                quote = c;
            }
            else if (c is '[' or ']')
            {
                brackets = Math.Max(0, brackets + (c == '[' ? 1 : -1));
            }
            else if (c is '{' or '}')
            {
                braces = Math.Max(0, braces + (c == '{' ? 1 : -1));
            }
            else if (brackets == 0 && braces == 0)
            {
                continue;
            }

            masked[i] = Masked;
        }

        isInside |= caret >= masked.Length && (quote != '\0' || brackets > 0 || braces > 0);
        return new string(masked);
    }

    [GeneratedRegex(@"(?<![\w.$\\])(?:\$?[A-Za-z]{1,3}:\$?[A-Za-z]{1,3}|\$?[0-9]{1,7}:\$?[0-9]{1,7}|\$?[A-Za-z]{1,3}\$?[0-9]{1,7})(?![\w.(!$\u0001])", RegexOptions.CultureInvariant)]
    private static partial Regex Reference();

    [GeneratedRegex(@"^(?:\$?[A-Za-z]+:\$?[A-Za-z]+|\$?[0-9]+:\$?[0-9]+)$", RegexOptions.CultureInvariant)]
    private static partial Regex Lines();

    [GeneratedRegex(@"(?<![\w.$])[0-9][0-9.]*[eE][+-]$", RegexOptions.CultureInvariant)]
    private static partial Regex Exponent();
}
