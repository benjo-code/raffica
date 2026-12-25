using System.Globalization;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Engine.Formats;

/// <summary>
/// What the text of a value depends on besides its format. <paramref name="GeneralWidth"/> is the room of the General form in characters:
/// 11, the default, or more is its widest form, whose sign Excel does not count; with less the sign counts too.
/// </summary>
public readonly record struct FormatContext(bool Date1904, CultureInfo Culture, int GeneralWidth = 11);

/// <summary>
/// The text of a value. <paramref name="Color"/> (0xAARRGGBB) is the colour the format asks for. <paramref name="FillAt"/> is the index in
/// <paramref name="Text"/> where <paramref name="FillChar"/> is repeated to fill the column, -1 for none. <paramref name="IsOverflow"/>:
/// the value cannot be shown and only "####" can stand for it.
/// </summary>
public readonly record struct FormattedValue(string Text, uint? Color, int FillAt, char FillChar, bool IsOverflow);

/// <summary>A number format in the form a file holds it. It is read once and may be used from several threads.</summary>
public sealed class NumberFormat
{
    internal const string OverflowText = "####";

    private readonly FormatSection[] _numbers;

    /// <summary>The section for texts and logical values; null shows them as they are, in the colour of <see cref="_plainColor"/>.</summary>
    private readonly FormatSection? _text;
    private readonly uint? _plainColor;

    /// <summary>
    /// Whether the only section stands alone: a number its condition does not take cannot be shown, instead of in the General form, and a
    /// negative one always has its sign.
    /// </summary>
    private readonly bool _isExclusive;

    /// <summary>An unsupported code when there are no sections.</summary>
    internal NumberFormat(FormatSection[]? numbers, FormatSection? text, uint? plainColor, bool isExclusive, bool isDate)
    {
        _numbers = numbers ?? [];
        _text = numbers is null ? null : text;
        _plainColor = numbers is null ? null : plainColor;
        _isExclusive = isExclusive;
        IsSupported = numbers is not null;
        IsDate = isDate;
    }

    public static NumberFormat General { get; } = Parse("General");

    /// <summary>False for a code that cannot be shown as Excel shows it; it behaves as <see cref="General"/>.</summary>
    public bool IsSupported { get; }

    /// <summary>Whether the code shows a date or a time.</summary>
    public bool IsDate { get; }

    /// <summary>Whether the code shows a number as a percentage.</summary>
    public bool IsPercent => Array.Exists(_numbers, s => s.HasPercent);

    /// <summary>Whether the code has a section for texts only, as "@". Excel then lays out a number like a text.</summary>
    public bool IsText => _numbers.Length == 0 && _text is not null;

    /// <summary>Reads a code and never throws: one that is unsupported or broken behaves as <see cref="General"/>.</summary>
    public static NumberFormat Parse(string code)
    {
        ArgumentNullException.ThrowIfNull(code);
        return FormatParser.Parse(code);
    }

    public FormattedValue Format(in CellValue value, in FormatContext context) => value.Kind switch
    {
        CellKind.Number => FormatNumber(value.Number, context),
        CellKind.Text => FormatText(value.Text ?? string.Empty),
        CellKind.Bool => FormatText(value.Number != 0 ? "TRUE" : "FALSE"),
        CellKind.Error => Plain(TextOf(value.Error)),
        _ => Plain(string.Empty),
    };

    /// <summary>
    /// A number as it is typed, whatever the format rounds or leaves out: with up to 15 digits, with a percent sign for a percentage, and for a date in the short form
    /// of the culture with the time when it has one.
    /// </summary>
    public string EditText(double value, in FormatContext context) =>
        !double.IsFinite(value) ? OverflowText
        : IsDate && EditForm.OfDate(value, context) is { } date ? date
        : EditForm.OfNumber(value, IsPercent, context.Culture.NumberFormat.NumberDecimalSeparator);

    private static FormattedValue Plain(string text) => new(text, null, -1, '\0', false);

    private FormattedValue FormatText(string text) =>
        _text is null ? Plain(text) with { Color = _plainColor } : TextSection.Render(_text, text);

    private static string TextOf(CellError error) => error switch
    {
        CellError.Null => "#NULL!",
        CellError.Div0 => "#DIV/0!",
        CellError.Value => "#VALUE!",
        CellError.Ref => "#REF!",
        CellError.Name => "#NAME?",
        CellError.Num => "#NUM!",
        CellError.NA => "#N/A",
        CellError.Spill => "#SPILL!",
        CellError.Calc => "#CALC!",
        _ => string.Empty,
    };

    private FormattedValue FormatNumber(double value, in FormatContext context)
    {
        if (!double.IsFinite(value))
        {
            return Plain(OverflowText) with { IsOverflow = true };
        }

        var size = Math.Abs(value);
        var isNegative = value < 0;
        var (section, signed) = Choose(value);
        var hasSign = signed && isNegative;
        if (hasSign && section is not null && NumberRenderer.ShowsZero(section, size))
        {
            // There is no -0: Excel then asks for the section of the number without its sign, even if that has the places for it to be no
            // zero there ([>0.2]0.00;0 shows -0.3 as 0.30).
            section = Choose(size).Section;
            hasSign = isNegative = false;
        }

        if (section is not null && NumberRenderer.IsUncertain(section, size))
        {
            return NumberRenderer.Render(FormatSection.General, size, value < 0, context) with { Color = section.Color };
        }

        return section switch
        {
            null => Plain(OverflowText) with { IsOverflow = true },
            { Shape: SectionShape.Date } => DateRenderer.Render(section, size, isNegative, hasSign, context),
            _ => NumberRenderer.Render(section, size, hasSign, context),
        };
    }

    /// <summary>
    /// The section for a number and whether a negative one shows its sign there; no section when none takes the number. Excel leaves the
    /// sign out where a section is for negative numbers. What it takes for one was read from its answers (testdata/sheets-formats).
    /// </summary>
    private (FormatSection? Section, bool Signed) Choose(double value)
    {
        if (_numbers.Length == 0)
        {
            return (FormatSection.General, true);
        }

        var first = _numbers[0];
        if (_numbers.Length == 1)
        {
            if (first.Condition is not { } only)
            {
                return (first, true);
            }

            return only.Matches(value) ? (first, _isExclusive || !only.IsForNegatives)
                : _isExclusive ? (null, false)
                : (FormatSection.General, !only.LeavesNegatives);
        }

        var second = _numbers[1];
        var three = _numbers.Length > 2;
        var firstTakes = first.Condition
            ?? new FormatCondition(three || second.Condition is not null ? ConditionOperator.Greater : ConditionOperator.GreaterOrEqual, 0);
        if (firstTakes.Matches(value))
        {
            return (first, !firstTakes.IsForNegatives);
        }

        if (!three && second.Condition is null)
        {
            return (second, !firstTakes.LeavesNegatives);
        }

        var secondTakes = second.Condition ?? new FormatCondition(ConditionOperator.Less, 0);
        if (secondTakes.Matches(value))
        {
            if (second.Condition is not null && first.Size == 0)
            {
                // Excel shows no number in a section with a condition behind an empty one.
                return (null, false);
            }

            return (second, !secondTakes.IsForNegatives);
        }

        return three ? (_numbers[2], true) : (null, false);
    }
}
