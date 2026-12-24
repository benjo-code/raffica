using System.Globalization;
using System.Text;

namespace Raffica.Sheets.Engine.Formats;

/// <summary>The codes of the format numbers below 164, which a file uses without giving their code.</summary>
public static class BuiltInFormats
{
    /// <summary>The code of a number, or null for one that has none in this culture.</summary>
    public static string? CodeOf(int id, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(culture);
        return id switch
        {
            0 => "General",
            1 => "0",
            2 => "0.00",
            3 => "#,##0",
            4 => "#,##0.00",
            >= 5 and <= 8 or >= 41 and <= 44 => CurrencyOf(id, culture.Name),
            9 => "0%",
            10 => "0.00%",
            11 => "0.00E+00",
            12 => "# ?/?",
            13 => "# ??/??",
            14 => CodeOf(DateNames.GregorianOf(culture).ShortDatePattern),
            15 => "d-mmm-yy",
            16 => "d-mmm",
            17 => "mmm-yy",
            18 => "h:mm AM/PM",
            19 => "h:mm:ss AM/PM",
            20 => "h:mm",
            21 => "h:mm:ss",
            22 => CodeOf(DateNames.GregorianOf(culture).ShortDatePattern) + " h:mm",
            37 => "#,##0 ;(#,##0)",
            38 => "#,##0 ;[Red](#,##0)",
            39 => "#,##0.00;(#,##0.00)",
            40 => "#,##0.00;[Red](#,##0.00)",
            45 => "mm:ss",
            46 => "[h]:mm:ss",
            47 => "mmss.0",
            48 => "##0.0E+0",
            49 => "@",
            _ => null,
        };
    }

    // The German codes are the ones Excel shows for these numbers with German regional settings.
    private static string? CurrencyOf(int id, string culture) => (id, culture) switch
    {
        (5, "en-US") => "\"$\"#,##0_);\\(\"$\"#,##0\\)",
        (6, "en-US") => "\"$\"#,##0_);[Red]\\(\"$\"#,##0\\)",
        (7, "en-US") => "\"$\"#,##0.00_);\\(\"$\"#,##0.00\\)",
        (8, "en-US") => "\"$\"#,##0.00_);[Red]\\(\"$\"#,##0.00\\)",
        (41, "en-US") => "_(* #,##0_);_(* \\(#,##0\\);_(* \"-\"_);_(@_)",
        (42, "en-US") => "_(\"$\"* #,##0_);_(\"$\"* \\(#,##0\\);_(\"$\"* \"-\"_);_(@_)",
        (43, "en-US") => "_(* #,##0.00_);_(* \\(#,##0.00\\);_(* \"-\"??_);_(@_)",
        (44, "en-US") => "_(\"$\"* #,##0.00_);_(\"$\"* \\(#,##0.00\\);_(\"$\"* \"-\"??_);_(@_)",
        (5, "de-DE") => "#,##0\\ \"€\";\\-#,##0\\ \"€\"",
        (6, "de-DE") => "#,##0\\ \"€\";[Red]\\-#,##0\\ \"€\"",
        (7, "de-DE") => "#,##0.00\\ \"€\";\\-#,##0.00\\ \"€\"",
        (8, "de-DE") => "#,##0.00\\ \"€\";[Red]\\-#,##0.00\\ \"€\"",
        (41, "de-DE") => "_-* #,##0_-;\\-* #,##0_-;_-* \"-\"_-;_-@_-",
        (42, "de-DE") => "_-* #,##0\\ \"€\"_-;\\-* #,##0\\ \"€\"_-;_-* \"-\"\\ \"€\"_-;_-@_-",
        (43, "de-DE") => "_-* #,##0.00_-;\\-* #,##0.00_-;_-* \"-\"??_-;_-@_-",
        (44, "de-DE") => "_-* #,##0.00\\ \"€\"_-;\\-* #,##0.00\\ \"€\"_-;_-* \"-\"??\\ \"€\"_-;_-@_-",
        _ => null,
    };

    /// <summary>A date or time pattern of .NET as a number format.</summary>
    internal static string CodeOf(string pattern)
    {
        var code = new StringBuilder();
        var isQuoted = false;
        for (var i = 0; i < pattern.Length; i++)
        {
            var c = pattern[i];
            isQuoted ^= c == '\'';
            if (c == 't' && !isQuoted)
            {
                code.Append("AM/PM");
                i += i + 1 < pattern.Length && pattern[i + 1] == 't' ? 1 : 0;
                continue;
            }

            code.Append(c switch
            {
                '\'' => "\"",
                '\u202F' => " ", // newer language data has it before AM and PM, Windows a space
                'M' or 'H' when !isQuoted => char.ToLowerInvariant(c).ToString(),
                'g' when !isQuoted => string.Empty, // the era
                _ => c.ToString(),
            });
        }

        return code.ToString().Trim();
    }
}
