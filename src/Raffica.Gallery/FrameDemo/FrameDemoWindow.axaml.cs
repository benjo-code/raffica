using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Chrome;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Raffica.Shell;
using Raffica.Shell.Controls;
using Raffica.Shell.Frame;
using Raffica.Shell.Localization;

namespace Raffica.Gallery.FrameDemo;

/// <summary>What the frame view starts from: the settings file and what it held.</summary>
internal sealed record FrameDemoStartup(SettingsStore? Store, ShellSettings Settings);

/// <summary>Where the frame view keeps its settings and how the stored values combine with the switches.</summary>
internal static class FrameDemoSettings
{
    /// <summary>
    /// The settings file: <c>--settings-file</c> if given, else the settings of the gallery app in the profile of the user, and none at
    /// all for a measurement run without <c>--settings-file</c> (a measurement never reads or writes the settings of the user).
    /// </summary>
    public static string? StorePath(GalleryOptions options) =>
        options.SettingsFile ?? (options.IsMeasuring ? null : SettingsStore.DefaultPath("gallery"));

    public static FrameDemoStartup Open(GalleryOptions options)
    {
        if (StorePath(options) is not { } path)
        {
            return new FrameDemoStartup(null, new ShellSettings());
        }

        var store = new SettingsStore(path);
        return new FrameDemoStartup(store, store.Load());
    }

    /// <summary>The language at start: <c>--lang</c>, then the stored setting, then the UI language of the operating system.</summary>
    public static string ResolveLanguage(GalleryOptions options, ShellSettings stored) =>
        options.LangGiven ? options.Lang : Languages.Resolve(stored.Language, CultureInfo.CurrentUICulture).TwoLetterISOLanguageName;

    /// <summary>The theme at start: <c>--theme</c> if given, else the stored one.</summary>
    public static ThemeMode ResolveTheme(GalleryOptions options, ShellSettings stored) =>
        options.ThemeGiven ? options.Theme : stored.Theme;
}

/// <summary>
/// The demo window of the app frame (<c>--view frame</c>): the shared frame with the drawn title bar (mark, three document tabs, search
/// over the ribbon), the sample Write ribbon, a side index at each window edge with two panes behind it (Outline and Pages at the left,
/// Comments and Changes at the right; the tab of the open pane is current and closes it, another tab swaps the pane), the document page, the
/// notification bar and a status bar of buttons. F6 (left index, left pane, document, right pane, right index, status bar), the Alt field codes
/// (Q for the search field, 6 and 7 for the side panes or their indexes) and Ctrl+K work. Without any document tab it shows the start view, which has
/// no index; the File tab shows it too. Start (Open, the Blank tile, the locations, the folders and the rows of the files with their pin and menu) only records its request in the notification bar, nothing is opened; a pin and a removal also change the list it shows.
/// </summary>
internal sealed partial class FrameDemoWindow : Window
{
    private readonly GalleryOptions _options;
    private readonly SettingsStore? _store;
    private readonly bool? _forceHighContrast;
    private readonly IDisposable _fieldCodes;
    private readonly RibbonTabDefinition _homeTab;
    private readonly StartView _start;
    private IReadOnlyList<RecentFile> _recent;
    private readonly DemoPaneSet _panes;
    private ShellSettings _settings;
    private bool _startShown;
    private int _untitled;

    public FrameDemoWindow(GalleryOptions options)
        : this(options, FrameDemoSettings.Open(options))
    {
    }

    public FrameDemoWindow(GalleryOptions options, FrameDemoStartup startup)
    {
        InitializeComponent();
        _options = options;
        _store = startup.Store;
        _forceHighContrast = options.HighContrast ? true : null;

        // What the dialog shows is what runs: the switches win over the stored values for this run.
        _settings = startup.Settings with
        {
            Theme = FrameDemoSettings.ResolveTheme(options, startup.Settings),
            CompactCommandBar = options.Compact || startup.Settings.CompactCommandBar,
        };
        Title = GalleryStrings.FrameWindowTitle;

        Frame = new AppFrame();
        _panes = new DemoPaneSet(name => Notify(GalleryStrings.RanCommand(name)), RefreshCommandStates);
        var definition = DemoRibbon.Create(name => Notify(GalleryStrings.RanCommand(name)), () => SetCompact(!Frame.IsCompact), OpenSettings, _panes.Commands);
        _homeTab = definition.Tabs.Single(t => t.Letter == "H");
        Ribbon = new RibbonView { Definition = definition, ActiveTab = _homeTab, FileTabName = ShellStrings.RibbonFile, IsTabsOnly = _settings.TabsOnly };
        Ribbon.FileRequested += () => ShowStart();
        Ribbon.TabsOnlyChanged += OnTabsOnlyChanged;

        var titleBar = new TitleBar();
        titleBar.Spine.Word = SuiteWord.Write;
        titleBar.Spine.AppName = GalleryStrings.SpineName;
        titleBar.Spine.Click += (_, _) => ShowStart();
        titleBar.QuickAccess.Commands = DemoRibbon.QuickAccess(definition);
        TitleSearch = titleBar.Search;
        TitleSearch.Source = definition;
        TitleSearch.CommandChosen += command => command.Run?.Invoke();
        Tabs = titleBar.Tabs;
        foreach (var title in new[] { GalleryStrings.DocTab1, GalleryStrings.DocTab2, GalleryStrings.DocTab3 })
        {
            Tabs.Items.Add(new DocumentTab(title));
        }

        Tabs.Selected = Tabs.Items[0];
        Tabs.CloseRequested += OnTabCloseRequested;
        Tabs.NewRequested += OnTabNewRequested;
        Tabs.PropertyChanged += (_, e) =>
        {
            if (e.Property == DocumentTabs.SelectedProperty && _startShown && Tabs.Selected is not null)
            {
                ShowDocument();
            }
        };
        Ribbon.PropertyChanged += (_, e) =>
        {
            // A command tab chosen while Start shows brings the document back.
            if (e.Property == RibbonView.ActiveTabProperty && _startShown && Tabs.Items.Count > 0)
            {
                ShowDocument();
            }
        };

        DocumentPane = new Pane { IsDocument = true, PaneName = ShellStrings.PaneDocument, Content = DemoDocument.Create(out var input) };
        InputTarget = input;

        Status = new DemoStatus(name => Notify(GalleryStrings.RanCommand(name)), _panes.Commands[(int)DemoPane.Outline]).Bar;

        _recent = DemoStart.Recent();
        _start = new StartView
        {
            Places = DemoStart.Places,
            OpenCommand = new CommandDefinition("demo.open", ShellStrings.StartOpen, "Raffica.Icon.FolderOpen", "O", () => Notify(GalleryStrings.RequestedBrowse), Shortcut: "Ctrl+O"),
            Tiles =
            [
                new StartTile(
                    ShellStrings.StartBlankDocument,
                    new CommandDefinition("demo.new", ShellStrings.StartBlankDocument, "Raffica.Icon.File", "N", () => Notify(GalleryStrings.RequestedNew("Write")), Shortcut: "Ctrl+N")),
            ],
            SettingsCommand = new CommandDefinition("demo.settings", ShellStrings.SettingsTitle, "Raffica.Icon.Settings", "S", OpenSettings),
            AboutCommand = new CommandDefinition("demo.about", GalleryStrings.StartAbout, "Raffica.Icon.Info", "A", () => Notify(GalleryStrings.RanCommand(GalleryStrings.StartAbout))),
            Recent = _recent,
        };
        _start.OpenRequested += file => Notify(GalleryStrings.RequestedOpen(file.Name));
        _start.OpenInRequested += folder => Notify(GalleryStrings.RequestedOpenIn(folder));
        _start.OpenFolderRequested += file => Notify(GalleryStrings.RequestedOpenFolder(file.Name));
        _start.PinRequested += (file, pin) =>
        {
            Notify(pin ? GalleryStrings.RequestedPin(file.Name) : GalleryStrings.RequestedUnpin(file.Name));
            Change(files => [.. files.Select(f => ReferenceEquals(f, file) || f.Path == file.Path ? f with { Pinned = pin } : f)]);
        };
        _start.RemoveRequested += file =>
        {
            Notify(GalleryStrings.RequestedRemove(file.Name));
            Change(files => [.. files.Where(f => f.Path != file.Path)]);
        };

        Frame.TitleBar = titleBar;
        Host = new DialogHost { Content = Frame };
        Content = Host;
        ShowDocument();
        SetCompact(_settings.CompactCommandBar);

        // Window-wide keys: Ctrl+K, F6 / Shift+F6 and the Alt field codes.
        FrameKeys.Attach(this, TitleSearch);
        _ = new PaneFocus(this, [LeftIndex, NavigationPane, DocumentPane, CommentsPane, RightIndex, Status], Status);
        FieldCodeTarget[] targets =
        [
            new("Q", TitleSearch.FocusAndSelect),
            PaneFocus.SideTarget("6", NavigationPane, LeftIndex),
            PaneFocus.SideTarget("7", CommentsPane, RightIndex),
        ];
        _fieldCodes = FieldCodeInput.Attach(this, new FieldCodeSession(definition), Ribbon, Status, targets);
        Closed += (_, _) => _fieldCodes.Dispose();
    }

    public AppFrame Frame { get; }

    public DialogHost Host { get; }

    public RibbonView Ribbon { get; }

    public DocumentTabs Tabs { get; }

    public SearchField TitleSearch { get; }

    public StatusBar Status { get; }

    /// <summary>The index at the left window edge: the tabs of the outline and the pages.</summary>
    public SideIndex LeftIndex => _panes.LeftIndex;

    /// <summary>The index at the right window edge: the tabs of the comments and the changes.</summary>
    public SideIndex RightIndex => _panes.RightIndex;

    /// <summary>The pane at the left: the outline or the pages, while one of them is open.</summary>
    public Pane NavigationPane => _panes.LeftPane;

    public Pane DocumentPane { get; }

    /// <summary>The pane at the right: the comments or the changes, while one of them is open.</summary>
    public Pane CommentsPane => _panes.RightPane;

    /// <summary>The text box on the page that the input measurement types into.</summary>
    public TextBox InputTarget { get; }

    // The demo does what the app would after a request: the list changes and Start shows the new one.
    private void Change(Func<IReadOnlyList<RecentFile>, IReadOnlyList<RecentFile>> change)
    {
        _recent = change(_recent);
        _start.Recent = _recent;
    }

    /// <summary>The one place that sets the compact command bar: the frame (band height) and the ribbon (its content) follow together.</summary>
    internal void SetCompact(bool compact)
    {
        Frame.IsCompact = compact;
        Ribbon.IsCompact = compact;
    }

    /// <summary>Shows the settings dialog (from the menu of the spine label).</summary>
    internal void OpenSettings()
    {
        if (!Host.IsOpen)
        {
            Host.Show(SettingsDialog.Create(_settings, OnSettingsOk, Host.Close));
        }
    }

    /// <summary>Shows a one-sentence notification under the ribbon.</summary>
    internal void Notify(string message) =>
        Frame.Notification = new NotificationBar { Message = message };

    /// <summary>Asks the ribbon and the status bar for the state of their commands again (the indexes and panes do it themselves).</summary>
    private void RefreshCommandStates()
    {
        Ribbon.RefreshCommandStates();
        Status.RefreshStates();
    }

    private void OnSettingsOk(ShellSettings settings)
    {
        Host.Close();
        _settings = settings;

        // Theme and compact bar apply now; the language is only stored and applies at the next start; autosave is only stored.
        ShellTheme.Apply(Application.Current!, settings.Theme, _options.Ink, _forceHighContrast);
        SetCompact(settings.CompactCommandBar);
        _store?.TrySave(settings);
    }

    private void OnTabCloseRequested(DocumentTab tab)
    {
        Tabs.Items.Remove(tab);
        if (Tabs.Items.Count == 0)
        {
            ShowStart();

            // The closed tab held the keyboard focus: hand it to the start view.
            _start.FocusFirst();
        }
    }

    private void OnTabNewRequested()
    {
        var tab = new DocumentTab(GalleryStrings.DocTabNew(++_untitled));
        Tabs.Items.Add(tab);
        Tabs.Selected = tab;
        ShowDocument();
    }

    /// <summary>The start view (File tab or spine label): no panes, no status bar, no tab row and band and no quick access; the chips stay.</summary>
    private void ShowStart()
    {
        _startShown = true;
        _panes.IsHidden = true;
        DocumentPane.IsOpen = false;
        TitleBarOf().ShowQuickAccess = false;
        Frame.LeftIndex = null;
        Frame.RightIndex = null;
        Frame.LeftPane = null;
        Frame.RightPane = null;
        Frame.StatusBar = null;
        Frame.Document = _start;
        Frame.TabRow = null;
        Frame.Band = null;
    }

    /// <summary>The document view with every frame part.</summary>
    private void ShowDocument()
    {
        _startShown = false;
        TitleBarOf().ShowQuickAccess = true;
        Frame.TabRow = Ribbon.TabRow;
        Frame.Band = Ribbon.Band;
        Frame.LeftIndex = LeftIndex;
        Frame.RightIndex = RightIndex;
        Frame.LeftPane = NavigationPane;
        Frame.RightPane = CommentsPane;
        Frame.Document = DocumentPane;
        Frame.StatusBar = Status;
        _panes.IsHidden = false;
        DocumentPane.IsOpen = true;
    }

    private TitleBar TitleBarOf() => (TitleBar)Frame.TitleBar!;

    // The chevron of the tab row: remember "tabs only" like the apps do (the stored settings only apply at the next start).
    private void OnTabsOnlyChanged(bool tabsOnly)
    {
        _settings = _settings with { TabsOnly = tabsOnly };
        _store?.TrySave(_settings);
    }
}
