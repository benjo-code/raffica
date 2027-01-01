namespace Raffica.Sheets.Model;

/// <summary>
/// The defined names that an edit has replaced, for its undo: for a workbook what <see cref="SheetState"/> is for a sheet.
/// </summary>
internal sealed class WorkbookState(Workbook workbook, long revision, bool changedCells, bool changedInputs)
{
    private ListState? _names;
    private bool _isEnded;

    public long Revision { get; } = revision;

    public bool ChangedCells { get; } = changedCells;

    public bool ChangedInputs { get; } = changedInputs;

    public bool IsEmpty => _names is null;

    /// <summary>About the memory this takes.</summary>
    public long Bytes => _names?.Bytes ?? 0;

    /// <summary>Ends the edit.</summary>
    public void Shrink()
    {
        _names = ((ICapturedList)workbook.Names).EndCapture();
        _isEnded = true;
    }

    /// <summary>Takes the edit back at once, revision included. Nothing else may have changed the workbook since.</summary>
    public void Revert()
    {
        if (!_isEnded)
        {
            Shrink();
        }

        _names?.Revert();
        workbook.Revert(this);
    }

    /// <summary>Undoes the edit, or does it again, as a change like any other.</summary>
    public void Restore() => _names?.Restore();
}

/// <summary>A shift of cells that was made.</summary>
/// <param name="Shift">The shift.</param>
/// <param name="Rewrite">
/// What a formula of a chart or a shape is after the shift: the same string when it does not change, null when it cannot be followed. The id is that of the sheet that a
/// reference without one means; without it such a formula cannot be followed. The workbook tells the names of the sheets: the one that is saved, which is another one
/// than the edited one when a copy is written.
/// </param>
/// <param name="Edit">The edit it belongs to: the same for a shift and the one that takes it back.</param>
internal sealed record RecordedShift(Shift Shift, Func<string, SheetId?, Workbook, string?> Rewrite, object Edit);
