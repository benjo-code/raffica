using Raffica.Sheets.Model;

namespace Raffica.Sheets.Xlsx.Writing;

/// <summary>
/// An item of a part and where it is by now. It is written from the original, so one that is back at its first place is the same as before, and not only as good.
/// </summary>
internal abstract record MovingItem(PlacedItem Original)
{
    /// <summary>The item with the places it has now, null when it is gone with its cell.</summary>
    public abstract PlacedItem? Now { get; }

    /// <summary>Follows one more shift: itself when that is nothing to it, null when it is not certain what becomes of it.</summary>
    /// <param name="step">The shift.</param>
    /// <param name="sheet">The sheet whose cells it stands on, when the shift moves any there.</param>
    /// <param name="home">The sheet that a reference without one means, null when that is not known.</param>
    public abstract MovingItem? Follow(CellStep step, SheetId? sheet, SheetId? home);
}
