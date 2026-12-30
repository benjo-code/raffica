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

    // What a catalog may hold: the gesture of a menu item must be written as the text of the tooltip is.
    [Theory]
    [InlineData("Ctrl+0", Key.D0, KeyModifiers.Control, "Strg+0")]
    [InlineData("Ctrl+1", Key.D1, KeyModifiers.Control, "Strg+1")]
    [InlineData("Ctrl+2", Key.D2, KeyModifiers.Control, "Strg+2")]
    [InlineData("Ctrl+Shift+9", Key.D9, KeyModifiers.Control | KeyModifiers.Shift, "Strg+Umschalt+9")]
    [InlineData("Ctrl++", Key.OemPlus, KeyModifiers.Control, "Strg++")]
    [InlineData("Ctrl+-", Key.OemMinus, KeyModifiers.Control, "Strg+-")]
    [InlineData("Ctrl+,", Key.OemComma, KeyModifiers.Control, "Strg+,")]
    [InlineData("Ctrl+.", Key.OemPeriod, KeyModifiers.Control, "Strg+.")]
    [InlineData("Ctrl+;", Key.OemSemicolon, KeyModifiers.Control, "Strg+;")]
    [InlineData("Ctrl+:", Key.OemSemicolon, KeyModifiers.Control | KeyModifiers.Shift, "Strg+:")]
    [InlineData("Ctrl+[", Key.OemOpenBrackets, KeyModifiers.Control, "Strg+[")]
    [InlineData("Ctrl+]", Key.OemCloseBrackets, KeyModifiers.Control, "Strg+]")]
    [InlineData("Alt+Shift+Up", Key.Up, KeyModifiers.Alt | KeyModifiers.Shift, "Alt+Umschalt+Up")]
    [InlineData("Alt+Shift+Left", Key.Left, KeyModifiers.Alt | KeyModifiers.Shift, "Alt+Umschalt+Left")]
    [InlineData("Ctrl+PageUp", Key.PageUp, KeyModifiers.Control, "Strg+PageUp")]
    [InlineData("Ctrl+PageDown", Key.PageDown, KeyModifiers.Control, "Strg+PageDown")]
    [InlineData("Ctrl+Enter", Key.Enter, KeyModifiers.Control, "Strg+Eingabe")]
    [InlineData("Shift+Delete", Key.Delete, KeyModifiers.Shift, "Umschalt+Entf")]
    [InlineData("Ctrl+Tab", Key.Tab, KeyModifiers.Control, "Strg+Tab")]
    [InlineData("F3", Key.F3, KeyModifiers.None, "F3")]
    [InlineData("F12", Key.F12, KeyModifiers.None, "F12")]
    [InlineData("Esc", Key.Escape, KeyModifiers.None, "Esc")]
    public void AGestureReadFromATextIsWrittenLikeTheText(string shortcut, Key key, KeyModifiers modifiers, string german)
    {
        var gesture = KeyNames.Parse(shortcut);
        Assert.Equal(new KeyGesture(key, modifiers), gesture);
        Assert.Equal(german, KeyNames.Format(gesture!, De, macOs: false));
        Assert.Equal(KeyNames.Format(shortcut, En, macOs: false), KeyNames.Format(gesture!, En, macOs: false));
        Assert.Equal(KeyNames.Format(shortcut, De, macOs: true), KeyNames.Format(gesture!, De, macOs: true));
    }

    [Theory]
    [InlineData("Meta+0", "⌘0")]
    [InlineData("Meta+1", "⌘1")]
    [InlineData("Meta+2", "⌘2")]
    [InlineData("Meta++", "⌘+")]
    [InlineData("Meta+Alt+F", "⌥⌘F")]
    [InlineData("Meta+Shift+R", "⇧⌘R")]
    public void AGestureReadFromAMacTextIsWrittenLikeTheText(string shortcut, string expected) =>
        Assert.Equal(expected, KeyNames.Format(KeyNames.Parse(shortcut)!, De, macOs: true));

    [Theory]
    [InlineData("")]
    [InlineData("Ctrl")]
    [InlineData("Ctrl+Banane")]
    [InlineData("Ctrl+12")]
    [InlineData("Ctrl+A+B")]
    public void ATextThatNamesNoKeyIsNoGesture(string shortcut) => Assert.Null(KeyNames.Parse(shortcut));

    [Fact]
    public void ThePublicOverloadsUseThePlatformOfTheProcess()
    {
        var expected = OperatingSystem.IsMacOS() ? "⌃K" : "Strg+K";
        Assert.Equal(expected, KeyNames.Format("Ctrl+K", De));
        Assert.Equal(expected, KeyNames.Format(new KeyGesture(Key.K, KeyModifiers.Control), De));
    }
}
