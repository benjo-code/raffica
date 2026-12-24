namespace Raffica.Sheets.Grid;

/// <summary>A text with the wildcards of Excel: * for any text, ? for one character, ~ in front of one of them for the character itself. Case does not count.</summary>
internal sealed class TextPattern
{
    /// <summary>The parts between the asterisks.</summary>
    private readonly List<Part> _parts = [];

    private TextPattern()
    {
    }

    /// <summary>The text the pattern stands for when it has no wildcard.</summary>
    public string? Literal => _parts is [{ HasAny: false } only] ? only.Text : null;

    /// <summary>What every match begins with.</summary>
    public string Prefix => _parts[0].Prefix;

    /// <param name="pattern">The text with its wildcards.</param>
    /// <param name="keepsTilde">Whether a ~ in front of any other character stands for itself, as in COUNTIF; SEARCH takes no notice of it.</param>
    public static TextPattern Parse(string pattern, bool keepsTilde)
    {
        var result = new TextPattern();
        var text = new List<char>();
        var any = new List<bool>();
        for (var i = 0; i < pattern.Length; i++)
        {
            var c = pattern[i];
            if (c == '*')
            {
                result._parts.Add(new Part(new string([.. text]), [.. any]));
                (text, any) = ([], []);
                continue;
            }

            if (c == '~')
            {
                var isEscape = i + 1 < pattern.Length && pattern[i + 1] is '*' or '?' or '~';
                if (isEscape)
                {
                    c = pattern[++i];
                }
                else if (!keepsTilde)
                {
                    continue;
                }

                text.Add(c);
                any.Add(false);
                continue;
            }

            text.Add(c == '?' ? '\0' : c);
            any.Add(c == '?');
        }

        result._parts.Add(new Part(new string([.. text]), [.. any]));
        return result;
    }

    /// <summary>Whether the pattern is found in the text; never in an empty one.</summary>
    public bool IsIn(string text) => text.Length > 0 && Find(text, false);

    /// <summary>Whether the pattern stands for the whole text.</summary>
    public bool Matches(string text) => Find(text, true);

    /// <summary>About how many characters are looked at in a text of a length: each once, or more often where the pattern is long.</summary>
    public long CostOf(int length) => _parts.Count + (length * _parts.Max(p => p.Cost) / Part.Vector);

    private bool Find(string text, bool whole)
    {
        var at = 0;
        for (var i = 0; i < _parts.Count; i++)
        {
            var part = _parts[i];
            var (isFirst, isLast) = (whole && i == 0, whole && i == _parts.Count - 1);
            if (isLast)
            {
                var start = text.Length - part.Text.Length;
                return (isFirst ? start == 0 : start >= at) && part.IsAt(text, start);
            }

            var found = isFirst ? (part.IsAt(text, 0) ? 0 : -1) : part.IndexIn(text, at);
            if (found < 0)
            {
                return false;
            }

            at = found + part.Text.Length;
        }

        return true;
    }

    private sealed class Part(string text, bool[] any)
    {
        /// <summary>The characters that a plain search takes at once.</summary>
        public const int Vector = 16;

        /// <summary>Up to so many characters are compared at every place; the time of longer ones would grow with both lengths.</summary>
        private const int Short = 16;

        public string Text { get; } = text;

        public bool HasAny { get; } = Array.IndexOf(any, true) >= 0;

        /// <summary>What a character of the text costs, 1 for a plain search.</summary>
        public long Cost => Text.Length > Short ? Vector * Words : HasAny ? Vector : 1;

        private int Words => (Text.Length + 63) / 64;

        /// <summary>What stands in front of the first place that takes any character.</summary>
        public string Prefix => HasAny ? Text[..Array.IndexOf(any, true)] : Text;

        public bool IsAt(string where, int at)
        {
            if (at + Text.Length > where.Length)
            {
                return false;
            }

            if (!HasAny)
            {
                return where.AsSpan(at, Text.Length).Equals(Text, StringComparison.OrdinalIgnoreCase);
            }

            for (var i = 0; i < Text.Length; i++)
            {
                if (!any[i] && where[at + i] != Text[i] && char.ToUpperInvariant(where[at + i]) != char.ToUpperInvariant(Text[i]))
                {
                    return false;
                }
            }

            return true;
        }

        public int IndexIn(string where, int from)
        {
            if (Text.Length > Short)
            {
                return IndexOfLong(where, from);
            }

            if (!HasAny)
            {
                return where.IndexOf(Text, from, StringComparison.OrdinalIgnoreCase);
            }

            for (var at = from; at + Text.Length <= where.Length; at++)
            {
                if (IsAt(where, at))
                {
                    return at;
                }
            }

            return -1;
        }

        /// <summary>
        /// Goes through the text once: a bit stands for each beginning of the part that ends at the current character (Shift-And).
        /// </summary>
        private int IndexOfLong(string where, int from)
        {
            if (where.Length - from < Text.Length)
            {
                return -1;
            }

            // The places of the part that take a character, for each character of it; the first entry is for all others.
            var words = Words;
            var entries = new Dictionary<char, int>();
            foreach (var c in Text)
            {
                entries.TryAdd(char.ToUpperInvariant(c), entries.Count + 1);
            }

            var places = new ulong[(entries.Count + 1) * words];
            for (var i = 0; i < Text.Length; i++)
            {
                var bit = 1UL << (i & 63);
                if (any[i])
                {
                    for (var entry = 0; entry <= entries.Count; entry++)
                    {
                        places[(entry * words) + (i >> 6)] |= bit;
                    }
                }
                else
                {
                    places[(entries[char.ToUpperInvariant(Text[i])] * words) + (i >> 6)] |= bit;
                }
            }

            var state = new ulong[words];
            var end = 1UL << ((Text.Length - 1) & 63);
            for (var at = from; at < where.Length; at++)
            {
                var entry = entries.GetValueOrDefault(char.ToUpperInvariant(where[at])) * words;
                var carry = 1UL;
                for (var i = 0; i < words; i++)
                {
                    var next = state[i] >> 63;
                    state[i] = ((state[i] << 1) | carry) & places[entry + i];
                    carry = next;
                }

                if ((state[words - 1] & end) != 0)
                {
                    return at - Text.Length + 1;
                }
            }

            return -1;
        }
    }
}
