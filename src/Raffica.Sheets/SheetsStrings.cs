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
}
