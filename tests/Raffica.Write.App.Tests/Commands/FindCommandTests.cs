using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media;
using Raffica.Shell.Frame;
using Raffica.Shell.Localization;
using Raffica.Write;
using Raffica.Write.Commands;
using Raffica.Write.Editing;
using Raffica.Write.Platform.MacOS;
using Raffica.WriteApp.Tests.Platform;
using Xunit;

namespace Raffica.WriteApp.Tests.Commands;

/// <summary>The find commands of the View tab (milestone 4.5c): the catalog entries, their keys, icons, wording and menu lines, and the rules with a reason for every disabled state.</summary>
public sealed class FindCommandTests
{
    private static readonly string[] Ids = [WriteCommandIds.FindOpen, WriteCommandIds.FindReplace, WriteCommandIds.FindNext, WriteCommandIds.FindPrevious];

    private static CatalogCommand Of(string id) => WriteCommandCatalog.Commands.Single(c => c.Id == id);

    [Fact]
    public void TheCommandsAreInTheSearchGroupOfTheViewTab()
    {
        var view = WriteCommandCatalog.Tabs.Single(t => t.Letter == WriteRibbon.ViewLetter);
        var group = view.Groups.Single(g => g.LabelKey == "GroupSearch");
        Assert.Equal("4", group.Digit);
        Assert.Equal(["find.open", "find.replace", "find.next", "find.previous"], group.Commands.Select(c => c.Id).ToArray());
        Assert.Equal(Ids, group.Commands.Select(c => c.Id).ToArray());
        Assert.Equal(["41", "42", "43", "44"], group.Commands.Select(c => c.FieldCode).ToArray());
        Assert.Equal(["TextSearch", "Replace", "ChevronDown", "ChevronUp"], group.Commands.Select(c => c.Icon).ToArray());
        Assert.All(Ids, id => Assert.True(WriteCommandIds.IsFind(id) && !WriteCommandIds.TakesPayload(id) && !Of(id).Toggle, id));
        Assert.False(WriteCommandIds.IsFind(WriteCommandIds.Search));

        // No new command on Home: the width hint of its band stays.
        Assert.DoesNotContain(WriteCommandCatalog.Tabs.Single(t => t.Letter == WriteRibbon.HomeLetter).Groups.SelectMany(g => g.Commands), c => WriteCommandIds.IsFind(c.Id));
        Assert.Equal(2500, WriteRibbon.HomeFullWidthAtLeast);
    }

    [Fact]
    public void TheKeysOfWindowsAndLinuxHaveNoCtrlWithAlt()
    {
        Assert.Equal(["Ctrl+F", "Ctrl+H", "F3", "Shift+F3"], Ids.Select(id => Of(id).ShortcutFor(macOs: false)!.Text(macOs: false)).ToArray());
        foreach (var command in WriteCommandCatalog.Commands)
        {
            if (command.ShortcutFor(false) is { } shortcut)
            {
                Assert.False(shortcut.Option, command.Id);
                Assert.False(shortcut.Text(false).Contains("Ctrl", StringComparison.Ordinal) && shortcut.Text(false).Contains("Alt", StringComparison.Ordinal), command.Id);
            }
        }

        Assert.Equal(WriteCommandIds.FindOpen, Find(Key.F, KeyModifiers.Control));
        Assert.Equal(WriteCommandIds.FindReplace, Find(Key.H, KeyModifiers.Control));
        Assert.Equal(WriteCommandIds.FindNext, Find(Key.F3, KeyModifiers.None));
        Assert.Equal(WriteCommandIds.FindPrevious, Find(Key.F3, KeyModifiers.Shift));
        Assert.Null(Find(Key.F, KeyModifiers.Control | KeyModifiers.Alt));
        Assert.Null(Find(Key.H, KeyModifiers.Control | KeyModifiers.Alt));
        Assert.Null(Find(Key.F, KeyModifiers.None));
        Assert.Null(Find(Key.F3, KeyModifiers.Control));
        Assert.Null(Find(Key.F3, KeyModifiers.Alt));
        Assert.True(Of(WriteCommandIds.FindNext).ShortcutFor(false)!.AllowsRepeat);
        Assert.False(Of(WriteCommandIds.FindOpen).ShortcutFor(false)!.AllowsRepeat);

        // None of them is an editing key of the page view.
        foreach (var key in new[] { Key.F, Key.H, Key.F3, Key.G })
        {
            Assert.Null(EditingKeys.For(key, key == Key.F3 ? KeyModifiers.None : KeyModifiers.Control, macOs: false));
        }

        static string? Find(Key key, KeyModifiers modifiers) => WriteCommandCatalog.Find(key, modifiers, KeyModifiers.Control, macOs: false)?.Id;
    }

    [Fact]
    public void TheKeysOfTheMacAreItsOwnAndNoneIsReserved()
    {
        Assert.Equal(["⌘F", "⌥⌘F", "⌘G", "⇧⌘G"], Ids.Select(id => KeyNames.Format(Of(id).ShortcutFor(macOs: true)!.Text(macOs: true), CultureInfo.GetCultureInfo("en"), macOs: true)).ToArray());
        foreach (var id in Ids)
        {
            var shortcut = Of(id).ShortcutFor(macOs: true)!;
            Assert.DoesNotContain(ReservedShortcuts.MacOs, r => shortcut.Matches(r.Key, r.Modifiers, KeyModifiers.Meta));
        }

        Assert.Equal(WriteCommandIds.FindOpen, Find(Key.F, KeyModifiers.Meta));
        Assert.Equal(WriteCommandIds.FindReplace, Find(Key.F, KeyModifiers.Meta | KeyModifiers.Alt));
        Assert.Equal(WriteCommandIds.FindNext, Find(Key.G, KeyModifiers.Meta));
        Assert.Equal(WriteCommandIds.FindPrevious, Find(Key.G, KeyModifiers.Meta | KeyModifiers.Shift));
        Assert.Null(Find(Key.H, KeyModifiers.Meta));
        Assert.Null(Find(Key.F3, KeyModifiers.None));
        Assert.Null(Find(Key.F, KeyModifiers.Meta | KeyModifiers.Control));
        Assert.Null(EditingKeys.For(Key.F, KeyModifiers.Meta | KeyModifiers.Alt, macOs: true));
        Assert.Null(EditingKeys.For(Key.G, KeyModifiers.Meta, macOs: true));

        static string? Find(Key key, KeyModifiers modifiers) => WriteCommandCatalog.Find(key, modifiers, KeyModifiers.Meta, macOs: true)?.Id;
    }

    [AvaloniaFact]
    public void TheCommandsHaveTheirOwnIconsBothLanguagesAndMacMenuLines()
    {
        var keys = XDocument.Load(RepoPaths.Combine("src", "Raffica.Shell", "Styles", "Icons.axaml")).Root!.Elements()
            .Select(e => (string?)e.Attribute(XName.Get("Key", "http://schemas.microsoft.com/winfx/2006/xaml"))).ToList();
        var window = new WriteMacMenuTests.FakeWindow { HasTab = true };
        var menu = new WriteMacMenu(() => window, () => Task.CompletedTask, WriteMenuPart.Window);
        foreach (var id in Ids)
        {
            var command = Of(id);
            Assert.Single(WriteCommandCatalog.Commands, c => c.Icon == command.Icon);
            Assert.Single(keys, k => k == "Raffica.Icon." + command.Icon);
            Assert.True(Application.Current!.TryGetResource("Raffica.Icon." + command.Icon, Application.Current!.ActualThemeVariant, out var value));
            Assert.IsAssignableFrom<Geometry>(value);
            foreach (var language in new[] { "en", "de" })
            {
                var culture = CultureInfo.GetCultureInfo(language);
                foreach (var key in new[] { command.NameKey, command.DescriptionKey!, "GroupSearch" })
                {
                    Assert.False(string.IsNullOrWhiteSpace(WriteStrings.GetIn(key, culture)), key);
                }
            }

            window.Allowed.Clear();
            window.Allowed.Add(id);
            menu.Refresh();
            var items = menu.Menu.Items.OfType<NativeMenuItem>().Single(i => i.Header == WriteStrings.MenuEdit).Menu!.Items.OfType<NativeMenuItem>().ToList();
            var item = Assert.Single(items, i => i.Header == command.Name);
            Assert.Equal(KeyGesture.Parse(command.ShortcutFor(macOs: true)!.Text(macOs: true)), item.Gesture);
            Assert.True(item.Command!.CanExecute(null));
            item.Command.Execute(null);
            Assert.Equal("run " + id, window.Calls[^1]);
        }
    }

    [Fact]
    public void TheGermanTextIsInTheSieForm()
    {
        var du = new Regex(
            @"\b(du|dich|dir|dein\w*)\b|\b(wähle|gib|öffne|beende|verwirf|wende|lass|klicke|drücke|schließe|speichere|prüfe|versuche|gehe|starte|markiere|zeige|setze|nimm|verwende|warte|suche)\b(?! und)",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        var german = XDocument.Load(RepoPaths.Combine("src", "Raffica.Write", "Resources", "Strings.de.resx")).Root!.Elements("data")
            .ToDictionary(d => (string)d.Attribute("name")!, d => (string?)d.Element("value") ?? string.Empty);
        var fresh = german.Keys.Where(k => k.StartsWith("Find", StringComparison.Ordinal) || k.StartsWith("CmdFind", StringComparison.Ordinal) || k.StartsWith("DescFind", StringComparison.Ordinal) || k == "ReasonFindEmpty").ToList();
        Assert.True(fresh.Count >= 25, fresh.Count.ToString(CultureInfo.InvariantCulture));
        foreach (var key in fresh)
        {
            var hit = du.Match(german[key]);
            // The noun "Suche" (the search) is no imperative.
            Assert.False(hit.Success && hit.Value != "Suche", $"{key}: \"{german[key]}\" is in the du form ({hit.Value})");
            Assert.DoesNotContain("  ", german[key], StringComparison.Ordinal);
        }
    }

    [Fact]
    public void EveryDisabledStateHasAReason()
    {
        static string? Reason(string id, EditBlockedReason? blocked) =>
            new WriteCommandRules(() => true, () => 1.0, () => true, () => new EditCommandState(blocked, true, true, true)).ReasonFor(id);

        foreach (var id in Ids)
        {
            Assert.Null(Reason(id, null));
            Assert.Equal(WriteStrings.EditUnavailable, Reason(id, EditBlockedReason.Faulted));
        }

        Assert.Null(Reason(WriteCommandIds.FindOpen, EditBlockedReason.StillOpening));
        Assert.Null(Reason(WriteCommandIds.FindOpen, EditBlockedReason.Saving));
        Assert.Null(Reason(WriteCommandIds.FindNext, EditBlockedReason.StillOpening));
        Assert.Null(Reason(WriteCommandIds.FindPrevious, EditBlockedReason.StillOpening));
        Assert.Equal(WriteStrings.ReasonEditOpening, Reason(WriteCommandIds.FindReplace, EditBlockedReason.StillOpening));
        Assert.Equal(WriteStrings.ReasonEditSaving, Reason(WriteCommandIds.FindReplace, EditBlockedReason.Saving));
        Assert.Equal(WriteStrings.ReasonEditSaving, Reason(WriteCommandIds.FindNext, EditBlockedReason.Saving));
        Assert.Equal(WriteStrings.ReasonEditSaving, Reason(WriteCommandIds.FindPrevious, EditBlockedReason.Saving));

        var none = new WriteCommandRules(() => false, () => 1.0);
        Assert.All(Ids, id => Assert.False(none.Allows(id)));
        Assert.All(Ids, id => Assert.Null(none.ReasonFor(id)));
    }
}
