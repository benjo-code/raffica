using System.Globalization;
using System.Xml.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.VisualTree;
using Raffica.Core.Pdf;
using Raffica.Hosting.Printing;
using Raffica.Shell.Frame;
using Raffica.Write;
using Raffica.Write.Commands;
using Raffica.Write.Documents;
using Raffica.Write.Platform.MacOS;
using Raffica.Write.Printing;
using Raffica.WriteApp.Tests.Documents;
using Raffica.WriteApp.Tests.Platform;
using Xunit;

namespace Raffica.WriteApp.Tests.Printing;

/// <summary>Export as PDF (milestone 4.7, task 6): the snapshot written through <c>AtomicFile</c> on the pool, a job card with Cancel, done or failure told.</summary>
public sealed class PdfExportFlowTests
{
    private static readonly TimeSpan Gate = TimeSpan.FromSeconds(30);

    private static string Revisions => RepoPaths.Corpus("generated-revisions");

    private static CatalogCommand Catalog => WriteCommandCatalog.Commands.Single(c => c.Id == WriteCommandIds.ExportPdf);

    private static CommandDefinition Command(WriteWindow window, string id) =>
        window.Ribbon.Definition!.Tabs.SelectMany(t => t.Groups).SelectMany(g => g.Commands).Single(c => c.Id == id);

    private static RibbonButton ButtonOf(WriteWindow window, string id) =>
        window.GetVisualDescendants().OfType<RibbonButton>().First(b => b.Definition.Id == id);

    private static bool HasTemporary(string folder) => SaveHarness.Names(folder).Any(name => name.StartsWith(".pw-", StringComparison.Ordinal));

    private static async Task<(int Count, string Page3)> ReadPdfAsync(string path) =>
        await SaveHarness.AwaitAsync(Task.Run(async () =>
        {
            await using var document = await new PdfEngine().OpenAsync(path);
            return (document.PageCount, document.PageCount > 2 ? await document.GetTextAsync(2) : string.Empty);
        }));

    // Blocks the export of one tab on the pool right after its temporary file was made, until the test lets it go.
    private sealed class HoldAfterTemporary : IDisposable
    {
        private readonly ManualResetEventSlim _reached = new();
        private readonly ManualResetEventSlim _release = new();

        public HoldAfterTemporary(WriteTab tab) =>
            PdfExportFlow.AfterTemporaryCreated = (t, temporary) =>
            {
                if (ReferenceEquals(t, tab))
                {
                    Temporary = temporary;
                    _reached.Set();
                    _release.Wait(Gate);
                }
            };

        public string? Temporary { get; private set; }

        public bool Reached => _reached.IsSet;

        public void Release() => _release.Set();

        public void Dispose()
        {
            _release.Set();
            PdfExportFlow.AfterTemporaryCreated = null;
            _reached.Dispose();
            _release.Dispose();
        }
    }

    [AvaloniaFact]
    public async Task ExportWritesAPdfWithEveryPageAndText()
    {
        using var fixture = new WindowFixture();
        var window = fixture.Show();
        var path = fixture.Copy(WindowFixture.Thesis, "thesis.docx");
        var tab = Assert.IsType<Opened>(await window.Flow.OpenAsync(path)).Tab;

        // The thesis' own table of contents is stale: a refresh would edit the model and leave the view's layout unsettled.
        tab.RefreshesFields = false;
        WindowFixture.Pump();
        tab.Runner.Start();
        await WindowFixture.WaitAsync(() => tab.Runner.FullModelReady);
        await WindowFixture.WaitAsync(() => tab.Runner.PageLayout.IsSettled);
        var target = Path.Combine(fixture.Folder, "thesis.pdf");
        var picked = 0;
        window.ExportPicker = t =>
        {
            picked++;
            Assert.Same(tab, t);
            return Task.FromResult<string?>(target);
        };

        var outcome = await SaveHarness.AwaitAsync(window.ExportActiveAsync(), 120_000);

        Assert.Equal(1, picked);
        Assert.Equal(target, Assert.IsType<ExportDone>(outcome).Path);
        var (count, page3) = await ReadPdfAsync(target);
        Assert.Equal(tab.Runner.PageLayout.LaidOutPages, count);
        Assert.False(string.IsNullOrWhiteSpace(page3), "page 3 has real text");
        Assert.False(HasTemporary(fixture.Folder));
        Assert.Equal(WriteStrings.Fill(WriteStrings.ExportDoneNoteFormat, "thesis.pdf"), window.Status.Hint);
        Assert.IsNotType<PrintJobCard>(window.Frame.Notification);
        Assert.NotNull(window.ExportFlowIfCreated);
        Assert.False(window.ExportFlowIfCreated.IsRunning);
    }

    [AvaloniaFact]
    public async Task ACancelledPickerWritesNothing()
    {
        using var fixture = new WindowFixture();
        var window = fixture.Show();
        var (tab, _) = await SaveHarness.OpenCopyAsync(fixture, window);
        var taken = PrintSnapshot.Taken;
        window.ExportPicker = _ => Task.FromResult<string?>(null);

        var outcome = await SaveHarness.AwaitAsync(window.ExportActiveAsync());

        Assert.IsType<ExportCancelled>(outcome);
        Assert.Equal(taken, PrintSnapshot.Taken);
        Assert.DoesNotContain(SaveHarness.Names(fixture.Folder), name => name.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase));
    }

    [AvaloniaFact]
    public async Task ClosingTheTabDuringTheExportLeavesNoFile()
    {
        using var fixture = new WindowFixture();
        var window = fixture.Show();
        var (tab, _) = await SaveHarness.OpenCopyAsync(fixture, window);
        var target = Path.Combine(fixture.Folder, "doc.pdf");
        window.ExportPicker = _ => Task.FromResult<string?>(target);
        using var hold = new HoldAfterTemporary(tab);

        var export = window.ExportActiveAsync();
        await WindowFixture.WaitAsync(() => hold.Reached);

        // The job is shown with Cancel while it runs, and the temporary file stands next to the target.
        var card = Assert.IsType<PrintJobCard>(window.Frame.Notification);
        Assert.Equal(WriteStrings.Fill(WriteStrings.ExportJobTitleFormat, "doc.docx"), card.Title);
        Assert.True(File.Exists(hold.Temporary));

        await SaveHarness.AwaitAsync(window.CloseTabAsync(tab));
        Assert.True(tab.IsDisposed);
        hold.Release();
        var outcome = await SaveHarness.AwaitAsync(export);

        Assert.IsType<ExportCancelled>(outcome);
        Assert.False(File.Exists(target));
        Assert.False(File.Exists(hold.Temporary));
        Assert.False(HasTemporary(fixture.Folder));
        Assert.False(window.Host.IsOpen, "a cancelled export shows no card");
        Assert.IsNotType<PrintJobCard>(window.Frame.Notification);
    }

    [AvaloniaFact]
    public async Task CancelOnTheJobCardStopsTheExportAndLeavesNoFile()
    {
        using var fixture = new WindowFixture();
        var window = fixture.Show();
        var (tab, _) = await SaveHarness.OpenCopyAsync(fixture, window);
        var target = Path.Combine(fixture.Folder, "doc.pdf");
        window.ExportPicker = _ => Task.FromResult<string?>(target);
        using var hold = new HoldAfterTemporary(tab);

        var export = window.ExportActiveAsync();
        await WindowFixture.WaitAsync(() => hold.Reached);
        var card = Assert.IsType<PrintJobCard>(window.Frame.Notification);
        var cancel = card.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "PART_Cancel");
        cancel.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        hold.Release();
        var outcome = await SaveHarness.AwaitAsync(export);

        Assert.IsType<ExportCancelled>(outcome);
        Assert.False(File.Exists(target));
        Assert.False(HasTemporary(fixture.Folder));
        Assert.False(tab.IsDisposed);
    }

    [AvaloniaFact]
    public async Task AReadOnlyTargetShowsTheErrorCardAndKeepsTheOldFile()
    {
        using var fixture = new WindowFixture();
        var window = fixture.Show();
        var (tab, _) = await SaveHarness.OpenCopyAsync(fixture, window);
        var target = fixture.Write("old.pdf", [1, 2, 3, 4, 5]);
        File.SetAttributes(target, File.GetAttributes(target) | FileAttributes.ReadOnly);
        try
        {
            window.ExportPicker = _ => Task.FromResult<string?>(target);

            var outcome = await SaveHarness.AwaitAsync(window.ExportActiveAsync());

            Assert.Equal(ExportProblem.TargetNotWritable, Assert.IsType<ExportFailed>(outcome).Problem);
            await SaveHarness.WaitForCardAsync(window);
            var texts = WindowFixture.CardTexts(window);
            Assert.Contains(ExportErrorCard.Text(ExportProblem.TargetNotWritable), texts);
            Assert.Contains("old.pdf", texts);
            Assert.Equal([1, 2, 3, 4, 5], File.ReadAllBytes(target));
            Assert.False(HasTemporary(fixture.Folder));
            Assert.IsNotType<PrintJobCard>(window.Frame.Notification);
            SaveHarness.Click(window, "PART_Ok");
            Assert.False(window.Host.IsOpen);
        }
        finally
        {
            File.SetAttributes(target, File.GetAttributes(target) & ~FileAttributes.ReadOnly);
        }
    }

    [AvaloniaFact]
    public async Task ExportingOntoTheOpenDocumentIsRefusedAndItsBytesAreUnchanged()
    {
        using var fixture = new WindowFixture();
        var window = fixture.Show();
        var (tab, path) = await SaveHarness.OpenCopyAsync(fixture, window);
        var before = File.ReadAllBytes(path);
        var other = fixture.Copy(WindowFixture.Poi, "other.pdf");
        var otherTab = Assert.IsType<Opened>(await window.Flow.OpenAsync(other)).Tab;
        otherTab.Runner.Start();
        await WindowFixture.WaitAsync(() => otherTab.Runner.FullModelReady);
        var otherBefore = File.ReadAllBytes(other);
        window.ExportPicker = _ => Task.FromResult<string?>(other);

        // A document whose own name ends in .pdf, exported onto itself, then the same file from another tab: both refused before anything is written.
        foreach (var exporting in new[] { otherTab, tab })
        {
            window.Workspace.Select(exporting);
            WindowFixture.Pump();
            var refused = await SaveHarness.AwaitAsync(window.ExportActiveAsync());
            Assert.Equal(ExportProblem.TargetIsOpenDocument, Assert.IsType<ExportFailed>(refused).Problem);
            await SaveHarness.WaitForCardAsync(window);
            Assert.Contains(ExportErrorCard.Text(ExportProblem.TargetIsOpenDocument), WindowFixture.CardTexts(window));
            SaveHarness.Click(window, "PART_Ok");
            Assert.Equal(otherBefore, File.ReadAllBytes(other));
            Assert.False(otherTab.IsDisposed);
        }

        window.Workspace.Select(tab);
        WindowFixture.Pump();
        ExportOutcome outcome;

        // The tab's own document (here under a .docx name, which the name rule refuses first; a .pdf document of the tab is refused as an open document above).
        window.ExportPicker = _ => Task.FromResult<string?>(path);
        outcome = await SaveHarness.AwaitAsync(window.ExportActiveAsync());
        Assert.IsType<ExportFailed>(outcome);
        await SaveHarness.WaitForCardAsync(window);
        SaveHarness.Click(window, "PART_Ok");
        Assert.Equal(before, File.ReadAllBytes(path));
        Assert.False(HasTemporary(fixture.Folder));
    }

    [AvaloniaFact]
    public async Task ATargetThatIsNotAPdfIsRefused()
    {
        using var fixture = new WindowFixture();
        var window = fixture.Show();
        var (tab, path) = await SaveHarness.OpenCopyAsync(fixture, window);
        var before = File.ReadAllBytes(path);
        var stranger = fixture.Write("notes.docx", [7, 7, 7]);
        var taken = PrintSnapshot.Taken;

        foreach (var target in new[] { path, stranger, Path.Combine(fixture.Folder, "new.docx"), Path.Combine(fixture.Folder, "noextension") })
        {
            window.ExportPicker = _ => Task.FromResult<string?>(target);
            var outcome = await SaveHarness.AwaitAsync(window.ExportActiveAsync());
            Assert.Equal(ExportProblem.NotAPdf, Assert.IsType<ExportFailed>(outcome).Problem);
            await SaveHarness.WaitForCardAsync(window);
            Assert.Contains(ExportErrorCard.Text(ExportProblem.NotAPdf), WindowFixture.CardTexts(window));
            SaveHarness.Click(window, "PART_Ok");
        }

        Assert.Equal(before, File.ReadAllBytes(path));
        Assert.Equal([7, 7, 7], File.ReadAllBytes(stranger));
        Assert.False(File.Exists(Path.Combine(fixture.Folder, "new.docx")));
        Assert.False(File.Exists(Path.Combine(fixture.Folder, "noextension")));
        Assert.Equal(taken, PrintSnapshot.Taken);

        // Any case of the extension is a PDF name.
        Assert.True(PdfExportFlow.IsPdfName(Path.Combine(fixture.Folder, "Report.PDF")));
        Assert.False(PdfExportFlow.IsPdfName(Path.Combine(fixture.Folder, "Report.pdf.docx")));
    }

    [Fact]
    public void AnOpenDocumentIsFoundByItsSpellingThenByTheFileSystemAndCannotTellCountsAsTheSame()
    {
        var folder = Path.GetTempPath();
        var open = new[] { Path.Combine(folder, "a", "report.pdf") };
        Func<string, string, bool?> never = (_, _) => false;

        // The spelling (a relative segment resolves to the same full path) decides without the file system.
        Assert.True(PdfExportFlow.IsOpenDocument(Path.Combine(folder, "a", ".", "report.pdf"), open, (_, _) => throw new InvalidOperationException("not asked"), nullMeansSame: true));
        Assert.False(PdfExportFlow.IsOpenDocument(Path.Combine(folder, "b.pdf"), open, never, nullMeansSame: true));

        // Another name of the same file (a link, a hard link, a short name), and "cannot tell".
        Assert.True(PdfExportFlow.IsOpenDocument(Path.Combine(folder, "b.pdf"), open, (_, _) => true, nullMeansSame: true));
        Assert.True(PdfExportFlow.IsOpenDocument(Path.Combine(folder, "b.pdf"), open, (_, _) => null, nullMeansSame: true));
        Assert.False(PdfExportFlow.IsOpenDocument(Path.Combine(folder, "b.pdf"), open, (_, _) => null, nullMeansSame: false));
        Assert.False(PdfExportFlow.IsOpenDocument(Path.Combine(folder, "b.pdf"), [], (_, _) => null, nullMeansSame: true));
    }

    [AvaloniaFact]
    public async Task TheJobCardComesBeforeTheFieldsBarAndTheBarComesBackAfterTheJob()
    {
        using var fixture = new WindowFixture();
        var window = fixture.Show();
        var path = fixture.Write("fields.docx", Raffica.WriteApp.Tests.Editing.FieldTestDocument.Bytes());
        var tab = Assert.IsType<Opened>(await window.Flow.OpenAsync(path)).Tab;
        var clock = new Raffica.WriteApp.Tests.Editing.ManualFieldClock();
        tab.FieldClock = clock;
        WindowFixture.Pump();
        await WindowFixture.WaitAsync(() => window.ViewOf(tab) is not null);
        tab.Runner.Start();
        await WindowFixture.WaitAsync(() => tab.Fields is not null);
        clock.Fire();
        WindowFixture.Pump();
        Assert.NotNull(window.ShownFieldsBar);
        var fieldsBar = window.FieldsBarControl(tab);
        Assert.Same(fieldsBar, window.Frame.Notification);
        window.ExportPicker = _ => Task.FromResult<string?>(Path.Combine(fixture.Folder, "fields.pdf"));
        using var hold = new HoldAfterTemporary(tab);

        var export = window.ExportActiveAsync();
        await WindowFixture.WaitAsync(() => hold.Reached);

        // The job, its progress and its Cancel take the row while the job runs.
        Assert.IsType<PrintJobCard>(window.Frame.Notification);

        hold.Release();
        Assert.IsType<ExportDone>(await SaveHarness.AwaitAsync(export));
        WindowFixture.Pump();
        Assert.Same(fieldsBar, window.Frame.Notification);
        Assert.NotNull(window.ShownFieldsBar);
    }

    [Fact]
    public void FailuresAreToldApartWithoutTheirMessages()
    {
        Assert.Equal(ExportProblem.TargetNotWritable, PdfExportFlow.ProblemOf(new UnauthorizedAccessException("C:\\secret\\path")));
        Assert.Equal(ExportProblem.TargetNotWritable, PdfExportFlow.ProblemOf(new Raffica.Core.Saving.SaveFailureException(Raffica.Core.Saving.SaveFailureReason.NotWritable, "read-only")));
        Assert.Equal(ExportProblem.DiskFull, PdfExportFlow.ProblemOf(new IOException("full", OperatingSystem.IsWindows() ? unchecked((int)0x80070070) : 28)));
        Assert.Equal(ExportProblem.DiskFull, PdfExportFlow.ProblemOf(new Raffica.Core.Saving.SaveFailureException(Raffica.Core.Saving.SaveFailureReason.DiskFull, "full")));
        Assert.Equal(ExportProblem.Unknown, PdfExportFlow.ProblemOf(new IOException("other")));
        Assert.Equal(ExportProblem.Unknown, PdfExportFlow.ProblemOf(new InvalidOperationException("Skia")));

        // Every problem has its own words in both languages, and none of them is an exception message.
        foreach (var language in new[] { "en", "de" })
        {
            var culture = CultureInfo.GetCultureInfo(language);
            var texts = Enum.GetValues<ExportProblem>().Select(p => WriteStrings.GetIn(ExportErrorCard.KeyOf(p), culture)).ToList();
            Assert.All(texts, t => Assert.False(string.IsNullOrWhiteSpace(t)));
            Assert.Equal(texts.Count, texts.Distinct().Count());
        }
    }

    [Fact]
    public void ExportIsDisabledWithAReasonWhileASaveOrAnotherJobRuns()
    {
        var state = new ExportCommandState(HasDocument: true, Faulted: false, Saving: false, JobRunning: false);
        var rules = new WriteCommandRules(() => true, () => 1, exportState: () => state);
        Assert.True(rules.Allows(WriteCommandIds.ExportPdf));
        Assert.Null(rules.ReasonFor(WriteCommandIds.ExportPdf));

        state = state with { Saving = true };
        Assert.False(rules.Allows(WriteCommandIds.ExportPdf));
        Assert.Equal(WriteStrings.ReasonEditSaving, rules.ReasonFor(WriteCommandIds.ExportPdf));

        state = state with { Saving = false, JobRunning = true };
        Assert.False(rules.Allows(WriteCommandIds.ExportPdf));
        Assert.Equal(WriteStrings.ReasonPrintBusy, rules.ReasonFor(WriteCommandIds.ExportPdf));

        state = state with { JobRunning = false, Faulted = true };
        Assert.False(rules.Allows(WriteCommandIds.ExportPdf));
        Assert.Equal(WriteStrings.ReasonExportFaulted, rules.ReasonFor(WriteCommandIds.ExportPdf));

        // Without a document the start view shows no commands, so nothing is told.
        var none = new WriteCommandRules(() => false, () => 1, exportState: () => default);
        Assert.False(none.Allows(WriteCommandIds.ExportPdf));
        Assert.Null(none.ReasonFor(WriteCommandIds.ExportPdf));
    }

    [AvaloniaFact]
    public async Task TheWindowDisablesExportWhileAnExportRuns()
    {
        using var fixture = new WindowFixture();
        var window = fixture.Show();
        var (tab, _) = await SaveHarness.OpenCopyAsync(fixture, window);
        window.ExportPicker = _ => Task.FromResult<string?>(Path.Combine(fixture.Folder, "doc.pdf"));
        Assert.True(Command(window, WriteCommandIds.ExportPdf).IsEnabled);
        using var hold = new HoldAfterTemporary(tab);

        var export = window.ExportActiveAsync();
        await WindowFixture.WaitAsync(() => hold.Reached);

        Assert.False(Command(window, WriteCommandIds.ExportPdf).IsEnabled);
        Assert.Equal(WriteStrings.ReasonPrintBusy, Command(window, WriteCommandIds.ExportPdf).CurrentDisabledReason);
        Assert.False(ButtonOf(window, WriteCommandIds.ExportPdf).IsEnabled);
        Assert.False(window.RunCommand(WriteCommandIds.ExportPdf));
        Assert.IsType<ExportCancelled>(await window.ExportActiveAsync());

        hold.Release();
        Assert.IsType<ExportDone>(await SaveHarness.AwaitAsync(export));
        WindowFixture.Pump();
        Assert.True(ButtonOf(window, WriteCommandIds.ExportPdf).IsEnabled);
    }

    [AvaloniaFact]
    public async Task SaveIsEnabledAgainWhenThePrintScopeEndsWithoutOtherInput()
    {
        using var fixture = new WindowFixture();
        var window = fixture.Show();
        var (tab, _) = await SaveHarness.OpenCopyAsync(fixture, window, "revisions.docx", Revisions);
        tab.Runner.LeaseWaitTimeout = Gate;
        SaveHarness.Edit(tab);
        await WindowFixture.WaitAsync(() => ButtonOf(window, WriteCommandIds.Save).IsEnabled);
        using var reached = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        PrintSnapshot.AfterLeaseTaken = t =>
        {
            if (ReferenceEquals(t, tab))
            {
                reached.Set();
                release.Wait(Gate);
            }
        };
        try
        {
            // The view shows markup, so the snapshot opens a print scope and lays out on its own: Save says so while it runs.
            var snapshot = PrintSnapshot.TakeAsync(tab, CancellationToken.None);
            await WindowFixture.WaitAsync(() => reached.IsSet);
            WindowFixture.Pump();
            Assert.True(tab.Editor!.IsPrinting);
            Assert.False(ButtonOf(window, WriteCommandIds.Save).IsEnabled);

            release.Set();
            Assert.NotNull(await SaveHarness.AwaitAsync(snapshot));
            WindowFixture.Pump();

            Assert.False(tab.Editor.IsReadingModel);
            Assert.True(ButtonOf(window, WriteCommandIds.Save).IsEnabled, "the end of the print scope refreshes the commands");
        }
        finally
        {
            release.Set();
            PrintSnapshot.AfterLeaseTaken = null;
        }
    }

    [AvaloniaFact]
    public void TheCommandHasItsOwnIconBothLanguagesAndAMacMenuLine()
    {
        Assert.Equal("file.exportPdf", WriteCommandIds.ExportPdf);
        Assert.Equal("TabHome", Catalog.Tab.NameKey);
        Assert.Equal("GroupFile", Catalog.Group.LabelKey);
        Assert.Equal("18", Catalog.FieldCode);
        Assert.Equal("FileDown", Catalog.Icon);
        Assert.Null(Catalog.ShortcutFor(macOs: false));
        Assert.Null(Catalog.ShortcutFor(macOs: true));
        var file = Catalog.Group.Commands.Select(c => c.Id).ToList();
        Assert.Equal(file.IndexOf(WriteCommandIds.SaveAs) + 1, file.IndexOf(WriteCommandIds.ExportPdf));

        Assert.Single(WriteCommandCatalog.Commands, c => c.Icon == Catalog.Icon);
        var keys = XDocument.Load(RepoPaths.Combine("src", "Raffica.Shell", "Styles", "Icons.axaml")).Root!.Elements()
            .Select(e => (string?)e.Attribute(XName.Get("Key", "http://schemas.microsoft.com/winfx/2006/xaml"))).ToList();
        Assert.Single(keys, k => k == "Raffica.Icon." + Catalog.Icon);
        Assert.True(Application.Current!.TryGetResource("Raffica.Icon." + Catalog.Icon, Application.Current!.ActualThemeVariant, out var value));
        Assert.IsAssignableFrom<Geometry>(value);

        foreach (var language in new[] { "en", "de" })
        {
            var culture = CultureInfo.GetCultureInfo(language);
            foreach (var key in new[] { Catalog.NameKey, Catalog.DescriptionKey!, "ExportDialogTitle", "ExportFilterPdf", "ExportJobTitleFormat", "ExportDoneNoteFormat", "ExportErrorTitle", "ExportErrorKept", "ReasonPrintBusy", "ReasonExportFaulted" })
            {
                Assert.False(string.IsNullOrWhiteSpace(WriteStrings.GetIn(key, culture)), key);
            }
        }

        Assert.Equal("Export as PDF", WriteStrings.GetIn("CmdExportPdf", CultureInfo.GetCultureInfo("en")));
        Assert.Equal("Als PDF exportieren", WriteStrings.GetIn("CmdExportPdf", CultureInfo.GetCultureInfo("de")));
        Assert.Equal("A print or an export is running.", WriteStrings.GetIn("ReasonPrintBusy", CultureInfo.GetCultureInfo("en")));
        Assert.Equal("Ein Druck oder Export läuft.", WriteStrings.GetIn("ReasonPrintBusy", CultureInfo.GetCultureInfo("de")));

        var window = new WriteMacMenuTests.FakeWindow { HasTab = true };
        window.Allowed.Add(WriteCommandIds.ExportPdf);
        var menu = new WriteMacMenu(() => window, () => Task.CompletedTask, WriteMenuPart.Window);
        menu.Refresh();
        var fileMenu = menu.Menu.Items.OfType<NativeMenuItem>().Single(i => i.Header == WriteStrings.MenuFile).Menu!.Items.OfType<NativeMenuItem>().ToList();
        var item = Assert.Single(fileMenu, i => i.Header == Catalog.Name);
        Assert.Null(item.Gesture);
        item.Command!.Execute(null);
        Assert.Equal("run " + WriteCommandIds.ExportPdf, window.Calls[^1]);
    }
}
