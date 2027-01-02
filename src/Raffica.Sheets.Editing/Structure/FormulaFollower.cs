using System.Buffers;
using Raffica.Sheets.Engine.Formulas;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Editing.Structure;

/// <summary>What becomes of the formulas of a workbook when something changes that they refer to: cells that move, or the sheets.</summary>
internal interface IFormulaFollower
{
    /// <summary>Whether a formula can have a reference to what changes.</summary>
    bool MayRefer(SheetId sheet, string text);

    /// <summary>The formula of a sheet afterwards; the same string when it stays. False when it cannot be followed.</summary>
    bool TryFollow(SheetId sheet, string text, out string result, bool isArray = false);

    /// <summary>The formula of something that a move takes along. False when it cannot be followed.</summary>
    bool TryFollowMoved(string text, out string result);

    /// <summary>What a defined name stands for afterwards; the same string when it stays. False when it cannot be followed.</summary>
    bool TryFollow(DefinedName name, out string result);
}

/// <summary>What the formulas of a workbook are after a shift, wherever they stand: in cells, names, rules, validations and tables.</summary>
internal sealed class FormulaFollower : IFormulaFollower
{
    // What a formula writes in another way in the name of a column.
    private static readonly SearchValues<char> s_signs = SearchValues.Create("[]#'@\n\r");

    private readonly Workbook _workbook;
    private readonly Shift _shift;
    private readonly string[] _names;

    // The names that are limited to the sheet that cells leave.
    private readonly IReadOnlySet<string>? _sheetNames;

    // Those of the sheet they come to that would take the place of one of the workbook.
    private readonly SheetNames? _newNames;

    // The names of tables that go, and of those that lose columns with the names of these.
    private readonly List<(string Table, IReadOnlyList<string> Columns)> _lost = [];

    public FormulaFollower(Workbook workbook, Shift shift)
    {
        (_workbook, _shift) = (workbook, shift);
        string[] names = shift.Kind == ShiftKind.Move && shift.ToSheet != SheetId.None && shift.ToSheet != shift.Sheet
            ? [workbook.Sheet(shift.Sheet).Name, workbook.Sheet(shift.ToSheet).Name]
            : [workbook.Sheet(shift.Sheet).Name];
        _names = [.. names.Concat(names.Select(name => name.Replace("'", "''", StringComparison.Ordinal))).Distinct()];
        _sheetNames = names.Length > 1 ? ReferenceRewrite.NamesOf(workbook, shift.Sheet) : null;
        _newNames = _sheetNames is null ? null : new SheetNames(ReferenceRewrite.NamesOf(workbook, shift.ToSheet).Except(_sheetNames, StringComparer.OrdinalIgnoreCase));
    }

    /// <summary>Notes that a table goes, or that columns of it do. A formula that reads them would name something that is not there, which Excel refuses in a file.</summary>
    /// <param name="table">The name of the table.</param>
    /// <param name="columns">The columns, none for the whole table.</param>
    public void Lose(string table, IReadOnlyList<string> columns) => _lost.Add((table, columns));

    /// <summary>Whether a formula can have a reference to a sheet of the shift.</summary>
    public bool MayRefer(SheetId sheet, string text) => sheet == _shift.Sheet || (_shift.Kind == ShiftKind.Move && sheet == _shift.ToSheet) || HasSheetName(text);

    /// <summary>Whether the name of a sheet of the shift is in a text.</summary>
    public bool HasSheetName(string text) => Array.Exists(_names, name => text.Contains(name, StringComparison.OrdinalIgnoreCase));

    /// <summary>The formula of a sheet after the shift; the same string when it stays. False when it cannot be followed.</summary>
    public bool TryFollow(SheetId sheet, string text, out string result, bool isArray = false)
    {
        result = text;
        return !ReadsLost(text) && (!MayRefer(sheet, text) || ReferenceRewrite.TryRewrite(text, sheet, _shift, _workbook, out result, isArray));
    }

    /// <summary>The formula of something that a move takes along: a cell, a rule, a table. False when it cannot be followed.</summary>
    public bool TryFollowMoved(string text, out string result)
    {
        result = text;
        return _newNames?.AreIn(text) != true && ReferenceRewrite.TryRewriteMoved(text, _shift, _workbook, out result, _sheetNames);
    }

    /// <summary>What a defined name stands for after the shift.</summary>
    public bool TryFollow(DefinedName name, out string result)
    {
        result = name.Formula;
        return !ReadsLost(name.Formula) && ReferenceRewrite.TryRewriteName(name.Formula, name.Sheet, _shift, _workbook, out result);
    }

    /// <summary>The references in a formula. False when it cannot be read.</summary>
    public static bool TryReferences(string text, List<Token> references)
    {
        try
        {
            references.AddRange(Lexer.Read(text).Where(token => token.Kind == TokenKind.Reference));
            return true;
        }
        catch (FormulaException)
        {
            return false;
        }
    }

    // A name of a column with a sign that is written in another way in a formula cannot be looked for, so it counts as read.
    private bool ReadsLost(string text)
    {
        foreach (var (table, columns) in _lost)
        {
            if (!text.Contains(table, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (columns.Count == 0 && NamesWhole(text, table))
            {
                return true;
            }

            if (text.Contains(table + "[", StringComparison.OrdinalIgnoreCase)
                && (columns.Count == 0 || columns.Any(column => column.AsSpan().ContainsAny(s_signs) || text.Contains(column, StringComparison.OrdinalIgnoreCase))))
            {
                return true;
            }
        }

        return false;
    }

    // "Table1" alone is the same as "Table1[]". A formula that cannot be read counts as one that says so.
    private static bool NamesWhole(string text, string table)
    {
        try
        {
            return Lexer.Read(text).Exists(token => token.Kind == TokenKind.Name && string.Equals(token.Text, table, StringComparison.OrdinalIgnoreCase));
        }
        catch (FormulaException)
        {
            return true;
        }
    }
}
