using System.Globalization;

namespace Raffica.Write.Panes;

/// <summary>
/// The one way the review panes show the date of a comment or a tracked change. Word writes the local wall-clock time of its author with a trailing <c>Z</c> (which does not mean UTC), so the digits of the file are what the
/// reader saw when the change was made: they are shown as they are, never converted to the time zone of this machine, in the short date and short time of the current culture.
/// </summary>
internal static class ReviewDateWording
{
    /// <summary>The date as shown, empty when the file has none.</summary>
    public static string Shown(DateTimeOffset? date) => date is { } value ? Shown(value.DateTime) : string.Empty;

    /// <summary>The digits of a date as shown (the kind of the value does not matter: nothing is converted).</summary>
    public static string Shown(DateTime digits) => digits.ToString("g", CultureInfo.CurrentCulture);
}
