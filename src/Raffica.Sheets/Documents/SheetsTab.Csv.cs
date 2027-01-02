using Raffica.Sheets.Bars;
using Raffica.Sheets.Commands;
using Raffica.Sheets.Csv;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Documents;

// The choices for a text file.
internal sealed partial class SheetsTab
{
    // What the file is being read again with.
    private CsvOptions? _pending;

    // The last type chosen for a column, until the worker has applied it. The number tells it from a later choice of the same column.
    private readonly Dictionary<int, (ColumnType Type, int Number)> _pendingTypes = [];
    private int _typeChoices;

    /// <summary>What can be chosen for the text file, for the column of the cell that has the input; null for a workbook.</summary>
    public CsvChoices? Choices
    {
        get
        {
            var isBroken = ActiveSheet != SheetId.None && Session.FailureOf(ActiveSheet) is not null;
            var column = View.Cells.Position.Selection.Input.Col;
            ColumnType? type = _pendingTypes.TryGetValue(column, out var chosen) ? chosen.Type : null;
            return Session.Csv is { } csv ? new CsvChoices(csv, column, isBroken, _pending, type, IsEdited, IsSaving) : null;
        }
    }

    /// <summary>Whether anything was entered or changed that reading the file again would forget. An edit that was taken back counts too, as it can be made again.</summary>
    public bool IsEdited => _entries is { HasAny: true } || Session.Status is { State: not 0 } or { CanUndo: true } or { CanRedo: true };

    /// <summary>Whether the text file is being read with other options, so that the cells that are shown are not the ones that were chosen.</summary>
    public bool IsRereading => _pending is not null;

    // A save makes a workbook of the file, which is none of its text any more.
    private string? ReasonNotToReread => IsSaving ? SheetsStrings.ReasonSaving : IsEdited || Session.Csv is null ? SheetsStrings.ReasonFileEdited : null;

    /// <summary>What the last change of a type did, until the file is read again.</summary>
    public ColumnChange? LastChange { get; private set; }

    /// <summary>
    /// Takes a choice of <see cref="CsvChoices"/>: reads the file again, or changes the type of the column that has the input. A value that is none, or that holds already,
    /// does nothing.
    /// </summary>
    public async Task ChooseAsync(string id, string? value)
    {
        if (_isDisposed || Choices is not { } choices || !choices.Allows(id, value))
        {
            return;
        }

        if (id == SheetsCommandIds.CsvColumnType)
        {
            await SetTypeAsync(choices.Column, Enum.Parse<ColumnType>(value!));
            return;
        }

        var reading = ReopenCsvAsync(choices.With(id, value![0]));
        Changed?.Invoke();
        await reading;
    }

    private async Task SetTypeAsync(int column, ColumnType type)
    {
        var (session, number) = (Session, ++_typeChoices);
        _pendingTypes[column] = (type, number);
        try
        {
            // The worker applies them one after the other, so the last one stays.
            var applying = session.SetColumnTypeAsync(column, type);
            Changed?.Invoke();
            var change = await applying;
            if (IsLast())
            {
                LastChange = new ColumnChange(column, change.Converted, change.LeftAsText);
            }
        }
        catch (OperationCanceledException)
        {
            // The file was closed or read again in the meantime.
        }
        finally
        {
            if (IsLast())
            {
                _pendingTypes.Remove(column);
            }

            if (!_isDisposed)
            {
                // With the new cells, or with the old type when it did not work.
                ShowState();
                Changed?.Invoke();
            }
        }

        // Neither a later choice for the column nor another read of the file came in between.
        bool IsLast() => _pendingTypes.TryGetValue(column, out var chosen) && chosen.Number == number;
    }
}
