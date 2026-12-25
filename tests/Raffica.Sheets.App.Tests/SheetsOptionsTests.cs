using Raffica.Sheets;
using Raffica.Shell;
using Xunit;

namespace Raffica.SheetsApp.Tests;

public sealed class SheetsOptionsTests
{
    [Fact]
    public void TheSwitchesAreReadAndEverythingElseIsAFile()
    {
        var options = SheetsOptions.Parse(["a.xlsx", "--lang", "de", "--theme", "dark", "--high-contrast", "--settings-file", "s.json", "-psn_0_12345", "--print-string", "TabHome", "b.csv"]);
        Assert.Equal(["a.xlsx", "b.csv"], options.Files);
        Assert.Equal("de", options.Lang);
        Assert.Equal(ThemeMode.Dark, options.Theme);
        Assert.True(options.HighContrast);
        Assert.Equal("s.json", options.SettingsFile);
        Assert.Equal("TabHome", options.PrintString);
    }

    [Fact]
    public void WithoutSwitchesTheStoredSettingsDecide()
    {
        var options = SheetsOptions.Parse([]);
        Assert.Empty(options.Files);
        Assert.Null(options.Lang);
        Assert.Null(options.Theme);
        Assert.False(options.HighContrast);
        Assert.Null(options.SettingsFile);
        Assert.Null(options.PrintString);
    }

    [Theory]
    [InlineData("--lang", "fr")]
    [InlineData("--theme", "blue")]
    [InlineData("--bogus", null)]
    [InlineData("--lang", null)]
    [InlineData("--settings-file", null)]
    [InlineData("--print-string", null)]
    public void AnInvalidSwitchThrows(string name, string? value) =>
        Assert.Throws<ArgumentException>(() => SheetsOptions.Parse(value is null ? [name] : [name, value]));
}
