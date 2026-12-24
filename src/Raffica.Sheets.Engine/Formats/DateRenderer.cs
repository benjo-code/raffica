using System.Globalization;
using System.Text;

namespace Raffica.Sheets.Engine.Formats;

/// <summary>Writes a serial number as a date or a time. Only the finished text is allocated.</summary>
internal ref struct DateRenderer : IDisposable
{
    private const int SecondsPerDay = 86400;

    /// <summary>The serial number of the first day after 31 December 9999.</summary>
    private const int EndOfDays = 2958466;

    /// <summary>How many days later the 1904 system begins.</summary>
    private const int Days1904 = 1462;

    /// <summary>29 February 1900, a day there never was: Excel has it for the sake of Lotus 1-2-3.</summary>
    private const int NoDay = 60;

    /// <summary>The digits that fit into the widest column of Excel: more of them can only be shown as "####".</summary>
    private const int WidestColumn = 255;

    /// <summary>From here on a number of seconds has no decimals.</summary>
    private const double LargestExact = 1L << 52;

    private static readonly int[] s_scales = [1, 10, 100, 1000];

    /// <summary>The day number of <see cref="DateOnly"/> for the serial number 0 before the day there never was; behind it one less.</summary>
    private static readonly int s_firstDay = new DateOnly(1899, 12, 31).DayNumber;

    private static SystemForms? s_system;

    private readonly CultureInfo _culture;
    private readonly DateNames _names;
    private readonly int _scale;

    /// <summary>The serial number with half of the smallest unit shown: whatever is cut off it is rounded.</summary>
    private double _serial;
    private int _year;
    private int _month;
    private int _day;
    private int _weekday;
    private int _hour;
    private int _minute;
    private int _second;

    /// <summary>The rest below the second, in parts of <see cref="_scale"/>.</summary>
    private int _fraction;
    private TextBuffer _text;
    private int _fillAt = -1;
    private char _fillCharacter;

    private DateRenderer(DateForm form, CultureInfo culture, Span<char> buffer)
    {
        _culture = culture;
        _names = form.Names ?? DateNames.Of(culture);
        _scale = s_scales[form.Decimals];
        _text = new TextBuffer(buffer);
    }

    /// <param name="section">The section chosen for the number.</param>
    /// <param name="value">The number without its sign.</param>
    /// <param name="isNegative">Whether the number is below zero: only the 1904 system and the time passed alone show such a number.</param>
    /// <param name="hasSign">Whether a minus sign goes in front of everything.</param>
    /// <param name="context">What the text depends on besides the section.</param>
    public static FormattedValue Render(FormatSection section, double value, bool isNegative, bool hasSign, in FormatContext context)
    {
        var culture = context.Culture ?? CultureInfo.InvariantCulture;
        var form = section.Date!;
        var tokens = section.Tokens;
        if (form.System != SystemForm.None)
        {
            var system = SystemSection(form.System, culture);
            (form, tokens) = (system.Date!, system.Tokens);
            hasSign = isNegative;
        }

        var renderer = new DateRenderer(form, culture, stackalloc char[128]);
        try
        {
            if (form.IsElapsedOnly ? !renderer.SetElapsed(value) : ((isNegative && !context.Date1904) || !renderer.SetDate(value, context.Date1904)))
            {
                return new FormattedValue(NumberFormat.OverflowText, section.Color, -1, '\0', true);
            }

            if (hasSign)
            {
                renderer._text.Append('-');
            }

            foreach (var token in tokens)
            {
                renderer.Write(token);
                if (token.Kind == TokenKind.Elapsed && renderer._text.Length > WidestColumn)
                {
                    // [h] h h ... of 1E+300 has 300 digits each time.
                    return new FormattedValue(NumberFormat.OverflowText, section.Color, -1, '\0', true);
                }
            }

            return new FormattedValue(renderer._text.ToString(), section.Color, renderer._fillAt, renderer._fillCharacter, false);
        }
        finally
        {
            renderer.Dispose();
        }
    }

    public void Dispose() => _text.Dispose();

    /// <summary>The long date or the time of the culture as a section, kept for the culture that asked last.</summary>
    private static FormatSection SystemSection(SystemForm form, CultureInfo culture)
    {
        var known = Volatile.Read(ref s_system);
        if (known is null || !ReferenceEquals(known.Culture, culture))
        {
            var names = DateNames.GregorianOf(culture);
            known = new SystemForms(culture, SectionOf(names.LongDatePattern, "yyyy-mm-dd"), SectionOf(names.LongTimePattern, "hh:mm:ss"));
            Volatile.Write(ref s_system, known);
        }

        return form == SystemForm.LongDate ? known.LongDate : known.Time;

        static FormatSection SectionOf(string pattern, string otherwise) =>
            FormatParser.ReadDate(BuiltInFormats.CodeOf(pattern)) ?? FormatParser.ReadDate(otherwise)!;
    }

    /// <summary>
    /// Adds half a second, or half of its last decimal shown. The order of the additions and multiplications here and in the methods below
    /// is the one of Excel, found from its answers for numbers right between two seconds: any other order rounds some of them otherwise.
    /// </summary>
    private bool SetElapsed(double value)
    {
        _serial = value + (0.5 / SecondsPerDay / _scale);
        return double.IsFinite(_serial * SecondsPerDay);
    }

    /// <summary>
    /// Takes the number apart; false when it lies behind the last day. The rounding counts for the whole section: half a second before
    /// midnight is the next day.
    /// </summary>
    private bool SetDate(double value, bool date1904)
    {
        if (!SetElapsed(value) || _serial >= (date1904 ? EndOfDays - Days1904 : EndOfDays))
        {
            return false;
        }

        var serial = (int)_serial;
        var hours = (_serial - serial) * 24;
        _hour = (int)hours;
        var minutes = (hours - _hour) * 60;
        _minute = (int)minutes;
        var units = (int)((minutes - _minute) * 60 * _scale);
        _second = units / _scale;
        _fraction = units % _scale;
        SetDay(date1904 ? serial + Days1904 : serial);
        return true;
    }

    private void SetDay(int serial)
    {
        _weekday = (serial + 6) % 7; // the serial number 1 is a Sunday in Excel
        if (serial is 0 or NoDay)
        {
            (_year, _month, _day) = serial == 0 ? (1900, 1, 0) : (1900, 2, 29);
            return;
        }

        (_year, _month, _day) = DateOnly.FromDayNumber(s_firstDay + serial - (serial > NoDay ? 1 : 0));
    }

    private void Write(FormatToken token)
    {
        switch (token.Kind)
        {
            case TokenKind.Fill:
                (_fillAt, _fillCharacter) = (_text.Length, token.Character); // Excel fills at the last one only
                break;
            case TokenKind.Year:
                WriteNumber(token.Index == 2 ? _year % 100 : _year, token.Index);
                break;
            case TokenKind.Month:
                WriteMonth(token.Index);
                break;
            case TokenKind.Day when token.Index > 2:
                _text.Append((token.Index == 3 ? _names.ShortDays : _names.Days)[_weekday]);
                break;
            case TokenKind.Day:
                WriteNumber(_day, token.Index);
                break;
            case TokenKind.Hour:
                WriteNumber(_hour, token.Index);
                break;
            case TokenKind.HourOfHalf:
                WriteNumber(((_hour + 11) % 12) + 1, token.Index);
                break;
            case TokenKind.Minute:
                WriteNumber(_minute, token.Index);
                break;
            case TokenKind.Second:
                WriteNumber(_second, token.Index);
                break;
            case TokenKind.SecondFraction:
                _text.Append(_culture.NumberFormat.NumberDecimalSeparator);
                WriteNumber(_fraction * s_scales[token.Index] / _scale, token.Index);
                break;
            case TokenKind.HalfOfDay:
                _text.Append(IsMorning ? _names.Morning : _names.Afternoon);
                break;
            case TokenKind.Morning:
                if (IsMorning)
                {
                    _text.Append(token.Character);
                }

                break;
            case TokenKind.Afternoon:
                if (!IsMorning)
                {
                    _text.Append(token.Character);
                }

                break;
            case TokenKind.Elapsed:
                WriteElapsed(token);
                break;
            case TokenKind.DateSeparator:
                _text.Append(_culture.DateTimeFormat.DateSeparator);
                break;
            case TokenKind.TimeSeparator:
                _text.Append(_culture.DateTimeFormat.TimeSeparator);
                break;
            default:
                _text.Append(token.Character);
                break;
        }
    }

    private readonly bool IsMorning => _hour < 12;

    private void WriteMonth(int letters)
    {
        switch (letters)
        {
            case <= 2:
                WriteNumber(_month, letters);
                break;
            case 3:
                _text.Append(_names.ShortMonths[_month - 1]);
                break;
            case 4:
                _text.Append(_names.Months[_month - 1]);
                break;
            default:
                // The first character, which some scripts write with two code units.
                var name = _names.Months[_month - 1].AsSpan();
                Rune.DecodeFromUtf16(name, out _, out var length);
                _text.Append(name[..length]);
                break;
        }
    }

    /// <summary>A number of up to four digits, with zeros before it for the least number of digits.</summary>
    private void WriteNumber(int number, int least)
    {
        for (var (power, digits) = (1000, 4); power > 0; power /= 10, digits--)
        {
            if (digits <= least || number >= power || power == 1)
            {
                _text.Append((char)('0' + (number / power % 10)));
            }
        }
    }

    private void WriteElapsed(FormatToken token)
    {
        var passed = token.Character switch
        {
            'h' => _serial * 24,
            'm' => _serial * 60 * 24,
            _ => _serial * 60 * 60 * 24,
        };
        var digits = DecimalDigits.Of(passed < LargestExact ? Math.Floor(passed) : passed);
        var length = Math.Max(digits.IntegerDigits, 1);
        for (var i = length; i < token.Index; i++)
        {
            _text.Append('0');
        }

        for (var power = length - 1; power >= 0; power--)
        {
            _text.Append((char)('0' + digits.DigitAt(power)));
        }
    }

    private sealed record SystemForms(CultureInfo Culture, FormatSection LongDate, FormatSection Time);
}
