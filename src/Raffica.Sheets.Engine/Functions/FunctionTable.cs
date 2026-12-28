using System.Collections.Frozen;
using Raffica.Sheets.Engine.Calculation;
using Raffica.Sheets.Engine.Functions;
using Raffica.Sheets.Engine.Values;

namespace Raffica.Sheets.Engine.Formulas;

/// <summary>Calculates a function from the trees of its arguments, as many as the function takes.</summary>
internal delegate FormulaValue FunctionBody(EvaluationContext context, ReadOnlySpan<Node> arguments);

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
internal sealed record FunctionInfo(string Name, string Prefix, int MinArguments, int MaxArguments, bool IsVolatile, ArgumentKind[] Arguments)
{
    /// <summary>Null for a function that is not calculated yet: a formula with it is refused.</summary>
    public FunctionBody? Body { get; init; }
}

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
        Of("IF", 2, 3, V, L) with { Body = LogicFunctions.If },
        Of("IFERROR", 2, 2, V, L) with { Body = LogicFunctions.IfError },
        Of("IFNA", Newer, 2, 2, V, L) with { Body = LogicFunctions.IfNa },
        Of("AND", 1, Many, A) with { Body = LogicFunctions.And },
        Of("OR", 1, Many, A) with { Body = LogicFunctions.Or },
        Of("NOT", 1, 1, V) with { Body = LogicFunctions.Not },
        Of("SUM", 1, Many, A) with { Body = MathFunctions.Sum },
        Of("MIN", 1, Many, A) with { Body = MathFunctions.Min },
        Of("MAX", 1, Many, A) with { Body = MathFunctions.Max },
        Of("COUNT", 1, Many, A) with { Body = MathFunctions.Count },
        Of("COUNTA", 1, Many, A) with { Body = MathFunctions.CountA },
        Of("AVERAGE", 1, Many, A) with { Body = MathFunctions.Average },
        Of("ABS", 1, 1, V) with { Body = MathFunctions.Abs },
        Of("INT", 1, 1, V) with { Body = MathFunctions.Int },
        Of("MOD", 2, 2, V) with { Body = MathFunctions.Mod },
        Of("ROUND", 2, 2, V) with { Body = MathFunctions.Round },
        Of("ISBLANK", 1, 1, V) with { Body = InfoFunctions.IsBlank },
        Of("ISNUMBER", 1, 1, V) with { Body = InfoFunctions.IsNumber },
        Of("ISTEXT", 1, 1, V) with { Body = InfoFunctions.IsText },
        Of("ISERROR", 1, 1, V) with { Body = InfoFunctions.IsError },
        Of("LEFT", 1, 2, V) with { Body = TextFunctions.Left },
        Of("RIGHT", 1, 2, V) with { Body = TextFunctions.Right },
        Of("MID", 3, 3, V) with { Body = TextFunctions.Mid },
        Of("FIND", 2, 3, V) with { Body = TextFunctions.Find },
        Of("SEARCH", 2, 3, V) with { Body = TextFunctions.Search },
        Of("TRIM", 1, 1, V) with { Body = TextFunctions.Trim },
        Of("SUBSTITUTE", 3, 4, V) with { Body = TextFunctions.Substitute },
        Of("LEN", 1, 1, V) with { Body = TextFunctions.Len },
        Of("UPPER", 1, 1, V) with { Body = TextFunctions.Upper },
        Of("LOWER", 1, 1, V) with { Body = TextFunctions.Lower },
        Of("CONCAT", Newer, 1, 254, A) with { Body = TextFunctions.Concat },
        Of("CONCATENATE", 1, Many, V) with { Body = TextFunctions.Concatenate },
        Of("REPT", 2, 2, V) with { Body = TextFunctions.Rept },
        Of("HEX2DEC", 1, 1, V) with { Body = TextFunctions.HexToDecimal },
        Volatile("NOW", 0, 0) with { Body = DateFunctions.Now },
        Volatile("TODAY", 0, 0) with { Body = DateFunctions.Today },
        Of("YEAR", 1, 1, V) with { Body = DateFunctions.Year },
        Of("MONTH", 1, 1, V) with { Body = DateFunctions.Month },
        Of("DAY", 1, 1, V) with { Body = DateFunctions.Day },
        Of("HOUR", 1, 1, V) with { Body = DateFunctions.Hour },
        Of("MINUTE", 1, 1, V) with { Body = DateFunctions.Minute },
        Of("SECOND", 1, 1, V) with { Body = DateFunctions.Second },
        Of("DATE", 3, 3, V) with { Body = DateFunctions.Date },
        Of("XLOOKUP", Newer, 3, 6, V, A, A, L, V) with { Body = LookupFunctions.XLookup },
        Of("VLOOKUP", 3, 4, V, A, V) with { Body = LookupFunctions.VLookup },
        Of("INDEX", 2, 4, A, V) with { Body = LookupFunctions.Index },
        Of("MATCH", 2, 3, V, A, V) with { Body = LookupFunctions.Match },
        Of("XMATCH", Newer, 2, 4, V, A, V) with { Body = LookupFunctions.XMatch },
        Volatile("OFFSET", 3, 5, R, V) with { Body = LookupFunctions.Offset },
        Volatile("INDIRECT", 1, 2, V) with { Body = LookupFunctions.Indirect },
        Of("ROW", 0, 1, R) with { Body = LookupFunctions.Row },
        Of("COLUMN", 0, 1, R) with { Body = LookupFunctions.Column },
        Of("ROWS", 1, 1, A) with { Body = LookupFunctions.Rows },
        Of("COLUMNS", 1, 1, A) with { Body = LookupFunctions.Columns },
        Of("COUNTIF", 2, 2, A, V) with { Body = CriteriaFunctions.CountIf },
        Of("COUNTIFS", 2, 254, Pattern(254, [], [A, V])) with { Body = CriteriaFunctions.CountIfs },
        Of("SUMIF", 2, 3, A, V, A) with { Body = CriteriaFunctions.SumIf },
        Of("SUMIFS", 3, Many, Pattern(Many, [A], [A, V])) with { Body = CriteriaFunctions.SumIfs },
        Of("SUBTOTAL", 2, Many, V, R) with { Body = ArrayFunctions.Subtotal },
        Of("FILTER", NewerSheet, 2, 3, A, A, L) with { Body = ArrayFunctions.Filter },
        Of("UNIQUE", Newer, 1, 3, A, V) with { Body = ArrayFunctions.Unique },
        Of("SORT", NewerSheet, 1, 4, A, V) with { Body = ArrayFunctions.Sort },
        Of("SORTBY", Newer, 2, 253, Pattern(253, [A], [A, V])) with { Body = ArrayFunctions.SortBy },
        Of("SEQUENCE", Newer, 1, 4, V) with { Body = ArrayFunctions.Sequence },
        Of("LET", Newer, 3, (2 * MaxLetNames) + 1, L),
    ];

    private static readonly Dictionary<string, FunctionInfo>.AlternateLookup<ReadOnlySpan<char>> s_byName =
        s_all.ToDictionary(function => function.Name, StringComparer.OrdinalIgnoreCase).GetAlternateLookup<ReadOnlySpan<char>>();

    public static IReadOnlyList<FunctionInfo> All => s_all;

    /// <summary>
    /// What stands in a file in front of a function that is none of <see cref="All"/>, given by its name in upper case: without it Excel does not know a newer one.
    /// </summary>
    public static string PrefixOf(string name) => OtherNames.Newer.Contains(name) ? Newer : "";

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

    /// <summary>The functions that are not calculated yet and have a prefix in a file, as Excel 16 writes them (probed 2026-12-28 with all its functions).</summary>
    private static class OtherNames
    {
        public static readonly FrozenSet<string> Newer = (
            "ACOT ACOTH AGGREGATE ARABIC ARRAYTOTEXT BASE BETA.DIST BETA.INV BINOM.DIST BINOM.DIST.RANGE BINOM.INV BITAND BITLSHIFT BITOR BITRSHIFT " +
            "BITXOR BYCOL BYROW CEILING.MATH CEILING.PRECISE CHISQ.DIST CHISQ.DIST.RT CHISQ.INV CHISQ.INV.RT CHISQ.TEST CHOOSECOLS CHOOSEROWS COMBINA " +
            "CONFIDENCE.NORM CONFIDENCE.T COT COTH COVARIANCE.P COVARIANCE.S CSC CSCH DAYS DECIMAL DETECTLANGUAGE DROP ENCODEURL ERF.PRECISE ERFC.PRECISE " +
            "EXPAND EXPON.DIST F.DIST F.DIST.RT F.INV F.INV.RT F.TEST FIELDVALUE FILTERXML FLOOR.MATH FLOOR.PRECISE FORECAST.ETS FORECAST.ETS.CONFINT " +
            "FORECAST.ETS.SEASONALITY FORECAST.ETS.STAT FORECAST.LINEAR FORMULATEXT GAMMA GAMMA.DIST GAMMA.INV GAMMALN.PRECISE GAUSS GROUPBY HSTACK " +
            "HYPGEOM.DIST IFS IMAGE IMCOSH IMCOT IMCSC IMCSCH IMPORTCSV IMPORTTEXT IMSEC IMSECH IMSINH IMTAN ISFORMULA ISOMITTED ISOWEEKNUM LAMBDA " +
            "LOGNORM.DIST LOGNORM.INV MAKEARRAY MAP MAXIFS MINIFS MODE.MULT MODE.SNGL MUNIT NEGBINOM.DIST NORM.DIST NORM.INV NORM.S.DIST NORM.S.INV " +
            "NUMBERVALUE PDURATION PERCENTILE.EXC PERCENTILE.INC PERCENTOF PERCENTRANK.EXC PERCENTRANK.INC PERMUTATIONA PHI PIVOTBY POISSON.DIST " +
            "QUARTILE.EXC QUARTILE.INC RANDARRAY RANK.AVG RANK.EQ REDUCE REGEXEXTRACT REGEXREPLACE REGEXTEST RRI SCAN SEC SECH SHEET SHEETS SKEW.P " +
            "STDEV.P STDEV.S STOCKHISTORY SWITCH T.DIST T.DIST.2T T.DIST.RT T.INV T.INV.2T T.TEST TAKE TEXTAFTER TEXTBEFORE TEXTJOIN TEXTSPLIT TOCOL " +
            "TOROW TRANSLATE TRIMRANGE UNICHAR UNICODE VALUETOTEXT VAR.P VAR.S VSTACK WEBSERVICE WEIBULL.DIST WRAPCOLS WRAPROWS XOR Z.TEST")
            .Split(' ').ToFrozenSet(StringComparer.Ordinal);
    }

    // The first arguments, then the pair over and over.
    private static ArgumentKind[] Pattern(int length, ArgumentKind[] first, ArgumentKind[] pair) =>
        [.. first, .. Enumerable.Range(0, length - first.Length).Select(i => pair[i % pair.Length])];

    private static FunctionInfo Of(string name, int min, int max, params ArgumentKind[] arguments) => new(name, "", min, max, false, arguments);

    private static FunctionInfo Of(string name, string prefix, int min, int max, params ArgumentKind[] arguments) => new(name, prefix, min, max, false, arguments);

    private static FunctionInfo Volatile(string name, int min, int max, params ArgumentKind[] arguments) => new(name, "", min, max, true, arguments);
}
