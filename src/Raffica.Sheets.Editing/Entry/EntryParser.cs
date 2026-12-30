using System.Globalization;
using Raffica.Sheets.Engine.Formats;
using Raffica.Sheets.Engine.Formulas;
using Raffica.Sheets.Engine.Values;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Editing.Entry;

/// <summary>
/// Reads what a user types into a cell. It becomes something else than a text only when the cell then shows exactly what was typed, or the formula bar does:
/// Excel makes 443 of "0443" and a day of "1-2". How Excel reads each form was asked (testdata/sheets-entry).
/// </summary>
public static class EntryParser
{
    /// <summary>The digits that Excel keeps of a number.</summary>
    private const int MaxDigits = 15;

    /// <summary>The words that Sheets shows for these values, in every language.</summary>
    private static readonly Dictionary<string, CellValue> s_words = new(StringComparer.OrdinalIgnoreCase)
    {
        ["TRUE"] = CellValue.Bool(true),
        ["FALSE"] = CellValue.Bool(false),
        ["#NULL!"] = CellValue.Err(CellError.Null),
        ["#DIV/0!"] = CellValue.Err(CellError.Div0),
        ["#VALUE!"] = CellValue.Err(CellError.Value),
        ["#REF!"] = CellValue.Err(CellError.Ref),
        ["#NAME?"] = CellValue.Err(CellError.Name),
        ["#NUM!"] = CellValue.Err(CellError.Num),
        ["#N/A"] = CellValue.Err(CellError.NA),
    };

    /// <summary>The words of German Excel that differ from those of Sheets.</summary>
    private static readonly string[] s_germanWords = ["WAHR", "FALSCH", "#WERT!", "#BEZUG!", "#ZAHL!", "#NV"];

    /// <summary>What a typed text becomes.</summary>
    /// <param name="typed">The text as it was typed. "=" begins a formula, with English names and commas, and an apostrophe says that the rest is a text.</param>
    /// <param name="culture">How numbers and dates are written.</param>
    /// <param name="current">The number format the cell has. Only one with the General form gets another one.</param>
    /// <param name="date1904">Whether the days of the workbook count from 1904.</param>
    public static TypedEntry Parse(string typed, CultureInfo culture, NumberFormat current, bool date1904)
    {
        ArgumentNullException.ThrowIfNull(typed);
        ArgumentNullException.ThrowIfNull(culture);
        ArgumentNullException.ThrowIfNull(current);
        if (typed.Length == 0)
        {
            return new TypedEntry(default, null, null, false);
        }

        if (typed[0] == '\'')
        {
            return Text(typed[1..], false);
        }

        // "=" alone is a text in Excel too.
        if (current.IsText || typed == "=")
        {
            return Text(typed, false);
        }

        if (typed[0] == '=')
        {
            var formula = FormulaText.Read(typed);
            return new TypedEntry(default, formula.Text, null, false) { Problem = formula.Problem };
        }

        if (s_words.TryGetValue(typed, out var word))
        {
            // Only in capitals is it what the cell shows.
            return typed.AsSpan().ContainsAnyInRange('a', 'z') ? Text(typed, true) : new TypedEntry(word, null, null, false);
        }

        if (!Coercion.TryNumber(typed, culture, date1904, out var number))
        {
            return Text(typed, MayBeADate(typed, culture) || IsGermanWord(typed, culture));
        }

        // Also when the last ones are 0: an id is not shown as a number.
        if (DigitsOf(typed).Count > MaxDigits)
        {
            return Text(typed, true);
        }

        var context = new FormatContext(date1904, culture);
        var value = CellValue.Num(number);
        if (Shows(current, value, typed, context) || current.EditText(number, context) == typed)
        {
            return new TypedEntry(value, null, null, false);
        }

        var code = current.IsGeneral ? EntryFormats.For(typed, culture).FirstOrDefault(each => Shows(NumberFormat.Parse(each), value, typed, context)) : null;
        return code is null ? Text(typed, true) : new TypedEntry(value, null, code, false);
    }

    /// <summary>
    /// The number that was typed, for a text that <see cref="Parse"/> kept because a cell would show the number otherwise: 443 for "0443". False for everything that is
    /// not written as a number, a date or a time too, and for one that Excel cannot keep with all its digits.
    /// </summary>
    /// <param name="typed">The text as it was typed.</param>
    /// <param name="culture">How numbers are written.</param>
    /// <param name="number">The number.</param>
    public static bool TryNumber(string typed, CultureInfo culture, out double number)
    {
        ArgumentNullException.ThrowIfNull(typed);
        ArgumentNullException.ThrowIfNull(culture);
        return Coercion.TryQuantity(typed, culture, out number) && DigitsOf(typed).UpToLast <= MaxDigits;
    }

    private static TypedEntry Text(string text, bool isKept) => new(CellValue.Str(text), null, null, isKept);

    /// <summary>Whether a cell shows what was typed, besides the room that a format leaves at the sides.</summary>
    private static bool Shows(NumberFormat format, CellValue value, string typed, in FormatContext context) =>
        format.Format(value, context) is { IsOverflow: false } shown && (shown.FillAt < 0 || shown.FillChar == ' ') && shown.Text.AsSpan().Trim(' ').SequenceEqual(typed);

    /// <summary>The digits a number was typed with from the first that is not 0, and how many of them there are up to the last that is not 0. None for a time, which has its digits in parts.</summary>
    private static (int Count, int UpToLast) DigitsOf(string typed)
    {
        var (digits, last) = (0, 0);
        foreach (var c in typed)
        {
            if (c == ':')
            {
                return default;
            }

            // The exponent does not count. In front of the digits it is a letter of the currency.
            if (c is 'e' or 'E' && digits > 0)
            {
                break;
            }

            digits += char.IsAsciiDigit(c) && (digits > 0 || c != '0') ? 1 : 0;
            last = c is >= '1' and <= '9' ? digits : last;
        }

        return (digits, last);
    }

    private static bool IsGermanWord(string typed, CultureInfo culture) =>
        culture.TwoLetterISOLanguageName == "de" && s_germanWords.Contains(typed, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Whether Excel may make a date of a text that is no number here. The engine asks more widely, so as not to calculate with one: with a second word it is a sentence,
    /// and of two numbers one has to be a month and the other a day or a year, or every range of ports would have a note.
    /// </summary>
    private static bool MayBeADate(string typed, CultureInfo culture)
    {
        if (!Coercion.MayBeADate(typed, culture))
        {
            return false;
        }

        var (words, numbers) = (0, new List<int>());
        for (var at = 0; at < typed.Length;)
        {
            var start = at;
            if (char.IsLetter(typed[at]))
            {
                words++;
                at = EndOf(char.IsLetter);
            }
            else if (char.IsAsciiDigit(typed[at]))
            {
                at = EndOf(char.IsAsciiDigit);
                numbers.Add(int.TryParse(typed.AsSpan(start, at - start), NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : 0);
            }
            else
            {
                at++;
            }

            int EndOf(Func<char, bool> isPart)
            {
                var end = start;
                while (end < typed.Length && isPart(typed[end]))
                {
                    end++;
                }

                return end;
            }
        }

        return words == 1 || (words == 0 && (numbers.Count != 2 || IsMonthWith(numbers[0], numbers[1]) || IsMonthWith(numbers[1], numbers[0])));

        static bool IsMonthWith(int month, int other) => month is >= 1 and <= 12 && other is (>= 1 and <= 99) or >= 1900;
    }
}
