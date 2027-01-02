using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Raffica.Core.Settings;
using Raffica.Hosting;
using Raffica.Sheets;
using Raffica.Sheets.Reading;
using Raffica.Sheets.Settings;
using Raffica.SheetsApp.Tests.Documents;
using Raffica.Shell.Controls;
using Xunit;

namespace Raffica.SheetsApp.Tests;

/// <summary>
/// A window over a folder of its own: the settings files and the recent list never touch the folders of the user, and neither the browser nor the file manager opens.
/// </summary>
internal sealed class WindowFixture : IDisposable
{
    private readonly List<SheetsWindow> _windows = [];
    private Action? _restoreKeys;

    // The dispatcher that a test of the end of the app has shut down. The next test has another one.
    private static Dispatcher? s_ended;

    /// <param name="isMac">
    /// The keys of a Mac, on any system. Without it they are those of Windows, on a Mac too: the headless platform has Ctrl as its command key everywhere, so a test never asks the
    /// system which key to press.
    /// </param>
    public WindowFixture(bool isMac = false)
    {
        Folder = Directory.CreateTempSubdirectory("raffica-sheets-app-").FullName;
        IsMac = isMac;
        Dispatcher.UIThread.ShutdownStarted += static (_, _) => s_ended = Dispatcher.UIThread;
        if (isMac)
        {
            _restoreKeys = UseMacKeys();
        }
    }

    /// <summary>Whether the windows have the keys of a Mac.</summary>
    public bool IsMac { get; }

    public string Folder { get; }

    public string SettingsFile => Path.Combine(Folder, "settings.json");

    /// <summary>Runs on each window after it was made and before it is shown.</summary>
    public Action<SheetsWindow>? BeforeShow { get; set; }

    /// <summary>Whether the next windows offer the Alt key tips (null: as the app does on this system).</summary>
    public bool? KeyTips { get; set; }

    /// <summary>More of the command line of the next windows, in front of the files.</summary>
    public string[] Arguments { get; set; } = [];

    /// <summary>The files that reached the windows, in order.</summary>
    public List<string> Arrived { get; } = [];

    /// <summary>The addresses the windows opened.</summary>
    public List<Uri> Addresses { get; } = [];

    /// <summary>The folders the windows opened.</summary>
    public List<string> Folders { get; } = [];

    public SheetsWindow Show(params string[] files) => Show(deferRibbon: false, files);

    /// <summary><paramref name="deferRibbon"/> true is the start of the app: the content of the band waits.</summary>
    public SheetsWindow Show(bool deferRibbon, params string[] files)
    {
        var window = new SheetsWindow(
            SheetsOptions.Parse(["--settings-file", SettingsFile, .. Arguments, .. files]),
            new SheetsSettingsStore(SettingsFile),
            new RecentService(new RecentFilesStore(AppFiles.Sheets.RecentPathFor(SettingsFile))),
            deferRibbon,
            KeyTips ?? (IsMac ? false : null))
        {
            AddressLauncher = Addresses.Add,
            FolderOpener = folder =>
            {
                Folders.Add(folder);
                return Task.FromResult(Directory.Exists(folder));
            },
        };
        window.FilesArrived += Arrived.AddRange;
        _windows.Add(window);
        BeforeShow?.Invoke(window);
        window.Show();
        Pump();
        return window;
    }

    /// <summary>A file in the folder of the fixture: these bytes, or a small workbook or text file by its name.</summary>
    public string NewFile(string name, byte[]? content = null)
    {
        var path = Path.Combine(Folder, name);
        File.WriteAllBytes(path, content ?? (Path.GetExtension(name).StartsWith(".xls", StringComparison.Ordinal) ? SampleFiles.Workbook(3) : SampleFiles.Records(3)));
        return path;
    }

    /// <summary>Shows a window and opens the files in it.</summary>
    public async Task<SheetsWindow> ShowWithAsync(params string[] files)
    {
        var window = Show(files);
        await WaitAsync(() => window.Workspace.Tabs.Count == files.Length);
        Layout(window);
        return window;
    }

    /// <summary>The next windows read no more than the first screens of the sheets as long as the event is not set, and nothing at all of <paramref name="heldSheet"/>.</summary>
    public void HoldBack(ManualResetEventSlim rest, int heldSheet = -1) => HoldBack(step => step.StopRow > ReadSteps.First || NumberOf(step.Sheet) == heldSheet ? rest : null);

    /// <summary>The next windows wait in front of each step for the event it has.</summary>
    public void HoldBack(Func<ReadStep, ManualResetEventSlim?> eventOf) => BeforeShow += window => window.Flow.Opener = (path, isCsv, csv, token) =>
        WorkbookSession.OpenAsync(path, isCsv, csv, CultureInfo.InvariantCulture, new DateOnly(2026, 12, 25), step => eventOf(step)?.Wait(step.Token), null, token);

    /// <summary>Seeds the recent list, the newest file last.</summary>
    public void SeedRecent(params string[] paths)
    {
        var files = new RecentFiles();
        foreach (var path in paths)
        {
            files.Touch(path, DateTimeOffset.UtcNow);
        }

        Assert.True(new RecentFilesStore(AppFiles.Sheets.RecentPathFor(SettingsFile)).TrySave(files));
    }

    /// <summary>Puts an open workbook into the window as far as the frame can tell: every command has an action, and the document slot takes the keyboard.</summary>
    /// <param name="ran">Told instead of running a command that acts on the workbook.</param>
    public static Button PretendWorkbook(SheetsWindow window, Action<string>? ran = null)
    {
        window.HasWorkbook = static () => true;
        foreach (var command in Sheets.Commands.SheetsCommandCatalog.Commands)
        {
            if (ran is not null && !Sheets.Commands.SheetsCommandRules.ActsOnTheWindow(command.Id))
            {
                window.Actions[command.Id] = _ => ran(command.Id);
            }
            else
            {
                window.Actions.TryAdd(command.Id, static _ => { });
            }
        }

        var page = new Button { Content = "sheet" };
        window.DocumentPane.Content = page;
        window.RefreshCommandStates();
        Pump();
        return page;
    }

    /// <summary>
    /// Runs what is there to do, and what comes of it, a few times over. It ends behind the jobs that were there and not when none is left: a run of the measurement asks for a frame
    /// after the other until the worker is done, and while a test holds that one back the dispatcher never runs dry (<c>Dispatcher.RunJobs</c> then never came back).
    /// </summary>
    public static void Pump()
    {
        for (var i = 0; i < 5; i++)
        {
            if (ReferenceEquals(Dispatcher.UIThread, s_ended))
            {
                // It takes no frames any more.
                Dispatcher.UIThread.RunJobs();
                continue;
            }

            // Behind all that is waiting: nothing here is posted with less than this.
            var frame = new DispatcherFrame();
            Dispatcher.UIThread.Post(() => frame.Continue = false, DispatcherPriority.ContextIdle);
            Dispatcher.UIThread.PushFrame(frame);
        }
    }

    public static void Layout(SheetsWindow window)
    {
        Pump();
        window.UpdateLayout();
        Pump();
        window.UpdateLayout();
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

    /// <summary>Presses and releases a bare Alt, which shows the key tips.</summary>
    public static void TapAlt(SheetsWindow window)
    {
        window.KeyPress(Key.LeftAlt, RawInputModifiers.Alt, PhysicalKey.AltLeft, null);
        window.KeyRelease(Key.LeftAlt, RawInputModifiers.None, PhysicalKey.AltLeft, null);
        Pump();
    }

    public static void Press(SheetsWindow window, PhysicalKey key, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        window.KeyPressQwerty(key, modifiers);
        window.KeyReleaseQwerty(key, modifiers);
        Pump();
    }

    public static void Click(Button button)
    {
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Pump();
    }

    /// <summary>The one control of a type with a name, below <paramref name="root"/>.</summary>
    public static T Named<T>(Visual root, string name)
        where T : Control => root.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);

    /// <summary>The card that is open.</summary>
    public static Dialog Card(SheetsWindow window)
    {
        Layout(window);
        return window.Host.ActiveDialog ?? throw new InvalidOperationException("no card is open");
    }

    public void Dispose()
    {
        foreach (var window in _windows.Where(w => w.IsVisible))
        {
            // An entry that a test left open would keep the window from closing.
            foreach (var tab in window.Workspace.Tabs)
            {
                tab.Dispose();
            }

            Pump();
            window.Close();
        }

        Pump();
        _restoreKeys?.Invoke();
        _restoreKeys = null;

        // The worker of a file closes it a moment after its tab.
        for (var i = 0; ; i++)
        {
            try
            {
                Directory.Delete(Folder, recursive: true);
                return;
            }
            catch (Exception ex) when (i < 400 && (ex is IOException or UnauthorizedAccessException))
            {
                Thread.Sleep(25);
            }
        }
    }

    // What Avalonia's macOS backend binds; the property is hidden from callers. The windows and the text boxes read it from the application.
    private static Action UseMacKeys()
    {
        var current = Application.Current!.PlatformSettings!.HotkeyConfiguration;
        var apple = typeof(PlatformHotkeyConfiguration).GetProperty("Apple")!.GetValue(null);
        var before = typeof(PlatformHotkeyConfiguration).GetProperties().Where(p => p.CanWrite).Select(p => (Property: p, Value: p.GetValue(current))).ToList();
        before.ForEach(b => b.Property.SetValue(current, b.Property.GetValue(apple)));
        return () => before.ForEach(b => b.Property.SetValue(current, b.Value));
    }
}
