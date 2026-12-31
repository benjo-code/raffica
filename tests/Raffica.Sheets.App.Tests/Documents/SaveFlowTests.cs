using System.Globalization;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using Raffica.Hosting.Saving;
using Raffica.Sheets;
using Raffica.Sheets.Commands;
using Raffica.Sheets.Documents;
using Raffica.Sheets.Editing;
using Raffica.Sheets.Tests.Support;
using Raffica.Sheets.Xlsx;
using Raffica.SheetsApp.Tests.Editing;
using Raffica.Shell.Frame;
using Xunit;
using static Raffica.SheetsApp.Tests.WindowFixture;

namespace Raffica.SheetsApp.Tests.Documents;

/// <summary>Save and Save as, as the user sees them. All files are in the folder of the fixture.</summary>
public sealed class SaveFlowTests : IDisposable
{
    private static readonly TimeSpan s_patience = TimeSpan.FromSeconds(60);

    // A save is held right before the new file takes its place.
    private readonly ManualResetEventSlim _written = new();
    private readonly ManualResetEventSlim _goOn = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static byte[] Numbers => SampleFiles.Workbook(5);

    public void Dispose()
    {
        _written.Dispose();
        _goOn.Dispose();
    }

    private static CommandDefinition CommandOf(EditedSheet sheet, string id) =>
        sheet.Window.Ribbon.Definition!.Tabs.SelectMany(t => t.Groups).SelectMany(g => g.Commands).Single(c => c.Id == id);

    private static string? ReasonOf(EditedSheet sheet, string id) => CommandOf(sheet, id).CurrentDisabledReason;

    private static string? MessageOf(EditedSheet sheet) => Named<TextBlock>(Card(sheet.Window), "PART_Message").Text;

    private static void Enter(EditedSheet sheet, string cell, string text)
    {
        sheet.GoTo(cell);
        sheet.Type(text);
        sheet.Press(PhysicalKey.Enter);
    }

    private static void Save(EditedSheet sheet) => sheet.Press(PhysicalKey.S, sheet.Command);

    private static void SaveAs(EditedSheet sheet) => sheet.Press(PhysicalKey.S, sheet.Command | RawInputModifiers.Shift);

    private static async Task SavedAsync(EditedSheet sheet)
    {
        await WaitAsync(() => !sheet.Tab.IsSaving);
        await sheet.SettleAsync();
    }

    private static async Task ClickAsync(EditedSheet sheet, string button)
    {
        await WaitAsync(() => sheet.Window.Host.IsOpen);
        Click(Named<Button>(Card(sheet.Window), button));
    }

    /// <summary>The answers of the dialog for a name, one after the other, and then none. The names that were offered.</summary>
    private static List<string> Pick(EditedSheet sheet, params SavePick[] picks)
    {
        var (offered, next) = (new List<string>(), new Queue<SavePick>(picks));
        sheet.Window.SavePicker = tab =>
        {
            offered.Add(tab.SuggestedName);
            return Task.FromResult(next.TryDequeue(out var pick) ? pick : null);
        };
        return offered;
    }

    private static double?[] ColumnA(string path, int count = 3)
    {
        using var file = XlsxFile.Open(path);
        file.ReadAll(CancellationToken.None);
        return [.. Enumerable.Range(0, count).Select(row => (double?)file.Workbook.Sheets[0].Cells.Get(row, 0).Number)];
    }

    private void Hold(XlsxFile file) => file.BeforeReplace = _ =>
    {
        _written.Set();
        Assert.True(_goOn.Wait(s_patience, CancellationToken.None));
    };

    [AvaloniaFact]
    public async Task EntriesDuringASaveAreAppliedAndLeaveTheTabDirty()
    {
        using var fixture = new WindowFixture();
        var sheet = await EditedSheet.OpenAsync(fixture, Numbers, prepare: Hold);
        var path = sheet.Tab.Path!;

        // The entry that is open is in the file too.
        sheet.GoTo("A1");
        sheet.Type("10");
        Save(sheet);
        await WaitAsync(() => _written.IsSet);
        Assert.Null(sheet.Entry);
        Enter(sheet, "A2", "20");
        Enter(sheet, "A3", "30");
        await WaitAsync(() => sheet.Window.Status.Hint == "Saving");
        Assert.Equal("The workbook is being saved.", ReasonOf(sheet, SheetsCommandIds.Save));
        Assert.Equal("The workbook is being saved.", ReasonOf(sheet, SheetsCommandIds.SaveAs));
        Save(sheet);
        _goOn.Set();
        await SavedAsync(sheet);
        Assert.Equal([10, 2, 3], ColumnA(path));
        Assert.Equal(("10", "20", "30"), (sheet.Value("A1"), sheet.Value("A2"), sheet.Value("A3")));
        Assert.Equal((true, true, null, null), (sheet.Tab.IsDirty, sheet.Tab.Chip.IsDirty, ReasonOf(sheet, SheetsCommandIds.Save), sheet.Window.Status.Hint));

        Save(sheet);
        await SavedAsync(sheet);
        Assert.Equal([10, 20, 30], ColumnA(path));
        Assert.Equal((false, false), (sheet.Tab.IsDirty, sheet.Tab.Chip.IsDirty));
        Assert.True(sheet.Cells.IsFocused);
    }

    [AvaloniaFact]
    public async Task AFailedSaveLosesNothing()
    {
        using var fixture = new WindowFixture();
        var isBroken = true;
        var sheet = await EditedSheet.OpenAsync(fixture, Numbers, prepare: file => file.BeforeReplace = _ =>
        {
            _written.Set();
            Assert.True(_goOn.Wait(s_patience, CancellationToken.None));
            if (isBroken)
            {
                throw new IOException("a broken disk");
            }
        });
        var path = sheet.Tab.Path!;
        var content = await File.ReadAllBytesAsync(path, Token);
        Enter(sheet, "A1", "10");
        Save(sheet);
        await WaitAsync(() => _written.IsSet);
        Enter(sheet, "A2", "20");
        Enter(sheet, "A2", "21");
        _goOn.Set();
        await WaitAsync(() => sheet.Window.Host.IsOpen);
        Assert.Equal(SheetsStrings.SaveWriteFailed, MessageOf(sheet));
        await ClickAsync(sheet, "PART_Ok");
        await SavedAsync(sheet);
        Assert.Equal(content, await File.ReadAllBytesAsync(path, Token));
        Assert.Equal(("10", "21", true, true), (sheet.Value("A1"), sheet.Value("A2"), sheet.Tab.IsDirty, sheet.Tab.Chip.IsDirty));
        sheet.Press(PhysicalKey.Z, sheet.Command);
        await sheet.SettleAsync();
        Assert.Equal("20", sheet.Value("A2"));

        isBroken = false;
        Save(sheet);
        await SavedAsync(sheet);
        Assert.Equal([10, 20, 3], ColumnA(path));
        Assert.False(sheet.Tab.IsDirty);
    }

    [AvaloniaFact]
    public async Task SaveAsRebindsTheTab()
    {
        using var fixture = new WindowFixture();
        var sheet = await EditedSheet.OpenAsync(fixture, Numbers);
        var (first, second) = (sheet.Tab.Path!, Path.Combine(fixture.Folder, "b.xlsx"));
        var content = await File.ReadAllBytesAsync(first, Token);
        var offered = Pick(sheet, new SavePick(second, Existed: false));
        Enter(sheet, "A1", "10");
        SaveAs(sheet);
        await SavedAsync(sheet);
        Assert.Equal(["a.xlsx"], offered);
        Assert.Equal((second, "b.xlsx", second, "b.xlsx - Raffica Sheets", false), (sheet.Tab.Path, sheet.Tab.Chip.Title, sheet.Tab.Chip.Path, sheet.Window.Title, sheet.Tab.IsDirty));
        Assert.Equal([second, first], sheet.Window.Start.Recent!.Select(entry => entry.Path));
        Assert.Equal(content, await File.ReadAllBytesAsync(first, Token));

        // The next save goes there without a question.
        Enter(sheet, "A2", "20");
        Save(sheet);
        await SavedAsync(sheet);
        Assert.Equal([10, 20, 3], ColumnA(second));
        Assert.Equal(content, await File.ReadAllBytesAsync(first, Token));

        // Back over the file that was open first: the dialog has asked, and nobody asks again.
        Pick(sheet, new SavePick(first, Existed: true));
        SaveAs(sheet);
        await SavedAsync(sheet);
        Assert.Equal((false, first), (sheet.Window.Host.IsOpen, sheet.Tab.Path));
        Assert.Equal([10, 20, 3], ColumnA(first));

        // What was left is a file like any other again.
        await sheet.Window.OpenFilesAsync([first]);
        Assert.Single(sheet.Window.Workspace.Tabs);
        await sheet.Window.OpenFilesAsync([second]);
        Assert.Equal(2, sheet.Window.Workspace.Tabs.Count);
    }

    [AvaloniaFact]
    public async Task AnEditedCsvIsSavedAsAWorkbook()
    {
        using var fixture = new WindowFixture();
        var sheet = await EditedSheet.OpenTextAsync(fixture);
        var (text, target) = (sheet.Tab.Path!, Path.Combine(fixture.Folder, "a.xlsx"));
        var content = await File.ReadAllBytesAsync(text, Token);
        Assert.Equal(("There are no changes to save.", null), (ReasonOf(sheet, SheetsCommandIds.Save), ReasonOf(sheet, SheetsCommandIds.SaveAs)));
        Enter(sheet, "A2", "10");
        await sheet.SettleAsync();
        var offered = Pick(sheet, new SavePick(target, Existed: false));
        Save(sheet);
        await SavedAsync(sheet);
        Assert.Equal(["a.xlsx"], offered);
        Assert.Equal(content, await File.ReadAllBytesAsync(text, Token));
        Assert.Equal([0, 10, 2], ColumnA(target));
        Assert.Equal((target, "a.xlsx", false), (sheet.Tab.Path, sheet.Tab.Chip.Title, sheet.Tab.IsDirty));

        // It is a workbook now, and there is nothing to choose about its text any more.
        Assert.Null(sheet.Tab.Choices);
        Assert.False(sheet.Tab.View.FixBar!.IsVisible);
        Assert.Equal("This is only for text files, for example CSV files.", ReasonOf(sheet, SheetsCommandIds.CsvBar));
        Enter(sheet, "A3", "20");
        Save(sheet);
        await SavedAsync(sheet);
        Assert.Single(offered);
        Assert.Equal([0, 10, 20], ColumnA(target));
        Assert.Equal(content, await File.ReadAllBytesAsync(text, Token));
    }

    // The keyboard was in the bar that goes.
    [AvaloniaFact]
    public async Task ATextFileThatIsSavedWithTheKeyboardInItsBarGivesItToTheCells()
    {
        using var fixture = new WindowFixture();
        var sheet = await EditedSheet.OpenTextAsync(fixture);
        Pick(sheet, new SavePick(Path.Combine(fixture.Folder, "a.xlsx"), Existed: false));
        sheet.Tab.View.FixBar!.GetVisualDescendants().OfType<Control>().First(c => c is { Focusable: true, IsEffectivelyVisible: true, IsEffectivelyEnabled: true }).Focus();
        Assert.True(sheet.Tab.View.FixBar!.IsKeyboardFocusWithin);
        _ = sheet.Window.Saves.SaveAsAsync(sheet.Tab);
        await SavedAsync(sheet);
        Assert.Equal((false, true), (sheet.Tab.View.FixBar!.IsVisible, sheet.Cells.IsFocused));
    }

    [AvaloniaTheory]
    [InlineData("b.xlsx", "b.xlsm")]
    [InlineData("b", "b.xlsm")]
    [InlineData("b.XLSM", "b.XLSM")]
    [InlineData("b.csv", "b.xlsm")]
    public async Task AMacroWorkbookKeepsItsExtension(string typed, string name)
    {
        using var fixture = new WindowFixture();
        var sheet = await EditedSheet.OpenAsync(fixture, new XlsxBuilder().Type(XlsxBuilder.MacroType).Sheet().Build(), name: "a.xlsm");
        var offered = Pick(sheet, new SavePick(Path.Combine(fixture.Folder, typed), Existed: false));
        SaveAs(sheet);
        await SavedAsync(sheet);
        Assert.Equal(["a.xlsm"], offered);
        Assert.Equal(name, Path.GetFileName(sheet.Tab.Path));
        Assert.Contains(name, Directory.GetFiles(fixture.Folder).Select(Path.GetFileName));
        Assert.DoesNotContain(typed == name ? "none" : typed, Directory.GetFiles(fixture.Folder).Select(Path.GetFileName));
    }

    [AvaloniaTheory]
    [InlineData("b.xlsm", "b.xlsx")]
    [InlineData("b.txt", "b.xlsx")]
    [InlineData("plan v1.2", "plan v1.2.xlsx")]
    public async Task AWorkbookWithoutMacrosIsNoneAfterwards(string typed, string name)
    {
        using var fixture = new WindowFixture();
        var sheet = await EditedSheet.OpenAsync(fixture, Numbers);
        Pick(sheet, new SavePick(Path.Combine(fixture.Folder, typed), Existed: false));
        SaveAs(sheet);
        await SavedAsync(sheet);
        Assert.Equal(name, Path.GetFileName(sheet.Tab.Path));
    }

    // The dialog asked about the name that was typed, and not about the one that comes of it.
    [AvaloniaFact]
    public async Task ANameThatWasCompletedReplacesNoFile()
    {
        using var fixture = new WindowFixture();
        var other = fixture.NewFile("b.xlsx");
        var typed = fixture.NewFile("b.txt");
        var content = await File.ReadAllBytesAsync(other, Token);
        var sheet = await EditedSheet.OpenAsync(fixture, Numbers);
        var offered = Pick(sheet, new SavePick(typed, Existed: true), new SavePick(other, Existed: true));
        SaveAs(sheet);
        await WaitAsync(() => sheet.Window.Host.IsOpen);
        Assert.Equal(SheetsStrings.SaveTargetExists, MessageOf(sheet));
        Assert.Equal(content, await File.ReadAllBytesAsync(other, Token));

        // Another name is asked for right away, and this time the user agreed.
        await ClickAsync(sheet, "PART_Ok");
        await SavedAsync(sheet);
        Assert.Equal((2, other), (offered.Count, sheet.Tab.Path));
        Assert.Equal([1, 2, 3], ColumnA(other));
    }

    [AvaloniaTheory]
    [InlineData("PART_Overwrite", 10)]
    [InlineData("PART_SaveAs", 1)]
    [InlineData("PART_Cancel", 1)]
    public async Task AFileThatAnotherProgramChangedIsAskedAbout(string answer, double first)
    {
        using var fixture = new WindowFixture();
        var sheet = await EditedSheet.OpenAsync(fixture, Numbers);
        var (path, other) = (sheet.Tab.Path!, Path.Combine(fixture.Folder, "b.xlsx"));
        Pick(sheet, new SavePick(other, Existed: false));
        Enter(sheet, "A1", "10");
        await sheet.SettleAsync();
        await File.WriteAllBytesAsync(path, SampleFiles.Workbook(9), Token);
        Save(sheet);
        await ClickAsync(sheet, answer);
        await SavedAsync(sheet);
        Assert.Equal(first, ColumnA(path)[0]);
        Assert.Equal((answer == "PART_SaveAs", answer == "PART_Cancel"), (File.Exists(other), sheet.Tab.IsDirty));
        Assert.Equal(answer == "PART_SaveAs" ? other : path, sheet.Tab.Path);
    }

    [AvaloniaFact]
    public async Task AFileThatAnotherTabHasOpenIsNotReplaced()
    {
        using var fixture = new WindowFixture();
        var sheet = await EditedSheet.OpenAsync(fixture, Numbers);
        var other = fixture.NewFile("b.xlsx");
        var content = await File.ReadAllBytesAsync(other, Token);
        await sheet.Window.OpenFilesAsync([other]);
        sheet.Window.Workspace.Select(sheet.Tab);
        var offered = Pick(sheet, new SavePick(other, Existed: true));
        Layout(sheet.Window);
        SaveAs(sheet);
        await WaitAsync(() => sheet.Window.Host.IsOpen);
        Assert.Equal(SheetsStrings.SaveOpenElsewhere, MessageOf(sheet));
        Assert.Contains("b.xlsx", Card(sheet.Window).GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text));
        await ClickAsync(sheet, "PART_Ok");
        await SavedAsync(sheet);

        // The dialog came again and was given up.
        Assert.Equal((2, "a.xlsx"), (offered.Count, sheet.Tab.Title));
        Assert.Equal(content, await File.ReadAllBytesAsync(other, Token));
    }

    // The other tab has the name only when its save is over, and both users agreed.
    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ATargetThatIsBeingSavedIsNotTakenByAnotherTab(bool exists)
    {
        using var fixture = new WindowFixture();
        var target = Path.Combine(fixture.Folder, "b.xlsx");
        if (exists)
        {
            await File.WriteAllBytesAsync(target, SampleFiles.Workbook(9), Token);
        }

        var isFirst = true;
        var sheet = await EditedSheet.OpenAsync(fixture, Numbers, prepare: file =>
        {
            if (isFirst)
            {
                isFirst = false;
                Hold(file);
            }
        });
        var first = sheet.Tab;
        Enter(sheet, "A1", "10");
        await sheet.SettleAsync();
        await sheet.Window.OpenFilesAsync([fixture.NewFile("c.xlsx", Numbers)]);
        var second = sheet.Window.Workspace.Active!;
        Assert.NotSame(first, second);
        var pick = new SavePick(target, exists);
        Pick(sheet, pick, pick);
        var save = sheet.Window.Saves.SaveAsAsync(first);
        await WaitAsync(() => _written.IsSet);

        var other = sheet.Window.Saves.SaveAsAsync(second);
        await WaitAsync(() => sheet.Window.Host.IsOpen || other.IsCompleted);
        Assert.True(sheet.Window.Host.IsOpen);
        Assert.Equal(SheetsStrings.SaveOpenElsewhere, MessageOf(sheet));
        await ClickAsync(sheet, "PART_Ok");
        await WaitAsync(() => other.IsCompleted);
        Assert.Equal((false, "c.xlsx"), (await other, second.Title));

        _goOn.Set();
        await WaitAsync(() => save.IsCompleted);
        Assert.Equal((true, target, false), (await save, first.Path, first.IsDirty));
        Assert.Equal([10, 2, 3], ColumnA(target));
    }

    // A save that failed leaves the name to the others.
    [AvaloniaFact]
    public async Task ATargetOfASaveThatFailedIsFree()
    {
        using var fixture = new WindowFixture();
        var target = Path.Combine(fixture.Folder, "b.xlsx");
        var isFirst = true;
        var sheet = await EditedSheet.OpenAsync(fixture, Numbers, prepare: file =>
        {
            if (isFirst)
            {
                isFirst = false;
                file.BeforeReplace = static _ => throw new IOException("a broken disk");
            }
        });
        var first = sheet.Tab;
        await sheet.Window.OpenFilesAsync([fixture.NewFile("c.xlsx", Numbers)]);
        var second = sheet.Window.Workspace.Active!;
        Pick(sheet, new SavePick(target, Existed: false), new SavePick(target, Existed: false));
        var save = sheet.Window.Saves.SaveAsAsync(first);
        await ClickAsync(sheet, "PART_Ok");
        await WaitAsync(() => save.IsCompleted);
        var other = sheet.Window.Saves.SaveAsAsync(second);
        await WaitAsync(() => other.IsCompleted || sheet.Window.Host.IsOpen);
        Assert.Equal((false, target), (sheet.Window.Host.IsOpen, second.Path));
    }

    [AvaloniaFact]
    public async Task AFileThatWasDeletedIsWrittenAgainUnderItsName()
    {
        using var fixture = new WindowFixture();
        var sheet = await EditedSheet.OpenAsync(fixture, Numbers);
        var path = sheet.Tab.Path!;
        Enter(sheet, "A1", "10");
        await sheet.SettleAsync();
        File.Delete(path);
        Pick(sheet, new SavePick(path, Existed: false));
        SaveAs(sheet);
        await WaitAsync(() => !sheet.Tab.IsSaving || sheet.Window.Host.IsOpen);
        Assert.False(sheet.Window.Host.IsOpen);
        Assert.Equal((path, false), (sheet.Tab.Path, sheet.Tab.IsDirty));
        Assert.Equal([10, 2, 3], ColumnA(path));
    }

    // Called .xlsx it is one that Excel does not open, so it stays what it is, wherever it goes.
    [AvaloniaTheory]
    [InlineData(XlsxBuilder.TemplateType, "a.xltx", "b.xlsx", "b.xltx")]
    [InlineData(XlsxBuilder.TemplateType, "a.xltx", "b", "b.xltx")]
    [InlineData(XlsxBuilder.MacroTemplateType, "a.xltm", "b.xltx", "b.xltm")]
    [InlineData(XlsxBuilder.AddInType, "a.xlam", "b.xlsm", "b.xlam")]
    [InlineData("application/x-unknown", "a.xlsx", "b.xlam", "b.xlsx")]
    [InlineData("application/x-unknown", "a.kept", "b.xlsx", "b.kept")]
    [InlineData("application/x-unknown", "a", "b.xlsx", "b")]
    public async Task AnEditedFileOfAnyKindThatIsReadOnlyIsKeptInAnotherPlace(string type, string name, string typed, string saved)
    {
        using var fixture = new WindowFixture();
        var file = new XlsxBuilder().Type(type).Sheet("<row r=\"1\"><c r=\"A1\"><v>1</v></c></row>").Build();
        var sheet = await EditedSheet.OpenAsync(fixture, file, name: name);
        var path = sheet.Tab.Path!;
        var target = Path.Combine(fixture.Folder, saved);
        File.SetAttributes(path, FileAttributes.ReadOnly);
        try
        {
            Enter(sheet, "A1", "10");
            Save(sheet);
            await WaitAsync(() => sheet.Window.Host.IsOpen);
            Assert.Equal(SheetsStrings.SaveNotWritable, MessageOf(sheet));
            await ClickAsync(sheet, "PART_Ok");
            await SavedAsync(sheet);

            // What the card says can be done.
            Assert.Null(ReasonOf(sheet, SheetsCommandIds.SaveAs));
            var offered = Pick(sheet, new SavePick(Path.Combine(fixture.Folder, typed), Existed: false));
            SaveAs(sheet);
            await SavedAsync(sheet);
            Assert.Equal([name], offered);
            Assert.Equal((target, false), (sheet.Tab.Path, sheet.Tab.IsDirty));
            Assert.Equal(file, await File.ReadAllBytesAsync(path, Token));
            Assert.Equal(10, ColumnA(target, 1)[0]);
        }
        finally
        {
            File.SetAttributes(path, FileAttributes.Normal);
        }

        // The next save goes there without a question.
        Enter(sheet, "A1", "20");
        Save(sheet);
        await SavedAsync(sheet);
        Assert.Equal(20, ColumnA(target, 1)[0]);
        using var before = XlsxFile.Open(path);
        using var after = XlsxFile.Open(target);
        Assert.Equal(before.Kind, after.Kind);
    }

    [AvaloniaFact]
    public async Task ATemplateThatAnotherProgramChangedCanGoToAnotherPlace()
    {
        using var fixture = new WindowFixture();
        var template = new XlsxBuilder().Type(XlsxBuilder.TemplateType).Sheet("<row r=\"1\"><c r=\"A1\"><v>1</v></c></row>").Build();
        var sheet = await EditedSheet.OpenAsync(fixture, template, name: "a.xltx");
        Enter(sheet, "A1", "10");
        await sheet.SettleAsync();
        await File.WriteAllBytesAsync(sheet.Tab.Path!, template.Append((byte)0).ToArray(), Token);
        Pick(sheet, new SavePick(Path.Combine(fixture.Folder, "b.xltx"), Existed: false));
        Save(sheet);
        await ClickAsync(sheet, "PART_SaveAs");
        await SavedAsync(sheet);
        Assert.Equal(("b.xltx", false), (sheet.Tab.Title, sheet.Tab.IsDirty));
    }

    [AvaloniaTheory]
    [InlineData(XlsxBuilder.MacroType, "a.xlsx", "a.xlsm")]
    [InlineData(XlsxBuilder.WorkbookType, "a.xlsm", "a.xlsx")]
    [InlineData(XlsxBuilder.TemplateType, "a.xlsx", "a.xltx")]
    [InlineData(XlsxBuilder.MacroTemplateType, "a.xltx", "a.xltm")]
    public async Task AFileUnderAWrongNameGetsTheRightOne(string type, string name, string right)
    {
        using var fixture = new WindowFixture();
        var sheet = await EditedSheet.OpenAsync(fixture, new XlsxBuilder().Type(type).Sheet().Build(), name: name, isWhole: false);
        var offered = Pick(sheet, new SavePick(Path.Combine(fixture.Folder, "b"), Existed: false));
        SaveAs(sheet);
        await SavedAsync(sheet);
        Assert.Equal([right], offered);
        Assert.Equal("b" + Path.GetExtension(right), sheet.Tab.Title);
    }

    // The dialog names the kind that comes out of it, and nothing for a file without an extension.
    [AvaloniaTheory]
    [InlineData(XlsxBuilder.WorkbookType, "a.xlsx", "Workbooks", "*.xlsx")]
    [InlineData(XlsxBuilder.MacroType, "a.xlsm", "Workbooks with macros", "*.xlsm")]
    [InlineData(XlsxBuilder.TemplateType, "a.xltx", "Templates", "*.xltx")]
    [InlineData(XlsxBuilder.MacroTemplateType, "a.xltm", "Templates with macros", "*.xltm")]
    [InlineData(XlsxBuilder.AddInType, "a.xlam", "Add-ins", "*.xlam")]
    [InlineData("application/x-unknown", "a.kept", "Files of the same type", "*.kept")]
    [InlineData("application/x-unknown", "a", null, null)]
    public async Task TheDialogOffersTheKindOfTheFile(string type, string name, string? words, string? pattern)
    {
        using var fixture = new WindowFixture();
        var sheet = await EditedSheet.OpenAsync(fixture, new XlsxBuilder().Type(type).Sheet().Build(), name: name, isWhole: false);
        var options = SheetsWindow.SaveOptionsFor(sheet.Tab, onLinux: false);
        var kind = options.FileTypeChoices!.SingleOrDefault();
        Assert.Equal((words, pattern, name), (kind?.Name, kind?.Patterns?[0], options.SuggestedFileName));
        Assert.Equal(pattern?[2..], options.DefaultExtension);
    }

    [AvaloniaTheory]
    [InlineData(XlsxBuilder.WorkbookType, "a.xlsx")]
    [InlineData(XlsxBuilder.AddInType, "a.xlam")]
    [InlineData("application/x-unknown", "a.kept")]
    public async Task TheDialogOfLinuxIsGivenNoExtensionToAddAfterItsQuestion(string type, string name)
    {
        using var fixture = new WindowFixture();
        var sheet = await EditedSheet.OpenAsync(fixture, new XlsxBuilder().Type(type).Sheet().Build(), name: name, isWhole: false);
        var options = SheetsWindow.SaveOptionsFor(sheet.Tab, onLinux: true);
        Assert.Equal((null, name), (options.DefaultExtension, options.SuggestedFileName));

        // A kind without a MIME type gets no filter at all: an empty one shows no file.
        Assert.All(options.FileTypeChoices!, kind => Assert.True(kind is { Patterns: null, MimeTypes.Count: 1 }));
        Assert.Equal(name == "a.kept" ? 0 : 1, options.FileTypeChoices!.Count);
    }

    [AvaloniaFact]
    public async Task ATargetOfAnotherKindOffersAnotherName()
    {
        using var fixture = new WindowFixture();
        var letter = fixture.NewFile("letter.xlsx", SampleFiles.Records(3));
        var content = await File.ReadAllBytesAsync(letter, Token);
        var sheet = await EditedSheet.OpenAsync(fixture, Numbers);
        var free = Path.Combine(fixture.Folder, "b.xlsx");
        Pick(sheet, new SavePick(letter, Existed: true), new SavePick(free, Existed: false));
        SaveAs(sheet);
        await WaitAsync(() => sheet.Window.Host.IsOpen);
        Assert.Equal(SheetsStrings.SaveTargetIsNoWorkbook, MessageOf(sheet));
        await ClickAsync(sheet, "PART_Ok");
        await SavedAsync(sheet);
        Assert.Equal(free, sheet.Tab.Path);
        Assert.Equal(content, await File.ReadAllBytesAsync(letter, Token));
    }

    [AvaloniaFact]
    public async Task ASaveThatIsGivenUpChangesNothing()
    {
        using var fixture = new WindowFixture();
        var sheet = await EditedSheet.OpenAsync(fixture, Numbers);
        Pick(sheet);
        Enter(sheet, "A1", "10");
        SaveAs(sheet);
        await SavedAsync(sheet);
        Assert.Equal((true, "a.xlsx", false), (sheet.Tab.IsDirty, sheet.Tab.Title, sheet.Window.Host.IsOpen));
        Assert.Null(ReasonOf(sheet, SheetsCommandIds.Save));
    }

    [AvaloniaFact]
    public async Task AnEntryThatIsRefusedKeepsTheFileAsItIs()
    {
        using var fixture = new WindowFixture();
        var sheet = await EditedSheet.OpenAsync(fixture, new XlsxBuilder().Sheet("<row r=\"1\"><c r=\"C1\"><f t=\"array\" ref=\"C1:C3\">A1:A3</f><v>1</v></c></row>").Build());
        var content = await File.ReadAllBytesAsync(sheet.Tab.Path!, Token);
        foreach (var (cell, text, reason) in new[] { ("B1", "=1+", SheetsStrings.RefusedBadFormula), ("C2", "7", SheetsStrings.RefusedPartOfArray) })
        {
            sheet.GoTo(cell);
            sheet.Type(text);
            Save(sheet);
            await WaitAsync(() => !sheet.Tab.IsSaving && sheet.Entry is not null);
            Assert.Equal((text, "The workbook was not saved. " + reason), (sheet.Entry?.Text, sheet.Window.Status.Message));
            sheet.Press(PhysicalKey.Escape);
            Assert.Null(sheet.Window.Status.Message);
        }

        Assert.Equal(content, await File.ReadAllBytesAsync(sheet.Tab.Path!, Token));
    }

    // The save waits for the first entry, and meanwhile the box of another is opened: the refused one waits, and the save says that it was given up.
    [AvaloniaTheory]
    [InlineData("en", "The workbook was not saved. C2 was not changed.")]
    [InlineData("de", "Die Arbeitsmappe wurde nicht gespeichert. C2 wurde nicht geändert.")]
    public async Task ASaveThatIsGivenUpForAnEntrySaysSo(string language, string note)
    {
        TestCulture.Use(language);
        using var fixture = new WindowFixture();
        using var gate = new ManualResetEventSlim();
        var sheet = await EditedSheet.OpenAsync(fixture, new XlsxBuilder().Sheet(
            "<row r=\"1\"><c r=\"A1\"><v>1</v></c><c r=\"C1\"><f t=\"array\" ref=\"C1:C3\">A1:A3</f><v>1</v></c></row>").Build());
        var content = await File.ReadAllBytesAsync(sheet.Tab.Path!, Token);
        await sheet.SettleAsync();
        _ = sheet.HoldWorker(gate);
        Enter(sheet, "C2", "7");
        Enter(sheet, "A5", "5");
        Save(sheet);
        sheet.GoTo("A6");
        sheet.Type("6");
        gate.Set();
        await WaitAsync(() => !sheet.Tab.IsSaving);
        Assert.Equal("6", sheet.Entry?.Text);
        Assert.StartsWith(note, sheet.Window.Status.Message, StringComparison.Ordinal);
        Assert.Equal(content, await File.ReadAllBytesAsync(sheet.Tab.Path!, Token));
    }

    [AvaloniaTheory]
    [InlineData("en", "1 cell uses functions Sheets cannot calculate and keeps its last value.")]
    [InlineData("de", "1 Zelle verwendet Funktionen, die Sheets nicht berechnen kann, und behält ihren letzten Wert.")]
    public async Task TheFirstSaveSaysOnceThatCellsKeepTheirValues(string language, string note)
    {
        TestCulture.Use(language);
        using var fixture = new WindowFixture();
        var sheet = await EditedSheet.OpenAsync(fixture, new XlsxBuilder().Sheet("<row r=\"1\"><c r=\"A1\"><v>1</v></c><c r=\"B1\"><f>WEBSERVICE(A1)</f><v>5</v></c></row>").Build());
        Enter(sheet, "A1", "2");
        Save(sheet);
        await SavedAsync(sheet);
        Assert.Equal(note, sheet.Window.Status.Message);
        Enter(sheet, "A1", "3");
        await sheet.SettleAsync();
        Assert.Null(sheet.Window.Status.Message);
        Save(sheet);
        await SavedAsync(sheet);
        Assert.Null(sheet.Window.Status.Message);
    }

    [AvaloniaFact]
    public async Task UndoAfterASaveIsDirtyAgain()
    {
        using var fixture = new WindowFixture();
        var sheet = await EditedSheet.OpenAsync(fixture, Numbers);
        Enter(sheet, "A1", "10");
        Enter(sheet, "A2", "20");
        Save(sheet);
        await SavedAsync(sheet);
        await ExpectAsync(isDirty: false);
        await StepAsync(PhysicalKey.Z, isDirty: true);
        await StepAsync(PhysicalKey.Y, isDirty: false);
        await StepAsync(PhysicalKey.Z, isDirty: true);
        Enter(sheet, "A2", "20");
        await sheet.SettleAsync();
        await ExpectAsync(isDirty: true);

        async Task StepAsync(PhysicalKey key, bool isDirty)
        {
            sheet.Press(key, sheet.Command);
            await sheet.SettleAsync();
            await ExpectAsync(isDirty);
        }

        Task ExpectAsync(bool isDirty)
        {
            Assert.Equal((isDirty, isDirty), (sheet.Tab.IsDirty, sheet.Tab.Chip.IsDirty));
            Assert.Equal(isDirty ? null : "There are no changes to save.", ReasonOf(sheet, SheetsCommandIds.Save));
            return Task.CompletedTask;
        }
    }

    // What the user pasted before he saved is in the file, however long the clipboard takes.
    [AvaloniaFact]
    public async Task APasteThatWaitsForTheClipboardIsInTheFile()
    {
        using var fixture = new WindowFixture();
        var clipboard = new FakeClipboard();
        fixture.BeforeShow += window => window.OpenClipboard = () => clipboard;
        var sheet = await EditedSheet.OpenAsync(fixture, Numbers);
        var gate = new TaskCompletionSource();
        (clipboard.Gate, clipboard.Content) = (gate.Task, new ClipContent("44", null, null));
        sheet.GoTo("A1");
        sheet.Press(PhysicalKey.V, sheet.Command);
        Save(sheet);
        Enter(sheet, "A2", "55");
        gate.SetResult();
        await SavedAsync(sheet);
        Assert.Equal(44, ColumnA(sheet.Tab.Path!)[0]);
        Assert.Equal(("44", "55"), (sheet.Value("A1"), sheet.Value("A2")));
    }

    [Theory]
    [InlineData("en")]
    [InlineData("de")]
    public void EverySaveProblemHasWords(string language)
    {
        TestCulture.Use(language);
        var texts = Enum.GetValues<SaveProblem>().Select(problem => SaveProblems.Reason(problem, "Data!B2")).ToList();
        Assert.Equal(texts.Count, texts.Distinct().Count());
        Assert.All(texts, text => Assert.EndsWith(".", text, StringComparison.Ordinal));
        Assert.All(texts, text => Assert.DoesNotContain("{0}", text, StringComparison.Ordinal));
        Assert.Contains("Data!B2", SaveProblems.Reason(SaveProblem.TableHeader, "Data!B2"), StringComparison.Ordinal);
    }
}
