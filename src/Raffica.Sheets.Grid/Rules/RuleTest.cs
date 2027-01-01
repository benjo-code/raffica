using System.Globalization;
using Raffica.Sheets.Engine.Values;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Grid;

/// <summary>What a rule asks of the value of a cell. Two tests that are equal ask the same.</summary>
internal abstract record RuleTest
{
    /// <summary>Whether the test works on texts, which can be long, so that its answers are worth keeping.</summary>
    public virtual bool ReadsText => false;

    public abstract bool Matches(in CellValue value, CultureInfo culture);

    /// <summary>About how many characters are looked at for a text of a length.</summary>
    public virtual long CostOf(int length) => ReadsText ? length : 0;
}

/// <summary>A rule that the engine answers for each cell (<see cref="RuleAnswers"/>), by its number.</summary>
internal sealed record AskedTest(int Number) : RuleTest
{
    public override bool Matches(in CellValue value, CultureInfo culture) => throw new InvalidOperationException("The value alone does not say it.");
}

/// <summary>A rule that Excel applies to no cell.</summary>
internal sealed record NeverTest : RuleTest
{
    public override bool Matches(in CellValue value, CultureInfo culture) => false;
}

internal enum Comparison
{
    Equal,
    NotEqual,
    Greater,
    GreaterOrEqual,
    Less,
    LessOrEqual,
}

internal sealed record CompareTest(Comparison Comparison, Operand Operand) : RuleTest
{
    public override bool ReadsText => Operand.Kind == CellKind.Text;

    public override bool Matches(in CellValue value, CultureInfo culture) => Operand.Compare(value, culture) is { } order && Comparison switch
    {
        Comparison.Equal => order == 0,
        Comparison.NotEqual => order != 0,
        Comparison.Greater => order > 0,
        Comparison.GreaterOrEqual => order >= 0,
        Comparison.Less => order < 0,
        _ => order <= 0,
    };
}

/// <summary>Whether a value lies between two constants, both inside, or outside of them.</summary>
internal sealed record BetweenTest(Operand Low, Operand High, bool Outside) : RuleTest
{
    /// <summary>The test of two operands in any order.</summary>
    public static BetweenTest Of(Operand first, Operand second, bool outside, CultureInfo culture) =>
        first.Compare(second.ToValue(), culture) >= 0 ? new BetweenTest(first, second, outside) : new BetweenTest(second, first, outside);

    public override bool ReadsText => Low.Kind == CellKind.Text || High.Kind == CellKind.Text;

    public override bool Matches(in CellValue value, CultureInfo culture) =>
        value.Kind != CellKind.Error && (Low.Compare(value, culture) >= 0 && High.Compare(value, culture) <= 0) != Outside;
}

/// <summary>Whether the text of a value holds a text, which may have wildcards.</summary>
internal sealed record ContainsTest(string Text, bool Negated) : RuleTest
{
    private readonly TextPattern _pattern = TextPattern.Parse(Text, keepsTilde: false);

    public override bool ReadsText => true;

    // An error holds no text.
    public override bool Matches(in CellValue value, CultureInfo culture) => (ExcelText.Of(value, culture) is { } text && _pattern.IsIn(text)) != Negated;

    public override long CostOf(int length) => _pattern.CostOf(length);

    public bool Equals(ContainsTest? other) => other is not null && Text == other.Text && Negated == other.Negated;

    public override int GetHashCode() => HashCode.Combine(Text, Negated);
}

/// <summary>Whether the first or last characters of the text of a value are a text.</summary>
internal sealed record EdgeTest(string Text, int Length, bool AtEnd) : RuleTest
{
    public override bool ReadsText => true;

    public override bool Matches(in CellValue value, CultureInfo culture)
    {
        if (ExcelText.Of(value, culture) is not { } text)
        {
            return false;
        }

        var length = Math.Min(Length, text.Length);
        return ExcelText.AreEqual(AtEnd ? text[^length..] : text[..length], Text);
    }

    public override long CostOf(int length) => Math.Min(Length, length);
}

/// <summary>Whether a cell shows nothing: it is empty or has only spaces. An error is no blank.</summary>
internal sealed record BlankTest(bool Negated) : RuleTest
{
    public override bool Matches(in CellValue value, CultureInfo culture) => value.Kind switch
    {
        CellKind.Empty => !Negated,
        CellKind.Text => value.Text.AsSpan().ContainsAnyExcept(' ') == Negated,
        _ => Negated,
    };
}

internal sealed record ErrorTest(bool Negated) : RuleTest
{
    public override bool Matches(in CellValue value, CultureInfo culture) => (value.Kind == CellKind.Error) != Negated;
}

/// <summary>Whether a value is a date from one day to another, both inside, given as serial numbers.</summary>
internal sealed record PeriodTest(double First, double Last, bool Date1904) : RuleTest
{
    public override bool Matches(in CellValue value, CultureInfo culture)
    {
        double number;
        switch (value.Kind)
        {
            case CellKind.Number:
                number = value.Number;
                break;
            case CellKind.Text when ExcelNumbers.TryRead(value.Text ?? string.Empty, culture, Date1904, out var read):
                number = read;
                break;
            default:
                return false;
        }

        return Math.Floor(number) >= First && Math.Floor(number) <= Last;
    }

    /// <summary>The days that a time period of a file means on a day, null for an unknown one. A week begins on Sunday.</summary>
    public static PeriodTest? Of(string? period, DateOnly today, bool date1904)
    {
        // Far enough from both ends of the calendar for every period.
        if (today.Year is < 1900 or > 9990)
        {
            return null;
        }

        var sunday = today.AddDays(-(int)today.DayOfWeek);
        var month = new DateOnly(today.Year, today.Month, 1);
        return period switch
        {
            "today" => Days(today, today),
            "yesterday" => Days(today.AddDays(-1), today.AddDays(-1)),
            "tomorrow" => Days(today.AddDays(1), today.AddDays(1)),
            "last7Days" => Days(today.AddDays(-6), today),
            "lastWeek" => Days(sunday.AddDays(-7), sunday.AddDays(-1)),
            "thisWeek" => Days(sunday, sunday.AddDays(6)),
            "nextWeek" => Days(sunday.AddDays(7), sunday.AddDays(13)),
            "lastMonth" => Days(month.AddMonths(-1), month.AddDays(-1)),
            "thisMonth" => Days(month, month.AddMonths(1).AddDays(-1)),
            "nextMonth" => Days(month.AddMonths(1), month.AddMonths(2).AddDays(-1)),
            _ => null,
        };

        PeriodTest Days(DateOnly first, DateOnly last) => new(ExcelNumbers.SerialOf(first, date1904), ExcelNumbers.SerialOf(last, date1904), date1904);
    }
}

/// <summary>Whether a number is at least or at most another one. Only numbers count.</summary>
internal sealed record NumberTest(double Limit, bool Below, bool Inclusive) : RuleTest
{
    public override bool Matches(in CellValue value, CultureInfo culture)
    {
        if (value.Kind != CellKind.Number)
        {
            return false;
        }

        var order = ExcelNumbers.Compare(value.Number, Limit);
        return order == 0 ? Inclusive : order < 0 == Below;
    }
}
