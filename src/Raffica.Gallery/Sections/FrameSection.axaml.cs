using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Raffica.Gallery.FrameDemo;
using Raffica.Shell.Frame;
using Raffica.Shell.Localization;

namespace Raffica.Gallery.Sections;

/// <summary>
/// Every part of the B1 frame in its states, built of the shell's own controls (the same the frame demo and the apps use) and shown on the desk or on a sheet as in the
/// window: the four spine words, quick access, document chips (rest, hover, current, unsaved, focused), the command tabs and File with the corner arrow of a group, the side
/// tabs of both sides with their panes (header with count and close button, rows, footer), the quiet button, the status bar items and the switch, the page field, the
/// search field with its keycap, and Start with its tile and file rows (rest, hover, keyboard focus, pinned). Hover, pressed and focus are forced with
/// <see cref="StateMatrix"/>, since no pointer or key is there; nothing in the section does anything.
/// </summary>
internal sealed partial class FrameSection : UserControl
{
    private const int StartTries = 100;

    private static readonly string[] s_stateNames = ["StateRest", "StateHover", "StateCurrent", "StateDisabled"];

    public FrameSection()
    {
        InitializeComponent();
        Title.Text = GalleryStrings.SectionFrame;

        AddRow(GalleryStrings.RowSpineWords, Desk(SpineWords()));
        AddRow(GalleryStrings.RowQuickAccess, Desk(QuickAccess()));
        AddRow(GalleryStrings.RowChips, Desk(Chips()));
        AddRow(GalleryStrings.RowCommandTabs, Ribbon());
        AddRow(GalleryStrings.RowSearchField, Desk(Search()));
        AddRow($"{GalleryStrings.RowSideTabsLeft} / {GalleryStrings.RowSideTabsRight}", PanesStrip());
        AddRow(GalleryStrings.RowQuietButton, Desk(Quiet()));
        AddRow(GalleryStrings.RowStatusItems, Status());
        AddRow(GalleryStrings.RowStartParts, StartParts());
    }

    private static string StateList(params string[] states) => string.Join(", ", states);

    // The parts stand on the desk of the window, as they do in the frame, with room for a focus ring.
    private static Border Desk(Control content, double padding = 8)
    {
        var desk = new Border { Child = content, HorizontalAlignment = HorizontalAlignment.Left, Padding = new Thickness(padding) };
        desk.Bind(Border.BackgroundProperty, desk.GetResourceObservable("Raffica.Brush.Surface.Desk"));
        return desk;
    }

    private static Border Sheet(Control content, double? width = null, double? height = null)
    {
        var sheet = new Border
        {
            Child = content,
            Width = width ?? double.NaN,
            Height = height ?? double.NaN,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(3),
            ClipToBounds = true,
            HorizontalAlignment = HorizontalAlignment.Left,
        };
        sheet.Bind(Border.BackgroundProperty, sheet.GetResourceObservable("Raffica.Brush.Surface.Band"));
        sheet.Bind(Border.BorderBrushProperty, sheet.GetResourceObservable("Raffica.Brush.Edge.Sheet"));
        return sheet;
    }

    private static TextBlock Caption(string text) =>
        new() { Text = text, Classes = { "label" }, TextWrapping = Avalonia.Media.TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) };

    private void AddRow(string label, Control content)
    {
        Rows.Children.Add(new TextBlock { Text = label, Classes = { "label" }, Margin = new Thickness(0, 12, 0, 0) });
        Rows.Children.Add(content);
    }

    // Runs the action when the control is loaded, or at once when it is.
    private static void WhenLoaded(Control control, Action action)
    {
        if (control.IsLoaded)
        {
            action();
            return;
        }

        control.Loaded += OnLoaded;

        void OnLoaded(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
        {
            control.Loaded -= OnLoaded;
            action();
        }
    }

    private static CommandDefinition Plain(string id, string name, string icon, bool enabled = true, Func<bool>? on = null) =>
        new(id, name, "Raffica.Icon." + icon, "0", () => { }, EnabledWhen: enabled ? null : () => false, DisabledReason: () => GalleryStrings.ReasonUnavailable, CheckedWhen: on);

    private static StackPanel SpineWords()
    {
        var words = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
        foreach (var (word, name) in new[]
        {
            (SuiteWord.Write, "Raffica Write"), (SuiteWord.Sheets, "Raffica Sheets"), (SuiteWord.Pdf, "Raffica PDF"), (SuiteWord.Slides, "Raffica Slides"),
        })
        {
            words.Children.Add(new SpineLabel { Word = word, AppName = name, Height = 36 });
        }

        return words;
    }

    // Save, Undo and Redo: the second one under the pointer, the third one off with its reason.
    private static StackPanel QuickAccess()
    {
        var bar = new QuickAccessBar
        {
            Commands =
            [
                Plain("save", GalleryStrings.CmdSave, "Save"),
                Plain("undo", GalleryStrings.CmdUndo, "Undo"),
                Plain("redo", GalleryStrings.CmdRedo, "Redo", enabled: false),
            ],
        };
        WhenLoaded(bar, () => StateMatrix.Force(bar.Children.OfType<Button>().ElementAt(1), ":pointerover"));
        return new StackPanel { Spacing = 2, Children = { bar, Caption(StateList(GalleryStrings.StateRest, GalleryStrings.StateHover, GalleryStrings.StateDisabled)) } };
    }

    // Five chips: rest, hover, current, unsaved and with the keyboard (a focus ring and the close button the focus shows).
    private static StackPanel Chips()
    {
        var tabs = new DocumentTabs { Width = 900 };
        var rest = new DocumentTab(GalleryStrings.DocTab1);
        var hover = new DocumentTab(GalleryStrings.DocTab2);
        var current = new DocumentTab(GalleryStrings.DocTab3);
        var unsaved = new DocumentTab(GalleryStrings.DocTabNew(1)) { IsDirty = true };
        var focused = new DocumentTab(GalleryStrings.DocTabNew(2));
        foreach (var tab in new[] { rest, hover, current, unsaved, focused })
        {
            tabs.Items.Add(tab);
        }

        tabs.Selected = current;
        WhenLoaded(tabs, () =>
        {
            var chips = tabs.GetVisualDescendants().OfType<DocumentTabItem>().ToList();
            StateMatrix.Force(chips.Single(c => ReferenceEquals(c.Model, hover)), ":pointerover");
            StateMatrix.Force(chips.Single(c => ReferenceEquals(c.Model, focused)), ":keyboard-focus", ":focus-visible");
        });
        var caption = StateList(GalleryStrings.StateRest, GalleryStrings.StateHover, GalleryStrings.StateCurrent, GalleryStrings.StateUnsaved, GalleryStrings.StateFocus);
        return new StackPanel { Spacing = 2, Children = { tabs, Caption(caption) } };
    }

    // The tab row (File and the command tabs: rest, hover, current) and the band of the current tab with the corner arrow of a group (under the pointer).
    private static StackPanel Ribbon()
    {
        var home = new RibbonTabDefinition(GalleryStrings.TabHome, "H",
        [
            new RibbonGroupDefinition(GalleryStrings.GroupHistory, "1",
            [
                Icon("save", GalleryStrings.CmdSave, "Save", "11"),
                Icon("undo", GalleryStrings.CmdUndo, "Undo", "12"),
                Icon("redo", GalleryStrings.CmdRedo, "Redo", "13"),
            ]),
            ParagraphGroup(),
            new RibbonGroupDefinition(GalleryStrings.GroupFind, "3",
            [
                new CommandDefinition("find", GalleryStrings.CmdFind, "Raffica.Icon.Search", "31", () => { }, CommandSize.Large, Shortcut: "Ctrl+F"),
            ]),
        ]);
        var insert = new RibbonTabDefinition(GalleryStrings.TabInsert, "N",
        [
            new RibbonGroupDefinition(GalleryStrings.GroupPages, "1",
            [
                new CommandDefinition("blank", GalleryStrings.CmdBlankPage, "Raffica.Icon.Plus", "11", () => { }, CommandSize.Large),
            ]),
        ]);
        var review = new RibbonTabDefinition(GalleryStrings.TabReview, "R",
        [
            new RibbonGroupDefinition(GalleryStrings.GroupProofing, "1",
            [
                new CommandDefinition("spelling", GalleryStrings.CmdSpelling, "Raffica.Icon.Check", "11", () => { }, CommandSize.Large),
            ]),
        ]);
        var definition = new RibbonDefinition([home, insert, review]);
        definition.Validate();
        var ribbon = new RibbonView { Definition = definition, ActiveTab = home, FileTabName = ShellStrings.RibbonFile };

        var tabRow = new Border { Child = ribbon.TabRow, Width = 760, Height = 32, HorizontalAlignment = HorizontalAlignment.Left };
        tabRow.Bind(Border.BackgroundProperty, tabRow.GetResourceObservable("Raffica.Brush.Surface.Desk"));
        var band = Sheet(ribbon.Band, 760, 92);
        var desk = new StackPanel { Children = { tabRow, new Border { Child = band, Padding = new Thickness(0, 0, 0, 6) } } };
        desk.Bind(StackPanel.BackgroundProperty, desk.GetResourceObservable("Raffica.Brush.Surface.Desk"));
        WhenLoaded(desk, () =>
        {
            var tabs = tabRow.GetVisualDescendants().OfType<Button>().Where(b => b.GetType().Name == "RibbonTabButton" && b.Classes.Contains("ribbon-tab")).ToList();
            if (tabs.Count > 1)
            {
                StateMatrix.Force(tabs[1], ":pointerover");
            }

            if (band.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => b.Classes.Contains("ribbon-launcher")) is { } launcher)
            {
                StateMatrix.Force(launcher, ":pointerover");
            }
        });
        var caption = $"{StateList(ShellStrings.RibbonFile, GalleryStrings.StateCurrent, GalleryStrings.StateHover, GalleryStrings.StateRest)}. {GalleryStrings.RowCornerArrow}: {GalleryStrings.StateHover}";
        return new StackPanel { Spacing = 2, Children = { desk, Caption(caption) } };
    }

    private static CommandDefinition Icon(string id, string name, string icon, string code) =>
        new(id, name, "Raffica.Icon." + icon, code, () => { }, IconOnly: true);

    private static RibbonGroupDefinition ParagraphGroup()
    {
        var spacing = new CommandDefinition("spacing", GalleryStrings.CmdSpacing, "Raffica.Icon.Info", "24", () => { });
        return new RibbonGroupDefinition(GalleryStrings.GroupParagraph, "2",
        [
            Icon("left", GalleryStrings.CmdAlignLeft, "AlignLeft", "21"),
            Icon("center", GalleryStrings.CmdAlignCenter, "AlignCenter", "22"),
            Icon("right", GalleryStrings.CmdAlignRight, "AlignRight", "23"),
            spacing,
        ], Launcher: spacing);
    }

    // The field of the title bar, empty and without the focus: it shows the keycap of its shortcut.
    private static StackPanel Search()
    {
        var definition = new RibbonDefinition([new RibbonTabDefinition(GalleryStrings.TabHome, "H", [new RibbonGroupDefinition(GalleryStrings.GroupHistory, "1", [Icon("save", GalleryStrings.CmdSave, "Save", "11")])])]);
        var field = new SearchField { Source = definition, Width = 280, Height = 28 };
        return new StackPanel { Spacing = 2, Height = 36, Children = { new Border { Height = 36, Child = field } } };
    }

    // Side indexes with a pane each: the four tabs of an index are rest, hover (forced), current and off; the panes have a header with the count and the close button, rows
    // (selected, hover (forced), rest) and a footer of quiet buttons.
    private static StackPanel PanesStrip()
    {
        var strip = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,Auto,48,Auto,Auto"),
            RowDefinitions = new RowDefinitions("Auto,Auto"),
            HorizontalAlignment = HorizontalAlignment.Left,
            Height = 400,
        };
        var left = BuildIndex(PaneSide.Left);
        var right = BuildIndex(PaneSide.Right);
        var leftPane = BuildPane(DemoPane.Outline, PaneMetrics.LeftWidth);
        var rightPane = BuildPane(DemoPane.Changes, PaneMetrics.RightWidth);
        Place(strip, left, 0, 1);
        Place(strip, leftPane, 1, 1);
        Place(strip, rightPane, 3, 1);
        Place(strip, right, 4, 1);
        var states = StateList(GalleryStrings.StateRest, GalleryStrings.StateHover, GalleryStrings.StateCurrent, GalleryStrings.StateDisabled);
        var leftNote = Caption($"{GalleryStrings.RowSideTabsLeft}: {states}");
        var rightNote = Caption($"{GalleryStrings.RowSideTabsRight}: {states}");
        Grid.SetColumnSpan(leftNote, 2);
        Grid.SetColumn(rightNote, 3);
        Grid.SetColumnSpan(rightNote, 2);
        strip.Children.Add(leftNote);
        strip.Children.Add(rightNote);
        var rowNote = Caption($"{GalleryStrings.RowPaneHeader}. {GalleryStrings.RowPaneRows}: {GalleryStrings.StateSelected}, {GalleryStrings.StateHover}, {GalleryStrings.StateRest}");
        return new StackPanel { Spacing = 4, Children = { Desk(strip, 0), rowNote } };
    }

    private static void Place(Grid grid, Control part, int column, int row)
    {
        Grid.SetColumn(part, column);
        Grid.SetRow(part, row);
        grid.Children.Add(part);
    }

    private static SideIndex BuildIndex(PaneSide side)
    {
        var tabs = new[]
        {
            (DemoPane.Outline, "ListTree", true, (Func<bool>?)null),
            (DemoPane.Pages, "LayoutGrid", true, null),
            (DemoPane.Comments, "MessageSquareText", true, () => true),
            (DemoPane.Changes, "FileDiff", false, null),
        };
        var definitions = tabs
            .Select(t => new SideTabDefinition(
                DemoRibbon.PaneTitle(t.Item1),
                "Raffica.Icon." + t.Item2,
                Plain("pane." + t.Item1.ToString().ToLowerInvariant(), DemoRibbon.PaneTitle(t.Item1), t.Item2, t.Item3, t.Item4)))
            .ToList();
        var index = new SideIndex { Side = side, Tabs = definitions, VerticalAlignment = VerticalAlignment.Top };
        WhenLoaded(index, () =>
        {
            var sideTabs = index.GetVisualDescendants().OfType<SideTab>().ToList();
            if (sideTabs.Count > 1)
            {
                StateMatrix.Force(sideTabs[1], ":pointerover");
            }
        });
        return index;
    }

    // A pane as the demo's: the sheet of the outline or of the changes, whose second row is under the pointer.
    private static Pane BuildPane(DemoPane kind, double width)
    {
        var sheet = DemoPanes.Create(kind, _ => { });
        if (sheet.Child is ListBox rows)
        {
            rows.ContainerPrepared += (_, e) =>
            {
                if (e.Index == 1)
                {
                    StateMatrix.Force(e.Container, ":pointerover");
                }
            };
        }

        var title = DemoRibbon.PaneTitle(kind);
        return new Pane { Width = width, Title = title, PaneName = title, CloseCommand = Plain("pane.close", title, "X"), Content = sheet, VerticalAlignment = VerticalAlignment.Top, MaxHeight = 520 };
    }

    // The quiet button of the panes and the rows: rest, hover, pressed, off.
    private static StackPanel Quiet()
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
        foreach (var state in new[] { ":rest", ":pointerover", ":pressed", ":disabled" })
        {
            var button = DemoIcon.Quiet("Reply", GalleryStrings.CommentReply, () => { });
            if (state == ":disabled")
            {
                button.IsEnabled = false;
            }
            else if (state != ":rest")
            {
                StateMatrix.Force(button, state);
            }

            row.Children.Add(button);
        }

        return new StackPanel { Spacing = 2, Children = { row, Caption(StateList(GalleryStrings.StateRest, GalleryStrings.StateHover, GalleryStrings.StatePressedOn, GalleryStrings.StateDisabled)) } };
    }

    // A status bar with items at rest, under the pointer and off, the page field, and the two buttons of a switch (one on).
    private static StackPanel Status()
    {
        var bar = new StatusBar { ZoomText = GalleryStrings.StatusZoom };
        var rest = new StatusItem { Text = GalleryStrings.StatusPosition, Command = Plain("status.page", GalleryStrings.StatusPosition, "File") };
        var hover = new StatusItem { Text = GalleryStrings.StatusCount, Command = Plain("status.words", GalleryStrings.CmdWordCount, "Info") };
        var disabled = new StatusItem { Text = GalleryStrings.StatusLanguage, Command = Plain("status.language", GalleryStrings.StatusLanguageName, "Languages", enabled: false) };
        var page = new StatusPageField
        {
            Page = 2,
            PageCount = 3,
            Previous = Plain("page.previous", GalleryStrings.StatusPrevious, "ChevronLeft"),
            Next = Plain("page.next", GalleryStrings.StatusNext, "ChevronRight"),
        };
        bar.Leading.Add(rest);
        bar.Leading.Add(hover);
        bar.Leading.Add(disabled);
        bar.Leading.Add(page);
        bar.Trailing.Add(StatusSwitch("view.page", GalleryStrings.StatusViewPage, "File", on: true));
        bar.Trailing.Add(StatusSwitch("view.writing", GalleryStrings.StatusViewWriting, "AlignLeft", on: false));
        WhenLoaded(bar, () => StateMatrix.Force(hover, ":pointerover"));

        var host = Sheet(bar, 1000, 26);
        host.CornerRadius = new CornerRadius(0);
        var states = StateList(GalleryStrings.StateRest, GalleryStrings.StateHover, GalleryStrings.StateDisabled, GalleryStrings.RowPageField, $"{GalleryStrings.StateOn} / {GalleryStrings.StateRest}");
        return new StackPanel { Spacing = 2, Children = { host, Caption(states) } };
    }

    private static StatusItem StatusSwitch(string id, string name, string icon, bool on)
    {
        var command = Plain(id, name, icon, on: () => on);
        var item = new StatusItem { IconKey = command.IconKey, Command = command };
        item.Classes.Add("switch");
        return item;
    }

    // Start as the apps show it, with the files of the states: pinned, rest, hover, with the keyboard.
    private static StackPanel StartParts()
    {
        var now = DateTimeOffset.Now;
        var midnight = new DateTimeOffset(now.Date, now.Offset);
        string[] names = [GalleryStrings.RecentName1, GalleryStrings.RecentName2, GalleryStrings.RecentName3, GalleryStrings.RecentName4];
        var folder = DemoStart.DocumentsFolder;
        IReadOnlyList<RecentFile> files =
        [
            new(names[0], folder, midnight + ((now - midnight) / 2), Pinned: true),
            new(names[1], folder, midnight + ((now - midnight) / 3)),
            new(names[2], folder, now.AddDays(-3)),
            new(names[3], folder, now.AddDays(-9)),
        ];
        var start = new StartView
        {
            Places = DemoStart.Places,
            OpenCommand = new CommandDefinition("demo.open", ShellStrings.StartOpen, "Raffica.Icon.FolderOpen", "O", () => { }, Shortcut: "Ctrl+O"),
            Tiles = [new StartTile(ShellStrings.StartBlankDocument, new CommandDefinition("demo.new", ShellStrings.StartBlankDocument, "Raffica.Icon.File", "N", () => { }, Shortcut: "Ctrl+N"))],
            SettingsCommand = new CommandDefinition("demo.settings", ShellStrings.SettingsTitle, "Raffica.Icon.Settings", "S", () => { }),
            AboutCommand = new CommandDefinition("demo.about", GalleryStrings.StartAbout, "Raffica.Icon.Info", "A", () => { }),
            Recent = files,
        };
        var frame = new Border { Child = start, Width = 1040, Height = 720, ClipToBounds = true, HorizontalAlignment = HorizontalAlignment.Left };
        start.AttachedToVisualTree += (_, _) => ForceRows(start, names);
        var caption = $"{GalleryStrings.StatePinned}, {GalleryStrings.StateRest}, {GalleryStrings.StateHover}, {GalleryStrings.StateFocus}";
        return new StackPanel { Spacing = 2, Children = { frame, Caption(caption) } };
    }

    // The rows of the Files part are made one dispatcher turn after Start is shown and laid out: look at once, after every layout pass and every 40 ms until they are there (or Start is gone).
    private static void ForceRows(Control start, string[] names)
    {
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(40) };
        var tries = 0;
        var done = false;

        void Try()
        {
            if (done)
            {
                return;
            }

            if (ForceStates(start, names) || ++tries > StartTries || !start.IsAttachedToVisualTree())
            {
                done = true;
                timer.Stop();
                start.LayoutUpdated -= OnLayout;
            }
        }

        void OnLayout(object? sender, EventArgs e) => Try();

        timer.Tick += (_, _) => Try();
        start.LayoutUpdated += OnLayout;
        timer.Start();
        Dispatcher.UIThread.Post(Try, DispatcherPriority.Background);
    }

    // Pinned is the file's own state; hover is the pointer over a row (its box shows Pin and More), with the keyboard a row has the ring and its box shows them too.
    private static bool ForceStates(Control start, string[] names)
    {
        var rows = start.GetVisualDescendants().OfType<Button>().Where(b => b.Classes.Contains("start-row")).ToList();
        if (rows.Count < names.Length)
        {
            return false;
        }

        Border? BoxOf(string name) => rows
            .First(r => AutomationProperties.GetName(r) == name)
            .GetVisualAncestors().OfType<Border>().FirstOrDefault(b => b.Classes.Contains("start-file"));

        if (BoxOf(names[2]) is { } hover)
        {
            StateMatrix.Force(hover, ":pointerover");
        }

        StateMatrix.Force(rows.First(r => AutomationProperties.GetName(r) == names[3]), ":focus-visible");
        if (BoxOf(names[3]) is { } focused)
        {
            StateMatrix.Force(focused, ":focus-within");
        }

        return true;
    }
}
