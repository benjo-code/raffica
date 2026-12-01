using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using Raffica.Shell.Controls;
using Raffica.Write.Commands;
using Raffica.Write.Dialogs;
using Raffica.Write.Editing;
using Raffica.Write.Model;
using Xunit;

namespace Raffica.WriteApp.Tests.Dialogs;

/// <summary>The Link card (milestone 4.5c): the text, where the link goes, the answers, and the focus of the first box in the host of the dialogs.</summary>
public sealed class LinkEditCardTests
{
    private static readonly LinkPlace Heading = new(LinkPlaceKind.Heading, new TextPosition(StoryRef.Body, new Paragraph(), 0), null, "1 Introduction");
    private static readonly LinkPlace Mark = new(LinkPlaceKind.Bookmark, new TextPosition(StoryRef.Body, new Paragraph(), 0), "Summary", "Summary");

    private static LinkEditContext New(string text = "") => new(text, string.Empty, null, Editing: false, [Heading, Mark]);

    private static LinkEditContext Editing(string text, string address, string? anchor = null) => new(text, address, anchor, Editing: true, [Heading, Mark]);

    private static (CardWindow Card, List<LinkEditRequest?> Answers) Show(LinkEditContext context)
    {
        var answers = new List<LinkEditRequest?>();
        return (new CardWindow(LinkEditCard.Create(context, answers.Add)), answers);
    }

    private static string Hint(CardWindow card) => card.Find<TextBlock>("PART_Hint") is { IsVisible: true } hint ? hint.Text ?? string.Empty : string.Empty;

    [AvaloniaFact]
    public void TheTextBoxHasTheFocus()
    {
        foreach (var context in new[] { New("selected"), Editing("there", "https://example.org/") })
        {
            var host = new DialogHost();
            var window = new Window { Width = 800, Height = 700, Content = host };
            window.Show();
            CardWindow.Pump();

            host.Show(LinkEditCard.Create(context, _ => { }));
            CardWindow.Pump();

            var focused = Assert.IsType<TextBox>(window.FocusManager!.GetFocusedElement());
            Assert.Equal("PART_Text", focused.Name);
            window.Close();
        }
    }

    [AvaloniaFact]
    public void ANewLinkIsInsertedWithTheNormalizedAddress()
    {
        var (card, answers) = Show(New());
        using (card)
        {
            Assert.Null(card.FindOrNull<Button>("PART_Remove"));
            Assert.Equal(WriteStrings.LinkInsert, card.Find<Button>("PART_Ok").Content);
            Assert.True(card.Find<RadioButton>("PART_Web").IsChecked);
            card.Type("PART_Text", "Raffica");
            card.Type("PART_Address", "  www.example.org  ");
            card.Click("PART_Ok");
        }

        Assert.Equal([new LinkEditRequest(LinkEditAction.Apply, "Raffica", "https://www.example.org", null)], answers);
    }

    [AvaloniaFact]
    public void EnterInTheAddressAnswersTheCardAndEscCancels()
    {
        var (card, answers) = Show(New("selected"));
        using (card)
        {
            card.Type("PART_Address", "a@b.org");
            card.Press(card.Find<TextBox>("PART_Address"), PhysicalKey.Enter, Key.Enter);
        }

        Assert.Equal("mailto:a@b.org", Assert.Single(answers)!.Address);

        var (second, cancelled) = Show(New("selected"));
        using (second)
        {
            second.Press(second.Find<TextBox>("PART_Text"), PhysicalKey.Escape, Key.Escape);
        }

        Assert.Equal([null], cancelled);
    }

    [AvaloniaFact]
    public void ARefusedAddressShowsAHintAndStaysOpen()
    {
        var (card, answers) = Show(New("selected"));
        using (card)
        {
            foreach (var typed in new[] { string.Empty, "www.", "javascript:alert(1)", "file:///C:/x", "https://a.org/a b", "https://a.org/" + new string('a', 3000) })
            {
                card.Type("PART_Address", typed);
                Assert.Equal(string.Empty, Hint(card));
                card.Click("PART_Ok");
                Assert.Equal(WriteStrings.LinkProblemAddress, Hint(card));
                Assert.Empty(answers);

                // The next change takes the hint away.
                card.Type("PART_Address", typed + "x");
                Assert.Equal(string.Empty, Hint(card));
            }

            card.Type("PART_Address", "  https://a.org/  ");
            card.Click("PART_Ok");
        }

        Assert.Equal("https://a.org/", Assert.Single(answers)!.Address);
    }

    [AvaloniaFact]
    public void ANewLinkWithoutATextShowsAHint()
    {
        var (card, answers) = Show(New());
        using (card)
        {
            card.Type("PART_Address", "https://a.org/");
            card.Click("PART_Ok");
            Assert.Equal(WriteStrings.LinkProblemNoText, Hint(card));
        }

        Assert.Empty(answers);
    }

    [AvaloniaFact]
    public void EditingShowsTheAddressAndRemove()
    {
        var (card, answers) = Show(Editing("there", "https://example.org/old"));
        using (card)
        {
            Assert.Equal("there", card.Find<TextBox>("PART_Text").Text);
            Assert.Equal("https://example.org/old", card.Find<TextBox>("PART_Address").Text);
            Assert.True(card.Find<RadioButton>("PART_Web").IsChecked);
            Assert.Equal(WriteStrings.LinkApply, card.Find<Button>("PART_Ok").Content);
            Assert.Equal(WriteStrings.LinkRemove, card.Find<Button>("PART_Remove").Content);
            card.Click("PART_Remove");
        }

        Assert.Equal([new LinkEditRequest(LinkEditAction.Remove, "there", null, null)], answers);
    }

    [AvaloniaFact]
    public void AnAddressWriteDoesNotOpenIsShownKeptWhenUnchangedAndReplacedByAGoodOne()
    {
        var (card, answers) = Show(Editing("there", "file:///C:/a b.txt"));
        using (card)
        {
            Assert.Equal("file:///C:/a b.txt", card.Find<TextBox>("PART_Address").Text);
            card.Type("PART_Text", "elsewhere");
            card.Click("PART_Ok");
        }

        // The unchanged address goes back as it was: the editor keeps the relationship.
        Assert.Equal([new LinkEditRequest(LinkEditAction.Apply, "elsewhere", "file:///C:/a b.txt", null)], answers);

        var (second, replaced) = Show(Editing("there", "file:///C:/x"));
        using (second)
        {
            second.Type("PART_Address", "file:///C:/y");
            second.Click("PART_Ok");
            Assert.Equal(WriteStrings.LinkProblemAddress, Hint(second));
            second.Type("PART_Address", "www.example.org");
            second.Click("PART_Ok");
        }

        Assert.Equal("https://www.example.org", Assert.Single(replaced)!.Address);
    }

    [AvaloniaFact]
    public void PlacesListHeadingsAndBookmarks()
    {
        var (card, answers) = Show(New("selected"));
        using (card)
        {
            var list = card.Find<ListBox>("PART_Places");
            Assert.False(list.IsEffectivelyVisible);
            card.Find<RadioButton>("PART_Place").IsChecked = true;
            CardWindow.Pump();

            Assert.True(list.IsEffectivelyVisible);
            Assert.False(card.Find<TextBox>("PART_Address").IsEffectivelyVisible);
            Assert.Equal(["1 Introduction", "Summary"], list.ItemsSource!.Cast<string>().ToArray());
            list.SelectedIndex = 1;
            card.Click("PART_Ok");
        }

        Assert.Equal([new LinkEditRequest(LinkEditAction.Apply, "selected", null, Mark)], answers);
    }

    [AvaloniaFact]
    public void ADocumentWithoutPlacesSaysSoAndKeepsTheCardOpen()
    {
        var (card, answers) = Show(new LinkEditContext("selected", string.Empty, null, false, []));
        using (card)
        {
            card.Find<RadioButton>("PART_Place").IsChecked = true;
            CardWindow.Pump();
            Assert.Contains(WriteStrings.LinkNoPlaces, card.Texts());
            card.Click("PART_Ok");
            Assert.Equal(WriteStrings.LinkProblemNoPlace, Hint(card));
        }

        Assert.Empty(answers);
    }

    [AvaloniaFact]
    public void EditingALinkToAPlaceSelectsItsPlace()
    {
        // A bookmark the list shows is selected, whatever the case of the anchor.
        var (card, answers) = Show(Editing("there", string.Empty, "summary"));
        using (card)
        {
            Assert.True(card.Find<RadioButton>("PART_Place").IsChecked);
            Assert.Equal(1, card.Find<ListBox>("PART_Places").SelectedIndex);
            card.Click("PART_Ok");
        }

        Assert.Equal(Mark, Assert.Single(answers)!.Place);

        // A hidden bookmark (a heading link, a table of contents) is an entry of its own, so that Apply keeps the destination.
        var (second, kept) = Show(Editing("there", string.Empty, "_Ref123"));
        using (second)
        {
            var list = second.Find<ListBox>("PART_Places");
            Assert.Equal(0, list.SelectedIndex);
            Assert.Equal([WriteStrings.LinkCurrentPlace, "1 Introduction", "Summary"], list.ItemsSource!.Cast<string>().ToArray());
            second.Click("PART_Ok");
        }

        var place = Assert.Single(kept)!.Place!;
        Assert.Equal((LinkPlaceKind.Bookmark, "_Ref123"), (place.Kind, place.Bookmark));
    }

    [AvaloniaFact]
    public void AnUnchangedTextIsGivenBackExactly()
    {
        var raw = "first\nsecond\uFFFC\tend";
        var (card, answers) = Show(Editing(raw, "https://example.org/"));
        using (card)
        {
            Assert.Equal("first second\tend", card.Find<TextBox>("PART_Text").Text);
            card.Click("PART_Ok");
        }

        Assert.Equal(raw, Assert.Single(answers)!.Text);

        var (second, changed) = Show(Editing(raw, "https://example.org/"));
        using (second)
        {
            second.Type("PART_Text", "other");
            second.Click("PART_Ok");
        }

        Assert.Equal("other", Assert.Single(changed)!.Text);
    }

    [AvaloniaFact]
    public void ATextTheBoxCannotKeepIsReadOnlyWithItsReasonAndComesBackAsItIs()
    {
        // The footnote's mark in the text of the selection, which the box leaves out.
        var raw = "Referenc" + ParagraphProjection.ObjectChar + "e";
        var (card, answers) = Show(Editing(raw, "https://example.org/") with { TextFixed = true });
        using (card)
        {
            var box = card.Find<TextBox>("PART_Text");
            Assert.True(box.IsReadOnly);
            Assert.Equal("Reference", box.Text);
            Assert.Equal(WriteStrings.ReasonLinkTextFixed, card.Find<TextBlock>("PART_TextFixed").Text);
            Assert.Contains(WriteStrings.ReasonLinkTextFixed, card.Texts());
            Assert.Equal(WriteStrings.ReasonLinkTextFixed, AutomationProperties.GetHelpText(box));

            // Even a text that got into the box another way is not answered.
            card.Type("PART_Text", "REFERENCE");
            card.Type("PART_Address", "https://example.org/other");
            card.Click("PART_Ok");
        }

        Assert.Equal([new LinkEditRequest(LinkEditAction.Apply, raw, "https://example.org/other", null)], answers);

        var (second, _) = Show(Editing("there", "https://example.org/"));
        using (second)
        {
            Assert.False(second.Find<TextBox>("PART_Text").IsReadOnly);
            Assert.Null(second.FindOrNull<TextBlock>("PART_TextFixed"));
        }
    }

    [AvaloniaFact]
    public void TheDestinationHasTheFocusWhenTheTextCannotBeChanged()
    {
        foreach (var (context, name) in new[] { (New("selected") with { TextFixed = true }, "PART_Address"), (Editing("there", string.Empty, "summary") with { TextFixed = true }, "PART_Places") })
        {
            var host = new DialogHost();
            var window = new Window { Width = 800, Height = 700, Content = host };
            window.Show();
            CardWindow.Pump();

            host.Show(LinkEditCard.Create(context, _ => { }));
            CardWindow.Pump();

            var focused = Assert.IsAssignableFrom<Control>(window.FocusManager!.GetFocusedElement());
            Assert.True(focused.Name == name || focused.GetVisualAncestors().OfType<Control>().Any(a => a.Name == name), focused.GetType().Name + " " + focused.Name);
            window.Close();
        }
    }

    [AvaloniaFact]
    public void TheFirstAnswerCounts()
    {
        var (card, answers) = Show(Editing("there", "https://example.org/"));
        using (card)
        {
            card.Click("PART_Cancel");
            card.Click("PART_Ok");
            card.Click("PART_Remove");
            Assert.Contains(card.Dialog.GetVisualDescendants().OfType<Button>(), b => b.IsDefault && b.Name == "PART_Ok");
        }

        Assert.Equal([null], answers);
    }
}
