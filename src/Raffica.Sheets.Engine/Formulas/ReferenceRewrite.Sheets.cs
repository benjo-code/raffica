using Raffica.Sheets.Model;

namespace Raffica.Sheets.Engine.Formulas;

/// <summary>
/// What a renamed or deleted sheet makes of a formula or of what a defined name stands for, as Excel does it (probed, testdata/sheets-manage). A name of a sheet in a
/// text ("INDIRECT("Data!A1")") and one of another workbook stay, as in Excel.
/// </summary>
public static partial class ReferenceRewrite
{
    /// <summary>How a name in a formula compares with the sheet that changes.</summary>
    private enum Match
    {
        Other,
        Same,

        /// <summary>It is the sheet for Excel and not for Sheets, or it is the new name, which would begin to read the renamed sheet.</summary>
        Unclear,
    }

    /// <summary>
    /// Gives a sheet its new name wherever the formula names it. False also when the sheet is an end of a reference over several sheets, and when the formula has the new
    /// name already: it reads no sheet, and would read this one from then on.
    /// </summary>
    /// <param name="formula">The formula.</param>
    /// <param name="from">The name so far. Case does not count.</param>
    /// <param name="to">The new name, which may differ in case only.</param>
    /// <param name="result">The formula afterwards.</param>
    public static bool TryRenameSheet(string formula, string from, string to, out string result)
    {
        ArgumentNullException.ThrowIfNull(formula);
        ArgumentNullException.ThrowIfNull(from);
        ArgumentNullException.ThrowIfNull(to);
        return new SheetPass(formula, from, to, new HashSet<string>()).TryRun(out result);
    }

    /// <summary>
    /// Makes "#REF!" of each reference to a deleted sheet and to one of its tables, of the whole reference with its sheet and cells. False also when the sheet is an end
    /// of a reference over several sheets.
    /// </summary>
    /// <remarks>
    /// A defined name keeps its word: "Data!local_name" becomes "local_name", where Excel writes "[0]!local_name". Both are the name of the workbook only as long as the
    /// sheet of the formula has no name like it, which the caller has to know.
    /// </remarks>
    /// <param name="formula">The formula.</param>
    /// <param name="name">The name of the sheet. Case does not count.</param>
    /// <param name="tables">The names of the tables of the sheet. Case does not count, whatever the set says.</param>
    /// <param name="result">The formula afterwards.</param>
    public static bool TryRemoveSheet(string formula, string name, IReadOnlySet<string> tables, out string result)
    {
        ArgumentNullException.ThrowIfNull(formula);
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(tables);
        return new SheetPass(formula, name, null, tables).TryRun(out result);
    }

    /// <summary>
    /// Whether a sheet is the first or last one of a reference over several sheets ("Data:Last!A1"). Of a formula that cannot be read this is true as soon as it could
    /// be one.
    /// </summary>
    public static bool IsEndOfSpan(string formula, string name)
    {
        ArgumentNullException.ThrowIfNull(formula);
        ArgumentNullException.ThrowIfNull(name);
        return IsReadable(formula, out var tokens)
            ? tokens.Exists(token => token.Unsupported is NotSupported.SheetSpan or NotSupported.ExternalReference
                && OwnSheets(SheetsOf(formula, token)) is { Length: > 1 } ends && Array.Exists(ends, end => Compare(end, name) != Match.Other))
            : formula.Contains(':', StringComparison.Ordinal)
                && formula.Contains(name.Replace("'", "''", StringComparison.Ordinal), StringComparison.OrdinalIgnoreCase);
    }

    private static Match Compare(string written, string name) =>
        string.Equals(written, name, StringComparison.OrdinalIgnoreCase) ? Match.Same
        : written.Length == name.Length && ExcelCase.ForSearch(written) == ExcelCase.ForSearch(name) ? Match.Unclear
        : Match.Other;

    /// <summary>What stands in front of a token up to the "!", without quotes: "Data", "Data:Last", "[1]Data" or "[1]". Null for nothing.</summary>
    private static string? SheetsOf(string formula, in Token token)
    {
        if (token.TargetStart <= token.Start)
        {
            return null;
        }

        var written = formula[token.Start..(token.TargetStart - 1)];
        return written[0] == '\'' ? written[1..^1].Replace("''", "'", StringComparison.Ordinal) : written;
    }

    /// <summary>The one or two sheets of this workbook in such a text, none when it names another workbook. A file may call its own workbook "[0]".</summary>
    private static string[] OwnSheets(string? sheets)
    {
        if (sheets is null)
        {
            return [];
        }

        if (!sheets.Contains('[', StringComparison.Ordinal))
        {
            return sheets.Split(':');
        }

        return IsOwnBook(sheets, out var close) ? sheets[(close + 1)..].Split(':') : [];
    }

    private static bool IsOwnBook(string sheets, out int close)
    {
        close = sheets.IndexOf(']', StringComparison.Ordinal);
        return sheets[0] == '[' && close > 1 && !sheets.AsSpan(1, close - 1).ContainsAnyExcept('0');
    }

    /// <param name="formula">The formula.</param>
    /// <param name="sheet">The sheet that changes.</param>
    /// <param name="to">Its new name, null when it is deleted.</param>
    /// <param name="tables">The tables that go with it.</param>
    private sealed class SheetPass(string formula, string sheet, string? to, IReadOnlySet<string> tables)
    {
        private readonly List<TextEdit> _edits = [];

        public bool TryRun(out string result)
        {
            result = formula;
            if (!IsReadable(formula, out var tokens))
            {
                return false;
            }

            // Each token becomes what the new text has to be read as.
            for (var i = 0; i < tokens.Count; i++)
            {
                if (!TryFollow(tokens, i))
                {
                    return false;
                }
            }

            var written = FormulaText.Apply(formula, _edits);
            if (_edits.Count > 0 && !(IsReadable(written, out var after) && tokens.Select(WithoutPlace).SequenceEqual(after.Select(WithoutPlace))))
            {
                return false;
            }

            result = written;
            return true;
        }

        private static Token WithoutPlace(Token token) => token with { Start = 0, TargetStart = 0, BareSheet = 0 };

        private bool TryFollow(List<Token> tokens, int i)
        {
            var token = tokens[i];
            var sheets = SheetsOf(formula, token);
            if (token.Kind == TokenKind.Unsupported && (sheets is not null || token.Unsupported != NotSupported.StructuredReference))
            {
                // Several sheets, another workbook, or a table with a sheet in front of it, which Excel does not write.
                return !Array.Exists(OwnSheets(sheets), each => Find(each) != Match.Other) && !(MayNameATable(sheets) && IsTable(WordOf(token)));
            }

            var match = sheets is null ? Match.Other : Find(sheets);
            if (match == Match.Unclear)
            {
                return false;
            }

            if (token.Kind is TokenKind.Name or TokenKind.Unsupported && (match == Match.Same || sheets is null) && IsTable(WordOf(token)))
            {
                tokens[i] = Gone(token);
                return true;
            }

            if (match == Match.Other || sheets == to)
            {
                return true;
            }

            if (to is null)
            {
                tokens[i] = token.Kind == TokenKind.Name ? WithPrefix(token, "") with { Sheet = null } : Gone(token);
                return true;
            }

            if (SheetPrefix.Of(to, isQuoted: i > 0 && tokens[i - 1] is { Kind: TokenKind.Operator, Text: ":" }) is not { } prefix)
            {
                return false;
            }

            tokens[i] = WithPrefix(token, prefix) with { Sheet = token.Sheet is null ? null : to };
            return true;
        }

        private Match Find(string written)
        {
            var match = Compare(written, sheet);
            return match == Match.Other && to is not null && Compare(written, to) != Match.Other ? Match.Unclear : match;
        }

        private static bool MayNameATable(string? sheets) => sheets is not null && (!sheets.Contains('[', StringComparison.Ordinal) || IsOwnBook(sheets, out _));

        private bool IsTable(string word) => tables.Any(table => string.Equals(table, word, StringComparison.OrdinalIgnoreCase));

        /// <summary>The word behind the sheet, without the columns of a table.</summary>
        private string WordOf(in Token token)
        {
            var target = formula[token.TargetStart..token.End];
            var bracket = target.IndexOf('[', StringComparison.Ordinal);
            return bracket < 0 ? target : target[..bracket];
        }

        private Token Gone(in Token token)
        {
            _edits.Add(new TextEdit(token.Start, token.Length, ReferenceRewrite.Gone));
            return new Token { Kind = TokenKind.Error, Start = 0, Length = ReferenceRewrite.Gone.Length, SpaceBefore = token.SpaceBefore, Error = CellError.Ref, Text = "" };
        }

        private Token WithPrefix(in Token token, string prefix)
        {
            _edits.Add(new TextEdit(token.Start, token.TargetStart - token.Start, prefix));
            return token with { Length = prefix.Length + token.End - token.TargetStart };
        }
    }
}
