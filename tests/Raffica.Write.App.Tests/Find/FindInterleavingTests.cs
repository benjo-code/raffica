using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Raffica.Write;
using Raffica.Write.Commands;
using Raffica.Write.Documents;
using Raffica.Write.Find;
using Raffica.Write.Model;
using Raffica.Write.Settings;
using Raffica.WriteApp.Tests.Commands;
using Xunit;
using static Raffica.WriteApp.Tests.Find.FindHarness;
using TextPosition = Raffica.Write.Model.TextPosition;

namespace Raffica.WriteApp.Tests.Find;

/// <summary>
/// What happens while a search is still at work (milestone 4.5c): the selection belongs to the user, a waiting step or replace is never lost without a word, and no change of the document, the view, the tab or a save
/// leaves a search that acts on what is no longer there.
/// </summary>
public sealed class FindInterleavingTests
{
    // A key and typed text given to a control at once, without running the jobs that wait (a headless key press runs them all, the search's turns included).
    private static void Press(Control target, Key key, KeyModifiers modifiers = KeyModifiers.None)
    {
        target.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key, KeyModifiers = modifiers, Source = target });
        target.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyUpEvent, Key = key, KeyModifiers = modifiers, Source = target });
    }

    private static void Type(Control target, string text) => target.RaiseEvent(new TextInputEventArgs { RoutedEvent = InputElement.TextInputEvent, Text = text, Source = target });

    private static string[] Needles(int count, int needle) => [.. Enumerable.Range(0, count).Select(i => R(i == needle ? "needle" : "the "))];

    // A search that is at work: it steps one paragraph a turn and has run some of them.
    private static FindController Running(FindHarness h, string query)
    {
        Assert.True(h.Window.RunCommand(WriteCommandIds.FindReplace));
        var find = h.Find;
        find.SliceBudget = TimeSpan.Zero;
        find.SetQuery(query);
        find.Debounce.Flush();
        find.Slice();
        find.Slice();
        Assert.True(find.IsSearching);
        return find;
    }

    // A long document whose last pages were cut by an edit near the start: they come back from the background, which a lease holds up.
    private static async Task<FindHarness> OpenCutAsync(WindowFixture fixture)
    {
        var h = await OpenAsync(fixture, [.. Enumerable.Range(0, 3000).Select(i => R(i == 2990 ? "the needle" : $"paragraph {i} of a long document"))]);
        h.Select(0, 0);
        Assert.NotNull(h.View.ApplyOperation(ed => ed.InsertText(h.Session.Selection!.Value, string.Concat(Enumerable.Repeat("shift ", 150)))));
        return h;
    }

    [AvaloniaTheory]
    [InlineData("arrows")]
    [InlineData("selectAll")]
    [InlineData("selection")]
    [InlineData("samePlace")]
    public async Task ACaretMovedWhileTheSearchRunsStaysWhereItWasPut(string how)
    {
        using var fixture = new WindowFixture();
        var h = await OpenAsync(fixture, Needles(41, 40));
        var find = Running(h, "needle");
        h.View.Focus();
        switch (how)
        {
            case "arrows":
                Press(h.View, Key.Down);
                Press(h.View, Key.Down);
                break;
            case "selectAll":
                Press(h.View, Key.A, OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control);
                break;
            case "selection":
                h.Session.SetSelection(new TextRange(new TextPosition(StoryRef.Body, h.P(2), 0), new TextPosition(StoryRef.Body, h.P(2), 0)));
                break;
            default:
                // Home at the start of a line moves nothing and still is the user's.
                Press(h.View, Key.Home);
                break;
        }

        var left = h.Session.Selection!.Value;
        h.Settle();

        Assert.Equal(left, h.Session.Selection!.Value);
        Assert.False(find.IsSearching);
        Assert.Null(find.CurrentIndex);
        Assert.Equal(1, find.HitCount);
        h.Window.KeyTextInput("q");
        h.Settle();
        // With everything selected by the user the key replaces everything; elsewhere it goes where the user put the caret.
        Assert.Equal(how == "selectAll" ? "q" : "needle", h.TextOf(h.Tab.Docx.Model.Body.Blocks.Count - 1));
    }

    [AvaloniaTheory]
    [InlineData("key")]
    [InlineData("selection")]
    [InlineData("outline")]
    public async Task ACaretMovedWhileAHitWaitsForItsPageStays(string how)
    {
        using var fixture = new WindowFixture();
        var h = await OpenCutAsync(fixture);
        var far = h.P(2990);
        FindController find;
        TextRange left;
        using (h.Tab.Runner.PauseForEdit())
        {
            find = h.Search("needle");
            Assert.True(h.View.IsShowPending);
            h.View.Focus();
            switch (how)
            {
                case "key":
                    Press(h.View, Key.Right);
                    Assert.False(h.View.IsShowPending);
                    break;
                case "selection":
                    h.Session.SetSelection(new TextRange(new TextPosition(StoryRef.Body, h.P(1), 3), new TextPosition(StoryRef.Body, h.P(1), 3)));
                    break;
                default:
                    h.View.ScrollToBlock(0);
                    Assert.False(h.View.IsShowPending);
                    break;
            }

            left = h.Session.Selection!.Value;
        }

        await WindowFixture.WaitAsync(() => h.Tab.Runner.PageLayout.IsComplete);
        h.Settle();

        Assert.False(h.View.IsShowPending);
        Assert.Equal(left, h.Session.Selection!.Value);
        h.Window.KeyTextInput("q");
        h.Settle();
        Assert.Equal("the needle", h.TextOf(2990));
        Assert.Same(far, h.P(2990));
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ACaretPutInTheDocumentBeforeThePauseEndsStays(bool typing)
    {
        var delay = FindController.Delay;
        FindController.Delay = TimeSpan.FromMinutes(1);
        try
        {
            using var fixture = new WindowFixture();
            var h = await OpenAsync(fixture, R("alpha one"), R("beta"));
            Assert.True(h.Window.RunCommand(WriteCommandIds.FindOpen));
            var find = h.Find;
            find.SetQuery("alpha");
            Assert.True(find.Debounce.IsPending);

            h.View.Focus();
            var at = h.View.CaretBounds(new TextPosition(StoryRef.Body, h.P(1), 0))!.Value.Center;
            h.View.HandlePress(at, 1, KeyModifiers.None, rightButton: false);
            if (typing)
            {
                h.Window.KeyTextInput("b");
                WindowFixture.Pump();
            }

            h.Settle();
            Assert.Equal(typing ? (1, 1, 1) : (1, 0, 0), h.Selected());
            Assert.Null(find.CurrentIndex);
            h.Window.KeyTextInput("b");
            h.Settle();
            Assert.Equal(typing ? "bbbeta" : "bbeta", h.TextOf(1));
            Assert.Equal("alpha one", h.TextOf(0));
        }
        finally
        {
            FindController.Delay = delay;
        }
    }

    [AvaloniaFact]
    public async Task TheNextHitAfterAReplaceDoesNotTakeACaretThatMoved()
    {
        using var fixture = new WindowFixture();
        var h = await OpenAsync(fixture, [.. Enumerable.Range(0, 60).Select(i => R(i is 0 or 50 ? "cat" : "dog"))]);
        var find = Running(h, "cat");
        find.SetReplacement("cow");
        h.Settle();
        Assert.Equal((0, 0, 3), h.Selected());

        find.Replace();
        Assert.True(find.IsSearching);
        h.View.Focus();
        Press(h.View, Key.Down);
        var left = h.Session.Selection!.Value;
        h.Settle();

        Assert.Equal("cow", h.TextOf(0));
        Assert.Equal(left, h.Session.Selection!.Value);
        Assert.Null(find.CurrentIndex);
    }

    [AvaloniaFact]
    public async Task TypingFasterThanThePauseStartsNoSearch()
    {
        var delay = FindController.Delay;
        FindController.Delay = TimeSpan.FromMilliseconds(600);
        try
        {
            using var fixture = new WindowFixture();
            var h = await OpenAsync(fixture);
            var find = h.Search("alpha");
            h.Select(0, 0);
            h.View.Focus();
            var slices = find.SlicesRun;

            // Longer than the pause in all, and no gap near it.
            for (var i = 0; i < 20; i++)
            {
                h.Window.KeyTextInput("x");
                WindowFixture.Pump();
                await Task.Delay(50, TestContext.Current.CancellationToken);
                WindowFixture.Pump();
                Assert.Equal(slices, find.SlicesRun);
                Assert.True(find.Debounce.IsPending);
            }

            await WindowFixture.WaitAsync(() => find.SlicesRun > slices && !find.IsSearching);
            Assert.Equal(2, find.HitCount);
            Assert.Equal((0, 20, 20), h.Selected());
        }
        finally
        {
            FindController.Delay = delay;
        }
    }

    [AvaloniaFact]
    public async Task AReplaceAllThatIsGivenUpSaysSo()
    {
        foreach (var how in new[] { "edit", "view", "tab", "query", "caret", "step" })
        {
            using var fixture = new WindowFixture();
            var h = await OpenAsync(fixture, Needles(60, 50));
            var other = Assert.IsType<Opened>(await h.Window.Flow.OpenAsync(StyledDocx.Write(fixture.Folder, "other.docx", StyledDocx.Styles, R("none")))).Tab;
            h.Window.Workspace.Select(h.Tab);
            await WindowFixture.WaitAsync(() => h.Window.ActiveView is { IsLayoutComplete: true });
            var find = Running(h, "needle");
            find.SetReplacement("pin");
            find.ReplaceAll();
            Assert.True(find.IsSearching, how);
            switch (how)
            {
                case "edit":
                    h.View.ApplyOperation(ed => ed.InsertText(new TextRange(new TextPosition(StoryRef.Body, h.P(0), 0), new TextPosition(StoryRef.Body, h.P(0), 0)), "z"));
                    break;
                case "view":
                    h.Window.SetView(WriteView.Writing);
                    await WindowFixture.WaitAsync(() => h.View.IsLayoutComplete);
                    break;
                case "tab":
                    h.Window.Workspace.Select(other);
                    h.Window.Workspace.Select(h.Tab);
                    break;
                case "query":
                    find.SetQuery("need");
                    break;
                case "caret":
                    h.View.Focus();
                    Press(h.View, Key.Down);
                    break;
                default:
                    find.Next();
                    break;
            }

            h.Settle();
            Assert.True(find.Bar.MessageLabel.Text == WriteStrings.FindReplaceAllDropped, how + ": " + find.Bar.MessageLabel.Text);
            Assert.True(find.Bar.MessageLabel.IsEffectivelyVisible || how == "view", how);
            Assert.Equal("needle", h.TextOf(50));
        }
    }

    [AvaloniaFact]
    public async Task DuringASaveTheBarSaysWhyNothingHappens()
    {
        using var fixture = new WindowFixture();
        var h = await OpenAsync(fixture);
        var find = h.Search("alpha", replace: true);
        using (h.Session.BeginSave())
        {
            // Enter in the find box.
            find.Bar.FindBox.Focus();
            h.Stroke(PhysicalKey.Enter);
            Assert.Equal(WriteStrings.ReasonEditSaving, find.Bar.MessageLabel.Text);
            Assert.True(find.Bar.MessageLabel.IsEffectivelyVisible);
            Assert.Equal((0, 0, 5), h.Selected());

            // A new find text waits, and says why.
            find.SetQuery("gamma");
            h.Settle();
            Assert.Equal(WriteStrings.ReasonEditSaving, find.Bar.MessageLabel.Text);
            find.Bar.ReplaceBox.Focus();
            h.Stroke(PhysicalKey.Enter);
            Assert.Equal(WriteStrings.ReasonEditSaving, find.Bar.MessageLabel.Text);
        }

        await WindowFixture.WaitAsync(() => find.HitCount == 1 && !find.IsSearching);
        h.Settle();
        Assert.False(find.Bar.MessageLabel.IsEffectivelyVisible);
        Assert.Equal((1, 0, 5), h.Selected());
    }

    [AvaloniaFact]
    public async Task TheLatestStepWinsWhileTheSearchIsStillAtWork()
    {
        using var fixture = new WindowFixture();
        var h = await OpenAsync(fixture, [.. Enumerable.Range(0, 60).Select(i => R($"abc {i}"))]);

        // Previous after Next, both while the run steps.
        var find = Running(h, "abc");
        find.Next();
        find.Previous();
        h.Settle();
        Assert.Equal(59, find.CurrentIndex);

        // And the other way round, with a second Next that changes nothing.
        h.Select(10, 0);
        find.SetQuery("ab");
        find.Debounce.Flush();
        find.Slice();
        find.Previous();
        find.Next();
        find.Next();
        h.Settle();
        Assert.Equal((10, 0, 2), h.Selected());

        // Shift+Enter right after typing goes backward.
        h.Select(3, 0);
        find.SetQuery("abc");
        Assert.True(find.Debounce.IsPending);
        find.Previous();
        h.Settle();
        Assert.Equal((2, 0, 3), h.Selected());

        // Backward past the first hit found, while the rest is still to come.
        h.Select(0, 0);
        find.SetQuery("abc ");
        find.Debounce.Flush();
        for (var i = 0; i < 6 && find.CurrentIndex is null; i++)
        {
            find.Slice();
            Avalonia.Threading.Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Background);
        }

        h.Settle();
        find.Previous();
        h.Settle();
        Assert.Equal(59, find.CurrentIndex);
    }

    [AvaloniaFact]
    public async Task ReplaceBeforeTheHitIsOnScreenSaysSo()
    {
        using var fixture = new WindowFixture();
        var h = await OpenCutAsync(fixture);

        // The lease comes at once, before the background layout can make the cut pages again.
        FindController find;
        using (h.Tab.Runner.PauseForEdit())
        {
            // The search itself still waits.
            Assert.True(h.Window.RunCommand(WriteCommandIds.FindReplace));
            find = h.Find;
            find.SetReplacement("pin");
            find.SetQuery("needle");
            find.Replace();
            Assert.Equal(WriteStrings.FindReplaceNotShown, find.Bar.MessageLabel.Text);

            // The hit waits for its page.
            h.Settle();
            Assert.True(h.View.IsShowPending);
            find.Replace();
            Assert.Equal(WriteStrings.FindReplaceNotShown, find.Bar.MessageLabel.Text);
            Assert.True(find.Bar.MessageLabel.IsEffectivelyVisible);
            Assert.Equal("the needle", h.TextOf(2990));
        }

        await WindowFixture.WaitAsync(() => !h.View.IsShowPending);
        h.Settle();
        Assert.NotEqual(WriteStrings.FindReplaceNotShown, find.Bar.MessageLabel.Text);
        Assert.Equal((2990, 4, 10), h.Selected());
        find.Replace();
        h.Settle();
        Assert.Equal("the pin", h.TextOf(2990));
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ASaveThatStartsWhileTheSearchStepsLeavesTheSelectionToTheUser(bool typedFirst)
    {
        using var fixture = new WindowFixture();
        var h = await OpenAsync(fixture, Needles(41, 40));
        var find = Running(h, "needle");
        h.View.Focus();
        var save = h.Session.BeginSave();
        if (typedFirst)
        {
            // Typed before the search resolves: queued, and no move of the selection yet.
            Type(h.View, "q");
        }

        h.Settle();
        Assert.False(find.IsSearching);
        Assert.False(h.View.IsShowPending);
        Type(h.View, typedFirst ? "z" : "q");
        h.Settle();
        save.Dispose();
        h.Settle();

        Assert.Equal("needle", h.TextOf(40));
        Assert.Equal(typedFirst ? "qzthe " : "qthe ", h.TextOf(0));
        Assert.Equal(typedFirst ? (0, 2, 2) : (0, 1, 1), h.Selected());
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ASaveThatStartsWhileAHitWaitsForItsPageLeavesTheSelectionToTheUser(bool typedFirst)
    {
        using var fixture = new WindowFixture();
        var h = await OpenCutAsync(fixture);
        FindController find;
        TextRange left;
        IDisposable save;
        using (h.Tab.Runner.PauseForEdit())
        {
            find = h.Search("needle");
            Assert.True(h.View.IsShowPending);
            h.View.Focus();
            left = h.Session.Selection!.Value;
            save = h.Session.BeginSave();
            if (typedFirst)
            {
                Type(h.View, "q");
            }
        }

        await WindowFixture.WaitAsync(() => h.Tab.Runner.PageLayout.IsComplete);
        h.Settle();
        Assert.False(h.View.IsShowPending);
        Assert.Equal(left, h.Session.Selection);
        Type(h.View, typedFirst ? "z" : "q");
        h.Settle();
        save.Dispose();
        await WindowFixture.WaitAsync(() => !find.IsSearching);
        h.Settle();

        Assert.Equal("the needle", h.TextOf(2990));
        Assert.Contains(typedFirst ? "shift qzparagraph 0" : "shift qparagraph 0", h.TextOf(0), StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public async Task NoFindCommandDuringASaveSelectsInFrontOfWhatIsTyped()
    {
        using var fixture = new WindowFixture();
        var h = await OpenAsync(fixture, R("alpha beta"), R("gamma alpha"));
        var find = h.Search("alpha");
        h.Select(0, 6);
        var save = h.Session.BeginSave();
        find.Next();
        find.Previous();
        Assert.False(h.Window.RunCommand(WriteCommandIds.FindNext));
        find.Bar.FindBox.Focus();
        h.Stroke(PhysicalKey.Enter);
        h.Stroke(PhysicalKey.Enter, RawInputModifiers.Shift);
        h.View.Focus();
        h.Stroke(OperatingSystem.IsMacOS() ? PhysicalKey.G : PhysicalKey.F3, OperatingSystem.IsMacOS() ? WindowCommandKey : RawInputModifiers.None);
        Type(h.View, "q");
        h.Settle();
        Assert.False(h.View.IsShowPending);

        // And with the bar closed.
        find.Close();
        find.Next();
        Type(h.View, "z");
        h.Settle();
        save.Dispose();
        h.Settle();

        Assert.False(find.IsOpen);
        Assert.Equal("alpha qzbeta", h.TextOf(0));
        Assert.Equal("gamma alpha", h.TextOf(1));
        Assert.Equal((0, 8, 8), h.Selected());
    }

    [AvaloniaFact]
    public async Task AReplaceAllThatTheFindCommandTakesOverSaysSo()
    {
        using var fixture = new WindowFixture();
        var h = await OpenAsync(fixture, Needles(60, 50));
        var find = Running(h, "needle");
        find.SetReplacement("pin");
        find.ReplaceAll();
        h.Session.SetSelection(new TextRange(new TextPosition(StoryRef.Body, h.P(1), 0), new TextPosition(StoryRef.Body, h.P(1), 3)));

        Assert.True(h.Window.RunCommand(WriteCommandIds.FindOpen));
        h.Settle();

        Assert.Equal("the", find.Query);
        Assert.Equal(WriteStrings.FindReplaceAllDropped, find.Bar.MessageLabel.Text);
        Assert.True(find.Bar.MessageLabel.IsEffectivelyVisible);
        Assert.Equal("needle", h.TextOf(50));
        Assert.Equal("the ", h.TextOf(1));
    }

    [AvaloniaTheory]
    [InlineData("replacement")]
    [InlineData("box")]
    [InlineData("replace")]
    public async Task AReplaceAllIsGivenUpWhenItsReplacementChangesOrReplaceIsPressed(string how)
    {
        using var fixture = new WindowFixture();
        var h = await OpenAsync(fixture, Needles(60, 50));
        var find = Running(h, "needle");
        find.SetReplacement("pin");
        find.ReplaceAll();
        Assert.True(find.IsSearching);
        switch (how)
        {
            case "replacement":
                find.SetReplacement(string.Empty);
                break;
            case "box":
                find.Bar.ReplaceBox.Text = "other";
                break;
            default:
                find.Replace();
                break;
        }

        h.Settle();

        Assert.Equal(WriteStrings.FindReplaceAllDropped, find.Bar.MessageLabel.Text);
        Assert.True(find.Bar.MessageLabel.IsEffectivelyVisible);
        Assert.Equal("needle", h.TextOf(50));
        Assert.False(find.IsSearching);
    }

    [AvaloniaTheory]
    [InlineData("wheel")]
    [InlineData("press")]
    [InlineData("outline")]
    [InlineData("key")]
    [InlineData("tab")]
    public async Task ReplaceShowsAHitThatWasNeverShownInsteadOfReplacingIt(string how)
    {
        using var fixture = new WindowFixture();
        var h = await OpenCutAsync(fixture);
        var other = Assert.IsType<Opened>(await h.Window.Flow.OpenAsync(StyledDocx.Write(fixture.Folder, "other.docx", StyledDocx.Styles, R("none")))).Tab;
        h.Window.Workspace.Select(h.Tab);
        await WindowFixture.WaitAsync(() => h.Window.ActiveView is { IsLayoutComplete: true });
        h.Select(0, 0);

        // Cut the pages again, just before the search.
        Assert.NotNull(h.View.ApplyOperation(ed => ed.InsertText(h.Session.Selection!.Value, string.Concat(Enumerable.Repeat("again ", 150)))));
        FindController find;
        TextRange left;
        using (h.Tab.Runner.PauseForEdit())
        {
            if (how == "key")
            {
                h.Session.SetSelection(new TextRange(new TextPosition(StoryRef.Body, h.P(0), 0), new TextPosition(StoryRef.Body, h.P(0), 0)));
            }

            find = h.Search("needle", replace: true);
            find.SetReplacement("pin");
            Assert.True(h.View.IsShowPending);
            left = h.Session.Selection!.Value;
            switch (how)
            {
                case "wheel":
                    Assert.True(h.View.ScrollByWheel(-1));
                    break;
                case "press":
                    h.View.HandlePress(h.View.CaretBounds(left.End)!.Value.Center, 1, KeyModifiers.None, rightButton: false);
                    break;
                case "outline":
                    h.View.ScrollToBlock(1);
                    break;
                case "key":
                    h.View.Focus();
                    Press(h.View, Key.Home);
                    break;
                default:
                    h.Window.Workspace.Select(other);
                    h.Window.Workspace.Select(h.Tab);
                    break;
            }

            Assert.False(h.View.IsShowPending);
            Assert.Equal(left, h.Session.Selection);
        }

        await WindowFixture.WaitAsync(() => h.View.IsLayoutComplete);
        h.Settle();
        Assert.Equal(left, h.Session.Selection);
        var steps = h.Session.Editor.History.UndoCount;

        find.Replace();
        h.Settle();

        Assert.Equal(steps, h.Session.Editor.History.UndoCount);
        Assert.Equal("the needle", h.TextOf(2990));
        Assert.Equal((2990, 4, 10), h.Selected());
        Assert.Equal(WriteStrings.FindReplaceNotShown, find.Bar.MessageLabel.Text);
        Assert.True(find.Bar.MessageLabel.IsEffectivelyVisible);

        // Now the user has seen it.
        find.Replace();
        h.Settle();
        Assert.Equal("the pin", h.TextOf(2990));
    }

    [AvaloniaTheory]
    [InlineData("steps", "edit")]
    [InlineData("steps", "undo")]
    [InlineData("steps", "tab")]
    [InlineData("steps", "view")]
    [InlineData("steps", "save")]
    [InlineData("steps", "close")]
    [InlineData("show", "edit")]
    [InlineData("show", "undo")]
    [InlineData("show", "tab")]
    [InlineData("show", "view")]
    [InlineData("show", "save")]
    [InlineData("show", "close")]
    [InlineData("replaceAll", "edit")]
    [InlineData("replaceAll", "undo")]
    [InlineData("replaceAll", "tab")]
    [InlineData("replaceAll", "view")]
    [InlineData("replaceAll", "save")]
    [InlineData("replaceAll", "close")]
    public async Task WhateverHappensWhileASearchIsAtWorkItActsOnNothingThatIsGone(string state, string happens)
    {
        using var fixture = new WindowFixture();
        var h = await OpenCutAsync(fixture);
        await WindowFixture.WaitAsync(() => h.Tab.Runner.PageLayout.IsComplete);
        var other = Assert.IsType<Opened>(await h.Window.Flow.OpenAsync(StyledDocx.Write(fixture.Folder, "other.docx", StyledDocx.Styles, R("none")))).Tab;
        h.Window.Workspace.Select(h.Tab);
        await WindowFixture.WaitAsync(() => h.Window.ActiveView is { IsLayoutComplete: true });
        h.Select(0, 0);

        // A second long insert, so that the pages are cut again just before the search and undo has a step.
        Assert.NotNull(h.View.ApplyOperation(ed => ed.InsertText(h.Session.Selection!.Value, string.Concat(Enumerable.Repeat("again ", 150)))));
        FindController find;
        if (state == "show")
        {
            using (h.Tab.Runner.PauseForEdit())
            {
                find = h.Search("needle", replace: true);
                Assert.True(h.View.IsShowPending);
            }
        }
        else
        {
            find = Running(h, "needle");
            if (state == "replaceAll")
            {
                find.SetReplacement("pin");
                find.ReplaceAll();
                Assert.True(find.IsSearching);
            }
        }

        var view = h.View;
        IDisposable? save = null;
        switch (happens)
        {
            case "edit":
                Assert.NotNull(view.ApplyOperation(ed => ed.InsertText(new TextRange(new TextPosition(StoryRef.Body, h.P(1), 0), new TextPosition(StoryRef.Body, h.P(1), 0)), "z")));
                break;
            case "undo":
                Assert.NotNull(view.ApplyOperation(ed => ed.History.Undo()));
                break;
            case "tab":
                h.Window.Workspace.Select(other);
                break;
            case "view":
                h.Window.SetView(WriteView.Writing);
                break;
            case "save":
                save = h.Session.BeginSave();
                break;
            default:
                h.Tab.Docx.Model.Edits.MarkSaved();
                h.Window.CloseActiveTab();
                break;
        }

        var left = h.Tab.IsDisposed ? null : h.Session.Selection;
        var slices = find.SlicesRun;
        h.Settle();
        if (save is not null)
        {
            save.Dispose();
            h.Settle();
        }

        if (happens == "close")
        {
            Assert.True(h.Tab.IsDisposed);
            Assert.False(find.IsOpen);
            Assert.False(find.IsSearching);
            Assert.False(find.Debounce.IsPending);
            Assert.Equal(slices, find.SlicesRun);
            return;
        }

        if (happens == "tab")
        {
            Assert.Empty(h.Window.ActiveView!.FindMarks);
            h.Window.Workspace.Select(h.Tab);
        }

        await WindowFixture.WaitAsync(() => h.View.IsLayoutComplete);
        await WindowFixture.WaitAsync(() => !find.IsSearching && !h.View.IsShowPending);
        h.Settle();

        Assert.Equal("the needle", h.TextOf(2990));
        Assert.Equal(1, find.HitCount);
        Assert.All(h.View.FindMarks, mark => Assert.Same(h.P(2990), mark.Start.Paragraph));
        if (state == "replaceAll")
        {
            Assert.Equal(WriteStrings.FindReplaceAllDropped, find.Bar.MessageLabel.Text);
        }

        // Whatever happened, the selection is where it was left.
        Assert.Equal(left, h.Session.Selection);

    }
}
