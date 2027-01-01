using System.Diagnostics;
using System.Globalization;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;
using Raffica.Sheets;
using Raffica.Sheets.Csv;
using Raffica.Sheets.Documents;
using Raffica.Sheets.Model;
using Raffica.Sheets.Reading;
using Raffica.Sheets.Tests.Support;
using Raffica.Sheets.Xlsx;
using Raffica.Shell.Controls;
using Xunit;
using static Raffica.SheetsApp.Tests.WindowFixture;

namespace Raffica.SheetsApp.Tests.Documents;

public sealed class OpenFlowTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static List<string> Texts(Dialog card) => [.. card.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text ?? string.Empty)];

    private static async Task<OpenError?> OpenAsync(SheetsWindow window, string path)
    {
        var open = window.Flow.OpenAsync(path);
        await WaitAsync(() => open.IsCompleted);
        return await open;
    }

    [AvaloniaFact]
    public async Task EveryRefusedKindHasItsOwnReason()
    {
        using var fixture = new WindowFixture();
        var window = fixture.Show();
        byte[] text = Encoding.UTF8.GetBytes("a,b\n1,2\n");
        (string Name, byte[] Content, OpenError Error)[] files =
        [
            ("old.xls", SampleFiles.OldWorkbook, OpenError.OldWorkbook),
            ("old.xlsx", SampleFiles.OldWorkbook, OpenError.OldWorkbook),
            ("encrypted.xlsx", SampleFiles.Encrypted(), OpenError.Encrypted),
            ("binary.xlsb", SampleFiles.BinaryWorkbook, OpenError.BinaryWorkbook),
            ("open.ods", SampleFiles.OpenDocument, OpenError.OpenDocument),
            ("16.csv", [0xFF, 0xFE, .. Encoding.Unicode.GetBytes("a,b\r\n1,2\r\n")], OpenError.Utf16),
            ("16-without-mark.csv", Encoding.Unicode.GetBytes("a,b\r\n1,2\r\n"), OpenError.Utf16),
            ("32.csv", [0xFF, 0xFE, 0, 0, .. Encoding.UTF32.GetBytes("a,b\r\n1,2\r\n")], OpenError.Utf32),
            ("32-without-mark.csv", Encoding.UTF32.GetBytes("a,b\r\n1,2\r\n"), OpenError.Utf32),
            ("bytes.csv", [1, 2, 3, 0, 200, 0, 1, 7], OpenError.NotText),
            ("text.xlsx", text, OpenError.NotAWorkbook),
            ("empty.xlsx", [], OpenError.NotAWorkbook),
            ("cut.xlsx", SampleFiles.Workbook(500)[..^200], OpenError.NotAWorkbook),
            ("letter.docx", SampleFiles.Zip(("word/document.xml", "<x/>")), OpenError.NotAWorkbook),
            ("wide.csv", Encoding.UTF8.GetBytes(new string(',', 20_000) + "\n"), OpenError.TooLarge),
            ("entries.xlsx", new XlsxBuilder().Sheet().Entry("../a", [1]).Build(), OpenError.TooLarge),
        ];
        foreach (var (name, content, error) in files)
        {
            Assert.Equal((name, error), (name, await OpenAsync(window, fixture.NewFile(name, content))));
        }

        Assert.Equal(OpenError.NotFound, await OpenAsync(window, Path.Combine(fixture.Folder, "gone.xlsx")));
        Assert.Equal(OpenError.NotFound, await OpenAsync(window, Path.Combine(fixture.Folder, "gone", "a.xlsx")));
        foreach (var path in new[] { fixture.Folder, "", "a\0b" })
        {
            Assert.Equal(OpenError.Other, await OpenAsync(window, path));
        }

        Assert.Empty(window.Workspace.Tabs);
        Assert.Empty(window.Bar.Tabs.Items);
        Assert.True(window.IsStartShown);
    }

    [AvaloniaTheory]
    [InlineData("en")]
    [InlineData("de")]
    public void NoTwoReasonsAreTheSame(string language)
    {
        TestCulture.Use(language);
        var reasons = Enum.GetValues<OpenError>().Select(OpenErrors.Reason).ToList();
        Assert.All(reasons, r => Assert.False(string.IsNullOrWhiteSpace(r)));
        Assert.Equal(reasons.Count, reasons.Distinct().Count());
        Assert.Contains("Strict Open XML", OpenErrors.Reason(OpenError.NotAWorkbook), StringComparison.Ordinal);

        // A file that was open says something else: it was a workbook, and it was there.
        Assert.All(Enum.GetValues<OpenError>(), e => Assert.False(string.IsNullOrWhiteSpace(OpenErrors.ReasonForRest(e))));
        Assert.DoesNotContain("Strict", OpenErrors.ReasonForRest(OpenError.NotAWorkbook), StringComparison.Ordinal);
        Assert.Equal(OpenErrors.Reason(OpenError.TooLarge), OpenErrors.ReasonForRest(OpenError.TooLarge));

        // What is not known, a mistake of the app above all, is not blamed on the file.
        Assert.Equal(SheetsStrings.ReadFailedOther, OpenErrors.ReasonForRest(OpenError.Other));
        Assert.Equal(SheetsStrings.ReadFailedStopped, OpenErrors.ReasonForRest(OpenError.NotFound));
        Assert.NotEqual(SheetsStrings.ReadFailedStopped, SheetsStrings.ReadFailedOther);
    }

    [Fact]
    public void WhatTheReadersThrowHasAReason()
    {
        (Exception Thrown, OpenError Error)[] cases =
        [
            (new FileNotFoundException(), OpenError.NotFound),
            (new DirectoryNotFoundException(), OpenError.NotFound),
            (new UnauthorizedAccessException(), OpenError.AccessDenied),
            (new IOException("in use", unchecked((int)0x80070020)), OpenError.AccessDenied),
            (new IOException("locked", unchecked((int)0x80070021)), OpenError.AccessDenied),
            (new IOException("the network is gone"), OpenError.Other),
            (new XlsxFormatException("x"), OpenError.NotAWorkbook),
            (new XlsxLimitException(XlsxLimitKind.Ratio, "x"), OpenError.TooLarge),
            (new InsufficientMemoryException(), OpenError.TooLarge),
            (new InvalidOperationException(), OpenError.Other),
        ];
        Assert.All(cases, c => Assert.Equal(c.Error, OpenErrors.Of(c.Thrown)));

        Assert.All(Enum.GetValues<CsvProblem>(), problem => Assert.Equal(
            problem switch
            {
                CsvProblem.Binary => OpenError.NotText,
                CsvProblem.Utf16 => OpenError.Utf16,
                CsvProblem.Utf32 => OpenError.Utf32,
                _ => OpenError.TooLarge,
            },
            OpenErrors.Of(new CsvFormatException(problem))));
    }

    [AvaloniaFact]
    public async Task AFileAnotherProgramHoldsIsRefusedAndOpensLater()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows keeps others from reading an open file.");
        using var fixture = new WindowFixture();
        var window = fixture.Show();
        var file = fixture.NewFile("a.xlsx");
        await using (new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.Equal(OpenError.AccessDenied, await OpenAsync(window, file));
        }

        Assert.Null(await OpenAsync(window, file));
    }

    [AvaloniaFact]
    public async Task AWorkbookNamedCsvOpensAsAWorkbook()
    {
        using var fixture = new WindowFixture();
        var window = await fixture.ShowWithAsync(fixture.NewFile("a.csv", SampleFiles.Workbook(3)), fixture.NewFile("b.xls", SampleFiles.Records(3)));

        var (workbook, text) = (window.Workspace.Tabs[0].Session, window.Workspace.Tabs[1].Session);
        Assert.Null(workbook.Csv);
        Assert.Equal(CellValue.Num(3), workbook.Scene(Nth(0))!.Sheet.Cells.Get(2, 0));
        Assert.Equal(';', text.Csv!.Format.Separator);
        Assert.Equal("n3", text.Scene(Nth(0))!.Sheet.Cells.Get(3, 1).Text);
    }

    [AvaloniaFact]
    public async Task AFileOpenAlreadyIsShownNotOpenedTwice()
    {
        using var fixture = new WindowFixture();
        var (a, b) = (fixture.NewFile("a.xlsx"), fixture.NewFile("b.xlsx"));
        var link = Path.Combine(fixture.Folder, "link.xlsx");
        using (var process = Process.Start(OperatingSystem.IsWindows()
            ? new ProcessStartInfo("cmd.exe", $"/c mklink /H \"{link}\" \"{a}\"") { CreateNoWindow = true }
            : new ProcessStartInfo("ln", [a, link]))!)
        {
            await process.WaitForExitAsync(Token);
        }

        var window = await fixture.ShowWithAsync(a, b);
        var first = window.Workspace.Tabs[0];
        List<string> spellings = [a, Path.Combine(fixture.Folder, "x", "..", "a.xlsx"), link];
        if (OperatingSystem.IsWindows())
        {
            spellings.Add(a.ToUpperInvariant());
        }

        foreach (var spelling in spellings)
        {
            window.Workspace.Select(window.Workspace.Tabs[1]);
            Assert.Null(await OpenAsync(window, spelling));
            Assert.Same(first, window.Workspace.Active);
            Assert.Equal(2, window.Workspace.Tabs.Count);
        }

        // Behind Start too, and twice in one go.
        window.ShowStart();
        Assert.Null(await OpenAsync(window, a));
        Assert.False(window.IsStartShown);
        var c = fixture.NewFile("c.csv");
        await window.OpenFilesAsync([c, c]).WaitAsync(TimeSpan.FromSeconds(30), Token);
        Assert.Equal(3, window.Workspace.Tabs.Count);
    }

    [AvaloniaFact]
    public async Task SeveralFailuresGiveOneCard()
    {
        using var fixture = new WindowFixture();
        var bad = Enumerable.Range(1, 7).Select(i => fixture.NewFile($"bad{i}.xlsx", [])).ToList();
        var good = fixture.NewFile("good.xlsx");
        var window = fixture.Show();

        var opening = window.OpenFilesAsync([.. bad[..3], good, .. bad[3..]]);
        await WaitAsync(() => opening.IsCompleted);

        Assert.Equal(good, Assert.Single(window.Workspace.Tabs).Path);
        var card = Card(window);
        Assert.Equal("Some files could not be opened", card.Title);
        var texts = Texts(card);
        Assert.Equal(["bad1.xlsx", "bad2.xlsx", "bad3.xlsx", "bad4.xlsx", "bad5.xlsx"], texts.Where(t => t.StartsWith("bad", StringComparison.Ordinal)));
        Assert.Contains("and 2 more", texts);
        Click(Named<Button>(card, "PART_Ok"));
        Assert.False(window.Host.IsOpen);
    }

    // The card took the keyboard from Start, which is gone when it closes.
    [AvaloniaTheory]
    [InlineData("good.xlsx", "bad.xlsx")]
    [InlineData("bad.xlsx", "good.xlsx")]
    [InlineData("bad.xlsx", "good.xlsx", "gone.xlsx", "late.xlsx")]
    [InlineData("late.xlsx")]
    public async Task AfterTheLastCardTheCellsHaveTheKeyboard(params string[] names)
    {
        using var fixture = new WindowFixture();
        fixture.NewFile("good.xlsx");
        fixture.NewFile("bad.xlsx", []);
        fixture.NewFile("late.xlsx", SampleFiles.BrokenBehind(1_000));
        var window = fixture.Show();
        window.Start.FocusFirst();
        await window.OpenFilesAsync([.. names.Select(n => Path.Combine(fixture.Folder, n))]).WaitAsync(TimeSpan.FromSeconds(30), Token);
        await WaitAsync(() => window.Host.IsOpen && window.Workspace.Tabs.All(t => t.Session.Outline.IsComplete || t.Session.Failure is not null));
        Pump();
        while (window.Host.IsOpen)
        {
            Press(window, PhysicalKey.Escape);
        }

        Assert.True(window.Workspace.Active!.View.Cells.IsKeyboardFocusWithin);
    }

    [AvaloniaFact]
    public async Task AfterACardAtTheStartOfTheAppStartHasTheKeyboard()
    {
        using var fixture = new WindowFixture();
        var window = fixture.Show(fixture.NewFile("bad.xlsx", []));
        await WaitAsync(() => window.Host.IsOpen);
        Press(window, PhysicalKey.Escape);
        Assert.True(window.Start.IsKeyboardFocusWithin);
    }

    [AvaloniaFact]
    public async Task OnlyAMissingFileLeavesTheRecentList()
    {
        using var fixture = new WindowFixture();
        var (bad, gone, good) = (fixture.NewFile("bad.xlsx", []), Path.Combine(fixture.Folder, "gone.xlsx"), fixture.NewFile("good.xlsx"));
        fixture.SeedRecent(bad, gone, good);
        var window = fixture.Show();
        await WaitAsync(() => window.Start.Recent is not null);

        await window.OpenFilesAsync([bad]).WaitAsync(TimeSpan.FromSeconds(30), Token);
        Assert.Equal(3, window.Start.Recent!.Count);
        window.Host.Close();
        await window.OpenFilesAsync([gone]).WaitAsync(TimeSpan.FromSeconds(30), Token);
        Assert.Equal([good, bad], window.Start.Recent.Select(r => r.Path));
        Assert.Contains("gone.xlsx", Texts(Card(window)));
        window.Host.Close();

        // One that opens is the newest.
        var other = fixture.NewFile("other.csv");
        await window.OpenFilesAsync([other]).WaitAsync(TimeSpan.FromSeconds(30), Token);
        Assert.Equal([other, good, bad], window.Start.Recent.Select(r => r.Path));
    }

    [AvaloniaTheory]
    [InlineData("en")]
    [InlineData("de")]
    public async Task ErrorTextsHoldTheFileNameAndNoContent(string language)
    {
        TestCulture.Use(language);
        using var fixture = new WindowFixture();
        var window = fixture.Show();
        (string Name, byte[] Content)[] files =
        [
            ("wages.xlsx", "Secret,1\n"u8.ToArray()),
            ("wages.csv", [.. "Secret"u8, 0, 1, 2, 3]),
            ("sheets.xlsx", new XlsxBuilder().Sheet("<row><c><v>Secret</v></c>", name: "Secret").Build()),
            ("part.xlsx", new XlsxBuilder().Sheet().Entry("../Secret", [1]).Build()),
        ];
        foreach (var (name, content) in files)
        {
            var file = fixture.NewFile(name, content);
            await window.OpenFilesAsync([file]).WaitAsync(TimeSpan.FromSeconds(30), Token);
            var texts = Texts(Card(window));
            Assert.Contains(name, texts);
            Assert.DoesNotContain(texts, t => t.Contains("Secret", StringComparison.OrdinalIgnoreCase) || t.Contains(fixture.Folder, StringComparison.OrdinalIgnoreCase));

            // The name, the reason, the title and the button: nothing else is said.
            Assert.Contains(await OpenAsync(window, file) is { } error ? OpenErrors.Reason(error) : null, texts);
            Assert.Equal(4, texts.Count(t => t.Length > 0));
            window.Host.Close();
            Pump();
        }
    }

    [AvaloniaFact]
    public async Task ADroppedFileOpens()
    {
        using var fixture = new WindowFixture();
        var window = fixture.Show();
        var data = new DataTransfer();
        foreach (var path in new[] { fixture.NewFile("a.xlsx"), fixture.NewFile("b.txt") })
        {
            data.Add(DataTransferItem.CreateFile((await window.StorageProvider.TryGetFileFromPathAsync(new Uri(path)))!));
        }

        window.DragDrop(new Point(400, 400), RawDragEventType.DragEnter, data, DragDropEffects.Copy);
        window.DragDrop(new Point(400, 400), RawDragEventType.Drop, data, DragDropEffects.Copy);

        await WaitAsync(() => window.Workspace.Tabs.Count == 2);
        Assert.Equal(["a.xlsx", "b.txt"], window.Bar.Tabs.Items.Select(i => i.Title));
        Assert.Equal("b.txt", window.Bar.Tabs.Selected?.Title);
    }

    [AvaloniaFact]
    public async Task AFileFromASecondStartOpensHere()
    {
        using var fixture = new WindowFixture();
        var b = fixture.NewFile("b.csv");
        var gone = Path.Combine(fixture.Folder, "sub", new string('g', 130) + "one.xlsx");
        fixture.SeedRecent(gone);
        var window = await fixture.ShowWithAsync(fixture.NewFile("a.xlsx"));
        await WaitAsync(() => window.Start.Recent is not null);
        window.Handover([b, gone]);

        // The good file does not wait for the card about the other one.
        await WaitAsync(() => window.Workspace.Tabs.Count == 2 && window.Host.IsOpen);
        Assert.Equal(b, window.Workspace.Active?.Path);
        var texts = Texts(Card(window));
        Assert.Contains(new string('g', 120), texts);
        Assert.Contains(OpenErrors.Reason(OpenError.NotFound), texts);
        Assert.DoesNotContain(window.Start.Recent!, r => r.Path == gone);
    }

    [AvaloniaFact]
    public async Task AWindowThatClosesLeavesNothingOfAnOpenBehind()
    {
        using var fixture = new WindowFixture();
        var file = fixture.NewFile("a.xlsx");
        var window = fixture.Show();
        var late = new TaskCompletionSource<WorkbookSession>();
        CancellationToken asked = default;
        window.Flow.Opener = (_, _, _, token) =>
        {
            asked = token;
            return late.Task;
        };
        var opening = window.OpenFilesAsync([file, fixture.NewFile("b.xlsx")]);
        await WaitAsync(() => asked.CanBeCanceled);
        window.Close();
        Assert.True(asked.IsCancellationRequested);

        // The session was there a moment before the cancellation: it is nobody's, so the flow ends it.
        var session = await WorkbookSession.OpenAsync(file, false, null, CultureInfo.InvariantCulture, default, Token);
        late.SetResult(session);
        await WaitAsync(() => opening.IsCompleted && session.Stopped.IsCompleted);
        Assert.Empty(window.Workspace.Tabs);
        Assert.False(window.Host.IsOpen);
    }
}
