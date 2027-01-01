using Raffica.Sheets.Csv;
using Raffica.Sheets.Model;
using Raffica.Sheets.Reading;
using Raffica.Shell.Frame;

namespace Raffica.Sheets.Commands;

/// <summary>
/// What can be chosen for a text file, what holds and why something is off, by the ids of <see cref="SheetsCommandIds"/>: the one source for the lists of the ribbon,
/// of the fix bar and of the macOS menu.
/// </summary>
/// <param name="Csv">The file as it is shown.</param>
/// <param name="Column">The column whose type is asked for.</param>
/// <param name="IsBroken">Whether the rest of the file cannot be read.</param>
/// <param name="Pending">What the file is being read again with, or null. It counts as chosen.</param>
/// <param name="PendingType">The type the column is being given, or null. It counts as chosen.</param>
/// <param name="IsEdited">Whether anything was entered: each choice makes the cells anew from the file, and that would be lost.</param>
/// <param name="IsSaving">Whether the cells are being saved as a workbook.</param>
internal sealed record CsvChoices(CsvDetails Csv, int Column, bool IsBroken = false, CsvOptions? Pending = null, ColumnType? PendingType = null, bool IsEdited = false, bool IsSaving = false)
{
    private static readonly ColumnType[] s_types = [ColumnType.Text, ColumnType.Number, ColumnType.Date, ColumnType.Bool];

    private char Separator => Pending?.Separator ?? Csv.Format.Separator;

    private char DecimalMark => Pending?.DecimalMark ?? Csv.Format.DecimalMark;

    private ColumnType? Type => PendingType ?? (Column < Csv.Columns.Count ? Csv.Columns[Column].Type : null);

    /// <summary>The letters of a column: A, AB.</summary>
    public static string LettersOf(int column) => new CellRef(0, column).ToString()[..^1];

    /// <summary>Everything there is to choose, whatever file is open.</summary>
    public static IReadOnlyList<PickerItem> AllOf(string id) => id switch
    {
        SheetsCommandIds.CsvSeparator =>
        [
            new(";", SheetsStrings.ChoiceSemicolon),
            new(",", SheetsStrings.ChoiceComma),
            new("\t", SheetsStrings.ChoiceTab),
            new("|", SheetsStrings.ChoiceVerticalBar),
        ],
        SheetsCommandIds.CsvDecimalMark => [new(".", SheetsStrings.ChoicePoint), new(",", SheetsStrings.ChoiceComma)],
        SheetsCommandIds.CsvColumnType => [.. s_types.Select(t => new PickerItem(t.ToString(), LabelOf(t)))],
        _ => [],
    };

    /// <summary>The same for this file: the mark that separates its fields is off.</summary>
    public IReadOnlyList<PickerItem> ItemsOf(string id) => id == SheetsCommandIds.CsvDecimalMark
        ? [.. AllOf(id).Select(i => i.Id == Separator.ToString() ? i with { DisabledReason = SheetsStrings.ReasonMarkSeparates } : i)]
        : AllOf(id);

    /// <summary>The id of what holds. The type of a column without values is none that can be chosen, and a column that is not there has none.</summary>
    public string? SelectedOf(string id) => id switch
    {
        SheetsCommandIds.CsvSeparator => Separator.ToString(),
        SheetsCommandIds.CsvDecimalMark => DecimalMark.ToString(),
        SheetsCommandIds.CsvColumnType => Type?.ToString(),
        _ => null,
    };

    /// <summary>What holds, as the user reads it.</summary>
    public string? LabelOf(string id) => id == SheetsCommandIds.CsvColumnType
        ? Type is { } type ? LabelOf(type) : null
        : ItemsOf(id).FirstOrDefault(i => i.Id == SelectedOf(id))?.Label;

    /// <summary>Why nothing can be chosen here, or null.</summary>
    public string? ReasonOf(string id) =>
        (IsEdited || IsSaving) && id is (SheetsCommandIds.CsvSeparator or SheetsCommandIds.CsvDecimalMark or SheetsCommandIds.CsvColumnType)
            ? IsSaving ? SheetsStrings.ReasonSaving : SheetsStrings.ReasonFileEdited
        : id != SheetsCommandIds.CsvColumnType ? null
        : Pending is not null ? SheetsStrings.ReasonTypeLoading
        : IsBroken ? SheetsStrings.ReasonTypeNotRead
        : !Csv.IsComplete ? SheetsStrings.ReasonTypeLoading
        : Type is null ? SheetsStrings.ReasonNoSuchColumn
        : null;

    /// <summary>Whether this is a choice that changes something.</summary>
    public bool Allows(string id, string? value) =>
        ReasonOf(id) is null && value != SelectedOf(id) && ItemsOf(id).Any(i => i.Id == value && i.DisabledReason is null);

    /// <summary>
    /// The options for reading the file with another separator or decimal mark. Only what the user chose is in them, or it would no longer be detected. A decimal mark that is
    /// the separator now was chosen for another one.
    /// </summary>
    public CsvOptions With(string id, char value)
    {
        var chosen = Pending ?? Csv.Options;
        return id == SheetsCommandIds.CsvDecimalMark
            ? chosen with { DecimalMark = value }
            : chosen with { Separator = value, DecimalMark = chosen.DecimalMark == value ? null : chosen.DecimalMark };
    }

    private static string LabelOf(ColumnType type) => type switch
    {
        ColumnType.Text => SheetsStrings.ChoiceText,
        ColumnType.Number => SheetsStrings.ChoiceNumber,
        ColumnType.Date => SheetsStrings.ChoiceDate,
        ColumnType.Bool => SheetsStrings.ChoiceBool,
        _ => SheetsStrings.ChoiceEmpty,
    };
}
