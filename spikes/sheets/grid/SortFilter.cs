using Engine.Common;
using System.Globalization;
using Engine.CSharp.Store;

namespace GridSpike;

/// <summary>
/// Sort and filter as row permutations: the result is a new display order of source rows; no cell moves in the store.
///
/// <b>Sort</b> is Excel's ascending order (numbers, then text ignoring case, then logicals, then errors, blanks always last; descending
/// reverses all but the blanks) and stable. Text is not compared per row: the distinct pool ids the column uses are sorted once
/// (ordinal, ignoring case; ids equal ignoring case get one rank), then every row gets a 64-bit key (the rank, or the bits of a number
/// made orderable) and a class, and a least-significant-digit radix sort (16-bit digits, a pass skipped when its digit is the same in
/// every key) followed by a counting pass over the class orders the rows. Every pass is a stable counting sort, so equal keys keep
/// their order without a tie-break.
///
/// <b>Filter</b> "contains" keeps the rows whose shown text contains the needle, ignoring case (Excel's text filter); a text cell is
/// judged once per distinct pool id.
/// </summary>
public static class SortFilter
{
    /// <summary>The data rows below the frozen ones, in source order.</summary>
    public static int[] DataRows(GridSheet sheet)
    {
        int n = Math.Max(sheet.Rows - sheet.FrozenRows, 0);
        var a = new int[n];
        for (int i = 0; i < n; i++) a[i] = sheet.FrozenRows + i;
        return a;
    }

    public static int[] Sort(ColumnStore store, int sheet, int col, ReadOnlySpan<int> rows, bool descending = false, CompareInfo? culture = null)
    {
        Prof.Start();
        int n = rows.Length;
        var cls = new byte[n];
        var keys = new ulong[n];
        int poolCount = store.Strings.Count;
        bool[]? used = null;
        var column = store.ColumnAt(sheet, col);
        for (int i = 0; i < n; i++)
        {
            int row = rows[i];
            var b = column?.BlockAt(row >> ColumnStore.Shift);
            int k = row & ColumnStore.Mask;
            var kind = b is null ? CellKind.Empty : (CellKind)(b.Kinds[k] & ColumnStore.KindMask);
            switch (kind)
            {
                case CellKind.Number: cls[i] = 0; keys[i] = Orderable(b!.Numbers![k]); break;
                case CellKind.Text:
                    cls[i] = 1;
                    int id = b!.Ints![k];
                    keys[i] = (ulong)id;
                    (used ??= new bool[poolCount])[id] = true;
                    break;
                case CellKind.Bool: cls[i] = 2; keys[i] = b!.Numbers![k] != 0 ? 1UL : 0UL; break;
                case CellKind.Error: cls[i] = 3; keys[i] = (ulong)b!.Ints![k]; break;
                default: cls[i] = 4; keys[i] = 0; break;
            }
        }
        Prof.Mark("sort-keys");
        if (used is not null)
        {
            var rank = Ranks(store.Strings, used, culture);
            Prof.Mark("sort-ranks");
            for (int i = 0; i < n; i++) if (cls[i] == 1) keys[i] = (ulong)rank[(int)keys[i]];
        }
        if (descending)
            for (int i = 0; i < n; i++)
                if (cls[i] < 4) { keys[i] = ~keys[i]; cls[i] = (byte)(3 - cls[i]); }

        var order = new int[n];
        for (int i = 0; i < n; i++) order[i] = i;
        RadixByKey(keys, order);
        ByClass(cls, order);
        var result = new int[n];
        for (int i = 0; i < n; i++) result[i] = rows[order[i]];
        Prof.Mark("sort-radix");
        return result;
    }

    /// <summary>The bits of a double as an unsigned key whose order is the numbers' order (-0 counts as 0).</summary>
    static ulong Orderable(double v)
    {
        if (v == 0) v = 0;
        long bits = BitConverter.DoubleToInt64Bits(v);
        return bits < 0 ? ~(ulong)bits : (ulong)bits | 0x8000_0000_0000_0000UL;
    }

    /// <summary>A rank per used pool id in the order of the texts (ordinal ignoring case); texts equal ignoring case share a rank.</summary>
    static int[] Ranks(StringPool pool, bool[] used, CompareInfo? culture)
    {
        int count = 0;
        for (int id = 0; id < used.Length; id++) if (used[id]) count++;
        var ids = new int[count];
        var texts = new string[count];
        for (int id = 0, k = 0; id < used.Length; id++) if (used[id]) { ids[k] = id; texts[k++] = pool[id]; }
        Prof.Mark("ranks-collect");
        var byText = culture is null ? TextRanks(texts) : CultureRanks(texts, culture);
        var rank = new int[used.Length];
        for (int k = 0; k < count; k++) rank[ids[k]] = byText[k];
        return rank;
    }

    /// <summary>False in a build with invariant globalization (the default of this spike): no culture collation exists there.</summary>
    public static bool CultureAvailable => !(AppContext.TryGetSwitch("System.Globalization.Invariant", out bool invariant) && invariant);

    /// <summary>The collation library the culture sort uses: ICU or NLS (Windows), as the platform gives it.</summary>
    public static string Collation
    {
        get
        {
            if (!CultureAvailable) return "invariant";
            CultureInfo.GetCultureInfo("en-US").CompareInfo.Compare("a", "b", CompareOptions.IgnoreCase);   // loads the library
            // .NET loads ICU (icu.dll on Windows, libicuuc on Linux) unless it falls back to NLS on Windows
            using var self = System.Diagnostics.Process.GetCurrentProcess();
            foreach (System.Diagnostics.ProcessModule m in self.Modules)
                if (m.ModuleName.StartsWith("icu", StringComparison.OrdinalIgnoreCase) || m.ModuleName.StartsWith("libicu", StringComparison.Ordinal)) return "ICU";
            return OperatingSystem.IsWindows() ? "NLS" : "unknown";
        }
    }

    /// <summary>The rank of every text in the order of a culture's collation ignoring case; texts the collation finds equal share a rank.</summary>
    /// <remarks>
    /// The sort key of every distinct text (<see cref="CompareInfo.GetSortKey(ReadOnlySpan{char}, Span{byte}, CompareOptions)"/>,
    /// written into one byte arena, no object per text) and then the same most-significant-digit sort as <see cref="TextRanks"/>, over
    /// eight key bytes at a time; byte order of the keys is the collation's order. A run of equal 8-byte digits whose keys all end within
    /// them is told apart by the whole keys (a shorter key and one with zero bytes at its end pad alike).
    /// </remarks>
    internal static int[] CultureRanks(string[] texts, CompareInfo culture)
    {
        int n = texts.Length;
        var rank = new int[n];
        if (n == 0) return rank;
        var start = new int[n + 1];
        var arena = new byte[Math.Max(1024, n * 24)];
        int used = 0;
        for (int i = 0; i < n; i++)
        {
            int len = culture.GetSortKeyLength(texts[i], CompareOptions.IgnoreCase);
            if (used + len > arena.Length) Array.Resize(ref arena, Math.Max(arena.Length * 2, used + len));
            used += culture.GetSortKey(texts[i], arena.AsSpan(used, len), CompareOptions.IgnoreCase);
            start[i + 1] = used;
        }
        Prof.Mark("culture-sort-keys");
        var order = new int[n];
        for (int i = 0; i < n; i++) order[i] = i;
        var same = new ByteKeySorter(arena, start, order).Run();
        int r = 0;
        rank[order[0]] = 0;
        for (int k = 1; k < n; k++)
        {
            if (!same[k]) r++;
            rank[order[k]] = r;
        }
        return rank;
    }

    /// <summary>The most-significant-digit sort of <see cref="CultureRanks"/>: sort keys (byte strings) eight bytes a digit.</summary>
    sealed class ByteKeySorter(byte[] arena, int[] start, int[] order)
    {
        readonly ulong[] _keys = new ulong[order.Length];
        ulong[]? _tmpKeys;
        int[]? _tmpOrder;
        int[]? _count;

        ReadOnlySpan<byte> KeyOf(int text) => arena.AsSpan(start[text], start[text + 1] - start[text]);
        int Length(int text) => start[text + 1] - start[text];

        ulong Digit(int text, int offset)
        {
            var key = KeyOf(text);
            ulong d = 0;
            for (int j = 0; j < 8; j++) d = d << 8 | (offset + j < key.Length ? key[offset + j] : (byte)0);
            return d;
        }

        /// <summary>Orders <c>order</c> by the keys; returns <c>same[k]</c>: the key at position k equals the one before it.</summary>
        public bool[] Run()
        {
            int n = order.Length;
            var same = new bool[n];
            for (int k = 0; k < n; k++) _keys[k] = Digit(order[k], 0);   // order is the identity here: read in text order
            var stack = new Stack<(int Start, int End, int Offset)>();
            stack.Push((0, n, 0));
            bool first = true;
            while (stack.TryPop(out var range))
            {
                var (s0, e0, offset) = range;
                if (!first) for (int k = s0; k < e0; k++) _keys[k] = Digit(order[k], offset);
                first = false;
                SortPairs(s0, e0);
                for (int a = s0; a < e0;)
                {
                    int b = a + 1;
                    while (b < e0 && _keys[b] == _keys[a]) b++;
                    if (b - a > 1)
                    {
                        bool longer = false;
                        for (int k = a; k < b && !longer; k++) longer = Length(order[k]) > offset + 8;
                        if (longer) stack.Push((a, b, offset + 8));
                        else
                        {
                            bool allEqual = true;
                            for (int k = a + 1; k < b && allEqual; k++) allEqual = KeyOf(order[k]).SequenceEqual(KeyOf(order[a]));
                            if (!allEqual)
                                Array.Sort(order, a, b - a, Comparer<int>.Create((x, y) => KeyOf(x).SequenceCompareTo(KeyOf(y))));
                            for (int k = a + 1; k < b; k++) same[k] = allEqual || KeyOf(order[k]).SequenceEqual(KeyOf(order[k - 1]));
                        }
                    }
                    a = b;
                }
            }
            return same;
        }

        void SortPairs(int s0, int e0)
        {
            int n = e0 - s0;
            if (n < 2) return;
            if (n < 4096) { Array.Sort(_keys, order, s0, n); return; }
            ulong or = 0, and = ulong.MaxValue;
            for (int k = s0; k < e0; k++) { or |= _keys[k]; and &= _keys[k]; }
            ulong varies = or ^ and;
            var tmpKeys = _tmpKeys ??= new ulong[order.Length];
            var tmpOrder = _tmpOrder ??= new int[order.Length];
            var count = _count ??= new int[1 << 16];
            for (int shift = 0; shift < 64; shift += 16)
            {
                if (((varies >> shift) & 0xFFFF) == 0) continue;
                Array.Clear(count);
                for (int k = s0; k < e0; k++) count[(int)((_keys[k] >> shift) & 0xFFFF)]++;
                int sum = s0;
                for (int d = 0; d < count.Length; d++) { int c = count[d]; count[d] = sum; sum += c; }
                for (int k = s0; k < e0; k++)
                {
                    int to = count[(int)((_keys[k] >> shift) & 0xFFFF)]++;
                    tmpKeys[to] = _keys[k];
                    tmpOrder[to] = order[k];
                }
                Array.Copy(tmpKeys, s0, _keys, s0, n);
                Array.Copy(tmpOrder, s0, order, s0, n);
            }
        }
    }

    /// <summary>The rank of every text in the order of <see cref="StringComparer.OrdinalIgnoreCase"/>; texts equal ignoring case share a rank.</summary>
    /// <remarks>
    /// The first round compared whole strings (<see cref="Array.Sort{TKey, TValue}(TKey[], TValue[], IComparer{TKey})"/>): 730 of the
    /// 780 ms of a sort of the 1M file's address column (938,000 distinct texts). Now the texts are ordered by 64-bit keys of eight
    /// characters (most significant digit first): eight ASCII characters, upper-cased, one byte each, 0 past the end; a run of equal
    /// keys is ordered by the next eight characters, and so on. For ASCII this is exactly the comparer's order. A character outside
    /// ASCII (or NUL) makes the text "exotic": its byte and the rest of the key are 0xFF, a run of equal keys that holds one is ordered
    /// by the comparer itself, and at the end every neighbour pair is checked with the comparer; if any pair is out of order (a letter
    /// outside ASCII whose upper case would be ASCII: none is known, .NET keeps U+0131 and U+017F apart from I and S, and U+212A from K),
    /// the whole set is sorted by the comparer as before (<paramref name="forceFallback"/> takes that path, for the check).
    /// </remarks>
    internal static int[] TextRanks(string[] texts, bool forceFallback = false)
    {
        int n = texts.Length;
        var rank = new int[n];
        if (n == 0) return rank;
        var order = new int[n];
        for (int i = 0; i < n; i++) order[i] = i;
        var sorter = new PrefixSorter(texts, order);
        sorter.Run();
        Prof.Mark(sorter.Exotic ? "ranks-prefix-sort (exotic)" : "ranks-prefix-sort");
        var same = sorter.Same;
        if (sorter.Exotic || forceFallback)
        {
            var cmp = StringComparer.OrdinalIgnoreCase;
            for (int k = 1; k < n; k++)
            {
                int c = cmp.Compare(texts[order[k - 1]], texts[order[k]]);
                if (c > 0 || forceFallback)
                {
                    for (int i = 0; i < n; i++) order[i] = i;
                    var keys = (string[])texts.Clone();
                    Array.Sort(keys, order, cmp);
                    for (int j = 1; j < n; j++) same[j] = cmp.Compare(keys[j - 1], keys[j]) == 0;
                    break;
                }
                same[k] = c == 0;
            }
        }
        int r = 0;
        rank[order[0]] = 0;
        for (int k = 1; k < n; k++)
        {
            if (!same[k]) r++;
            rank[order[k]] = r;
        }
        return rank;
    }

    /// <summary>The most-significant-digit sort of <see cref="TextRanks"/>: 64-bit keys of eight characters, a run of equal keys by the next eight.</summary>
    sealed class PrefixSorter(string[] texts, int[] order)
    {
        readonly ulong[] _keys = new ulong[order.Length];
        ulong[]? _tmpKeys;
        int[]? _tmpOrder;
        int[]? _count;

        /// <summary><c>Same[k]</c>: the text at position k equals the one before it ignoring case (only for texts that are not exotic).</summary>
        public bool[] Same { get; } = new bool[order.Length];
        public bool Exotic { get; private set; }

        public void Run()
        {
            // the keys of the first two levels and the lengths, read in text order: reading them through the shuffled order costs a
            // cache miss per text (most of the 220 ms of the first version of this sort on the 1M file)
            int n = order.Length;
            var second = new ulong[n];
            var length = new int[n];
            for (int i = 0; i < n; i++)
            {
                var t = texts[i];
                length[i] = t.Length;
                _keys[i] = Key(t, 0);
                second[i] = t.Length > 8 ? Key(t, 8) : 0;
            }
            var stack = new Stack<(int Start, int End, int Offset)>();
            stack.Push((0, order.Length, 0));
            while (stack.TryPop(out var range))
            {
                var (start, end, offset) = range;
            Prof.Count(offset == 0 ? "level0" : "deeper", end - start);
                if (offset == 8) for (int k = start; k < end; k++) _keys[k] = second[order[k]];
                else if (offset > 8) for (int k = start; k < end; k++) _keys[k] = Key(texts[order[k]], offset);
                SortPairs(start, end);
                for (int a = start; a < end;)
                {
                    int b = a + 1;
                    ulong key = _keys[a];
                    while (b < end && _keys[b] == key) b++;
                    if (b - a > 1)
                    {
                        if ((key & 0xFF) == 0xFF)
                        {
                            // a character outside ASCII in this chunk: the comparer orders the run (Same is set by the final pass)
                            Array.Sort(order, a, b - a, Comparer<int>.Create((x, y) => StringComparer.OrdinalIgnoreCase.Compare(texts[x], texts[y])));
                        }
                        else
                        {
                            bool longer = false;
                            for (int k = a; k < b && !longer; k++) longer = length[order[k]] > offset + 8;
                            if (longer) stack.Push((a, b, offset + 8));
                            else for (int k = a + 1; k < b; k++) Same[k] = true;
                        }
                    }
                    a = b;
                }
            }
        }

        ulong Key(string s, int offset)
        {
            ulong key = 0;
            for (int j = 0; j < 8; j++)
            {
                int p = offset + j;
                if (p >= s.Length) { key <<= 8; continue; }
                char c = s[p];
                if (c >= 0x80 || c == 0)
                {
                    Exotic = true;
                    if (c != 0) return j == 0 ? ulong.MaxValue : (key << (8 * (8 - j))) | (ulong.MaxValue >> (8 * j));
                }
                if (c is >= 'a' and <= 'z') c = (char)(c - 32);
                key = key << 8 | c;
            }
            return key;
        }

        /// <summary>Orders <c>order[start..end)</c> by <c>_keys</c>; equal keys in any order.</summary>
        void SortPairs(int start, int end)
        {
            int n = end - start;
            if (n < 2) return;
            if (n < 4096) { Array.Sort(_keys, order, start, n); return; }
            ulong or = 0, and = ulong.MaxValue;
            for (int k = start; k < end; k++) { or |= _keys[k]; and &= _keys[k]; }
            ulong varies = or ^ and;
            var tmpKeys = _tmpKeys ??= new ulong[order.Length];
            var tmpOrder = _tmpOrder ??= new int[order.Length];
            var count = _count ??= new int[1 << 16];
            for (int shift = 0; shift < 64; shift += 16)
            {
                if (((varies >> shift) & 0xFFFF) == 0) continue;
                Array.Clear(count);
                for (int k = start; k < end; k++) count[(int)((_keys[k] >> shift) & 0xFFFF)]++;
                int sum = start;
                for (int d = 0; d < count.Length; d++) { int c = count[d]; count[d] = sum; sum += c; }
                for (int k = start; k < end; k++)
                {
                    int to = count[(int)((_keys[k] >> shift) & 0xFFFF)]++;
                    tmpKeys[to] = _keys[k];
                    tmpOrder[to] = order[k];
                }
                Array.Copy(tmpKeys, start, _keys, start, n);
                Array.Copy(tmpOrder, start, order, start, n);
            }
        }
    }

    /// <summary>Stable LSD radix sort of <paramref name="order"/> (indices into <paramref name="keys"/>) by key, 16 bits a pass.</summary>
    static void RadixByKey(ulong[] keys, int[] order)
    {
        int n = order.Length;
        if (n < 2) return;
        ulong or = 0, and = ulong.MaxValue;
        foreach (var k in keys) { or |= k; and &= k; }
        ulong varies = or ^ and;
        var tmp = new int[n];
        var count = new int[1 << 16];
        for (int shift = 0; shift < 64; shift += 16)
        {
            if (((varies >> shift) & 0xFFFF) == 0) continue;
            Array.Clear(count);
            for (int i = 0; i < n; i++) count[(int)((keys[order[i]] >> shift) & 0xFFFF)]++;
            int sum = 0;
            for (int d = 0; d < count.Length; d++) { int c = count[d]; count[d] = sum; sum += c; }
            for (int i = 0; i < n; i++) { int o = order[i]; tmp[count[(int)((keys[o] >> shift) & 0xFFFF)]++] = o; }
            Array.Copy(tmp, order, n);
        }
    }

    /// <summary>Stable counting pass over the class (0..4).</summary>
    static void ByClass(byte[] cls, int[] order)
    {
        int n = order.Length;
        if (n == 0) return;
        Span<int> count = stackalloc int[5];
        for (int i = 0; i < n; i++) count[cls[order[i]]]++;
        if (count.IndexOfAnyExcept(0) is int only && count[only] == n) return;   // one class: nothing to do
        int sum = 0;
        for (int d = 0; d < 5; d++) { int c = count[d]; count[d] = sum; sum += c; }
        var tmp = new int[n];
        for (int i = 0; i < n; i++) { int o = order[i]; tmp[count[cls[o]]++] = o; }
        Array.Copy(tmp, order, n);
    }

    /// <summary>The rows of <paramref name="rows"/> (in their order) whose shown text in <paramref name="col"/> contains <paramref name="needle"/>, ignoring case.</summary>
    public static int[] Filter(GridSheet sheet, int col, ReadOnlySpan<int> rows, string needle)
    {
        var store = sheet.Store;
        var pool = store.Strings;
        var verdict = new sbyte[pool.Count];   // per pool id: 0 not judged, 1 kept, -1 not
        var column = store.ColumnAt(sheet.Sheet, col);
        var kept = new List<int>(Math.Min(rows.Length, 1 << 16));
        for (int i = 0; i < rows.Length; i++)
        {
            int row = rows[i];
            var b = column?.BlockAt(row >> ColumnStore.Shift);
            if (b is null) continue;
            int k = row & ColumnStore.Mask;
            var kind = (CellKind)(b.Kinds[k] & ColumnStore.KindMask);
            if (kind == CellKind.Empty) continue;
            bool keep;
            if (kind == CellKind.Text)
            {
                int id = b.Ints![k];
                if (verdict[id] == 0) verdict[id] = GridSheet.ShowText(pool[id]).Contains(needle, StringComparison.OrdinalIgnoreCase) ? (sbyte)1 : (sbyte)-1;
                keep = verdict[id] > 0;
            }
            else keep = sheet.Format.Shown(row, col, store.Read(b, k), out _).Contains(needle, StringComparison.OrdinalIgnoreCase);
            if (keep) kept.Add(row);
        }
        return [.. kept];
    }
}

/// <summary>Phase times of the profile build (<c>-p:SheetsProfile=true</c>, symbol PROFILE); every call vanishes from a timed build.</summary>
static class Prof
{
#if PROFILE
    static long s_last;
    static readonly List<string> s_lines = [];
    static readonly Dictionary<string, long> s_counts = [];
#endif

    [System.Diagnostics.Conditional("PROFILE")]
    public static void Start()
    {
#if PROFILE
        s_last = System.Diagnostics.Stopwatch.GetTimestamp();
#endif
    }

    [System.Diagnostics.Conditional("PROFILE")]
    public static void Mark(string phase)
    {
#if PROFILE
        long now = System.Diagnostics.Stopwatch.GetTimestamp();
        s_lines.Add(FormattableString.Invariant($"{phase} {(now - s_last) * 1000.0 / System.Diagnostics.Stopwatch.Frequency:F1} ms"));
        s_last = now;
#endif
    }

    [System.Diagnostics.Conditional("PROFILE")]
    public static void Count(string what, int n)
    {
#if PROFILE
        s_counts[what] = s_counts.GetValueOrDefault(what) + n;
#endif
    }

    /// <summary>The phases since the last call, one line (empty in a timed build).</summary>
    public static string Take()
    {
#if PROFILE
        var line = string.Join(", ", s_lines.Concat(s_counts.Select(kv => $"{kv.Key} {kv.Value}")));
        s_lines.Clear();
        s_counts.Clear();
        return line;
#else
        return "";
#endif
    }
}
