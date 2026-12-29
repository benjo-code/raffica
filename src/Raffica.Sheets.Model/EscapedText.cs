using System.Globalization;
using System.Text;

namespace Raffica.Sheets.Model;

/// <summary>The escapes of Open XML for characters XML cannot hold: <c>_xHHHH_</c> is the character with this code, <c>_x005F_</c> an underscore that starts no escape.</summary>
internal static class EscapedText
{
    private const int EscapeLength = 7;

    public static string Unescape(string s)
    {
        ArgumentNullException.ThrowIfNull(s);
        if (!s.Contains("_x", StringComparison.Ordinal))
        {
            return s;
        }

        var chars = s.ToCharArray();
        var length = Unescape(chars.AsSpan());
        return length == s.Length ? s : new string(chars, 0, length);
    }

    /// <summary>Decodes the escapes in place and gives the new length.</summary>
    public static int Unescape(Span<char> text)
    {
        var to = text.IndexOf("_x");
        if (to < 0)
        {
            return text.Length;
        }

        for (var from = to; from < text.Length;)
        {
            if (from + EscapeLength <= text.Length && text[from + EscapeLength - 1] == '_' && StartsEscape(text, from))
            {
                text[to++] = (char)ushort.Parse(text.Slice(from + 2, 4), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture);
                from += EscapeLength;
            }
            else
            {
                text[to++] = text[from++];
            }
        }

        return to;
    }

    /// <summary>A text as an element holds it.</summary>
    public static string Escape(string s) => Escape(s, inTable: false);

    /// <summary>A text as an attribute of a table holds it, in the form that Excel writes there: a line break and a tab are escapes too, and the digits are small.</summary>
    public static string EscapeInTable(string s) => Escape(s, inTable: true);

    private static string Escape(string s, bool inTable)
    {
        ArgumentNullException.ThrowIfNull(s);
        var at = 0;
        while (at < s.Length && !IsEscaped(s, at, inTable))
        {
            at++;
        }

        if (at == s.Length)
        {
            return s;
        }

        var result = new StringBuilder(s.Length + 16).Append(s, 0, at);
        for (; at < s.Length; at++)
        {
            if (!IsEscaped(s, at, inTable))
            {
                result.Append(s[at]);
            }
            else if (inTable)
            {
                result.Append(CultureInfo.InvariantCulture, $"_x{(int)s[at]:x4}_");
            }
            else
            {
                result.Append(CultureInfo.InvariantCulture, $"_x{(int)s[at]:X4}_");
            }
        }

        return result.ToString();
    }

    private static bool IsEscaped(string s, int at, bool inTable)
    {
        var c = s[at];
        if (c == '_')
        {
            // An escaped character begins with an underscore too, and with it "_x0041" in front of it would read as an escape.
            return StartsEscape(s, at) && at + EscapeLength <= s.Length && (s[at + EscapeLength - 1] == '_' || IsNoXmlCharacter(s, at + EscapeLength - 1, inTable));
        }

        return IsNoXmlCharacter(s, at, inTable);
    }

    // A carriage return is one XML can hold, but a reader turns it into a line feed.
    private static bool IsNoXmlCharacter(string s, int at, bool inTable)
    {
        var c = s[at];
        return c switch
        {
            '\t' or '\n' => inTable,
            < ' ' or '\uFFFE' or '\uFFFF' => true,
            _ when char.IsHighSurrogate(c) => at + 1 == s.Length || !char.IsLowSurrogate(s[at + 1]),
            _ when char.IsLowSurrogate(c) => at == 0 || !char.IsHighSurrogate(s[at - 1]),
            _ => false,
        };
    }

    /// <summary>Whether "_x" and four hexadecimal digits stand here.</summary>
    private static bool StartsEscape(ReadOnlySpan<char> s, int at) =>
        at + EscapeLength - 1 <= s.Length && s[at] == '_' && s[at + 1] == 'x'
        && char.IsAsciiHexDigit(s[at + 2]) && char.IsAsciiHexDigit(s[at + 3]) && char.IsAsciiHexDigit(s[at + 4]) && char.IsAsciiHexDigit(s[at + 5]);
}
