using Raffica.Sheets.Bars;
using Raffica.Sheets.Commands;
using Raffica.Sheets.Csv;

namespace Raffica.Sheets.Documents;

// The choices for a text file.
internal sealed partial class SheetsTab
{
    // What the file is being read again with.
    private CsvOptions? _pending;

    /// <summary>What can be chosen for the text file, for the column of the cell that has the input; null for a workbook.</summary>
    public CsvChoices? Choices
    {
        get
        {
            var isBroken = ActiveSheet >= 0 && Session.FailureOf(ActiveSheet) is not null;
            return Session.Csv is { } csv ? new CsvChoices(csv, View.Cells.Position.Selection.Input.Col, isBroken, _pending) : null;
        }
    }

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
        var session = Session;
        try
        {
            var change = await session.SetColumnTypeAsync(column, type);
            if (ReferenceEquals(session, Session))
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
            if (!_isDisposed)
            {
                // With the new cells, or with the old type when it did not work.
                ShowState();
                Changed?.Invoke();
            }
        }
    }
}
