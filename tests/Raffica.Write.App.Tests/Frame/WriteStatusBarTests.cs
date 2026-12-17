using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using Raffica.Core.Viewing;
using Raffica.Shell.Frame;
using Raffica.Shell.Localization;
using Raffica.Write;
using Raffica.Write.Commands;
using Raffica.Write.Documents;
using Raffica.Write.Editing;
using Raffica.Write.Model;
using Raffica.Write.Proofing;
using Raffica.Write.Settings;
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
    public async Task TheLanguageItemSaysWhenTheSelectionMixesLanguagesAndWhyItIsOff()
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

        // Between two spaces the caret touches no word, which is the command's own reason.
        Caret(window, tab, 0, 10);
        var command = Command(window, WriteCommandIds.SpellLanguage);
        Assert.False(command.IsEnabled);
        Assert.False(window.StatusItems.Language.IsEnabled);
        Assert.Equal(WriteStrings.ReasonSpellNoWord, Assert.IsType<Raffica.Shell.Controls.TooltipContent>(ToolTip.GetTip(window.StatusItems.Language)).Description);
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
        Caret(window, tab, 0, 1);
        await WindowFixture.WaitAsync(() => window.WordCountOf(tab) is { IsComplete: true });
        WindowFixture.Pump();
        window.FormatRefresh!.Flush();
        window.ViewStatesRefresh?.Flush();
        var reads = window.LanguageReads;

        var paragraph = (Paragraph)tab.Docx.Model.Body.Blocks[0];
        for (var i = 0; i < 20; i++)
        {
            var at = new TextPosition(StoryRef.Body, paragraph, i);
            Assert.NotNull(window.ActiveView!.ApplyOperation(ed => ed.InsertText(new TextRange(at, at), "x")));
            paragraph = (Paragraph)tab.Docx.Model.Body.Blocks[0];
        }

        Assert.Equal(reads, window.LanguageReads);
        window.FormatRefresh.Flush();
        Assert.True(window.LanguageReads > reads);
    }

}
