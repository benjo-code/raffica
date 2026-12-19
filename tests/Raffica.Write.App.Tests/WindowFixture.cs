using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Raffica.Hosting;
using Raffica.Shell.Frame;
using Raffica.Write.Documents;
using Xunit;
using RecentFilesStore = Raffica.Core.Settings.RecentFilesStore;

namespace Raffica.WriteApp.Tests;

/// <summary>A window over a folder of its own: the settings file (and with it the recent list) never touches the folders of the user.</summary>
internal sealed class WindowFixture : IDisposable
{
    private readonly List<WriteWindow> _windows = [];

    public WindowFixture() => Folder = Directory.CreateTempSubdirectory("raffica-write-app-").FullName;

    public string Folder { get; }

    /// <summary>Runs on each window after it was made and before it is shown (tests set what the start looks at).</summary>
    public Action<WriteWindow>? BeforeShow { get; set; }

    /// <summary>Whether the next windows offer the Alt key tips (null: as the app does on this system).</summary>
    public bool? KeyTips { get; set; }

    /// <summary>A measurement switch the next windows are made with (null: a normal run); a measurement run needs a file argument.</summary>
    public string? MeasureSwitch { get; set; }

    public string SettingsFile => Path.Combine(Folder, "settings.json");

    public WriteWindow Window => _windows[^1];

    public static string Poi => RepoPaths.Corpus("poi-test-document");

    public static string Thesis => RepoPaths.Corpus("thesis");

    public WriteWindow Show(OpenWork? work = null, params string[] files) => ShowWith(null, work, files);

    /// <summary>Like <see cref="Show"/>, with the Write settings the window starts with (the view and zoom a new tab opens in).</summary>
    public WriteWindow ShowWith(Raffica.Write.Settings.WriteSettings? app, OpenWork? work = null, params string[] files) => ShowWith(app, work, deferRibbon: false, files);

    /// <summary>Like the other overload; <paramref name="deferRibbon"/> true is the app's start (the ribbon band follows the first page).</summary>
    public WriteWindow ShowWith(Raffica.Write.Settings.WriteSettings? app, OpenWork? work, bool deferRibbon, params string[] files)
    {
        var options = WriteOptions.Parse(["--settings-file", SettingsFile, .. MeasureSwitch is null ? (string[])[] : [MeasureSwitch], .. files]);
        // The spell check is off in a fixture window unless a test asks for it: it would sweep every document the tests open.
        var window = new WriteWindow(options, new SettingsStore(SettingsFile).Load(), app ?? Raffica.Write.Settings.WriteSettings.Default with { Spelling = false }, work, deferRibbon, KeyTips);
        _windows.Add(window);

        // An update test never reads the processes of this machine: by default nothing else of the suite runs.
        window.UpdateProcesses = static _ => [];
        BeforeShow?.Invoke(window);
        window.Show();
        Pump();
        return window;
    }

    /// <summary>A copy of a corpus file in the folder of the fixture, so a test may move, lock or damage it.</summary>
    public string Copy(string source, string name)
    {
        var target = Path.Combine(Folder, name);
        File.Copy(source, target, overwrite: true);
        return target;
    }

    public string Write(string name, byte[] bytes)
    {
        var path = Path.Combine(Folder, name);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    public static void Pump()
    {
        for (var i = 0; i < 5; i++)
        {
            Dispatcher.UIThread.RunJobs();
        }
    }

    public static async Task WaitAsync(Func<bool> condition)
    {
        for (var i = 0; i < 400 && !condition(); i++)
        {
            await Task.Delay(25);
            Pump();
        }

        Assert.True(condition(), "the condition was not met in time");
    }

    /// <summary>
    /// Waits until the window has come to rest after a document was opened: its first page is drawn and has the focus. The window asks for that focus when the document becomes active, when the view comes on screen and
    /// again when the first page is drawn, so a test that puts the focus on a control the page does not spare (a button of the ribbon, a chip, the status bar) does it after this.
    /// </summary>
    public static async Task AtRestAsync(WriteWindow window)
    {
        Pump();
        await WaitAsync(() => window.ActiveView is { FirstSharpPageShown: true, IsFocused: true });

        // A try that did not take is made again after 50 ms, at most five times.
        await Task.Delay(350);
        Pump();
    }

    /// <summary>The texts of the card that is open.</summary>
    public static List<string> CardTexts(WriteWindow window) =>
        [.. window.Host.ActiveDialog!.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text ?? string.Empty)];

    /// <summary>Seeds the recent list of the fixture's settings folder.</summary>
    public void SeedRecent(params string[] paths)
    {
        var files = new Raffica.Core.Settings.RecentFiles();
        foreach (var path in paths)
        {
            files.Touch(path, DateTimeOffset.UtcNow);
        }

        Assert.True(new RecentFilesStore(AppFiles.Write.RecentPathFor(SettingsFile)).TrySave(files));
    }

    /// <summary>Seeds the recent list like <see cref="SeedRecent"/>, with the files in <paramref name="pinned"/> pinned (they are among <paramref name="paths"/>).</summary>
    public void SeedPinned(string[] paths, string[] pinned)
    {
        var files = new Raffica.Core.Settings.RecentFiles();
        foreach (var path in paths)
        {
            files.Touch(path, DateTimeOffset.UtcNow);
        }

        foreach (var path in pinned)
        {
            Assert.True(files.SetPinned(path, true));
        }

        Assert.True(new RecentFilesStore(AppFiles.Write.RecentPathFor(SettingsFile)).TrySave(files));
    }

    public void Dispose()
    {
        foreach (var window in _windows)
        {
            if (window.IsVisible)
            {
                // A test that leaves unsaved changes behind must not be held by the close question of its own window.
                foreach (var tab in window.Workspace.Tabs)
                {
                    tab.Docx.Model.Edits.MarkSaved();
                }

                window.Close();
            }
        }

        Pump();
        try
        {
            Directory.Delete(Folder, recursive: true);
        }
        catch (IOException)
        {
            // A file the test still holds; the temp folder is cleaned by the system.
        }
    }
}
