using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;
using Raffica.Hosting;
using Raffica.Sheets;
using Raffica.Sheets.Commands;
using Raffica.Shell.Frame;
using Xunit;
using static Raffica.SheetsApp.Tests.WindowFixture;

namespace Raffica.SheetsApp.Tests;

public sealed class SheetsWindowTests
{
    private static int MaxNameLength => HandoverQueue.MaxShownNameLength;

    [AvaloniaFact]
    public void TheWindowIsTheSheetsAppOnTheSharedFrame()
    {
        using var fixture = new WindowFixture();
        var window = fixture.Show();
        Assert.Equal("Raffica Sheets", window.Title);
        Assert.Equal((1280, 860), (window.Width, window.Height));
        Assert.Equal((800, 480), (window.MinWidth, window.MinHeight));
        Assert.Equal(SuiteWord.Sheets, window.Bar.Spine.Word);
        Assert.Equal("Raffica Sheets: start page", window.Bar.Spine.AppName);
        Assert.Equal(["Home", "Data", "View"], window.Ribbon.Definition!.Tabs.Select(t => t.Name));
    }

    [AvaloniaFact]
    public void QuickAccessIsHidden()
    {
        using var fixture = new WindowFixture();
        var window = fixture.Show();
        Assert.False(window.Bar.ShowQuickAccess);
        Assert.False(window.Bar.QuickAccess.IsEffectivelyVisible);
        window.HideStart();
        Layout(window);
        Assert.False(window.Bar.QuickAccess.IsEffectivelyVisible);
    }

    [AvaloniaFact]
    public void F6RunsThroughIndexDocumentAndStatusBar()
    {
        using var fixture = new WindowFixture();
        var window = fixture.Show();
        PretendWorkbook(window);
        window.HideStart();
        Layout(window);

        foreach (var part in new Control[] { window.LeftIndex, window.DocumentPane, window.Status, window.LeftIndex })
        {
            Press(window, PhysicalKey.F6);
            var focused = window.FocusManager!.GetFocusedElement() as Visual;
            Assert.True(focused is not null && part.IsVisualAncestorOf(focused), $"F6 went to {focused} and not into {part.GetType().Name}");
        }

        Press(window, PhysicalKey.F6, RawInputModifiers.Shift);
        Assert.True(window.Status.IsVisualAncestorOf((Visual)window.FocusManager!.GetFocusedElement()!));
    }

    [AvaloniaFact]
    public void TheSideTabRunsTheNavigatorCommandAndIsOffWithItsReason()
    {
        using var fixture = new WindowFixture();
        var window = fixture.Show();
        window.HideStart();
        Layout(window);
        Assert.Same(window.LeftIndex, window.Frame.LeftIndex);
        var tab = Assert.Single(window.LeftIndex.GetVisualDescendants().OfType<SideTab>());
        Assert.Equal("Navigator", ControlAutomationPeer.CreatePeerForElement(tab).GetName());
        Assert.False(tab.IsEffectivelyEnabled);
        Assert.Equal("No workbook is open.", AutomationProperties.GetHelpText(tab));

        var runs = 0;
        window.Actions[SheetsCommandIds.Navigator] = _ => runs++;
        window.Switches[SheetsCommandIds.Navigator] = () => runs > 0;
        PretendWorkbook(window);
        Click(tab);
        window.RefreshCommandStates();
        Assert.Equal(1, runs);
        Assert.True(tab.IsCurrent);
    }

    [AvaloniaFact]
    public void TheStatusBarShowsTheZoom()
    {
        using var fixture = new WindowFixture();
        var window = fixture.Show();
        window.HideStart();
        Layout(window);
        Assert.Same(window.Status, window.Frame.StatusBar);
        Assert.Equal("100%", window.Status.ZoomText);
        Assert.Contains(window.Status.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "100%");
    }

    [AvaloniaFact]
    public async Task FilesOfEveryWayArriveInOrder()
    {
        using var fixture = new WindowFixture();
        var (a, b, c) = (fixture.NewFile("a.xlsx"), fixture.NewFile("b.csv"), fixture.NewFile("c.xlsm"));

        // The command line.
        var window = fixture.Show(a, b);
        Assert.Equal([a, b], fixture.Arrived);
        fixture.Arrived.Clear();

        // The picker, and nothing when it is canceled.
        window.FilePicker = _ => Task.FromResult<IReadOnlyList<string>>([b, c]);
        window.RunCommand(SheetsCommandIds.Open);
        Pump();
        Assert.Equal([b, c], fixture.Arrived);
        fixture.Arrived.Clear();
        window.FilePicker = _ => Task.FromResult<IReadOnlyList<string>>([]);
        window.RunCommand(SheetsCommandIds.Open);
        Pump();
        Assert.Empty(fixture.Arrived);

        // A drop, whatever the file is called. The files from before are open first: the tests send no moves of the pointer, so a drop would go to the part of Start the drag came in over, which has left.
        await WaitAsync(() => window.Workspace.Tabs.Count == 3);
        var data = new DataTransfer();
        foreach (var path in new[] { c, a })
        {
            data.Add(DataTransferItem.CreateFile((await window.StorageProvider.TryGetFileFromPathAsync(new Uri(path)))!));
        }

        window.DragDrop(new Point(400, 400), RawDragEventType.DragEnter, data, DragDropEffects.Copy);
        window.DragDrop(new Point(400, 400), RawDragEventType.Drop, data, DragDropEffects.Copy);
        Pump();
        Assert.Equal([c, a], fixture.Arrived);
        fixture.Arrived.Clear();

        // A later launch.
        window.Handover([b]);
        await WaitAsync(() => fixture.Arrived.Count > 0);
        Assert.Equal([b], fixture.Arrived);
    }

    [AvaloniaFact]
    public async Task AFileThatArrivesBehindACardWaitsForItAndANameIsNeverCutThroughACharacter()
    {
        using var fixture = new WindowFixture();
        var file = fixture.NewFile("a.xlsx");
        var window = fixture.Show();
        window.RunCommand(SheetsCommandIds.About);
        window.Handover([file]);
        await Task.Delay(200, TestContext.Current.CancellationToken);
        Pump();
        Assert.Empty(fixture.Arrived);
        Click(Named<Button>(Card(window), "PART_Ok"));
        await WaitAsync(() => fixture.Arrived.Count == 1);

        IHandoverTarget target = window;
        var shown = target.ShownName(Path.Combine(fixture.Folder, string.Concat(Enumerable.Repeat("😀", MaxNameLength)) + ".xlsx"));
        Assert.True(shown.Length <= MaxNameLength + 1);
        Assert.DoesNotContain('�', new string([.. shown.EnumerateRunes().SelectMany(r => r.ToString())]));
    }

    [AvaloniaFact]
    public async Task OnlyOneFilePickerIsOpenAtATime()
    {
        using var fixture = new WindowFixture();
        var window = fixture.Show();
        var answer = new TaskCompletionSource<IReadOnlyList<string>>();
        var asked = 0;
        window.FilePicker = _ =>
        {
            asked++;
            return answer.Task;
        };
        var first = window.OpenFromDialogAsync();
        await window.OpenFromDialogAsync();
        Assert.Equal(1, asked);
        answer.SetResult([]);
        await first;
        await window.OpenFromDialogAsync();
        Assert.Equal(2, asked);
    }

    [AvaloniaFact]
    public void AClosedWindowOpensNothingAndGivesUpWhatItWasHanded()
    {
        using var fixture = new WindowFixture();
        var file = fixture.NewFile("a.xlsx");
        var window = fixture.Show();
        window.RunCommand(SheetsCommandIds.About);
        window.Close();
        Pump();
        Assert.True(window.IsClosing);
        Assert.False(window.QuitRequested);
        _ = window.OpenFilesAsync([file]);
        window.RunCommand(SheetsCommandIds.Settings);
        Assert.Empty(fixture.Arrived);
        window.OnHandover([file]);
        Assert.Equal([file], window.TakeUndelivered());
    }

    [AvaloniaFact]
    public async Task TheFilesOfALaterLaunchAreAnnouncedBeforeTheyOpen()
    {
        using var fixture = new WindowFixture();
        var file = fixture.NewFile("a.xlsx");
        var window = fixture.Show();
        var tabsAtArrival = new List<int>();
        window.HandoverArrived += () => tabsAtArrival.Add(window.Workspace.Tabs.Count);

        // As the pipe calls it.
        await Task.Run(() => window.OnHandover([file]), TestContext.Current.CancellationToken);
        await WaitAsync(() => window.Workspace.Tabs.Count == 1);
        Assert.Equal([0], tabsAtArrival);
    }

    // Cmd+Q on macOS ends the app through its lifetime, which closes the window for that reason; the host then makes no window for a file that still waits.
    [AvaloniaFact]
    public void AWindowTheEndOfTheAppClosesSaysSo()
    {
        using var lifetime = new ClassicDesktopStyleApplicationLifetime();
        FollowWindows(lifetime);
        using var fixture = new WindowFixture();
        var window = fixture.Show();
        var quits = 0;
        var host = new WindowHost(_ => throw new InvalidOperationException("no new window is made"), () => quits++, Avalonia.Threading.Dispatcher.UIThread);
        host.Adopt(window);
        Assert.False(window.QuitRequested);

        lifetime.Shutdown();
        Pump();

        Assert.False(window.IsVisible);
        Assert.True(window.QuitRequested);
        Assert.Equal(1, quits);
        Assert.Null(host.Current);
    }

    // The lifetime learns of the windows it closes when it starts the app, which a headless test does not let it do.
    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "SubscribeGlobalEvents")]
    private static extern void FollowWindows(ClassicDesktopStyleApplicationLifetime lifetime);

    [AvaloniaFact]
    public void ThePlacementOfTheWindowIsStoredWhenItCloses()
    {
        using var fixture = new WindowFixture();
        var window = fixture.Show();
        var placement = new WindowPlacement(100, 80, 1100, 700, false);
        window.Placement.NoteBounds(placement, Environment.TickCount64 + 100_000);
        window.Close();
        Pump();
        Assert.Equal(placement, new SettingsStore(fixture.SettingsFile).Load().WindowPlacement);

        var next = fixture.Show();
        Assert.Equal((1100, 700), (next.Width, next.Height));
    }

    // ---- key tips ----

    [AvaloniaFact]
    public void TheKeyTipsReachEveryTabFileTheSearchAndTheSideIndex()
    {
        using var fixture = new WindowFixture { KeyTips = true };
        var window = fixture.Show();
        PretendWorkbook(window);
        window.HideStart();
        Layout(window);

        TapAlt(window);
        Assert.True(window.Ribbon.ShowFieldCodes);
        Press(window, PhysicalKey.D);
        Assert.Equal(SheetsCommandCatalog.DataLetter, window.Ribbon.ActiveTab!.Letter);
        Press(window, PhysicalKey.Escape);
        Press(window, PhysicalKey.Escape);
        Assert.False(window.Ribbon.ShowFieldCodes);

        TapAlt(window);
        Press(window, PhysicalKey.Digit6);
        Assert.True(window.LeftIndex.IsVisualAncestorOf((Visual)window.FocusManager!.GetFocusedElement()!));

        TapAlt(window);
        Press(window, PhysicalKey.Q);
        Assert.True(window.Bar.Search.IsKeyboardFocusWithin);

        TapAlt(window);
        Press(window, PhysicalKey.S);
        Assert.True(window.IsStartShown);
    }

    [AvaloniaFact]
    public void TheKeyTipsExistEverywhereButOnTheMac()
    {
        using var fixture = new WindowFixture();
        Assert.Equal(!OperatingSystem.IsMacOS(), fixture.Show().HasKeyTips);
        fixture.KeyTips = false;
        var window = fixture.Show();
        window.HideStart();
        TapAlt(window);
        Assert.False(window.Ribbon.ShowFieldCodes);
    }

    private static void TapAlt(SheetsWindow window)
    {
        window.KeyPress(Key.LeftAlt, RawInputModifiers.Alt, PhysicalKey.AltLeft, null);
        window.KeyRelease(Key.LeftAlt, RawInputModifiers.None, PhysicalKey.AltLeft, null);
        Pump();
    }
}
