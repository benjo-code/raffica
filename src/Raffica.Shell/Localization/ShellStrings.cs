using System.Globalization;

namespace Raffica.Shell.Localization;

/// <summary>The texts the shell controls bring along (English source, German translation).</summary>
public static class ShellStrings
{
    private static readonly StringTable Table = new("Raffica.Shell.Strings", typeof(ShellStrings).Assembly);

    /// <summary>The UI language; set once at startup, a change applies after a restart.</summary>
    public static CultureInfo Culture
    {
        get => Table.Culture;
        set => Table.Culture = value;
    }

    /// <summary>The value of a key by name (for tools such as the gallery's <c>--print-string</c>).</summary>
    public static string Get(string key) => Table.Get(key);

    /// <summary>The value of a key in an explicit language (used by <see cref="KeyNames"/>).</summary>
    public static string GetIn(string key, CultureInfo culture) => Table.GetIn(key, culture);

    public static string Close => Table.Get("Close");
    public static string Cancel => Table.Get("Cancel");
    public static string Ok => Table.Get("Ok");

    // The cards of saving, closing and recovery (shared by Write and Sheets).
    public static string Save => Table.Get("Save");
    public static string SaveAs => Table.Get("SaveAs");
    public static string UnsavedTitle => Table.Get("UnsavedTitle");
    public static string UnsavedDontSave => Table.Get("UnsavedDontSave");
    public static string ChangedTitle => Table.Get("ChangedTitle");
    public static string ChangedOverwrite => Table.Get("ChangedOverwrite");
    public static string SaveErrorTitle => Table.Get("SaveErrorTitle");
    public static string SaveErrorKept => Table.Get("SaveErrorKept");
    public static string RecoveryTitle => Table.Get("RecoveryTitle");
    public static string RecoveryRestore => Table.Get("RecoveryRestore");
    public static string RecoveryDiscard => Table.Get("RecoveryDiscard");
    public static string RecoveryLater => Table.Get("RecoveryLater");

    /// <summary>The question about the unsaved changes of <paramref name="fileName"/>.</summary>
    public static string UnsavedMessage(string fileName) => Table.Get("UnsavedMessageFormat").Replace("{0}", fileName, StringComparison.Ordinal);

    /// <summary>The question about <paramref name="fileName"/>, changed by another program.</summary>
    public static string ChangedMessage(string fileName) => Table.Get("ChangedMessageFormat").Replace("{0}", fileName, StringComparison.Ordinal);

    /// <summary>The text of the recovery card of the app called <paramref name="appName"/>.</summary>
    public static string RecoveryBody(string appName) => string.Format(Culture, Table.Get("RecoveryBodyFormat"), appName);

    /// <summary>One copy of the recovery card: its title and when it was written.</summary>
    public static string RecoveryEntry(string title, string written) => string.Format(Culture, Table.Get("RecoveryEntryFormat"), title, written);

    /// <summary>"… and {0} more" copies.</summary>
    public static string RecoveryMore(int count) => string.Format(Culture, Table.Get("RecoveryMoreFormat"), count);

    /// <summary>The title of the untitled document with this number (the first has none).</summary>
    public static string Untitled(int number) => number == 1 ? Table.Get("UntitledName") : string.Format(Culture, Table.Get("UntitledNumberedFormat"), number);

    /// <summary>The title of the first untitled document.</summary>
    public static string UntitledName => Untitled(1);
    public static string NotificationInfo => Table.Get("NotificationInfo");
    public static string NotificationWarning => Table.Get("NotificationWarning");
    public static string NotificationError => Table.Get("NotificationError");
    public static string SearchCommands => Table.Get("SearchCommands");
    public static string More => Table.Get("More");
    public static string ZoomOut => Table.Get("ZoomOut");
    public static string ZoomIn => Table.Get("ZoomIn");
    public static string ZoomLevel => Table.Get("ZoomLevel");
    public static string PickerMixed => Table.Get("PickerMixed");
    public static string RibbonMore => Table.Get("RibbonMore");
    public static string RibbonScrollLeft => Table.Get("RibbonScrollLeft");
    public static string RibbonScrollRight => Table.Get("RibbonScrollRight");
    public static string RibbonFile => Table.Get("RibbonFile");
    public static string RibbonTabsOnly => Table.Get("RibbonTabsOnly");
    public static string RibbonShowBand => Table.Get("RibbonShowBand");
    public static string ContextCut => Table.Get("ContextCut");
    public static string ContextCopy => Table.Get("ContextCopy");
    public static string ContextPaste => Table.Get("ContextPaste");
    public static string ContextSelectAll => Table.Get("ContextSelectAll");
    public static string ContextUndo => Table.Get("ContextUndo");
    public static string ContextRedo => Table.Get("ContextRedo");
    public static string SearchNoResults => Table.Get("SearchNoResults");
    public static string NewDocument => Table.Get("NewDocument");
    public static string CloseDocument => Table.Get("CloseDocument");
    public static string TabsAll => Table.Get("TabsAll");
    public static string ChipClose => Table.Get("ChipClose");
    public static string ChipMoveLeft => Table.Get("ChipMoveLeft");
    public static string ChipMoveRight => Table.Get("ChipMoveRight");
    public static string Minimize => Table.Get("Minimize");
    public static string Maximize => Table.Get("Maximize");
    public static string Restore => Table.Get("Restore");
    public static string PaneNavigation => Table.Get("PaneNavigation");
    public static string PaneComments => Table.Get("PaneComments");
    public static string PaneFormat => Table.Get("PaneFormat");
    public static string PaneDocument => Table.Get("PaneDocument");

    /// <summary>The name of the status bar as a stop of the F6 ring.</summary>
    public static string PaneStatusBar => Table.Get("PaneStatusBar");

    /// <summary>The name of the zoom value in the status bar, which opens the menu of the zoom modes.</summary>
    public static string ZoomMenu(string value) => string.Format(Culture, Table.Get("ZoomMenu"), value);

    /// <summary>The name of the page number field in the status bar.</summary>
    public static string StatusPageField => Table.Get("StatusPageField");

    /// <summary>The word in front of the page number field.</summary>
    public static string StatusPageBefore => Table.Get("StatusPageBefore");

    /// <summary>"of {0}": the number of pages behind the page number field.</summary>
    public static string StatusPageAfter(int count) => string.Format(Culture, Table.Get("StatusPageAfterFormat"), count);

    /// <summary>Why the page number field went nowhere: what was typed is not a page from 1 to <paramref name="count"/>.</summary>
    public static string StatusPageRefused(int count) => string.Format(Culture, Table.Get("StatusPageRefusedFormat"), count);

    /// <summary>The name of the close button in the header of the pane called <paramref name="pane"/>.</summary>
    public static string PaneClose(string pane) => string.Format(Culture, Table.Get("PaneClose"), pane);

    /// <summary>The name of the index at the left window edge (its tabs open the panes on that side), for assistive technology and the F6 ring.</summary>
    public static string SideIndexLeft => Table.Get("SideIndexLeft");

    /// <summary>The name of the index at the right window edge.</summary>
    public static string SideIndexRight => Table.Get("SideIndexRight");

    public static string FieldCodeHint => Table.Get("FieldCodeHint");
    public static string StartNew => Table.Get("StartNew");
    public static string StartOpen => Table.Get("StartOpen");
    public static string StartBlankDocument => Table.Get("StartBlankDocument");
    public static string StartDocuments => Table.Get("StartDocuments");
    public static string StartDesktop => Table.Get("StartDesktop");
    public static string StartDownloads => Table.Get("StartDownloads");
    public static string StartLocations => Table.Get("StartLocations");
    public static string StartRecentFolders => Table.Get("StartRecentFolders");
    public static string StartFiles => Table.Get("StartFiles");
    public static string StartFilter => Table.Get("StartFilter");
    public static string StartColumnName => Table.Get("StartColumnName");
    public static string StartColumnFolder => Table.Get("StartColumnFolder");
    public static string StartColumnOpened => Table.Get("StartColumnOpened");
    public static string StartGroupPinned => Table.Get("StartGroupPinned");
    public static string StartGroupToday => Table.Get("StartGroupToday");
    public static string StartGroupEarlier => Table.Get("StartGroupEarlier");

    /// <summary>The name of the pin button of a row of Start's file table ("Pin a.docx").</summary>
    public static string StartPin(string file) => string.Format(Culture, Table.Get("StartPin"), file);

    /// <summary>The name of the pin button of a pinned row ("Unpin a.docx").</summary>
    public static string StartUnpin(string file) => string.Format(Culture, Table.Get("StartUnpin"), file);

    /// <summary>The name of the button that opens the menu of a row ("More for a.docx").</summary>
    public static string StartMore(string file) => string.Format(Culture, Table.Get("StartMore"), file);

    public static string StartMenuOpen => Table.Get("StartMenuOpen");
    public static string StartMenuPin => Table.Get("StartMenuPin");
    public static string StartMenuUnpin => Table.Get("StartMenuUnpin");
    public static string StartMenuOpenFolder => Table.Get("StartMenuOpenFolder");
    public static string StartMenuRemove => Table.Get("StartMenuRemove");
    public static string StartFilesEmpty => Table.Get("StartFilesEmpty");
    public static string StartFilterEmpty => Table.Get("StartFilterEmpty");
    public static string StartPinLimit => Table.Get("StartPinLimit");

    /// <summary>The automation name of Start's left column (a navigation landmark).</summary>
    public static string StartNav => Table.Get("StartNav");

    /// <summary>The automation name of the list of Start's file table.</summary>
    public static string StartFileList => Table.Get("StartFileList");
    public static string SettingsTitle => Table.Get("SettingsTitle");
    public static string SettingsTheme => Table.Get("SettingsTheme");
    public static string SettingsThemeLight => Table.Get("SettingsThemeLight");
    public static string SettingsThemeDark => Table.Get("SettingsThemeDark");
    public static string SettingsThemeSystem => Table.Get("SettingsThemeSystem");
    public static string SettingsLanguage => Table.Get("SettingsLanguage");
    public static string SettingsRestartNote => Table.Get("SettingsRestartNote");
    public static string SettingsCompact => Table.Get("SettingsCompact");
    public static string SettingsAutosave => Table.Get("SettingsAutosave");

    public static string LinkTitle => Table.Get("LinkTitle");
    public static string LinkMessage => Table.Get("LinkMessage");
    public static string LinkAddressName => Table.Get("LinkAddressName");
    public static string LinkOpen => Table.Get("LinkOpen");
    public static string LinkWarningUserInfo => Table.Get("LinkWarningUserInfo");

    /// <summary>The warning of the link card for an internationalised host name, with the decoded host.</summary>
    public static string LinkWarningPunycode(string host) => string.Format(Culture, Table.Get("LinkWarningPunycodeFormat"), host);

    /// <summary>"Focus: {0}": the status bar text during F6 pane navigation.</summary>
    public static string FocusPane(string pane) => string.Format(Culture, Table.Get("FocusPane"), pane);

    /// <summary>"Search (Ctrl+K)": the tooltip of the search field; the shortcut inside is formatted by <see cref="KeyNames"/>.</summary>
    public static string SearchTooltip(string shortcut) => string.Format(Culture, Table.Get("SearchTooltip"), shortcut);

    /// <summary>"{0}, unsaved changes": the automation name of a document chip with unsaved changes and of its entry in the list of documents.</summary>
    public static string TabUnsavedName(string title) => string.Format(Culture, Table.Get("TabUnsavedNameFormat"), title);

    /// <summary>"More commands in {0}": the name of the overflow button of a compact ribbon group.</summary>
    public static string RibbonGroupMore(string group) => string.Format(Culture, Table.Get("RibbonGroupMore"), group);

    public static string PrintCardTitle => Table.Get("PrintCardTitle");
    public static string PrintCardPrinter => Table.Get("PrintCardPrinter");
    public static string PrintCardPages => Table.Get("PrintCardPages");
    public static string PrintCardCopies => Table.Get("PrintCardCopies");
    public static string PrintCardCollate => Table.Get("PrintCardCollate");
    public static string PrintCardScaling => Table.Get("PrintCardScaling");
    public static string PrintCardDuplex => Table.Get("PrintCardDuplex");
    public static string PrintCardOrientation => Table.Get("PrintCardOrientation");
    public static string PrintCopiesInvalid => Table.Get("PrintCopiesInvalid");
    public static string PrintDuplexDefault => Table.Get("PrintDuplexDefault");
    public static string PrintDuplexLong => Table.Get("PrintDuplexLong");
    public static string PrintDuplexOff => Table.Get("PrintDuplexOff");
    public static string PrintDuplexShort => Table.Get("PrintDuplexShort");
    public static string PrintErrorDialog => Table.Get("PrintErrorDialog");
    public static string PrintErrorPage => Table.Get("PrintErrorPage");
    public static string PrintErrorStart => Table.Get("PrintErrorStart");
    public static string PrintJobCancelling => Table.Get("PrintJobCancelling");
    public static string PrintJobPreparing => Table.Get("PrintJobPreparing");
    public static string PrintJobProgressFormat => Table.Get("PrintJobProgressFormat");
    public static string PrintJobTitleFormat => Table.Get("PrintJobTitleFormat");
    public static string PrintLockedReason => Table.Get("PrintLockedReason");
    public static string PrintNoPrinter => Table.Get("PrintNoPrinter");
    public static string PrintNoService => Table.Get("PrintNoService");
    public static string PrintOrientationDefault => Table.Get("PrintOrientationDefault");
    public static string PrintOrientationLandscape => Table.Get("PrintOrientationLandscape");
    public static string PrintOrientationPortrait => Table.Get("PrintOrientationPortrait");
    public static string PrintPagesAll => Table.Get("PrintPagesAll");
    public static string PrintPagesCurrent => Table.Get("PrintPagesCurrent");
    public static string PrintPagesRange => Table.Get("PrintPagesRange");
    public static string PrintRangeInvalidFormat => Table.Get("PrintRangeInvalidFormat");
    public static string PrintRangeLabel => Table.Get("PrintRangeLabel");
    public static string PrintScalingActual => Table.Get("PrintScalingActual");
    public static string PrintScalingFit => Table.Get("PrintScalingFit");
    public static string PrintCardConfirm => Table.Get("PrintCardConfirm");
    public static string PrintFailedPagesFormat => Table.Get("PrintFailedPagesFormat");
    public static string PrintFailedMoreFormat => Table.Get("PrintFailedMoreFormat");

    public static string CrashTitle => Table.Get("CrashTitle");

    /// <summary>"Save your work under a new name and restart {0}": the card of the crash guard, with the name of the app.</summary>
    public static string CrashMessage(string productName) => string.Format(Culture, Table.Get("CrashMessage"), productName);

    public static string CrashOpenFolder => Table.Get("CrashOpenFolder");

    /// <summary>Puts the values into the places {0} and {1} of a text of the table; numbers follow the UI language.</summary>
    public static string Fill(string template, object? first, object? second = null) =>
        template
            .Replace("{0}", Convert.ToString(first, Culture), StringComparison.Ordinal)
            .Replace("{1}", Convert.ToString(second, Culture), StringComparison.Ordinal);
}
