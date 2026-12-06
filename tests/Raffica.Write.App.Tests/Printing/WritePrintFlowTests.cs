using System.Globalization;
using System.Xml.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.VisualTree;
using Raffica.Core.Printing;
using Raffica.Hosting.Printing;
using Raffica.Shell.Controls;
using Raffica.Shell.Frame;
using Raffica.Shell.Localization;
using Raffica.Write;
using Raffica.Write.Commands;
using Raffica.Write.Documents;
using Raffica.Write.Platform.MacOS;
using Raffica.Write.Printing;
using Raffica.WriteApp.Tests.Documents;
using Raffica.WriteApp.Tests.Platform;
using Xunit;

namespace Raffica.WriteApp.Tests.Printing;

/// <summary>The Print command (milestone 4.7, task 9): the snapshot, then the system dialog or the print card, then the job with its card, worded errors and Cancel.</summary>
public sealed class WritePrintFlowTests
{
    private static readonly TimeSpan Gate = TimeSpan.FromSeconds(30);

    private static CatalogCommand Catalog => WriteCommandCatalog.Commands.Single(c => c.Id == WriteCommandIds.Print);

    private static CommandDefinition Command(WriteWindow window, string id) =>
        window.Ribbon.Definition!.Tabs.SelectMany(t => t.Groups).SelectMany(g => g.Commands).Single(c => c.Id == id);

    private static T Find<T>(Control root, string name)
        where T : Control =>
        root.GetVisualDescendants().OfType<T>().First(c => c.Name == name);

    private static async Task<Dialog> CardWithAsync(WriteWindow window, string part)
    {
        await WindowFixture.WaitAsync(() => window.Host.ActiveDialog is { } d && d.GetVisualDescendants().OfType<Control>().Any(c => c.Name == part));
        return window.Host.ActiveDialog!;
    }

    private static void Click(Control root, string name)
    {
        Find<Button>(root, name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        WindowFixture.Pump();
    }

    // A printing system: a system dialog that answers with a given ticket, or a printer list for the card.
    private sealed class FakeDestinations : IPrintDestinations
    {
        public bool IsAvailable { get; init; } = true;

        public bool HasSystemDialog { get; init; }

        public IReadOnlyList<PrinterInfo> Printers { get; init; } = [new PrinterInfo("Office", null, true)];

        public Func<PrintRequest, PrintTicket?> Dialog { get; init; } = _ => null;

        public List<PrintRequest> Requests { get; } = [];

        public Task<PrintTicket?> ShowDialogAsync(PrintRequest request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            return Task.FromResult(Dialog(request));
        }

        public Task<IReadOnlyList<PrinterInfo>> GetPrintersAsync(CancellationToken cancellationToken) => Task.FromResult(Printers);

        public Task<bool> SupportsDuplexAsync(string printerName, CancellationToken cancellationToken) => Task.FromResult(false);
    }

    private sealed class TrackingTicket(PrintSettings settings) : PrintTicket(settings)
    {
        public int Disposed { get; private set; }

        protected override void Dispose(bool disposing)
        {
            Disposed++;
            base.Dispose(disposing);
        }
    }

    private sealed record JobCall(PrintTicket Ticket, PrintPages Pages);

    private static async Task<WriteTab> OpenThesisAsync(WindowFixture fixture, WriteWindow window)
    {
        var path = fixture.Copy(WindowFixture.Thesis, "thesis.docx");
        var tab = Assert.IsType<Opened>(await window.Flow.OpenAsync(path)).Tab;

        // The thesis' own table of contents is stale: a refresh would edit the model.
        tab.RefreshesFields = false;
        WindowFixture.Pump();
        tab.Runner.Start();
        await WindowFixture.WaitAsync(() => tab.Runner.FullModelReady);
        return tab;
    }

    [AvaloniaFact]
    public async Task PrintRunsTheJobWithTheChosenSettings()
    {
        using var fixture = new WindowFixture();
        var window = fixture.Show();
        var tab = await OpenThesisAsync(fixture, window);
        var destinations = new FakeDestinations { Printers = [new PrinterInfo("Hall", null, false), new PrinterInfo("Office", "Room 2", true)] };
        window.PrintServiceFactory = () => destinations;
        var calls = new List<JobCall>();
        window.PrintFlow.Job = (ticket, pages, progress, token) =>
        {
            calls.Add(new JobCall(ticket, pages));
            progress.Report(new PrintProgress(2, 2, []));
            return Task.CompletedTask;
        };

        var run = window.PrintActiveAsync();
        var card = await CardWithAsync(window, "PART_Range");
        Assert.Equal(ShellStrings.PrintCardTitle, card.Title);

        // Write's own default: actual size.
        Assert.Equal(1, Find<SegmentedControl>(card, "PART_Scaling").SelectedIndex);
        Find<SegmentedControl>(card, "PART_Pages").SelectedIndex = 2;
        Find<TextBox>(card, "PART_Range").Text = "2-3";
        Find<SelectBox>(card, "PART_Printer").SelectedIndex = 1;
        Click(card, "PART_Print");
        await SaveHarness.AwaitAsync(run, 120_000);

        var call = Assert.Single(calls);
        Assert.Equal(PrintPageChoice.Range, call.Ticket.Settings.Pages);
        Assert.Equal("2-3", call.Ticket.Settings.Range);
        Assert.Equal("Office", call.Ticket.Settings.Printer);
        Assert.Equal(PrintScaling.ActualSize, call.Ticket.Settings.Scaling);
        await WindowFixture.WaitAsync(() => tab.Runner.PageLayout.IsComplete);
        Assert.Equal(tab.Runner.PageLayout.LaidOutPages, call.Pages.Pages.Count);
        Assert.Equal("thesis.docx", call.Pages.DocumentName);
        Assert.Equal("Office", window.Settings.App.LastPrinter);
        Assert.False(window.Host.IsOpen, "a job that went well shows no card");
        Assert.IsNotType<PrintJobCard>(window.Frame.Notification);
        Assert.False(window.PrintFlow.IsRunning);
    }

    [AvaloniaFact]
    public async Task TheSystemDialogIsAskedWithThePagesTheTitleAndTheRememberedDefaults()
    {
        using var fixture = new WindowFixture();
        var window = fixture.Show();
        var (tab, _) = await SaveHarness.OpenCopyAsync(fixture, window);
        window.Settings.SetLastPrinter("Office");
        TrackingTicket? ticket = null;
        var destinations = new FakeDestinations
        {
            HasSystemDialog = true,
            Dialog = request => ticket = new TrackingTicket(request.Defaults with { Copies = 2 }),
        };
        window.PrintServiceFactory = () => destinations;
        PrintPages? printed = null;
        window.PrintFlow.Job = (_, pages, _, _) =>
        {
            printed = pages;
            return Task.CompletedTask;
        };

        await SaveHarness.AwaitAsync(window.PrintActiveAsync());

        var request = Assert.Single(destinations.Requests);
        Assert.NotNull(printed);
        Assert.Equal(printed.Pages.Count, request.PageCount);
        Assert.Equal(printed.CurrentPage, request.CurrentPage);
        Assert.Equal(tab.Title, request.DocumentName);
        Assert.Equal("Office", request.Defaults.Printer);
        Assert.Equal(PrintScaling.ActualSize, request.Defaults.Scaling);
        Assert.Equal(1, ticket!.Disposed);
    }

    [AvaloniaFact]
    public async Task PrintAndExportEndTheCompositionFirst()
    {
        const string Preedit = "Qzxjvw";
        using var fixture = new WindowFixture();
        var window = fixture.Show();
        var tab = await OpenThesisAsync(fixture, window);
        await WindowFixture.WaitAsync(() => tab.Runner.PageLayout.IsSettled);
        var view = window.ViewOf(tab)!;
        var destinations = new FakeDestinations { HasSystemDialog = true, Dialog = request => new PrintTicket(request.Defaults) };
        window.PrintServiceFactory = () => destinations;
        PrintPages? printed = null;
        window.PrintFlow.Job = (_, pages, _, _) =>
        {
            printed = pages;
            return Task.CompletedTask;
        };

        // Ctrl+P during a composition is not claimed by the view and reaches Print: the composition ends without writing, then the snapshot is taken.
        PrintSnapshotTests.Compose(window, tab, Preedit);
        Assert.True(view.IsComposing);
        await SaveHarness.AwaitAsync(window.PrintActiveAsync(), 120_000);

        Assert.False(view.IsComposing);
        Assert.Null(tab.Runner.PageLayout.PreeditText);
        Assert.NotNull(printed);
        Assert.False(PrintSnapshotTests.AnyPageHolds(printed.Pages, Preedit), "no printed page holds the uncommitted preedit");
        Assert.False(tab.Docx.Model.Edits.IsDirty, "the cancelled composition wrote nothing");

        // Export as PDF does the same before its picker.
        PrintSnapshotTests.Compose(window, tab, Preedit);
        Assert.True(view.IsComposing);
        bool? composingAtPick = null;
        window.ExportPicker = _ =>
        {
            composingAtPick = view.IsComposing;
            return Task.FromResult<string?>(null);
        };
        await SaveHarness.AwaitAsync(window.ExportActiveAsync());

        Assert.False(composingAtPick);
        Assert.Null(tab.Runner.PageLayout.PreeditText);
    }

    [AvaloniaFact]
    public async Task CancellingTheCardRunsNoJob()
    {
        using var fixture = new WindowFixture();
        var window = fixture.Show();
        await SaveHarness.OpenCopyAsync(fixture, window);
        window.PrintServiceFactory = () => new FakeDestinations();
        var jobs = 0;
        window.PrintFlow.Job = (_, _, _, _) =>
        {
            jobs++;
            return Task.CompletedTask;
        };

        var run = window.PrintActiveAsync();
        var card = await CardWithAsync(window, "PART_Range");
        Click(card, "PART_Cancel");
        await SaveHarness.AwaitAsync(run);

        Assert.Equal(0, jobs);
        Assert.False(window.Host.IsOpen);
        Assert.Equal(string.Empty, window.Settings.App.LastPrinter);
        Assert.False(window.PrintFlow.IsRunning);

        // Cancel in the system dialog too.
        window.PrintServiceFactory = () => new FakeDestinations { HasSystemDialog = true };
        await SaveHarness.AwaitAsync(window.PrintActiveAsync());
        Assert.Equal(0, jobs);
    }

    [AvaloniaFact]
    public async Task NoPrinterSaysSoAndRunsNoJob()
    {
        using var fixture = new WindowFixture();
        var window = fixture.Show();
        await SaveHarness.OpenCopyAsync(fixture, window);
        window.PrintServiceFactory = () => new FakeDestinations { Printers = [] };
        var jobs = 0;
        window.PrintFlow.Job = (_, _, _, _) =>
        {
            jobs++;
            return Task.CompletedTask;
        };

        await SaveHarness.AwaitAsync(window.PrintActiveAsync());

        await SaveHarness.WaitForCardAsync(window);
        Assert.Contains(ShellStrings.PrintNoPrinter, WindowFixture.CardTexts(window));
        Assert.Equal(0, jobs);
    }

    [AvaloniaFact]
    public async Task ClosingTheTabCancelsThePrint()
    {
        using var fixture = new WindowFixture();
        var window = fixture.Show();
        var (tab, _) = await SaveHarness.OpenCopyAsync(fixture, window);
        window.PrintServiceFactory = () => new FakeDestinations { HasSystemDialog = true, Dialog = r => new PrintTicket(r.Defaults) };
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cancelled = false;
        window.PrintFlow.Job = async (_, _, _, token) =>
        {
            token.Register(() => cancelled = true);
            started.TrySetResult();
            await Task.Delay(Timeout.Infinite, token);
        };

        var run = window.PrintActiveAsync();
        await WindowFixture.WaitAsync(() => started.Task.IsCompleted);

        // The job shows its card with Cancel and the print counts as a running job of the window.
        var card = Assert.IsType<PrintJobCard>(window.Frame.Notification);
        Assert.Equal(PrintJobCard.TitleFor("doc.docx"), card.Title);
        Assert.True(window.PrintJobRunning);

        await SaveHarness.AwaitAsync(window.CloseTabAsync(tab));
        await SaveHarness.AwaitAsync(run);

        Assert.True(cancelled);
        Assert.False(window.Host.IsOpen, "a cancelled print shows no card");
        Assert.IsNotType<PrintJobCard>(window.Frame.Notification);
        Assert.False(window.PrintJobRunning);
    }

    [AvaloniaFact]
    public async Task CancelOnTheJobCardStopsThePrint()
    {
        using var fixture = new WindowFixture();
        var window = fixture.Show();
        var (tab, _) = await SaveHarness.OpenCopyAsync(fixture, window);
        window.PrintServiceFactory = () => new FakeDestinations { HasSystemDialog = true, Dialog = r => new PrintTicket(r.Defaults) };
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        window.PrintFlow.Job = async (_, _, _, token) =>
        {
            started.TrySetResult();
            await Task.Delay(Timeout.Infinite, token);
        };

        var run = window.PrintActiveAsync();
        await WindowFixture.WaitAsync(() => started.Task.IsCompleted);
        var card = Assert.IsType<PrintJobCard>(window.Frame.Notification);
        Click(card, "PART_Cancel");
        await SaveHarness.AwaitAsync(run);

        Assert.False(window.Host.IsOpen);
        Assert.False(tab.IsDisposed);
        Assert.False(window.PrintJobRunning);
    }

    [AvaloniaFact]
    public async Task AFailedJobShowsTheWordedMessageAndDisposesTheTicket()
    {
        using var fixture = new WindowFixture();
        var window = fixture.Show();
        await SaveHarness.OpenCopyAsync(fixture, window);
        var tickets = new List<TrackingTicket>();
        window.PrintServiceFactory = () => new FakeDestinations
        {
            HasSystemDialog = true,
            Dialog = r =>
            {
                var ticket = new TrackingTicket(r.Defaults);
                tickets.Add(ticket);
                return ticket;
            },
        };

        // A failure of our own is told as it is; anything else (it may name a path) as the general message.
        foreach (var (error, expected) in new (Exception, string)[]
        {
            (new PrintException(ShellStrings.PrintErrorPage), ShellStrings.PrintErrorPage),
            (new IOException("C:\\secret\\path"), ShellStrings.PrintErrorStart),
        })
        {
            window.PrintFlow.Job = (_, _, _, _) => Task.FromException(error);
            await SaveHarness.AwaitAsync(window.PrintActiveAsync());
            await SaveHarness.WaitForCardAsync(window);
            var texts = WindowFixture.CardTexts(window);
            Assert.Contains(expected, texts);
            Assert.DoesNotContain(texts, t => t.Contains("secret", StringComparison.Ordinal));
            SaveHarness.Click(window, "PART_Ok");
            Assert.False(window.Host.IsOpen);
        }

        // Pages that failed are listed, counted from 1.
        window.PrintFlow.Job = (_, _, progress, _) =>
        {
            progress.Report(new PrintProgress(1, 1, [0]));
            return Task.CompletedTask;
        };
        await SaveHarness.AwaitAsync(window.PrintActiveAsync());
        await SaveHarness.WaitForCardAsync(window);
        Assert.Contains(ShellStrings.Fill(ShellStrings.PrintFailedPagesFormat, "1"), WindowFixture.CardTexts(window));
        SaveHarness.Click(window, "PART_Ok");

        Assert.Equal(3, tickets.Count);
        Assert.All(tickets, t => Assert.Equal(1, t.Disposed));
        Assert.IsNotType<PrintJobCard>(window.Frame.Notification);
    }

    [Fact]
    public void TheFailedPagesAreListedAscendingAndCutAfterTen()
    {
        Assert.Equal("1, 3", PrintFailures.PageList([2, 0, 2]));
        var many = PrintFailures.PageList([.. Enumerable.Range(0, 13)]);
        Assert.Equal(ShellStrings.Fill(ShellStrings.PrintFailedMoreFormat, "1, 2, 3, 4, 5, 6, 7, 8, 9, 10", 3), many);
        Assert.Equal(ShellStrings.Fill(ShellStrings.PrintFailedPagesFormat, "1, 3"), PrintFailures.Message([2, 0]));
    }

    [AvaloniaFact]
    public async Task AHandlerOfRunningChangedThatThrowsDoesNotLeaveTheFlowRunning()
    {
        using var fixture = new WindowFixture();
        var window = fixture.Show();
        _ = await SaveHarness.OpenCopyAsync(fixture, window);
        window.PrintServiceFactory = () => new FakeDestinations { HasSystemDialog = true };
        var raised = 0;
        window.PrintFlow.RunningChanged += () =>
        {
            if (++raised == 1)
            {
                throw new InvalidOperationException("a handler failed");
            }
        };

        await SaveHarness.AwaitAsync(window.PrintActiveAsync());

        Assert.False(window.PrintFlow.IsRunning, "the run ended although its first RunningChanged threw");
        Assert.False(window.PrintJobRunning);
        Assert.Equal(2, raised);
    }

    [Fact]
    public void PrintIsDisabledWithAReasonWhileASaveOrAnotherJobRuns()
    {
        var state = new ExportCommandState(HasDocument: true, Faulted: false, Saving: false, JobRunning: false);
        var rules = new WriteCommandRules(() => true, () => 1, exportState: () => state, printAvailable: () => true);
        Assert.True(rules.Allows(WriteCommandIds.Print));
        Assert.Null(rules.ReasonFor(WriteCommandIds.Print));

        state = state with { Saving = true };
        Assert.False(rules.Allows(WriteCommandIds.Print));
        Assert.Equal(WriteStrings.ReasonEditSaving, rules.ReasonFor(WriteCommandIds.Print));

        state = state with { Saving = false, JobRunning = true };
        Assert.False(rules.Allows(WriteCommandIds.Print));
        Assert.Equal(WriteStrings.ReasonPrintBusy, rules.ReasonFor(WriteCommandIds.Print));

        state = state with { JobRunning = false, Faulted = true };
        Assert.False(rules.Allows(WriteCommandIds.Print));
        Assert.Equal(WriteStrings.ReasonPrintFaulted, rules.ReasonFor(WriteCommandIds.Print));

        // Without a document the start view shows no commands, so nothing is told.
        var none = new WriteCommandRules(() => false, () => 1, exportState: () => default, printAvailable: () => true);
        Assert.False(none.Allows(WriteCommandIds.Print));
        Assert.Null(none.ReasonFor(WriteCommandIds.Print));
    }

    [Fact]
    public void PrintIsUnavailableWithoutAPrintService()
    {
        var state = new ExportCommandState(HasDocument: true, Faulted: false, Saving: false, JobRunning: false);
        var rules = new WriteCommandRules(() => true, () => 1, exportState: () => state, printAvailable: () => false);
        Assert.False(rules.Allows(WriteCommandIds.Print));
        Assert.Equal(WriteStrings.ReasonPrintUnavailable, rules.ReasonFor(WriteCommandIds.Print));

        // Export needs no printer.
        Assert.True(rules.Allows(WriteCommandIds.ExportPdf));

        Assert.Equal("Printing is not available on this system (CUPS is missing).", WriteStrings.GetIn("ReasonPrintUnavailable", CultureInfo.GetCultureInfo("en")));
        Assert.Equal("Drucken ist auf diesem System nicht verfügbar (CUPS fehlt).", WriteStrings.GetIn("ReasonPrintUnavailable", CultureInfo.GetCultureInfo("de")));
    }

    [AvaloniaFact]
    public async Task TheWindowDisablesPrintWhenTheServiceIsNotAvailable()
    {
        using var fixture = new WindowFixture();
        var window = fixture.Show();
        await SaveHarness.OpenCopyAsync(fixture, window);
        window.PrintServiceFactory = () => new FakeDestinations { IsAvailable = false };

        // Nothing is asked of the system before the first print: the command is offered until then.
        Assert.True(Command(window, WriteCommandIds.Print).IsEnabled);
        await SaveHarness.AwaitAsync(window.PrintActiveAsync());
        await SaveHarness.WaitForCardAsync(window);
        Assert.Contains(WriteStrings.ReasonPrintUnavailable, WindowFixture.CardTexts(window));
        SaveHarness.Click(window, "PART_Ok");
        WindowFixture.Pump();

        Assert.False(Command(window, WriteCommandIds.Print).IsEnabled);
        Assert.Equal(WriteStrings.ReasonPrintUnavailable, Command(window, WriteCommandIds.Print).CurrentDisabledReason);
        Assert.True(Command(window, WriteCommandIds.ExportPdf).IsEnabled);
    }

    [AvaloniaFact]
    public async Task ThePrintAndTheExportShareOneRunningState()
    {
        using var fixture = new WindowFixture();
        var window = fixture.Show();
        await SaveHarness.OpenCopyAsync(fixture, window);
        window.PrintServiceFactory = () => new FakeDestinations { HasSystemDialog = true, Dialog = r => new PrintTicket(r.Defaults) };
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        window.PrintFlow.Job = async (_, _, _, _) =>
        {
            started.TrySetResult();
            await release.Task;
        };
        Assert.True(Command(window, WriteCommandIds.Print).IsEnabled);

        var run = window.PrintActiveAsync();
        await WindowFixture.WaitAsync(() => started.Task.IsCompleted);
        WindowFixture.Pump();

        foreach (var id in new[] { WriteCommandIds.Print, WriteCommandIds.ExportPdf })
        {
            Assert.False(Command(window, id).IsEnabled, id);
            Assert.Equal(WriteStrings.ReasonPrintBusy, Command(window, id).CurrentDisabledReason);
            Assert.False(window.RunCommand(id));
        }

        // The entry point of the export checks the running job itself, as the print's does (a menu or a test can reach it past the command rules).
        var picked = 0;
        window.ExportPicker = _ =>
        {
            picked++;
            return Task.FromResult<string?>(null);
        };
        Assert.IsType<ExportCancelled>(await SaveHarness.AwaitAsync(window.ExportActiveAsync()));
        Assert.Equal(0, picked);
        Assert.Null(window.ExportFlowIfCreated);

        release.SetResult();
        await SaveHarness.AwaitAsync(run);
        WindowFixture.Pump();
        Assert.True(Command(window, WriteCommandIds.Print).IsEnabled);
        Assert.True(Command(window, WriteCommandIds.ExportPdf).IsEnabled);
    }

    [AvaloniaFact]
    public async Task CtrlPRunsThePrint()
    {
        using var fixture = new WindowFixture();
        var window = fixture.Show();
        await SaveHarness.OpenCopyAsync(fixture, window);
        var destinations = new FakeDestinations { HasSystemDialog = true };
        window.PrintServiceFactory = () => destinations;
        window.ActiveView!.Focus();
        WindowFixture.Pump();

        window.ActiveView.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.P, KeyModifiers = KeyModifiers.Control });
        await WindowFixture.WaitAsync(() => destinations.Requests.Count == 1 && !window.PrintJobRunning);
        Assert.Single(destinations.Requests);
    }

    [AvaloniaFact]
    public void TheCommandHasItsOwnIconBothLanguagesTheKeyAndAMacMenuLine()
    {
        Assert.Equal("file.print", WriteCommandIds.Print);
        Assert.Equal("TabHome", Catalog.Tab.NameKey);
        Assert.Equal("GroupFile", Catalog.Group.LabelKey);
        Assert.Equal("17", Catalog.FieldCode);
        Assert.Equal("Printer", Catalog.Icon);
        Assert.Equal(Key.P, Catalog.ShortcutFor(macOs: false)!.Key);
        Assert.Equal(Key.P, Catalog.ShortcutFor(macOs: true)!.Key);

        // Ctrl+P on Windows and Linux and Cmd+P on the Mac reach the command, and Cmd+P is no key macOS keeps.
        Assert.Same(Catalog, WriteCommandCatalog.Find(Key.P, KeyModifiers.Control, KeyModifiers.Control, macOs: false));
        Assert.Same(Catalog, WriteCommandCatalog.Find(Key.P, KeyModifiers.Meta, KeyModifiers.Meta, macOs: true));
        Assert.False(ReservedShortcuts.IsReserved(Key.P, KeyModifiers.Meta));

        Assert.Single(WriteCommandCatalog.Commands, c => c.Icon == Catalog.Icon);
        var keys = XDocument.Load(RepoPaths.Combine("src", "Raffica.Shell", "Styles", "Icons.axaml")).Root!.Elements()
            .Select(e => (string?)e.Attribute(XName.Get("Key", "http://schemas.microsoft.com/winfx/2006/xaml"))).ToList();
        Assert.Single(keys, k => k == "Raffica.Icon." + Catalog.Icon);
        Assert.True(Application.Current!.TryGetResource("Raffica.Icon." + Catalog.Icon, Application.Current!.ActualThemeVariant, out var value));
        Assert.IsAssignableFrom<Geometry>(value);

        foreach (var language in new[] { "en", "de" })
        {
            var culture = CultureInfo.GetCultureInfo(language);
            foreach (var key in new[] { Catalog.NameKey, Catalog.DescriptionKey!, "ReasonPrintUnavailable", "ReasonPrintFaulted" })
            {
                Assert.False(string.IsNullOrWhiteSpace(WriteStrings.GetIn(key, culture)), key);
            }
        }

        Assert.Equal("Print", WriteStrings.GetIn("CmdPrint", CultureInfo.GetCultureInfo("en")));
        Assert.Equal("Drucken", WriteStrings.GetIn("CmdPrint", CultureInfo.GetCultureInfo("de")));

        var window = new WriteMacMenuTests.FakeWindow { HasTab = true };
        window.Allowed.Add(WriteCommandIds.Print);
        var menu = new WriteMacMenu(() => window, () => Task.CompletedTask, WriteMenuPart.Window);
        menu.Refresh();
        var fileMenu = menu.Menu.Items.OfType<NativeMenuItem>().Single(i => i.Header == WriteStrings.MenuFile).Menu!.Items.OfType<NativeMenuItem>().ToList();
        var item = Assert.Single(fileMenu, i => i.Header == Catalog.Name);
        Assert.Equal(KeyGesture.Parse("Meta+P"), item.Gesture);
        item.Command!.Execute(null);
        Assert.Equal("run " + WriteCommandIds.Print, window.Calls[^1]);
    }
}
