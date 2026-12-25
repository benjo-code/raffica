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
    public static string GroupGoTo => Table.Get("GroupGoTo");
    public static string GroupTextFile => Table.Get("GroupTextFile");
    public static string GroupZoom => Table.Get("GroupZoom");
    public static string GroupPanes => Table.Get("GroupPanes");
    public static string CmdOpen => Table.Get("CmdOpen");
    public static string CmdCloseTab => Table.Get("CmdCloseTab");
    public static string CmdSettings => Table.Get("CmdSettings");
    public static string CmdAbout => Table.Get("CmdAbout");
    public static string DescAbout => Table.Get("DescAbout");
    public static string CmdGoTo => Table.Get("CmdGoTo");
    public static string DescGoTo => Table.Get("DescGoTo");
    public static string CmdPreviousSheet => Table.Get("CmdPreviousSheet");
    public static string CmdNextSheet => Table.Get("CmdNextSheet");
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
    public static string FormulaBarReadOnly => Table.Get("FormulaBarReadOnly");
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
    public static string CellTrue => Table.Get("CellTrue");
    public static string CellFalse => Table.Get("CellFalse");
    public static string CellErrorNull => Table.Get("CellErrorNull");
    public static string CellErrorDiv0 => Table.Get("CellErrorDiv0");
    public static string CellErrorValue => Table.Get("CellErrorValue");
    public static string CellErrorRef => Table.Get("CellErrorRef");
    public static string CellErrorName => Table.Get("CellErrorName");
    public static string CellErrorNum => Table.Get("CellErrorNum");
    public static string CellErrorNA => Table.Get("CellErrorNA");
    public static string CellErrorSpill => Table.Get("CellErrorSpill");
    public static string CellErrorCalc => Table.Get("CellErrorCalc");
    public static string AnnounceEmpty => Table.Get("AnnounceEmpty");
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

    /// <summary>Fills the <c>{0}</c> of a template.</summary>
    public static string Fill(string template, object? value)
    {
        ArgumentNullException.ThrowIfNull(template);
        return template.Replace("{0}", Convert.ToString(value, Culture), StringComparison.Ordinal);
    }
}
