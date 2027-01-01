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

        /// <summary>
        /// It is the sheet for Excel and not for Sheets or the other way round, so it may be another one, or it is the new name, which would begin to read the renamed sheet.
        /// </summary>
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
    /// Whether a sheet is the first or last one of a reference over several sheets ("Data:Last!A1"). In doubt it is one, because the caller refuses then: in a formula
    /// that cannot be read, for a name that only Excel or only Sheets takes for the same, and in "Data:'Last'!A1" (see <see cref="EndsOf"/>).
    /// </summary>
    public static bool IsEndOfSpan(string formula, string name)
    {
        ArgumentNullException.ThrowIfNull(formula);
        ArgumentNullException.ThrowIfNull(name);
        if (IsReadable(formula, out var tokens))
        {
            return Enumerable.Range(0, tokens.Count).Any(i => Array.Exists(EndsOf(formula, tokens, i), end => Compare(end, name) != Match.Other));
        }

        var written = name.Replace("'", "''", StringComparison.Ordinal);
        return formula.Contains(':', StringComparison.Ordinal) && (formula.Contains(written, StringComparison.OrdinalIgnoreCase)
            || ExcelCase.ForSearch(formula).Contains(ExcelCase.ForSearch(written), StringComparison.Ordinal));
    }

    /// <summary>
    /// As <see cref="IsEndOfSpan(string, string)"/>, and in "Q1:'Q4'!A1" the sheet behind counts too when the workbook has a sheet "Q1": then nobody knows whether these are
    /// two sheets or a range that begins at a cell.
    /// </summary>
    internal static bool IsEndOfSpan(string formula, string name, Workbook workbook) => IsEndOfSpan(formula, name, workbook.Sheets.Select(sheet => sheet.Name));

    /// <summary>The same with the names of the sheets that the workbook has or had.</summary>
    internal static bool IsEndOfSpan(string formula, string name, IEnumerable<string> sheets) =>
        IsEndOfSpan(formula, name)
        || (IsReadable(formula, out var tokens) && Enumerable.Range(0, tokens.Count).Any(i =>
            EndsOf(formula, tokens, i) is [var front]
            && OwnSheets(SheetsOf(formula, tokens[i + 2])).Any(behind => IsSameWord(behind, name))
            && sheets.Any(sheet => IsSameWord(front, sheet))));

    /// <summary>Whether a formula names a sheet, there or not. One that cannot be read does when it has the name in it.</summary>
    internal static bool NamesSheet(string formula, string name) => IsReadable(formula, out var tokens)
        ? SheetsIn(formula, tokens).Any(sheet => IsSameWord(sheet, name))
        : formula.Contains(name.Replace("'", "''", StringComparison.Ordinal), StringComparison.OrdinalIgnoreCase);

    /// <summary>The names of the sheets of this workbook in a formula, there or not, as often as they stand in it. Nothing of a formula that cannot be read.</summary>
    internal static IEnumerable<string> SheetsIn(string formula) => IsReadable(formula, out var tokens) ? SheetsIn(formula, tokens) : [];

    private static IEnumerable<string> SheetsIn(string formula, List<Token> tokens) =>
        Enumerable.Range(0, tokens.Count).SelectMany(i => OwnSheets(SheetsOf(formula, tokens[i])).Concat(EndsOf(formula, tokens, i)));

    /// <summary>
    /// The words of a formula that can be defined names, tables or functions, with the sheet in front of them, null without one. Those of other workbooks are not among
    /// them, and nothing of a formula that cannot be read.
    /// </summary>
    internal static IEnumerable<(string? Sheet, string Word)> WordsOf(string formula)
    {
        if (!IsReadable(formula, out var tokens))
        {
            yield break;
        }

        foreach (var token in tokens)
        {
            var isTable = token is { Kind: TokenKind.Unsupported, Unsupported: NotSupported.StructuredReference };
            if (!isTable && token.Kind is not (TokenKind.Name or TokenKind.Function))
            {
                continue;
            }

            var sheets = SheetsOf(formula, token);
            if (sheets is not null && OwnSheets(sheets).Length != 1)
            {
                continue;
            }

            var target = formula[Math.Max(token.Start, token.TargetStart)..token.End];
            var end = target.AsSpan().IndexOfAny('[', '(');
            yield return (sheets is null ? null : OwnSheets(sheets)[0], (end < 0 ? target : target[..end]).Trim());
        }
    }

    /// <summary>The names of this workbook that a formula calls by the workbook, as charts do: <c>[0]!rate</c>. Nothing of a formula that cannot be read.</summary>
    internal static IEnumerable<string> NamesOfWorkbookIn(string formula) => IsReadable(formula, out var tokens)
        ? tokens.Where(token => token is { Kind: TokenKind.Unsupported, Unsupported: NotSupported.ExternalReference } && SheetsOf(formula, token) == "[0]")
            .Select(token => formula[token.TargetStart..token.End].Trim())
        : [];

    /// <summary>Whether a formula has a reference to cells without a sheet, which means those of the sheet that reads it. Null when it cannot be read.</summary>
    internal static bool? HasReferenceWithoutSheet(string formula) =>
        IsReadable(formula, out var tokens) ? tokens.Exists(token => token.Kind == TokenKind.Reference && SheetsOf(formula, token) is null) : null;

    /// <summary>Whether two names of sheets or of anything else with a name are the same to Sheets or to Excel.</summary>
    internal static bool IsSameWord(string one, string other) => Compare(one, other) != Match.Other;

    // Each of the two knows letters that the other does not, so a workbook can have two sheets that are one to either of them.
    private static Match Compare(string written, string name)
    {
        var isSame = string.Equals(written, name, StringComparison.OrdinalIgnoreCase);
        var isSameForExcel = written.Length == name.Length && ExcelCase.ForSearch(written) == ExcelCase.ForSearch(name);
        return isSame != isSameForExcel ? Match.Unclear : isSame ? Match.Same : Match.Other;
    }

    /// <summary>
    /// The sheets that are the first or last one of a reference over several sheets that begins with a token, none when there is none. "Data:'Last'!A1" counts as one: here
    /// it is the name "Data" and a cell, but Excel, which was not asked and writes the quotes around both sheets, could read two sheets.
    /// </summary>
    /// <remarks>
    /// In "Q1:'Q4'!A1" only the word in front counts. It is a range from the cell Q1 for anyone who has no sheet "Q1", and the sheet behind it can be followed. Without
    /// the quotes Excel reads the cell (probed). A number or a logical word in front needs no rule: such a formula cannot be read.
    /// </remarks>
    internal static string[] EndsOf(string formula, List<Token> tokens, int i)
    {
        var token = tokens[i];
        if (token.Unsupported is NotSupported.SheetSpan or NotSupported.ExternalReference)
        {
            return OwnSheets(SheetsOf(formula, token)) is { Length: > 1 } ends ? ends : [];
        }

        if (token.Kind is not (TokenKind.Name or TokenKind.Reference) || tokens[i + 1] is not { Kind: TokenKind.Operator, Text: ":" }
            || OwnSheets(SheetsOf(formula, tokens[i + 2])) is not { Length: > 0 } behind)
        {
            return [];
        }

        if (token.Kind == TokenKind.Name)
        {
            // A name of LET is marked in a file and is no sheet.
            return token.Sheet is null && !token.Text.StartsWith("_xlpm.", StringComparison.OrdinalIgnoreCase) ? [token.Text, .. behind] : [];
        }

        // "A1:Q1" is one token, and its last word stands in front of the next ":".
        var target = formula[Math.Max(token.Start, token.TargetStart)..token.End];
        var colon = target.LastIndexOf(':');
        return formula[tokens[i + 2].Start] == '\'' && (token.Sheet is null || colon >= 0) ? [target[(colon + 1)..].Trim()] : [];
    }

    /// <summary>What stands in front of a token up to the "!", without quotes: "Data", "Data:Last", "[1]Data" or "[1]". Null for nothing.</summary>
    internal static string? SheetsOf(string formula, in Token token)
    {
        if (token.TargetStart <= token.Start)
        {
            return null;
        }

        var written = formula[token.Start..(token.TargetStart - 1)];
        return written[0] == '\'' ? written[1..^1].Replace("''", "'", StringComparison.Ordinal) : written;
    }

    /// <summary>The one or two sheets of this workbook in such a text, none when it names another workbook. A file may call its own workbook "[0]".</summary>
    internal static string[] OwnSheets(string? sheets)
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
            if (Array.Exists(EndsOf(formula, tokens, i), end => Find(end) != Match.Other))
            {
                return false;
            }

            var sheets = SheetsOf(formula, token);
            var table = token.Kind is TokenKind.Name or TokenKind.Unsupported && IsOfThisBook(sheets) ? FindTable(WordOf(token)) : Match.Other;
            if (token.Kind == TokenKind.Unsupported && (sheets is not null || token.Unsupported != NotSupported.StructuredReference))
            {
                // Several sheets, another workbook, or a table with a sheet in front of it, which Excel does not write.
                return table == Match.Other && Array.TrueForAll(OwnSheets(sheets), each => Find(each) == Match.Other);
            }

            var match = sheets is null ? Match.Other : Find(sheets);
            if (match == Match.Unclear || table == Match.Unclear || (table == Match.Same && sheets is not null && match == Match.Other))
            {
                return false;
            }

            if (table == Match.Same)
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

                // "Data!x:'Last'!A1" would become what could be two sheets.
                return EndsOf(formula, tokens, i).Length == 0;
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

        private static bool IsOfThisBook(string? sheets) => sheets is null || !sheets.Contains('[', StringComparison.Ordinal) || IsOwnBook(sheets, out _);

        private Match FindTable(string word)
        {
            var matches = tables.Select(table => Compare(word, table)).ToArray();
            return Array.Exists(matches, match => match == Match.Unclear) ? Match.Unclear : Array.Exists(matches, match => match == Match.Same) ? Match.Same : Match.Other;
        }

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
