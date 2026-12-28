namespace Raffica.Sheets.Engine.Functions;

/// <summary>
/// The pattern of SEARCH: "?" is any character, "*" any number of them, and "~" takes the character behind it as it is; a "~" at the end counts for nothing.
/// </summary>
internal static class Wildcards
{
    private const int PlacesPerCheck = 1_024;

    /// <summary>Where the first match of the pattern begins at <paramref name="start"/> or behind it, or -1. A match need not reach the end of the text.</summary>
    public static int IndexOf(string text, string pattern, int start)
    {
        var at = start;
        var first = -1;

        // What stands between two "*" is taken where it is found first: a later place leaves less for what follows.
        foreach (var segment in Segments(pattern))
        {
            var found = Find(text, segment, at);
            if (found < 0)
            {
                return -1;
            }

            first = first < 0 ? found : first;
            at = found + segment.Count;
        }

        return first;
    }

    /// <summary>
    /// A pattern that a whole text has to fit, as MATCH and COUNTIF take it. <paramref name="check"/> is called while a long search runs and may throw.
    /// </summary>
    public static Predicate<string> Whole(string pattern, Action? check = null)
    {
        var segments = Segments(pattern);
        return text => Fits(text, segments, check);
    }

    private static bool Fits(string text, List<List<char?>> segments, Action? check)
    {
        var (first, last) = (segments[0], segments[^1]);
        if (segments.Count == 1)
        {
            return text.Length == first.Count && IsAt(text, first, 0);
        }

        var end = text.Length - last.Count;
        if (end < first.Count || !IsAt(text, first, 0) || !IsAt(text, last, end))
        {
            return false;
        }

        var at = first.Count;
        for (var i = 1; i < segments.Count - 1; i++)
        {
            var found = Find(text, segments[i], at, check);
            if (found < 0 || found + segments[i].Count > end)
            {
                return false;
            }

            at = found + segments[i].Count;
        }

        return true;
    }

    // The characters between the "*", with null for "?". A pattern that begins with "*" has an empty first segment, so its match begins at the start.
    private static List<List<char?>> Segments(string pattern)
    {
        var segments = new List<List<char?>> { new() };
        for (var i = 0; i < pattern.Length; i++)
        {
            switch (pattern[i])
            {
                case '*':
                    segments.Add([]);
                    break;
                case '?':
                    segments[^1].Add(null);
                    break;
                case '~':
                    if (++i < pattern.Length)
                    {
                        segments[^1].Add(pattern[i]);
                    }

                    break;
                default:
                    segments[^1].Add(pattern[i]);
                    break;
            }
        }

        return segments;
    }

    private static int Find(string text, List<char?> segment, int start, Action? check = null)
    {
        for (var at = start; at <= text.Length - segment.Count; at++)
        {
            if (at % PlacesPerCheck == 0)
            {
                check?.Invoke();
            }

            if (IsAt(text, segment, at))
            {
                return at;
            }
        }

        return -1;
    }

    // Whether the segment stands at this place, which leaves room for it.
    private static bool IsAt(string text, List<char?> segment, int at)
    {
        if (at + segment.Count > text.Length)
        {
            return false;
        }

        for (var i = 0; i < segment.Count; i++)
        {
            if (segment[i] is { } wanted && wanted != text[at + i])
            {
                return false;
            }
        }

        return true;
    }
}
