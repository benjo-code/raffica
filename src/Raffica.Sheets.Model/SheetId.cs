namespace Raffica.Sheets.Model;

/// <summary>
/// What a sheet is known by for as long as its workbook is open, wherever it stands and whatever it is called. The workbook gives the ids, from 1 up in the order in
/// which sheets are read or added, never one twice, and they are not in the file. Whatever keeps a sheet for later keeps its id; the place of a sheet
/// (<see cref="Worksheet.Index"/>) only says where it stands now.
/// </summary>
public readonly record struct SheetId(int Value)
{
    /// <summary>The id of no sheet.</summary>
    public static SheetId None => default;
}
