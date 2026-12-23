namespace Raffica.Sheets.Xlsx.Reading;

/// <summary>What Excel lets a cell hold, and the refusal of more.</summary>
internal static class CellLimits
{
    /// <summary>The most characters of a cell text.</summary>
    public const int Text = 32_767;

    /// <summary>The most characters such a text has in a file, where every character may be an escape of seven.</summary>
    public const int RawText = 7 * Text;

    /// <summary>The most characters of a formula.</summary>
    public const int Formula = 8_192;

    /// <summary>The most characters of a formula that are read at all: every character may be an escape of seven, and prefixes that do not count come on top.</summary>
    public const int RawFormula = 8 * Formula;

    /// <summary>The most functions inside each other: 64 levels of nesting, which Excel counts from the second function on (probed 2026-12-23).</summary>
    private const int FunctionDepth = 65;

    /// <summary>The most open parentheses of any kind (probed 2026-12-23).</summary>
    private const int ParenthesisDepth = 256;

    // In front of newer functions and the parameters of LET and LAMBDA in a file; nobody sees or types them.
    private static readonly string[] s_prefixes = ["_xlfn.", "_xlws.", "_xlpm."];

    public static void CheckText(int length, string partName)
    {
        if (length > Text)
        {
            throw new XlsxLimitException(XlsxLimitKind.CellText, partName);
        }
    }

    public static void CheckFormula(ReadOnlySpan<char> formula, string partName)
    {
        if (formula.Length > Formula)
        {
            var length = formula.Length;
            foreach (var prefix in s_prefixes)
            {
                length -= prefix.Length * formula.Count(prefix);
            }

            if (length > Formula)
            {
                throw new XlsxLimitException(XlsxLimitKind.FormulaLength, partName);
            }
        }

        // Too few parentheses to nest that deep: nearly every formula.
        if (formula.Length > FunctionDepth * 2 && formula.Count('(') > FunctionDepth && IsTooDeep(formula))
        {
            throw new XlsxLimitException(XlsxLimitKind.FormulaDepth, partName);
        }
    }

    // Parentheses inside a text, a quoted sheet name or the brackets of a table column do not count.
    private static bool IsTooDeep(ReadOnlySpan<char> formula)
    {
        Span<bool> isFunction = stackalloc bool[ParenthesisDepth];
        var (depth, functions, brackets) = (0, 0, 0);
        for (var i = 0; i < formula.Length; i++)
        {
            var c = formula[i];
            if (brackets > 0)
            {
                brackets += c == '[' ? 1 : c == ']' ? -1 : 0;
                i += c == '\'' ? 1 : 0;
                continue;
            }

            switch (c)
            {
                case '"' or '\'':
                    // A doubled quote inside ends the text and starts it again, which comes to the same.
                    var end = formula[(i + 1)..].IndexOf(c);
                    if (end < 0)
                    {
                        return false;
                    }

                    i += end + 1;
                    break;
                case '[':
                    brackets = 1;
                    break;
                case '(':
                    if (depth == ParenthesisDepth)
                    {
                        return true;
                    }

                    isFunction[depth] = i > 0 && (char.IsLetterOrDigit(formula[i - 1]) || formula[i - 1] is '_' or '.');
                    functions += isFunction[depth] ? 1 : 0;
                    depth++;
                    if (functions > FunctionDepth)
                    {
                        return true;
                    }

                    break;
                case ')' when depth > 0:
                    depth--;
                    functions -= isFunction[depth] ? 1 : 0;
                    break;
            }
        }

        return false;
    }
}
