using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Raffica.Write.Model;
using Raffica.Write.Proofing;
using Raffica.Write.Spelling;
using Raffica.WriteApp.Tests.Viewing;
using Xunit;

namespace Raffica.WriteApp.Tests.Spelling;

/// <summary>
/// The menu of a misspelled word (milestone 4.6c, Task 7): it opens on a context request over a marked word only, at once and without waiting for the suggestions, which come from a pool thread; a suggestion replaces the word in one
/// history step after the word was checked to be still there; Ignore all and Add to dictionary clear the marks of the word, the second for good.
/// </summary>
public sealed class SpellMenuTests
{
    private static readonly string[] s_two = [SpellView.R("First wrold here"), SpellView.R("Second wrold there")];

    private static void RightClick(SpellView v, Point point)
    {
        v.H.Window.MouseDown(point, MouseButton.Right);
        v.H.Window.MouseUp(point, MouseButton.Right);
        ViewHarness.Pump();
    }

    private static List<string> Notes(SpellView v)
    {
        var notes = new List<string>();
        v.View.StructureNote += notes.Add;
        return notes;
    }

    private static MenuItem[] Items(SpellMenu menu) => [.. menu.Flyout.Items.OfType<MenuItem>()];

    private static string HeaderOf(MenuItem item) => item.Header is TextBlock t ? t.Text ?? string.Empty : item.Header?.ToString() ?? string.Empty;

    private static void Click(MenuItem item) => item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));

    private static int WordAt(SpellView v, int paragraph, string word = "wrold") => v.TextOf(paragraph).IndexOf(word, StringComparison.Ordinal);

    [AvaloniaFact]
    public async Task ContextRequestedOnAMarkedWordOpensTheMenuWithSuggestions()
    {
        using var v = await SpellView.OpenAsync(s_two);
        var at = WordAt(v, 0);
        RightClick(v, v.Character(0, at + 2));

        var menu = v.View.OpenSpellMenuNow;
        Assert.NotNull(menu);
        Assert.True(menu.Flyout.IsOpen);
        await Task.WhenAny(menu.Ready, Task.Delay(10000));
        ViewHarness.Pump();
        await ViewHarness.WaitAsync(() => menu.Shown.Count > 0);

        // The word is selected, the first suggestion is the engine's best (world), at most five are shown, then Ignore all and Add to dictionary.
        Assert.Equal(new TextRange(v.At(0, at), v.At(0, at + 5)), v.H.Tab.Editor!.Selection);
        Assert.Contains("world", menu.Shown);
        Assert.InRange(menu.Shown.Count, 1, SpellMenu.MaxSuggestions);
        var headers = Items(menu).Select(HeaderOf).ToList();
        Assert.Equal(WriteStrings.CmdSpellIgnoreAll, headers[^2]);
        Assert.Equal(WriteStrings.CmdSpellAdd, headers[^1]);
        Assert.Equal(menu.Shown.Count + 2, headers.Count);
        menu.Close();
    }

    [AvaloniaFact]
    public async Task ContextRequestedElsewhereOpensNothing()
    {
        using var v = await SpellView.OpenAsync(s_two);

        // A correct word, the blank behind a word and a click on the page desk.
        RightClick(v, v.Character(0, 2));
        Assert.Null(v.View.OpenSpellMenuNow);
        RightClick(v, new Point(5, 5));
        Assert.Null(v.View.OpenSpellMenuNow);

        // The key with the caret in a correct word opens nothing either, and the platform's own request is not swallowed.
        v.Place(0, 3);
        v.View.Focus();
        var args = new ContextRequestedEventArgs();
        v.View.RaiseEvent(args);
        Assert.Null(v.View.OpenSpellMenuNow);
        Assert.False(args.Handled);
    }

    [AvaloniaFact]
    public async Task TheMenuKeyAndShiftF10ReachTheMenu()
    {
        using var v = await SpellView.OpenAsync(s_two);
        var at = WordAt(v, 0);
        v.Place(0, at + 2);
        v.View.Focus();
        v.H.Window.KeyPressQwerty(PhysicalKey.ContextMenu, RawInputModifiers.None);
        ViewHarness.Pump();
        var first = v.View.OpenSpellMenuNow;
        Assert.NotNull(first);
        Assert.True(first.Flyout.IsOpen);
        first.Close();
        ViewHarness.Pump();
        Assert.Null(v.View.OpenSpellMenuNow);

        v.Place(1, WordAt(v, 1, "wrold") + 1);
        v.View.Focus();
        v.H.Window.KeyPressQwerty(PhysicalKey.F10, RawInputModifiers.Shift);
        ViewHarness.Pump();
        var second = v.View.OpenSpellMenuNow;
        Assert.NotNull(second);
        Assert.Equal(new TextRange(v.At(1, WordAt(v, 1)), v.At(1, WordAt(v, 1) + 5)), v.H.Tab.Editor!.Selection);
        second.Close();
    }

    [AvaloniaFact]
    public async Task EnterOnAMenuOpenedWithTheKeyTakesTheFirstSuggestionAndNeverIgnoresTheWord()
    {
        using var v = await SpellView.OpenAsync(s_two);
        var original = v.TextOf(0);
        var at = WordAt(v, 0);
        v.Place(0, at + 2);
        v.View.Focus();
        v.H.Window.KeyPressQwerty(PhysicalKey.F10, RawInputModifiers.Shift);
        ViewHarness.Pump();
        var menu = v.View.OpenSpellMenuNow!;
        Assert.NotNull(menu);
        await ViewHarness.WaitAsync(() => menu.Shown.Count > 0);
        ViewHarness.Pump();
        var chosen = menu.Shown[0];
        var generation = v.Checker.Generation;

        // The user has not moved: Enter is the first suggestion, not the action that happened to be the only enabled item when the menu opened.
        v.H.Window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        ViewHarness.Pump();

        Assert.Equal(original.Replace("wrold", chosen, StringComparison.Ordinal), v.TextOf(0));
        Assert.Equal(generation, v.Checker.Generation);
        Assert.Single(v.Runner.MarksOf(StoryRef.Body, v.P(1)));
        menu.Close();
    }

    [AvaloniaFact]
    public async Task AUserWhoMovedTheFocusBeforeTheSuggestionsCameKeepsIt()
    {
        using var v = await SpellView.OpenAsync(s_two);
        using var release = new ManualResetEventSlim();
        var replaced = new List<string>();
        var ignored = 0;
        var added = 0;
        var menu = new SpellMenu(
            _ =>
            {
                release.Wait(CancellationToken.None);
                return ["one", "two"];
            },
            replaced.Add,
            () => ignored++,
            () => added++,
            Avalonia.Threading.Dispatcher.UIThread);
        v.View.Focus();
        menu.Show(v.View, new Point(40, 40));
        ViewHarness.Pump();

        // Down, before the look-up is over, moves from "Ignore all" to "Add to dictionary": the suggestions that come in do not take that focus back.
        Assert.False(menu.Ready.IsCompleted);
        Items(menu)[1].Focus(NavigationMethod.Tab); // what a menu opened with the keyboard does: the one enabled item has the focus
        ViewHarness.Pump();
        v.H.Window.KeyPressQwerty(PhysicalKey.ArrowDown, RawInputModifiers.None);
        ViewHarness.Pump();
        release.Set();
        await ViewHarness.WaitAsync(() => menu.Ready.IsCompleted);
        ViewHarness.Pump();
        v.H.Window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        ViewHarness.Pump();

        Assert.Empty(replaced);
        Assert.Equal(1, added);
        Assert.Equal(0, ignored);
        menu.Close();
    }
    [AvaloniaFact]
    public async Task AddAndIgnoreAllUseTheTextTheCheckerWasAskedNotTheRawSliceOfTheParagraph()
    {
        // "bl<soft hyphen>orp" and "blo<combining diaeresis>rp" (the decomposed form) are two spellings of words the checker looks up as "blorp" and "blörp".
        using var v = await SpellView.OpenAsync([SpellView.R("one bl\u00ADorp here"), SpellView.R("two blo\u0308rp there"), SpellView.R("three zq\u00ADxkl here")]);
        Assert.Single(v.Runner.MarksOf(StoryRef.Body, v.P(0)));
        Assert.Single(v.Runner.MarksOf(StoryRef.Body, v.P(1)));
        Assert.Single(v.Runner.MarksOf(StoryRef.Body, v.P(2)));

        v.Place(0, 6);
        Assert.True(v.View.AddToDictionaryAtCaret());
        await v.WaitCompleteAsync();
        Assert.Empty(v.Runner.MarksOf(StoryRef.Body, v.P(0)));
        Assert.True(v.User.Contains("blorp"));

        v.Place(1, 7);
        Assert.True(v.View.AddToDictionaryAtCaret());
        await v.WaitCompleteAsync();
        Assert.Empty(v.Runner.MarksOf(StoryRef.Body, v.P(1)));
        Assert.True(v.User.Contains("bl\u00F6rp"));

        v.Place(2, 8);
        Assert.True(v.View.IgnoreAllAtCaret());
        await v.WaitCompleteAsync();
        Assert.Empty(v.Runner.MarksOf(StoryRef.Body, v.P(2)));
    }

    [AvaloniaFact]
    public async Task ChoosingASuggestionReplacesTheWordInOneUndoStep()
    {
        using var v = await SpellView.OpenAsync(s_two);
        var original = v.TextOf(0);
        var at = WordAt(v, 0);
        RightClick(v, v.Character(0, at + 2));
        var menu = v.View.OpenSpellMenuNow!;
        await ViewHarness.WaitAsync(() => menu.Shown.Count > 0);
        var chosen = menu.Shown[0];

        Click(Items(menu)[0]);
        ViewHarness.Pump();
        Assert.Equal(original.Replace("wrold", chosen, StringComparison.Ordinal), v.TextOf(0));
        Assert.Equal(original.Replace("wrold", "wrold", StringComparison.Ordinal).Length - 5 + chosen.Length, v.TextOf(0).Length);

        // One undo brings the word back, a second step does not exist.
        Assert.NotNull(v.View.ApplyOperation(e => e.History.Undo()));
        Assert.Equal(original, v.TextOf(0));
        Assert.False(v.H.Tab.Editor!.CanUndo);
        menu.Close();
    }

    [AvaloniaFact]
    public async Task AStaleChoiceIsRefusedAndReplacesNothing()
    {
        using var v = await SpellView.OpenAsync(s_two);
        var notes = Notes(v);
        var at = WordAt(v, 0);
        RightClick(v, v.Character(0, at + 2));
        var menu = v.View.OpenSpellMenuNow!;
        await ViewHarness.WaitAsync(() => menu.Shown.Count > 0);

        // The word changes while the menu is open.
        var session = v.H.Tab.Editor!;
        Assert.NotNull(session.Apply(e => e.InsertText(new TextRange(v.At(0, at), v.At(0, at + 1)), "W"), 0));
        var changed = v.TextOf(0);

        Click(Items(menu)[0]);
        ViewHarness.Pump();
        Assert.Equal(changed, v.TextOf(0));
        Assert.Contains(WriteStrings.NoteSpellStale, notes);
        menu.Close();
    }

    [AvaloniaFact]
    public async Task IgnoreAllClearsEveryMarkOfThatWord()
    {
        using var v = await SpellView.OpenAsync(s_two);
        Assert.Single(v.Runner.MarksOf(StoryRef.Body, v.P(0)));
        Assert.Single(v.Runner.MarksOf(StoryRef.Body, v.P(1)));
        RightClick(v, v.Character(0, WordAt(v, 0) + 2));
        var menu = v.View.OpenSpellMenuNow!;
        await ViewHarness.WaitAsync(() => menu.Shown.Count > 0);

        Click(Items(menu)[^2]);
        ViewHarness.Pump();
        await v.WaitCompleteAsync();
        Assert.Empty(v.Runner.MarksOf(StoryRef.Body, v.P(0)));
        Assert.Empty(v.Runner.MarksOf(StoryRef.Body, v.P(1)));
        _ = v.H.Capture();
        Assert.Equal(0, v.View.SpellLinesDrawn);
        menu.Close();
    }

    [AvaloniaFact]
    public async Task AddToDictionaryClearsTheMarkAndSurvivesARestart()
    {
        using var v = await SpellView.OpenAsync(s_two);
        RightClick(v, v.Character(0, WordAt(v, 0) + 2));
        var menu = v.View.OpenSpellMenuNow!;
        await ViewHarness.WaitAsync(() => menu.Shown.Count > 0);

        Click(Items(menu)[^1]);
        ViewHarness.Pump();
        await v.WaitCompleteAsync();
        Assert.Empty(v.Runner.MarksOf(StoryRef.Body, v.P(0)));
        Assert.Empty(v.Runner.MarksOf(StoryRef.Body, v.P(1)));

        // A new checker over the same file (a restart) takes the word as right.
        var restarted = new SpellChecker(new UserDictionary(v.UserDictionaryPath), new IgnoreList());
        Assert.True(restarted.IsCorrect("wrold", SpellDictionaryId.EnglishUs));
        menu.Close();
    }

    [AvaloniaFact]
    public async Task ADictionaryThatCannotBeWrittenSaysSoOnceAndStillClearsTheMark()
    {
        var blocker = Path.Combine(Path.GetTempPath(), "raffica-spell-blocker-" + Guid.NewGuid().ToString("N"));
        await File.WriteAllTextAsync(blocker, "a file where a folder should be");
        try
        {
            using var v = await SpellView.OpenAsync(s_two, userDictionary: Path.Combine(blocker, "user.txt"));
            var notes = Notes(v);
            RightClick(v, v.Character(0, WordAt(v, 0) + 2));
            var menu = v.View.OpenSpellMenuNow!;
            await ViewHarness.WaitAsync(() => menu.Shown.Count > 0);

            Click(Items(menu)[^1]);
            ViewHarness.Pump();
            Assert.Single(notes, WriteStrings.NoteSpellNotSaved);
            await v.WaitCompleteAsync();
            Assert.Empty(v.Runner.MarksOf(StoryRef.Body, v.P(0)));
            menu.Close();
        }
        finally
        {
            File.Delete(blocker);
        }
    }

    [AvaloniaFact]
    public async Task TheSuggestionsAreGermanForGermanText()
    {
        using var v = await SpellView.OpenAsync([SpellView.R("Das ist ein Hauss", "de-DE"), SpellView.R("This is a wrold")]);
        var at = v.TextOf(0).IndexOf("Hauss", StringComparison.Ordinal);
        var marks = v.Runner.MarksOf(StoryRef.Body, v.P(0));
        Assert.Equal(SpellDictionaryId.German, Assert.Single(marks).Dictionary);
        RightClick(v, v.Character(0, at + 2));
        var menu = v.View.OpenSpellMenuNow!;
        await ViewHarness.WaitAsync(() => menu.Shown.Count > 0);
        Assert.Contains("Haus", menu.Shown);
        menu.Close();
    }

    [AvaloniaFact]
    public async Task TheMenuOpensAtOnceAndTheSuggestionsComeWhenTheyAreFound()
    {
        using var v = await SpellView.OpenAsync(s_two);
        using var release = new ManualResetEventSlim();
        var asked = 0;
        var replaced = new List<string>();
        var menu = new SpellMenu(
            token =>
            {
                Interlocked.Increment(ref asked);
                release.Wait(token);
                return ["one", "two", "three", "four", "five", "six", "seven"];
            },
            replaced.Add,
            () => { },
            () => { },
            Avalonia.Threading.Dispatcher.UIThread);

        menu.Show(v.View, new Point(40, 40));
        Assert.True(menu.Flyout.IsOpen);
        Assert.Empty(menu.Shown);
        var first = Items(menu)[0];
        Assert.False(first.IsEnabled);
        Assert.Equal(WriteStrings.SpellMenuChecking, HeaderOf(first));
        Assert.False(menu.Ready.IsCompleted);

        release.Set();
        await ViewHarness.WaitAsync(() => menu.Ready.IsCompleted);
        Assert.Equal(["one", "two", "three", "four", "five"], menu.Shown);
        Assert.Equal(7, Items(menu).Length);
        Assert.DoesNotContain(Items(menu), i => HeaderOf(i) == WriteStrings.SpellMenuChecking);
        Click(Items(menu)[2]);
        Assert.Equal(["three"], replaced);
        menu.Close();
    }

    [AvaloniaFact]
    public async Task ClosingTheMenuStopsTheLookUpAndALateAnswerIsIgnored()
    {
        using var v = await SpellView.OpenAsync(s_two);
        CancellationToken seen = default;
        using var started = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var menu = new SpellMenu(
            token =>
            {
                seen = token;
                started.Set();
                release.Wait(CancellationToken.None);
                return ["late"];
            },
            _ => { },
            () => { },
            () => { },
            Avalonia.Threading.Dispatcher.UIThread);
        menu.Show(v.View, new Point(40, 40));
        await ViewHarness.WaitAsync(() => started.IsSet);

        menu.Close();
        Assert.True(seen.IsCancellationRequested);
        release.Set();
        await ViewHarness.WaitAsync(() => menu.Ready.IsCompleted);
        Assert.Empty(menu.Shown);
    }

    [AvaloniaFact]
    public async Task AMenuWithNoSuggestionsSaysSo()
    {
        using var v = await SpellView.OpenAsync(s_two);
        var menu = new SpellMenu(_ => [], _ => { }, () => { }, () => { }, Avalonia.Threading.Dispatcher.UIThread);
        menu.Show(v.View, new Point(40, 40));
        await ViewHarness.WaitAsync(() => menu.Ready.IsCompleted);
        var first = Items(menu)[0];
        Assert.False(first.IsEnabled);
        Assert.Equal(WriteStrings.SpellMenuNoSuggestions, HeaderOf(first));
        menu.Close();
    }

    [AvaloniaFact]
    public async Task TheKeyAndAContextRequestOfOneAskOpenOneMenuInEitherOrder()
    {
        using var v = await SpellView.OpenAsync(s_two);
        var at = WordAt(v, 0);
        v.Place(0, at + 2);
        v.View.Focus();

        // The key handler first, then the platform's own request for the same key (no point).
        v.H.Window.KeyPressQwerty(PhysicalKey.ContextMenu, RawInputModifiers.None);
        ViewHarness.Pump();
        var args = new ContextRequestedEventArgs();
        v.View.RaiseEvent(args);
        ViewHarness.Pump();
        Assert.True(args.Handled);
        Assert.Equal(1, v.View.SpellMenusOpened);
        var first = v.View.OpenSpellMenuNow;
        Assert.NotNull(first);
        Assert.True(first.Flyout.IsOpen);
        first.Close();
        ViewHarness.Pump();

        // The request first, then the key.
        var before = v.View.SpellMenusOpened;
        v.View.RaiseEvent(new ContextRequestedEventArgs());
        ViewHarness.Pump();
        v.H.Window.KeyPressQwerty(PhysicalKey.ContextMenu, RawInputModifiers.None);
        ViewHarness.Pump();
        Assert.Equal(before + 1, v.View.SpellMenusOpened);
        Assert.True(v.View.OpenSpellMenuNow!.Flyout.IsOpen);
        v.View.OpenSpellMenuNow.Close();
    }

    [AvaloniaFact]
    public async Task AChoiceMadeWhileASaveRunsChangesNothingAndSaysWhy()
    {
        using var v = await SpellView.OpenAsync(s_two);
        var refused = new List<Raffica.Write.Editing.EditBlockedReason>();
        v.View.InputRefused += refused.Add;
        var original = v.TextOf(0);
        RightClick(v, v.Character(0, WordAt(v, 0) + 2));
        var menu = v.View.OpenSpellMenuNow!;
        await ViewHarness.WaitAsync(() => menu.Shown.Count > 0);

        var save = v.H.Tab.EnsureEditor().BeginSave();
        Click(Items(menu)[0]);
        ViewHarness.Pump();
        Assert.Equal(original, v.TextOf(0));
        Assert.Contains(Raffica.Write.Editing.EditBlockedReason.Saving, refused);
        menu.Close();
        save.Dispose();
    }

    [AvaloniaFact]
    public async Task ARightClickWhileASaveRunsOpensNoMenuAndSaysWhy()
    {
        using var v = await SpellView.OpenAsync(s_two);
        var refused = new List<Raffica.Write.Editing.EditBlockedReason>();
        v.View.InputRefused += refused.Add;
        v.Place(0, 1);
        var save = v.H.Tab.EnsureEditor().BeginSave();
        RightClick(v, v.Character(0, WordAt(v, 0) + 2));
        Assert.Null(v.View.OpenSpellMenuNow);
        Assert.Contains(Raffica.Write.Editing.EditBlockedReason.Saving, refused);
        save.Dispose();
    }

    [AvaloniaFact]
    public async Task IgnoreAllMakesEveryRunnerOfTheCheckerCheckAgain()
    {
        using var v = await SpellView.OpenAsync(s_two);
        using var other = new SpellRunner(v.H.Tab, v.Checker, Avalonia.Threading.Dispatcher.UIThread);
        var before = (v.Runner.ChangeCount, other.ChangeCount);
        v.Checker.IgnoreAll("wrold");
        Assert.True(v.Runner.ChangeCount > before.Item1);
        Assert.True(other.ChangeCount > before.Item2);
    }

    [AvaloniaFact]
    public async Task NextMisspellingSaysItIsStillCheckingWhileTheCheckIsNotDone()
    {
        using var v = await SpellView.OpenAsync([SpellView.R("All of this is fine")]);
        var notes = Notes(v);
        v.Place(0, 3);
        var session = v.H.Tab.EnsureEditor();
        Assert.NotNull(session.Apply(e => e.InsertText(new TextRange(v.At(0, 3), v.At(0, 3)), "x"), 0));
        Assert.False(v.Runner.IsComplete);
        Assert.True(v.View.GoToNextMisspelling());
        Assert.Contains(WriteStrings.NoteSpellChecking, notes);
        Assert.DoesNotContain(WriteStrings.NoteSpellNoMarks, notes);

        await v.WaitCompleteAsync();
        Assert.True(v.View.GoToNextMisspelling());
        Assert.Contains(WriteStrings.NoteSpellNoMarks, notes);
    }
}
