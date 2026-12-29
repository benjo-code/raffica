using System.Globalization;
using Raffica.Sheets.Editing.Entry;
using Raffica.Sheets.Engine.Formats;
using Raffica.Sheets.Engine.Values;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Editing.Fill;

/// <summary>What the number format of a cell shows of a date.</summary>
[Flags]
internal enum SeriesFormat
{
    None = 0,
    Day = 1,
    Time = 2,

    /// <summary>A month and a year only: such a date goes on by months.</summary>
    Month = 4,
}

/// <summary>A cell that a fill begins with.</summary>
internal readonly record struct SeriesCell(CellValue Value, bool HasFormula, SeriesFormat Format)
{
    public static SeriesFormat FormatOf(StyleTable styles, int style, CultureInfo culture)
    {
        var format = EntryStyles.FormatOf(styles, style, culture);
        return !format.IsDate ? SeriesFormat.None
            : (format.ShowsDay ? SeriesFormat.Day : SeriesFormat.None) | (format.ShowsTime ? SeriesFormat.Time : SeriesFormat.None)
                | (EntryStyles.CodeOf(styles, style, culture) is "mmm-yy" or "mmm yyyy" ? SeriesFormat.Month : SeriesFormat.None);
    }
}

/// <summary>
/// Continues the cells of a column or a row as the fill handle of Excel does (probed, testdata/sheets-series): numbers, dates, times, names of days and months, quarters
/// and texts with a number. Cells of one kind that follow each other are continued together, each group on its own, and what is no series is copied. A cell that has no
/// other to go on with is copied too when it belongs to cells beside it: the heads "Q1", "Q2" of two columns are none of a column.
/// </summary>
internal sealed class SeriesFill
{
    private const double LastDay = SerialParts.EndOfDays - 1;

    // Times that are so close to each other are the same.
    private const double HalfASecond = 0.5 / SerialParts.SecondsPerDay;

    private readonly SeriesCell[] _cells;
    private readonly Group?[] _groups;
    private readonly int[] _ranks;
    private readonly int _firstDay;

    /// <param name="cells">The cells of a column from the top, or of a row from the left.</param>
    /// <param name="germanFirst">Whether a name that is one in both languages, such as Jan, is a German one.</param>
    /// <param name="date1904">Whether the days are counted from 1904.</param>
    /// <param name="isOnly">Whether no column or row beside this one is filled: one number is a series only beside something else, if that is an empty cell.</param>
    /// <param name="belongsAcross">Whether a cell and some beside it are of one kind (<see cref="Together"/>).</param>
    public SeriesFill(IReadOnlyList<SeriesCell> cells, bool germanFirst, bool date1904, bool isOnly = true, Func<int, bool>? belongsAcross = null)
    {
        (_cells, _groups, _ranks) = ([.. cells], new Group?[cells.Count], new int[cells.Count]);
        _firstDay = date1904 ? SerialParts.Days1904 : 0;
        for (var i = 0; i < _cells.Length;)
        {
            var (sort, places, readings) = GroupFrom(_cells, i, germanFirst);
            if (places.Count > 1 || (places.Count == 1 && !(sort == CellSort.Number && _cells.Length == 1 && isOnly) && belongsAcross?.Invoke(i) != true))
            {
                Continue(sort, places, readings);
            }

            i = places.Count == 0 ? i + 1 : places[^1] + 1;
        }
    }

    private enum CellSort
    {
        None,
        Empty,
        Number,
        Date,
        Time,
        Text,
    }

    /// <summary>The cell that belongs at a place, 0 for the first one that is there and negative before it.</summary>
    /// <param name="place">The place.</param>
    /// <returns>The cell to copy, and the value that it gets instead of its own; null when it keeps that.</returns>
    public (int Source, CellValue? Value) At(long place)
    {
        var rounds = Math.DivRem(place, _cells.Length, out var rest);
        var (round, source) = rest < 0 ? (rounds - 1, (int)rest + _cells.Length) : (rounds, (int)rest);
        return (source, _groups[source] is not { } group || (_cells[source].Value.Kind == CellKind.Empty && !group.FillsGaps) ? null
            : group.At(group.IsEven ? (round * group.Count) + _ranks[source] : (round * group.Length) + source - group.First));
    }

    private static CellSort SortOf(in SeriesCell cell) => cell.HasFormula ? CellSort.None : cell.Value.Kind switch
    {
        CellKind.Empty => CellSort.Empty,
        CellKind.Text => CellSort.Text,
        CellKind.Number when cell.Value.Number >= 0 && cell.Format.HasFlag(SeriesFormat.Day) => CellSort.Date,
        CellKind.Number when cell.Value.Number >= 0 && cell.Format.HasFlag(SeriesFormat.Time) => CellSort.Time,
        CellKind.Number => CellSort.Number,
        _ => CellSort.None,
    };

    /// <summary>Which of some cells that follow each other are of one kind with another one, so that they would go on together.</summary>
    public static IEnumerable<int> Together(IReadOnlyList<SeriesCell> cells, bool germanFirst)
    {
        for (var i = 0; i < cells.Count;)
        {
            var places = GroupFrom(cells, i, germanFirst).Places;
            foreach (var place in places.Count > 1 ? places : [])
            {
                yield return place;
            }

            i = places.Count == 0 ? i + 1 : places[^1] + 1;
        }
    }

    /// <summary>The cells that go on together from a place on: of one kind, with nothing but empty ones between them. None when the first of them is no series.</summary>
    private static (CellSort Sort, List<int> Places, List<List<SeriesReading>>? Readings) GroupFrom(IReadOnlyList<SeriesCell> cells, int first, bool germanFirst)
    {
        var sort = SortOf(cells[first]);
        var readings = sort == CellSort.Text ? SeriesText.Read(cells[first].Value.Text!, germanFirst).ConvertAll(way => (List<SeriesReading>)[way]) : null;
        if (sort is CellSort.None or CellSort.Empty || readings?.Count == 0)
        {
            return (sort, [], null);
        }

        List<int> places = [first];
        for (var i = first + 1; i < cells.Count; i++)
        {
            var next = SortOf(cells[i]);
            if (next == CellSort.Empty)
            {
                continue;
            }

            if (next != sort || (readings is not null && !TryJoin(readings, SeriesText.Read(cells[i].Value.Text!, germanFirst))))
            {
                break;
            }

            places.Add(i);
        }

        return (sort, places, readings);
    }

    private void Continue(CellSort sort, List<int> places, List<List<SeriesReading>>? readings)
    {
        var (first, length) = (places[0], places[^1] - places[0] + 1);

        // Cells with the same gaps between them go on without regard to these.
        var isEven = places.Count < 3 || !places.Zip(places.Skip(1), (a, b) => b - a).Distinct().Skip(1).Any();
        long[] at = [.. places.Select((place, rank) => isEven ? rank : (long)place - first)];
        var (line, fillsGaps) = sort switch
        {
            CellSort.Number => NumberLine(at, [.. places.Select(place => _cells[place].Value.Number)]),
            CellSort.Date => (DateLine(at, places), false),
            CellSort.Time => (TimeLine(at, [.. places.Select(place => _cells[place].Value.Number)]), false),
            _ => (TextLine(at, readings![0]), false),
        };
        if (line is not null)
        {
            var group = new Group(first, length, places.Count, isEven, fillsGaps, line);
            Array.Fill(_groups, group, first, length);
            for (var rank = 0; rank < places.Count; rank++)
            {
                _ranks[places[rank]] = rank;
            }
        }
    }

    /// <summary>Goes on with the ways that the texts so far and the next one have in common. False without one: then the next text begins a new series.</summary>
    private static bool TryJoin(List<List<SeriesReading>> readings, List<SeriesReading> next)
    {
        var same = readings.ConvertAll(way => next.Find(each => each.Key == way[0].Key));
        if (same.TrueForAll(each => each is null))
        {
            return false;
        }

        for (var i = readings.Count - 1; i >= 0; i--)
        {
            if (same[i] is { } reading)
            {
                readings[i].Add(reading);
            }
            else
            {
                readings.RemoveAt(i);
            }
        }

        return true;
    }

    /// <summary>The line through numbers: the one closest to all of them when they do not lie on one, and then gaps are filled too.</summary>
    private static (Func<long, CellValue?> Line, bool FillsGaps) NumberLine(long[] at, double[] numbers)
    {
        if (numbers.Length == 1)
        {
            return (x => Finite(numbers[0] + x), false);
        }

        var step = (numbers[1] - numbers[0]) / (at[1] - at[0]);
        if (Enumerable.Range(2, numbers.Length - 2).All(i => ExcelNumbers.Compare(numbers[0] + (step * at[i]), numbers[i]) == 0))
        {
            return (x => Finite(numbers[0] + (step * x)), false);
        }

        var (middle, mean) = (at.Average(), numbers.Average());
        var slope = at.Zip(numbers, (x, y) => (x - middle) * (y - mean)).Sum() / at.Sum(x => (x - middle) * (x - middle));
        var isEven = at[^1] == at.Length - 1;
        return (x => Finite(mean + (slope * (x - middle))), !isEven);
    }

    private static CellValue? Finite(double number) => double.IsFinite(number) ? CellValue.Num(ExcelNumbers.Rounded(number)) : null;

    private Func<long, CellValue?>? DateLine(long[] at, List<int> places)
    {
        double[] dates = [.. places.Select(place => _cells[place] is var cell && cell.Format.HasFlag(SeriesFormat.Time) ? cell.Value.Number : Math.Floor(cell.Value.Number))];
        int[] days = [.. dates.Select(date => (int)Math.Min(date, LastDay))];
        double[] parts = [.. dates.Zip(days, (date, day) => date - day)];
        var (part, partStep) = (parts[0], 0d);
        if (dates.Length > 1 && TryStep(at, parts, 1e-9) is { } same)
        {
            partStep = same;
        }

        Func<long, double?>? line = null;
        if (dates.Length == 1)
        {
            line = _cells[places[0]].Format.HasFlag(SeriesFormat.Month) ? x => InMonth(MonthOf(days[0]) + x, DayOf(days[0])) : x => days[0] + x;
        }
        else
        {
            // Two last days of months with another number are a series of last days or none.
            long[] months = [.. days.Select(MonthOf)];
            int[] inMonth = [.. days.Select(DayOf)];
            var monthStep = TryStep(at, months);
            if (monthStep is { } ends && days.All(IsEndOfMonth))
            {
                line = x => InMonth(months[0] + (x * ends), 31);
            }
            else if (monthStep is { } step && inMonth.All(day => day == inMonth[0]))
            {
                line = x => InMonth(months[0] + (x * step), inMonth[0]);
            }
            else if ((inMonth[0] == inMonth[1] || !days[..2].All(IsEndOfMonth)) && TryStep(at, [.. days.Select(day => (long)day)]) is { } dayStep)
            {
                line = x => days[0] + (x * dayStep);
            }
        }

        return line is null ? null : x => line(x) + part + (x * partStep) is { } date && date >= 0 && date < LastDay + 1 - _firstDay ? CellValue.Num(ExcelNumbers.Rounded(date)) : null;
    }

    private static Func<long, CellValue?>? TimeLine(long[] at, double[] times)
    {
        var step = 1 / 24d;
        if (times.Length > 1)
        {
            step = StepOf(0) / (at[1] - at[0]);
            for (var i = 1; i < times.Length - 1; i++)
            {
                // A step past midnight is the same as one that stays in the day.
                if (Math.Abs(Math.IEEERemainder(StepOf(i) - (step * (at[i + 1] - at[i])), 1)) > HalfASecond)
                {
                    return null;
                }
            }
        }

        return x =>
        {
            var time = times[0] + (x * step);
            return CellValue.Num(ExcelNumbers.Rounded(time < 0 && Math.Abs(time) > 1e-12 ? time - Math.Floor(time) : Math.Max(time, 0)));
        };

        // Only the time of the day counts, and it goes on in the direction of the whole numbers.
        double StepOf(int i)
        {
            var (from, to) = (times[i], times[i + 1]);
            var part = to - Math.Floor(to) - (from - Math.Floor(from));
            return to > from && part < 0 ? part + 1 : to < from && part > 0 ? part - 1 : part;
        }
    }

    private static Func<long, CellValue?>? TextLine(long[] at, List<SeriesReading> cells)
    {
        var (first, digits) = (cells[0], cells.Max(cell => cell.Digits));
        var (goesRound, step) = (first.Modulus is > 0 and <= 400, 1L);
        if (cells.Count > 1)
        {
            long[] values = [.. cells.Select(cell => cell.Value)];
            if (first.Modulus > 0 && !goesRound && values[1] - values[0] is var far && Math.Abs(far) > first.Modulus / 2)
            {
                // From 0 to the highest number is one back.
                values[1] -= Math.Sign(far) * first.Modulus;
            }

            if (goesRound)
            {
                if (TryRoundStep(at, values, first.Modulus) is not { } round)
                {
                    return null;
                }

                step = round;
            }
            else if (TryStep(at, values) is { } same)
            {
                step = same;
            }
            else
            {
                return null;
            }
        }

        return x =>
        {
            var value = first.Value + (x * step);

            // Excel counts on without the sign below 0.
            value = first.Modulus == 0 ? value : goesRound ? ((value % first.Modulus) + first.Modulus) % first.Modulus : Math.Abs(value) % first.Modulus;
            return CellValue.Str(first.Write(value, digits));
        };
    }

    /// <summary>The whole step between numbers, null when it is not the same everywhere.</summary>
    private static long? TryStep(long[] at, long[] values)
    {
        var (difference, distance) = (values[1] - values[0], at[1] - at[0]);
        var step = difference / distance;
        return at.Zip(values).All(each => each.Second - values[0] == step * each.First) ? step : null;
    }

    private static double? TryStep(long[] at, double[] values, double tolerance)
    {
        var step = (values[1] - values[0]) / (at[1] - at[0]);
        return at.Zip(values).All(each => Math.Abs(each.Second - values[0] - (step * each.First)) < tolerance) ? step : null;
    }

    /// <summary>The shortest step of something that begins again after some time, null when it is not the same everywhere.</summary>
    private static long? TryRoundStep(long[] at, long[] values, long modulus)
    {
        for (var step = 0L; step <= modulus / 2; step++)
        {
            foreach (var each in (long[])[step, -step])
            {
                if (at.Zip(values).All(cell => (cell.Second - values[0] - (each * cell.First)) % modulus == 0))
                {
                    return each;
                }
            }
        }

        return null;
    }

    /// <summary>The month of a day, counted from January 1900.</summary>
    private long MonthOf(int day) => SerialParts.Of(day + _firstDay, 1, date1904: false) is var date && day + _firstDay > 0 ? ((date.Year - 1900) * 12L) + date.Month - 1 : -1;

    // The day before the first one is the last of the year before, as far as a series is concerned.
    private int DayOf(int day) => day + _firstDay > 0 ? SerialParts.Of(day + _firstDay, 1, date1904: false).Day : 31;

    private bool IsEndOfMonth(int day) => day >= LastDay - _firstDay || MonthOf(day + 1) != MonthOf(day);

    /// <summary>A day of a month, or its last one when it has not so many.</summary>
    private double? InMonth(long month, int day)
    {
        if (month < 0)
        {
            return month == -1 && day == 31 ? -_firstDay : null;
        }

        var (year, number) = ((int)Math.Min(1900 + (month / 12), 10_000), (int)(month % 12) + 1);
        if (year > 9999)
        {
            return null;
        }

        // 1900 has a 29 February here.
        var last = year == 1900 && number == 2 ? 29 : DateTime.DaysInMonth(year, number);
        return (year == 1900 && number <= 2 ? (31 * (number - 1)) + Math.Min(day, last) : ExcelNumbers.SerialOf(new DateOnly(year, number, Math.Min(day, last)), date1904: false)) - _firstDay;
    }

    /// <param name="First">The place of the first cell.</param>
    /// <param name="Length">How many cells there are from the first to the last one, the empty ones between them too.</param>
    /// <param name="Count">How many of them are not empty.</param>
    /// <param name="IsEven">Whether the line counts these only; else it counts all.</param>
    /// <param name="FillsGaps">Whether the empty ones between them get a value too.</param>
    /// <param name="At">What stands at a place of the line, null for what cannot be said.</param>
    private sealed record Group(int First, int Length, int Count, bool IsEven, bool FillsGaps, Func<long, CellValue?> At);
}
