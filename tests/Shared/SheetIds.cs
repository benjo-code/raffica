using Raffica.Sheets.Model;

namespace Raffica.TestSupport;

/// <summary>The ids of the sheets of a workbook whose sheets were only read or added, never moved or deleted: there the id follows from the place.</summary>
internal static class SheetIds
{
    /// <summary>The id of the sheet that was read or added as the one with this number, from 0.</summary>
    public static SheetId Nth(int number) => new(number + 1);

    /// <summary>The number of a sheet by its id, from 0, -1 for none.</summary>
    public static int NumberOf(SheetId sheet) => sheet.Value - 1;
}
