using System.Collections.Frozen;

namespace Raffica.Sheets.Engine.Formulas;

/// <summary>
/// Which ranges of a formula that is no array formula are read as a whole, as in "SUM(C5:C9)". Any other one stands for its cell in the row or column of the
/// formula ("C5:C9*2"), which Excel shows as "@C5:C9".
/// </summary>
internal static class WholeRanges
{
    /// <summary>
    /// What each argument of a function does with a range, the last one for all that follow, as Excel shows it (probed 2026-12-28). 'a': takes all of it, also behind an
    /// operator ("SUMPRODUCT(C5:C9*2)"). 'r': takes all of it when nothing else stands in the argument. 'l': one value, but all of them inside an 'a'. 'v': one value.
    /// </summary>
    private static readonly FrozenDictionary<string, string>.AlternateLookup<ReadOnlySpan<char>> s_uses = new (string Uses, string Functions)[]
    {
        ("a", "ROWS COLUMNS SUMPRODUCT MODE MODE.SNGL CORREL COVAR COVARIANCE.P COVARIANCE.S PEARSON RSQ SLOPE INTERCEPT STEYX FREQUENCY MMULT MINVERSE MDETERM FTEST " +
            "F.TEST CHITEST CHISQ.TEST SUMX2MY2 SUMX2PY2 SUMXMY2 VSTACK HSTACK"),
        ("aaar", "TREND GROWTH"),
        ("aaav", "SORT"),
        ("aal", "TTEST T.TEST PROB"),
        ("aar", "LINEST LOGEST"),
        ("aav", "FILTER"),
        ("aavav", "SORTBY"),
        ("al", "IRR MIRR ARRAYTOTEXT"),
        ("av", "INDEX UNIQUE TAKE DROP CHOOSECOLS CHOOSEROWS TOCOL TOROW WRAPROWS WRAPCOLS EXPAND"),
        ("l", "NOT ABS INT MOD ROUND ISBLANK ISNUMBER ISTEXT ISERROR LEFT RIGHT MID FIND SEARCH TRIM SUBSTITUTE LEN UPPER LOWER CONCATENATE REPT YEAR MONTH DATE TEXT " +
            "EXACT SQRT INDIRECT TYPE"),
        ("la", "FORECAST FORECAST.LINEAR LOOKUP"),
        ("lal", "XMATCH"),
        ("llar", "AGGREGATE"),
        ("lr", "MATCH SUBTOTAL NPV"),
        ("lrl", "RANK RANK.EQ RANK.AVG"),
        ("r", "AND OR SUM MIN MAX COUNT COUNTA AVERAGE CONCAT HEX2DEC ROW COLUMN MEDIAN STDEV STDEV.S STDEV.P STDEVP STDEVA VAR VAR.S VAR.P VARP VARA PRODUCT SUMSQ " +
            "AVERAGEA MAXA MINA AVEDEV DEVSQ GEOMEAN HARMEAN SKEW KURT COUNTBLANK XNPV XIRR DSUM DCOUNT DCOUNTA DGET DAVERAGE DMAX DMIN DPRODUCT GCD LCM XOR AREAS ISREF " +
            "NETWORKDAYS WORKDAY SERIESSUM MULTINOMIAL N T ISFORMULA FORMULATEXT SHEET"),
        ("rl", "OFFSET COUNTIF LARGE SMALL QUARTILE QUARTILE.INC QUARTILE.EXC PERCENTILE PERCENTILE.INC PERCENTILE.EXC PERCENTRANK PERCENTRANK.INC PERCENTRANK.EXC " +
            "TRIMMEAN ZTEST Z.TEST"),
        ("rlr", "SUMIF AVERAGEIF TEXTJOIN"),
        ("rlrl", "COUNTIFS"),
        ("rrlr", "NETWORKDAYS.INTL WORKDAY.INTL"),
        ("rrlrl", "SUMIFS AVERAGEIFS MAXIFS MINIFS"),
        ("vaarv", "XLOOKUP"),
        ("vr", "IF IFERROR IFNA CHOOSE CELL"),
        ("vrlv", "VLOOKUP HLOOKUP"),
    }.SelectMany(line => line.Functions.Split(' ').Select(function => (function, line.Uses)))
        .ToFrozenDictionary(entry => entry.function, entry => entry.Uses, StringComparer.OrdinalIgnoreCase).GetAlternateLookup<ReadOnlySpan<char>>();

    /// <summary>
    /// For each token whether it is a range that is surely read as a whole; false also in doubt, as inside a function that is not known. In an array formula only the
    /// range of "@" is one value.
    /// </summary>
    public static bool[] Of(List<Token> tokens, bool isArray)
    {
        var result = new bool[tokens.Count];
        var open = new Stack<Place>();
        var now = new Place(null, 0, isArray);
        string? function = null;
        for (var i = 0; i < tokens.Count; i++)
        {
            switch (tokens[i].Kind)
            {
                case TokenKind.Function:
                    var name = Bare(tokens[i].Text);
                    function = name.Equals("SINGLE", StringComparison.OrdinalIgnoreCase) ? "v" : isArray ? "a"
                        : s_uses.TryGetValue(name, out var known) ? known : "v";
                    break;
                case TokenKind.Open:
                    open.Push(now);
                    now = new Place(function, 0, now.IsWhole);
                    function = null;
                    break;
                case TokenKind.OpenBrace:
                    open.Push(now);
                    now = default;
                    break;
                case TokenKind.Close or TokenKind.CloseBrace when open.Count > 0:
                    now = open.Pop();
                    break;
                case TokenKind.Comma:
                    now = now with { Argument = now.Argument + 1 };
                    break;
                case TokenKind.Reference:
                    var isAlone = i > 0 && tokens[i - 1].Kind is TokenKind.Open or TokenKind.Comma && tokens[i + 1].Kind is TokenKind.Comma or TokenKind.Close;
                    result[i] = now.IsWhole || (isAlone && now.Use == 'r');
                    break;
            }
        }

        return result;
    }

    /// <summary>The name of a function without the prefixes that a file gives to newer ones.</summary>
    internal static ReadOnlySpan<char> Bare(string word)
    {
        var name = word.AsSpan();
        while (name.StartsWith("_xlfn.", StringComparison.OrdinalIgnoreCase) || name.StartsWith("_xlws.", StringComparison.OrdinalIgnoreCase))
        {
            name = name[6..];
        }

        return name;
    }

    /// <summary>
    /// A place in a formula: an argument of the function with these <paramref name="Uses"/>, or parentheses alone, which have none.
    /// <paramref name="IsInside"/>: whether a range in front of the parenthesis would be read as a whole.
    /// </summary>
    private readonly record struct Place(string? Uses, int Argument, bool IsInside)
    {
        public char Use => Uses is null ? 'l' : Uses[Math.Min(Argument, Uses.Length - 1)];

        /// <summary>Whether a range is read as a whole here, also behind an operator.</summary>
        public bool IsWhole => Use == 'a' || (Use == 'l' && IsInside);
    }
}
