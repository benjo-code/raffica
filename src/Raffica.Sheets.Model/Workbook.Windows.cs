namespace Raffica.Sheets.Model;

/// <summary>What a window of the workbook shows of the list of sheets.</summary>
/// <param name="Active">The sheet that is active in it, null when the file names none that is there. For the first window <see cref="Workbook.ActiveSheet"/> says it.</param>
/// <param name="First">The sheet whose tab is the first one to be seen, null when the tabs are not scrolled.</param>
internal readonly record struct WindowSheets(SheetId? Active, SheetId? First);

public sealed partial class Workbook
{
    /// <summary>The windows of the file, in its order. A file says the sheets by their places, so they are kept here and not in <see cref="Unknown"/>. Belongs to the file.</summary>
    internal IReadOnlyList<WindowSheets> Windows { get; set; } = [];

    /// <summary>
    /// The places of the active sheet and of the first tab for each window, as a file says them: at least one, for the first window. A window whose active sheet is gone
    /// shows that of the first one, and tabs scrolled to a sheet that is gone are not scrolled any more.
    /// </summary>
    internal IReadOnlyList<(int Active, int First)> WindowPlaces()
    {
        var active = PlaceOf(_activeSheet) ?? 0;
        return Windows.Count == 0 ? [(active, 0)] : [.. Windows.Select((window, i) => (i == 0 ? active : PlaceOf(window.Active) ?? active, PlaceOf(window.First) ?? 0))];
    }

    private int? PlaceOf(SheetId? sheet) => sheet is { } id && TrySheet(id, out var found) ? found.Index : null;
}
