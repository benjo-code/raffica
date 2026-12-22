using System.Text;
using System.Text.RegularExpressions;

namespace SheetsTestData;

static class Names
{
    public const int Seed = 4242;
    public const int Rows50k = 50_000;
    public const int Rows1m = 1_000_000;
    public const string Csv50k = "firewall-50k.csv";
    public const string Csv50kDe1252 = "firewall-50k-de-1252.csv";
    public const string Csv50kDeBom = "firewall-50k-de-utf8bom.csv";
    public const string Csv1m = "firewall-1m.csv";
    public const string Tsv = "firewall-50k.values.tsv";
    public const string Rules = "rules.xlsx";
    public const string Formulas = "formulas.xlsx";
    public const string Formulas1m = "formulas-1m.xlsx";
    public const string Manifest = "manifest.json";

    /// <summary>The hashed files in manifest order (ordinal sorted when written).</summary>
    public static readonly string[] Hashed = [Csv50k, Csv50kDe1252, Csv50kDeBom, Csv1m, Tsv, Rules, Formulas, Formulas1m];
}

/// <summary>FNV-1a, 64 bit: every number derived from text or from (seed, index) goes through it, never string.GetHashCode.</summary>
static class Fnv
{
    public static ulong Hash(ReadOnlySpan<byte> bytes)
    {
        ulong h = 14695981039346656037UL;
        foreach (var b in bytes) { h ^= b; h *= 1099511628211UL; }
        return h;
    }

    public static ulong Hash(string text) => Hash(Encoding.UTF8.GetBytes(text));

    public static ulong Of(ulong seed, long index)
    {
        Span<byte> b = stackalloc byte[16];
        BitConverter.TryWriteBytes(b, seed);
        BitConverter.TryWriteBytes(b[8..], index);
        return Hash(b);
    }
}

/// <summary>splitmix64 over an FNV-seeded state: a pure function of the seed, the same on every machine.</summary>
sealed class Rng
{
    ulong _s;
    public Rng(ulong seed) => _s = seed;

    public ulong Next64()
    {
        ulong z = _s += 0x9E3779B97F4A7C15UL;
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        return z ^ (z >> 31);
    }

    public int Next(int n) => (int)(Next64() % (ulong)n);
    public int Range(int lo, int hi) => lo + Next(hi - lo + 1);
    public T Pick<T>(IReadOnlyList<T> list) => list[Next(list.Count)];
}

static class Enc
{
    public static readonly UTF8Encoding Utf8 = new(false);
    public static readonly UTF8Encoding Utf8Bom = new(true);

    /// <summary>Windows-1252 the way Excel writes it: a character it cannot hold becomes '?'.</summary>
    public static Encoding Win1252 { get; } = Make(EncoderFallback.ReplacementFallback);
    static Encoding Strict { get; } = Make(EncoderFallback.ExceptionFallback);

    static Encoding Make(EncoderFallback fallback)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        return Encoding.GetEncoding(1252, fallback, DecoderFallback.ExceptionFallback);
    }

    /// <summary>What a cell reads as after a round trip through Windows-1252: each character (code point) it cannot hold is one '?'.</summary>
    public static string Map1252(string text)
    {
        if (text.All(c => c < 0x80)) return text;
        var sb = new StringBuilder();
        foreach (var rune in text.EnumerateRunes())
        {
            var s = rune.ToString();
            try { Strict.GetBytes(s); sb.Append(s); }
            catch (EncoderFallbackException) { sb.Append('?'); }
        }
        return sb.ToString();
    }
}

/// <summary>The kinds of awkward values of spec section 4.1, decided from the column and the cell text alone.</summary>
static partial class Kinds
{
    public static readonly string[] All =
    [
        "ipv4", "ipv6", "subnet", "addressRange", "any", "list", "portRange", "leadingZeroPort", "versionLike", "longId",
        "leadingEquals", "leadingPlus", "leadingMinus", "leadingAt", "comma", "quote", "semicolon", "umlaut", "emoji",
        "multilineComment", "isoDate", "germanDate", "emptyCell", "trailingEmptyColumn",
    ];

    const string Ip = @"(?:\d{1,3}(?:\.\d{1,3}){3})";
    static readonly Regex s_ipv4 = new("^" + Ip + "$");
    static readonly Regex s_ipv6 = new("^[0-9a-f]{1,4}(?::[0-9a-f]{0,4}){2,7}$");
    static readonly Regex s_subnet = new("^" + Ip + @"/\d{1,2}$");
    static readonly Regex s_range = new("^" + Ip + "-" + Ip + "$");
    static readonly Regex s_portRange = new(@"^\d+-\d+$");
    static readonly Regex s_leadingZero = new(@"^0\d+$");
    static readonly Regex s_version = new(@"^(?:\d+\.\d*[1-9]0+|\d+\.\d+\.\d+)$");
    static readonly Regex s_longId = new(@"^\d{16,}$");
    static readonly Regex s_iso = new(@"^\d{4}-\d{2}-\d{2}$");
    static readonly Regex s_german = new(@"^\d{2}\.\d{2}\.\d{4}$");

    public static IEnumerable<string> Of(int col, string t)
    {
        if (col == 16) { if (t.Length == 0) yield return "trailingEmptyColumn"; yield break; }
        if (t.Length == 0) { yield return "emptyCell"; yield break; }
        if (col is 5 or 7)
        {
            if (t == "any") yield return "any";
            else if (t.Contains(", ") && t.Split(", ").Length >= 2) yield return "list";
            else if (s_ipv4.IsMatch(t)) yield return "ipv4";
            else if (s_subnet.IsMatch(t)) yield return "subnet";
            else if (s_range.IsMatch(t)) yield return "addressRange";
            else if (s_ipv6.IsMatch(t)) yield return "ipv6";
        }
        if (col is 8 or 9 or 10 && t == "any") yield return "any";
        if (col == 9)
        {
            if (s_portRange.IsMatch(t)) yield return "portRange";
            if (s_leadingZero.IsMatch(t)) yield return "leadingZeroPort";
        }
        if (col == 0 && s_longId.IsMatch(t)) yield return "longId";
        if (col == 1)
        {
            if (t.Contains(',')) yield return "comma";
            if (t.Contains('"')) yield return "quote";
            if (t.Contains(';')) yield return "semicolon";
            if (t.IndexOfAny(['ä', 'ö', 'ü', 'Ä', 'Ö', 'Ü', 'ß']) >= 0) yield return "umlaut";
            if (t.Any(char.IsSurrogate)) yield return "emoji";
        }
        if (col == 15)
        {
            if (s_version.IsMatch(t)) yield return "versionLike";
            if (t[0] == '=') yield return "leadingEquals";
            if (t[0] == '+') yield return "leadingPlus";
            if (t[0] == '-') yield return "leadingMinus";
            if (t[0] == '@') yield return "leadingAt";
            if (t.Contains('\n')) yield return "multilineComment";
        }
        if (col is 13 or 14)
        {
            if (s_iso.IsMatch(t)) yield return "isoDate";
            if (s_german.IsMatch(t)) yield return "germanDate";
        }
    }
}

static class Awkward
{
    public const int Listed = 200;
    public const int Minimum = 20;

    /// <summary>Counts every kind and lists the first <see cref="Listed"/> positions ("row:col", row 0 is the header, row-major order).</summary>
    public static (Dictionary<string, int> Counts, Dictionary<string, List<string>> Positions) Scan(IEnumerable<string[]> rows)
    {
        var counts = Kinds.All.ToDictionary(k => k, _ => 0);
        var pos = Kinds.All.ToDictionary(k => k, _ => new List<string>());
        int r = 0;
        foreach (var row in rows)
        {
            for (int c = 0; c < row.Length; c++)
                foreach (var k in Kinds.Of(c, row[c]))
                {
                    counts[k]++;
                    if (pos[k].Count < Listed) pos[k].Add(r + ":" + c);
                }
            r++;
        }
        return (counts, pos);
    }
}
