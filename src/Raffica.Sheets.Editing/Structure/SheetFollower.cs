using System.Text;
using Raffica.Sheets.Engine.Formulas;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Editing.Structure;

/// <summary>What the formulas of a workbook are after one of its sheets got another name, is deleted or stands in another place.</summary>
internal sealed class SheetFollower : IFormulaFollower
{
    private readonly Workbook _workbook;
    private readonly Worksheet _sheet;
    private readonly string? _to;
    private readonly HashSet<string> _tables = [];

    // What is in every formula that can have to do with the change, as it is and as Excel compares it.
    private readonly (string Word, string Folded)[] _words;
    private readonly bool _isPlain;
    private readonly HashSet<(string Word, SheetId? Reader)> _read = [];

    private SheetFollower(Workbook workbook, Worksheet sheet, string? to, bool isMove)
    {
        (_workbook, _sheet, _to, IsMove) = (workbook, sheet, to, isMove);
        if (to is null && !isMove)
        {
            _tables.UnionWith(sheet.Tables.Select(table => table.Name));
        }

        var names = to is null ? new[] { sheet.Name } : [sheet.Name, to];
        _words = [.. names.Concat(names.Select(name => name.Replace("'", "''", StringComparison.Ordinal))).Concat(_tables).Distinct().Select(word => (word, ExcelCase.ForSearch(word)))];
        _isPlain = Array.TrueForAll(_words, word => Ascii.IsValid(word.Word));
    }

    /// <summary>Whether the sheet only goes to another place: no formula changes, but one over several sheets that begins or ends with it would mean other ones.</summary>
    public bool IsMove { get; }

    /// <summary>Whether the sheet is deleted.</summary>
    public bool IsDelete => _to is null && !IsMove;

    /// <summary>Why a formula could not be followed, when it says more than where it stands.</summary>
    public Reason Why { get; private set; }

    /// <summary>
    /// The words that followed formulas have behind the name of the deleted sheet (<c>Data!rate</c>), with the sheet of the formula, or null for a name of the workbook.
    /// The word alone stays in them.
    /// </summary>
    public IReadOnlyCollection<(string Word, SheetId? Reader)> Read => _read;

    public static SheetFollower OfRename(Workbook workbook, Worksheet sheet, string to) => new(workbook, sheet, to, isMove: false);

    public static SheetFollower OfDelete(Workbook workbook, Worksheet sheet) => new(workbook, sheet, null, isMove: false);

    public static SheetFollower OfMove(Workbook workbook, Worksheet sheet) => new(workbook, sheet, null, isMove: true);

    public bool MayRefer(SheetId sheet, string text) => MayRefer(text);

    public bool TryFollow(SheetId sheet, string text, out string result, bool isArray = false) => TryFollow(text, sheet, out result);

    public bool TryFollowMoved(string text, out string result) => throw new NotSupportedException("No cell moves.");

    /// <summary>What a defined name stands for afterwards. One that is limited to the deleted sheet goes with it, or is asked for with <see cref="TryFollow(string, SheetId?, out string)"/>.</summary>
    public bool TryFollow(DefinedName name, out string result)
    {
        result = name.Formula;
        return (IsDelete && name.Sheet == _sheet.Id) || TryFollow(name.Formula, name.Sheet, out result);
    }

    /// <summary>The formula afterwards; the same string when it stays.</summary>
    public bool TryFollow(string text, SheetId? reader, out string result)
    {
        result = text;
        if (!MayRefer(text))
        {
            return true;
        }

        if (ReferenceRewrite.IsEndOfSpan(text, _sheet.Name, _workbook))
        {
            Why = EditRefusal.SheetSpan;
            return false;
        }

        if (IsMove)
        {
            return true;
        }

        if (_to is not null)
        {
            if (!ReferenceRewrite.TryRenameSheet(text, _sheet.Name, _to, out result))
            {
                if (!ReferenceRewrite.IsSameWord(_sheet.Name, _to) && ReferenceRewrite.NamesSheet(text, _to))
                {
                    Why = SheetNameProblem.InFormula;
                }

                return false;
            }
        }
        else if (!ReferenceRewrite.TryRemoveSheet(text, _sheet.Name, _tables, out result))
        {
            return false;
        }
        else
        {
            _read.UnionWith(ReferenceRewrite.WordsOf(text).Where(word => word.Sheet is { } sheet && ReferenceRewrite.IsSameWord(sheet, _sheet.Name)).Select(word => (word.Word, reader)));
        }

        // The same object says that nothing has changed.
        result = result == text ? text : result;
        return true;
    }

    private bool MayRefer(string text)
    {
        if (Array.Exists(_words, word => text.Contains(word.Word, StringComparison.OrdinalIgnoreCase)))
        {
            return true;
        }

        if (_isPlain && Ascii.IsValid(text))
        {
            return false;
        }

        var folded = ExcelCase.ForSearch(text);
        return Array.Exists(_words, word => folded.Contains(word.Folded, StringComparison.Ordinal));
    }
}
