using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Raffica.Sheets.Commands;
using Raffica.Sheets.Editing;
using Raffica.Sheets.Platform.MacOS;
using Raffica.Sheets.Tests.Support;
using Raffica.SheetsApp.Tests.Grid;
using Raffica.Shell.Frame;
using Xunit;
using static Raffica.SheetsApp.Tests.WindowFixture;

namespace Raffica.SheetsApp.Tests.Editing;

/// <summary>Undo and redo of a window, and what tells that a file has changes.</summary>
public sealed class UndoTests
{
    private const string NothingToUndo = "There is nothing to undo.";
    private const string NothingToRedo = "There is nothing to redo.";
    private const string EntryOpen = "Finish the entry in the cell first.";

    // Two sheets with 200 numbers in column A; C1:C3 of the first one is an array.
    private static byte[] Values()
    {
        var rows = string.Concat(Enumerable.Range(1, 200).Select(i => string.Create(CultureInfo.InvariantCulture, $"<row r=\"{i}\"><c r=\"A{i}\"><v>{i}</v></c>{(i == 1 ? "<c r=\"C1\"><f t=\"array\" ref=\"C1:C3\">A1:A3</f><v>1</v></c>" : "")}</row>")));
        return new XlsxBuilder().Sheet(rows).Sheet("<row r=\"1\"><c r=\"A1\"><v>7</v></c></row>", name: "Other").Build();
    }

    private static async Task<EditedSheet> OpenAsync(WindowFixture fixture)
    {
        var sheet = await EditedSheet.OpenAsync(fixture, Values());
        await WaitAsync(() => sheet.Tab.Session.Scene(1) is { Sheet.IsComplete: true } && !sheet.Tab.IsReading);
        return sheet;
    }

    private static void Undo(EditedSheet sheet) => sheet.Press(PhysicalKey.Z, sheet.Command);

    // On macOS it is Shift+Cmd+Z.
    private static void Redo(EditedSheet sheet)
    {
        if (sheet.Cells.MacOsKeys)
        {
            sheet.Press(PhysicalKey.Z, sheet.Command | RawInputModifiers.Shift);
        }
        else
        {
            sheet.Press(PhysicalKey.Y, sheet.Command);
        }
    }

    private static async Task EnterAsync(EditedSheet sheet, string cell, string text)
    {
        sheet.GoTo(cell);
        sheet.Type(text);
        sheet.Press(PhysicalKey.Enter);
        await sheet.SettleAsync();
    }

    private static string? ReasonOf(EditedSheet sheet, string id) => CommandOf(sheet, id).CurrentDisabledReason;

    private static CommandDefinition CommandOf(EditedSheet sheet, string id) =>
        sheet.Window.Ribbon.Definition!.Tabs.SelectMany(t => t.Groups).SelectMany(g => g.Commands).Single(c => c.Id == id);

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UndoGoesToWhatItChanged(bool isMac)
    {
        using var fixture = new WindowFixture(isMac);
        var sheet = await OpenAsync(fixture);
        Assert.Equal((NothingToUndo, NothingToRedo), (ReasonOf(sheet, SheetsCommandIds.Undo), ReasonOf(sheet, SheetsCommandIds.Redo)));
        await EnterAsync(sheet, "A150", "1500");
        sheet.GoTo("B2:B4");
        sheet.Type("x");
        sheet.Press(PhysicalKey.Enter, sheet.Command);
        await sheet.SettleAsync();
        sheet.Tab.ShowSheet(1);
        Pump();
        Assert.Equal((null, NothingToRedo), (ReasonOf(sheet, SheetsCommandIds.Undo), ReasonOf(sheet, SheetsCommandIds.Redo)));

        // To the sheet, and every cell of the change is selected.
        Undo(sheet);
        await sheet.SettleAsync();
        Assert.Equal((0, SheetKit.Range("B2:B4"), string.Empty), (sheet.Tab.ActiveSheet, sheet.Cells.Position.Selection.Primary, sheet.Value("B3")));
        Assert.Contains("B2", sheet.Cells.Announcer.Last, StringComparison.Ordinal);

        // One that is out of view is brought into it, and its value of now is said.
        Undo(sheet);
        await sheet.SettleAsync();
        Assert.Equal((SheetKit.Range("A150"), "150"), (sheet.Cells.Position.Selection.Primary, sheet.Value("A150")));
        sheet.Window.CaptureRenderedFrame()?.Dispose();
        Assert.Equal("150", sheet.Drawn("A150"));
        Assert.Contains("A150, 150", sheet.Cells.Announcer.Last, StringComparison.Ordinal);
        Assert.Equal((NothingToUndo, null), (ReasonOf(sheet, SheetsCommandIds.Undo), ReasonOf(sheet, SheetsCommandIds.Redo)));

        sheet.GoTo("A1");
        Redo(sheet);
        await sheet.SettleAsync();
        Assert.Equal((SheetKit.Range("A150"), "1500"), (sheet.Cells.Position.Selection.Primary, sheet.Value("A150")));
        Redo(sheet);
        await sheet.SettleAsync();
        Assert.Equal((SheetKit.Range("B2:B4"), "x", true), (sheet.Cells.Position.Selection.Primary, sheet.Value("B4"), sheet.Cells.IsFocused));
        Assert.Equal((null, NothingToRedo), (ReasonOf(sheet, SheetsCommandIds.Undo), ReasonOf(sheet, SheetsCommandIds.Redo)));
    }

    // The worker is behind: what was pressed is done in its order, each goes where it changed something, and nobody waits.
    [AvaloniaFact]
    public async Task UndoTakesBackWhatIsStillOnItsWay()
    {
        using var fixture = new WindowFixture();
        var sheet = await OpenAsync(fixture);
        await EnterAsync(sheet, "A5", "50");
        using var gate = new ManualResetEventSlim();
        _ = sheet.HoldWorker(gate);
        sheet.GoTo("A9");
        sheet.Type("90");
        sheet.Press(PhysicalKey.Enter);
        Undo(sheet);
        Undo(sheet);
        Redo(sheet);
        Assert.Equal((SheetKit.Range("A10"), "50", 1L), (sheet.Cells.Position.Selection.Primary, sheet.Value("A5"), sheet.Tab.Session.Status.State));
        gate.Set();
        await sheet.SettleAsync();
        Assert.Equal((SheetKit.Range("A5"), "50", "9", 1L), (sheet.Cells.Position.Selection.Primary, sheet.Value("A5"), sheet.Value("A9"), sheet.Tab.Session.Status.State));
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AKeyThatIsHeldGoesOnUndoing(bool isMac)
    {
        using var fixture = new WindowFixture(isMac);
        var sheet = await OpenAsync(fixture);
        foreach (var cell in new[] { "A2", "A3", "A4" })
        {
            await EnterAsync(sheet, cell, "0");
        }

        for (var i = 0; i < 5; i++)
        {
            sheet.Window.KeyPressQwerty(PhysicalKey.Z, sheet.Command);
        }

        sheet.Window.KeyReleaseQwerty(PhysicalKey.Z, sheet.Command);
        await sheet.SettleAsync();
        Assert.Equal(("2", "3", "4", 0L), (sheet.Value("A2"), sheet.Value("A3"), sheet.Value("A4"), sheet.Tab.Session.Status.State));
        Assert.Equal(SheetKit.Range("A2"), sheet.Cells.Position.Selection.Primary);
    }

    [AvaloniaTheory]
    [InlineData("arrow")]
    [InlineData("typing")]
    [InlineData("sheet")]
    public async Task ALateUndoLeavesTheUserWhereHeIs(string deed)
    {
        using var fixture = new WindowFixture();
        var sheet = await OpenAsync(fixture);
        await EnterAsync(sheet, "A5", "50");
        sheet.GoTo("B20");
        using var gate = new ManualResetEventSlim();
        _ = sheet.HoldWorker(gate);
        Undo(sheet);
        switch (deed)
        {
            case "arrow":
                sheet.Press(PhysicalKey.ArrowDown);
                break;
            case "typing":
                sheet.Type("w");
                break;
            default:
                sheet.Tab.ShowSheet(1);
                break;
        }

        var before = (sheet.Tab.ActiveSheet, sheet.Cells.Position.Selection, sheet.Entry);
        gate.Set();
        await sheet.SettleAsync();
        Assert.Equal(before, (sheet.Tab.ActiveSheet, sheet.Cells.Position.Selection, sheet.Entry));
        Assert.Equal(0L, sheet.Tab.Session.Status.State);
    }

    // Whoever undoes at once means what he typed, and not the change before it.
    [AvaloniaFact]
    public async Task UndoOfARefusedEntryTakesBackNothingElse()
    {
        using var fixture = new WindowFixture();
        var sheet = await OpenAsync(fixture);
        await EnterAsync(sheet, "A5", "50");
        using var gate = new ManualResetEventSlim();
        _ = sheet.HoldWorker(gate);
        sheet.GoTo("C2");
        sheet.Type("1");
        sheet.Press(PhysicalKey.Enter);
        Undo(sheet);
        gate.Set();
        await sheet.SettleAsync();
        Assert.Equal(("50", 1L), (sheet.Value("A5"), sheet.Tab.Session.Status.State));

        // The next one has nothing in front of it.
        sheet.Press(PhysicalKey.Escape);
        sheet.GoTo("B1");
        Undo(sheet);
        await sheet.SettleAsync();
        Assert.Equal(("5", 0L), (sheet.Value("A5"), sheet.Tab.Session.Status.State));
    }

    // Two undos after a refused entry: the second one is for the change before it.
    [AvaloniaFact]
    public async Task ASecondUndoGoesOnBehindARefusedEntry()
    {
        using var fixture = new WindowFixture();
        var sheet = await OpenAsync(fixture);
        await EnterAsync(sheet, "A5", "50");
        using var gate = new ManualResetEventSlim();
        _ = sheet.HoldWorker(gate);
        sheet.GoTo("C2");
        sheet.Type("1");
        sheet.Press(PhysicalKey.Enter);
        Undo(sheet);
        Undo(sheet);
        gate.Set();
        await sheet.SettleAsync();
        Assert.Equal(("5", 0L), (sheet.Value("A5"), sheet.Tab.Session.Status.State));
    }

    [AvaloniaFact]
    public async Task UndoneToTheSavedStateIsClean()
    {
        using var fixture = new WindowFixture();
        var sheet = await OpenAsync(fixture);
        var told = new List<bool>();
        sheet.Tab.DirtyChanged += () => told.Add(sheet.Tab.IsDirty);
        Assert.Equal((false, false), (sheet.Tab.IsDirty, sheet.Tab.Chip.IsDirty));
        await EnterAsync(sheet, "A5", "50");
        Assert.Equal((true, true), (sheet.Tab.IsDirty, sheet.Tab.Chip.IsDirty));
        await EnterAsync(sheet, "A6", "60");
        Undo(sheet);
        await sheet.SettleAsync();
        Assert.Equal((true, true), (sheet.Tab.IsDirty, sheet.Tab.Chip.IsDirty));
        Undo(sheet);
        await sheet.SettleAsync();
        Assert.Equal((false, false), (sheet.Tab.IsDirty, sheet.Tab.Chip.IsDirty));
        Redo(sheet);
        await sheet.SettleAsync();
        Assert.Equal((true, true), (sheet.Tab.IsDirty, sheet.Tab.Chip.IsDirty));
        Undo(sheet);
        await sheet.SettleAsync();

        // Another change than the one taken back.
        await EnterAsync(sheet, "A7", "70");
        Assert.Equal([true, false, true, false, true], told);
        Assert.Equal((null, NothingToRedo), (ReasonOf(sheet, SheetsCommandIds.Undo), ReasonOf(sheet, SheetsCommandIds.Redo)));
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnOpenEntryKeepsCtrlZ(bool isMac)
    {
        using var fixture = new WindowFixture(isMac);
        var sheet = await OpenAsync(fixture);
        await EnterAsync(sheet, "A5", "50");
        sheet.GoTo("B2");
        sheet.Type("abc");
        foreach (var box in new[] { sheet.Box, sheet.Bar })
        {
            box.Focus();
            Pump();
            sheet.Type("d");
            var typed = box.Text;
            Undo(sheet);
            Assert.NotEqual(typed, box.Text);
            Redo(sheet);
            Assert.Equal((typed, typed), (sheet.Box.Text, sheet.Bar.Text));
            Assert.Equal((EntryOpen, EntryOpen), (ReasonOf(sheet, SheetsCommandIds.Undo), ReasonOf(sheet, SheetsCommandIds.Redo)));
        }

        // The menu bar of a Mac has the key first. It does the same.
        var menu = (ISheetsMenuWindow)sheet.Window;
        var before = sheet.Bar.Text;
        Assert.True(menu.CanRun(SheetsCommandIds.Undo) && menu.CanRun(SheetsCommandIds.Redo));
        menu.RunCommand(SheetsCommandIds.Undo);
        Assert.NotEqual(before, sheet.Bar.Text);
        menu.RunCommand(SheetsCommandIds.Redo);
        Assert.Equal(before, sheet.Bar.Text);
        await sheet.SettleAsync();
        Assert.Equal("50", sheet.Value("A5"));

        // What is shown of the commands follows, soon after the key.
        var button = sheet.Window.Bar.QuickAccess.GetVisualDescendants().OfType<Button>().ElementAt(1);
        Assert.False(button.IsEffectivelyEnabled);
        sheet.Press(PhysicalKey.Escape);
        Layout(sheet.Window);
        Assert.True(button.IsEffectivelyEnabled);
        Undo(sheet);
        await sheet.SettleAsync();
        Assert.Equal("5", sheet.Value("A5"));
    }

    // The choices of a text file read it again, which would forget what is on its way.
    [AvaloniaFact]
    public async Task AnUndoOnItsWayTurnsOffTheChoicesOfATextFile()
    {
        using var fixture = new WindowFixture();
        var sheet = await EditedSheet.OpenTextAsync(fixture);
        await EnterAsync(sheet, "A1", "x");
        using var gate = new ManualResetEventSlim();
        _ = sheet.HoldWorker(gate);
        Undo(sheet);
        Assert.True(sheet.Tab.Entries.HasAny);
        Assert.NotNull(sheet.Tab.Choices!.ReasonOf(SheetsCommandIds.CsvSeparator));

        // Whoever needs everything in the workbook waits for it too.
        var committing = sheet.Window.CommitEntryAsync(EntryEnd.Stay);
        Pump();
        Assert.False(committing.IsCompleted);
        gate.Set();
        Assert.True(await committing);
        Assert.Equal((0L, false), (sheet.Tab.Session.Status.State, sheet.Tab.Entries.HasAny));
        await sheet.SettleAsync();
        Assert.NotNull(sheet.Tab.Choices!.ReasonOf(SheetsCommandIds.CsvSeparator));
    }

    [AvaloniaFact]
    public async Task QuickAccessHasSaveUndoAndRedo()
    {
        using var fixture = new WindowFixture { KeyTips = true };
        var sheet = await OpenAsync(fixture);
        var bar = sheet.Window.Bar;
        Layout(sheet.Window);
        Assert.True(bar.ShowQuickAccess);
        Assert.Equal([SheetsCommandIds.Save, SheetsCommandIds.Undo, SheetsCommandIds.Redo], bar.QuickAccess.Commands.Select(c => c.Id));
        var buttons = bar.QuickAccess.GetVisualDescendants().OfType<Button>().ToList();
        var inset = TitleBar.EffectiveInset(bar.LeadingInset, sheet.Window.WindowState, OperatingSystem.IsMacOS());
        Assert.Equal(
            [TitleBarMetrics.SaveX + inset, TitleBarMetrics.UndoX + inset, TitleBarMetrics.RedoX + inset],
            buttons.Select(b => b.TranslatePoint(default, bar)!.Value.X));
        Assert.Equal([false, false, false], buttons.Select(b => b.IsEffectivelyEnabled));
        Assert.Equal("Raffica Sheets cannot save workbooks yet.", ReasonOf(sheet, SheetsCommandIds.Save));

        await EnterAsync(sheet, "A5", "50");
        Layout(sheet.Window);
        Assert.Equal([false, true, false], buttons.Select(b => b.IsEffectivelyEnabled));

        // Its key tips are 1 to 3, and one that is off does nothing.
        foreach (var (key, value) in new[] { (PhysicalKey.Digit1, "50"), (PhysicalKey.Digit2, "5"), (PhysicalKey.Digit3, "50") })
        {
            TapAlt(sheet.Window);
            Assert.Equal(["1", "2", "3"], buttons.Select(b => FieldCodeBadge.GetCode(b)));
            sheet.Press(key);
            sheet.Press(PhysicalKey.Escape);
            await sheet.SettleAsync();
            Assert.Equal((key, value), (key, sheet.Value("A5")));
        }

        // A click gives the keyboard back to the cells.
        Assert.True(buttons[1].Focus());
        buttons[1].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Pump();
        await sheet.SettleAsync();
        Assert.Equal(("5", true), (sheet.Value("A5"), sheet.Cells.IsFocused));

        // Start has no document to act on.
        sheet.Window.ShowStart();
        Layout(sheet.Window);
        Assert.False(bar.ShowQuickAccess);
    }
}
