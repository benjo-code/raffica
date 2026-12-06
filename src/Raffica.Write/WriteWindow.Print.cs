using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Raffica.Hosting.Printing;
using Raffica.Write.Commands;
using Raffica.Write.Documents;
using Raffica.Write.Editing;
using Raffica.Write.Printing;

namespace Raffica.Write;

/// <summary>The part of the window that exports a PDF (the command Export as PDF and its flow, made on first use) and follows the print scopes of the editing sessions.</summary>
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

    /// <summary>Whether a print or an export of this window runs: one job at a time (Task 9 adds the print flow).</summary>
    internal bool PrintJobRunning => _exports?.IsRunning == true;

    /// <summary>Exports the active tab as a PDF (the command Export as PDF); the outcome is for the tests, everything the user needs was shown.</summary>
    internal async Task<ExportOutcome> ExportActiveAsync()
    {
        if (Workspace.Active is not { } tab)
        {
            return ExportCancelled.Instance;
        }

        var outcome = await ExportFlow.RunAsync(tab);
        FocusActiveView();
        return outcome;
    }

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
