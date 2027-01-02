using System.Reflection;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using Raffica.Sheets;
using Raffica.Sheets.Commands;
using Raffica.Shell.Frame;
using Raffica.Shell.Localization;
using Xunit;
using static Raffica.SheetsApp.Tests.WindowFixture;

namespace Raffica.SheetsApp.Tests.Commands;

public sealed class SheetsCommandTests
{
    private const KeyModifiers Ctrl = KeyModifiers.Control;
    private const KeyModifiers Meta = KeyModifiers.Meta;

    private static string[] AllIds() =>
        [.. typeof(SheetsCommandIds).GetFields(BindingFlags.Public | BindingFlags.Static).Where(f => f.IsLiteral).Select(f => (string)f.GetRawConstantValue()!)];

    private static CommandDefinition CommandOf(SheetsWindow window, string id) =>
        window.Ribbon.Definition!.Tabs.SelectMany(t => t.Groups).SelectMany(g => g.Commands).Single(c => c.Id == id);

    [Fact]
    public void EveryCommandIsInTheCatalogOnceAndTheTabsHaveTheirLetters()
    {
        Assert.Equal(AllIds().Order(StringComparer.Ordinal), SheetsCommandCatalog.Commands.Select(c => c.Id).Order(StringComparer.Ordinal));
        Assert.Equal(["H", "D", "V"], SheetsCommandCatalog.Tabs.Select(t => t.Letter));
    }

    [Theory]
    [InlineData(SheetsCommandIds.Open, "Ctrl+O", "Meta+O")]
    [InlineData(SheetsCommandIds.New, "Ctrl+N", "Meta+N")]
    [InlineData(SheetsCommandIds.Save, "Ctrl+S", "Meta+S")]
    [InlineData(SheetsCommandIds.SaveAs, "Ctrl+Shift+S", "Meta+Shift+S")]
    [InlineData(SheetsCommandIds.CloseTab, "Ctrl+W", "Meta+W")]
    [InlineData(SheetsCommandIds.Settings, "Ctrl+,", "Meta+,")]
    [InlineData(SheetsCommandIds.Undo, "Ctrl+Z", "Meta+Z")]
    [InlineData(SheetsCommandIds.Redo, "Ctrl+Y", "Meta+Shift+Z")]
    [InlineData(SheetsCommandIds.Cut, "Ctrl+X", "Meta+X")]
    [InlineData(SheetsCommandIds.Copy, "Ctrl+C", "Meta+C")]
    [InlineData(SheetsCommandIds.Paste, "Ctrl+V", "Meta+V")]
    [InlineData(SheetsCommandIds.GoTo, "F5", "F5")]
    [InlineData(SheetsCommandIds.PreviousSheet, "Ctrl+PageUp", "Ctrl+PageUp")]
    [InlineData(SheetsCommandIds.NextSheet, "Ctrl+PageDown", "Ctrl+PageDown")]
    [InlineData(SheetsCommandIds.SelectAll, "Ctrl+A", "Meta+A")]
    [InlineData(SheetsCommandIds.ZoomIn, "Ctrl++", "Meta++")]
    [InlineData(SheetsCommandIds.ZoomOut, "Ctrl+-", "Meta+-")]
    [InlineData(SheetsCommandIds.ZoomReset, "Ctrl+0", "Meta+0")]
    [InlineData(SheetsCommandIds.EditCell, "F2", "F2")]
    [InlineData(SheetsCommandIds.ClearContents, "Delete", "Delete")]
    [InlineData(SheetsCommandIds.FillDown, "Ctrl+D", "Meta+D")]
    [InlineData(SheetsCommandIds.FillRight, "Ctrl+R", "Meta+R")]
    [InlineData(SheetsCommandIds.AddSheet, "Shift+F11", "Shift+F11")]
    public void TheKeysAreCmdOnTheMacExceptTheSheetKeys(string id, string elsewhere, string mac)
    {
        var found = SheetsCommandCatalog.Commands.Single(c => c.Id == id);
        Assert.Equal((elsewhere, mac), (found.ShortcutFor(macOs: false)!.Text(macOs: false), found.ShortcutFor(macOs: true)!.Text(macOs: true)));
        foreach (var (text, command) in new[] { (elsewhere, Ctrl), (mac, Meta) })
        {
            // What the window reads and what a tooltip shows are the same keys.
            var gesture = KeyNames.Parse(text);
            Assert.NotNull(gesture);
            Assert.Equal(id, SheetsCommandCatalog.Find(gesture.Key, gesture.KeyModifiers, command)?.Id);
        }
    }

    // Control on a Mac is the date and Cmd the time, as in Excel. The key is that of a US keyboard, for one whose characters nobody knows.
    [Theory]
    [InlineData(SheetsCommandIds.Today, "Ctrl+;", "Ctrl+;", Ctrl, Ctrl)]
    [InlineData(SheetsCommandIds.TimeNow, "Ctrl+:", "Meta+;", Ctrl | KeyModifiers.Shift, Meta)]
    public void TheKeysOfDateAndTimeAreThoseOfExcel(string id, string elsewhere, string mac, KeyModifiers keyElsewhere, KeyModifiers keyMac)
    {
        var found = SheetsCommandCatalog.Commands.Single(c => c.Id == id);
        Assert.Equal((elsewhere, mac), (found.ShortcutFor(macOs: false)!.Text(macOs: false), found.ShortcutFor(macOs: true)!.Text(macOs: true)));
        Assert.Equal(id, SheetsCommandCatalog.Find(Key.OemSemicolon, keyElsewhere, Ctrl)?.Id);
        Assert.Equal(id, SheetsCommandCatalog.Find(Key.OemSemicolon, keyMac, Meta)?.Id);
        Assert.All(new[] { elsewhere, mac }, text => Assert.NotNull(KeyNames.Parse(text)));
    }

    [Fact]
    public void NoShortcutIsReservedOnMacOs()
    {
        var audited = SheetsCommandCatalog.Commands.Where(c => c.Shortcut is not null).ToList();
        Assert.Equal(26, audited.Count);
        Assert.All(audited, c => Assert.DoesNotContain(ReservedShortcuts.MacOs, r => c.ShortcutFor(macOs: true)!.Matches(r.Key, r.Modifiers, Meta)));
        foreach (var mac in new[] { false, true })
        {
            Assert.Equal(audited.Count, audited.Select(c => c.ShortcutFor(mac)!.Text(mac)).Distinct().Count());
        }

        // The command search belongs to the frame: neither of its keys is taken here.
        Assert.Null(SheetsCommandCatalog.Find(Key.K, Meta | KeyModifiers.Shift, Meta));
        Assert.Null(SheetsCommandCatalog.Find(Key.Q, KeyModifiers.Alt, Ctrl));
    }

    [Fact]
    public void AModifierTheShortcutDoesNotNameMakesItAnotherKey()
    {
        Assert.Null(SheetsCommandCatalog.Find(Key.O, Ctrl | KeyModifiers.Alt, Ctrl));
        Assert.Null(SheetsCommandCatalog.Find(Key.O, Ctrl | KeyModifiers.Shift, Ctrl));
        Assert.Null(SheetsCommandCatalog.Find(Key.F5, Ctrl, Ctrl));
        Assert.Null(SheetsCommandCatalog.Find(Key.PageUp, Meta, Meta));

        // The key that redoes on a Mac is none elsewhere, and the other way round.
        Assert.Null(SheetsCommandCatalog.Find(Key.Z, Ctrl | KeyModifiers.Shift, Ctrl));
        Assert.Null(SheetsCommandCatalog.Find(Key.Y, Meta, Meta));

        // The plus of an English keyboard needs Shift, the one of the number pad does not.
        Assert.Equal(SheetsCommandIds.ZoomIn, SheetsCommandCatalog.Find(Key.OemPlus, Ctrl | KeyModifiers.Shift, Ctrl)?.Id);
        Assert.Equal(SheetsCommandIds.ZoomIn, SheetsCommandCatalog.Find(Key.Add, Ctrl, Ctrl)?.Id);
        Assert.Equal(SheetsCommandIds.ZoomReset, SheetsCommandCatalog.Find(Key.NumPad0, Ctrl, Ctrl)?.Id);
    }

    [AvaloniaFact]
    public void WithoutAWorkbookOnlyTheCommandsOfTheWindowRun()
    {
        using var fixture = new WindowFixture();
        var window = fixture.Show();
        string[] always = [SheetsCommandIds.New, SheetsCommandIds.Open, SheetsCommandIds.Settings, SheetsCommandIds.About];
        foreach (var id in AllIds())
        {
            var command = CommandOf(window, id);
            Assert.Equal(always.Contains(id), command.IsEnabled);
            Assert.Equal(always.Contains(id) ? null : "No workbook is open.", command.DisabledReason?.Invoke());
        }

        // A command that is off does nothing, whichever way it is asked; it does not leave Start either.
        window.RunCommand(SheetsCommandIds.ZoomIn);
        Press(window, PhysicalKey.F5);
        Assert.True(window.IsStartShown);
    }

    [AvaloniaFact]
    public void AKeyThatIsHeldRepeatsOnlyWhereItMay()
    {
        using var fixture = new WindowFixture();
        var window = fixture.Show();
        var ran = new List<string>();
        PretendWorkbook(window, ran.Add);
        window.HideStart();
        foreach (var key in new[] { PhysicalKey.Equal, PhysicalKey.F5 })
        {
            var modifiers = key == PhysicalKey.F5 ? RawInputModifiers.None : RawInputModifiers.Control;
            for (var i = 0; i < 3; i++)
            {
                window.KeyPressQwerty(key, modifiers);
            }

            window.KeyReleaseQwerty(key, modifiers);
        }

        Pump();
        Assert.Equal([SheetsCommandIds.ZoomIn, SheetsCommandIds.ZoomIn, SheetsCommandIds.ZoomIn, SheetsCommandIds.GoTo], ran);
    }

    [AvaloniaFact]
    public void ACardATextBoxAndAChipKeepTheirKeys()
    {
        using var fixture = new WindowFixture();
        var window = fixture.Show();
        var ran = new List<string>();
        PretendWorkbook(window, ran.Add);
        window.HideStart();

        window.Bar.Search.FocusAndSelect();
        Press(window, PhysicalKey.A, RawInputModifiers.Control);
        Assert.Empty(ran);

        window.Bar.Tabs.Items.Add(new DocumentTab("a.xlsx"));
        Layout(window);
        var closed = 0;
        window.Bar.Tabs.CloseRequested += _ => closed++;
        window.Bar.Tabs.GetVisualDescendants().OfType<DocumentTabItem>().Single().Focus();
        Press(window, PhysicalKey.W, RawInputModifiers.Control);
        Assert.Equal(1, closed);
        Assert.Empty(ran);

        window.RunCommand(SheetsCommandIds.About);
        _ = Card(window);
        Press(window, PhysicalKey.F5);
        Assert.Empty(ran);
    }

    [AvaloniaFact]
    public void AListOfferedByTheSearchOpensInsteadOfRunning()
    {
        using var fixture = new WindowFixture();
        var window = fixture.Show();
        var values = new List<object?>();
        PretendWorkbook(window);
        window.Actions[SheetsCommandIds.CsvSeparator] = values.Add;
        window.ChooseFromSearch(CommandOf(window, SheetsCommandIds.CsvSeparator));
        Pump();
        Assert.False(window.IsStartShown);
        Assert.Empty(values);
        Assert.Equal(SheetsCommandCatalog.DataLetter, window.Ribbon.ActiveTab!.Letter);

        // The value a list chose is the payload.
        CommandOf(window, SheetsCommandIds.CsvSeparator).Picker!.Chosen(";");
        Assert.Equal([";"], values);
    }

    [AvaloniaFact]
    public void ASwitchShowsItsState()
    {
        using var fixture = new WindowFixture();
        var window = fixture.Show();
        PretendWorkbook(window);
        var on = false;
        window.Switches[SheetsCommandIds.CsvBar] = () => on;
        Assert.False(CommandOf(window, SheetsCommandIds.CsvBar).CheckedWhen!());
        on = true;
        Assert.True(CommandOf(window, SheetsCommandIds.CsvBar).CheckedWhen!());
        Assert.Null(CommandOf(window, SheetsCommandIds.GoTo).CheckedWhen);
    }
}
