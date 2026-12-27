namespace Raffica.Sheets.Engine.Values;

/// <summary>The date and time of a serial number, as number formats show it and as the date functions give it.</summary>
internal readonly record struct SerialParts(int Year, int Month, int Day, int Weekday, int Hour, int Minute, int Second, int Fraction)
{
    public const int SecondsPerDay = 86400;

    /// <summary>The serial number of the first day after 31 December 9999.</summary>
    public const int EndOfDays = 2958466;

    /// <summary>How many days later the 1904 system begins.</summary>
    public const int Days1904 = 1462;

    /// <summary>29 February 1900, a day there never was: Excel has it for the sake of Lotus 1-2-3.</summary>
    private const int NoDay = 60;

    /// <summary>The day number of <see cref="DateOnly"/> for the serial number 0 before the day there never was; behind it one less.</summary>
    private static readonly int s_firstDay = new DateOnly(1899, 12, 31).DayNumber;

    /// <summary>
    /// The parts of a serial number to which half of the smallest unit shown was added, so that what is cut off rounds it; <paramref name="scale"/> is how
    /// many of those parts a second has. The number is not negative and lies before the end of the days.
    /// </summary>
    public static SerialParts Of(double serial, int scale, bool date1904)
    {
        var day = (int)serial;
        var hours = (serial - day) * 24;
        var hour = (int)hours;
        var minutes = (hours - hour) * 60;
        var minute = (int)minutes;
        var units = (int)((minutes - minute) * 60 * scale);
        day += date1904 ? Days1904 : 0;

        // The serial number 1 is a Sunday in Excel.
        var weekday = (day + 6) % 7;
        var (year, month, date) = day switch
        {
            0 => (1900, 1, 0),
            NoDay => (1900, 2, 29),
            _ => Calendar(day),
        };
        return new SerialParts(year, month, date, weekday, hour, minute, units / scale, units % scale);
    }

    private static (int Year, int Month, int Day) Calendar(int day)
    {
        var (year, month, date) = DateOnly.FromDayNumber(s_firstDay + day - (day > NoDay ? 1 : 0));
        return (year, month, date);
    }
}
