using System.Globalization;
using System.Xml.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media;
using Raffica.Shell.Frame;
using Raffica.Write;
using Raffica.Write.Commands;
using Raffica.Write.Documents;
using Raffica.Write.Editing;
using Raffica.Write.Model;
using Raffica.Write.Proofing;
using Raffica.Write.Spelling;
using Raffica.WriteApp.Tests.Platform;
using Xunit;

namespace Raffica.WriteApp.Tests.Commands;

/// <summary>The six spelling commands of the Review tab (milestone 4.6c, Task 7): catalog, icons, wording, reasons in every disabled state, the switch, the language choice and the start cost.</summary>
public sealed class SpellCommandTests
{
    private static readonly string[] Ids =
    [
        WriteCommandIds.SpellOn, WriteCommandIds.SpellLanguage, WriteCommandIds.SpellNext,
        WriteCommandIds.SpellSuggestions, WriteCommandIds.SpellIgnoreAll, WriteCommandIds.SpellAdd,
    ];

    private static CatalogCommand Catalog(string id) => WriteCommandCatalog.Commands.Single(c => c.Id == id);

    private static string T(string text) => $"<w:r><w:t xml:space=\"preserve\">{text}</w:t></w:r>";

    [Fact]
    public void TheProofingGroupIsDigitThreeOfTheReviewTabAndHasNoKeys()
    {
        var review = WriteCommandCatalog.Tabs.Single(t => t.Letter == WriteRibbon.ReviewLetter);
        var group = review.Groups[2];
        Assert.Equal("3", group.Digit);
        Assert.Equal(Ids, group.Commands.Select(c => c.Id).ToArray());
        Assert.Equal([WriteCommandIds.SpellOn], Ids.Where(id => Catalog(id).Toggle).ToArray());
        Assert.True(Catalog(WriteCommandIds.SpellLanguage).TakesPayload);
        Assert.All(Ids, id =>
        {
            Assert.True(WriteCommandIds.IsSpell(id));
            Assert.Null(Catalog(id).ShortcutFor(macOs: false));
            Assert.Null(Catalog(id).ShortcutFor(macOs: true));
        });

        var codes = review.Groups.SelectMany(g => g.Commands.Select(c => c.FieldCode)).ToList();
        Assert.Equal(codes.Count, codes.Distinct().Count());
        foreach (var code in codes)
        {
            Assert.DoesNotContain(codes, other => other != code && other.StartsWith(code, StringComparison.Ordinal));
        }

        foreach (var key in Enum.GetValues<Key>())
        {
            Assert.DoesNotContain(WriteCommandCatalog.Find(key, KeyModifiers.Control, KeyModifiers.Control, macOs: false)?.Id, Ids);
            Assert.DoesNotContain(WriteCommandCatalog.Find(key, KeyModifiers.Meta, KeyModifiers.Meta, macOs: true)?.Id, Ids);
        }
    }

    [AvaloniaFact]
    public void EveryCommandHasItsOwnIconAndAReasonInEveryDisabledState()
    {
        var keys = XDocument.Load(RepoPaths.Combine("src", "Raffica.Shell", "Styles", "Icons.axaml")).Root!.Elements()
            .Select(e => (string?)e.Attribute(XName.Get("Key", "http://schemas.microsoft.com/winfx/2006/xaml"))).ToList();
        foreach (var id in Ids)
        {
            var command = Catalog(id);
            Assert.Single(WriteCommandCatalog.Commands, c => c.Icon == command.Icon);
            Assert.Single(keys, k => k == "Raffica.Icon." + command.Icon);
            Assert.True(Application.Current!.TryGetResource("Raffica.Icon." + command.Icon, Application.Current!.ActualThemeVariant, out var value));
            Assert.IsAssignableFrom<Geometry>(value);
            foreach (var language in new[] { "en", "de" })
            {
                var culture = CultureInfo.GetCultureInfo(language);
                foreach (var key in new[] { command.NameKey, command.DescriptionKey!, "GroupProofing" })
                {
                    Assert.False(string.IsNullOrWhiteSpace(WriteStrings.GetIn(key, culture)), key);
                }
            }

            Assert.NotEqual(WriteStrings.GetIn(command.NameKey, CultureInfo.GetCultureInfo("en")), WriteStrings.GetIn(command.NameKey, CultureInfo.GetCultureInfo("de")));
        }

        var current = CultureInfo.CurrentUICulture;
        try
        {
            foreach (var language in new[] { "en", "de" })
            {
                CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
                var seen = new HashSet<string>();
                foreach (var refusal in Enum.GetValues<SpellRefusal>().Where(r => r != SpellRefusal.None))
                {
                    Assert.True(seen.Add(SpellWording.ReasonText(refusal)!), refusal.ToString());
                }

                foreach (var id in Ids)
                {
                    foreach (var blocked in new EditBlockedReason?[] { null, EditBlockedReason.StillOpening, EditBlockedReason.Faulted, EditBlockedReason.Saving })
                    {
                        foreach (var refusal in Enum.GetValues<SpellRefusal>())
                        {
                            var rules = new WriteCommandRules(() => true, () => 1.0, () => true, () => new EditCommandState(blocked, true, true, true), spellFacts: _ => refusal);
                            var reason = rules.ReasonFor(id);
                            Assert.Equal(!rules.Allows(id), reason is not null);
                            if (reason is not null)
                            {
                                Assert.False(string.IsNullOrWhiteSpace(reason), $"{id} {blocked} {refusal}");
                            }
                        }
                    }
                }
            }
        }
        finally
        {
            CultureInfo.CurrentUICulture = current;
        }

        var none = new WriteCommandRules(() => false, () => 1.0);
        Assert.All(Ids, id => Assert.Null(none.ReasonFor(id)));
    }

    [AvaloniaFact]
    public async Task SpellingOffClearsMarksAndStopsWork()
    {
        using var fixture = new WindowFixture();
        var path = StyledDocx.Write(fixture.Folder, "doc.docx", StyledDocx.Styles, [T("This is a wrold")]);
        fixture.BeforeShow = w => w.SpellCheckerFactory = () => new SpellChecker(new UserDictionary(Path.Combine(fixture.Folder, "user.txt")), new IgnoreList());
        var window = fixture.ShowWith(Raffica.Write.Settings.WriteSettings.Default with { Spelling = true });
        var tab = Assert.IsType<Opened>(await window.Flow.OpenAsync(path)).Tab;
        await WindowFixture.WaitAsync(() => window.SpellOf(tab) is { IsComplete: true });
        var runner = window.SpellOf(tab)!;
        var paragraph = (Paragraph)tab.Docx.Model.Body.Blocks[0];
        Assert.Single(runner.MarksOf(StoryRef.Body, paragraph));

        Assert.True(window.RunCommand(WriteCommandIds.SpellOn));
        WindowFixture.Pump();
        Assert.False(window.Settings.App.Spelling);
        Assert.Null(window.SpellOf(tab));
        Assert.Empty(runner.MarksOf(StoryRef.Body, paragraph));

        Assert.True(window.RunCommand(WriteCommandIds.SpellOn));
        await WindowFixture.WaitAsync(() => window.SpellOf(tab) is { IsComplete: true });
        Assert.Single(window.SpellOf(tab)!.MarksOf(StoryRef.Body, paragraph));
    }

    [AvaloniaFact]
    public async Task TheStatusBarNamesALanguageWithoutADictionaryOnlyWhileThereIsOne()
    {
        using var fixture = new WindowFixture();
        var path = StyledDocx.Write(fixture.Folder, "doc.docx", StyledDocx.Styles, ["<w:r><w:rPr><w:lang w:val=\"fr-FR\"/></w:rPr><w:t>bonjour tout le monde</w:t></w:r>"]);
        fixture.BeforeShow = w => w.SpellCheckerFactory = () => new SpellChecker(new UserDictionary(Path.Combine(fixture.Folder, "user.txt")), new IgnoreList());
        var window = fixture.ShowWith(Raffica.Write.Settings.WriteSettings.Default with { Spelling = true });
        var language = window.StatusItems.Language;

        var tab = Assert.IsType<Opened>(await window.Flow.OpenAsync(path)).Tab;
        await WindowFixture.WaitAsync(() => window.SpellOf(tab) is { IsComplete: true, UnsupportedLanguageNote: not null });
        var at = new TextPosition(StoryRef.Body, (Paragraph)tab.Docx.Model.Body.Blocks[0], 0);
        tab.EnsureEditor().SetSelection(new TextRange(at, at));
        window.FormatRefresh!.Flush();
        WindowFixture.Pump();
        Assert.True(language.IsEffectivelyVisible);
        Assert.Contains("French", (string)ToolTip.GetTip(language)!, StringComparison.Ordinal);
        Assert.NotNull(language.IconKey);

        Assert.True(window.RunCommand(WriteCommandIds.SpellOn));
        Assert.Null(language.IconKey);
        Assert.DoesNotContain("French", (string)ToolTip.GetTip(language)!, StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public void NothingOfTheSpellingCommandsExistsBeforeTheFirstQuestion()
    {
        using var fixture = new WindowFixture();
        var window = fixture.Show();
        Assert.False(window.SpellFactsExist);
        Assert.Equal(0, window.SpellFactReads);
        Assert.Equal(0, window.SpellPickerSet.ListReads);
    }

    [Fact]
    public void ThePickerShowsAForeignLanguageCleanedAndCutAndNeverTheRawTagOfAFile()
    {
        var huge = "xy" + new string('z', 10_000) + "\u200B";
        var facts = new FormatFacts(true, true, false, false, false, huge);
        var picker = new SpellPickers(() => facts, (_, _) => true).For(WriteCommandIds.SpellLanguage)!;

        var shown = picker.SelectedLabel!()!;

        Assert.True(shown.Length <= LanguageNames.MaxShown + 1, shown.Length.ToString(CultureInfo.InvariantCulture));
        Assert.EndsWith("\u2026", shown, StringComparison.Ordinal);
        Assert.DoesNotContain('\u200B', shown);
    }

    [Fact]
    public void AnInvalidLanguageTagIsNotAChoice()
    {
        Assert.True(SpellLanguageChoices.IsValid("en-GB"));
        Assert.False(SpellLanguageChoices.IsValid("fr-FR"));
        Assert.False(SpellLanguageChoices.IsValid(null));
        Assert.Equal("de-DE", SpellLanguageChoices.TagOf("de"));
        Assert.Null(SpellLanguageChoices.TagOf("fr-FR"));
    }
}
