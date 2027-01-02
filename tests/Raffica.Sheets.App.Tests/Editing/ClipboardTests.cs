using System.Globalization;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Raffica.Sheets;
using Raffica.Sheets.Bars;
using Raffica.Sheets.Commands;
using Raffica.Sheets.Csv;
using Raffica.Sheets.Editing;
using Raffica.Sheets.Editing.Clipboard;
using Raffica.Sheets.Model;
using Raffica.Sheets.Platform.MacOS;
using Raffica.Sheets.Tests.Support;
using Raffica.SheetsApp.Tests.Grid;
using Xunit;
using static Raffica.SheetsApp.Tests.WindowFixture;

namespace Raffica.SheetsApp.Tests.Editing;

/// <summary>Cut, copy and paste, from the key to the workbook.</summary>
public sealed class ClipboardTests
{
    private const string NotCopied = "The cells could not be copied to the clipboard.";
    private const string CopyMissing = "The cells were not copied, so nothing was pasted.";
    private const string NotRead = "The clipboard could not be read.";
    private const string NotMoved = "The cells were copied and not moved.";
    private const string OnlyText = "The clipboard has only text, without formulas and formats.";
    private const string PastedAsText = "Only the text of the cells was pasted.";

    // A1:A3 are 1 to 3, B1:B3 double them, C1 is a text, and F1 adds up column A. The second sheet has a 7 in A1.
    private static byte[] Values(string after = "") => new XlsxBuilder()
        .Sheet(
            "<row r=\"1\"><c r=\"A1\"><v>1</v></c><c r=\"B1\"><f>A1*2</f><v>2</v></c><c r=\"C1\" t=\"s\"><v>0</v></c><c r=\"F1\"><f>SUM(A1:A3)</f><v>6</v></c></row>"
            + "<row r=\"2\"><c r=\"A2\"><v>2</v></c><c r=\"B2\"><f>A2*2</f><v>4</v></c></row><row r=\"3\"><c r=\"A3\"><v>3</v></c><c r=\"B3\"><f>A3*2</f><v>6</v></c></row>",
            after: after)
        .Sheet("<row r=\"1\"><c r=\"A1\"><v>7</v></c></row>", name: "Other").SharedStrings("word").Build();

    private static async Task<(EditedSheet Sheet, FakeClipboard Clipboard)> OpenAsync(WindowFixture fixture, byte[]? content = null)
    {
        var clipboard = new FakeClipboard();
        fixture.BeforeShow += window => window.OpenClipboard = () => clipboard;
        var sheet = await EditedSheet.OpenAsync(fixture, content ?? Values());
        await WaitAsync(() => sheet.Tab.Session.HasReadAll && !sheet.Tab.IsReading);
        return (sheet, clipboard);
    }

    private static async Task<EditedSheet> OpenAnotherAsync(WindowFixture fixture, EditedSheet sheet, byte[]? content = null)
    {
        await sheet.Window.OpenFilesAsync([fixture.NewFile("b.xlsx", content ?? Values())]);
        var other = new EditedSheet(sheet.Window, sheet.Window.Workspace.Active!);
        EditedSheet.SetKeys(other.Tab, fixture.IsMac);
        await WaitAsync(() => other.Tab.Session.HasReadAll && !other.Tab.IsReading && other.Cells.IsFocused);
        return other;
    }

    private static void Copy(EditedSheet sheet, string range, PhysicalKey key = PhysicalKey.C)
    {
        sheet.GoTo(range);
        sheet.Press(key, sheet.Command);
    }

    private static void Cut(EditedSheet sheet, string range) => Copy(sheet, range, PhysicalKey.X);

    private static void Paste(EditedSheet sheet, string cell) => Copy(sheet, cell, PhysicalKey.V);

    private static void Run(EditedSheet sheet, string id, string? value = null)
    {
        sheet.Window.RunCommand(id, value);
        Pump();
    }

    private static async Task EnterAsync(EditedSheet sheet, string cell, string text)
    {
        sheet.GoTo(cell);
        sheet.Type(text);
        sheet.Press(PhysicalKey.Enter);
        await sheet.SettleAsync();
    }

    /// <summary>Ends when the clipboard has what was copied, or it was said that it has not.</summary>
    private static async Task CopiedAsync(EditedSheet sheet)
    {
        await WaitAsync(() => sheet.Window.Clips?.IsBusy == false);
        await sheet.SettleAsync();
    }

    private static string? Message(EditedSheet sheet) => sheet.Window.Status.Message;

    private static string? ReasonOf(EditedSheet sheet, string id) =>
        sheet.Window.Ribbon.Definition!.Tabs.SelectMany(t => t.Groups).SelectMany(g => g.Commands).Single(c => c.Id == id).CurrentDisabledReason;

    private static string? FormulaAt(EditedSheet sheet, string cell, int index = 0)
    {
        var (scene, at) = (sheet.Tab.Session.Scene(Nth(index))!, SheetKit.Cell(cell));
        return scene.Formulas.TextAt(scene.Sheet.Cells.Formula(at.Row, at.Col), at);
    }

    private static double Number(EditedSheet sheet, string cell, int index = 0) =>
        sheet.Tab.Session.Scene(Nth(index))!.Sheet.Cells.Get(SheetKit.Cell(cell).Row, SheetKit.Cell(cell).Col).Number;

    [AvaloniaFact]
    public async Task ACopyIsPastedWithItsFormulas()
    {
        using var fixture = new WindowFixture();
        var (sheet, clipboard) = await OpenAsync(fixture);

        Copy(sheet, "A1:C1");
        await CopiedAsync(sheet);
        Assert.Equal("1\t2\tword\r\n", clipboard.Content.Text);
        Assert.NotNull(clipboard.Content.Cells);
        Paste(sheet, "A5");
        await sheet.SettleAsync();

        Assert.Equal(("1", "2", "word", "A5*2"), (sheet.Value("A5"), sheet.Value("B5"), sheet.Value("C5"), FormulaAt(sheet, "B5")));
        Assert.Equal((SheetKit.Range("A5:C5"), null), (sheet.Cells.Position.Selection.Primary, Message(sheet)));

        // One step, and back.
        sheet.Press(PhysicalKey.Z, sheet.Command);
        await sheet.SettleAsync();
        Assert.Equal((CellKind.Empty, CellKind.Empty), (sheet.Kind("A5"), sheet.Kind("C5")));
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CopyChangeThenPasteGivesWhatWasCopied(bool isSameTurn)
    {
        using var fixture = new WindowFixture();
        var (sheet, _) = await OpenAsync(fixture);
        using var gate = new ManualResetEventSlim(!isSameTurn);
        _ = sheet.HoldWorker(gate);

        Copy(sheet, "A1:B1");
        if (!isSameTurn)
        {
            await CopiedAsync(sheet);
        }

        sheet.GoTo("A1");
        sheet.Type("50");
        sheet.Press(PhysicalKey.Enter);
        if (!isSameTurn)
        {
            await sheet.SettleAsync();
        }

        Paste(sheet, "A6");
        gate.Set();
        await CopiedAsync(sheet);

        Assert.Equal(("50", "1", "2"), (sheet.Value("A1"), sheet.Value("A6"), sheet.Value("B6")));
        Assert.Equal("A6*2", FormulaAt(sheet, "B6"));
    }

    [AvaloniaFact]
    public async Task ACutMovesAndItsReferencesFollow()
    {
        using var fixture = new WindowFixture();
        var (sheet, _) = await OpenAsync(fixture);

        Cut(sheet, "A1:A3");
        await CopiedAsync(sheet);

        // Nothing goes before it is pasted.
        Assert.Equal(("1", false), (sheet.Value("A1"), sheet.Tab.Session.Status.CanUndo));
        Paste(sheet, "D5");
        await sheet.SettleAsync();

        Assert.Equal((CellKind.Empty, "1", "3"), (sheet.Kind("A1"), sheet.Value("D5"), sheet.Value("D7")));
        Assert.Equal(("SUM(D5:D7)", "D5*2", "6"), (FormulaAt(sheet, "F1"), FormulaAt(sheet, "B1"), sheet.Value("F1")));
        Assert.Equal((SheetKit.Range("D5:D7"), null), (sheet.Cells.Position.Selection.Primary, Message(sheet)));

        // What was cut is somewhere else now: once more it is a copy.
        Paste(sheet, "H1");
        await sheet.SettleAsync();
        Assert.Equal(("1", "1", null), (sheet.Value("D5"), sheet.Value("H1"), Message(sheet)));
        sheet.Press(PhysicalKey.Z, sheet.Command);
        sheet.Press(PhysicalKey.Z, sheet.Command);
        await sheet.SettleAsync();
        Assert.Equal(("1", "SUM(A1:A3)"), (sheet.Value("A1"), FormulaAt(sheet, "F1")));
    }

    [AvaloniaFact]
    public async Task ACutGoesToAnotherSheetOfTheWorkbook()
    {
        using var fixture = new WindowFixture();
        var (sheet, _) = await OpenAsync(fixture);

        Cut(sheet, "A1:A3");
        sheet.Tab.ShowSheet(Nth(1));
        Paste(sheet, "B2");
        await CopiedAsync(sheet);

        Assert.Equal((7, 1, 3), (Number(sheet, "A1", 1), Number(sheet, "B2", 1), Number(sheet, "B4", 1)));
        Assert.Equal("SUM(Other!B2:B4)", FormulaAt(sheet, "F1"));
    }

    [AvaloniaFact]
    public async Task ACutIntoAnotherWorkbookLeavesTheSource()
    {
        using var fixture = new WindowFixture();
        var (sheet, _) = await OpenAsync(fixture);
        var other = await OpenAnotherAsync(fixture, sheet);
        sheet.Window.Workspace.Select(sheet.Tab);
        Layout(sheet.Window);

        Cut(sheet, "A1:B1");
        await CopiedAsync(sheet);
        sheet.Window.Workspace.Select(other.Tab);
        Layout(sheet.Window);
        Paste(other, "A8");
        await other.SettleAsync();

        Assert.Equal(("1", "A8*2", NotMoved), (other.Value("A8"), FormulaAt(other, "B8"), Message(other)));
        Assert.Equal((1, "A1*2", false), (Number(sheet, "A1"), FormulaAt(sheet, "B1"), sheet.Tab.Session.Status.CanUndo));
    }

    // The clipboard of the system has nothing of a move, so a cut that something came between is a copy.
    [AvaloniaFact]
    public async Task ACutThatIsNoMoveAnyMoreLeavesItsCells()
    {
        using var fixture = new WindowFixture();
        var (sheet, _) = await OpenAsync(fixture);

        Cut(sheet, "A1");
        await CopiedAsync(sheet);
        await EnterAsync(sheet, "H9", "x");
        Paste(sheet, "H1");
        await sheet.SettleAsync();
        Assert.Equal(("1", "1", NotMoved), (sheet.Value("A1"), sheet.Value("H1"), Message(sheet)));

        // Only its values.
        Cut(sheet, "B1");
        await CopiedAsync(sheet);
        sheet.GoTo("H2");
        Run(sheet, SheetsCommandIds.PasteSpecial, "values");
        await sheet.SettleAsync();
        Assert.Equal(("A1*2", "2", null, NotMoved), (FormulaAt(sheet, "B1"), sheet.Value("H2"), FormulaAt(sheet, "H2"), Message(sheet)));

        // After Esc it was meant so.
        Cut(sheet, "A2");
        await CopiedAsync(sheet);
        sheet.Press(PhysicalKey.Escape);
        Paste(sheet, "H3");
        await sheet.SettleAsync();
        Assert.Equal(("2", "2", null), (sheet.Value("A2"), sheet.Value("H3"), Message(sheet)));
    }

    [AvaloniaFact]
    public async Task CopyWaitsForTheResults()
    {
        using var fixture = new WindowFixture();
        var (sheet, clipboard) = await OpenAsync(fixture);
        await sheet.Tab.Session.SetManualAsync(true);
        await EnterAsync(sheet, "A1", "100");
        Assert.Equal("6", sheet.Value("F1"));

        Copy(sheet, "F1");
        await CopiedAsync(sheet);
        Assert.Equal(("105\r\n", "105"), (clipboard.Content.Text, sheet.Value("F1")));

        // Behind an entry that the worker has not made yet.
        await sheet.Tab.Session.SetManualAsync(false);
        using var gate = new ManualResetEventSlim();
        _ = sheet.HoldWorker(gate);
        sheet.GoTo("A1");
        sheet.Type("200");
        sheet.Press(PhysicalKey.Enter);
        Copy(sheet, "F1");
        Assert.Equal(1, clipboard.Writes);
        gate.Set();
        await CopiedAsync(sheet);
        Assert.Equal((2, "205\r\n"), (clipboard.Writes, clipboard.Content.Text));
    }

    [AvaloniaFact]
    public async Task AClaimedSourceWithOtherBytesIsNotTrusted()
    {
        using var fixture = new WindowFixture();
        var (sheet, clipboard) = await OpenAsync(fixture);
        Copy(sheet, "A2:B2");
        await CopiedAsync(sheet);
        var others = clipboard.Content;
        Cut(sheet, "A1:B1");
        await CopiedAsync(sheet);

        // The id of the cut, with bytes that are not its own: they are pasted, and nothing is cut.
        clipboard.Content = clipboard.Content with { Cells = others.Cells };
        Paste(sheet, "A8");
        await sheet.SettleAsync();
        Assert.Equal(("1", "2", "A8*2"), (sheet.Value("A1"), sheet.Value("A8"), FormulaAt(sheet, "B8")));

        // A text that takes the place of the cells of a text-only copy is a text.
        clipboard.Content = new ClipContent("=1+1\tx", null, clipboard.Content.Id);
        Cut(sheet, "A3");
        await CopiedAsync(sheet);
        clipboard.Content = new ClipContent("5", null, clipboard.Content.Id);
        Paste(sheet, "A9");
        await sheet.SettleAsync();
        Assert.Equal(("3", "5"), (sheet.Value("A3"), sheet.Value("A9")));
    }

    [AvaloniaTheory]
    [InlineData(-1)]
    [InlineData(20)]
    [InlineData(0)]
    public async Task ADamagedFragmentPastesAsText(int length)
    {
        using var fixture = new WindowFixture();
        var (sheet, clipboard) = await OpenAsync(fixture);
        Copy(sheet, "A1:B1");
        await CopiedAsync(sheet);

        var cells = clipboard.Content.Cells!;
        clipboard.Content = clipboard.Content with { Cells = length < 0 ? [.. cells, 0] : cells[..length] };
        Paste(sheet, "A8");
        await sheet.SettleAsync();

        Assert.Equal(("1", "2", null, PastedAsText), (sheet.Value("A8"), sheet.Value("B8"), FormulaAt(sheet, "B8"), Message(sheet)));
    }

    [AvaloniaFact]
    public async Task AFailingClipboardSaysSoAndChangesNothing()
    {
        using var fixture = new WindowFixture();
        var (sheet, clipboard) = await OpenAsync(fixture);
        clipboard.IsBroken = true;
        var gate = new TaskCompletionSource();
        clipboard.Gate = gate.Task;

        Cut(sheet, "A1:A3");
        Assert.Equal((SheetKit.Range("A1:A3"), null), (sheet.Cells.Copied, Message(sheet)));
        gate.SetResult();
        await CopiedAsync(sheet);
        Assert.Equal((NotCopied, null, "1"), (Message(sheet), sheet.Cells.Copied, sheet.Value("A1")));

        Paste(sheet, "D5");
        await sheet.SettleAsync();
        Assert.Equal((NotRead, CellKind.Empty, "1", false), (Message(sheet), sheet.Kind("D5"), sheet.Value("A1"), sheet.Tab.Session.Status.CanUndo));

        // A paste that came before the word of the cut.
        gate = new TaskCompletionSource();
        clipboard.Gate = gate.Task;
        Cut(sheet, "A1:A3");
        Paste(sheet, "D5");
        gate.SetResult();
        await CopiedAsync(sheet);
        Assert.Equal((CopyMissing, CellKind.Empty, "1", false), (Message(sheet), sheet.Kind("D5"), sheet.Value("A1"), sheet.Tab.Session.Status.CanUndo));

        clipboard.IsBroken = false;
        Paste(sheet, "D5");
        await sheet.SettleAsync();
        Assert.Equal("There is nothing on the clipboard that can be pasted here.", Message(sheet));
    }

    [AvaloniaTheory]
    [InlineData("\r\n", "\r\n")]
    [InlineData("\n", "\n")]
    [InlineData("\r", "")]
    public async Task TextFromExcelKeepsRowsTabsAndLineBreaks(string newLine, string end)
    {
        using var fixture = new WindowFixture();
        var (sheet, clipboard) = await OpenAsync(fixture);
        clipboard.Content = new ClipContent($"plain\t\"with\ttab\"\t50%{newLine}\"two\nlines\"\tsay \"hi\"\t{newLine}\t=A1+1\t1.5{end}", null, null);

        Paste(sheet, "A5");
        await sheet.SettleAsync();

        Assert.Equal(("plain", "with\ttab", "0.5"), (sheet.Value("A5"), sheet.Value("B5"), sheet.Value("C5")));
        Assert.Equal(("two\nlines", "say \"hi\"", CellKind.Empty), (sheet.Value("A6"), sheet.Value("B6"), sheet.Kind("C6")));
        Assert.Equal((CellKind.Empty, "2", "1.5", CellKind.Empty), (sheet.Kind("A7"), sheet.Value("B7"), sheet.Value("C7"), sheet.Kind("A8")));
        Assert.Equal((SheetKit.Range("A5:C7"), null), (sheet.Cells.Position.Selection.Primary, Message(sheet)));
    }

    [AvaloniaTheory]
    [InlineData("values", "2", null, null)]
    [InlineData("formulas", "10", "A9*2", null)]
    [InlineData("formats", "", null, "There is nothing to change here.")]
    [InlineData("transposed", "0", "B8*2", null)]
    public async Task APartIsPastedFromTheList(string what, string value, string? formula, string? note)
    {
        using var fixture = new WindowFixture();
        var (sheet, clipboard) = await OpenAsync(fixture);
        await EnterAsync(sheet, "A9", "5");
        Copy(sheet, "B1");
        await CopiedAsync(sheet);

        sheet.GoTo("B9");
        Run(sheet, SheetsCommandIds.PasteSpecial, what);
        await sheet.SettleAsync();
        Assert.Equal((value, formula, note), (sheet.Value("B9"), FormulaAt(sheet, "B9"), Message(sheet)));

        // Of a text there are only values.
        clipboard.Content = new ClipContent("4", null, null);
        sheet.GoTo("D9");
        Run(sheet, SheetsCommandIds.PasteSpecial, what);
        await sheet.SettleAsync();
        Assert.Equal(what == "values" ? ("4", null) : (string.Empty, OnlyText), (sheet.Value("D9"), Message(sheet)));
    }

    // It is about the cells that were selected when the key was pressed.
    [AvaloniaFact]
    public async Task APasteGoesToTheCellsThatWereSelected()
    {
        using var fixture = new WindowFixture();
        var (sheet, clipboard) = await OpenAsync(fixture);
        var other = await OpenAnotherAsync(fixture, sheet);
        sheet.Window.Workspace.Select(sheet.Tab);
        Layout(sheet.Window);
        using var gate = new ManualResetEventSlim();
        _ = sheet.HoldWorker(gate);

        Copy(sheet, "A1:A3");
        sheet.GoTo("H1");
        sheet.Press(PhysicalKey.V, sheet.Command);
        sheet.GoTo("K5");
        sheet.Tab.ShowSheet(Nth(1));
        sheet.Window.Workspace.Select(other.Tab);
        Layout(sheet.Window);
        Assert.Equal((0, 0), (clipboard.Writes, clipboard.Reads));
        gate.Set();
        await CopiedAsync(sheet);

        Assert.Equal((1, 3, 7), (Number(sheet, "H1"), Number(sheet, "H3"), Number(sheet, "A1", 1)));
        Assert.Equal((SheetKit.Range("K5"), Nth(1)), (sheet.Tab.Session.Scene(Nth(0)) is null ? default : PositionOf(sheet, 0), sheet.Tab.ActiveSheet));
        Assert.False(other.Tab.Session.Status.CanUndo);

        static CellRange PositionOf(EditedSheet sheet, int index)
        {
            sheet.Tab.ShowSheet(Nth(index));
            var range = sheet.Cells.Position.Selection.Primary;
            sheet.Tab.ShowSheet(Nth(1));
            return range;
        }
    }

    // What is typed while a paste waits comes behind it, and the undo of it before that of the paste.
    [AvaloniaFact]
    public async Task WhatIsTypedBehindAPasteStaysBehindIt()
    {
        using var fixture = new WindowFixture();
        var (sheet, clipboard) = await OpenAsync(fixture);
        var gate = new TaskCompletionSource();
        clipboard.Content = new ClipContent("10\t11", null, null);
        clipboard.Gate = gate.Task;

        Paste(sheet, "A8");
        sheet.GoTo("B8");
        sheet.Type("99");
        sheet.Press(PhysicalKey.Enter);
        Copy(sheet, "A8:B8");
        Paste(sheet, "A9");
        Assert.True(sheet.Tab.Entries.HasAny);
        gate.SetResult();
        await CopiedAsync(sheet);

        Assert.Equal(("10", "99", "10", "99"), (sheet.Value("A8"), sheet.Value("B8"), sheet.Value("A9"), sheet.Value("B9")));
        sheet.Press(PhysicalKey.Z, sheet.Command);
        sheet.Press(PhysicalKey.Z, sheet.Command);
        await sheet.SettleAsync();
        Assert.Equal(("11", CellKind.Empty), (sheet.Value("B8"), sheet.Kind("A9")));
    }

    [AvaloniaFact]
    public async Task ACopyOutlivesItsFile()
    {
        using var fixture = new WindowFixture();
        var (sheet, _) = await OpenAsync(fixture);
        var other = await OpenAnotherAsync(fixture, sheet);
        sheet.Window.Workspace.Select(sheet.Tab);
        Layout(sheet.Window);
        Cut(sheet, "A1:B1");
        await CopiedAsync(sheet);

        Run(sheet, SheetsCommandIds.CloseTab);
        Layout(sheet.Window);
        Assert.Same(other.Tab, sheet.Window.Workspace.Active);
        Paste(other, "A8");
        await other.SettleAsync();
        Assert.Equal(("1", "A8*2"), (other.Value("A8"), FormulaAt(other, "B8")));
    }

    [AvaloniaFact]
    public async Task ACopyThatDidNotArriveIsNotPasted()
    {
        using var fixture = new WindowFixture();
        var (sheet, clipboard) = await OpenAsync(fixture);
        var other = await OpenAnotherAsync(fixture, sheet);
        clipboard.Content = new ClipContent("before", null, null);
        sheet.Window.Workspace.Select(sheet.Tab);
        Layout(sheet.Window);
        using var gate = new ManualResetEventSlim();
        _ = sheet.HoldWorker(gate);

        Cut(sheet, "A1:B1");
        sheet.Window.Workspace.Select(other.Tab);
        Layout(sheet.Window);
        Paste(other, "A8");
        sheet.Window.Workspace.Close(sheet.Tab);
        Pump();
        await WaitAsync(() => !other.Tab.Entries.IsUnderWay);
        gate.Set();
        await CopiedAsync(other);

        Assert.Equal((CellKind.Empty, CopyMissing, 0, 0), (other.Kind("A8"), Message(other), clipboard.Writes, clipboard.Reads));
    }

    [AvaloniaFact]
    public async Task TheOutlineStaysUntilEscOrAnEdit()
    {
        using var fixture = new WindowFixture();
        var (sheet, clipboard) = await OpenAsync(fixture);

        Copy(sheet, "A1:B2");
        Assert.Equal(SheetKit.Range("A1:B2"), sheet.Cells.Copied);
        await CopiedAsync(sheet);
        sheet.Press(PhysicalKey.ArrowDown);
        sheet.Tab.ShowSheet(Nth(1));
        Assert.Null(sheet.Cells.Copied);
        sheet.Tab.ShowSheet(Nth(0));
        Assert.Equal(SheetKit.Range("A1:B2"), sheet.Cells.Copied);
        sheet.Press(PhysicalKey.Escape);
        Assert.Null(sheet.Cells.Copied);

        // The cells can still be pasted, and that is an edit.
        Copy(sheet, "A1");
        await CopiedAsync(sheet);
        Assert.Equal(SheetKit.Range("A1"), sheet.Cells.Copied);
        Paste(sheet, "H1");
        await sheet.SettleAsync();
        Assert.Equal((null, "1"), (sheet.Cells.Copied, sheet.Value("H1")));
        Paste(sheet, "H2");
        await sheet.SettleAsync();
        Assert.Equal("1", sheet.Value("H2"));

        // Esc while the worker is at it: what was there before stays.
        var before = clipboard.Content;
        using var gate = new ManualResetEventSlim();
        _ = sheet.HoldWorker(gate);
        Copy(sheet, "A3");
        sheet.Press(PhysicalKey.Escape);
        await WaitAsync(() => !sheet.Window.Clips!.IsBusy);
        gate.Set();
        await CopiedAsync(sheet);
        Assert.Equal((before, null, null), (clipboard.Content, sheet.Cells.Copied, Message(sheet)));
    }

    // A dashed line around the cells, on the sheet that has them.
    [AvaloniaFact]
    public async Task TheOutlineIsDrawnAroundTheCopiedCells()
    {
        using var fixture = new WindowFixture();
        var (sheet, _) = await OpenAsync(fixture);
        sheet.GoTo("H9");
        var place = sheet.PlaceOf("C1");
        var plain = InkAlong(sheet, place.Bottom);

        Copy(sheet, "C1");
        await CopiedAsync(sheet);
        sheet.GoTo("H9");
        Assert.NotEqual(plain, InkAlong(sheet, place.Bottom));
        sheet.Press(PhysicalKey.Escape);
        Assert.Equal(plain, InkAlong(sheet, place.Bottom));
    }

    // The bottom line of the cell C1, as it looks.
    private static string InkAlong(EditedSheet sheet, double bottom)
    {
        var place = sheet.PlaceOf("C1");
        using var picture = Avalonia.Headless.HeadlessWindowExtensions.CaptureRenderedFrame(sheet.Window)!;
        var from = Avalonia.VisualExtensions.TranslatePoint(sheet.Cells, new Avalonia.Point(place.Left, bottom - 2), sheet.Window)!.Value;
        var bytes = new byte[(int)place.Width * 4];
        var pin = System.Runtime.InteropServices.GCHandle.Alloc(bytes, System.Runtime.InteropServices.GCHandleType.Pinned);
        try
        {
            picture.CopyPixels(new Avalonia.PixelRect((int)from.X, (int)from.Y, (int)place.Width, 1), pin.AddrOfPinnedObject(), bytes.Length, bytes.Length);
        }
        finally
        {
            pin.Free();
        }

        return Convert.ToHexString(bytes);
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ABoxWithTheKeyboardKeepsTheKeysOfTheClipboard(bool isMac)
    {
        using var fixture = new WindowFixture(isMac);
        var (sheet, clipboard) = await OpenAsync(fixture);
        sheet.GoTo("C1");
        sheet.Press(PhysicalKey.F2);
        sheet.Box.SelectAll();
        if (isMac)
        {
            Assert.True(((ISheetsMenuWindow)sheet.Window).CanRun(SheetsCommandIds.Cut, null));
            ((ISheetsMenuWindow)sheet.Window).RunCommand(SheetsCommandIds.Cut, null);
        }
        else
        {
            sheet.Press(PhysicalKey.X, sheet.Command);
        }

        Pump();
        Assert.Equal(("word", string.Empty), (await sheet.Window.Clipboard!.TryGetTextAsync(), sheet.Entry!.Text));
        if (isMac)
        {
            ((ISheetsMenuWindow)sheet.Window).RunCommand(SheetsCommandIds.Paste, null);
        }
        else
        {
            sheet.Press(PhysicalKey.V, sheet.Command);
        }

        await WaitAsync(() => sheet.Entry!.Text == "word");
        Assert.Equal((null, 0), (sheet.Window.Clips, clipboard.Writes + clipboard.Reads));
        Assert.Equal("Finish the entry in the cell first.", ReasonOf(sheet, SheetsCommandIds.Paste));
    }

    [Fact]
    public void EveryPartThatIsLeftOutHasWordsInBothLanguages()
    {
        LeftOut[] parts = [.. Enum.GetValues<LeftOut>().Where(part => part != LeftOut.None)];
        var words = new List<string>();
        foreach (var language in new[] { "en", "de" })
        {
            TestCulture.Use(language);
            string[] own = [.. parts.Select(part => Assert.Single(CellPaste.WordsOf(part)))];
            Assert.All(own, word => Assert.False(string.IsNullOrWhiteSpace(word)));
            Assert.Equal(parts.Length, own.Distinct().Count());
            Assert.Equal(own, CellPaste.WordsOf(parts.Aggregate((all, part) => all | part)));
            words.Add(string.Join(", ", own));
        }

        Assert.NotEqual(words[0], words[1]);
    }

    [AvaloniaFact]
    public async Task WhatIsLeftOutIsSaid()
    {
        const string Rules = "<conditionalFormatting sqref=\"A1\"><cfRule type=\"expression\" priority=\"1\"><formula>TRUE</formula></cfRule></conditionalFormatting>"
            + "<hyperlinks><hyperlink ref=\"A1\" location=\"Other!A1\"/></hyperlinks>";
        using var fixture = new WindowFixture();
        var (sheet, _) = await OpenAsync(fixture, Values(Rules));
        var other = await OpenAnotherAsync(fixture, sheet);
        sheet.Window.Workspace.Select(sheet.Tab);
        Layout(sheet.Window);

        // Within the workbook they come along.
        Copy(sheet, "A1");
        Paste(sheet, "H1");
        await CopiedAsync(sheet);
        Assert.Equal(("1", null), (sheet.Value("H1"), Message(sheet)));

        Copy(sheet, "A1");
        await CopiedAsync(sheet);
        sheet.Window.Workspace.Select(other.Tab);
        Layout(sheet.Window);
        Paste(other, "H1");
        await other.SettleAsync();
        Assert.Equal(("1", "Not pasted with the cells: color rules, links."), (other.Value("H1"), Message(other)));
    }

    [AvaloniaFact]
    public async Task ARangeThatIsTooLargeIsCopiedAsText()
    {
        using var fixture = new WindowFixture();
        var rows = string.Concat(Enumerable.Range(1, 100_001).Select(i => string.Create(CultureInfo.InvariantCulture, $"<row r=\"{i}\"><c r=\"A{i}\"><v>{i}</v></c><c r=\"B{i}\"><v>{i}</v></c></row>")));
        var (sheet, clipboard) = await OpenAsync(fixture, new XlsxBuilder().Sheet(rows).Build());

        Copy(sheet, "A1:B100001");
        await CopiedAsync(sheet);
        Assert.Equal((null, true), (clipboard.Content.Cells, clipboard.Content.Text!.StartsWith("1\t1\r\n2\t2\r\n", StringComparison.Ordinal)));
        Assert.StartsWith("These are too many cells", Message(sheet), StringComparison.Ordinal);

        // As long as nothing has changed the workbook itself has them.
        Paste(sheet, "D1");
        await sheet.SettleAsync();
        Assert.Equal((100_001, null), (Number(sheet, "E100001"), Message(sheet)));
        Paste(sheet, "H1");
        await sheet.SettleAsync();
        Assert.Equal((100_001, PastedAsText), (Number(sheet, "I100001"), Message(sheet)));
    }

    // Two cells far away from each other: hardly anything to copy, but a text of a hundred million tabs.
    [AvaloniaFact]
    public async Task ATextThatWouldBeTooLongIsSaidToBeMissing()
    {
        using var fixture = new WindowFixture();
        var (sheet, clipboard) = await OpenAsync(
            fixture, new XlsxBuilder().Sheet("<row r=\"1\"><c r=\"A1\"><v>1</v></c></row><row r=\"1000000\"><c r=\"CV1000000\"><v>2</v></c></row>").Build());

        Copy(sheet, "A1:CV1000000");
        await CopiedAsync(sheet);

        Assert.Equal((null, true), (clipboard.Content.Text, clipboard.Content.Cells is not null));
        Assert.Equal("These cells would make too long a text, so other programs get none of them.", Message(sheet));
    }

    [AvaloniaFact]
    public async Task OnlyTheFormatsArePasted()
    {
        using var fixture = new WindowFixture();
        var (sheet, _) = await OpenAsync(fixture);
        await EnterAsync(sheet, "H1", "50%");
        Copy(sheet, "H1");
        await CopiedAsync(sheet);
        sheet.GoTo("A2");
        Run(sheet, SheetsCommandIds.PasteSpecial, "formats");
        await sheet.SettleAsync();

        Assert.Equal(("2", StyleAt("H1"), null), (sheet.Value("A2"), StyleAt("A2"), Message(sheet)));
        Assert.NotEqual(StyleAt("A1"), StyleAt("A2"));

        int StyleAt(string cell) => sheet.Tab.Session.Scene(Nth(0))!.Sheet.Cells.Style(SheetKit.Cell(cell).Row, SheetKit.Cell(cell).Col);
    }

    [AvaloniaFact]
    public async Task WhyTheClipboardIsOffIsSaid()
    {
        using var rest = new ManualResetEventSlim();
        using var fixture = new WindowFixture();
        var clipboard = new FakeClipboard();
        fixture.HoldBack(rest, heldSheet: 1);
        fixture.BeforeShow += window => window.OpenClipboard = () => clipboard;
        var window = await fixture.ShowWithAsync(fixture.NewFile("a.xlsx", Values()));
        var sheet = new EditedSheet(window, window.Workspace.Active!);
        EditedSheet.SetKeys(sheet.Tab, fixture.IsMac);
        await WaitAsync(() => sheet.Cells.Scene is { Sheet.IsComplete: true });
        sheet.GoTo("A1");

        Assert.Equal((null, null), (ReasonOf(sheet, SheetsCommandIds.Cut), ReasonOf(sheet, SheetsCommandIds.Paste)));
        Run(sheet, SheetsCommandIds.Cut);
        await WaitAsync(() => !window.Clips!.IsBusy);

        // A move needs all sheets, a copy only its own.
        Assert.Equal(("This moves cells, so all sheets have to be read first.", null), (ReasonOf(sheet, SheetsCommandIds.Paste), ReasonOf(sheet, SheetsCommandIds.PasteSpecial)));
        rest.Set();
        await WaitAsync(() => !sheet.Tab.IsReading);
        Assert.Null(ReasonOf(sheet, SheetsCommandIds.Paste));

        sheet.Cells.Restore(sheet.Cells.Position.Selection with { Others = [SheetKit.Range("C3")] });
        Pump();
        foreach (var id in new[] { SheetsCommandIds.Cut, SheetsCommandIds.Copy, SheetsCommandIds.Paste, SheetsCommandIds.PasteSpecial })
        {
            Assert.Equal("This works with a single range only.", ReasonOf(sheet, id));
        }
    }

    // Another type of a column makes other cells of the same state: a move would take what was not cut.
    [AvaloniaFact]
    public async Task AnotherTypeOfAColumnEndsACut()
    {
        using var fixture = new WindowFixture();
        var clipboard = new FakeClipboard();
        fixture.BeforeShow += window => window.OpenClipboard = () => clipboard;
        var window = await fixture.ShowWithAsync(fixture.NewFile("a.csv", "0443;x\n0815;y\n"u8.ToArray()));
        var sheet = new EditedSheet(window, window.Workspace.Active!);
        EditedSheet.SetKeys(sheet.Tab, fixture.IsMac);
        await WaitAsync(() => sheet.Cells.Scene is { Sheet.IsComplete: true } && sheet.Cells.IsFocused && sheet.Tab.Session.IsIdle && !sheet.Tab.IsReading);
        Cut(sheet, "A1");
        await CopiedAsync(sheet);
        Assert.NotNull(sheet.Cells.Copied);

        await sheet.Tab.Session.SetColumnTypeAsync(0, sheet.Tab.Session.Csv!.Columns[0].Type == ColumnType.Text ? ColumnType.Number : ColumnType.Text);
        await sheet.SettleAsync();
        Assert.Null(sheet.Cells.Copied);
        Paste(sheet, "D1");
        await sheet.SettleAsync();
        Assert.Equal((false, NotMoved), (sheet.Kind("A1") == CellKind.Empty, Message(sheet)));
    }

    [AvaloniaFact]
    public async Task TheClipboardOfTheSystemGivesBackWhatItGot()
    {
        using var fixture = new WindowFixture();
        var window = fixture.Show();
        var clipboard = new AvaloniaSheetsClipboard(() => window.Clipboard);
        var content = new ClipContent("1\t2\r\n", [1, 2, 3], Guid.NewGuid());

        Assert.True(await clipboard.WriteAsync(content));
        var read = await clipboard.ReadAsync();
        Assert.Equal((content.Text, content.Id), (read!.Text, read.Id));
        Assert.Equal(content.Cells, read.Cells);

        await window.Clipboard!.SetTextAsync("plain");
        Assert.Equal(new ClipContent("plain", null, null), await clipboard.ReadAsync());
        await window.Clipboard!.ClearAsync();
        Assert.Equal(new ClipContent(null, null, null), await clipboard.ReadAsync());

        var none = new AvaloniaSheetsClipboard(() => null);
        var broken = new AvaloniaSheetsClipboard(() => throw new InvalidOperationException());
        Assert.Equal((false, null, false, null), (await none.WriteAsync(content), await none.ReadAsync(), await broken.WriteAsync(content), await broken.ReadAsync()));
    }

    // macOS takes a type identifier only. Another name does not reach a second program: its bytes are gone, and with them the formulas and the formats.
    [Theory]
    [InlineData("cells")]
    [InlineData("source")]
    public void TheFormatsHaveANameThatTheSystemTakes(string part)
    {
        Assert.Equal($"application/x-raffica-sheets-{part}", AvaloniaSheetsClipboard.NameOf(part, macOs: false));
        Assert.Matches("^[A-Za-z0-9-]+([.][A-Za-z0-9-]+)+$", AvaloniaSheetsClipboard.NameOf(part, macOs: true));
        Assert.EndsWith("." + part, AvaloniaSheetsClipboard.NameOf(part, macOs: true), StringComparison.Ordinal);
    }

    // Windows can give back more bytes than were put there.
    [Fact]
    public void MoreBytesThanWereWrittenAreCutOff()
    {
        byte[] framed = AvaloniaSheetsClipboard.Framed([1, 2, 3]);
        Assert.Equal([1, 2, 3], AvaloniaSheetsClipboard.Unframed([.. framed, 0, 0, 0, 0, 0]));
        Assert.Empty(AvaloniaSheetsClipboard.Unframed(AvaloniaSheetsClipboard.Framed([]))!);
        Assert.Null(AvaloniaSheetsClipboard.Unframed(null));
        Assert.Null(AvaloniaSheetsClipboard.Unframed([1, 0]));
        Assert.Null(AvaloniaSheetsClipboard.Unframed(framed[..^1]));
        Assert.Null(AvaloniaSheetsClipboard.Unframed([255, 255, 255, 255, 1]));
    }
}
