using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Raffica.Write;
using Raffica.Write.Dialogs;
using Raffica.Write.Settings;
using Xunit;

namespace Raffica.WriteApp.Tests.Dialogs;

/// <summary>The author name card (milestone 4.6b): asked once, never filled from the system, trimmed and capped.</summary>
public sealed class AuthorNameCardTests
{
    private static (CardWindow Window, List<(string Name, string Initials)?> Answers) Show(string name = "", string initials = "")
    {
        var answers = new List<(string Name, string Initials)?>();
        return (new CardWindow(AuthorNameCard.Create(name, initials, answers.Add)), answers);
    }

    [AvaloniaFact]
    public void TheCardAsksForANameAndRefusesAnEmptyOne()
    {
        var (card, answers) = Show();
        using var _ = card;
        Assert.Equal(WriteStrings.AuthorTitle, card.Dialog.Title);
        Assert.Equal(string.Empty, card.Find<TextBox>("PART_Name").Text ?? string.Empty);
        Assert.False(card.Find<TextBlock>("PART_Hint").IsVisible);

        card.Type("PART_Name", "   ");
        card.Click("PART_Ok");

        Assert.Empty(answers);
        var hint = card.Find<TextBlock>("PART_Hint");
        Assert.True(hint.IsVisible);
        Assert.Equal(WriteStrings.AuthorProblemEmpty, hint.Text);

        card.Type("PART_Name", "Ada Lovelace");
        Assert.False(hint.IsVisible);
        card.Click("PART_Ok");
        Assert.Equal([("Ada Lovelace", "AL")], answers.Select(a => a!.Value));
    }

    [Theory]
    [InlineData("Ada Lovelace", "AL")]
    [InlineData("ada", "A")]
    [InlineData("jean paul sartre", "JPS")]
    [InlineData("Anna Maria Luisa von Trapp", "AML")]
    [InlineData("  Ada   Lovelace  ", "AL")]
    [InlineData("Ada 42 Lovelace", "AL")]
    [InlineData("1234", "")]
    [InlineData("", "")]
    [InlineData("élodie östberg", "ÉÖ")]
    [InlineData("\U00010400bc d", "\U00010400D")]
    public void InitialsAreOfferedFromTheName(string name, string expected) => Assert.Equal(expected, AuthorNameCard.InitialsFor(name));

    [AvaloniaFact]
    public void TypingTheNameOffersInitialsUntilTheUserEditsThem()
    {
        var (card, answers) = Show();
        using var _ = card;
        card.Type("PART_Name", "Grace Hopper");
        Assert.Equal("GH", card.Find<TextBox>("PART_Initials").Text);

        card.Type("PART_Initials", "gmh");
        card.Type("PART_Name", "Grace Brewster Hopper");
        Assert.Equal("gmh", card.Find<TextBox>("PART_Initials").Text);

        card.Click("PART_Ok");
        Assert.Equal([("Grace Brewster Hopper", "gmh")], answers.Select(a => a!.Value));
    }

    [AvaloniaFact]
    public void AGivenNameAndInitialsAreShownAsTheyAre()
    {
        var (card, _) = Show("Ada Lovelace", "XY");
        using var _ = card;
        Assert.Equal("Ada Lovelace", card.Find<TextBox>("PART_Name").Text);
        Assert.Equal("XY", card.Find<TextBox>("PART_Initials").Text);
    }

    [AvaloniaFact]
    public void TheInputIsTrimmedAndCapped()
    {
        var (card, answers) = Show();
        using var _ = card;
        Assert.Equal(AuthorNameCard.MaxNameLength, card.Find<TextBox>("PART_Name").MaxLength);
        Assert.Equal(AuthorNameCard.MaxInitialsLength, card.Find<TextBox>("PART_Initials").MaxLength);
        Assert.Equal(255, AuthorNameCard.MaxNameLength);
        Assert.Equal(9, AuthorNameCard.MaxInitialsLength);

        card.Type("PART_Name", "  Ada  ");
        card.Type("PART_Initials", "  ab  ");
        card.Click("PART_Ok");
        Assert.Equal([("Ada", "ab")], answers.Select(a => a!.Value));
    }

    [AvaloniaFact]
    public void EmptyInitialsAreFilledFromTheNameOnOk()
    {
        var (card, answers) = Show();
        using var _ = card;
        card.Type("PART_Name", "Ada Lovelace");
        card.Type("PART_Initials", "  ");
        card.Click("PART_Ok");
        Assert.Equal([("Ada Lovelace", "AL")], answers.Select(a => a!.Value));
    }

    [AvaloniaFact]
    public void CancelWritesNothing()
    {
        var (card, answers) = Show();
        using var _ = card;
        card.Type("PART_Name", "Ada");
        card.Click("PART_Cancel");
        card.Click("PART_Ok");

        Assert.Equal([null], answers);
    }

    [AvaloniaFact]
    public void TheCardIsBuiltByCardFooter()
    {
        var (card, _) = Show();
        using var _ = card;
        var footer = Assert.IsType<StackPanel>(card.Dialog.Footer);
        var buttons = footer.Children.OfType<Button>().ToList();
        Assert.Equal("PART_Ok", buttons[0].Name);
        Assert.True(buttons[0].IsDefault);
        Assert.True(buttons[^1].IsCancel);
        Assert.Same(card.Find<TextBox>("PART_Name"), card.Dialog.InitialFocus);
    }

    [Fact]
    public void BothLanguagesHaveEveryString()
    {
        foreach (var language in new[] { "en", "de" })
        {
            var culture = new System.Globalization.CultureInfo(language);
            foreach (var key in new[] { "AuthorTitle", "AuthorMessage", "AuthorNameLabel", "AuthorInitialsLabel", "AuthorOk", "AuthorProblemEmpty" })
            {
                Assert.False(string.IsNullOrWhiteSpace(WriteStrings.GetIn(key, culture)));
            }
        }

        Assert.NotEqual(WriteStrings.GetIn("AuthorTitle", new System.Globalization.CultureInfo("en")), WriteStrings.GetIn("AuthorTitle", new System.Globalization.CultureInfo("de")));
    }

    [Fact]
    public void NoNameIsTakenFromTheSystemSilently()
    {
        Assert.Equal(string.Empty, WriteSettings.Default.AuthorName);
        Assert.Equal(string.Empty, WriteSettings.Default.AuthorInitials);

        var source = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "Raffica.Write", "Dialogs", "AuthorNameCard.cs"));
        var settings = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "Raffica.Write", "Settings", "WriteSettings.cs"));
        foreach (var text in new[] { source, settings })
        {
            Assert.DoesNotContain("Environment.UserName", text, StringComparison.Ordinal);
            Assert.DoesNotContain("UserDomainName", text, StringComparison.Ordinal);
            Assert.DoesNotContain("GetFolderPath", text, StringComparison.Ordinal);
        }
    }
}
