using System.Reflection;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using Raffica.Distribution.About;
using Raffica.Hosting.Cards;
using Raffica.Hosting.Recovery;
using Raffica.Hosting.Saving;
using Raffica.Sheets;
using Raffica.Sheets.Commands;
using Raffica.Sheets.Dialogs;
using Raffica.Sheets.Documents;
using Raffica.Shell.Controls;
using Xunit;
using static Raffica.SheetsApp.Tests.WindowFixture;

namespace Raffica.SheetsApp.Tests.Dialogs;

/// <summary>The cards the window shows: what they say, the button Enter presses, and Esc.</summary>
public sealed class CardFooterTests
{
    /// <summary>The cards the app makes itself, by the method that makes them.</summary>
    private static readonly Dictionary<string, Func<Action, Dialog>> s_factories = new()
    {
        ["OpenErrorCard.Create"] = done => OpenErrorCard.Create("a.xlsx", OpenError.Other, done),
        ["OpenErrorCard.CreateForRest"] = done => OpenErrorCard.CreateForRest("a.xlsx", OpenError.Other, done),
        ["OpenErrorCard.CreateForCopy"] = done => OpenErrorCard.CreateForCopy("a.xlsx", done),
        ["OpenFailuresCard.Create"] = done => OpenFailuresCard.Create(["a.xlsx", "b.xlsx"], done),
        ["OpenFailuresCard.CreateForCopies"] = done => OpenFailuresCard.CreateForCopies(["a.xlsx", "b.xlsx"], done),
        ["CannotUndoCard.Create"] = done => CannotUndoCard.Create(done, done),
    };

    [Fact]
    public void EveryCardOfTheAppIsListed() => Assert.Equal(s_factories.Keys.Order(StringComparer.Ordinal), FactoriesOf(typeof(SheetsWindow).Assembly));

    // A card that the apps share is made in Hosting. A new one there is tested in this class when Sheets shows it, and then moves to the first list.
    [Fact]
    public void EveryCardOfHostingIsTestedHereOrNotShownBySheets()
    {
        string[] tested = ["ChangedOriginalCard.Create", "LinkCard.Create", "RecoveryCard.Create", "SaveErrorCard.Create", "UnsavedChangesCard.Create"];
        string[] ofOthers = ["CrashCard.Create", "NoticeCard.Create", "PrintCard.Create", "PrintMessageCard.Create"];
        Assert.Equal(tested.Concat(ofOthers).Order(StringComparer.Ordinal), FactoriesOf(typeof(RecoveryCard).Assembly));
    }

    private static IOrderedEnumerable<string> FactoriesOf(Assembly assembly) =>
        assembly.GetTypes()
            .SelectMany(t => t.GetMethods(BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
            .Where(m => m.ReturnType == typeof(Dialog) && !m.IsPrivate && !m.Name.Contains('<', StringComparison.Ordinal))
            .Select(m => $"{m.DeclaringType!.Name}.{m.Name}")
            .Order(StringComparer.Ordinal);

    [AvaloniaTheory]
    [InlineData("OpenErrorCard.Create")]
    [InlineData("OpenErrorCard.CreateForRest")]
    [InlineData("OpenErrorCard.CreateForCopy")]
    [InlineData("OpenFailuresCard.Create")]
    [InlineData("OpenFailuresCard.CreateForCopies")]
    public async Task EveryCardOfTheAppClosesWithItsButtonAndWithEsc(string factory)
    {
        using var fixture = new WindowFixture();
        var window = fixture.Show();
        foreach (var isKey in new[] { true, false })
        {
            var closed = window.Dialogs.ShowAsync<bool>(done => s_factories[factory](() => done(true)));
            var card = Card(window);
            var footer = Assert.IsType<StackPanel>(card.Footer);
            var button = Assert.Single(footer.GetVisualDescendants().OfType<Button>());
            Assert.Equal(("PART_Ok", true), (button.Name, button.IsDefault));
            if (isKey)
            {
                Press(window, PhysicalKey.Escape);
            }
            else
            {
                Click(button);
            }

            Assert.False(window.Host.IsOpen);
            Assert.True(await closed);
        }
    }

    // They are made in Hosting, where the list above does not look, and their answers are what a file depends on.
    [AvaloniaTheory]
    [InlineData("changed", "PART_SaveAs", "PART_SaveAs:SaveAs", "PART_Overwrite:Overwrite", "PART_Cancel:Cancel")]
    [InlineData("unsaved", "PART_Save", "PART_Save:Save", "PART_DontSave:DontSave", "PART_Cancel:Cancel")]
    [InlineData("error", "PART_Ok", "PART_Ok:True")]
    [InlineData("recovery", "PART_Restore", "PART_Restore:Restore", "PART_Discard:Discard", "PART_Cancel:Later")]
    public async Task TheSharedCardsGiveTheAnswerOfTheirButton(string kind, string defaultButton, params string[] answers)
    {
        using var fixture = new WindowFixture();
        var window = fixture.Show();
        foreach (var (name, answer) in answers.Select(static a => (a.Split(':')[0], a.Split(':')[1])).Append(("", answers[^1].Split(':')[1])))
        {
            var closed = kind switch
            {
                "changed" => AsText(window.Dialogs.ShowAsync<ChangedChoice>(done => ChangedOriginalCard.Create("a.xlsx", done))),
                "unsaved" => AsText(window.Dialogs.ShowAsync<CloseChoice>(done => UnsavedChangesCard.Create("a.xlsx", done))),
                "recovery" => AsText(window.Dialogs.ShowAsync<RecoveryChoice>(done => RecoveryCard.Create([], "Raffica Sheets", done))),
                _ => AsText(window.Dialogs.ShowAsync<bool>(done => SaveErrorCard.Create("a.xlsx", SheetsStrings.SaveOther, () => done(true)))),
            };
            var card = Card(window);
            var buttons = card.GetVisualDescendants().OfType<Button>().Where(b => b.Name is { } each && answers.Any(a => a.StartsWith(each + ":", StringComparison.Ordinal))).ToList();
            Assert.Equal(answers.Length, buttons.Count);
            Assert.Equal(defaultButton, Assert.Single(buttons, b => b.IsDefault).Name);
            if (name.Length == 0)
            {
                Press(window, PhysicalKey.Escape);
            }
            else
            {
                // An answer that loses something is locked for a moment, so that no key that was meant for the cells gives it.
                await WaitAsync(() => buttons.TrueForAll(b => b.IsEffectivelyEnabled));
                Click(buttons.Single(b => b.Name == name));
            }

            Assert.False(window.Host.IsOpen);
            Assert.Equal(answer, await closed);
        }

        static async Task<string> AsText<T>(Task<T> answer) => $"{await answer}";
    }

    // The card starts on Cancel, so Enter and Space are no way to lose the history, and Esc leaves everything as it is.
    [AvaloniaTheory]
    [InlineData("PART_Continue", true)]
    [InlineData("PART_Cancel", false)]
    [InlineData("Enter", false)]
    [InlineData("Space", false)]
    [InlineData("Escape", false)]
    public async Task TheQuestionAboutTheHistoryHasTwoAnswers(string answer, bool isContinued)
    {
        var time = new Clock();
        using var fixture = new WindowFixture();
        var window = fixture.Show();
        var closed = window.Dialogs.ShowAsync<bool>(done => CannotUndoCard.Create(() => done(true), () => done(false), time));
        var card = Card(window);
        var buttons = Assert.IsType<StackPanel>(card.Footer).GetVisualDescendants().OfType<Button>().ToList();
        Assert.Equal([("PART_Continue", true, false), ("PART_Cancel", false, true)], buttons.Select(b => (b.Name, b.IsDefault, b.IsCancel)));
        Assert.Equal((false, true), (buttons[0].IsEnabled, buttons[1].IsFocused));

        // Not even a click that gets past the disabled button counts before the time is over.
        time.Milliseconds = ArmingLock.DelayMilliseconds - 1;
        Click(buttons[0]);
        Assert.True(window.Host.IsOpen);
        time.Milliseconds++;
        await WaitAsync(() => buttons[0].IsEnabled);
        Assert.True(buttons[1].IsFocused);
        if (Enum.TryParse<PhysicalKey>(answer, out var key))
        {
            Press(window, key);
        }
        else
        {
            Click(Named<Button>(card, answer));
        }

        Assert.False(window.Host.IsOpen);
        Assert.Equal(isContinued, await closed);
    }

    /// <summary>A clock that stands still.</summary>
    private sealed class Clock : TimeProvider
    {
        public long Milliseconds { get; set; }

        public override long TimestampFrequency => 1000;

        public override long GetTimestamp() => Milliseconds;
    }

    [AvaloniaFact]
    public void AboutNamesRafficaSheetsAndItsVersion()
    {
        using var fixture = new WindowFixture();
        var window = fixture.Show();
        window.NoticesSource = () => "The notices.\n====\nSome Component 1.0\nMIT\n\ntext\n====\n";
        window.RunCommand(SheetsCommandIds.About);

        var card = Card(window);
        Assert.Equal("About Raffica Sheets", card.Title);
        Assert.Equal("Raffica Sheets", Named<TextBlock>(card, "PART_Name").Text);
        Assert.Contains(Raffica.Core.AppInfo.Version, Named<TextBlock>(card, "PART_Version").Text, StringComparison.Ordinal);
        Assert.Equal("The notices.\n", Named<TextBox>(card, "PART_Notices").Text);
    }

    [AvaloniaTheory]
    [InlineData(SheetsCommandIds.About, "PART_Ok")]
    [InlineData(SheetsCommandIds.Settings, "PART_Ok")]
    [InlineData("the project link", "PART_Open")]
    public async Task TheDefaultButtonAndEscAreTheOnesOfTheSuite(string card, string defaultButton)
    {
        using var fixture = new WindowFixture();
        var window = fixture.Show();
        await ShowAsync(window, card);

        var buttons = Card(window).GetVisualDescendants().OfType<Button>().ToList();
        Assert.Equal(defaultButton, Assert.Single(buttons, b => b.IsDefault).Name);
        Press(window, PhysicalKey.Escape);

        // Esc leaves the card: About and Settings close, the question about the link goes back to About.
        await WaitAsync(() => card == "the project link" ? Shows(window, "PART_ProjectLink") : !window.Host.IsOpen);
        Assert.Empty(fixture.Addresses);
    }

    [AvaloniaFact]
    public async Task TheProjectLinkAsksBeforeItOpensAndDecliningComesBackToAbout()
    {
        using var fixture = new WindowFixture();
        var window = fixture.Show();
        await ShowAsync(window, "the project link");
        Click(Named<Button>(Card(window), "PART_Cancel"));
        await WaitAsync(() => Shows(window, "PART_ProjectLink"));
        Assert.Empty(fixture.Addresses);

        Click(Named<Button>(Card(window), "PART_ProjectLink"));
        await WaitAsync(() => Shows(window, "PART_Open"));
        var open = Named<Button>(Card(window), "PART_Open");
        await WaitAsync(() => open.IsEffectivelyEnabled);
        Click(open);
        await WaitAsync(() => !window.Host.IsOpen);
        Assert.Equal(new Uri(AboutCard.ProjectAddress), Assert.Single(fixture.Addresses));
    }

    private static bool Shows(SheetsWindow window, string button) =>
        window.Host.ActiveDialog?.GetVisualDescendants().OfType<Button>().Any(b => b.Name == button) == true;

    private static async Task ShowAsync(SheetsWindow window, string card)
    {
        var link = card == "the project link";
        window.RunCommand(link ? SheetsCommandIds.About : card);
        if (link)
        {
            Click(Named<Button>(Card(window), "PART_ProjectLink"));
            await WaitAsync(() => Shows(window, "PART_Open"));
        }
    }
}
