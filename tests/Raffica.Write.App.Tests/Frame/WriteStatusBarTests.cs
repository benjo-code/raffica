using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.VisualTree;
using Raffica.Core.Viewing;
using Raffica.Shell;
using Raffica.Shell.Frame;
using Raffica.Shell.Localization;
using Raffica.Write;
using Raffica.Write.Commands;
using Raffica.Write.Documents;
using Raffica.Write.Editing;
using Raffica.Write.Model;
using Raffica.Write.Proofing;
using Raffica.Write.Settings;
using Raffica.WriteApp.Tests.Accessibility;
using Raffica.WriteApp.Tests.Commands;
using Raffica.WriteApp.Tests.Panes;
using Xunit;
using static Raffica.WriteApp.Tests.Frame.WriteFrameHelpers;

namespace Raffica.WriteApp.Tests.Frame;

/// <summary>The status bar of the Write window (B1 spec 5.10): the page, the word count, the language of the selection, the view switch and the zoom, and the note of the story in between.</summary>
public sealed class WriteStatusBarTests
{
    private static string T(string text, string? language = null) =>
        $"<w:r>{(language is null ? string.Empty : $"<w:rPr><w:lang w:val=\"{language}\"/></w:rPr>")}<w:t xml:space=\"preserve\">{text}</w:t></w:r>";

    private static async Task<(WriteWindow Window, WriteTab Tab)> OpenAsync(WindowFixture fixture, string path, WriteSettings? settings = null)
    {
        fixture.BeforeShow = w => w.SpellCheckerFactory = () => new SpellChecker(new UserDictionary(Path.Combine(fixture.Folder, "user.txt")), new IgnoreList());
        var window = fixture.ShowWith(settings);
        var tab = Assert.IsType<Opened>(await window.Flow.OpenAsync(path)).Tab;
        await WindowFixture.WaitAsync(() => window.ActiveView is { IsLayoutComplete: true } && tab.Runner.FullModelReady);
        await WindowFixture.AtRestAsync(window);
        Layout(window);
        return (window, tab);
    }

    private static string Document(WindowFixture fixture, params string[] paragraphs) => StyledDocx.Write(fixture.Folder, "doc.docx", StyledDocx.Styles, paragraphs);

    private static void Caret(WriteWindow window, WriteTab tab, int paragraph, int offset)
    {
        var at = new TextPosition(StoryRef.Body, (Paragraph)tab.Docx.Model.Body.Blocks[paragraph], offset);
        tab.EnsureEditor().SetSelection(new TextRange(at, at));
        window.FormatRefresh?.Flush();
        WindowFixture.Pump();
    }

    private static CommandDefinition Command(WriteWindow window, string id) =>
        window.Ribbon.Definition!.Tabs.SelectMany(t => t.Groups).SelectMany(g => g.Commands).First(c => c.Id == id);

    private static StatusItem ZoomValue(WriteWindow window) => window.Status.GetVisualDescendants().OfType<StatusItem>().Single(i => i.Name == "PART_ZoomValue");

    [AvaloniaFact]
    public async Task TheItemsAreTheTable()
    {
        using var fixture = new WindowFixture();
        var (window, tab) = await OpenAsync(fixture, Document(fixture, T("one two three")));
        Caret(window, tab, 0, 1);
        var items = window.StatusItems;
        await WindowFixture.WaitAsync(() => items.Words.IsVisible);

        Assert.Equal([items.Page, items.Words, items.Language], window.Status.Leading);
        Assert.Equal(items.View, window.Status.Trailing);
        Assert.All(window.Status.Leading.Concat(window.Status.Trailing), i => Assert.True(i.IsEffectivelyVisible));
        Assert.Equal("Page 1 of 1", items.Page.Text);
        Assert.Equal("3 words", items.Words.Text);
        Assert.Equal("English (United States)", items.Language.Text);
        Assert.Equal([WriteCommandIds.PageView, WriteCommandIds.WritingView], items.View.Select(i => i.Command!.Id));
        Assert.Equal([WriteCommandIds.ActualSize, WriteCommandIds.FitWidth, WriteCommandIds.FitPage], window.Status.ZoomCommands.Select(c => c.Id));

        // Every item has a name of its own; nothing says whether the document is saved.
        Assert.All(window.Status.Leading.Concat(window.Status.Trailing), i => Assert.False(string.IsNullOrEmpty(AutomationProperties.GetName(i))));
        Assert.Equal(5, window.Status.Leading.Concat(window.Status.Trailing).Select(AutomationProperties.GetName).Distinct().Count());
    }

    [AvaloniaFact]
    public async Task ThePageItemOpensTheOutline()
    {
        using var fixture = new WindowFixture();
        var (window, _) = await OpenAsync(fixture, WindowFixture.Poi);

        Assert.Same(Command(window, WriteCommandIds.Outline), window.StatusItems.Page.Command);
        Click(window.StatusItems.Page);
        Assert.True(window.IsOutlineOpen);

        // It informs about the page: it does not look pressed while the outline is open.
        Assert.DoesNotContain("checked", window.StatusItems.Page.Classes);
    }

    [AvaloniaFact]
    public async Task TheWordsItemOpensTheCounts()
    {
        using var fixture = new WindowFixture();
        var (window, tab) = await OpenAsync(fixture, Document(fixture, T("one two"), T("three"), string.Empty));
        var words = window.StatusItems.Words;
        await WindowFixture.WaitAsync(() => words.IsVisible);
        Assert.Null(window.WordCountFlyout);

        Click(words);
        Layout(window);
        var flyout = window.WordCountFlyout!;
        Assert.True(flyout.IsOpen);
        var content = Assert.IsType<Control>(flyout.Content, exactMatch: false);
        Assert.NotNull(TopLevel.GetTopLevel(content));
        Assert.True(content.Bounds.Width > 0);
        var counts = window.WordCountOf(tab)!.Current!.Value;
        Assert.Equal(new TextCounts(3, 11, 12, counts.Paragraphs), counts);

        List<string?> Texts() => [.. content.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text)];
        Assert.Equal(
            [
                WriteStrings.StatusWordsFlyoutTitle,
                WriteStrings.StatusWordsFlyoutWords, "3",
                WriteStrings.StatusWordsFlyoutCharacters, "11",
                WriteStrings.StatusWordsFlyoutCharactersWithSpaces, "12",
                WriteStrings.StatusWordsFlyoutParagraphs, counts.Paragraphs.ToString(CultureInfo.InvariantCulture),
            ],
            Texts());
        Assert.Contains("11", AutomationProperties.GetName(content), StringComparison.Ordinal);

        // The counts follow the document while the list is open, and the item with them; the flyout is made once.
        var paragraph = (Paragraph)tab.Docx.Model.Body.Blocks[0];
        tab.EnsureEditor();
        Assert.NotNull(window.ActiveView!.ApplyOperation(ed => ed.InsertText(new TextRange(new TextPosition(StoryRef.Body, paragraph, 0), new TextPosition(StoryRef.Body, paragraph, 0)), "zero ")));
        Assert.Equal("3 words", words.Text);
        await WindowFixture.WaitAsync(() => words.Text == "4 words");
        Assert.Contains("15", Texts());
        flyout.Hide();
        Click(words);
        Assert.Same(flyout, window.WordCountFlyout);
        flyout.Hide();
    }

    [AvaloniaFact]
    public async Task AnOpenCountListNeverSpeaksOfAnotherDocument()
    {
        using var fixture = new WindowFixture();
        var (window, first) = await OpenAsync(fixture, Document(fixture, T("one two three")));
        await WindowFixture.WaitAsync(() => window.StatusItems.Words.IsVisible);
        var second = Assert.IsType<Opened>(await window.Flow.OpenAsync(StyledDocx.Write(fixture.Folder, "other.docx", StyledDocx.Styles, T("one two three four five")))).Tab;
        await WindowFixture.WaitAsync(() => window.StatusItems.Words.Text == "5 words");

        Click(window.StatusItems.Words);
        Layout(window);
        var flyout = window.WordCountFlyout!;
        Assert.True(flyout.IsOpen);
        var content = Assert.IsType<Control>(flyout.Content, exactMatch: false);
        string Words() => content.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text!).SkipWhile(t => t != WriteStrings.StatusWordsFlyoutWords).ElementAt(1);
        Assert.Equal("5", Words());

        window.Workspace.Select(first);
        Layout(window);
        Assert.Equal("3 words", window.StatusItems.Words.Text);
        Assert.True(!flyout.IsOpen || Words() == "3", "the open list shows the counts of the document in front");

        Click(window.StatusItems.Words);
        Layout(window);
        Assert.True(flyout.IsOpen);
        Assert.Equal("3", Words());
        window.Workspace.Close(second);
        window.Workspace.Close(first);
        Layout(window);
        Assert.Null(window.Workspace.Active);
        Assert.False(flyout.IsOpen);
        Assert.False(window.StatusItems.Words.IsVisible);
    }

    [AvaloniaTheory]
    [InlineData("en", "1 word", "12,345 words")]
    [InlineData("de", "1 Wort", "12.345 Wörter")]
    public async Task TheCountIsWrittenInTheLanguageOfTheApp(string language, string one, string many) => await InLanguageAsync(language, () =>
    {
        Assert.Equal(one, WriteWindow.WordCountText(1));
        Assert.Equal(many, WriteWindow.WordCountText(12345));
        return Task.CompletedTask;
    });

    [AvaloniaFact]
    public async Task TheLanguageItemOpensThePicker()
    {
        using var fixture = new WindowFixture();
        var (window, tab) = await OpenAsync(fixture, Document(fixture, T("Guten Tag", "de-DE"), T("bonjour tout le monde", "fr-FR")), WriteSettings.Default with { Spelling = true });
        var language = window.StatusItems.Language;

        // There is no selection yet, so no language to name.
        Assert.Null(tab.Editor);
        Assert.False(language.IsVisible);

        Caret(window, tab, 0, 2);
        Assert.True(language.IsVisible);
        Assert.Equal("German", language.Text);
        await WindowFixture.WaitAsync(() => window.SpellOf(tab) is { UnsupportedLanguageNote: not null });
        WindowFixture.Pump();

        // A language in view has no dictionary: the warning icon, and the note as the tooltip.
        Assert.Equal("Raffica.Icon.TriangleAlert", language.IconKey);
        Assert.Equal("No dictionary for French", ToolTip.GetTip(language));
        Caret(window, tab, 1, 2);
        Assert.Equal("French", language.Text);
        Assert.True(window.RunCommand(WriteCommandIds.SpellOn));
        WindowFixture.Pump();
        Assert.Null(language.IconKey);
        Assert.NotEqual("No dictionary for French", ToolTip.GetTip(language));

        // A click opens the list of the language command; a choice sets the language of the word.
        Click(language);
        Layout(window);
        var picker = window.Ribbon.Band.GetVisualDescendants().OfType<RibbonPicker>().Single(p => p.Command.Id == WriteCommandIds.SpellLanguage);
        Assert.True(picker.IsDropDownOpen);
        picker.IsDropDownOpen = false;
        Assert.True(window.RunCommand(WriteCommandIds.SpellLanguage, "en-GB"));
        window.FormatRefresh?.Flush();
        WindowFixture.Pump();
        Assert.Equal("English (United Kingdom)", language.Text);
    }

    [AvaloniaFact]
    public async Task TheLanguageItemOpensThePickerInABandThatShowsTabsOnly()
    {
        using var fixture = new WindowFixture();
        var (window, tab) = await OpenAsync(fixture, Document(fixture, T("Guten Tag", "de-DE")));
        Caret(window, tab, 0, 2);
        window.Ribbon.IsTabsOnly = true;
        Layout(window);

        Click(window.StatusItems.Language);
        Layout(window);

        var picker = window.Ribbon.Band.GetVisualDescendants().OfType<RibbonPicker>().Single(p => p.Command.Id == WriteCommandIds.SpellLanguage);
        Assert.True(picker.IsEffectivelyVisible);
        Assert.True(picker.IsDropDownOpen);
        picker.IsDropDownOpen = false;
    }

    [AvaloniaFact]
    public async Task TheLanguageItemSaysWhenTheSelectionMixesLanguagesAndWhyItHasNoWord()
    {
        using var fixture = new WindowFixture();
        var (window, tab) = await OpenAsync(fixture, Document(fixture, T("Guten ", "de-DE") + T("day  x", "en-GB")));
        Caret(window, tab, 0, 1);
        Assert.Equal("German", window.StatusItems.Language.Text);
        var paragraph = (Paragraph)tab.Docx.Model.Body.Blocks[0];
        tab.Editor!.SetSelection(new TextRange(new TextPosition(StoryRef.Body, paragraph, 1), new TextPosition(StoryRef.Body, paragraph, 8)));
        window.FormatRefresh?.Flush();
        WindowFixture.Pump();
        Assert.Equal(ShellStrings.PickerMixed, window.StatusItems.Language.Text);

        // Between two spaces the caret touches no word, which is the command's own reason. The item stays on; a click says the reason and opens no list.
        Caret(window, tab, 0, 10);
        var command = Command(window, WriteCommandIds.SpellLanguage);
        var language = window.StatusItems.Language;
        Assert.False(command.IsEnabled);
        Assert.Equal(WriteStrings.ReasonSpellNoWord, command.CurrentDisabledReason);
        Assert.True(language.IsEnabled);
        Assert.Equal(WriteStrings.ReasonSpellNoWord, AutomationProperties.GetHelpText(language));
        var picker = window.Ribbon.Band.GetVisualDescendants().OfType<RibbonPicker>().SingleOrDefault(p => p.Command.Id == WriteCommandIds.SpellLanguage);
        PointerClick(window, language);
        Assert.Equal(WriteStrings.ReasonSpellNoWord, window.Status.Message);
        Assert.Null(window.Status.Hint);
        Assert.NotEqual(true, picker?.IsDropDownOpen);
        Assert.True(window.ActiveView!.IsFocused);

        // Every other reason still switches it off and is said by it.
        var save = tab.Editor.BeginSave();
        window.FormatRefresh?.Flush();
        WindowFixture.Pump();
        Assert.False(language.IsEnabled);
        Assert.Equal(WriteStrings.ReasonEditSaving, AutomationProperties.GetHelpText(language));
        save.Dispose();
        Caret(window, tab, 0, 1);
        Assert.True(language.IsEnabled);
        Assert.Equal(command.Name, AutomationProperties.GetHelpText(language));
    }

    [AvaloniaFact]
    public async Task TheRefusalOfTheLanguageItemIsReadOutEveryTimeAndEndsWithTheNextCaretMove()
    {
        using var fixture = new WindowFixture();
        var (window, tab) = await OpenAsync(fixture, Document(fixture, T("one  two")));
        var other = Assert.IsType<Opened>(await window.Flow.OpenAsync(fixture.Copy(WindowFixture.Poi, "b.docx"))).Tab;
        window.Workspace.Select(tab);
        await WindowFixture.WaitAsync(() => window.ActiveView is { IsLayoutComplete: true });
        Layout(window);
        Caret(window, tab, 0, 1);
        Caret(window, tab, 0, 4);
        Assert.False(Command(window, WriteCommandIds.SpellLanguage).IsEnabled);
        var heard = new List<string?>();
        var region = window.Status.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Name == "PART_MessageText");
        ControlAutomationPeer.CreatePeerForElement(region).PropertyChanged += (_, e) =>
        {
            if (e.Property == AutomationElementIdentifiers.NameProperty)
            {
                heard.Add(e.NewValue as string);
            }
        };

        var language = window.StatusItems.Language;
        PointerClick(window, language);
        Assert.Equal([WriteStrings.ReasonSpellNoWord], heard);
        Assert.True(region.IsEffectivelyVisible);
        PointerClick(window, language);
        Assert.Equal([WriteStrings.ReasonSpellNoWord, WriteStrings.ReasonSpellNoWord], heard);

        // The next move of the caret ends it at once, without waiting for the pause of the commands, and is not read out itself.
        var at = new TextPosition(StoryRef.Body, (Paragraph)tab.Docx.Model.Body.Blocks[0], 1);
        tab.Editor!.SetSelection(new TextRange(at, at));
        Assert.Null(window.Status.Message);
        Assert.Equal(2, heard.Count);

        // So does a change to another document.
        Caret(window, tab, 0, 4);
        PointerClick(window, language);
        Assert.Equal(WriteStrings.ReasonSpellNoWord, window.Status.Message);
        window.Workspace.Select(other);
        Assert.Null(window.Status.Message);
    }

    // A space after a word leaves the caret at no word: the item must not turn grey and back with every word typed.
    [AvaloniaFact]
    public async Task TypingWordsNeverChangesTheLanguageItem()
    {
        using var fixture = new WindowFixture();
        var (window, tab) = await OpenAsync(fixture, Document(fixture, T("x")));
        Assert.True(window.ActiveView!.Focus());

        // The first edit gives the view its session; the caret is set after that.
        _ = window.ActiveView.ApplyOperation(_ => null);
        Caret(window, tab, 0, 1);
        var language = window.StatusItems.Language;
        Assert.True(language.IsEnabled);
        var changes = 0;
        language.PropertyChanged += (_, e) => changes += e.Property == InputElement.IsEnabledProperty ? 1 : 0;

        var noWord = 0;
        foreach (var letter in "word word ")
        {
            window.KeyTextInput(letter.ToString());
            window.FormatRefresh?.Flush();
            window.ViewStatesRefresh?.Flush();
            WindowFixture.Pump();
            Assert.True(language.IsEnabled);
            noWord += Command(window, WriteCommandIds.SpellLanguage).IsEnabled ? 0 : 1;
        }

        Assert.Equal("xword word ", ParagraphProjection.Build((Paragraph)tab.Docx.Model.Body.Blocks[0], ProjectionHost.Plain).Text);
        Assert.Equal(2, noWord);
        Assert.Equal(0, changes);
    }

    [AvaloniaFact]
    public async Task ASelectionTooLongToReadShowsTheLanguageAtItsStart()
    {
        using var fixture = new WindowFixture();
        var paragraphs = Enumerable.Range(0, TextEditor.MaxFactBlocks + 1).Select(i => T("Guten Tag", i % 2 == 0 ? "de-DE" : "en-GB")).ToArray();
        var (window, tab) = await OpenAsync(fixture, Document(fixture, paragraphs));
        var language = window.StatusItems.Language;
        Caret(window, tab, 0, 2);
        Assert.Equal("German", language.Text);
        Assert.True(language.IsVisible);

        void Select(int last)
        {
            var blocks = tab.Docx.Model.Body.Blocks;
            tab.Editor!.SetSelection(new TextRange(new TextPosition(StoryRef.Body, (Paragraph)blocks[0], 0), new TextPosition(StoryRef.Body, (Paragraph)blocks[last], 5)));
            window.FormatRefresh?.Flush();
            WindowFixture.Pump();
        }

        // Such a selection is not walked, so what it mixes is not known.
        Select(TextEditor.MaxFactBlocks);
        Assert.True(language.IsVisible);
        Assert.Equal("German", language.Text);

        Select(TextEditor.MaxFactBlocks - 1);
        Assert.True(language.IsVisible);
        Assert.Equal(ShellStrings.PickerMixed, language.Text);
    }

    private static void Select(WriteWindow window, WriteTab tab, TextPosition start, TextPosition end)
    {
        tab.EnsureEditor().SetSelection(new TextRange(start, end));
        window.FormatRefresh?.Flush();
        WindowFixture.Pump();
    }

    // The thesis names its language in the document defaults only. A selection from the end of one paragraph to the start of the next covers no character, and one of more blocks than are read covers none that is known.
    [AvaloniaFact]
    public async Task ASelectionOfTheThesisAlwaysShowsItsLanguage()
    {
        using var fixture = new WindowFixture();
        var (window, tab) = await OpenAsync(fixture, WindowFixture.Thesis);
        var language = window.StatusItems.Language;
        var blocks = tab.Docx.Model.Body.Blocks;
        var author = blocks.OfType<Paragraph>().First(p => ParagraphProjection.Build(p, ProjectionHost.Plain).Text == "Generated author");
        var subtitle = blocks.Take(blocks.IndexOf(author)).OfType<Paragraph>().Last(p => ParagraphProjection.Build(p, ProjectionHost.Plain).Text.Length > 0);
        var end = new TextPosition(StoryRef.Body, subtitle, ParagraphProjection.Build(subtitle, ProjectionHost.Plain).Text.Length);

        Caret(window, tab, 0, 0);
        Select(window, tab, end, new TextPosition(StoryRef.Body, author, 0));
        Assert.True(language.IsVisible, "from the end of the subtitle to the start of the author");
        Assert.Equal("English (United States)", language.Text);

        var last = blocks.OfType<Paragraph>().Last();
        Assert.True(blocks.Count > TextEditor.MaxFactBlocks);
        Select(window, tab, new TextPosition(StoryRef.Body, blocks.OfType<Paragraph>().First(), 0), new TextPosition(StoryRef.Body, last, ParagraphProjection.Build(last, ProjectionHost.Plain).Text.Length));
        Assert.True(language.IsVisible, "everything");
        Assert.Equal("English (United States)", language.Text);
    }

    [AvaloniaFact]
    public async Task ASelectionInAFileWithoutALanguageShowsTheLanguageOfTheApp()
    {
        using var fixture = new WindowFixture();
        var (window, tab) = await OpenAsync(fixture, Document(fixture, T("one two"), T("three four")));
        var blocks = tab.Docx.Model.Body.Blocks;
        Caret(window, tab, 0, 0);
        Select(window, tab, new TextPosition(StoryRef.Body, (Paragraph)blocks[0], 2), new TextPosition(StoryRef.Body, (Paragraph)blocks[1], 3));

        Assert.True(window.StatusItems.Language.IsVisible);
        Assert.Equal("English (United States)", window.StatusItems.Language.Text);
    }

    // A file can fill the language of a text with anything: a character nobody sees is no name.
    [AvaloniaTheory]
    [InlineData("en", "Unknown language")]
    [InlineData("de", "Unbekannte Sprache")]
    public async Task ALanguageThatCannotBeShownIsUnknownAndNotBlank(string ui, string expected) => await InLanguageAsync(ui, async () =>
    {
        using var fixture = new WindowFixture();
        var (window, tab) = await OpenAsync(fixture, Document(fixture, T("one two", "\u200B")));
        Caret(window, tab, 0, 1);

        Assert.True(window.StatusItems.Language.IsVisible);
        Assert.Equal(expected, window.StatusItems.Language.Text);
        var picker = Command(window, WriteCommandIds.SpellLanguage).Picker!;
        Assert.Equal(expected, picker.SelectedLabel!());
    });

    // The UI language of a system without a language of its own (LANG=C) has no name either.
    [AvaloniaFact]
    public async Task ATextWithoutALanguageHasALanguageToShowUnderTheInvariantCulture() => await InLanguageAsync(string.Empty, async () =>
    {
        using var fixture = new WindowFixture();
        var (window, tab) = await OpenAsync(fixture, Document(fixture, T("one two")));
        Caret(window, tab, 0, 1);

        Assert.True(window.StatusItems.Language.IsVisible);
        Assert.Equal("Unknown language", window.StatusItems.Language.Text);
        Assert.Empty(WriteAutomationNameTests.Unnamed(window));
    });

    [AvaloniaFact]
    public async Task ASelectionWithoutALanguageOfItsOwnShowsTheOneAtItsStartAndReadsOnce()
    {
        using var fixture = new WindowFixture();
        var (window, tab) = await OpenAsync(fixture, Document(fixture, T("Guten Tag", "de-DE"), T("Good day", "en-GB")));
        var blocks = tab.Docx.Model.Body.Blocks;
        var (first, second) = ((Paragraph)blocks[0], (Paragraph)blocks[1]);
        Caret(window, tab, 0, 0);
        Caret(window, tab, 1, 2);
        var language = window.StatusItems.Language;
        Assert.Equal("English (United Kingdom)", language.Text);
        var reads = tab.Editor!.FactReads;

        Select(window, tab, new TextPosition(StoryRef.Body, first, 9), new TextPosition(StoryRef.Body, second, 0));
        Assert.Equal("German", language.Text);
        window.FormatRefresh!.Request();
        window.FormatRefresh.Flush();
        Assert.Equal(reads + 1, tab.Editor.FactReads);

        // Dragged upwards it still starts where the text does.
        Select(window, tab, new TextPosition(StoryRef.Body, second, 0), new TextPosition(StoryRef.Body, first, 9));
        Assert.Equal("German", language.Text);

        // A selection that covers both says that it is mixed.
        Select(window, tab, new TextPosition(StoryRef.Body, first, 0), new TextPosition(StoryRef.Body, second, 4));
        Assert.Equal(ShellStrings.PickerMixed, language.Text);
    }

    [AvaloniaFact]
    public async Task TheBarForgetsTheLanguageOfAClosedDocument()
    {
        using var fixture = new WindowFixture();
        var (window, first) = await OpenAsync(fixture, Document(fixture, T("Guten Tag", "de-DE")));
        var second = Assert.IsType<Opened>(await window.Flow.OpenAsync(fixture.Copy(WindowFixture.Poi, "b.docx"))).Tab;
        await WindowFixture.WaitAsync(() => window.ActiveView is { IsLayoutComplete: true } && second.Runner.FullModelReady);
        var save = second.EnsureEditor().BeginSave();
        window.Workspace.Select(first);
        Caret(window, first, 0, 1);
        Assert.True(window.KnowsLanguageOf(first));
        Assert.Equal("German", window.StatusItems.Language.Text);

        // The document that comes to the front is being saved, so its selection is not read now: the bar shows the language the file names for its text.
        window.Workspace.Close(first);
        WindowFixture.Pump();
        Assert.False(window.KnowsLanguageOf(first));
        Assert.True(window.StatusItems.Language.IsVisible);
        Assert.Equal("English (United States)", window.StatusItems.Language.Text);
        save.Dispose();
    }

    [AvaloniaFact]
    public async Task TheViewSwitchFollowsTheView()
    {
        using var fixture = new WindowFixture();
        var (window, _) = await OpenAsync(fixture, WindowFixture.Poi);
        var (page, writing) = (window.StatusItems.View[0], window.StatusItems.View[1]);
        Assert.Contains("switch", page.Classes);
        Assert.Contains("switch", writing.Classes);
        Assert.Contains("checked", page.Classes);
        Assert.DoesNotContain("checked", writing.Classes);

        Click(writing);
        Layout(window);
        Assert.Equal(WriteView.Writing, window.ActiveView!.Mode);
        Assert.Contains("checked", writing.Classes);
        Assert.DoesNotContain("checked", page.Classes);

        Assert.True(window.RunCommand(WriteCommandIds.PageView));
        Layout(window);
        Assert.Contains("checked", page.Classes);
        Assert.DoesNotContain("checked", writing.Classes);
    }

    [AvaloniaFact]
    public async Task AClickInTheBarGivesTheKeyboardBackToThePage()
    {
        using var fixture = new WindowFixture();
        var (window, tab) = await OpenAsync(fixture, Document(fixture, T("one two")));

        // The fill of the view that is on is a brush of the app's ink; without it the pointer finds nothing there.
        ShellTheme.Apply(Application.Current!, ThemeMode.Light, AppInk.Write, forceHighContrast: false);
        Caret(window, tab, 0, 0);
        var minus = window.Status.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "PART_ZoomOut");
        var plus = window.Status.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "PART_ZoomIn");
        foreach (var (button, typed) in new (Control, string)[] { (window.StatusItems.View[1], "a"), (window.StatusItems.View[0], "b"), (minus, "c"), (plus, "d") })
        {
            PointerClick(window, button);
            await Task.Delay(50);
            WindowFixture.Pump();
            Assert.True(window.ActiveView!.IsFocused, $"after a click on {button.Name ?? AutomationProperties.GetName(button)}");
            window.KeyTextInput(typed);
            WindowFixture.Pump();
        }

        var paragraph = (Paragraph)tab.Docx.Model.Body.Blocks[0];
        Assert.Equal("abcdone two", ParagraphProjection.Build(paragraph, ProjectionHost.Plain).Text);

        // An entry of the zoom menu chosen with the pointer, too.
        PointerClick(window, ZoomValue(window));
        await Task.Delay(50);
        Layout(window);
        var menu = window.Status.ZoomMenu!;
        Assert.True(menu.IsOpen);
        var entry = menu.Items.OfType<MenuItem>().ElementAt(1);
        var root = TopLevel.GetTopLevel(entry)!;
        var at = entry.TranslatePoint(new Point(entry.Bounds.Width / 2, entry.Bounds.Height / 2), root)!.Value;
        root.MouseMove(at);
        root.MouseDown(at, MouseButton.Left);
        root.MouseUp(at, MouseButton.Left);
        await Task.Delay(50);
        Layout(window);
        Assert.False(menu.IsOpen);
        Assert.Equal(ZoomMode.FitWidth, window.ActiveView!.ZoomMode);
        Assert.True(window.ActiveView.IsFocused);

        // And a second click on the value, which lands on the layer of the open menu and only closes it.
        PointerClick(window, ZoomValue(window));
        Assert.True(menu.IsOpen);
        var value = CentreOf(window, ZoomValue(window));
        window.MouseDown(value, MouseButton.Left);
        window.MouseUp(value, MouseButton.Left);
        await Task.Delay(50);
        Layout(window);
        Assert.False(menu.IsOpen);
        Assert.True(window.ActiveView.IsFocused);
    }

    [AvaloniaTheory]
    [InlineData("en", "Ctrl+")]
    [InlineData("de", "Strg+")]
    public async Task TheZoomMenuShowsTheShortcuts(string language, string command) => await InLanguageAsync(language, async () =>
    {
        using var fixture = new WindowFixture();
        var (window, _) = await OpenAsync(fixture, Document(fixture, T("one two")));
        PointerClick(window, ZoomValue(window));
        Layout(window);
        var modifier = OperatingSystem.IsMacOS() ? "⌘" : command;
        Assert.Equal(
            [modifier + "0", modifier + "1", modifier + "2"],
            window.Status.ZoomMenu!.Items.OfType<MenuItem>().Select(i => i.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Name == "PART_InputGestureText").Text));
        window.Status.ZoomMenu.Hide();
    });

    [AvaloniaFact]
    public async Task TheZoomMenuKeepsTheKeyboardAfterAClick()
    {
        using var fixture = new WindowFixture();
        var (window, tab) = await OpenAsync(fixture, Document(fixture, T("one two")));
        ShellTheme.Apply(Application.Current!, ThemeMode.Light, AppInk.Write, forceHighContrast: false);
        Caret(window, tab, 0, 0);
        Assert.True(window.ActiveView!.Focus());
        await Task.Delay(350);

        async Task OpenMenuAsync()
        {
            PointerClick(window, ZoomValue(window));
            await Task.Delay(100);
            Layout(window);
            Assert.True(window.Status.ZoomMenu!.IsOpen);
            Assert.False(window.ActiveView.IsFocused, "the page has not taken the keyboard from the open menu");
        }

        await OpenMenuAsync();
        Press(window, PhysicalKey.Escape);
        Assert.False(window.Status.ZoomMenu!.IsOpen);

        await OpenMenuAsync();
        var entries = window.Status.ZoomMenu.Items.OfType<MenuItem>().ToList();
        Press(window, PhysicalKey.ArrowDown);
        var chosen = entries.FindIndex(e => e.IsSelected || e.IsFocused);
        Assert.True(chosen >= 0, "Down goes to an entry");
        for (; chosen < 1; chosen++)
        {
            Press(window, PhysicalKey.ArrowDown);
        }

        Press(window, PhysicalKey.Enter);
        Assert.False(window.Status.ZoomMenu.IsOpen);
        Assert.Equal(ZoomMode.FitWidth, window.ActiveView.ZoomMode);
        Assert.Equal("one two", ParagraphProjection.Build((Paragraph)tab.Docx.Model.Body.Blocks[0], ProjectionHost.Plain).Text);
    }

    [AvaloniaFact]
    public async Task TheListsOfTheOtherItemsKeepTheKeyboardAfterAClick()
    {
        using var fixture = new WindowFixture();
        var (window, tab) = await OpenAsync(fixture, Document(fixture, T("one two")));
        ShellTheme.Apply(Application.Current!, ThemeMode.Light, AppInk.Write, forceHighContrast: false);
        await WindowFixture.WaitAsync(() => window.StatusItems.Words.IsVisible);
        Assert.True(window.ActiveView!.Focus());
        await Task.Delay(350);
        Caret(window, tab, 0, 1);

        PointerClick(window, window.StatusItems.Words);
        await Task.Delay(100);
        Layout(window);
        Assert.True(window.WordCountFlyout!.IsOpen);
        Assert.False(window.ActiveView.IsFocused);
        Press(window, PhysicalKey.Escape);
        Assert.False(window.WordCountFlyout.IsOpen);

        PointerClick(window, window.StatusItems.Language);
        await Task.Delay(100);
        Layout(window);
        var picker = window.Ribbon.Band.GetVisualDescendants().OfType<RibbonPicker>().Single(p => p.Command.Id == WriteCommandIds.SpellLanguage);
        Assert.True(picker.IsDropDownOpen);
        Assert.False(window.ActiveView.IsFocused);
        Press(window, PhysicalKey.Escape);
        Assert.False(picker.IsDropDownOpen);
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnItemWhoseListTakesNoFocusKeepsItWhileTheListIsOpen(bool byCommand)
    {
        using var fixture = new WindowFixture();
        var (window, _) = await OpenAsync(fixture, WindowFixture.Poi);
        var item = new StatusItem { Text = "more" };
        var popup = new Popup { Child = new TextBlock { Text = "nothing to focus" }, PlacementTarget = item, Placement = PlacementMode.Top, IsLightDismissEnabled = true };
        ((ISetLogicalParent)popup).SetParent(item);
        if (byCommand)
        {
            item.Command = new CommandDefinition("test.more", "More", "Raffica.Icon.Save", "1", () => popup.IsOpen = true);
        }
        else
        {
            item.Click += (_, _) => popup.IsOpen = true;
        }

        window.Status.Leading.Add(item);
        Assert.True(window.ActiveView!.Focus());
        await Task.Delay(350);

        PointerClick(window, item);
        await Task.Delay(100);
        Layout(window);
        Assert.True(popup.IsOpen);
        Assert.True(item.IsFocused, "the page has not taken the keyboard from the item of the open list");
        popup.IsOpen = false;
    }

    private static void Press(WriteWindow window, PhysicalKey key, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        window.KeyPressQwerty(key, modifiers);
        window.KeyReleaseQwerty(key, modifiers);
        WindowFixture.Pump();
    }

    [AvaloniaFact]
    public async Task TheKeyboardStaysInTheBarItWentTo()
    {
        using var fixture = new WindowFixture();
        var (window, tab) = await OpenAsync(fixture, Document(fixture, T("one two")));
        Caret(window, tab, 0, 0);
        await Task.Delay(350);
        WindowFixture.Pump();

        Press(window, PhysicalKey.F6);
        Press(window, PhysicalKey.F6);
        Assert.True(window.Status.IsKeyboardFocusWithin);
        for (var i = 0; i < 12 && !window.StatusItems.View[1].IsFocused; i++)
        {
            Press(window, PhysicalKey.Tab);
        }

        Assert.True(window.StatusItems.View[1].IsFocused);
        Press(window, PhysicalKey.Enter);
        await Task.Delay(50);
        WindowFixture.Pump();
        Assert.Equal(WriteView.Writing, window.ActiveView!.Mode);
        Assert.True(window.StatusItems.View[1].IsFocused);

        Press(window, PhysicalKey.Tab);
        Press(window, PhysicalKey.Enter);
        await Task.Delay(50);
        WindowFixture.Pump();
        Assert.True(window.Status.IsKeyboardFocusWithin);
    }

    [AvaloniaFact]
    public async Task TheZoomMenuRunsTheZoomCommands()
    {
        using var fixture = new WindowFixture();
        var (window, _) = await OpenAsync(fixture, WindowFixture.Poi);
        var view = window.ActiveView!;
        Assert.Equal(0, window.Status.ZoomMenuBuildCount);

        Click(ZoomValue(window));
        var menu = window.Status.ZoomMenu!;
        Assert.True(menu.IsOpen);
        var items = menu.Items.OfType<MenuItem>().ToList();
        Assert.Equal(3, items.Count);
        items[1].RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
        WindowFixture.Pump();
        Assert.Equal(ZoomMode.FitWidth, view.ZoomMode);
        items[2].RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
        WindowFixture.Pump();
        Assert.Equal(ZoomMode.FitPage, view.ZoomMode);
        menu.Hide();
        Assert.Equal(WriteWindow.ZoomText(view.Zoom), window.Status.ZoomText);
    }

    [AvaloniaFact]
    public async Task TheStoryTextIsTheNote()
    {
        using var fixture = new WindowFixture();
        var (window, tab) = await OpenAsync(fixture, Document(fixture, T("Body text")));
        Assert.Null(window.Status.Context);
        Caret(window, tab, 0, 1);
        Assert.True(window.RunCommand(WriteCommandIds.InsertPageNumber, "footer:center:plain"));
        Layout(window);
        await WindowFixture.WaitAsync(() => window.ActiveView is { IsLayoutComplete: true });
        Assert.Null(window.Status.Context);
        await SectionsPaneTests.EnterFooterAsync(window, window.ActiveView!, 0);

        // The caret in a header or footer is named by the note of the bar, not by an item.
        Assert.Equal(StoryKind.HeaderFooter, tab.Editor!.Caret!.Value.Story.Kind);
        Assert.False(string.IsNullOrEmpty(window.Status.Context));
        Assert.True(window.Status.IsContextShown);
        Assert.DoesNotContain(window.Status.Leading.Concat(window.Status.Trailing).OfType<StatusItem>(), i => i.Text == window.Status.Context);
    }

    [AvaloniaTheory]
    [InlineData("en")]
    [InlineData("de")]
    public async Task EveryItemFitsANarrowWindow(string language) => await InLanguageAsync(language, async () =>
    {
        using var fixture = new WindowFixture();
        var (window, tab) = await OpenAsync(fixture, Document(fixture, T("one two", "en-GB")));
        window.Width = 1024;
        Caret(window, tab, 0, 1);
        var items = window.StatusItems;
        await WindowFixture.WaitAsync(() => items.Words.IsVisible);
        items.Page.Text = WriteStrings.Fill(WriteStrings.StatusPositionFormat, 1234, 1234);
        items.Words.Text = WriteWindow.WordCountText(888888);
        Layout(window);

        Control[] shown = [items.Page, items.Words, items.Language, .. items.View, ZoomValue(window)];
        var edge = 0.0;
        foreach (var control in shown)
        {
            var left = control.TranslatePoint(default, window)!.Value.X;
            Assert.True(left >= edge - 0.5, $"{control} starts at {left} before the one in front of it ends at {edge}");
            Assert.True(control.Bounds.Width >= control.DesiredSize.Width - control.Margin.Left - control.Margin.Right - 0.5, $"{control} is cut");
            edge = left + control.Bounds.Width;
        }

        Assert.True(edge <= window.ClientSize.Width, $"the zoom value ends at {edge}");

        // The notes keep room to read between the items.
        Assert.True(items.View[0].TranslatePoint(default, window)!.Value.X - (items.Language.TranslatePoint(default, window)!.Value.X + items.Language.Bounds.Width) >= 120);
    });

    [AvaloniaFact]
    public async Task AFigureOfThreeDigitsDoesNotMoveTheItemsBesideThePage()
    {
        foreach (var language in new[] { "en", "de" })
        {
            await InLanguageAsync(language, async () =>
            {
                using var fixture = new WindowFixture();
                var (window, _) = await OpenAsync(fixture, WindowFixture.Poi);
                var page = window.StatusItems.Page;
                page.Text = WriteStrings.Fill(WriteStrings.StatusPositionFormat, 1, 310);
                Layout(window);
                var width = page.Bounds.Width;
                page.Text = WriteStrings.Fill(WriteStrings.StatusPositionFormat, 308, 310);
                Layout(window);
                Assert.Equal(width, page.Bounds.Width);
            });
        }
    }

    [AvaloniaFact]
    public async Task StartupCreatesNoStatusWork()
    {
        using var fixture = new WindowFixture();
        var window = fixture.Show();
        Assert.Equal(0, window.WordCountsMade);

        // The words are counted after the first sharp page, never on the way to it.
        int? atFirstPage = null;
        window.FirstSharpPageDrawn += _ => atFirstPage = window.WordCountsMade;
        var tab = Assert.IsType<Opened>(await window.Flow.OpenAsync(WindowFixture.Poi)).Tab;
        await WindowFixture.WaitAsync(() => window.WordCountOf(tab) is { IsComplete: true });
        Assert.Equal(0, atFirstPage);
        Assert.Equal(1, window.WordCountsMade);

        Assert.Null(window.WordCountFlyout);
        Assert.Null(window.Status.ZoomMenu);
        Assert.Equal(0, window.Status.ZoomMenuBuildCount);
        Assert.Null(tab.Editor);
        Assert.False(window.StatusItems.Language.IsVisible);
        Assert.Equal(0, window.SpellPickerSet.ListReads);
        Assert.Equal(0, window.SpellFactReads);
        Assert.Null(window.Frame.LeftPane);
        Assert.Null(window.Frame.RightPane);
    }

    [AvaloniaFact]
    public async Task AMeasurementRunCountsNoWords()
    {
        using var fixture = new WindowFixture { MeasureSwitch = "--measure-typing" };
        var window = fixture.ShowWith(null, null, WindowFixture.Poi);
        await WindowFixture.WaitAsync(() => window.ActiveView is { FirstSharpPageShown: true });
        WindowFixture.Pump();
        Assert.Equal(0, window.WordCountsMade);
        Assert.False(window.StatusItems.Words.IsVisible);
    }

    [AvaloniaFact]
    public async Task AKeyLeavesTheCountsAndTheLanguageToThePause()
    {
        using var fixture = new WindowFixture();
        var (window, tab) = await OpenAsync(fixture, Document(fixture, T("one two")));
        Assert.True(window.ActiveView!.Focus());

        // The view takes the session (and with it a caret of its own) with the first operation.
        window.ActiveView.ApplyOperation(_ => null);
        WindowFixture.Pump();
        Caret(window, tab, 0, 1);
        await WindowFixture.WaitAsync(() => window.WordCountOf(tab) is { IsComplete: true });
        WindowFixture.Pump();
        window.FormatRefresh!.Flush();
        window.ViewStatesRefresh?.Flush();
        var reads = window.LanguageReads;
        var counter = window.WordCountOf(tab)!;
        var counted = counter.BlocksCounted;
        var changes = 0;
        var counts = counter.Current;
        counter.Changed += () => changes++;

        for (var i = 0; i < 20; i++)
        {
            window.KeyTextInput("x");
        }

        Assert.Equal("o" + new string('x', 20) + "ne two", ParagraphProjection.Build((Paragraph)tab.Docx.Model.Body.Blocks[0], ProjectionHost.Plain).Text);
        Assert.Equal(reads, window.LanguageReads);
        Assert.Equal(counted, counter.BlocksCounted);
        Assert.Equal(0, changes);
        Assert.Equal(counts, counter.Current);
        Assert.Equal("2 words", window.StatusItems.Words.Text);
        window.FormatRefresh.Flush();
        Assert.True(window.LanguageReads > reads);
    }

}
