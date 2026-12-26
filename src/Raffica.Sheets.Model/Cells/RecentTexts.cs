using System.Runtime.CompilerServices;

namespace Raffica.Sheets.Model;

/// <summary>
/// The strings that were asked for last, in two generations: a full one (<see cref="StringPool.KeptTexts"/>) becomes the older one, and the older one is forgotten. A text of the older one that is
/// asked for again moves to the younger one. For any number of threads.
/// </summary>
internal sealed class RecentTexts
{
    // Only one thread at a time adds, so two threads that ask for a new text get one instance. Finding one of the younger generation takes no lock.
    private readonly Lock _gate = new();
    private Generation _younger = new();
    private Generation? _older;
    private int _youngerCount;

    /// <summary>The string of a text of the younger generation, null for none.</summary>
    public string? Find(int id) => Volatile.Read(ref _younger).Find(id);

    public string GetOrMake(int id, TextArena arena, TextPlace place)
    {
        lock (_gate)
        {
            if (_younger.Find(id) is { } known)
            {
                return known;
            }

            var text = _older?.Find(id) ?? arena[place].ToString();
            if (_youngerCount == StringPool.KeptTexts)
            {
                _older = _younger;
                Volatile.Write(ref _younger, new Generation());
                _youngerCount = 0;
            }

            _younger.Add(id, text);
            _youngerCount++;
            return text;
        }
    }

    /// <summary>
    /// A hash table of groups of neighbouring ids: the texts of a view mostly are neighbours, so they need few objects and few searches. One object for each text,
    /// as in a dictionary for many threads, took longer to make and to collect than the strings. One thread at a time adds; nothing is ever removed.
    /// </summary>
    private sealed class Generation
    {
        // The length is a power of two. A place without a group ends a search, so some must stay free. Only this table is replaced by a longer copy.
        private Group?[] _groups = new Group?[64];
        private int _count;

        public string? Find(int id) => Find(Volatile.Read(ref _groups), id >> Group.Shift) is { } group ? Volatile.Read(ref group.Texts[id & Group.Mask]) : null;

        public void Add(int id, string text)
        {
            var number = id >> Group.Shift;
            if (Find(_groups, number) is { } known)
            {
                Volatile.Write(ref known.Texts[id & Group.Mask], text);
                return;
            }

            if (_count == _groups.Length / 2)
            {
                var longer = new Group?[_groups.Length * 4];
                foreach (var group in _groups)
                {
                    if (group is not null)
                    {
                        Put(longer, group);
                    }
                }

                Volatile.Write(ref _groups, longer);
            }

            var added = new Group(number);
            added.Texts[id & Group.Mask] = text;
            Put(_groups, added);
            _count++;
        }

        private static Group? Find(Group?[] groups, int number)
        {
            for (var i = PlaceOf(number, groups.Length); Volatile.Read(ref groups[i]) is { } group; i = (i + 1) & (groups.Length - 1))
            {
                if (group.Number == number)
                {
                    return group;
                }
            }

            return null;
        }

        private static void Put(Group?[] groups, Group group)
        {
            var i = PlaceOf(group.Number, groups.Length);
            while (groups[i] is not null)
            {
                i = (i + 1) & (groups.Length - 1);
            }

            // Its number and its first text are written before anybody can find it.
            Volatile.Write(ref groups[i], group);
        }

        /// <summary>The high bits of a multiplication by 2^32 over the golden ratio, which spreads numbers with any step between them.</summary>
        private static int PlaceOf(int number, int length) => (int)(((uint)number * 2_654_435_769u) >> 16) & (length - 1);
    }

    private sealed class Group(int number)
    {
        public const int Shift = 4;
        public const int Mask = Size - 1;
        private const int Size = 1 << Shift;

        public readonly int Number = number;
        public Strings Texts;

        [InlineArray(Size)]
        public struct Strings
        {
            private string? _first;
        }
    }
}
