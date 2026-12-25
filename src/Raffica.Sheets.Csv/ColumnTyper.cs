using System.Buffers;
using System.Globalization;
using System.Text;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Csv;

/// <summary>
/// The one rule of a conversion: a value is a number, a date or a logical value only when that prints back as the very same characters (<see cref="Show"/>).
/// So a typed column can be made text again without a loss. Everything else is text: 0443, 1.10, 1-2, 3.4.10, +5, 1e3, a number of more than 15 digits.
/// </summary>
internal static class ColumnTyper
{
    /// <summary>The digits Excel keeps of a number; a longer id would come back changed.</summary>
    private const int MaxDigits = 15;

    /// <summary>The most characters of a number that is written in the shortest way.</summary>
    private const int MaxNumberLength = 32;

    /// <summary>Day 0 of the dates of a workbook.</summary>
    private const int DayZero = 693_593;

    /// <summary>1900-03-01: before it Excel counts a day that never was.</summary>
    private const int FirstDay = 61;

    private static readonly CsvColumn[] s_typed =
        [new(ColumnType.Number, DateStyle.None), new(ColumnType.Date, DateStyle.Iso), new(ColumnType.Date, DateStyle.German), new(ColumnType.Bool, DateStyle.None)];

    public static CsvColumn Text { get; } = new(ColumnType.Text, DateStyle.None);

    public static CsvColumn Empty { get; } = new(ColumnType.Empty, DateStyle.None);

    /// <summary>The type of a single value, which is not empty. The types exclude each other.</summary>
    public static CsvColumn Detect(ReadOnlySpan<byte> text, byte decimalMark, out double value)
    {
        foreach (var column in s_typed)
        {
            if (TryParse(text, column, decimalMark, out value))
            {
                return column;
            }
        }

        value = 0;
        return Text;
    }

    /// <summary>Whether a value has the type of a column. A date gives the serial number of its day, a logical value 1 or 0.</summary>
    public static bool TryParse(ReadOnlySpan<byte> text, CsvColumn column, byte decimalMark, out double value)
    {
        switch (column.Type)
        {
            case ColumnType.Number:
                return TryNumber(text, decimalMark, out value);
            case ColumnType.Date:
                return TryDate(text, column.Style, out value);
            case ColumnType.Bool:
                value = text.SequenceEqual("TRUE"u8) ? 1 : 0;
                return value != 0 || text.SequenceEqual("FALSE"u8);
            default:
                value = 0;
                return false;
        }
    }

    /// <summary>The same for a text of the workbook.</summary>
    public static bool TryParse(string text, CsvColumn column, char decimalMark, out double value) =>
        TryParse(text.AsSpan(), column, decimalMark, out value);

    /// <summary>The same for the characters of a text of the workbook, without a string.</summary>
    public static bool TryParse(ReadOnlySpan<char> text, CsvColumn column, char decimalMark, out double value)
    {
        // Every value is ASCII and no longer than a number can be.
        Span<byte> ascii = stackalloc byte[MaxNumberLength + 1];
        value = 0;
        return Ascii.FromUtf16(text, ascii, out var length) == OperationStatus.Done && TryParse(ascii[..length], column, (byte)decimalMark, out value);
    }

    /// <summary>What a cell with a value of a typed column is.</summary>
    public static CellKind KindOf(CsvColumn column) => column.Type == ColumnType.Bool ? CellKind.Bool : CellKind.Number;

    /// <summary>The characters a value of a typed column was read from.</summary>
    public static string Show(CsvColumn column, double value, char decimalMark) => column.Type switch
    {
        ColumnType.Number => value.ToString("R", CultureInfo.InvariantCulture).Replace('.', decimalMark),
        ColumnType.Date => DateOnly.FromDayNumber(DayZero + (int)value).ToString(column.Style == DateStyle.Iso ? "yyyy'-'MM'-'dd" : "dd'.'MM'.'yyyy", CultureInfo.InvariantCulture),
        ColumnType.Bool => value != 0 ? "TRUE" : "FALSE",
        _ => throw new ArgumentException("Only a typed column has values to show.", nameof(column)),
    };

    private static bool TryNumber(ReadOnlySpan<byte> text, byte decimalMark, out double value)
    {
        value = 0;
        var isNegative = text.Length > 0 && text[0] == '-';
        var digits = isNegative ? text[1..] : text;
        if (digits.Length is 0 or > MaxNumberLength || !char.IsAsciiDigit((char)digits[0]))
        {
            return false;
        }

        // A whole number of up to 15 digits is itself again, so it needs no printing.
        if (digits.Length <= MaxDigits && !digits.ContainsAnyExceptInRange((byte)'0', (byte)'9'))
        {
            long whole = 0;
            foreach (var digit in digits)
            {
                whole = (whole * 10) + digit - '0';
            }

            value = isNegative ? -whole : whole;

            // -0 would be shown as 0.
            return digits[0] != '0' || (digits.Length == 1 && !isNegative);
        }

        Span<byte> written = stackalloc byte[MaxNumberLength + 1];
        var significant = 0;
        var isExponent = false;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (char.IsAsciiDigit((char)c))
            {
                significant += !isExponent && (significant > 0 || c != '0') ? 1 : 0;
            }
            else if (c == decimalMark)
            {
                c = (byte)'.';
            }
            else if (c == 'E')
            {
                isExponent = true;
            }
            else if (c is not ((byte)'-' or (byte)'+'))
            {
                return false;
            }

            written[i] = c;
        }

        written = written[..text.Length];
        Span<byte> back = stackalloc byte[MaxNumberLength];
        return significant <= MaxDigits
            && double.TryParse(written, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent, CultureInfo.InvariantCulture, out value)
            && double.IsFinite(value)
            && value != 0
            && value.TryFormat(back, out var length, "R", CultureInfo.InvariantCulture)
            && back[..length].SequenceEqual(written);
    }

    private static bool TryDate(ReadOnlySpan<byte> text, DateStyle style, out double serial)
    {
        serial = 0;
        if (text.Length != 10)
        {
            return false;
        }

        int year, month, day;
        var isDate = style == DateStyle.Iso
            ? text[4] == '-' & text[7] == '-' & TryDigits(text[..4], out year) & TryDigits(text[5..7], out month) & TryDigits(text[8..], out day)
            : text[2] == '.' & text[5] == '.' & TryDigits(text[6..], out year) & TryDigits(text[3..5], out month) & TryDigits(text[..2], out day);
        if (!isDate || year < 1900 || month is < 1 or > 12 || day < 1 || day > DateTime.DaysInMonth(year, month))
        {
            return false;
        }

        serial = new DateOnly(year, month, day).DayNumber - DayZero;
        return serial >= FirstDay;
    }

    private static bool TryDigits(ReadOnlySpan<byte> text, out int number)
    {
        number = 0;
        foreach (var c in text)
        {
            if (!char.IsAsciiDigit((char)c))
            {
                return false;
            }

            number = (number * 10) + c - '0';
        }

        return true;
    }
}
