using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Raffica.Core.Hosting;
using Raffica.Hosting;
using Raffica.Hosting.Saving;
using Raffica.Sheets.Commands;
using Raffica.Sheets.Documents;
using Raffica.Sheets.Settings;
using Raffica.Shell.Controls;
using Raffica.Shell.Frame;
using Raffica.Shell.Localization;

namespace Raffica.Sheets;

/// <summary>
/// The window of the Sheets app on the shared frame: title bar, Start, ribbon, the side index and the navigator at the left, the document slot and the status bar. Files reach it from the picker, a drop, the
/// recent list, the command line and later launches, and all of them go through <see cref="OpenFilesAsync"/>.
/// </summary>
internal sealed partial class SheetsWindow : Window, IHostedWindow, IHandoverTarget, ISaveDesk
{
    /// <summary>The longest the window waits for the recent list to be written when it closes or the process exits.</summary>
    private static readonly TimeSpan FlushTimeout = TimeSpan.FromSeconds(1);

    private readonly SheetsOptions _options;
    private readonly RecentService _recent;
    private readonly HandoverQueue _handover;
    private readonly SheetsSettingsController _settings;
    private readonly PaneFocus _paneFocus;
    private readonly EventHandler _processExit;
    private SingleInstance? _instance;
    private bool _pickerShowing;

    /// <param name="options">The command line.</param>
    /// <param name="settings">The settings files, read by the caller.</param>
    /// <param name="recent">The recent files; the window loads them once it is on screen.</param>
    /// <param name="deferRibbon">True (the app): the content of the ribbon band waits, so it does not hold back the first picture of a workbook. The key tips, the command search and a list release it at once.</param>
    /// <param name="keyTips">Whether the Alt key tips exist (null: on every system except macOS, where Option types characters and the menu bar replaces them).</param>
    public SheetsWindow(SheetsOptions options, SheetsSettingsStore settings, RecentService recent, bool deferRibbon = false, bool? keyTips = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(recent);
        _options = options;
        _recent = recent;
        HasKeyTips = keyTips ?? !OperatingSystem.IsMacOS();
        InitializeComponent();
        Title = SheetsStrings.WindowTitle;

        Frame = new AppFrame();
        Bar = new TitleBar();
        Ribbon = CreateRibbon(deferRibbon);
        DocumentPane = new Pane { IsDocument = true, PaneName = ShellStrings.PaneDocument };
        (LeftIndex, NavigatorHost) = CreateLeftSide();
        Status = CreateStatusBar();
        _paneFocus = new PaneFocus(this, [LeftIndex, NavigatorHost, DocumentPane, Status], Status);
        Start = CreateStart();

        Frame.TitleBar = Bar;
        Host = new DialogHost { Content = Frame };
        Content = Host;
        Dialogs = new DialogQueue(Host);
        Flow = CreateFlow();
        Saves = new SheetsSaveFlow(this, Workspace);
        _closeGuard = new CloseGuard<SheetsTab>(AskCloseAsync, Saves.SaveAsync, static tab => tab.Saving, static tab => tab.IsClosed);
        _handover = new HandoverQueue(this, Host);
        _settings = new SheetsSettingsController(settings, Host, SetCompact, options.HighContrast);
        _isNavigatorWanted = _settings.ShowsNavigator && !options.IsMeasuring;
        AttachTitleBar(settings.Shell);
        AttachChips();
        AttachCardFocus();
        AttachRecovery();

        DragDrop.SetAllowDrop(this, true);
        AddHandler(DragDrop.DragOverEvent, OnDragOver);
        AddHandler(DragDrop.DropEvent, OnDrop);

        SetCompact(settings.Shell.CompactCommandBar);
        TitleBar.PrepareWindow(this);
        if (!options.IsMeasuring)
        {
            // What does not follow the window has nothing to store when it closes.
            Placement.Apply(this, settings.Shell.WindowPlacement);
            Placement.Attach(this);
        }

        ShowParts();

        FrameKeys.Attach(this, Bar.Search, SearchShortcut.AltQ);
        AttachKeys();
        AttachKeyTips();

        Opened += OnOpened;
        Closing += OnWindowClosing;
        Closed += OnWindowClosed;

        // A normal exit of the process also writes what is still queued (a close of the window already did).
        _processExit = (_, _) => _recent.Flush(FlushTimeout);
        AppDomain.CurrentDomain.ProcessExit += _processExit;
    }

    /// <summary>Raised when files reach the window, whatever way they came.</summary>
    internal event Action<IReadOnlyList<string>>? FilesArrived;

    /// <summary>Raised when the files of a later launch arrive, before anything is checked or opened: where the time of a second file begins (see <see cref="Measurement"/>).</summary>
    internal event Action? HandoverArrived;

    /// <summary>The title bar: the spine label, the chips and the command search.</summary>
    internal TitleBar Bar { get; }

    internal AppFrame Frame { get; }

    internal RibbonView Ribbon { get; }

    /// <summary>The document slot of the frame.</summary>
    internal Pane DocumentPane { get; }

    internal StatusBar Status { get; }

    internal StartView Start { get; }

    /// <summary>The host of the dialogs of the window.</summary>
    internal DialogHost Host { get; }

    /// <summary>Shows the cards of the window one at a time.</summary>
    internal DialogQueue Dialogs { get; }

    /// <summary>Where the window was, which is stored when it closes.</summary>
    internal WindowPlacementTracker Placement { get; } = new();

    /// <summary>Replaces the system file dialog (tests): gets the folder it starts in, or null, and returns the chosen paths, none when the user canceled.</summary>
    internal Func<string?, Task<IReadOnlyList<string>>>? FilePicker { get; set; }

    /// <summary>True while a close that came from a quit (the application or the system shuts down) is under way: the host ends the app once this window has closed.</summary>
    public bool QuitRequested { get; private set; }

    /// <summary>True once the window closes: nothing opens in it any more.</summary>
    public bool IsClosing { get; private set; }

    private DocumentTabs Tabs => Bar.Tabs;

    // The one place that sets the compact ribbon.
    private void SetCompact(bool compact)
    {
        Frame.IsCompact = compact;
        Ribbon.IsCompact = compact;
    }

    // ---- files ----

    /// <summary>Opens the files in order: the one way in for the picker, a drop, the recent list, the command line and later launches.</summary>
    internal Task OpenFilesAsync(IReadOnlyList<string> paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        if (paths.Count == 0 || IsClosing)
        {
            return Task.CompletedTask;
        }

        FilesArrived?.Invoke(paths);
        return Flow.OpenManyAsync(paths);
    }

    /// <summary>
    /// Asks for files with the system file dialog and opens them. <paramref name="startFolder"/> is the folder the dialog starts in; it filters nothing. While a dialog is showing, another call
    /// does nothing.
    /// </summary>
    internal async Task OpenFromDialogAsync(string? startFolder = null)
    {
        if (_pickerShowing || IsClosing)
        {
            return;
        }

        IReadOnlyList<string> paths;
        _pickerShowing = true;
        try
        {
            // Behind the dialog a refused entry could not be put right.
            if (Workspace.Active is { } tab && (!await EndEntriesAsync(tab) || IsClosing))
            {
                return;
            }

            // The picker may take the key up of the O of Ctrl+O: without this the O would stay "down" and the next Ctrl+O would count as a repeat.
            _keysDown.Clear();
            paths = await (FilePicker ?? PickWithSystemDialogAsync)(startFolder);
        }
        finally
        {
            _pickerShowing = false;
            _keysDown.Clear();
        }

        await OpenFilesAsync(paths);
    }

    private async Task<IReadOnlyList<string>> PickWithSystemDialogAsync(string? startFolder)
    {
        // Both spellings, because a Linux file dialog matches the case; the MIME types are for its portals, the last ones for macOS.
        string[] workbooks = ["*.xlsx", "*.xlsm", "*.XLSX", "*.XLSM"];
        string[] workbookMimes = ["application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "application/vnd.ms-excel.sheet.macroEnabled.12"];
        string[] workbookTypes = ["org.openxmlformats.spreadsheetml.sheet", "org.openxmlformats.spreadsheetml.sheet.macroenabled"];
        string[] texts = ["*.csv", "*.tsv", "*.txt", "*.CSV", "*.TSV", "*.TXT"];
        string[] textMimes = ["text/csv", "text/tab-separated-values", "text/plain"];
        string[] textTypes = ["public.comma-separated-values-text", "public.tab-separated-values-text", "public.plain-text"];

        // A folder that is gone (or on an offline share) gives no start location; the check runs off the UI thread.
        using var start = await PickerStart.ResolveAsync(StorageProvider, startFolder);
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = SheetsStrings.OpenDialogTitle,
            AllowMultiple = true,
            SuggestedStartLocation = start,
            FileTypeFilter =
            [
                Type(SheetsStrings.OpenFilterAll, [.. workbooks, .. texts], [.. workbookMimes, .. textMimes], [.. workbookTypes, .. textTypes]),
                Type(SheetsStrings.OpenFilterWorkbooks, workbooks, workbookMimes, workbookTypes),
                Type(SheetsStrings.OpenFilterText, texts, textMimes, textTypes),
            ],
        });
        return [.. files.Select(f => f.TryGetLocalPath()).OfType<string>()];

        static FilePickerFileType Type(string name, string[] patterns, string[] mimes, string[] types) =>
            new(name) { Patterns = patterns, MimeTypes = mimes, AppleUniformTypeIdentifiers = types };
    }

    /// <summary>Opens every file of a drop, whatever its extension: the open says when a file is no workbook.</summary>
    internal Task OpenDroppedAsync(IDataTransfer data)
    {
        ArgumentNullException.ThrowIfNull(data);
        return OpenFilesAsync([.. data.TryGetFiles()?.Select(f => f.TryGetLocalPath()).OfType<string>() ?? []]);
    }

    private static void OnDragOver(object? sender, DragEventArgs e)
    {
        e.DragEffects = e.DataTransfer.Contains(DataFormat.File) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void OnDrop(object? sender, DragEventArgs e)
    {
        e.Handled = true;
        var data = e.DataTransfer;
        _ = GuardAsync(() => OpenDroppedAsync(data));
    }

    /// <summary>Runs work that nobody awaits (an open, a card): whatever goes wrong must not take the app down.</summary>
    internal static async Task GuardAsync(Func<Task> work)
    {
        try
        {
            await work();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // A file that cannot be opened is reported where it is opened; this is the last net for anything else.
        }
    }

    // ---- start and later launches ----

    /// <summary>The window takes the files of later launches on this instance, once it is open.</summary>
    internal void Listen(SingleInstance instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        _instance = instance;
    }

    // The pipe for later launches starts at once (a socket only), the files of the command line open without holding back the first frame, and the recent list loads behind it.
    private async void OnOpened(object? sender, EventArgs e)
    {
        Opened -= OnOpened;
        try
        {
            _instance?.StartListening(OnHandover);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Without the listener a later launch opens a window of its own.
        }

        await GuardAsync(() => OpenFilesAsync(_options.Files));
        if (_options.IsMeasuring)
        {
            // Without the load nothing of the list is written either.
            return;
        }

        await Dispatcher.InvokeAsync(static () => { }, DispatcherPriority.Background);
        await GuardAsync(_recent.LoadAsync);

        // With a workbook to show the offer waits for its first picture.
        if (Workspace.Active?.View.Cells.Scene is null)
        {
            RequestRecoveryOffer();
        }
    }

    // The files of a later launch, on the thread of the pipe.
    internal void OnHandover(IReadOnlyList<string> paths)
    {
        Dispatcher.Post(() => HandoverArrived?.Invoke());
        _handover.Receive(paths);
    }

    /// <summary>The files of the host (macOS) are checked off the UI thread, like the files of the pipe.</summary>
    public void Handover(IReadOnlyList<string> paths) => _ = Task.Run(() => OnHandover(paths));

    public IReadOnlyList<string> TakeUndelivered() => _handover.TakeUndelivered();

    bool IHandoverTarget.IsBusy => Host.IsOpen || _isAskingToClose;

    Task IHandoverTarget.OpenAsync(IReadOnlyList<string> paths) => GuardAsync(() => OpenFilesAsync(paths));

    /// <summary>Restores a minimized window and brings it to the front.</summary>
    public void BringToFront()
    {
        if (WindowState == WindowState.Minimized)
        {
            WindowState = WindowState.Normal;
        }

        Activate();
    }

    private void OnWindowClosed(object? sender, EventArgs e)
    {
        AppDomain.CurrentDomain.ProcessExit -= _processExit;
        Workspace.Dispose();

        // A window that is ended without its questions leaves the copies.
        if (IsClosing)
        {
            ReleaseRecovery([.. Workspace.Tabs]);
        }

        StopRecovery();
        _keyTips?.Dispose();
        if (Placement.ToStore() is { } placement)
        {
            _settings.RememberWindow(placement);
        }

        _recent.Flush(FlushTimeout);
    }
}
