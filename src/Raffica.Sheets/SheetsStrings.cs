using System.Globalization;
using Raffica.Shell.Localization;

namespace Raffica.Sheets;

/// <summary>The texts of the Sheets app (English source, German translation); the shell controls bring their own.</summary>
internal static class SheetsStrings
{
    private static readonly StringTable Table = new("Raffica.Sheets.Strings", typeof(SheetsStrings).Assembly);

    /// <summary>The UI language; set once at startup, a change applies after a restart.</summary>
    public static CultureInfo Culture
    {
        get => Table.Culture;
        set => Table.Culture = value;
    }

    /// <summary>The text of a key; throws <see cref="InvalidOperationException"/> for a missing key.</summary>
    public static string Get(string key) => Table.Get(key);

    /// <summary>The text of a key in a given language (the current UI language is not touched); throws for a missing key.</summary>
    public static string GetIn(string key, CultureInfo culture) => Table.GetIn(key, culture);

    public static string WindowTitle => Table.Get("WindowTitle");
    public static string SpineName => Table.Get("SpineName");
    public static string OpenFileButton => Table.Get("OpenFileButton");
    public static string OpenDialogTitle => Table.Get("OpenDialogTitle");
    public static string OpenFilterAll => Table.Get("OpenFilterAll");
    public static string OpenFilterWorkbooks => Table.Get("OpenFilterWorkbooks");
    public static string OpenFilterText => Table.Get("OpenFilterText");
    public static string TabHome => Table.Get("TabHome");
    public static string TabData => Table.Get("TabData");
    public static string TabView => Table.Get("TabView");
    public static string GroupFile => Table.Get("GroupFile");
    public static string GroupEdit => Table.Get("GroupEdit");
    public static string GroupGoTo => Table.Get("GroupGoTo");
    public static string GroupTextFile => Table.Get("GroupTextFile");
    public static string GroupZoom => Table.Get("GroupZoom");
    public static string GroupPanes => Table.Get("GroupPanes");
    public static string CmdOpen => Table.Get("CmdOpen");
    public static string CmdSave => Table.Get("CmdSave");
    public static string CmdCloseTab => Table.Get("CmdCloseTab");
    public static string CmdSettings => Table.Get("CmdSettings");
    public static string CmdAbout => Table.Get("CmdAbout");
    public static string DescAbout => Table.Get("DescAbout");
    public static string CmdGoTo => Table.Get("CmdGoTo");
    public static string DescGoTo => Table.Get("DescGoTo");
    public static string CmdPreviousSheet => Table.Get("CmdPreviousSheet");
    public static string CmdNextSheet => Table.Get("CmdNextSheet");
    public static string CmdUndo => Table.Get("CmdUndo");
    public static string DescUndo => Table.Get("DescUndo");
    public static string CmdRedo => Table.Get("CmdRedo");
    public static string DescRedo => Table.Get("DescRedo");
    public static string CmdSelectAll => Table.Get("CmdSelectAll");
    public static string DescSelectAll => Table.Get("DescSelectAll");
    public static string CmdOpenLink => Table.Get("CmdOpenLink");
    public static string DescOpenLink => Table.Get("DescOpenLink");
    public static string CmdSeparator => Table.Get("CmdSeparator");
    public static string DescSeparator => Table.Get("DescSeparator");
    public static string CmdDecimalMark => Table.Get("CmdDecimalMark");
    public static string DescDecimalMark => Table.Get("DescDecimalMark");
    public static string CmdColumnType => Table.Get("CmdColumnType");
    public static string DescColumnType => Table.Get("DescColumnType");
    public static string CmdTextFileBar => Table.Get("CmdTextFileBar");
    public static string DescTextFileBar => Table.Get("DescTextFileBar");
    public static string CmdZoomIn => Table.Get("CmdZoomIn");
    public static string CmdZoomOut => Table.Get("CmdZoomOut");
    public static string CmdZoomReset => Table.Get("CmdZoomReset");
    public static string CmdNavigator => Table.Get("CmdNavigator");
    public static string DescNavigator => Table.Get("DescNavigator");
    public static string ReasonCannotSave => Table.Get("ReasonCannotSave");
    public static string ReasonEntryOpen => Table.Get("ReasonEntryOpen");
    public static string ReasonNothingToUndo => Table.Get("ReasonNothingToUndo");
    public static string ReasonNothingToRedo => Table.Get("ReasonNothingToRedo");
    public static string ReasonNoWorkbook => Table.Get("ReasonNoWorkbook");
    public static string ErrorTitle => Table.Get("ErrorTitle");
    public static string ErrorNotFound => Table.Get("ErrorNotFound");
    public static string ErrorAccessDenied => Table.Get("ErrorAccessDenied");
    public static string ErrorOldWorkbook => Table.Get("ErrorOldWorkbook");
    public static string ErrorEncrypted => Table.Get("ErrorEncrypted");
    public static string ErrorBinaryWorkbook => Table.Get("ErrorBinaryWorkbook");
    public static string ErrorOpenDocument => Table.Get("ErrorOpenDocument");
    public static string ErrorUtf16 => Table.Get("ErrorUtf16");
    public static string ErrorUtf32 => Table.Get("ErrorUtf32");
    public static string ErrorNotText => Table.Get("ErrorNotText");
    public static string ErrorNotAWorkbook => Table.Get("ErrorNotAWorkbook");
    public static string ErrorTooLarge => Table.Get("ErrorTooLarge");
    public static string ErrorOther => Table.Get("ErrorOther");
    public static string FailuresTitle => Table.Get("FailuresTitle");
    public static string FailuresMessage => Table.Get("FailuresMessage");
    public static string FailuresMoreFormat => Table.Get("FailuresMoreFormat");
    public static string ReadFailedTitle => Table.Get("ReadFailedTitle");
    public static string ReadFailedReason => Table.Get("ReadFailedReason");
    public static string ReadFailedDamaged => Table.Get("ReadFailedDamaged");
    public static string ReadFailedStopped => Table.Get("ReadFailedStopped");
    public static string ReadFailedOther => Table.Get("ReadFailedOther");
    public static string CellsName => Table.Get("CellsName");
    public static string NoSheetOfCells => Table.Get("NoSheetOfCells");
    public static string SheetWithoutCells => Table.Get("SheetWithoutCells");
    public static string ChartNotShown => Table.Get("ChartNotShown");
    public static string SheetLoading => Table.Get("SheetLoading");
    public static string SheetNotRead => Table.Get("SheetNotRead");
    public static string VerticalBarName => Table.Get("VerticalBarName");
    public static string HorizontalBarName => Table.Get("HorizontalBarName");
    public static string ReasonNoLink => Table.Get("ReasonNoLink");
    public static string ReasonLinksLoading => Table.Get("ReasonLinksLoading");
    public static string ReasonLinksNotRead => Table.Get("ReasonLinksNotRead");
    public static string NoteLinkNotOpened => Table.Get("NoteLinkNotOpened");
    public static string NotePlaceNotFound => Table.Get("NotePlaceNotFound");
    public static string NoteSheetHidden => Table.Get("NoteSheetHidden");
    public static string NameBoxName => Table.Get("NameBoxName");
    public static string NameBoxHelp => Table.Get("NameBoxHelp");
    public static string FormulaBarName => Table.Get("FormulaBarName");
    public static string EntryBoxName => Table.Get("EntryBoxName");
    public static string FormulaBarHelp => Table.Get("FormulaBarHelp");
    public static string NoteKeptAsText => Table.Get("NoteKeptAsText");
    public static string NoteConvert => Table.Get("NoteConvert");
    public static string NoteConvertName => Table.Get("NoteConvertName");
    public static string NoteEntryWaits => Table.Get("NoteEntryWaits");
    public static string NoteUnknownFunction => Table.Get("NoteUnknownFunction");
    public static string RefusedPartOfArray => Table.Get("RefusedPartOfArray");
    public static string RefusedNotRead => Table.Get("RefusedNotRead");
    public static string RefusedLostFormulas => Table.Get("RefusedLostFormulas");
    public static string RefusedHistory => Table.Get("RefusedHistory");
    public static string RefusedTableHeader => Table.Get("RefusedTableHeader");
    public static string RefusedTableTotals => Table.Get("RefusedTableTotals");
    public static string RefusedFileNotReadable => Table.Get("RefusedFileNotReadable");
    public static string RefusedTooLarge => Table.Get("RefusedTooLarge");
    public static string RefusedBadFormula => Table.Get("RefusedBadFormula");
    public static string RefusedTruncated => Table.Get("RefusedTruncated");
    public static string RefusedOther => Table.Get("RefusedOther");
    public static string FormulaBarLoading => Table.Get("FormulaBarLoading");
    public static string FormulaBarNotRead => Table.Get("FormulaBarNotRead");
    public static string NoteNoSuchPlace => Table.Get("NoteNoSuchPlace");
    public static string ReasonZoomMax => Table.Get("ReasonZoomMax");
    public static string ReasonZoomMin => Table.Get("ReasonZoomMin");
    public static string ReasonZoomIsNormal => Table.Get("ReasonZoomIsNormal");
    public static string StatusAverage => Table.Get("StatusAverage");
    public static string StatusCount => Table.Get("StatusCount");
    public static string StatusMin => Table.Get("StatusMin");
    public static string StatusMax => Table.Get("StatusMax");
    public static string StatusSum => Table.Get("StatusSum");
    public static string StatusRowsLoading => Table.Get("StatusRowsLoading");
    public static string StatusRowsNotRead => Table.Get("StatusRowsNotRead");
    public static string AnnounceEmpty => Table.Get("AnnounceEmpty");
    public static string AnnounceShowsNothing => Table.Get("AnnounceShowsNothing");
    public static string AnnounceLoading => Table.Get("AnnounceLoading");
    public static string AnnounceFormula => Table.Get("AnnounceFormula");
    public static string AnnounceDate => Table.Get("AnnounceDate");
    public static string AnnouncePercent => Table.Get("AnnouncePercent");
    public static string AnnounceRange => Table.Get("AnnounceRange");
    public static string AnnounceOneRow => Table.Get("AnnounceOneRow");
    public static string AnnounceRows => Table.Get("AnnounceRows");
    public static string AnnounceOneColumn => Table.Get("AnnounceOneColumn");
    public static string AnnounceColumns => Table.Get("AnnounceColumns");
    public static string AnnounceRanges => Table.Get("AnnounceRanges");
    public static string CsvSeparatedBySemicolons => Table.Get("CsvSeparatedBySemicolons");
    public static string CsvSeparatedByCommas => Table.Get("CsvSeparatedByCommas");
    public static string CsvSeparatedByTabs => Table.Get("CsvSeparatedByTabs");
    public static string CsvSeparatedByBars => Table.Get("CsvSeparatedByBars");
    public static string CsvOneColumn => Table.Get("CsvOneColumn");
    public static string CsvDecimalPoint => Table.Get("CsvDecimalPoint");
    public static string CsvDecimalComma => Table.Get("CsvDecimalComma");
    public static string CsvEmptyFile => Table.Get("CsvEmptyFile");
    public static string CsvHeaderOnly => Table.Get("CsvHeaderOnly");
    public static string CsvReading => Table.Get("CsvReading");
    public static string CsvNotReadToEnd => Table.Get("CsvNotReadToEnd");
    public static string CsvTheColumnHasAType => Table.Get("CsvTheColumnHasAType");
    public static string CsvTheColumnIsText => Table.Get("CsvTheColumnIsText");
    public static string CsvNoColumnHasAType => Table.Get("CsvNoColumnHasAType");
    public static string CsvOneColumnHasAType => Table.Get("CsvOneColumnHasAType");
    public static string CsvColumnsHaveAType => Table.Get("CsvColumnsHaveAType");
    public static string CsvOneIsText => Table.Get("CsvOneIsText");
    public static string CsvAreText => Table.Get("CsvAreText");
    public static string CsvOneRowNotLoaded => Table.Get("CsvOneRowNotLoaded");
    public static string CsvRowsNotLoaded => Table.Get("CsvRowsNotLoaded");
    public static string CsvInvalidBytes => Table.Get("CsvInvalidBytes");
    public static string CsvReadAsWindows1252 => Table.Get("CsvReadAsWindows1252");
    public static string CsvColumnChanged => Table.Get("CsvColumnChanged");
    public static string CsvNoValueConverted => Table.Get("CsvNoValueConverted");
    public static string CsvOneValueConverted => Table.Get("CsvOneValueConverted");
    public static string CsvValuesConverted => Table.Get("CsvValuesConverted");
    public static string CsvOneLeftAsText => Table.Get("CsvOneLeftAsText");
    public static string CsvLeftAsText => Table.Get("CsvLeftAsText");
    public static string ChoiceSemicolon => Table.Get("ChoiceSemicolon");
    public static string ChoiceComma => Table.Get("ChoiceComma");
    public static string ChoiceTab => Table.Get("ChoiceTab");
    public static string ChoiceVerticalBar => Table.Get("ChoiceVerticalBar");
    public static string ChoicePoint => Table.Get("ChoicePoint");
    public static string ChoiceText => Table.Get("ChoiceText");
    public static string ChoiceNumber => Table.Get("ChoiceNumber");
    public static string ChoiceDate => Table.Get("ChoiceDate");
    public static string ChoiceBool => Table.Get("ChoiceBool");
    public static string ChoiceEmpty => Table.Get("ChoiceEmpty");
    public static string TypeOfColumn => Table.Get("TypeOfColumn");
    public static string CloseImportBar => Table.Get("CloseImportBar");
    public static string CloseSheetNotes => Table.Get("CloseSheetNotes");
    public static string SheetNotesName => Table.Get("SheetNotesName");
    public static string SheetTabsName => Table.Get("SheetTabsName");
    public static string ScrollSheetTabsLeft => Table.Get("ScrollSheetTabsLeft");
    public static string ScrollSheetTabsRight => Table.Get("ScrollSheetTabsRight");
    public static string ReasonFirstSheet => Table.Get("ReasonFirstSheet");
    public static string ReasonLastSheet => Table.Get("ReasonLastSheet");
    public static string NavigatorSheets => Table.Get("NavigatorSheets");
    public static string NavigatorNames => Table.Get("NavigatorNames");
    public static string NavigatorTables => Table.Get("NavigatorTables");
    public static string NavigatorDrawings => Table.Get("NavigatorDrawings");
    public static string NavigatorHidden => Table.Get("NavigatorHidden");
    public static string NavigatorExternalLinks => Table.Get("NavigatorExternalLinks");
    public static string NavigatorChart => Table.Get("NavigatorChart");
    public static string NavigatorSheet => Table.Get("NavigatorSheet");
    public static string NavigatorName => Table.Get("NavigatorName");
    public static string NavigatorMore => Table.Get("NavigatorMore");
    public static string NavigatorNotListed => Table.Get("NavigatorNotListed");
    public static string NavigatorOneWorkbook => Table.Get("NavigatorOneWorkbook");
    public static string NavigatorWorkbooks => Table.Get("NavigatorWorkbooks");
    public static string NavigatorNeverFetched => Table.Get("NavigatorNeverFetched");
    public static string NavigatorReading => Table.Get("NavigatorReading");
    public static string UnnamedSheet => Table.Get("UnnamedSheet");
    public static string NoteEntryHidden => Table.Get("NoteEntryHidden");
    public static string NoteEntryWithoutCells => Table.Get("NoteEntryWithoutCells");
    public static string ReasonNoTextFile => Table.Get("ReasonNoTextFile");
    public static string ReasonMarkSeparates => Table.Get("ReasonMarkSeparates");
    public static string ReasonFileEdited => Table.Get("ReasonFileEdited");
    public static string ReasonTypeLoading => Table.Get("ReasonTypeLoading");
    public static string ReasonTypeNotRead => Table.Get("ReasonTypeNotRead");
    public static string ReasonNoSuchColumn => Table.Get("ReasonNoSuchColumn");
    public static string NoteOneRuleSkipped => Table.Get("NoteOneRuleSkipped");
    public static string NoteRulesSkipped => Table.Get("NoteRulesSkipped");
    public static string NoteRightToLeft => Table.Get("NoteRightToLeft");
    public static string NoteNotDrawn => Table.Get("NoteNotDrawn");
    public static string NoteRowsNotRead => Table.Get("NoteRowsNotRead");
    public static string MenuFile => Table.Get("MenuFile");
    public static string MenuEdit => Table.Get("MenuEdit");
    public static string MenuWindow => Table.Get("MenuWindow");
    public static string MenuOpenRecent => Table.Get("MenuOpenRecent");
    public static string MenuNoRecent => Table.Get("MenuNoRecent");
    public static string MenuMinimize => Table.Get("MenuMinimize");
    public static string MenuZoomWindow => Table.Get("MenuZoomWindow");
    public static string MenuBringAllToFront => Table.Get("MenuBringAllToFront");

    /// <summary>Fills the <c>{0}</c> of a template.</summary>
    public static string Fill(string template, object? value)
    {
        ArgumentNullException.ThrowIfNull(template);
        return template.Replace("{0}", Convert.ToString(value, Culture), StringComparison.Ordinal);
    }

    /// <summary>Fills the <c>{0}</c> and the <c>{1}</c> of a template.</summary>
    public static string Fill(string template, object? first, object? second) =>
        Fill(template, first).Replace("{1}", Convert.ToString(second, Culture), StringComparison.Ordinal);

    /// <summary>A count with the group separator of the UI language.</summary>
    public static string Count(long count) => count.ToString("N0", Culture);
}
