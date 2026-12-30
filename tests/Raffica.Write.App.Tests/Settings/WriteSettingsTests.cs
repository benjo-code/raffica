using System.Globalization;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using Raffica.Core.Viewing;
using Raffica.Hosting;
using Raffica.Hosting.Recovery;
using Raffica.TestSupport;
using Raffica.Write;
using Raffica.Write.Settings;
using Raffica.WriteApp.Tests.Documents;
using Xunit;
using ShellSettingsStore = Raffica.Shell.Frame.SettingsStore;

namespace Raffica.WriteApp.Tests.Settings;

public sealed class WriteSettingsTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("raffica-write-settings-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private string FilePath => Path.Combine(_folder, "write-settings.json");

    [Fact]
    public void AMissingFileGivesTheDefaults() =>
        Assert.Equal(new WriteSettings(WriteView.Page, ZoomMode.FitWidth), new WriteSettingsStore(FilePath).Load());

    [Fact]
    public void ASavedFileComesBackAsItWas()
    {
        var store = new WriteSettingsStore(FilePath);
        Assert.True(store.TrySave(new WriteSettings(WriteView.Writing, ZoomMode.FitPage)));

        Assert.Equal(new WriteSettings(WriteView.Writing, ZoomMode.FitPage), new WriteSettingsStore(FilePath).Load());
        Assert.Contains("Writing", File.ReadAllText(FilePath), StringComparison.Ordinal);
    }

    [Fact]
    public void SpellingIsOnByDefaultAndTheChoiceIsSaved()
    {
        Assert.True(WriteSettings.Default.Spelling);
        Assert.True(new WriteSettingsStore(FilePath).Load().Spelling);
        File.WriteAllText(FilePath, "{ \"DefaultView\": \"Writing\" }");
        Assert.True(new WriteSettingsStore(FilePath).Load().Spelling);

        var store = new WriteSettingsStore(FilePath);
        Assert.True(store.TrySave(WriteSettings.Default with { Spelling = false }));

        Assert.False(new WriteSettingsStore(FilePath).Load().Spelling);
    }

    [Fact]
    public void TheNameIsSavedInTheSettings()
    {
        var store = new WriteSettingsStore(FilePath);
        Assert.True(store.TrySave(WriteSettings.Default with { AuthorName = "Ada Lovelace", AuthorInitials = "AL" }));

        var loaded = new WriteSettingsStore(FilePath).Load();
        Assert.Equal("Ada Lovelace", loaded.AuthorName);
        Assert.Equal("AL", loaded.AuthorInitials);
    }

    [Fact]
    public void ControlCharactersInAHandEditedNameAreRepairedOnLoad()
    {
        File.WriteAllText(FilePath, "{ \"AuthorName\": \"A\\u0000B\\u0001\\nC\\tD\", \"AuthorInitials\": \"\\u0001\\u0002\" }");

        var loaded = new WriteSettingsStore(FilePath).Load();
        Assert.Equal("A B C D", loaded.AuthorName);
        Assert.Equal(string.Empty, loaded.AuthorInitials);
        Assert.Equal("ab", new WriteSettings(AuthorName: "a\uD800b").Normalized().AuthorName.Replace(" ", string.Empty));

        var store = new WriteSettingsStore(FilePath);
        Assert.True(store.TrySave(WriteSettings.Default with { AuthorName = "X\u0000Y\nZ", AuthorInitials = "X\u0001" }));
        Assert.Equal(("X Y Z", "X"), (new WriteSettingsStore(FilePath).Load().AuthorName, new WriteSettingsStore(FilePath).Load().AuthorInitials));
    }

    [Fact]
    public void AFileWithoutANameAsksAndAHandEditedNameIsTrimmedAndCapped()
    {
        File.WriteAllText(FilePath, "{ \"DefaultView\": \"Page\" }");
        Assert.Equal(string.Empty, new WriteSettingsStore(FilePath).Load().AuthorName);

        var edited = new WriteSettings(AuthorName: "  " + new string('a', 300) + "  ", AuthorInitials: " " + new string('b', 30)).Normalized();
        Assert.Equal(255, edited.AuthorName.Length);
        Assert.Equal(9, edited.AuthorInitials.Length);
        Assert.Equal(string.Empty, new WriteSettings(AuthorName: "   ").Normalized().AuthorName);
    }

    [Theory]
    [InlineData("{ \"DefaultView\": \"Nonsense\" }")]
    [InlineData("not json at all")]
    [InlineData("[1, 2]")]
    public void ACorruptFileGivesTheDefaultsAndIsKeptOnceOnRequest(string text)
    {
        File.WriteAllText(FilePath, text);

        Assert.Equal(WriteSettings.Default, new WriteSettingsStore(FilePath).Load());
        Assert.False(File.Exists(FilePath + ".bad"));
        Assert.Equal(WriteSettings.Default, new WriteSettingsStore(FilePath).Load(keepBackup: true));
        Assert.True(File.Exists(FilePath + ".bad"));
    }

    [Fact]
    public void AValueOutOfRangeIsRepaired()
    {
        File.WriteAllText(FilePath, "{ \"DefaultView\": \"Writing\", \"DefaultZoomMode\": \"Free\" }");
        Assert.Equal(new WriteSettings(WriteView.Writing, ZoomMode.FitWidth), new WriteSettingsStore(FilePath).Load());

        Assert.Equal(WriteView.Page, new WriteSettings((WriteView)99).Normalized().DefaultView);
        Assert.Equal(ZoomMode.FitWidth, new WriteSettings(WriteView.Page, (ZoomMode)99).Normalized().DefaultZoomMode);
    }

    [Fact]
    public void TheDefaultScalingIsActualSize()
    {
        // Write prints at actual size by default (the PDF app keeps fit to paper), with no printer remembered.
        Assert.Equal(Raffica.Core.Printing.PrintScaling.ActualSize, WriteSettings.Default.PrintScaling);
        Assert.Equal(string.Empty, WriteSettings.Default.LastPrinter);
        Assert.Equal(Raffica.Core.Printing.PrintScaling.ActualSize, new WriteSettingsStore(FilePath).Load().PrintScaling);

        // An unknown value (a number no member has) and a missing printer name are repaired to the defaults.
        File.WriteAllText(FilePath, "{ \"PrintScaling\": 42, \"LastPrinter\": null }");
        var loaded = new WriteSettingsStore(FilePath).Load();
        Assert.Equal(Raffica.Core.Printing.PrintScaling.ActualSize, loaded.PrintScaling);
        Assert.Equal(string.Empty, loaded.LastPrinter);
        Assert.Equal(Raffica.Core.Printing.PrintScaling.ActualSize, (WriteSettings.Default with { PrintScaling = (Raffica.Core.Printing.PrintScaling)99 }).Normalized().PrintScaling);

        // A chosen scaling and printer come back as they were.
        var store = new WriteSettingsStore(FilePath);
        Assert.True(store.TrySave(WriteSettings.Default with { PrintScaling = Raffica.Core.Printing.PrintScaling.FitToPaper, LastPrinter = "Office" }));
        loaded = new WriteSettingsStore(FilePath).Load();
        Assert.Equal(Raffica.Core.Printing.PrintScaling.FitToPaper, loaded.PrintScaling);
        Assert.Equal("Office", loaded.LastPrinter);
    }

    [Fact]
    public void AnOversizedFileIsNotReadAndTheFolderIsMadeOnSave()
    {
        File.WriteAllText(FilePath, new string(' ', 2 * 1024 * 1024));
        Assert.Equal(WriteSettings.Default, new WriteSettingsStore(FilePath).Load());

        var nested = Path.Combine(_folder, "a", "b", "write-settings.json");
        Assert.True(new WriteSettingsStore(nested).TrySave(WriteSettings.Default));
        Assert.True(File.Exists(nested));
    }

    // The dialog of a real window (Task 7 of milestone 4.3c).

    internal static CheckBox AutosaveBox(WriteWindow window) =>
        window.Host.ActiveDialog!.GetVisualDescendants().OfType<CheckBox>().Single(c => c.Name == "PART_Autosave");

    internal static void OpenSettings(WriteWindow window)
    {
        window.Settings.Open();
        WindowFixture.Pump();
        Assert.True(window.Host.IsOpen);
    }

    [AvaloniaTheory]
    [InlineData("en", "Keep a recovery copy of unsaved work")]
    [InlineData("de", "Wiederherstellungskopie ungespeicherter Arbeit anlegen")]
    public void TheDialogShowsTheAutosaveRowWithWritesLabel(string language, string expected)
    {
        var previous = WriteStrings.Culture;
        WriteStrings.Culture = CultureInfo.GetCultureInfo(language);
        try
        {
            using var fixture = new WindowFixture();
            var window = fixture.Show();

            OpenSettings(window);

            var box = AutosaveBox(window);
            Assert.Equal(expected, box.Content);
            Assert.True(box.IsChecked);
        }
        finally
        {
            WriteStrings.Culture = previous;
        }
    }

    [AvaloniaFact]
    public void ConfirmingStoresTheValue()
    {
        using var fixture = new WindowFixture();
        var window = fixture.Show();
        OpenSettings(window);

        AutosaveBox(window).IsChecked = false;
        SaveHarness.Click(window, "PART_Ok");

        Assert.False(window.Settings.Shell.Autosave);
        Assert.False(new ShellSettingsStore(AppFiles.Write.ShellPathFor(fixture.SettingsFile)).Load().Autosave);

        // Cancel keeps what is stored.
        OpenSettings(window);
        Assert.False(AutosaveBox(window).IsChecked);
        AutosaveBox(window).IsChecked = true;
        SaveHarness.Click(window, "PART_Cancel");
        Assert.False(window.Settings.Shell.Autosave);
    }

    [AvaloniaFact]
    public async Task TurningItOffStopsTheSchedulerWithoutDeletingCopies()
    {
        using var fixture = new WindowFixture();
        var clock = new ManualRecoveryClock();
        var window = fixture.Show();
        window.RecoveryClockFactory = () => clock;
        var (tab, _) = await SaveHarness.OpenCopyAsync(fixture, window);
        SaveHarness.Edit(tab);
        clock.Fire();
        await SaveHarness.AwaitAsync(window.Autosave!.WhenIdleAsync());
        var store = new RecoveryStore(window.RecoveryFolder, ".docx");
        var entries = Assert.Single(store.List().Entries);

        OpenSettings(window);
        AutosaveBox(window).IsChecked = false;
        SaveHarness.Click(window, "PART_Ok");
        SaveHarness.Edit(tab, "more");
        clock.Fire();
        await SaveHarness.AwaitAsync(window.Autosave.WhenIdleAsync());

        // The copy stays, and no new revision of it was written.
        var after = Assert.Single(store.List().Entries);
        Assert.Equal(entries, after);

        OpenSettings(window);
        AutosaveBox(window).IsChecked = true;
        SaveHarness.Click(window, "PART_Ok");
        clock.Fire();
        await SaveHarness.AwaitAsync(window.Autosave.WhenIdleAsync());
        Assert.Single(store.List().Entries);
    }
}
