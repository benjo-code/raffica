using System.Globalization;

namespace Raffica.Sheets.Xlsx.Reading;

/// <summary>The dates of cells of type d (ISO 8601) as the number Excel counts them with.</summary>
internal static class IsoDate
{
    private static readonly string[] s_formats = ["yyyy-MM-dd", "yyyy-MM-dd'T'HH:mm", "yyyy-MM-dd'T'HH:mm:ss", "yyyy-MM-dd'T'HH:mm:ss.FFFFFFF", "yyyy-MM-dd'T'HH:mm:ss'Z'", "yyyy-MM-dd'T'HH:mm:ss.FFFFFFF'Z'"];

    /// <summary>False for a text that is no date, and for a date before the first day of the workbook.</summary>
    public static bool TryParse(ReadOnlySpan<char> text, bool date1904, out double serial)
    {
        serial = 0;
        if (!DateTime.TryParseExact(text, s_formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
        {
            return false;
        }

        if (date1904)
        {
            serial = (date - new DateTime(1904, 1, 1)).TotalDays;
        }
        else
        {
            // Excel counts a February 29 in 1900, so the days before it are one less from 1899-12-31.
            serial = (date - new DateTime(1899, 12, 30)).TotalDays;
            serial -= serial < 61 ? 1 : 0;
        }

        return serial >= 0;
    }
}
