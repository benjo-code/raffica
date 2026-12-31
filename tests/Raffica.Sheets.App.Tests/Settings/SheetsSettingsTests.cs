using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using Raffica.Hosting;
using Raffica.Sheets.Commands;
using Raffica.Sheets.Settings;
using Raffica.Shell;
using Raffica.Shell.Frame;
using Xunit;
using static Raffica.SheetsApp.Tests.WindowFixture;

namespace Raffica.SheetsApp.Tests.Settings;

public sealed class SheetsSettingsTests : IDisposable
{
    private readonly WindowFixture _fixture = new();

    public void Dispose() => _fixture.Dispose();

    private string AppPath => AppFiles.Sheets.AppSettingsPathFor(_fixture.SettingsFile);

    [Fact]
    public void SettingsKeepTheirValues()
    {
        var store = new SheetsSettingsStore(_fixture.SettingsFile);
        Assert.Equal(new SheetsSettings(ShowNavigator: false), store.App);
        Assert.Equal(new ShellSettings(), store.Shell);
        var shell = store.Shell with { Theme = ThemeMode.Dark, Language = "de", CompactCommandBar = true, TabsOnly = true };

        Assert.True(store.TrySave(new SheetsSettings(ShowNavigator: true)));
        Assert.True(store.TrySave(shell));

        var again = new SheetsSettingsStore(_fixture.SettingsFile);
        Assert.Equal(new SheetsSettings(ShowNavigator: true), again.App);
        Assert.Equal(shell, again.Shell);
    }

    [Theory]
    [InlineData("not json at all")]
    [InlineData("null")]
    [InlineData("[1, 2]")]
    [InlineData("{ \"ShowNavigator\": \"perhaps\" }")]
    public void ADamagedFileGivesTheDefaults(string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(AppPath)!);
        File.WriteAllText(AppPath, text);
        Assert.Equal(new SheetsSettings(), new SheetsSettingsStore(_fixture.SettingsFile).App);
    }

    [Fact]
    public void ASaveThatChangesNothingWritesNoFile()
    {
        var store = new SheetsSettingsStore(_fixture.SettingsFile);
        Assert.True(store.TrySave(store.Shell));
        Assert.True(store.TrySave(store.App));
        Assert.False(File.Exists(_fixture.SettingsFile));
        Assert.False(File.Exists(AppPath));
    }

    [Fact]
    public void AFileThatCannotBeWrittenKeepsTheValueForThisRun()
    {
        Directory.CreateDirectory(AppPath);
        var store = new SheetsSettingsStore(_fixture.SettingsFile);
        Assert.False(store.TrySave(new SheetsSettings(ShowNavigator: true)));
        Assert.True(store.App.ShowNavigator);
    }

    [AvaloniaFact]
    public void TheDialogAppliesTheChoiceAndTheNextWindowStartsWithIt()
    {
        var window = _fixture.Show();
        window.RunCommand(SheetsCommandIds.Settings);
        var card = Card(window);

        // It is about the copies: no file of the user is ever saved by itself.
        var copies = Named<CheckBox>(card, "PART_Autosave");
        Assert.Equal(("Keep a recovery copy of unsaved work", true, true), (copies.Content, copies.IsEffectivelyVisible, copies.IsChecked));
        copies.IsChecked = false;
        Named<CheckBox>(card, "PART_Compact").IsChecked = true;
        Click(Named<Button>(card, "PART_Ok"));

        Assert.False(window.Host.IsOpen);
        Assert.True(window.Ribbon.IsCompact);
        Assert.True(window.Frame.IsCompact);
        var next = _fixture.Show();
        Assert.True(next.Ribbon.IsCompact);
        Assert.False(new SheetsSettingsStore(_fixture.SettingsFile).Shell.Autosave);
    }

    [AvaloniaFact]
    public void TabsOnlyIsRememberedAndTheDialogKeepsIt()
    {
        var window = _fixture.Show();
        window.HideStart();
        Layout(window);
        Click(window.Ribbon.TabRow.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "PART_TabsOnly"));
        window.RunCommand(SheetsCommandIds.Settings);
        Click(Named<Button>(Card(window), "PART_Ok"));

        Assert.True(new SheetsSettingsStore(_fixture.SettingsFile).Shell.TabsOnly);
        Assert.True(_fixture.Show().Ribbon.IsTabsOnly);
    }
}
