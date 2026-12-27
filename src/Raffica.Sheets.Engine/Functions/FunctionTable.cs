namespace Raffica.Sheets.Engine.Formulas;

/// <summary>How a function takes an argument.</summary>
internal enum ArgumentKind
{
    /// <summary>One value; an array or range makes the function calculate each of its values.</summary>
    Value,

    /// <summary>A range or array as a whole.</summary>
    Array,

    /// <summary>The range itself, not what is in it.</summary>
    Reference,

    /// <summary>Calculated only when it is needed.</summary>
    Lazy,
}

/// <summary>
/// A function of a formula. <paramref name="Prefix"/> stands in front of the name in a file. The last entry of <paramref name="Arguments"/> repeats.
/// </summary>
internal sealed record FunctionInfo(string Name, string Prefix, int MinArguments, int MaxArguments, bool IsVolatile, ArgumentKind[] Arguments);

/// <summary>The functions that Raffica Sheets knows. Argument counts and prefixes are what Excel 16 takes and writes (probed 2026-12-27).</summary>
internal static class FunctionTable
{
    /// <summary>The most names one LET declares.</summary>
    public const int MaxLetNames = 126;

    private const int Many = 255;
    private const string Newer = "_xlfn.";
    private const string NewerSheet = "_xlfn._xlws.";

    private const ArgumentKind V = ArgumentKind.Value;
    private const ArgumentKind A = ArgumentKind.Array;
    private const ArgumentKind R = ArgumentKind.Reference;
    private const ArgumentKind L = ArgumentKind.Lazy;

    private static readonly FunctionInfo[] s_all =
    [
        Of("IF", 2, 3, V, L),
        Of("IFERROR", 2, 2, V, L),
        Of("IFNA", Newer, 2, 2, V, L),
        Of("AND", 1, Many, A),
        Of("OR", 1, Many, A),
        Of("NOT", 1, 1, V),
        Of("SUM", 1, Many, A),
        Of("MIN", 1, Many, A),
        Of("MAX", 1, Many, A),
        Of("COUNT", 1, Many, A),
        Of("COUNTA", 1, Many, A),
        Of("AVERAGE", 1, Many, A),
        Of("ABS", 1, 1, V),
        Of("INT", 1, 1, V),
        Of("MOD", 2, 2, V),
        Of("ROUND", 2, 2, V),
        Of("ISBLANK", 1, 1, V),
        Of("ISNUMBER", 1, 1, V),
        Of("ISTEXT", 1, 1, V),
        Of("ISERROR", 1, 1, V),
        Of("LEFT", 1, 2, V),
        Of("RIGHT", 1, 2, V),
        Of("MID", 3, 3, V),
        Of("FIND", 2, 3, V),
        Of("SEARCH", 2, 3, V),
        Of("TRIM", 1, 1, V),
        Of("SUBSTITUTE", 3, 4, V),
        Of("LEN", 1, 1, V),
        Of("UPPER", 1, 1, V),
        Of("LOWER", 1, 1, V),
        Of("CONCAT", Newer, 1, 254, A),
        Of("CONCATENATE", 1, Many, V),
        Of("REPT", 2, 2, V),
        Of("HEX2DEC", 1, 1, V),
        Volatile("NOW", 0, 0),
        Volatile("TODAY", 0, 0),
        Of("YEAR", 1, 1, V),
        Of("MONTH", 1, 1, V),
        Of("DAY", 1, 1, V),
        Of("HOUR", 1, 1, V),
        Of("MINUTE", 1, 1, V),
        Of("SECOND", 1, 1, V),
        Of("DATE", 3, 3, V),
        Of("XLOOKUP", Newer, 3, 6, V, A, A, L, V),
        Of("VLOOKUP", 3, 4, V, A, V),
        Of("INDEX", 2, 4, A, V),
        Of("MATCH", 2, 3, V, A, V),
        Of("XMATCH", Newer, 2, 4, V, A, V),
        Volatile("OFFSET", 3, 5, R, V),
        Volatile("INDIRECT", 1, 2, V),
        Of("ROW", 0, 1, R),
        Of("COLUMN", 0, 1, R),
        Of("ROWS", 1, 1, A),
        Of("COLUMNS", 1, 1, A),
        Of("COUNTIF", 2, 2, A, V),
        Of("COUNTIFS", 2, 254, Pattern(254, [], [A, V])),
        Of("SUMIF", 2, 3, A, V, A),
        Of("SUMIFS", 3, Many, Pattern(Many, [A], [A, V])),
        Of("SUBTOTAL", 2, Many, V, R),
        Of("FILTER", NewerSheet, 2, 3, A, A, L),
        Of("UNIQUE", Newer, 1, 3, A, V),
        Of("SORT", NewerSheet, 1, 4, A, V),
        Of("SORTBY", Newer, 2, 253, Pattern(253, [A], [A, V])),
        Of("SEQUENCE", Newer, 1, 4, V),
        Of("LET", Newer, 3, (2 * MaxLetNames) + 1, L),
    ];

    private static readonly Dictionary<string, FunctionInfo>.AlternateLookup<ReadOnlySpan<char>> s_byName =
        s_all.ToDictionary(function => function.Name, StringComparer.OrdinalIgnoreCase).GetAlternateLookup<ReadOnlySpan<char>>();

    public static IReadOnlyList<FunctionInfo> All => s_all;

    /// <summary>The function of a name without prefixes, in any case of letters.</summary>
    public static FunctionInfo? Find(ReadOnlySpan<char> name) => s_byName.TryGetValue(name, out var function) ? function : null;

    /// <summary>Whether the function takes this many arguments: some take only whole pairs.</summary>
    public static bool Takes(FunctionInfo function, int count) =>
        count >= function.MinArguments && count <= function.MaxArguments && function.Name switch
        {
            "COUNTIFS" => count % 2 == 0,
            "SUMIFS" or "LET" => count % 2 == 1,
            "SORTBY" => count == 2 || count % 2 == 1,
            _ => true,
        };

    // The first arguments, then the pair over and over.
    private static ArgumentKind[] Pattern(int length, ArgumentKind[] first, ArgumentKind[] pair) =>
        [.. first, .. Enumerable.Range(0, length - first.Length).Select(i => pair[i % pair.Length])];

    private static FunctionInfo Of(string name, int min, int max, params ArgumentKind[] arguments) => new(name, "", min, max, false, arguments);

    private static FunctionInfo Of(string name, string prefix, int min, int max, params ArgumentKind[] arguments) => new(name, prefix, min, max, false, arguments);

    private static FunctionInfo Volatile(string name, int min, int max, params ArgumentKind[] arguments) => new(name, "", min, max, true, arguments);
}
