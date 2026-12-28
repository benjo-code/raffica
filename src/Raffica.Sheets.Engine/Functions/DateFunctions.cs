using Raffica.Sheets.Engine.Calculation;
using Raffica.Sheets.Engine.Formulas;
using Raffica.Sheets.Engine.Values;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Engine.Functions;

// Read from Excel (testdata/sheets-functions). A date is a serial number of the date system of the workbook.
internal static class DateFunctions
{
    /// <summary>A month beyond these is no date.</summary>
    private const int FirstMonth = -32_767;

    private const int LastMonth = 32_766;

    public static FormulaValue Now(EvaluationContext context, ReadOnlySpan<Node> arguments)
    {
        var now = context.Now;
        var day = ExcelNumbers.SerialOf(DateOnly.FromDateTime(now), context.Date1904);
        return FormulaValue.Of(EvaluationContext.Number(day + now.TimeOfDay.TotalDays));
    }

    public static FormulaValue Today(EvaluationContext context, ReadOnlySpan<Node> arguments) =>
        FormulaValue.Of(EvaluationContext.Number(ExcelNumbers.SerialOf(DateOnly.FromDateTime(context.Now), context.Date1904)));

    public static FormulaValue Year(EvaluationContext context, ReadOnlySpan<Node> arguments) => Part(context, arguments, static parts => parts.Year);

    public static FormulaValue Month(EvaluationContext context, ReadOnlySpan<Node> arguments) => Part(context, arguments, static parts => parts.Month);

    public static FormulaValue Day(EvaluationContext context, ReadOnlySpan<Node> arguments) => Part(context, arguments, static parts => parts.Day);

    public static FormulaValue Hour(EvaluationContext context, ReadOnlySpan<Node> arguments) => Part(context, arguments, static parts => parts.Hour);

    public static FormulaValue Minute(EvaluationContext context, ReadOnlySpan<Node> arguments) => Part(context, arguments, static parts => parts.Minute);

    public static FormulaValue Second(EvaluationContext context, ReadOnlySpan<Node> arguments) => Part(context, arguments, static parts => parts.Second);

    public static FormulaValue Date(EvaluationContext context, ReadOnlySpan<Node> arguments) => context.Lift(
        arguments,
        static (context, values) =>
        {
            Span<double> numbers = stackalloc double[3];
            for (var i = 0; i < numbers.Length; i++)
            {
                if (context.ToNumber(values[i], out var number) is var error and not CellError.None)
                {
                    return CellValue.Err(error);
                }

                numbers[i] = WholeNumber.Of(number);
            }

            return SerialOf(numbers[0], numbers[1], numbers[2], context.Date1904) is { } serial
                ? CellValue.Num(serial)
                : CellValue.Err(CellError.Num);
        });

    // Months and days beyond their ends go on into the next or the one before; a day beyond what 16 bits hold counts as the largest they do.
    private static double? SerialOf(double year, double month, double day, bool date1904)
    {
        if (year is < 0 or >= 10_000 || month is < FirstMonth or > LastMonth)
        {
            return null;
        }

        var days = day is < short.MinValue or > short.MaxValue ? short.MaxValue : (int)day;
        var months = (((int)year + (year < 1900 ? 1900 : 0)) * 12) + (int)month - 1;
        if (months < 1900 * 12 || months >= 10_000 * 12)
        {
            return null;
        }

        var first = new DateOnly(months / 12, (months % 12) + 1, 1);
        // Excel counts a 29 February 1900, which never was: the days before it are one earlier than the calendar says.
        var serial = ExcelNumbers.SerialOf(first, date1904: false) - (first is { Year: 1900, Month: < 3 } ? 1 : 0) + days - 1
            - (date1904 ? SerialParts.Days1904 : 0);
        return serial < 0 || serial >= SerialParts.EndOfDays - (date1904 ? SerialParts.Days1904 : 0) ? null : serial;
    }

    // Half a second is added first, as where a number format shows a date: what is nearer to the next second is in it.
    private static FormulaValue Part(EvaluationContext context, ReadOnlySpan<Node> arguments, Func<SerialParts, int> part) => context.Lift(
        arguments,
        (context, values) =>
        {
            if (context.ToNumber(values[0], out var number) is var error and not CellError.None)
            {
                return CellValue.Err(error);
            }

            var serial = number + (0.5 / SerialParts.SecondsPerDay);
            var end = SerialParts.EndOfDays - (context.Date1904 ? SerialParts.Days1904 : 0);
            return number < 0 || serial >= end
                ? CellValue.Err(CellError.Num)
                : CellValue.Num(part(SerialParts.Of(serial, 1, context.Date1904)));
        });
}
