namespace Raffica.Sheets.Commands;

/// <summary>The ids of the commands of Sheets; <see cref="SheetsCommandCatalog"/> says everything else about them.</summary>
internal static class SheetsCommandIds
{
    public const string New = "file.new";
    public const string Open = "file.open";
    public const string Save = "file.save";
    public const string SaveAs = "file.saveAs";
    public const string CloseTab = "file.closeTab";
    public const string Settings = "app.settings";
    public const string About = "app.about";
    public const string Undo = "edit.undo";
    public const string Redo = "edit.redo";
    public const string Cut = "edit.cut";
    public const string Copy = "edit.copy";
    public const string Paste = "edit.paste";
    public const string PasteSpecial = "edit.pasteSpecial";
    public const string EditCell = "edit.cell";
    public const string ClearContents = "edit.clear";
    public const string FillDown = "edit.fillDown";
    public const string FillRight = "edit.fillRight";
    public const string Today = "edit.date";
    public const string TimeNow = "edit.time";
    public const string InsertCells = "cells.insert";
    public const string DeleteCells = "cells.delete";
    public const string HideRows = "rows.hide";
    public const string ShowRows = "rows.show";
    public const string HideColumns = "columns.hide";
    public const string ShowColumns = "columns.show";
    public const string AddSheet = "sheet.add";
    public const string RenameSheet = "sheet.rename";
    public const string DeleteSheet = "sheet.delete";
    public const string MoveSheetLeft = "sheet.moveLeft";
    public const string MoveSheetRight = "sheet.moveRight";
    public const string GoTo = "go.to";
    public const string PreviousSheet = "go.previousSheet";
    public const string NextSheet = "go.nextSheet";
    public const string SelectAll = "select.all";
    public const string OpenLink = "link.open";
    public const string CsvSeparator = "csv.separator";
    public const string CsvDecimalMark = "csv.decimalMark";
    public const string CsvColumnType = "csv.columnType";
    public const string CsvBar = "csv.bar";
    public const string CalculateNow = "calc.now";
    public const string CalculateManually = "calc.manual";
    public const string ZoomIn = "zoom.in";
    public const string ZoomOut = "zoom.out";
    public const string ZoomReset = "zoom.reset";
    public const string Navigator = "view.navigator";
}
