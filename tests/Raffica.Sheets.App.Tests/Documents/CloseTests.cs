using System.Runtime.CompilerServices;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using Raffica.Hosting;
using Raffica.Hosting.Saving;
using Raffica.Sheets;
using Raffica.Sheets.Commands;
using Raffica.Sheets.Documents;
using Raffica.Sheets.Xlsx;
using Raffica.SheetsApp.Tests.Editing;
using Raffica.Shell.Controls;
using Raffica.Shell.Frame;
using Xunit;
using static Raffica.SheetsApp.Tests.WindowFixture;

namespace Raffica.SheetsApp.Tests.Documents;

/// <summary>Every way out of a file: what is in no file yet is asked about, once.</summary>
public sealed class CloseTests : IDisposable
{
    private readonly ManualResetEventSlim _written = new();
    private readonly ManualResetEventSlim _goOn = new();

    public void Dispose()
    {
        _written.Dispose();
        _goOn.Dispose();
    }

    // The lifetime learns of the windows it closes when it starts the app, which a headless test does not let it do.
    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "SubscribeGlobalEvents")]
    private static extern void FollowWindows(ClassicDesktopStyleApplicationLifetime lifetime);

    private static double? A1(string path)
    {
        using var file = XlsxFile.Open(path);
        file.ReadAll(CancellationToken.None);
        return file.Workbook.Sheets[0].Cells.Get(0, 0).Number;
    }

    /// <summary>The titles of the cards that were shown, in order.</summary>
    private static List<string?> Cards(SheetsWindow window)
    {
        var cards = new List<string?>();
        window.Host.PropertyChanged += (_, e) =>
        {
            if (e.Property == DialogHost.ActiveDialogProperty && e.NewValue is Dialog card)
            {
                cards.Add(card.Title);
            }
        };
        return cards;
    }

    private static async Task AnswerAsync(SheetsWindow window, string button)
    {
        await WaitAsync(() => window.Host.IsOpen);
        Click(Named<Button>(Card(window), button));
    }

    private static async Task EnterAsync(EditedSheet sheet, string cell, string text)
    {
        sheet.GoTo(cell);
        sheet.Type(text);
        sheet.Press(PhysicalKey.Enter);
        await sheet.SettleAsync();
    }

    private void Hold(XlsxFile file) => file.BeforeReplace = _ =>
    {
        _written.Set();
        Assert.True(_goOn.Wait(TimeSpan.FromSeconds(60), CancellationToken.None));
    };

    [AvaloniaTheory]
    [InlineData("chip", "PART_Save")]
    [InlineData("chip", "PART_DontSave")]
    [InlineData("chip", "PART_Cancel")]
    [InlineData("key", "PART_Save")]
    [InlineData("key", "PART_DontSave")]
    [InlineData("key", "PART_Cancel")]
    [InlineData("window", "PART_Save")]
    [InlineData("window", "PART_DontSave")]
    [InlineData("window", "PART_Cancel")]
    [InlineData("quit", "PART_Save")]
    [InlineData("quit", "PART_DontSave")]
    [InlineData("quit", "PART_Cancel")]
    public async Task EveryWayOutAsksOnce(string way, string answer)
    {
        // Only the host ends the app: a lifetime that ends it with its last window takes the dispatcher of the tests along.
        using var lifetime = new ClassicDesktopStyleApplicationLifetime { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        FollowWindows(lifetime);
        using var fixture = new WindowFixture();
        var sheet = await EditedSheet.OpenAsync(fixture, SampleFiles.Workbook(3));
        var (window, path, quits) = (sheet.Window, sheet.Tab.Path!, 0);
        var host = new WindowHost(_ => throw new InvalidOperationException("no new window is made"), () => quits++, Avalonia.Threading.Dispatcher.UIThread);
        host.Adopt(window);
        await EnterAsync(sheet, "A1", "10");

        // An entry that is still open is a change like any other.
        sheet.GoTo("A2");
        sheet.Type("20");
        var cards = Cards(window);
        Leave();
        await WaitAsync(() => window.Host.IsOpen);

        // Asked again while the question is there it is the same wish.
        if (way is "window" or "quit")
        {
            Leave();
        }

        await AnswerAsync(window, answer);
        var (isCancel, isWindow) = (answer == "PART_Cancel", way is "window" or "quit");
        if (isCancel)
        {
            await Task.Delay(100, TestContext.Current.CancellationToken);
            Pump();
            Assert.Equal((true, false, false, 1), (window.IsVisible, window.IsClosing, window.QuitRequested, window.Workspace.Tabs.Count));
            Assert.Equal(("10", "20", true), (sheet.Value("A1"), sheet.Value("A2"), sheet.Tab.IsDirty));
            Assert.True(sheet.Cells.IsFocused);
        }
        else
        {
            await WaitAsync(() => isWindow ? !window.IsVisible : window.Workspace.Tabs.Count == 0);
        }

        Assert.Single(cards);
        Assert.Equal(answer == "PART_Save" ? 10 : 1, A1(path));
        Assert.Equal(way == "quit" && !isCancel ? 1 : 0, quits);

        // After a Cancel the next close is no quit.
        if (isCancel)
        {
            window.Close();
            await AnswerAsync(window, "PART_DontSave");
            await WaitAsync(() => !window.IsVisible);
            Assert.Equal((2, 0), (cards.Count, quits));
        }

        void Leave()
        {
            switch (way)
            {
                case "chip":
                    Click(Named<Button>(window.Bar.Tabs.GetVisualDescendants().OfType<DocumentTabItem>().Single(), "PART_Close"));
                    break;
                case "key":
                    sheet.Press(PhysicalKey.W, sheet.Command);
                    break;
                case "window":
                    window.Close();
                    break;
                default:
                    lifetime.TryShutdown();
                    break;
            }

            Pump();
        }
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ACleanFileClosesWithoutAWord(bool isWindow)
    {
        using var fixture = new WindowFixture();
        var sheet = await EditedSheet.OpenAsync(fixture, SampleFiles.Workbook(3));
        var cards = Cards(sheet.Window);
        await EnterAsync(sheet, "A1", "10");
        sheet.Press(PhysicalKey.Z, sheet.Command);
        await sheet.SettleAsync();
        if (isWindow)
        {
            sheet.Window.Close();
        }
        else
        {
            sheet.Window.RunCommand(SheetsCommandIds.CloseTab);
        }

        Pump();
        Assert.Equal((!isWindow, 0), (sheet.Window.IsVisible, isWindow ? 0 : sheet.Window.Workspace.Tabs.Count));
        Assert.Empty(cards);
    }

    // The window asks for each file in turn, over the file it is about, and the first Cancel ends it.
    [AvaloniaFact]
    public async Task AWindowWithSeveralFilesAsksForEachAndStopsAtCancel()
    {
        using var fixture = new WindowFixture();
        var first = await EditedSheet.OpenAsync(fixture, SampleFiles.Workbook(3));
        var window = first.Window;
        await window.OpenFilesAsync([fixture.NewFile("b.xlsx")]);
        Layout(window);
        var second = new EditedSheet(window, window.Workspace.Active!);
        await WaitAsync(() => second.Cells is { IsFocused: true, Scene.Sheet.IsComplete: true });
        await EnterAsync(second, "A1", "20");
        window.Workspace.Select(first.Tab);
        await WaitAsync(() => first.Cells.IsFocused);
        await EnterAsync(first, "A1", "10");
        var cards = Cards(window);

        window.Close();
        await WaitAsync(() => window.Host.IsOpen);
        Assert.Same(first.Tab, window.Workspace.Active);
        await AnswerAsync(window, "PART_DontSave");
        await WaitAsync(() => window.Host.IsOpen && ReferenceEquals(window.Workspace.Active, second.Tab));
        await AnswerAsync(window, "PART_Cancel");
        await Task.Delay(100, TestContext.Current.CancellationToken);
        Pump();
        Assert.Equal((true, 2, 2), (window.IsVisible, window.Workspace.Tabs.Count, cards.Count));
        Assert.True(first.Tab.IsDirty);

        // Nothing was decided: both are asked about again.
        window.Close();
        await WaitAsync(() => window.Host.IsOpen && ReferenceEquals(window.Workspace.Active, first.Tab));
        await AnswerAsync(window, "PART_Save");
        await WaitAsync(() => window.Host.IsOpen && ReferenceEquals(window.Workspace.Active, second.Tab));
        await AnswerAsync(window, "PART_DontSave");
        await WaitAsync(() => !window.IsVisible);
        Assert.Equal((10, 1), (A1(first.Tab.Path!), A1(second.Tab.Path!)));
    }

    // A save that is under way is never given up, and what it leaves is asked about afterwards.
    [AvaloniaTheory]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    public async Task ACloseWaitsForTheSaveThatIsUnderWay(bool isWindow, bool isTypedOn)
    {
        using var fixture = new WindowFixture();
        var sheet = await EditedSheet.OpenAsync(fixture, SampleFiles.Workbook(3), prepare: Hold);
        var (window, path) = (sheet.Window, sheet.Tab.Path!);
        await EnterAsync(sheet, "A1", "10");
        var cards = Cards(window);
        window.RunCommand(SheetsCommandIds.Save);
        await WaitAsync(() => _written.IsSet);
        if (isTypedOn)
        {
            sheet.GoTo("A2");
            sheet.Type("20");
            sheet.Press(PhysicalKey.Enter);
        }

        if (isWindow)
        {
            window.Close();
        }
        else
        {
            window.RunCommand(SheetsCommandIds.CloseTab);
        }

        await Task.Delay(100, TestContext.Current.CancellationToken);
        Pump();
        Assert.Equal((true, 1, false), (window.IsVisible, window.Workspace.Tabs.Count, window.Host.IsOpen));
        _goOn.Set();
        if (isTypedOn)
        {
            await AnswerAsync(window, "PART_DontSave");
        }

        await WaitAsync(() => isWindow ? !window.IsVisible : window.Workspace.Tabs.Count == 0);
        Assert.Equal((10, isTypedOn ? 1 : 0), (A1(path), cards.Count));
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AFileThatCouldNotBeSavedStaysOpen(bool isWindow)
    {
        using var fixture = new WindowFixture();
        var sheet = await EditedSheet.OpenAsync(fixture, SampleFiles.Workbook(3), prepare: static file => file.BeforeReplace = static _ => throw new IOException("a broken disk"));
        await EnterAsync(sheet, "A1", "10");
        if (isWindow)
        {
            sheet.Window.Close();
        }
        else
        {
            sheet.Window.RunCommand(SheetsCommandIds.CloseTab);
        }

        await AnswerAsync(sheet.Window, "PART_Save");
        await AnswerAsync(sheet.Window, "PART_Ok");
        await Task.Delay(100, TestContext.Current.CancellationToken);
        Pump();
        Assert.Equal((true, 1, true, false), (sheet.Window.IsVisible, sheet.Window.Workspace.Tabs.Count, sheet.Tab.IsDirty, sheet.Window.IsClosing));
    }

    // Save on a new workbook asks for a name; giving that up keeps it.
    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ANewWorkbookThatGetsNoNameStaysOpen(bool isNamed)
    {
        using var fixture = new WindowFixture();
        var window = fixture.Show();
        window.RunCommand(SheetsCommandIds.New);
        await WaitAsync(() => window.Workspace.Active is { View.Cells: { IsFocused: true, Scene.Sheet.IsComplete: true } });
        var sheet = new EditedSheet(window, window.Workspace.Active!);
        await EnterAsync(sheet, "A1", "10");
        var target = Path.Combine(fixture.Folder, "plan.xlsx");
        window.SavePicker = _ => Task.FromResult(isNamed ? new SavePick(target, Existed: false) : null);
        window.RunCommand(SheetsCommandIds.CloseTab);
        await AnswerAsync(window, "PART_Save");
        if (isNamed)
        {
            await WaitAsync(() => window.Workspace.Tabs.Count == 0);
            Assert.Equal(10, A1(target));
        }
        else
        {
            await WaitAsync(() => !sheet.Tab.IsSaving);
            Assert.Equal((1, true), (window.Workspace.Tabs.Count, sheet.Tab.IsDirty));
        }
    }

    // A file of a later launch would come between the question and the file it is about.
    [AvaloniaFact]
    public async Task AFileThatArrivesDuringTheQuestionOpensAfterACancel()
    {
        using var fixture = new WindowFixture();
        var sheet = await EditedSheet.OpenAsync(fixture, SampleFiles.Workbook(3));
        var other = fixture.NewFile("b.xlsx");
        await EnterAsync(sheet, "A1", "10");
        sheet.Window.Close();
        await WaitAsync(() => sheet.Window.Host.IsOpen);
        await Task.Run(() => sheet.Window.OnHandover([other]), TestContext.Current.CancellationToken);
        Pump();
        Assert.Single(sheet.Window.Workspace.Tabs);
        await AnswerAsync(sheet.Window, "PART_Cancel");
        await WaitAsync(() => sheet.Window.Workspace.Tabs.Count == 2);
        sheet.Window.Workspace.Select(sheet.Tab);

        // And it is not lost with the window either.
        sheet.Window.Close();
        await WaitAsync(() => sheet.Window.Host.IsOpen);
        var third = fixture.NewFile("c.xlsx");
        await Task.Run(() => sheet.Window.OnHandover([third]), TestContext.Current.CancellationToken);
        Pump();
        await AnswerAsync(sheet.Window, "PART_DontSave");
        await WaitAsync(() => !sheet.Window.IsVisible);
        Assert.Equal([third], sheet.Window.TakeUndelivered());
    }
}
