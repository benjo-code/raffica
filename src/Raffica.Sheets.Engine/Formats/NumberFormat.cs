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

/// <summary>What a number is shown as.</summary>
public enum NumberKind
{
    Number,

    /// <summary>A date, a time or a time passed.</summary>
    Date,
    Percentage,
}

/// <summary>A number format in the form a file holds it. It is read once and may be used from several threads.</summary>
public sealed class NumberFormat
{
    internal const string OverflowText = "####";

    private static readonly NumberFormat s_hours = Parse("[h]:mm:ss");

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

    /// <summary>Whether a section of the code shows a date or a time. For one number ask <see cref="KindOf(double)"/>.</summary>
    public bool IsDate { get; }

    /// <summary>Whether a section of the code shows a day, a month or a year.</summary>
    internal bool ShowsDay => Array.Exists(_numbers, section => section.ShowsDay);

    /// <summary>Whether a section of the code shows a part of the time.</summary>
    internal bool ShowsTime => Array.Exists(_numbers, section => section.ShowsTime);

    /// <summary>Whether the code has a section for texts only, as "@". Excel then lays out a number like a text.</summary>
    public bool IsText => _numbers.Length == 0 && _text is not null;

    /// <summary>Whether the code is the General form and nothing else, which leaves the form to the number.</summary>
    internal bool IsGeneral => _numbers is [{ Shape: SectionShape.General, Tokens.Length: 1, Color: null, Condition: null }] && _text is null;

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

    /// <summary>What a number is shown as. The sections of a format can differ in it, and only the one that shows the number counts.</summary>
    public NumberKind KindOf(double value) => !double.IsFinite(value) ? NumberKind.Number : KindOf(SectionOf(value).Section);

    /// <summary>
    /// A number as it is typed, whatever the format rounds or leaves out: with up to 15 digits, with a percent sign for a percentage, and for a date in the short form
    /// of the culture. The time stands there when the number or the format has one, the day when the number has one or the format shows it.
    /// </summary>
    public string EditText(double value, in FormatContext context)
    {
        if (!double.IsFinite(value))
        {
            return OverflowText;
        }

        var section = SectionOf(value).Section;
        var kind = KindOf(section);
        return kind == NumberKind.Date && EditForm.OfDate(value, section!.ShowsDay, section.ShowsTime, context) is { } date ? date
            : EditForm.OfNumber(value, kind == NumberKind.Percentage, context.Culture.NumberFormat.NumberDecimalSeparator);
    }

    /// <summary>
    /// A number that was calculated from cells, as this format of one of them writes it. In the General form when the format cannot show it or would say nothing of its
    /// size. A time without a day is written as the hours passed with their minutes and seconds, as in the status bar of Excel.
    /// </summary>
    public string FigureText(double value, in FormatContext context)
    {
        var number = CellValue.Num(value);
        if (double.IsFinite(value) && SectionOf(value) is { Section: { Shape: not SectionShape.Literal } section, HasSign: var hasSign })
        {
            var format = section is { Shape: SectionShape.Date, ShowsDay: false } ? s_hours : this;
            if (format.Format(number, context) is { IsOverflow: false } shown && shown.Text.Trim() is { Length: > 0 } text)
            {
                return value < 0 && !hasSign && !text.StartsWith('-') && HidesSign(section, text, -value) ? "-" + text : text;
            }
        }

        return General.Format(number, context).Text;
    }

    /// <summary>
    /// Whether nothing in the text of a negative number says that it is one: its section has no word that the one of its size lacks, a bracket or a minus among them,
    /// so that only a colour, the number of digits or a missing word tells the two apart. A number that is shown as zero has no sign.
    /// </summary>
    private bool HidesSign(FormatSection section, string text, double size)
    {
        // A digit can be one of a word too, as in m2.
        if (NumberRenderer.ShowsZero(section, size) || !text.AsSpan().ContainsAnyInRange('1', '9'))
        {
            return false;
        }

        var other = SectionOf(size).Section;
        return !Words(section).Except(other is null ? [] : Words(other)).Any();

        static string[] Words(FormatSection section) =>
            string.Concat(section.Tokens.Select(t => t.Kind == TokenKind.Literal && t.Character != '%' && !char.IsWhiteSpace(t.Character) ? t.Character : ' '))
                .Split(' ', StringSplitOptions.RemoveEmptyEntries);
    }

    private static NumberKind KindOf(FormatSection? section) =>
        section is { Shape: SectionShape.Date } ? NumberKind.Date : section is { HasPercent: true } ? NumberKind.Percentage : NumberKind.Number;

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
        var (section, isNegative, hasSign) = SectionOf(value);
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

    /// <summary>The section that shows a finite number, null for none, and whether the number is a negative one there and has its sign.</summary>
    private (FormatSection? Section, bool IsNegative, bool HasSign) SectionOf(double value)
    {
        var (section, signed) = Choose(value);
        var isNegative = value < 0;
        if (signed && isNegative && section is not null && NumberRenderer.ShowsZero(section, -value))
        {
            // There is no -0: Excel then asks for the section of the number without its sign, even if that has the places for it to be no
            // zero there ([>0.2]0.00;0 shows -0.3 as 0.30).
            return (Choose(-value).Section, false, false);
        }

        return (section, isNegative, signed && isNegative);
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
