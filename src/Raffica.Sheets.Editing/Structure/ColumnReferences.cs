using System.Text;
using Raffica.Sheets.Engine.Formulas;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Editing.Structure;

/// <summary>
/// Gives a column of a table its new name in formulas: in "Table[Qty]", "Table[[#This Row],[Qty]]" and "Table[[Qty]:[Price]]". Everything else stays byte for byte. The
/// engine reads such references without looking into them.
/// </summary>
internal sealed class ColumnReferences(string table, string old, string now)
{
    /// <summary>Whether a text seems to have a reference to a part of the table.</summary>
    public bool MayBeIn(string text) => text.Contains(table + "[", StringComparison.OrdinalIgnoreCase);

    /// <summary>The formula afterwards; the same string when it stays. False when it cannot be read, or cannot hold the new name.</summary>
    public bool TryRename(string text, out string result)
    {
        result = text;
        if (!text.Contains('[', StringComparison.Ordinal))
        {
            return true;
        }

        List<Token> tokens;
        try
        {
            tokens = Lexer.Read(text);
        }
        catch (FormulaException)
        {
            return !MayBeIn(text);
        }

        StringBuilder? written = null;
        var copied = 0;
        foreach (var token in tokens.Where(token => token.Unsupported == NotSupported.StructuredReference))
        {
            var reference = text.AsSpan(token.Start, token.Length);
            var open = reference.IndexOf('[');
            var name = reference[..open];
            if (!name.IsEmpty && !name.Equals(table, StringComparison.OrdinalIgnoreCase))
            {
                // A sheet in front of the table: Excel writes none.
                if (name.EndsWith("!" + table, StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }

                continue;
            }

            if (!TryParts(reference, open, out var parts))
            {
                return false;
            }

            foreach (var (start, length) in parts)
            {
                if (!NameOf(reference.Slice(start, length)).Equals(old, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                // One without a table means the one it stands in, which is not known here.
                if (name.IsEmpty || !CanBeWritten(now))
                {
                    return false;
                }

                written ??= new StringBuilder(text.Length + now.Length);
                written.Append(text, copied, token.Start + start - copied).Append(Written(now, reference[start - 1] == '[' && start - 1 > open));
                copied = token.Start + start + length;
            }
        }

        result = written?.Append(text, copied, text.Length - copied).ToString() ?? text;
        return result.Length == text.Length || FormulaText.Check(result) == FormulaProblem.None;
    }

    /// <summary>The names of columns in a reference, by their places. False when it is written in a way that is not known.</summary>
    private static bool TryParts(ReadOnlySpan<char> reference, int open, out List<(int Start, int Length)> parts)
    {
        parts = [];
        var (at, end) = (open + 1, reference.Length - 1);
        if (at >= end)
        {
            return at == end;
        }

        if (reference[at] != '[')
        {
            return TryAdd(reference, at, end, parts);
        }

        while (true)
        {
            var close = at + 1;
            while (close < end && reference[close] != ']')
            {
                close += reference[close] == '\'' ? 2 : 1;
            }

            if (close >= end || !TryAdd(reference, at + 1, close, parts))
            {
                return false;
            }

            at = close + 1;
            if (at == end)
            {
                return true;
            }

            // Some programs put a space behind the comma.
            if (reference[at] is not (',' or ':'))
            {
                return false;
            }

            at++;
            while (at < end && reference[at] == ' ')
            {
                at++;
            }

            if (at >= end || reference[at] != '[')
            {
                return false;
            }
        }
    }

    // "@" stands for the row of the formula where someone types it, and not in a file.
    private static bool TryAdd(ReadOnlySpan<char> reference, int start, int end, List<(int Start, int Length)> parts)
    {
        if (reference[start] != '#' && end > start)
        {
            parts.Add((start, end - start));
        }

        return reference[start] != '@';
    }

    /// <summary>A name without the apostrophes in front of its signs.</summary>
    private static string NameOf(ReadOnlySpan<char> part)
    {
        var name = new StringBuilder(part.Length);
        for (var i = 0; i < part.Length; i++)
        {
            i += part[i] == '\'' && i + 1 < part.Length ? 1 : 0;
            name.Append(part[i]);
        }

        return name.ToString();
    }

    // How Excel writes a name that begins like "@one", or with a line break at one of its ends, was not asked.
    private static bool CanBeWritten(string name) => name[0] != '@' && !IsBlank(name[0]) && !IsBlank(name[^1]);

    private static bool IsBlank(char c) => c != ' ' && char.IsWhiteSpace(c);

    /// <summary>The new name as Excel writes it: an apostrophe in front of four signs, and brackets of its own around one with a space at one of its ends.</summary>
    internal static string Written(string name, bool hasOwnBrackets)
    {
        var text = new StringBuilder(name.Length + 2);
        foreach (var c in name)
        {
            _ = c is '[' or ']' or '#' or '\'' ? text.Append('\'').Append(c) : text.Append(c);
        }

        return hasOwnBrackets || (!name.StartsWith(' ') && !name.EndsWith(' ')) ? text.ToString() : $"[{text}]";
    }
}
