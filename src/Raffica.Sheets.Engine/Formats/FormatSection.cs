namespace Raffica.Sheets.Engine.Formats;

internal enum TokenKind : byte
{
    /// <summary>A character that is shown as it is.</summary>
    Literal,

    /// <summary>A character that is repeated to fill the column.</summary>
    Fill,

    /// <summary>The decimal separator of the culture; the first one of a number is where its decimals begin.</summary>
    Decimal,

    /// <summary>A comma with no digit before it: the thousands separator of the culture as a literal.</summary>
    Group,

    /// <summary>A place for a digit before the decimal separator; the index counts from the ones.</summary>
    Integer,

    /// <summary>A place for a digit behind the decimal separator; the index counts from the tenths.</summary>
    Fraction,

    /// <summary>The E of the scientific form; its character is '+' when a positive exponent shows its sign.</summary>
    Exponent,
    ExponentDigit,

    /// <summary>The General form of the number.</summary>
    General,
    Numerator,
    Slash,
    Denominator,

    /// <summary>The place of a text; a number never stands there.</summary>
    Text,

    // The parts of a date and a time; the index is how many letters the code has for one.
    Year,
    Month,
    Day,
    Hour,

    /// <summary>The hour on a clock with twelve.</summary>
    HourOfHalf,
    Minute,
    Second,

    /// <summary>The decimals of the seconds, behind the decimal separator; the index is their number.</summary>
    SecondFraction,

    /// <summary>AM or PM, by the language of the section.</summary>
    HalfOfDay,

    /// <summary>The letter for before noon (A/P without a language), as the code writes it; a token for the afternoon follows.</summary>
    Morning,
    Afternoon,

    /// <summary>The hours, minutes or seconds passed since the serial number 0; the character is the unit.</summary>
    Elapsed,
    DateSeparator,
    TimeSeparator,
}

internal readonly record struct FormatToken(TokenKind Kind, char Character, int Index = 0);

internal enum SectionShape : byte
{
    Literal,
    Number,
    Scientific,
    Fraction,
    General,
    Date,
    Text,
}

internal enum ConditionOperator : byte
{
    Less,
    LessOrEqual,
    Greater,
    GreaterOrEqual,
    Equal,
    NotEqual,
}

internal readonly record struct FormatCondition(ConditionOperator Operator, double Operand)
{
    /// <summary>Whether only negative numbers meet it.</summary>
    public bool IsForNegatives => Operator switch
    {
        ConditionOperator.Less => Operand <= 0,
        ConditionOperator.LessOrEqual or ConditionOperator.Equal => Operand < 0,
        _ => false,
    };

    /// <summary>Whether Excel takes the section behind it, which has no condition of its own, for the one of the negative numbers.</summary>
    public bool LeavesNegatives => Operator switch
    {
        ConditionOperator.Greater or ConditionOperator.GreaterOrEqual => Operand <= 0,
        ConditionOperator.Less or ConditionOperator.LessOrEqual or ConditionOperator.NotEqual => Operand < 0,
        _ => false,
    };

    public bool Matches(double value) => Operator switch
    {
        ConditionOperator.Less => value < Operand,
        ConditionOperator.LessOrEqual => value <= Operand,
        ConditionOperator.Greater => value > Operand,
        ConditionOperator.GreaterOrEqual => value >= Operand,
        ConditionOperator.Equal => value == Operand,
        _ => value != Operand,
    };
}

/// <summary>One of the up to four parts of a format, read into tokens in the order they are shown.</summary>
internal sealed class FormatSection
{
    /// <summary>The General form alone.</summary>
    public static FormatSection General { get; } = new() { Shape = SectionShape.General, Tokens = [new(TokenKind.General, '\0')] };

    public required SectionShape Shape { get; init; }

    public required FormatToken[] Tokens { get; init; }

    public uint? Color { get; init; }

    public FormatCondition? Condition { get; init; }

    /// <summary>
    /// What the section takes in Excel (<see cref="SectionSize"/>); 0 only when nothing at all is written for it, and
    /// <see cref="SectionSize.Unknown"/> for a date.
    /// </summary>
    public int Size { get; set; }

    /// <summary>The places for digits before the decimal separator.</summary>
    public int Integers { get; init; }

    /// <summary>The places for digits behind the decimal separator.</summary>
    public int Decimals { get; init; }

    public bool HasThousands { get; init; }

    /// <summary>The power of ten the number is multiplied with: two for each percent sign, minus three for each scaling comma.</summary>
    public int Scale { get; init; }

    /// <summary>Whether a percent sign is one that counts in <see cref="Scale"/> and not a character that is only shown.</summary>
    public bool HasPercent { get; init; }

    /// <summary>The places of a fraction, or null.</summary>
    public FractionForm? Fraction { get; init; }

    /// <summary>How a date is shown, or null.</summary>
    public DateForm? Date { get; init; }

    /// <summary>Whether a date shows its day, its month or its year.</summary>
    public bool ShowsDay => Date is { System: SystemForm.LongDate } || Array.Exists(Tokens, t => t.Kind is TokenKind.Year or TokenKind.Month or TokenKind.Day);

    /// <summary>Whether a date shows a part of its time, or the time passed.</summary>
    public bool ShowsTime => Date is { System: SystemForm.Time } || Array.Exists(Tokens, t => t.Kind is TokenKind.Hour or TokenKind.HourOfHalf or TokenKind.Minute
        or TokenKind.Second or TokenKind.SecondFraction or TokenKind.HalfOfDay or TokenKind.Morning or TokenKind.Afternoon or TokenKind.Elapsed);

    /// <summary>Whether it is the hours passed with the minutes and nothing else, as [h]:mm.</summary>
    public bool IsHoursAndMinutes => Tokens is [{ Kind: TokenKind.Elapsed, Character: 'h' }, { Kind: TokenKind.TimeSeparator }, { Kind: TokenKind.Minute }];
}

/// <summary>A fraction in the tokens of a section: the numerator begins at <paramref name="Start"/> and the denominator ends at <paramref name="End"/>.
/// <paramref name="KeepsGap"/>: what stands before the numerator leaves its room when there is no whole number, because the place on one side of it is a "?".
/// <paramref name="KeepsRoom"/>: the fraction leaves its room when there is no rest.</summary>
internal sealed record FractionForm(
    int IntegerEnd,
    int Start,
    int End,
    int NumeratorDigits,
    int DenominatorDigits,
    int FixedDenominator,
    bool NumeratorHasZero,
    bool KeepsGap,
    bool KeepsRoom);

/// <summary>The date and time forms of the system, which stand for a whole section.</summary>
internal enum SystemForm : byte
{
    None,
    LongDate,
    Time,
}

/// <summary>What the tokens of a date do not say.</summary>
/// <param name="Names">The names of the language the code asks for; null for those of the culture.</param>
/// <param name="System">Whether the form is that of the system and the tokens do not count.</param>
/// <param name="Decimals">The most decimals of a second in the section: the time is rounded to them.</param>
/// <param name="IsElapsedOnly">Whether there is nothing but the time passed, which may be negative and has no last day.</param>
internal sealed record DateForm(DateNames? Names, SystemForm System, int Decimals, bool IsElapsedOnly);
