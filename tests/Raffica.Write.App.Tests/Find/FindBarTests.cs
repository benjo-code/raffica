using System.Globalization;
using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Raffica.Write;
using Raffica.Write.Documents;
using Raffica.Write.Find;
using Raffica.Write.Settings;
using Raffica.WriteApp.Tests.Commands;
using Xunit;
using static Raffica.WriteApp.Tests.Find.FindHarness;

namespace Raffica.WriteApp.Tests.Find;

/// <summary>The find and replace bar over the page view (milestone 4.5c): its keys, its words and what keeps its keys away from the page and the window.</summary>
public sealed class FindBarTests
{
    private static void Click(Button button)
    {
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        WindowFixture.Pump();
    }

    [AvaloniaFact]
    public async Task CtrlFOpensWithTheSelectedTextAndFocus()
    {
        using var fixture = new WindowFixture();
        var h = await OpenAsync(fixture);
        h.Select(0, 6, 10);

        h.Stroke(PhysicalKey.F, WindowCommandKey);

        var bar = h.Find.Bar;
        Assert.True(h.Find.IsOpen);
        Assert.True(bar.IsEffectivelyVisible);
        Assert.False(bar.ReplaceBox.IsEffectivelyVisible);
        Assert.Equal("beta", bar.FindBox.Text);
        Assert.True(bar.FindBox.IsFocused);
        Assert.Equal("beta", bar.FindBox.SelectedText);
        Assert.Equal("1 of 1", bar.CountLabel.Text);
        Assert.Equal((0, 6, 10), h.Selected());

        // The bar is a row above the page view of the tab, never the notification slot.
        Assert.Null(h.Window.Frame.Notification);
        var top = bar.TranslatePoint(default, h.Window)!.Value.Y + bar.Bounds.Height;
        Assert.True(h.View.TranslatePoint(default, h.Window)!.Value.Y >= top - 0.5);
        Assert.Same(h.View, h.Window.ActiveView);
    }

    // The elements an automation client has read once, top down.
    private static List<AutomationPeer> ReadAutomation(AutomationPeer parent, List<AutomationPeer> read)
    {
        foreach (var child in parent.GetChildren())
        {
            read.Add(child);
            ReadAutomation(child, read);
        }

        return read;
    }

    // A client such as a screen reader walks on from an element it has: it asks the element for its parent and that parent for the siblings. An element that is not among them ends the walk with an error.
    [AvaloniaFact]
    public async Task OpeningTheBarKeepsTheAutomationTreeWhole()
    {
        using var fixture = new WindowFixture();
        var h = await OpenAsync(fixture);
        var root = ControlAutomationPeer.CreatePeerForElement(h.Window);
        var read = ReadAutomation(root, []);
        var page = ControlAutomationPeer.CreatePeerForElement(h.View);
        Assert.Contains(page, read);

        h.Stroke(PhysicalKey.F, WindowCommandKey);

        foreach (var peer in read.Where(p => p is ControlAutomationPeer { Owner: var owner } && TopLevel.GetTopLevel(owner) is not null))
        {
            var parent = peer.GetParent();
            Assert.True(parent is not null && parent.GetChildren().Contains(peer), $"{peer.GetClassName()} is not among the children of the parent it names, {parent?.GetClassName()}");
        }
    }

    [AvaloniaFact]
    public async Task ASelectionOverTwoParagraphsPrefillsNothingAndABoxTakesNoLineBreakAndNoHalfPair()
    {
        using var fixture = new WindowFixture();
        var h = await OpenAsync(fixture);
        h.Session.SetSelection(new Raffica.Write.Model.TextRange(
            new Raffica.Write.Model.TextPosition(Raffica.Write.Model.StoryRef.Body, h.P(0), 2),
            new Raffica.Write.Model.TextPosition(Raffica.Write.Model.StoryRef.Body, h.P(1), 3)));
        h.Stroke(PhysicalKey.F, WindowCommandKey);
        Assert.Equal(string.Empty, h.Find.Bar.FindBox.Text ?? string.Empty);

        // Pasted line breaks become blanks and the search goes on.
        h.Find.Bar.FindBox.Text = "alpha\r\nbeta";
        h.Settle();
        Assert.Equal("alpha beta", h.Find.Bar.FindBox.Text);
        Assert.Equal("alpha beta", h.Find.Query);
        Assert.Equal(1, h.Find.HitCount);

        // 255 characters at most, and a surrogate pair at the limit goes as a whole.
        Assert.Equal(255, FindController.MaxText);
        h.Find.Bar.FindBox.Text = new string('a', 254) + "\U0001F600tail";
        h.Settle();
        Assert.Equal(new string('a', 254), h.Find.Bar.FindBox.Text);
        h.Find.Bar.FindBox.Text = new string('a', 253) + "\U0001F600tail";
        h.Settle();
        Assert.Equal(new string('a', 253) + "\U0001F600", h.Find.Query);
    }

    [AvaloniaFact]
    public async Task CtrlHShowsTheReplaceRow()
    {
        using var fixture = new WindowFixture();
        var h = await OpenAsync(fixture);
        h.Select(0, 0, 5);

        if (OperatingSystem.IsMacOS())
        {
            h.Stroke(PhysicalKey.F, WindowCommandKey | RawInputModifiers.Alt);
        }
        else
        {
            h.Stroke(PhysicalKey.H, RawInputModifiers.Control);
        }

        var bar = h.Find.Bar;
        Assert.True(h.Find.ShowsReplace);
        Assert.True(bar.ReplaceBox.IsEffectivelyVisible);
        Assert.Equal("alpha", bar.FindBox.Text);
        Assert.True(bar.ReplaceBox.IsFocused);

        // Ctrl+F afterwards keeps the row and goes to the find box.
        h.Stroke(PhysicalKey.F, WindowCommandKey);
        Assert.True(h.Find.ShowsReplace);
        Assert.True(bar.FindBox.IsFocused);
    }

    [AvaloniaFact]
    public async Task EnterShiftEnterAndF3WalkAndWrapAround()
    {
        using var fixture = new WindowFixture();
        var h = await OpenAsync(fixture, R("alpha one"), R("two alpha alpha"), R("three"));
        h.Stroke(PhysicalKey.F, WindowCommandKey);
        h.Window.KeyTextInput("alpha");
        h.Settle();
        Assert.Equal((0, 0, 5), h.Selected());
        Assert.Equal("1 of 3", h.Find.Bar.CountLabel.Text);

        h.Stroke(PhysicalKey.Enter);
        Assert.Equal((1, 4, 9), h.Selected());
        h.Stroke(PhysicalKey.Enter);
        Assert.Equal((1, 10, 15), h.Selected());
        h.Stroke(PhysicalKey.Enter);
        Assert.Equal((0, 0, 5), h.Selected());
        h.Stroke(PhysicalKey.Enter, RawInputModifiers.Shift);
        Assert.Equal((1, 10, 15), h.Selected());
        Assert.Equal("3 of 3", h.Find.Bar.CountLabel.Text);

        var (next, previous, modifiers) = OperatingSystem.IsMacOS() ? (PhysicalKey.G, PhysicalKey.G, WindowCommandKey) : (PhysicalKey.F3, PhysicalKey.F3, RawInputModifiers.None);
        h.Stroke(next, modifiers);
        Assert.Equal((0, 0, 5), h.Selected());
        h.Stroke(previous, modifiers | RawInputModifiers.Shift);
        Assert.Equal((1, 10, 15), h.Selected());

        // The same keys from the page view, and the buttons of the bar.
        h.View.Focus();
        h.Stroke(next, modifiers);
        Assert.Equal((0, 0, 5), h.Selected());
        Click(h.Find.Bar.NextButton);
        h.Settle();
        Assert.Equal((1, 4, 9), h.Selected());
        Click(h.Find.Bar.PreviousButton);
        h.Settle();
        Assert.Equal((0, 0, 5), h.Selected());

        // A caret the user put elsewhere is where the next hit is looked for.
        h.Select(2, 1);
        h.Stroke(next, modifiers);
        Assert.Equal((0, 0, 5), h.Selected());
        h.Select(1, 6);
        h.Stroke(next, modifiers);
        Assert.Equal((1, 10, 15), h.Selected());
        h.Select(1, 6);
        h.Stroke(previous, modifiers | RawInputModifiers.Shift);
        Assert.Equal((1, 4, 9), h.Selected());
    }

    [AvaloniaFact]
    public async Task EscClosesFocusesThePageAndLeavesTheHitSelected()
    {
        using var fixture = new WindowFixture();
        var h = await OpenAsync(fixture);
        h.Stroke(PhysicalKey.F, WindowCommandKey);
        h.Window.KeyTextInput("gamma");
        h.Settle();
        Assert.NotEmpty(h.View.FindMarks);

        h.Stroke(PhysicalKey.Escape);

        Assert.False(h.Find.IsOpen);
        Assert.False(h.Find.Bar.IsEffectivelyVisible);
        Assert.True(h.View.IsFocused);
        Assert.Equal((1, 0, 5), h.Selected());
        Assert.Empty(h.View.FindMarks);
        Assert.Null(h.View.CurrentFindMark);

        // The close button does the same, from any control of the bar.
        h.Stroke(PhysicalKey.F, WindowCommandKey);
        Assert.True(h.Find.IsOpen);
        h.Find.Bar.MatchCaseBox.Focus();
        h.Stroke(PhysicalKey.Escape);
        Assert.False(h.Find.IsOpen);
        h.Stroke(PhysicalKey.F, WindowCommandKey);
        Click(h.Find.Bar.CloseButton);
        Assert.False(h.Find.IsOpen);
        Assert.True(h.View.IsFocused);
    }

    [AvaloniaFact]
    public async Task TheCountReadsThreeOfSeventeen()
    {
        using var fixture = new WindowFixture();
        var h = await OpenAsync(fixture, [.. Enumerable.Range(0, 17).Select(i => R($"line {i} word"))]);
        h.Search("word");
        h.Find.Next();
        h.Find.Next();
        h.Settle();
        Assert.Equal("3 of 17", h.Find.Bar.CountLabel.Text);

        h.Find.Close();
        WriteStrings.Culture = CultureInfo.GetCultureInfo("de");
        h.Stroke(PhysicalKey.F, WindowCommandKey);
        h.Find.Bar.Refresh();
        Assert.Equal("3 von 17", h.Find.Bar.CountLabel.Text);
    }

    [AvaloniaFact]
    public async Task NoResultSaysWhatIsNotSearched()
    {
        using var fixture = new WindowFixture();
        var h = await OpenAsync(fixture);
        h.Search("nowhere");
        Assert.Equal("0 of 0", h.Find.Bar.CountLabel.Text);
        Assert.Equal("No results. Headers, footers and comments are not searched.", h.Find.Bar.MessageLabel.Text);
        Assert.True(h.Find.Bar.MessageLabel.IsEffectivelyVisible);

        h.Find.SetQuery("alpha");
        h.Settle();
        Assert.False(h.Find.Bar.MessageLabel.IsEffectivelyVisible);

        // An empty search says nothing and counts nothing.
        h.Find.SetQuery(string.Empty);
        h.Settle();
        Assert.Equal(string.Empty, h.Find.Bar.CountLabel.Text);
        Assert.False(h.Find.Bar.MessageLabel.IsEffectivelyVisible);
    }

    [AvaloniaFact]
    public async Task TheWritingViewSearchesTheBodyAndSaysSo()
    {
        using var fixture = new WindowFixture();
        var h = await OpenAsync(fixture, R("the needle here"));
        await h.AddFootnoteAsync("needle");
        h.Search("needle");
        Assert.Equal(2, h.Find.HitCount);
        Assert.False(h.Find.Bar.MessageLabel.IsEffectivelyVisible);

        h.Window.SetView(WriteView.Writing);
        await WindowFixture.WaitAsync(() => h.View.IsLayoutComplete);
        h.Settle();
        Assert.Equal(1, h.Find.HitCount);
        Assert.Equal("The writing view does not search footnotes and endnotes.", h.Find.Bar.MessageLabel.Text);
        Assert.NotEmpty(h.View.FindMarks);

        h.Find.SetQuery("nowhere");
        h.Settle();
        Assert.Equal("No results. The writing view searches the text only: not footnotes, endnotes, headers, footers or comments.", h.Find.Bar.MessageLabel.Text);

        h.Window.SetView(WriteView.Page);
        await WindowFixture.WaitAsync(() => h.View.IsLayoutComplete);
        h.Find.SetQuery("needle");
        h.Settle();
        Assert.Equal(2, h.Find.HitCount);
    }

    [AvaloniaFact]
    public async Task KeysTypedInTheBarStayInIt()
    {
        using var fixture = new WindowFixture();
        var h = await OpenAsync(fixture, [.. Enumerable.Range(0, 200).Select(i => R($"line {i}"))]);
        h.Stroke(PhysicalKey.F, WindowCommandKey);
        var box = h.Find.Bar.FindBox;
        h.Window.KeyTextInput("line");
        h.Settle();
        var before = Enumerable.Range(0, 200).Select(h.TextOf).ToArray();
        var steps = h.Session.Editor.History.UndoCount;
        h.View.ScrollToPage(1);
        h.Settle();
        var offset = h.View.OffsetY;

        foreach (var key in new[] { PhysicalKey.PageDown, PhysicalKey.PageUp, PhysicalKey.Home, PhysicalKey.End, PhysicalKey.ArrowLeft, PhysicalKey.ArrowDown, PhysicalKey.Tab })
        {
            box.Focus();
            h.Stroke(key);
        }

        // The check boxes and buttons keep the scroll keys too.
        h.Find.Bar.MatchCaseBox.Focus();
        h.Stroke(PhysicalKey.PageDown);
        h.Stroke(PhysicalKey.Home);
        h.Find.Bar.NextButton.Focus();
        h.Stroke(PhysicalKey.End);
        h.Stroke(PhysicalKey.ArrowDown);

        Assert.Equal(offset, h.View.OffsetY);

        // Deleting, Ctrl+B and Ctrl+Z in the box change, format and undo nothing of the document, and Ctrl+Enter breaks no page.
        box.Focus();
        h.Stroke(PhysicalKey.Backspace);
        h.Stroke(PhysicalKey.Delete);
        box.Focus();
        h.Stroke(PhysicalKey.B, CommandKey);
        h.Stroke(PhysicalKey.Z, CommandKey);
        h.Stroke(PhysicalKey.Enter, CommandKey);

        Assert.Equal(before, Enumerable.Range(0, 200).Select(h.TextOf).ToArray());
        Assert.Equal(200, h.Tab.Docx.Model.Body.Blocks.Count);
        Assert.Equal(steps, h.Session.Editor.History.UndoCount);
        Assert.False(h.Tab.IsDirty);

        // AltGr types text and is no command: Ctrl+Alt+F opens nothing from the page.
        if (!OperatingSystem.IsMacOS())
        {
            h.Find.Close();
            h.Stroke(PhysicalKey.F, RawInputModifiers.Control | RawInputModifiers.Alt);
            h.Stroke(PhysicalKey.H, RawInputModifiers.Control | RawInputModifiers.Alt);
            Assert.False(h.Find.IsOpen);
        }
    }

    [AvaloniaFact]
    public async Task TheSwitchesSearchAgainAndTheMenuLeavesTheDocumentAloneInTheBar()
    {
        using var fixture = new WindowFixture();
        var h = await OpenAsync(fixture, R("Word word sword words"));
        var find = h.Search("word");
        Assert.Equal(4, find.HitCount);
        find.Bar.MatchCaseBox.IsChecked = true;
        h.Settle();
        Assert.Equal(3, find.HitCount);
        find.Bar.WholeWordBox.IsChecked = true;
        h.Settle();
        Assert.Equal(1, find.HitCount);
        Assert.Equal((0, 5, 9), h.Selected());
        find.Bar.MatchCaseBox.IsChecked = false;
        h.Settle();
        Assert.Equal(2, find.HitCount);

        // Formatting from the Mac menu while the bar has the keys would change the document unseen.
        var menu = (Raffica.Write.Platform.MacOS.IWriteMenuWindow)h.Window;
        find.Bar.FindBox.Focus();
        Assert.False(menu.CanRun(Raffica.Write.Commands.WriteCommandIds.Bold));
        Assert.False(menu.CanRun(Raffica.Write.Commands.WriteCommandIds.PageBreak));
        Assert.False(menu.CanRun(Raffica.Write.Commands.WriteCommandIds.Paste));
        Assert.True(menu.CanRun(Raffica.Write.Commands.WriteCommandIds.FindNext));
        h.View.Focus();
        Assert.True(menu.CanRun(Raffica.Write.Commands.WriteCommandIds.Bold));
    }

    [AvaloniaFact]
    public async Task TheCommandSearchOpensTheBarWithTheKeyboardInIt()
    {
        using var fixture = new WindowFixture();
        var h = await OpenAsync(fixture);
        h.Window.TitleSearch.FocusAndSelect();
        WindowFixture.Pump();
        h.Window.KeyTextInput("Find and replace");
        h.Settle();
        h.Stroke(PhysicalKey.Enter);
        Assert.True(h.Find.ShowsReplace);
        Assert.True(h.Find.Bar.FindBox.IsFocused);
        h.Window.KeyTextInput("alpha");
        h.Settle();
        Assert.Equal(2, h.Find.HitCount);

        // And the ribbon's button on the View tab.
        h.Find.Close();
        var command = h.Window.Ribbon.Definition!.Tabs.SelectMany(t => t.Groups).SelectMany(g => g.Commands).Single(c => c.Id == Raffica.Write.Commands.WriteCommandIds.FindOpen);
        command.Run!();
        WindowFixture.Pump();
        Assert.True(h.Find.IsOpen && h.Find.Bar.FindBox.IsFocused);
    }

    [AvaloniaFact]
    public async Task F3WithAClosedBarOpensItAndGoesOnFromTheSelection()
    {
        using var fixture = new WindowFixture();
        var h = await OpenAsync(fixture, R("alpha one"), R("two alpha"), R("by ") + Field("An Author"));
        var find = h.Search("alpha");
        Assert.Equal((0, 0, 5), h.Selected());
        find.Close();

        find.Next();
        h.Settle();
        Assert.True(find.IsOpen);
        Assert.Equal((1, 4, 9), h.Selected());
        find.Close();
        find.Previous();
        h.Settle();
        Assert.Equal((0, 0, 5), h.Selected());

        // The hit the bar selected is not taken over as the find text when the bar opens again.
        find.SetQuery("Auth");
        h.Settle();
        Assert.Equal((2, 3, 12), h.Selected());
        find.Close();
        h.Stroke(PhysicalKey.F, WindowCommandKey);
        Assert.Equal("Auth", find.Bar.FindBox.Text);

        // With no find text yet, the box waits for one.
        var other = StyledDocx.Write(fixture.Folder, "other.docx", StyledDocx.Styles, R("alpha"));
        Assert.IsType<Opened>(await h.Window.Flow.OpenAsync(other));
        await WindowFixture.WaitAsync(() => h.Window.ActiveView is { IsLayoutComplete: true });
        Assert.True(h.Window.RunCommand(Raffica.Write.Commands.WriteCommandIds.FindNext));
        WindowFixture.Pump();
        Assert.True(h.Find.IsOpen && h.Find.Bar.FindBox.IsFocused);
        Assert.NotSame(find, h.Find);
    }

    [AvaloniaFact]
    public async Task ReplaceAllReportsReplacedAndSkipped()
    {
        using var fixture = new WindowFixture();
        var locked = "<w:sdt><w:sdtPr><w:lock w:val=\"contentLocked\"/></w:sdtPr><w:sdtContent>" + R("old locked") + "</w:sdtContent></w:sdt>";
        var paragraphs = Enumerable.Range(0, 17).Select(i => R($"old {i}")).Concat([R("x ") + Field("old field"), R("y ") + Field("old again"), R("z ") + locked]).ToArray();
        var h = await OpenAsync(fixture, paragraphs);
        h.Search("old", replace: true);
        h.Find.Bar.ReplaceBox.Text = "new";
        h.Settle();
        Assert.Equal(20, h.Find.HitCount);
        var steps = h.Session.Editor.History.UndoCount;

        Click(h.Find.Bar.ReplaceAllButton);
        h.Settle();

        Assert.Equal(
            "17 replaced, 3 not replaced (inside fields, tables of contents or locked content controls, or across the edge of a link, a content control, a tracked change or hidden text)",
            h.Find.Bar.MessageLabel.Text);
        Assert.True(h.Find.Bar.MessageLabel.IsEffectivelyVisible);
        Assert.Equal(steps + 1, h.Session.Editor.History.UndoCount);
        Assert.Equal("new 16", h.TextOf(16));
        Assert.Equal("x old field", h.TextOf(17));
        Assert.Equal("z old locked", h.TextOf(19));
        Assert.Equal(3, h.Find.HitCount);

        // German, in the Sie register.
        Assert.Equal(
            "17 ersetzt, 3 nicht ersetzt (in Feldern, Inhaltsverzeichnissen oder gesperrten Inhaltssteuerelementen oder über den Rand eines Links, eines Inhaltssteuerelements, einer nachverfolgten Änderung oder von ausgeblendetem Text hinweg)",
            WriteStrings.Fill(WriteStrings.GetIn("FindReplacedSkippedFormat", CultureInfo.GetCultureInfo("de")), 17, 3));

        // One Ctrl+Z puts every place back.
        Assert.True(h.Window.RunCommand(Raffica.Write.Commands.WriteCommandIds.Undo));
        h.Settle();
        Assert.Equal("old 16", h.TextOf(16));
        Assert.Equal(20, h.Find.HitCount);

        // With nothing skipped the message does not mention skipping.
        h.Find.SetQuery("old 1");
        h.Settle();
        h.Find.ReplaceAll();
        h.Settle();
        Assert.Equal("8 replaced", h.Find.Bar.MessageLabel.Text);
    }
}
