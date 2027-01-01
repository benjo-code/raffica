using System.Globalization;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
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

/// <summary>New workbooks: how they are made, what they are called and where they go.</summary>
public sealed class NewWorkbookTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static async Task<SheetsTab> UntilThereAsync(SheetsWindow window, int count = 1)
    {
        await WaitAsync(() => window.Workspace.Tabs.Count == count && window.Workspace.Active!.View.Cells.Scene is { Sheet.IsComplete: true });
        Layout(window);
        await WaitAsync(() => window.Workspace.Active!.View.Cells.IsFocused);
        return window.Workspace.Active!;
    }

    [AvaloniaTheory]
    [InlineData("key")]
    [InlineData("plus")]
    [InlineData("tile")]
    public async Task ANewWorkbookIsUntitledAndClean(string way)
    {
        using var fixture = new WindowFixture();
        var window = fixture.Show();
        Layout(window);
        Assert.True(window.IsStartShown);
        switch (way)
        {
            case "key":
                Press(window, PhysicalKey.N, RawInputModifiers.Control);
                break;
            case "plus":
                Click(Named<Button>(window.Bar.Tabs, "PART_New"));
                break;
            default:
                Click(window.Start.GetVisualDescendants().OfType<Button>().Single(b => b.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "Blank workbook")));
                break;
        }

        var tab = await UntilThereAsync(window);
        Assert.Equal((null, "Untitled", "Untitled.xlsx", false, false), (tab.Path, tab.Title, tab.SuggestedName, tab.IsDirty, tab.Chip.IsDirty));
        Assert.Equal((false, "Untitled - Raffica Sheets"), (window.IsStartShown, window.Title));
        Assert.Equal(["Sheet1"], tab.Session.Outline.Sheets.Select(s => s.Name));

        // It has no file that could be opened again.
        await WaitAsync(() => window.Start.Recent is not null);
        Assert.Empty(window.Start.Recent!);

        // It goes without a word.
        window.RunCommand(SheetsCommandIds.CloseTab);
        Pump();
        Assert.Equal((0, false), (window.Workspace.Tabs.Count, window.Host.IsOpen));
    }

    [AvaloniaFact]
    public async Task TheNextOneHasTheNextFreeNumber()
    {
        TestCulture.Use("de");
        using var fixture = new WindowFixture();
        var window = await fixture.ShowWithAsync(fixture.NewFile("Unbenannt.xlsx"));
        for (var i = 2; i <= 4; i++)
        {
            window.RunCommand(SheetsCommandIds.New);
            await UntilThereAsync(window, i);
        }

        Assert.Equal(["Unbenannt.xlsx", "Unbenannt", "Unbenannt 2", "Unbenannt 3"], window.Workspace.Tabs.Select(t => t.Title));
        Assert.Equal("Tabelle1", window.Workspace.Active!.Session.Outline.Sheets[0].Name);
        window.Workspace.Close(window.Workspace.Tabs[2]);
        window.RunCommand(SheetsCommandIds.New);
        await UntilThereAsync(window, 4);
        Assert.Equal("Unbenannt 2", window.Workspace.Active!.Title);
    }

    [AvaloniaFact]
    public async Task TheFirstSaveAsksForAName()
    {
        using var fixture = new WindowFixture();
        var window = fixture.Show();
        window.RunCommand(SheetsCommandIds.New);
        var sheet = new EditedSheet(window, await UntilThereAsync(window));
        var target = Path.Combine(fixture.Folder, "plan.xlsx");
        var offered = new List<string>();
        window.SavePicker = tab =>
        {
            offered.Add(tab.SuggestedName);
            return Task.FromResult<SavePick?>(new SavePick(Path.Combine(fixture.Folder, "plan"), Existed: false));
        };
        sheet.Type("12");
        window.RunCommand(SheetsCommandIds.Save);
        await WaitAsync(() => sheet.Tab is { Path: not null, IsSaving: false });
        Assert.Equal(["Untitled.xlsx"], offered);
        Assert.Equal((target, "plan.xlsx", false, "plan.xlsx - Raffica Sheets"), (sheet.Tab.Path, sheet.Tab.Title, sheet.Tab.IsDirty, window.Title));
        await WaitAsync(() => window.Start.Recent is { Count: 1 });
        Assert.Equal(target, window.Start.Recent![0].Path);
        using (var file = XlsxFile.Open(target))
        {
            file.ReadAll(Token);
            Assert.Equal(12, file.Workbook.Sheets[0].Cells.Get(0, 0).Number);
        }

        // Its name is free again.
        window.RunCommand(SheetsCommandIds.New);
        Assert.Equal("Untitled", (await UntilThereAsync(window, 2)).Title);
    }

    // A clean one can be saved too: it is in no file yet.
    [AvaloniaFact]
    public async Task ANewWorkbookCanBeSavedAsItIs()
    {
        using var fixture = new WindowFixture();
        var window = fixture.Show();
        window.RunCommand(SheetsCommandIds.New);
        var tab = await UntilThereAsync(window);
        var target = Path.Combine(fixture.Folder, "plan.xlsx");
        window.SavePicker = _ => Task.FromResult<SavePick?>(new SavePick(target, Existed: false));
        window.RunCommand(SheetsCommandIds.Save);
        await WaitAsync(() => tab is { Path: not null, IsSaving: false });
        Assert.True(File.Exists(target));
    }

    // An entry that is refused would be behind the new workbook.
    [AvaloniaFact]
    public async Task AnOpenEntryEndsFirst()
    {
        using var fixture = new WindowFixture();
        var sheet = await EditedSheet.OpenAsync(fixture, SampleFiles.Workbook(3));
        sheet.Type("=1+");
        sheet.Press(PhysicalKey.N, sheet.Command);
        await Task.Delay(100, Token);
        Pump();
        Assert.Equal((1, "=1+", SheetsStrings.RefusedBadFormula), (sheet.Window.Workspace.Tabs.Count, sheet.Entry?.Text, sheet.Window.Status.Message));
        sheet.Press(PhysicalKey.Escape);
        sheet.Type("9");
        sheet.Press(PhysicalKey.N, sheet.Command);
        await UntilThereAsync(sheet.Window, 2);
        Assert.Equal((null, true), (sheet.Entry, sheet.Tab.IsDirty));
    }

    [AvaloniaTheory]
    [InlineData("en-US", 1)]
    [InlineData("de-DE", 9)]
    public async Task ThePaperIsThatOfTheRegion(string culture, int paper)
    {
        using var fixture = new WindowFixture();
        var window = fixture.Show();
        window.PaperRegion = new RegionInfo(culture);
        window.RunCommand(SheetsCommandIds.New);
        var tab = await UntilThereAsync(window);
        var target = Path.Combine(fixture.Folder, "plan.xlsx");
        window.SavePicker = _ => Task.FromResult<SavePick?>(new SavePick(target, Existed: false));
        window.RunCommand(SheetsCommandIds.Save);
        await WaitAsync(() => tab is { Path: not null, IsSaving: false });
        using var zip = System.IO.Compression.ZipFile.OpenRead(target);
        using var reader = new StreamReader(zip.GetEntry("xl/worksheets/sheet1.xml")!.Open());
        Assert.Contains($"paperSize=\"{paper}\"", await reader.ReadToEndAsync(Token), StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public async Task AWindowThatClosesMakesNoWorkbook()
    {
        using var fixture = new WindowFixture();
        var window = fixture.Show();
        window.RunCommand(SheetsCommandIds.New);
        window.Close();
        await Task.Delay(100, Token);
        Pump();
        Assert.Empty(window.Workspace.Tabs);
        Assert.IsType<DialogHost>(window.Content);
        Assert.DoesNotContain(window.Bar.Tabs.Items, static chip => chip is DocumentTab { IsDirty: true });
    }
}
