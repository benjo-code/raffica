using System.Globalization;
using Raffica.Sheets.Model;
using Raffica.Sheets.Reading;

namespace Raffica.Sheets.Bars;

/// <summary>What the app says of a sheet, the same everywhere.</summary>
internal static class SheetWording
{
    // A sheet name of Excel has 31 characters, that of another program any number.
    private const int MaxNameLength = 300;

    /// <summary>The name in one line, or the place of the sheet in the file when nothing of the name can be seen.</summary>
    public static string NameOf(SheetEntry sheet)
    {
        ArgumentNullException.ThrowIfNull(sheet);
        var name = CellContent.Plain(CellContent.Cut(sheet.Name, MaxNameLength));
        return name.All(c => char.IsWhiteSpace(c) || char.GetUnicodeCategory(c) == UnicodeCategory.Format) ? SheetsStrings.Fill(SheetsStrings.UnnamedSheet, sheet.Index + 1) : name;
    }

    /// <summary>Why no cell of the sheet can be shown, or null.</summary>
    public static string? RefusalOf(SheetEntry sheet)
    {
        ArgumentNullException.ThrowIfNull(sheet);
        return sheet.Visibility != SheetVisibility.Visible ? SheetsStrings.NoteSheetHidden
            : sheet.Kind != SheetKind.Cells ? SheetsStrings.SheetWithoutCells
            : null;
    }
}
