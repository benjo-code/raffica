using System.Globalization;
using Avalonia.Input;
using Raffica.Shell.Localization;
using Xunit;

namespace Raffica.Shell.Tests.Localization;

public sealed class KeyNamesTests
{
    private static readonly CultureInfo De = CultureInfo.GetCultureInfo("de");
    private static readonly CultureInfo En = CultureInfo.GetCultureInfo("en");

    // Fails without KeyNames: a pass-through would leave "Ctrl+K".
    [Fact]
    public void GermanNamesCtrlAsStrg()
    {
        Assert.Equal("Strg+K", KeyNames.Format("Ctrl+K", De, macOs: false));
        Assert.Equal("Strg+S", KeyNames.Format(new KeyGesture(Key.S, KeyModifiers.Control), De, macOs: false));
    }

    [Fact]
    public void GermanShift()
    {
        Assert.Equal("Umschalt+F6", KeyNames.Format("Shift+F6", De, macOs: false));
        Assert.Equal("Strg+Umschalt+E", KeyNames.Format(new KeyGesture(Key.E, KeyModifiers.Control | KeyModifiers.Shift), De, macOs: false));
    }

    [Fact]
    public void GermanDeleteEscAndEnter()
    {
        Assert.Equal("Entf", KeyNames.Format("Delete", De, macOs: false));
        Assert.Equal("Esc", KeyNames.Format("Escape", De, macOs: false));
        Assert.Equal("Alt+Eingabe", KeyNames.Format("Alt+Enter", De, macOs: false));
        Assert.Equal("Entf", KeyNames.Format(new KeyGesture(Key.Delete), De, macOs: false));
    }

    // Fails if English were routed through the German table.
    [Fact]
    public void EnglishStaysCtrl()
    {
        Assert.Equal("Ctrl+Shift+E", KeyNames.Format("Ctrl+Shift+E", En, macOs: false));
        Assert.Equal("Ctrl+K", KeyNames.Format(new KeyGesture(Key.K, KeyModifiers.Control), En, macOs: false));
        Assert.Equal("Delete", KeyNames.Format("Delete", En, macOs: false));
    }

    [Fact]
    public void MacUsesSymbols()
    {
        foreach (var culture in new[] { En, De })
        {
            Assert.Equal("⌘K", KeyNames.Format("Meta+K", culture, macOs: true));
            Assert.Equal("⇧⌘G", KeyNames.Format("Shift+Cmd+G", culture, macOs: true));
            Assert.Equal("⌥⌘X", KeyNames.Format(new KeyGesture(Key.X, KeyModifiers.Meta | KeyModifiers.Alt), culture, macOs: true));
        }
    }

    // macOS has one order of the modifiers (Control, Option, Shift, Command); the English text of a catalog names Command first.
    [Theory]
    [InlineData("Meta+Shift+K", "⇧⌘K")]
    [InlineData("Meta+Shift+Z", "⇧⌘Z")]
    [InlineData("Meta+Alt+X", "⌥⌘X")]
    [InlineData("Shift+Ctrl+G", "⌃⇧G")]
    [InlineData("Command+Option+Control+K", "⌃⌥⌘K")]
    [InlineData("Alt+Home", "⌥Home")]
    [InlineData("Meta++", "⌘+")]
    [InlineData("Meta+Shift++", "⇧⌘+")]
    public void MacOrdersTheModifiersOfAText(string shortcut, string expected)
    {
        Assert.Equal(expected, KeyNames.Format(shortcut, En, macOs: true));
        Assert.Equal(expected, KeyNames.Format(shortcut, De, macOs: true));
    }

    [Fact]
    public void MacWritesAllFourModifiersInOneOrderWhateverOrderTheyComeIn()
    {
        string[] modifiers = ["Ctrl", "Alt", "Shift", "Meta"];
        var orders =
            (from a in modifiers
             from b in modifiers
             from c in modifiers
             from d in modifiers
             let order = new[] { a, b, c, d }
             where order.Distinct().Count() == 4
             select string.Join('+', order) + "+K").ToList();

        Assert.Equal(24, orders.Count);
        Assert.All(orders, shortcut => Assert.Equal("⌃⌥⇧⌘K", KeyNames.Format(shortcut, En, macOs: true)));
        var all = new KeyGesture(Key.K, KeyModifiers.Meta | KeyModifiers.Shift | KeyModifiers.Alt | KeyModifiers.Control);
        Assert.Equal("⌃⌥⇧⌘K", KeyNames.Format(all, En, macOs: true));
    }

    [Fact]
    public void WindowsAndLinuxKeepTheOrderOfTheText()
    {
        Assert.Equal("Meta+Shift+K", KeyNames.Format("Meta+Shift+K", En, macOs: false));
        Assert.Equal("Umschalt+Strg+E", KeyNames.Format("Shift+Ctrl+E", De, macOs: false));
        Assert.Equal("Shift+Alt+Ctrl+K", KeyNames.Format("Shift+Alt+Ctrl+K", En, macOs: false));
    }

    [Fact]
    public void UnknownKeyIsPassedThrough()
    {
        Assert.Equal("Strg+Banane", KeyNames.Format("Ctrl+Banane", De, macOs: false));
        Assert.Equal("F12", KeyNames.Format("F12", De, macOs: false));
        Assert.Equal("", KeyNames.Format("", De, macOs: false));
    }

    [Fact]
    public void ThePublicOverloadsUseThePlatformOfTheProcess()
    {
        var expected = OperatingSystem.IsMacOS() ? "⌃K" : "Strg+K";
        Assert.Equal(expected, KeyNames.Format("Ctrl+K", De));
        Assert.Equal(expected, KeyNames.Format(new KeyGesture(Key.K, KeyModifiers.Control), De));
    }
}
