using Avalonia.Headless.XUnit;
using Raffica.Core.Distribution;
using Raffica.Core.Updates;
using Raffica.Shell.Frame;
using Raffica.Write;
using Raffica.Write.Settings;
using Raffica.WriteApp.Tests.Documents;
using Xunit;

namespace Raffica.WriteApp.Tests.Distribution;

/// <summary>The session of the restart after an update: what it holds, where it lies and how the next start reads it.</summary>
public sealed class SessionTests
{
    [AvaloniaFact]
    public async Task SessionHoldsSavedPathsAndTheActiveOne()
    {
        using var kit = new WriteUpdateKit();
        using var fixture = new WindowFixture();
        var window = fixture.Show();
        kit.Attach(fixture, window);
        var (first, a) = await SaveHarness.OpenCopyAsync(fixture, window, "a.docx");
        Assert.NotNull(await window.NewDocumentAsync());
        var (_, b) = await SaveHarness.OpenCopyAsync(fixture, window, "b.docx");
        window.Workspace.Select(first);
        var session = Path.Combine(WriteUpdateKit.UpdateDirectoryOf(fixture), SessionStore.FileName);
        SessionSnapshot? written = null;
        kit.Applier.OnApply = () => written = new SessionStore(session).Load();

        var run = await WriteUpdateKit.ChooseInstallAsync(window);
        await SaveHarness.AwaitAsync(run);

        var only = Assert.Single(written!.Windows);
        Assert.Equal([a, b], only.Tabs.Select(t => t.Path));
        Assert.Equal(a, only.Active.Path);
        Assert.All(only.Tabs, t => Assert.Null(t.View));
    }

    // The questions select the document they ask about; the session still names the one the user was viewing, and a failed install leaves it in front.
    [AvaloniaFact]
    public async Task TheViewedDocumentStaysActiveThroughTheQuestions()
    {
        using var kit = new WriteUpdateKit();
        using var fixture = new WindowFixture();
        var window = fixture.Show();
        kit.Attach(fixture, window);
        var (viewed, a) = await SaveHarness.OpenCopyAsync(fixture, window, "a.docx");
        var (other, _) = await SaveHarness.OpenCopyAsync(fixture, window, "b.docx");
        SaveHarness.Edit(other);
        window.Workspace.Select(viewed);
        var session = Path.Combine(WriteUpdateKit.UpdateDirectoryOf(fixture), SessionStore.FileName);
        SessionSnapshot? written = null;
        kit.Applier.OnApply = () => written = new SessionStore(session).Load();
        kit.Applier.Result = ApplyResult.Failed("The installer could not be started.");

        var run = await WriteUpdateKit.ChooseInstallAsync(window);
        await WriteUpdateKit.AnswerAsync(window, other.Title, "PART_DontSave");
        await WindowFixture.WaitAsync(() => written is not null);

        Assert.Equal(a, Assert.Single(written!.Windows).Active.Path);

        // The failed install shows its card; closing it ends the run, and no session stays behind for a later restart.
        await WindowFixture.WaitAsync(() => window.Host.IsOpen && WindowFixture.CardTexts(window).Contains("The installer could not be started."));
        Assert.False(run.IsCompleted);
        WriteUpdateKit.ClickIn(window, "PART_Dismiss");
        await SaveHarness.AwaitAsync(run);

        Assert.Same(viewed, window.Workspace.Active);
        Assert.Equal(1, kit.Applier.Calls);
        Assert.False(window.Host.IsOpen);
        Assert.False(File.Exists(session));
    }

    // The viewed document has no file after "Don't save": the nearest one to its left with a file is named instead.
    [AvaloniaFact]
    public async Task ADiscardedUntitledDocumentGivesItsPlaceToTheOneOnItsLeft()
    {
        using var kit = new WriteUpdateKit();
        using var fixture = new WindowFixture();
        var window = fixture.Show();
        kit.Attach(fixture, window);
        await SaveHarness.OpenCopyAsync(fixture, window, "a.docx");
        var (_, b) = await SaveHarness.OpenCopyAsync(fixture, window, "b.docx");
        var untitled = (await window.NewDocumentAsync())!;
        await WindowFixture.WaitAsync(() => untitled.Runner.FullModelReady);
        SaveHarness.Edit(untitled);
        await SaveHarness.OpenCopyAsync(fixture, window, "c.docx");
        window.Workspace.Select(untitled);
        var session = Path.Combine(WriteUpdateKit.UpdateDirectoryOf(fixture), SessionStore.FileName);
        SessionSnapshot? written = null;
        kit.Applier.OnApply = () => written = new SessionStore(session).Load();

        var run = await WriteUpdateKit.ChooseInstallAsync(window);
        await WriteUpdateKit.AnswerAsync(window, untitled.Title, "PART_DontSave");
        await SaveHarness.AwaitAsync(run);

        Assert.Equal(b, Assert.Single(written!.Windows).Active.Path);
    }

    [AvaloniaFact]
    public async Task UpdateStateLiesInWriteUpdate()
    {
        using var kit = new WriteUpdateKit();
        using var fixture = new WindowFixture();

        // What lies in the config folder itself is not Write's update state.
        var rootSession = fixture.Write(SessionStore.FileName, "{\"sentinel\":1}"u8.ToArray());
        var window = fixture.Show();
        kit.Attach(fixture, window);
        await SaveHarness.OpenCopyAsync(fixture, window);

        var run = await WriteUpdateKit.ChooseInstallAsync(window);
        await SaveHarness.AwaitAsync(run);

        var updates = Path.Combine(fixture.Folder, "write-update");
        Assert.Equal(updates, WriteUpdateKit.UpdateDirectoryOf(fixture));
        Assert.True(File.Exists(Path.Combine(updates, SessionStore.FileName)));
        Assert.True(File.Exists(Path.Combine(updates, UpdateStatusStore.FileName)));
        Assert.True(Directory.Exists(Path.Combine(updates, "updates")));
        Assert.Equal("{\"sentinel\":1}", File.ReadAllText(rootSession));
        Assert.False(File.Exists(Path.Combine(fixture.Folder, UpdateStatusStore.FileName)));
        Assert.False(Directory.Exists(Path.Combine(fixture.Folder, "updates")));
    }

    [Fact]
    public void TheStartAfterAnUpdateTakesTheSessionOfWriteUpdate()
    {
        using var fixture = new WindowFixture();
        var file = fixture.Copy(WindowFixture.Poi, "a.docx");
        var other = fixture.Copy(WindowFixture.Poi, "b.docx");
        var session = Path.Combine(SuiteApp.Write.UpdateDirectory(fixture.Folder), SessionStore.FileName);
        Directory.CreateDirectory(Path.GetDirectoryName(session)!);
        Assert.True(new SessionStore(session).TrySave(new SessionSnapshot([new SessionWindow([new SessionTab(file, null), new SessionTab(other, null)], 0)])));

        var options = Program.RestoreSession(WriteOptions.Parse(["--settings-file", fixture.SettingsFile, "--restore-session"]));

        Assert.Equal([file, other], options.Files);
        Assert.Equal(file, options.ActiveFile);
        Assert.False(File.Exists(session));
    }

    [AvaloniaFact]
    public async Task TheActiveFileOfTheSessionIsSelectedOnceTheFilesAreOpen()
    {
        using var fixture = new WindowFixture();
        var file = fixture.Copy(WindowFixture.Poi, "a.docx");
        var other = fixture.Copy(WindowFixture.Poi, "b.docx");
        var options = WriteOptions.Parse(["--settings-file", fixture.SettingsFile]).WithFiles([file, other], file);
        var window = new WriteWindow(options, new ShellSettings(), WriteSettings.Default with { Spelling = false });
        window.Show();
        try
        {
            await WindowFixture.WaitAsync(() => window.Workspace.Tabs.Count == 2 && window.Workspace.Active?.Path == file);
        }
        finally
        {
            window.Close();
            WindowFixture.Pump();
        }
    }

    [Fact]
    public void RestartSwitchesParse()
    {
        var options = WriteOptions.Parse(["--finish-update", "staging", "--after-process", "42", "--restore-session"]);

        Assert.Equal("staging", options.FinishUpdate);
        Assert.Equal(42, options.AfterProcess);
        Assert.True(options.RestoreSession);
        var copy = options.WithFiles(["a.docx"], "a.docx");
        Assert.Equal(("staging", 42, true, "a.docx"), (copy.FinishUpdate, copy.AfterProcess!.Value, copy.RestoreSession, copy.ActiveFile));
        Assert.Throws<ArgumentException>(() => WriteOptions.Parse(["--finish-update", " "]));
        Assert.Throws<ArgumentException>(() => WriteOptions.Parse(["--after-process", "0"]));
        Assert.Throws<ArgumentException>(() => WriteOptions.Parse(["--after-process"]));
    }

    [Fact]
    public void TheHelperAndTheRestartRunBeforeTheInstanceLockAndUseWriteUpdate()
    {
        var program = File.ReadAllText(RepoPaths.Combine("src", "Raffica.Write", "Program.cs"));
        var elect = program.IndexOf("SingleInstance.TryBecomePrimary", StringComparison.Ordinal);
        foreach (var step in new[] { "return RunUpdateHelper(options);", "SystemUpdateProcessStarter.WaitForExit(predecessor", "options = RestoreSession(options);" })
        {
            Assert.InRange(program.IndexOf(step, StringComparison.Ordinal), 0, elect);
        }

        var app = File.ReadAllText(RepoPaths.Combine("src", "Raffica.Write", "App.axaml.cs"));
        Assert.Contains("UpdateServices.Create(SuiteApp.Write, AppFiles.ConfigDirectoryFor(_options.SettingsFile)", app, StringComparison.Ordinal);
        Assert.Contains("SuiteApp.Write.UpdateDirectory(AppFiles.ConfigDirectoryFor(_options.SettingsFile))", app, StringComparison.Ordinal);
        Assert.DoesNotContain("SuiteApp.Pdf", app, StringComparison.Ordinal);
    }
}
