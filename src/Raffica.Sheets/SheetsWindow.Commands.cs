using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Raffica.Hosting.Input;
using Raffica.Sheets.Bars;
using Raffica.Sheets.Commands;
using Raffica.Sheets.Editing;
using Raffica.Shell.Frame;

namespace Raffica.Sheets;

/// <summary>The commands: what they do, the ribbon made from the catalog, the keys and the Alt key tips. Every way to run a command ends in <see cref="RunCommand"/>.</summary>
internal sealed partial class SheetsWindow
{
    private const string SearchKeyTip = "Q";
    private const string LeftSideKeyTip = "6";

    /// <summary>How long a held ribbon band waits for the first picture of the document before it is shown anyway.</summary>
    private static readonly TimeSpan s_ribbonReleaseTimeout = TimeSpan.FromSeconds(1);

    private readonly Dictionary<string, CommandDefinition> _definitions = new(StringComparer.Ordinal);
    private readonly HashSet<Key> _keysDown = [];
    private IDisposable? _keyTips;
    private bool _ribbonTimerStarted;

    /// <summary>What each command does, by id; the argument is the value a list chose. A command without an entry is off.</summary>
    internal Dictionary<string, Action<object?>> Actions { get; } = new(StringComparer.Ordinal);

    /// <summary>Whether each switch is on, by id.</summary>
    internal Dictionary<string, Func<bool>> Switches { get; } = new(StringComparer.Ordinal);

    /// <summary>Which of the characters that are shortcuts a key press types, null when nobody knows (tests replace it: the answer depends on the keyboard of the system).</summary>
    internal Func<KeyEventArgs, string?> SymbolOfKey { get; set; } = static e => KeyboardLayout.SymbolOf(e, SheetsCommandCatalog.Symbols);

    /// <summary>Whether a workbook is open.</summary>
    internal Func<bool> HasWorkbook { get; set; } = static () => false;

    /// <summary>Whether the window offers the Alt key tips.</summary>
    internal bool HasKeyTips { get; }

    /// <summary>
    /// Runs a command; a command that is off does nothing. One that acts on the workbook leaves Start first, so what it changes is what shows.
    /// </summary>
    internal void RunCommand(string id, object? payload = null)
    {
        // First: the name that is being typed can be what there is to save.
        if (IsClosing || Workspace.Active?.View.SheetTabs is SheetTabStrip strip && !strip.TryEndRename())
        {
            return;
        }

        if (!DefinitionOf(id).IsEnabled)
        {
            if (Workspace.Active is not { } tab)
            {
                return;
            }

            if (SheetCommands.ChangesSheets(id))
            {
                // Shift+F11 works wherever the keyboard is, and a key has no tooltip.
                tab.Refuse(() => SheetCommands.ReasonOf(tab, id, tab.ActiveSheet));
            }
            else if ((EditCommands.ChangesCells(id) || id == SheetsCommandIds.CalculateNow) && EditCommands.ReasonOfSlowShift(tab) is { } reason)
            {
                // Off for a moment only, which a key or a list that was open already does not show.
                tab.Note(reason);
            }

            return;
        }

        LeaveStartFor(id);
        Actions[id](payload);
    }

    /// <summary>Called with what it cost, in milliseconds, to ask the commands again. For a measurement.</summary>
    internal Action<double>? CommandStatesMeasured { get; set; }

    /// <summary>Asks the state of every command again wherever one is shown.</summary>
    internal void RefreshCommandStates()
    {
        var from = Stopwatch.GetTimestamp();
        _shownOfCell = StateOfCell();
        Ribbon.RefreshCommandStates();
        Bar.RefreshCommandStates();
        LeftIndex.RefreshStates();
        NavigatorHost.RefreshStates();
        Status.RefreshStates();
        (Workspace.Active?.View.SheetTabs as SheetTabStrip)?.RefreshStates();
        Start.RefreshStates();
        _menuStatesChanged?.Invoke();
        CommandStatesMeasured?.Invoke(Stopwatch.GetElapsedTime(from).TotalMilliseconds);
    }

    private CommandDefinition DefinitionOf(string id) => _definitions[id];

    // "Close tab" keeps Start while a chip has the keyboard: it closes the document of that chip.
    private void LeaveStartFor(string id)
    {
        if (!SheetsCommandRules.ActsOnTheWindow(id) && !(id == SheetsCommandIds.CloseTab && FocusedElement() is DocumentTabItem))
        {
            HideStart();
        }
    }

    private RibbonView CreateRibbon(bool hold)
    {
        Actions[SheetsCommandIds.Open] = _ => _ = GuardAsync(() => OpenFromDialogAsync());
        Actions[SheetsCommandIds.CloseTab] = _ => CloseTab();
        Actions[SheetsCommandIds.New] = _ => _ = GuardAsync(NewWorkbookAsync);
        Actions[SheetsCommandIds.Save] = _ => Save(isSaveAs: false);
        Actions[SheetsCommandIds.SaveAs] = _ => Save(isSaveAs: true);
        Actions[SheetsCommandIds.Undo] = _ => StepBack(static entries => entries.Undo());
        Actions[SheetsCommandIds.Redo] = _ => StepBack(static entries => entries.Redo());
        Actions[SheetsCommandIds.EditCell] = _ => EditCell(static _ => null);
        Actions[SheetsCommandIds.Today] = _ => EditCell(static culture => EditCommands.TextOf(SheetsCommandIds.Today, culture));
        Actions[SheetsCommandIds.TimeNow] = _ => EditCell(static culture => EditCommands.TextOf(SheetsCommandIds.TimeNow, culture));
        Actions[SheetsCommandIds.Cut] = _ => TakeCells(isCut: true);
        Actions[SheetsCommandIds.Copy] = _ => TakeCells(isCut: false);
        Actions[SheetsCommandIds.Paste] = _ => PasteCells(PasteWhat.All);
        Actions[SheetsCommandIds.PasteSpecial] = value => PasteCells(EditCommands.WhatOf(value as string));
        foreach (var id in SheetsCommandCatalog.Commands.Select(c => c.Id).Where(id => EditCommands.ChangesCells(id) && !Actions.ContainsKey(id)))
        {
            Actions[id] = value => ChangeCells(id, value as string);
        }

        foreach (var id in SheetsCommandCatalog.Commands.Select(c => c.Id).Where(SheetCommands.ChangesSheets))
        {
            Actions[id] = _ => ChangeActiveSheet(id);
        }

        Actions[SheetsCommandIds.GoTo] = _ => FocusNameBox();
        Actions[SheetsCommandIds.PreviousSheet] = _ => StepSheet(-1);
        Actions[SheetsCommandIds.NextSheet] = _ => StepSheet(1);
        Actions[SheetsCommandIds.ZoomIn] = _ => ZoomByStep(isUp: true);
        Actions[SheetsCommandIds.ZoomOut] = _ => ZoomByStep(isUp: false);
        Actions[SheetsCommandIds.ZoomReset] = _ => ZoomTo(NormalZoom);
        Actions[SheetsCommandIds.SelectAll] = _ => SelectAllCells();
        Actions[SheetsCommandIds.OpenLink] = _ => OpenLinkOfCell();
        Actions[SheetsCommandIds.CsvSeparator] = value => ChooseForTextFile(SheetsCommandIds.CsvSeparator, value);
        Actions[SheetsCommandIds.CsvDecimalMark] = value => ChooseForTextFile(SheetsCommandIds.CsvDecimalMark, value);
        Actions[SheetsCommandIds.CsvColumnType] = value => ChooseForTextFile(SheetsCommandIds.CsvColumnType, value);
        Actions[SheetsCommandIds.CsvBar] = _ => ShowFixBar(isShown: !IsFixBarShown);
        Switches[SheetsCommandIds.CsvBar] = () => IsFixBarShown;
        Actions[SheetsCommandIds.CalculateNow] = _ => CalculateNow();
        Actions[SheetsCommandIds.CalculateManually] = _ => SwitchCalculation();
        Switches[SheetsCommandIds.CalculateManually] = () => Workspace.Active?.Calculation.IsManual == true;
        Actions[SheetsCommandIds.Navigator] = _ => ToggleNavigator();
        Switches[SheetsCommandIds.Navigator] = () => NavigatorHost.IsOpen;
        Actions[SheetsCommandIds.Settings] = _ => _settings.Open();
        Actions[SheetsCommandIds.About] = _ => _ = GuardAsync(ShowAboutAsync);

        var rules = new SheetsCommandRules(() => HasWorkbook(), Actions.ContainsKey, ReasonOfCells);
        var definition = SheetsRibbon.Create(id => RunCommand(id), rules, id => Switches.TryGetValue(id, out var isOn) && isOn(), PickerOf);
        foreach (var command in definition.Tabs.SelectMany(t => t.Groups).SelectMany(g => g.Commands))
        {
            _definitions.Add(command.Id, command);
        }

        var ribbon = new RibbonView { Definition = definition, ActiveTab = definition.Tabs[0] };
        if (hold)
        {
            ribbon.HoldBand();
        }

        Bar.Search.Source = definition;
        Bar.Search.CommandChosen += ChooseFromSearch;
        return ribbon;
    }

    // The keyboard goes from the search field to the cells, or to Start while it shows. A list has nothing to run, so the search opens it; with "tabs only" its tab lets the band peek first.
    internal void ChooseFromSearch(CommandDefinition command)
    {
        if (IsClosing || !command.IsEnabled)
        {
            return;
        }

        LeaveStartFor(command.Id);
        if (command.Picker is null)
        {
            // Before it runs: a card gives the keyboard back to whoever had it, and the name box and the navigator still take it for themselves. On Start it goes to Start, because the search field
            // would keep it when a file arrives.
            if (IsStartShown)
            {
                Start.FocusFirst();
            }
            else if (Workspace.Active is not null)
            {
                _paneFocus.Follow(DocumentPane);
                DocumentPane.FocusFirst(_paneFocus.LastInput);
            }

            RunCommand(command.Id);
            return;
        }

        if (Ribbon.IsTabsOnly)
        {
            Ribbon.ActiveTab = Ribbon.Definition!.Tabs.First(t => t.Groups.Any(g => g.Commands.Contains(command)));
            Ribbon.Peek();
        }

        Ribbon.OpenPicker(command);
    }

    // The first picture is on the screen in the second frame behind it; the band, which costs more than the picture, is made after that.
    private void ReleaseBandInTwoFrames()
    {
        if (Ribbon.IsBandHeld)
        {
            RequestAnimationFrame(_ => RequestAnimationFrame(_ => Dispatcher.Post(Ribbon.ReleaseBand, DispatcherPriority.Background)));
        }
    }

    // The band was held when the document slot came on screen: whatever happens to the first picture, the band is shown after the timeout.
    private void StartRibbonReleaseTimer()
    {
        if (Ribbon.IsBandHeld && !_ribbonTimerStarted)
        {
            _ribbonTimerStarted = true;
            RunLater(Ribbon.ReleaseBand, s_ribbonReleaseTimeout);
        }
    }

    // ---- keys ----

    private IInputElement? FocusedElement() => FocusManager?.GetFocusedElement();

    // The shortcuts of the catalog. A key held down repeats only where the shortcut says so. A card that is open makes the window modal.
    private void AttachKeys()
    {
        var command = Application.Current?.PlatformSettings?.HotkeyConfiguration.CommandModifiers
            ?? (OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control);
        Deactivated += (_, _) => _keysDown.Clear();
        AddHandler(KeyUpEvent, (_, e) => _keysDown.Remove(e.Key), RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(KeyDownEvent, (_, e) => OnKey(e, command, repeat: !_keysDown.Add(e.Key)), RoutingStrategies.Tunnel);
    }

    private void OnKey(KeyEventArgs e, KeyModifiers command, bool repeat)
    {
        if (Host.IsOpen)
        {
            return;
        }

        var focused = FocusedElement();
        if (e is { Key: Key.Escape, KeyModifiers: KeyModifiers.None })
        {
            // Esc on Start goes back to the document behind it; a text box (the command search) and the key tips keep their Esc.
            if (IsStartShown && Tabs.Items.Count > 0 && focused is not TextBox && !Ribbon.ShowFieldCodes)
            {
                e.Handled = true;
                HideStart();
            }

            return;
        }

        if (e.Key == Key.Tab && (e.KeyModifiers & ~KeyModifiers.Shift) == KeyModifiers.Control && Workspace.Active is not null)
        {
            e.Handled = true;
            Workspace.SelectNeighbor(previous: e.KeyModifiers.HasFlag(KeyModifiers.Shift));
            HideStart();
            return;
        }

        // Only with Ctrl or Cmd: every other key types its character itself.
        var symbol = (e.KeyModifiers & (KeyModifiers.Control | KeyModifiers.Meta)) != 0 && !e.KeyModifiers.HasFlag(KeyModifiers.Alt) ? SymbolOfKey(e) : null;
        if (SheetsCommandCatalog.Find(e.Key, e.KeyModifiers, command, symbol) is not { } found
            || (focused is TextBox && (IsOfText(found.Id) || EditCommands.ChangesCells(found.Id)))
            || (EditCommands.ChangesCells(found.Id) && found.Shortcut?.Base == ShortcutBase.None && Workspace.Active?.View.Cells.IsFocused != true)
            || (found.Id == SheetsCommandIds.CloseTab && focused is DocumentTabItem))
        {
            // Not a key of the window, or one the focused control has itself: a text box selects its own text and takes back what was typed, a chip closes its own document, and Delete and F2
            // are about the cells only where the keyboard is in them.
            return;
        }

        // A command that is off still takes its key.
        e.Handled = true;
        if (repeat && found.ShortcutFor(command == KeyModifiers.Meta)?.AllowsRepeat != true)
        {
            return;
        }

        if (found.Id == SheetsCommandIds.CloseTab && OperatingSystem.IsMacOS())
        {
            CloseTabOrWindow();
        }
        else
        {
            RunCommand(found.Id);
        }
    }

    /// <summary>Whether a text box that has the keyboard does this with its text.</summary>
    private static bool IsOfText(string id) => id is SheetsCommandIds.SelectAll or SheetsCommandIds.Undo or SheetsCommandIds.Redo
        or SheetsCommandIds.Cut or SheetsCommandIds.Copy or SheetsCommandIds.Paste;

    // A bare Alt shows the letters of the ribbon tabs, then the codes of the commands; S is File (Start), 1 to 3 are the buttons of quick access, Q the command search and 6 the left side.
    private void AttachKeyTips()
    {
        if (!HasKeyTips)
        {
            return;
        }

        FieldCodeBadge.SetCode(Ribbon.FileTab!, StartKeyTip);
        var buttons = Bar.QuickAccess.Children.OfType<Button>().ToList();
        for (var i = 0; i < buttons.Count; i++)
        {
            FieldCodeBadge.SetCode(buttons[i], QuickAccessKeyTip(i));
        }

        FieldCodeTarget[] targets =
        [
            new(SearchKeyTip, Bar.Search.FocusAndSelect),
            PaneFocus.SideTarget(LeftSideKeyTip, NavigatorHost, LeftIndex),
            new(StartKeyTip, ShowStart),
            .. buttons.Select((_, i) => new FieldCodeTarget(QuickAccessKeyTip(i), () => RunQuickAccess(i))),
        ];
        _keyTips = FieldCodeInput.Attach(this, new FieldCodeSession(Ribbon.Definition!), Ribbon, Status, targets);
    }
}
