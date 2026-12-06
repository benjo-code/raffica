using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Raffica.Core.Printing;
using Raffica.Hosting.Printing;
using Raffica.Write.Commands;
using Raffica.Write.Documents;
using Raffica.Write.Editing;
using Raffica.Write.Printing;

namespace Raffica.Write;

/// <summary>The part of the window that prints and exports a PDF (the commands Print and Export as PDF and their flows, made on first use) and follows the print scopes of the editing sessions.</summary>
internal sealed partial class WriteWindow : IExportInteraction
{
    private PdfExportFlow? _exports;
    private Func<WriteTab, Task<string?>>? _exportPicker;

    /// <summary>The export flow when it was made (tests and the startup guard: nothing of it exists before the first export).</summary>
    internal PdfExportFlow? ExportFlowIfCreated => _exports;

    /// <summary>The export flow of the window, made on first use.</summary>
    internal PdfExportFlow ExportFlow => _exports ??= new PdfExportFlow(this, Dispatcher);

    /// <summary>Where the PDF goes: by default the system save picker (<c>.pdf</c>, the file name next to the file, the title for an untitled tab); tests give their own. Null from the picker: cancelled.</summary>
    internal Func<WriteTab, Task<string?>> ExportPicker
    {
        get => _exportPicker ?? PickExportWithSystemDialogAsync;
        set => _exportPicker = value;
    }

    /// <summary>Whether a print or an export of this window runs: one job at a time, and while either runs both commands say so.</summary>
    internal bool PrintJobRunning => _exports?.IsRunning == true || _prints?.IsRunning == true;

    private WritePrintFlow? _prints;
    private IPrintDestinations? _printService;
    private Func<IPrintDestinations>? _printServiceFactory;
    private WriteTab? _printTab;

    /// <summary>The print flow when it was made (tests and the startup guard: nothing of it exists before the first print).</summary>
    internal WritePrintFlow? PrintFlowIfCreated => _prints;

    /// <summary>The print flow of the window, made on first use.</summary>
    internal WritePrintFlow PrintFlow => _prints ??= CreatePrintFlow();

    /// <summary>Whether the print service of the system was made (the startup guard: never before the first print).</summary>
    internal bool PrintServiceCreated => _printService is not null;

    /// <summary>Makes the print service of the system (asked on the first print); tests give their own (setting it forgets a service made before).</summary>
    internal Func<IPrintDestinations> PrintServiceFactory
    {
        get => _printServiceFactory ?? PlatformPrintServices.Create;
        set
        {
            _printServiceFactory = value;
            _printService = null;
        }
    }

    /// <summary>Prints the active tab (the command Print); returns when the job has ended or nothing was printed.</summary>
    internal async Task PrintActiveAsync()
    {
        if (Workspace.Active is not { } tab || PrintJobRunning)
        {
            return;
        }

        EndComposition(tab);
        _printTab = tab;
        try
        {
            await PrintFlow.RunAsync(tab);
        }
        finally
        {
            _printTab = null;
        }

        FocusActiveView();
    }

    // Until the first print nothing is asked of the system (on Linux that loads libcups): Print counts as available, then the service made for it answers.
    private bool PrintAvailable()
    {
        if (_printService is not { } service)
        {
            return true;
        }

        try
        {
            return service.IsAvailable;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return false;
        }
    }

    private WritePrintFlow CreatePrintFlow()
    {
        var flow = new WritePrintFlow(
            () => _printService ??= PrintServiceFactory(),
            new PrintPresenter(Dialogs, ShowPrintJob),
            () => Settings.App,
            Settings.SetLastPrinter,
            () => TryGetPlatformHandle()?.Handle ?? 0);
        flow.RunningChanged += RefreshCommandStates;
        return flow;
    }

    // The job card of the print goes into the notification row of the printed tab, as the export's does.
    private void ShowPrintJob(Avalonia.Controls.Control? card)
    {
        if (_printTab is not { } tab)
        {
            return;
        }

        if (card is not null)
        {
            if (Workspace.Tabs.Contains(tab))
            {
                Notices.Offer(tab, NoticeKind.Job, card);
            }
        }
        else if (_notices?.Offered(tab, NoticeKind.Job) is PrintJobCard)
        {
            _notices.Clear(tab, NoticeKind.Job);
        }

        SyncNotices();
    }

    /// <summary>Exports the active tab as a PDF (the command Export as PDF); the outcome is for the tests, everything the user needs was shown.</summary>
    internal async Task<ExportOutcome> ExportActiveAsync()
    {
        if (Workspace.Active is not { } tab || PrintJobRunning)
        {
            return ExportCancelled.Instance;
        }

        EndComposition(tab);
        var outcome = await ExportFlow.RunAsync(tab);
        FocusActiveView();
        return outcome;
    }

    // Print and Export start by ending an input method composition of the tab's view without writing (as a lost focus does): the preedit lives in the view's pages layout and in
    // no model, so it must not reach paper or the PDF, and the field results are settled only when no composition runs. The platform is asked to end its own as well.
    private void EndComposition(WriteTab tab) => ViewOf(tab)?.CancelComposition(requestReset: true);

    private ExportCommandState ReadExportState() =>
        ExportCommandState.Of(Workspace.Active, Workspace.Active is { } active && _saves.IsRunning(active), PrintJobRunning);

    private async Task<string?> PickExportWithSystemDialogAsync(WriteTab tab)
    {
        IStorageFolder? start = null;
        var basis = tab.Path ?? tab.SuggestedSavePath;
        if (basis is not null && Path.GetDirectoryName(basis) is { Length: > 0 } folder)
        {
            start = await StorageProvider.TryGetFolderFromPathAsync(folder);
        }

        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = WriteStrings.ExportDialogTitle,
            SuggestedFileName = (tab.Path is { } path ? Path.GetFileNameWithoutExtension(path) : tab.Title) + ".pdf",
            DefaultExtension = "pdf",
            ShowOverwritePrompt = true,
            SuggestedStartLocation = start,
            FileTypeChoices =
            [
                new FilePickerFileType(WriteStrings.ExportFilterPdf)
                {
                    Patterns = ["*.pdf", "*.PDF"],
                    MimeTypes = ["application/pdf"],
                    AppleUniformTypeIdentifiers = ["com.adobe.pdf"],
                },
            ],
        });

        return file?.TryGetLocalPath();
    }

    // IExportInteraction.

    Task<string?> IExportInteraction.PickTargetAsync(WriteTab tab)
    {
        ShowTab(tab);
        return ExportPicker(tab);
    }

    PrintJobCard IExportInteraction.ShowJob(WriteTab tab, string title, Action cancel)
    {
        var card = new PrintJobCard(title, cancel);
        Notices.Offer(tab, NoticeKind.Job, card);
        SyncNotices();
        return card;
    }

    void IExportInteraction.HideJob(WriteTab tab, PrintJobCard card)
    {
        if (_notices is not null && ReferenceEquals(_notices.Offered(tab, NoticeKind.Job), card))
        {
            _notices.Clear(tab, NoticeKind.Job);
        }

        SyncNotices();
    }

    void IExportInteraction.ShowError(WriteTab tab, string fileName, ExportProblem problem)
    {
        if (!Workspace.Tabs.Contains(tab))
        {
            return;
        }

        ShowTab(tab);
        _ = Dialogs.ShowAsync<bool>(done => ExportErrorCard.Create(fileName, problem, () => done(true)));
    }

    void IExportInteraction.Note(string text) => ((ISaveInteraction)this).Note(text);

    void IExportInteraction.CommandsChanged() => RefreshCommandStates();

    string IExportInteraction.Author => Settings.App.AuthorName;

    IReadOnlyList<string> IExportInteraction.OpenDocumentPaths() => [.. Workspace.Tabs.Select(t => t.Path).OfType<string>()];

    // ---- the print scopes of the sessions: a save or a print disables commands while it reads the model, and its end enables them again with no other input ----

    private void WatchReading(WriteTab tab)
    {
        tab.EditorCreated += OnEditorCreatedForReading;
        if (tab.Editor is { } session)
        {
            OnEditorCreatedForReading(session);
        }
    }

    private void ForgetReading(WriteTab tab)
    {
        tab.EditorCreated -= OnEditorCreatedForReading;
        if (tab.Editor is { } session)
        {
            session.SaveStarted -= OnReadingStarted;
            session.ReadingEnded -= RefreshCommandStates;
        }
    }

    private void OnEditorCreatedForReading(EditSession session)
    {
        session.SaveStarted += OnReadingStarted;
        session.ReadingEnded += RefreshCommandStates;
    }

    // Raised inside BeginSave and BeginPrint: the commands are asked once that call has returned, never in its middle.
    private void OnReadingStarted() => Dispatcher.Post(RefreshCommandStates, DispatcherPriority.Background);
}
