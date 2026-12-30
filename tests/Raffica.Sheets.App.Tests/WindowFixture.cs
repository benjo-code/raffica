using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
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

    public WindowFixture() => Folder = Directory.CreateTempSubdirectory("raffica-sheets-app-").FullName;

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
            KeyTips)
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
    public void HoldBack(ManualResetEventSlim rest, int heldSheet = -1) => HoldBack(step => step.StopRow > ReadSteps.First || step.Sheet == heldSheet ? rest : null);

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

    public static void Pump()
    {
        for (var i = 0; i < 5; i++)
        {
            Dispatcher.UIThread.RunJobs();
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
            window.Close();
        }

        Pump();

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
}
