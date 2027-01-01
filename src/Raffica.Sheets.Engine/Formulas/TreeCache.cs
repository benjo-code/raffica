using System.Globalization;
using System.Text;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Engine.Formulas;

/// <summary>
/// The trees of the formulas of a workbook. A formula that was filled down or across has one tree. A tree holds what names, sheets and tables said when it
/// was parsed: after a change of those a new cache is needed. One thread at a time uses it.
/// </summary>
internal sealed class TreeCache(Workbook workbook)
{
    private readonly Dictionary<string, FormulaTree> _trees = new(StringComparer.Ordinal);
    private readonly Dictionary<(Worksheet Sheet, int Formula), FormulaTree> _shared = [];
    private readonly Dictionary<(SheetId Sheet, CellRef Anchor, string Text), FormulaTree> _moving = [];
    private readonly StringBuilder _key = new();
    private ILookup<string, DefinedName>? _names;

    private ILookup<string, DefinedName> Names => _names ??= workbook.Names.ToLookup(name => name.Name, StringComparer.OrdinalIgnoreCase);

    /// <summary>The tree of a formula text as the cell <paramref name="at"/> of <paramref name="sheet"/> reads it.</summary>
    public FormulaTree Of(SheetId sheet, CellRef at, string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (text.Length > FormulaLimits.Length && FormulaText.Shown(text).Length > FormulaLimits.Length)
        {
            return FormulaTree.Unreadable;
        }

        List<Token> tokens;
        try
        {
            tokens = Lexer.Read(text);
        }
        catch (FormulaException)
        {
            return FormulaTree.Unreadable;
        }

        var key = Key(sheet, at, text, tokens);
        if (!_trees.TryGetValue(key, out var tree))
        {
            try
            {
                tree = Parser.Tree(workbook, Names, text, tokens, sheet, at);
            }
            catch (FormulaException)
            {
                // Kept too: a broken formula that was filled down is not parsed again for every cell.
                tree = FormulaTree.Unreadable;
            }

            _trees.Add(key, tree);
        }

        return tree;
    }

    /// <summary>
    /// The tree of a formula that is written for the cell <paramref name="anchor"/> and moves with every cell it is asked for, as that of a colour rule: a reference that
    /// leaves the sheet on the way comes in at its other side.
    /// </summary>
    public FormulaTree OfMoving(SheetId sheet, CellRef anchor, string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (!_moving.TryGetValue((sheet, anchor, text), out var tree))
        {
            tree = FormulaTree.Unreadable;
            var written = text.AsSpan().TrimStart(' ');
            var formula = (written.StartsWith("=") ? written[1..] : written).ToString();
            if (formula.Length <= FormulaLimits.Length)
            {
                try
                {
                    tree = Parser.Tree(workbook, Names, formula, Lexer.Read(formula), sheet, anchor, wraps: true);
                }
                catch (FormulaException)
                {
                    // Kept too, or it would be read again for every cell.
                }
            }

            _moving.Add((sheet, anchor, text), tree);
        }

        return tree;
    }

    /// <summary>The tree of a text that a formula made, which is not kept.</summary>
    public FormulaTree Parse(SheetId sheet, CellRef at, string text, List<Token> tokens)
    {
        try
        {
            return Parser.Tree(workbook, Names, text, tokens, sheet, at);
        }
        catch (FormulaException)
        {
            return FormulaTree.Unreadable;
        }
    }

    /// <summary>The tree of a formula of the table of a sheet. A shared formula is read once, as its first cell has it.</summary>
    public FormulaTree OfFormula(SheetId sheet, int formulaId)
    {
        var worksheet = workbook.Sheet(sheet);
        if (_shared.TryGetValue((worksheet, formulaId), out var known))
        {
            return known;
        }

        var formula = worksheet.Formulas[formulaId];
        if (formula.Kind == FormulaKind.DataTable)
        {
            return FormulaTree.DataTable;
        }

        var tree = Of(sheet, formula.Anchor, formula.Text);
        if (formula.Kind == FormulaKind.Shared)
        {
            _shared.Add((worksheet, formulaId), tree);
        }

        return tree;
    }

    // Equal for two formulas that differ only in where they stand: a relative row or column is its offset from the cell.
    private string Key(SheetId sheet, CellRef at, string text, List<Token> tokens)
    {
        var key = _key.Clear();
        key.Append(CultureInfo.InvariantCulture, $"{sheet.Value}");

        for (var i = 0; i < tokens.Count; i++)
        {
            var token = tokens[i];
            key.Append('\u0001').Append((char)('A' + (int)token.Kind)).Append(token.SpaceBefore ? ' ' : '.');
            switch (token.Kind)
            {
                case TokenKind.Reference:
                    AppendSheet(key, token.Sheet);
                    AppendPart(key, token.First, at);
                    AppendPart(key, token.Last, at);

                    // The word "Q1" of "Q1:'Last'!A1" may be a sheet, and that of the next row another one or none.
                    foreach (var end in ReferenceRewrite.EndsOf(text, tokens, i))
                    {
                        AppendSheet(key, end);
                    }

                    break;
                case TokenKind.Name or TokenKind.Function:
                    AppendSheet(key, token.Sheet);
                    key.Append(token.Text.ToUpperInvariant());
                    break;
                case TokenKind.Error:
                    key.Append((int)token.Error);
                    break;
                case TokenKind.Text:
                    key.Append(token.Text.Length).Append(':').Append(token.Text);
                    break;
                default:
                    key.Append(text, token.Start, token.Length);
                    break;
            }
        }

        return key.ToString();
    }

    private static void AppendSheet(StringBuilder key, string? sheet)
    {
        if (sheet is not null)
        {
            key.Append(sheet.Length).Append('!').Append(sheet.ToUpperInvariant());
        }
    }

    private static void AppendPart(StringBuilder key, RefPart part, CellRef at)
    {
        var row = part.Row < 0 || part.FixedRow ? part.Row : part.Row - at.Row;
        var col = part.Col < 0 || part.FixedColumn ? part.Col : part.Col - at.Col;
        key.Append(part.FixedRow ? 'R' : 'r').Append(part.Row < 0 ? '*' : ' ').Append(row);
        key.Append(part.FixedColumn ? 'C' : 'c').Append(part.Col < 0 ? '*' : ' ').Append(col);
    }
}
