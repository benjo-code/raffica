namespace Raffica.Sheets.Documents;

// Whether the file has changes.
internal sealed partial class SheetsTab
{
    /// <summary>It has changes now, or none any more.</summary>
    public event Action? DirtyChanged;

    /// <summary>Whether the workbook is another one than that of the file. A change that was taken back leaves none, and what is typed and not in the workbook yet is none.</summary>
    public bool IsDirty => Session.Status.State != 0;

    // The chip shows what was told last.
    private void FollowDirty()
    {
        if (Chip.IsDirty != IsDirty)
        {
            Chip.IsDirty = IsDirty;
            DirtyChanged?.Invoke();
        }
    }
}
