namespace Raffica.Sheets.Model;

/// <summary>The sheets in their order with their names, and which of them was active.</summary>
internal sealed record SheetList(IReadOnlyList<(Worksheet Sheet, string Name)> Sheets, SheetId Active);

/// <summary>
/// What an edit has replaced in the workbook itself, for its undo: the defined names, and the list of sheets with their order, their names and the active one. It is for a
/// workbook what <see cref="SheetState"/> is for a sheet. A sheet that was removed is held by this, as the object it was.
/// </summary>
internal sealed class WorkbookState(Workbook workbook, SheetList before, long revision, bool changedCells, bool changedInputs)
{
    // Let go of at the end of the edit, so that a step of the history keeps no sheet alive that it does not need.
    private SheetList? _before = before;
    private ListState? _names;

    // What it was before the edit, null when it is the same now.
    private IReadOnlyList<(Worksheet Sheet, string Name)>? _sheets;
    private SheetId? _active;
    private bool _isEnded;

    public long Revision { get; } = revision;

    public bool ChangedCells { get; } = changedCells;

    public bool ChangedInputs { get; } = changedInputs;

    /// <summary>Whether the edit changed nothing of all this. Known once it is ended.</summary>
    public bool IsEmpty => _names is null && _sheets is null && _active is null;

    /// <summary>Whether the list of sheets was changed: their order, their names, or which there are. Known once the edit is ended.</summary>
    public bool HasSheets => _sheets is not null;

    /// <summary>The sheets of the former list, which this keeps alive: also those that are removed by now.</summary>
    public IEnumerable<Worksheet> HeldSheets => _sheets?.Select(each => each.Sheet) ?? [];

    /// <summary>About the memory this takes. A removed sheet does not count: it was there before the edit.</summary>
    public long Bytes => (_names?.Bytes ?? 0) + (_sheets?.Sum(each => 24 + SheetState.SizeOf(each.Name)) ?? 0);

    /// <summary>Ends the edit.</summary>
    public void Shrink()
    {
        _names = ((ICapturedList)workbook.Names).EndCapture();
        var (former, now) = (_before!, workbook.SheetList());
        _sheets = former.Sheets.SequenceEqual(now.Sheets) ? null : former.Sheets;
        _active = former.Active == now.Active ? null : former.Active;
        (_before, _isEnded) = (null, true);
    }

    /// <summary>Takes the edit back at once, revision included. Nothing else may have changed the workbook since.</summary>
    public void Revert()
    {
        if (!_isEnded)
        {
            Shrink();
        }

        _names?.Revert();
        workbook.FillSheets(_sheets, _active);
        workbook.Revert(this);
    }

    /// <summary>
    /// Undoes the edit, or does it again, as a change like any other. An active sheet that the edit did not change stays what it is now, or, when it goes with this, the
    /// next one is active as after <see cref="Workbook.RemoveSheet"/>.
    /// </summary>
    public void Restore()
    {
        _names?.Restore();
        if (_sheets is not null || _active is not null)
        {
            workbook.Restore(_sheets, _active);
        }
    }
}

/// <summary>
/// An edit after which what the model does not hold (pictures, charts, notes) has to follow in a save. It needs no workbook and keeps to the names that the sheets had when it
/// was made, so it gives the same whenever it is asked, also when a sheet was removed or renamed since, and for a copy that is written on another thread.
/// </summary>
/// <param name="Edit">The edit it belongs to: the same for a change and the one that takes it back. The two cancel when nothing stands between them.</param>
internal abstract record RecordedChange(object Edit);

/// <summary>A shift of cells that was made.</summary>
/// <param name="Shift">The shift.</param>
/// <param name="Rewrite">
/// What a formula of a chart or a shape is after the shift: the same string when it does not change, null when it cannot be followed. The id is that of the sheet that a
/// reference without one means; without it such a formula cannot be followed.
/// </param>
/// <param name="Edit">The edit it belongs to.</param>
internal sealed record RecordedShift(Shift Shift, Func<string, SheetId?, string?> Rewrite, object Edit) : RecordedChange(Edit);

/// <summary>A new name of a sheet.</summary>
/// <param name="Sheet">The sheet.</param>
/// <param name="From">Its name before.</param>
/// <param name="To">Its name afterwards.</param>
/// <param name="Rewrite">What a formula of a chart or a shape is afterwards: the same string when it does not change, null when it cannot be followed.</param>
/// <param name="Edit">The edit it belongs to.</param>
internal sealed record RecordedRename(SheetId Sheet, string From, string To, Func<string, string?> Rewrite, object Edit) : RecordedChange(Edit);

/// <summary>A sheet that was removed. What takes it back is the same change once more.</summary>
/// <param name="Sheet">The sheet.</param>
/// <param name="Name">The name it had.</param>
/// <param name="Rewrite">
/// What a formula of a chart or a shape is afterwards, with "#REF!" for what it read there, and whether it reads something that is lost, by a name too; null when it cannot be
/// followed. The id is that of the sheet that a reference without one means.
/// </param>
/// <param name="Edit">The edit it belongs to.</param>
internal sealed record RecordedRemoval(SheetId Sheet, string Name, Func<string, SheetId?, (string Text, bool IsLost)?> Rewrite, object Edit) : RecordedChange(Edit);
