using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Raffica.Hosting;
using Raffica.Write.Crash;
using Raffica.Write.Documents;
using Raffica.Write.Editing;
using Raffica.WriteApp.Tests.Documents;
using Xunit;

namespace Raffica.WriteApp.Tests.Crash;

/// <summary>The crash guard of Write (Task 7 of milestone 4.8): one card and one log line for an exception of the UI thread, no document text in the log, nothing before the first exception, nothing in a measurement run.</summary>
public sealed class WriteCrashTests
{
    private const string LogName = "crash.log";

    private static WriteOptions Options(WindowFixture fixture, params string[] more) => WriteOptions.Parse(["--settings-file", fixture.SettingsFile, .. more]);

    private static string LogOf(WindowFixture fixture) => Path.Combine(AppFiles.ConfigDirectoryFor(fixture.SettingsFile), LogName);

    private static void Throw(string message) => Dispatcher.UIThread.Post(() => throw new InvalidOperationException(message));

    // Avalonia keeps the exception of a posted action in a task that nobody observes, whether the dispatcher's handler took it or not, and the finalizer reports it
    // at some later collection: in whatever test watches TaskScheduler.UnobservedTaskException then. So a test here that throws has its tasks finalized before it ends.
    private static void FinalizeThrown()
    {
        WindowFixture.Pump();
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
    }

    [AvaloniaFact]
    public async Task AnUnhandledUiExceptionInWriteShowsOneCardAndLogs()
    {
        using var fixture = new WindowFixture();
        var window = fixture.Show();
        var exits = 0;
        var subscriptions = WriteCrashReporting.Attach(Options(fixture), Dispatcher.UIThread, () => window, () => exits++, out var guard);
        try
        {
            Assert.NotNull(guard);
            Assert.Equal(2, subscriptions.Length);

            Throw("first failure");
            Throw("second failure");
            WindowFixture.Pump();
            await WindowFixture.WaitAsync(() => window.Host.IsOpen);

            Assert.True(window.IsVisible);
            Assert.True(window.Host.IsOpen);
            var texts = WindowFixture.CardTexts(window);
            Assert.Contains(texts, t => t.Contains(WriteCrashReporting.ProductName, StringComparison.Ordinal));
            Assert.Equal(0, exits);
            var log = File.ReadAllText(LogOf(fixture));
            Assert.Contains("first failure", log, StringComparison.Ordinal);
            Assert.Contains("second failure", log, StringComparison.Ordinal);

            // One card: the second exception was logged only (the first card is still open).
            Assert.Equal(1, window.Host.ActiveDialog!.GetVisualDescendants().OfType<Avalonia.Controls.Button>().Count(b => b.Name == "PART_Ok"));
        }
        finally
        {
            foreach (var subscription in subscriptions)
            {
                subscription.Dispose();
            }

            FinalizeThrown();
        }
    }

    [AvaloniaFact]
    public async Task TheCrashLogHoldsNoDocumentText()
    {
        using var fixture = new WindowFixture();
        var window = fixture.Show();
        var (tab, _) = await SaveHarness.OpenCopyAsync(fixture, window);
        const string Secret = "ZXQSECRETPARAGRAPHTEXT";
        SaveHarness.Edit(tab, Secret + " ");
        var session = tab.EnsureEditor();
        Assert.Contains(Secret, Raffica.Write.Model.ParagraphProjection.Build(tab.Docx.Model.Body.Blocks.OfType<Raffica.Write.Model.Paragraph>().First(), Raffica.Write.Model.ProjectionHost.Plain).Text, StringComparison.Ordinal);

        // The editor's own refusal of a stale position, made while the paragraph holds the secret: its message must carry none.
        var stale = new Raffica.Write.Model.Paragraph();
        StalePositionException? thrown = null;
        try
        {
            session.Apply(e => e.InsertText(new Raffica.Write.Model.TextRange(new Raffica.Write.Model.TextPosition(Raffica.Write.Model.StoryRef.Body, stale, 0), new Raffica.Write.Model.TextPosition(Raffica.Write.Model.StoryRef.Body, stale, 0)), "x"), 0);
        }
        catch (StalePositionException ex)
        {
            thrown = ex;
        }

        Assert.NotNull(thrown);
        Assert.DoesNotContain(Secret, thrown.Message, StringComparison.Ordinal);

        var subscriptions = WriteCrashReporting.Attach(Options(fixture), Dispatcher.UIThread, () => window, () => { }, out _);
        try
        {
            Dispatcher.UIThread.Post(() => throw new InvalidOperationException(thrown.Message, thrown));
            WindowFixture.Pump();

            var log = File.ReadAllText(LogOf(fixture));
            Assert.Contains(nameof(StalePositionException), log, StringComparison.Ordinal);
            Assert.DoesNotContain(Secret, log, StringComparison.Ordinal);
        }
        finally
        {
            foreach (var subscription in subscriptions)
            {
                subscription.Dispose();
            }

            FinalizeThrown();
        }
    }

    [AvaloniaFact]
    public void NoCrashFileExistsBeforeTheFirstException()
    {
        using var fixture = new WindowFixture();
        var window = fixture.Show();
        var subscriptions = WriteCrashReporting.Attach(Options(fixture), Dispatcher.UIThread, () => window, () => { }, out _);
        try
        {
            WindowFixture.Pump();

            Assert.False(File.Exists(LogOf(fixture)));
            Assert.False(window.Host.IsOpen);
        }
        finally
        {
            foreach (var subscription in subscriptions)
            {
                subscription.Dispose();
            }
        }
    }

    [AvaloniaFact]
    public void AMeasurementRunAttachesNoGuard()
    {
        using var fixture = new WindowFixture();
        var window = fixture.Show();
        var options = Options(fixture, "--measure-startup", fixture.Copy(WindowFixture.Poi, "m.docx"));
        Assert.True(options.IsMeasuring);

        var subscriptions = WriteCrashReporting.Attach(options, Dispatcher.UIThread, () => window, () => { }, out var guard);

        Assert.Empty(subscriptions);
        Assert.Null(guard);
        Assert.False(File.Exists(LogOf(fixture)));
    }

    [AvaloniaFact]
    public void WithNoWindowTheGuardIsToldTheCardIsClosedAndLogsAgain()
    {
        using var fixture = new WindowFixture();
        var subscriptions = WriteCrashReporting.Attach(Options(fixture), Dispatcher.UIThread, () => null, () => { }, out var guard);
        try
        {
            Throw("no window one");
            WindowFixture.Pump();
            Throw("no window two");
            WindowFixture.Pump();

            var log = File.ReadAllText(LogOf(fixture));
            Assert.Contains("no window one", log, StringComparison.Ordinal);
            Assert.Contains("no window two", log, StringComparison.Ordinal);
            Assert.NotNull(guard);
        }
        finally
        {
            foreach (var subscription in subscriptions)
            {
                subscription.Dispose();
            }

            FinalizeThrown();
        }
    }
}
