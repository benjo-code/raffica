namespace Raffica.Sheets.Engine.Functions;

/// <summary>
/// The pattern of SEARCH: "?" is any character, "*" any number of them, and "~" takes the character behind it as it is; a "~" at the end counts for nothing.
/// </summary>
internal static class Wildcards
{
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

    private static int Find(string text, List<char?> segment, int start)
    {
        for (var at = start; at <= text.Length - segment.Count; at++)
        {
            var i = 0;
            while (i < segment.Count && (segment[i] is not { } wanted || wanted == text[at + i]))
            {
                i++;
            }

            if (i == segment.Count)
            {
                return at;
            }
        }

        return -1;
    }
}
