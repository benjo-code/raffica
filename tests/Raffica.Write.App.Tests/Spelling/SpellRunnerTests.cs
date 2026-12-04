using Avalonia.Headless.XUnit;
using Raffica.Write.Model;
using Xunit;

namespace Raffica.WriteApp.Tests.Spelling;

/// <summary>
/// The background check of milestone 4.6c, Task 6. A runner whose turns, timer, clock and pool are driven by hand (see <see cref="SpellHarness"/>) proves what is read when, what is dropped, and what typing does not queue.
/// "wrold" and "blorp" are not words of the English dictionary.
/// </summary>
public sealed class SpellRunnerTests
{
    private static string[] Many(int count, string text = "wrold blorp") => [.. Enumerable.Range(0, count).Select(_ => SpellHarness.R(text))];

    [AvaloniaFact]
    public async Task TheViewIsCheckedBeforeTheRest()
    {
        using var h = await SpellHarness.OpenAsync(Many(100), step: 1, view: (60, 62));

        // Turn one reads (the clock runs one millisecond a look: four paragraphs from the view outward), the pool answers on the spot, the answer arrives, and the next turn applies it.
        Assert.True(h.RunOne());
        Assert.Equal(4, h.Runner.LastTurnParagraphs);
        Assert.True(h.RunOne());
        Assert.True(h.RunOne());

        foreach (var inView in new[] { 60, 61, 62, 63 })
        {
            Assert.Equal(2, h.MarksOf(inView).Count);
        }

        Assert.Empty(h.MarksOf(59));
        Assert.Empty(h.MarksOf(0));
        Assert.Empty(h.MarksOf(99));
        Assert.Equal(1, h.Runner.Batches);

        h.Drain();
        Assert.Equal(2, h.MarksOf(0).Count);
        Assert.Equal(2, h.MarksOf(99).Count);
        Assert.True(h.Runner.IsComplete);
        Assert.Equal(0, h.Runner.Failures);
    }

    [AvaloniaFact]
    public async Task ATurnTakesAtMostFourMilliseconds()
    {
        using var h = await SpellHarness.OpenAsync(Many(300), step: 1, view: (0, 5));

        // The clock moves a millisecond each look and the runner looks after every paragraph: a turn ends when four have passed.
        Assert.True(h.RunOne());
        Assert.InRange(h.Runner.LastTurnParagraphs, 1, 5);
        var turns = 1;
        while (h.RunOne())
        {
            turns++;
            Assert.InRange(h.Runner.LastTurnParagraphs, 0, 5);
        }

        Assert.True(turns > 60, "a long document takes many short turns, not one long one");
        Assert.Equal(2, h.MarksOf(299).Count);
        Assert.True(h.Runner.IsComplete);
    }

    [AvaloniaFact]
    public async Task AResultForOldTextIsDropped()
    {
        using var h = await SpellHarness.OpenAsync([SpellHarness.R("wrold is here")]);

        // The turn reads and the pool answers; before the answer is applied the word is corrected.
        Assert.True(h.RunOne());
        h.Replace(0, 0, 5, "world");
        await h.WaitLayoutAsync();
        h.Drain();
        Assert.Equal(0, h.Runner.ResultsDropped);
        Assert.Empty(h.MarksOf(0));

        // Typing started the one timer over: nothing runs until it fires, then the stale result is dropped and the paragraph is read again.
        h.Clock.Fire();
        h.Drain();

        Assert.Equal(1, h.Runner.ResultsDropped);
        Assert.Empty(h.MarksOf(0));
        Assert.Equal(0, h.Runner.Failures);
        Assert.True(h.Runner.IsComplete);
    }

    [AvaloniaFact]
    public async Task AResultForAnOlderGenerationIsDropped()
    {
        using var h = await SpellHarness.OpenAsync([SpellHarness.R("wrold blorp")]);

        Assert.True(h.RunOne());
        Assert.True(h.User.Add("wrold"));
        h.Drain();

        // The batch was checked before the word was added: its marks are not used, the paragraph is checked again and "wrold" is right now.
        Assert.Equal(1, h.Runner.ResultsDropped);
        Assert.Single(h.MarksOf(0));
        Assert.Equal(h.Checker.Generation, h.Runner.Generation);
    }

    [AvaloniaFact]
    public async Task TypingQueuesNoWorkInTheKeyHandler()
    {
        using var h = await SpellHarness.OpenAsync(Many(3));
        h.Drain();
        Assert.Equal(0, h.Clock.Created);
        var read = h.Runner.ParagraphsRead;
        var batches = h.Runner.Batches;

        h.Replace(1, 0, 0, "x");
        h.Replace(1, 1, 1, "y");

        // Two keys: one timer, started over by the second; no turn, no queue, no read.
        Assert.Equal(0, h.Queued);
        Assert.Equal(1, h.Clock.Created);
        Assert.Equal(2, h.Clock.Restarts);
        Assert.True(h.Clock.IsArmed);
        Assert.Equal(TimeSpan.FromMilliseconds(300), h.Clock.LastDelay);
        Assert.Equal(TimeSpan.FromMilliseconds(300), Raffica.Write.Spelling.SpellRunner.Debounce);
        Assert.Equal(read, h.Runner.ParagraphsRead);
        Assert.Equal(batches, h.Runner.Batches);

        // The pause is over: one turn is queued, and it reads the paragraphs.
        await h.WaitLayoutAsync();
        h.Clock.Fire();
        Assert.Equal(1, h.Queued);
        h.Drain();

        Assert.True(h.Runner.ParagraphsRead > read);
        Assert.Equal(2, h.MarksOf(0).Count);
        // The caret still touches the word typed in ("xywrold"): only the other one is marked until the caret leaves it.
        Assert.Single(h.MarksOf(1));
        h.Select(0, 0);
        Assert.Equal(2, h.MarksOf(1).Count);
    }

    [AvaloniaFact]
    public async Task TheWordAtTheCaretIsNotMarkedWhileTyping()
    {
        using var h = await SpellHarness.OpenAsync([SpellHarness.R("hello wrold foo wrld")]);
        h.Drain();
        Assert.Equal([(6, 11), (16, 20)], h.MarksOf(0).Select(m => (m.Start, m.End)).ToArray());

        // A letter at the end of "wrold": the word is not marked while it is typed, the other word keeps its mark (moved by one).
        h.Select(0, 11);
        h.Replace(0, 11, 11, "x");
        Assert.Equal([(17, 21)], h.MarksOf(0).Select(m => (m.Start, m.End)).ToArray());

        // The pause: the paragraph is checked again, "wroldx" is a wrong word and the caret still touches it.
        await h.WaitLayoutAsync();
        h.Clock.Fire();
        h.Drain();
        Assert.Equal([(17, 21)], h.MarksOf(0).Select(m => (m.Start, m.End)).ToArray());

        // The caret leaves the word: its mark comes back.
        h.Select(0, 0);
        Assert.Equal([(6, 12), (17, 21)], h.MarksOf(0).Select(m => (m.Start, m.End)).ToArray());
        Assert.Equal(0, h.Runner.Failures);
    }

    [AvaloniaFact]
    public async Task AGenerationChangeRechecksOnlyWhatIsVisibleFirst()
    {
        using var h = await SpellHarness.OpenAsync(Many(100), step: 1, view: (60, 62));
        h.Drain();
        Assert.Equal(2, h.MarksOf(0).Count);

        // "wrold" becomes right: the older marks are not shown, and the next turns look at the view first.
        Assert.True(h.User.Add("wrold"));
        h.Runner.GenerationChanged();
        Assert.Empty(h.MarksOf(60));
        Assert.Empty(h.MarksOf(0));

        Assert.True(h.RunOne());
        Assert.True(h.RunOne());
        Assert.True(h.RunOne());
        foreach (var inView in new[] { 60, 61, 62, 63 })
        {
            Assert.Single(h.MarksOf(inView));
        }

        Assert.Empty(h.MarksOf(59));
        Assert.Empty(h.MarksOf(0));

        h.Drain();
        Assert.Single(h.MarksOf(0));
        Assert.Single(h.MarksOf(99));
    }

    [AvaloniaFact]
    public async Task ChangedIsRaisedWhenMarksArrive()
    {
        using var h = await SpellHarness.OpenAsync(Many(3));
        var raised = new List<StoryRef>();
        h.Runner.Changed += raised.Add;

        h.Drain();

        Assert.NotEmpty(raised);
        Assert.All(raised, story => Assert.Equal(StoryRef.Body, story));
    }

    [AvaloniaFact]
    public async Task PauseStopsTheWorkDuringASave()
    {
        using var h = await SpellHarness.OpenAsync(Many(5));

        h.Runner.Pause();
        h.Drain();
        Assert.Equal(0, h.Runner.ParagraphsRead);
        Assert.Empty(h.MarksOf(0));

        h.Runner.Resume();
        Assert.Equal(1, h.Queued);
        h.Drain();
        Assert.Equal(2, h.MarksOf(0).Count);

        // A save of the session: nothing is read while it runs, a timer asks when it is over.
        h.Replace(0, 0, 0, "q");
        await h.WaitLayoutAsync();
        h.Clock.Fire();
        var read = h.Runner.ParagraphsRead;
        var scope = h.Session.BeginSave();
        h.Drain();
        Assert.Equal(read, h.Runner.ParagraphsRead);
        Assert.True(h.Clock.IsArmed);
        Assert.Equal(0, h.Queued);

        scope.Dispose();
        h.Clock.Fire();
        h.Drain();
        Assert.True(h.Runner.ParagraphsRead > read);
        Assert.True(h.Runner.IsComplete);
    }

    [AvaloniaFact]
    public async Task NoDictionaryLoadsForADocumentWithoutText()
    {
        using var h = await SpellHarness.OpenAsync([SpellHarness.R(string.Empty), SpellHarness.R("123 4567"), SpellHarness.R("12:30 - 14:00"), SpellHarness.R("a"), SpellHarness.R("☺")]);

        h.Drain();

        Assert.True(h.Runner.IsComplete);
        Assert.Equal(0, h.Checker.Loads);
        Assert.Equal(0, h.Runner.Batches);
        Assert.False(h.User.IsLoaded);
    }

    [AvaloniaFact]
    public async Task OnlyAWordInALanguageWithADictionaryLoadsOne()
    {
        using var h = await SpellHarness.OpenAsync([SpellHarness.R("bonjour tout le monde", "fr-FR")]);

        h.Drain();

        Assert.Equal(0, h.Checker.Loads);
        Assert.Empty(h.MarksOf(0));
    }

    [AvaloniaFact]
    public async Task AnUnsupportedLanguageInTheViewIsNamedAndNeverMarked()
    {
        using var h = await SpellHarness.OpenAsync([SpellHarness.R("bonjour tout le monde", "fr-FR"), SpellHarness.R("wrold"), .. Many(40)], view: (0, 1));
        Assert.Null(h.Runner.UnsupportedLanguageNote);

        h.Drain();

        Assert.Equal("French", h.Runner.UnsupportedLanguageNote);
        Assert.Empty(h.MarksOf(0));
        Assert.Single(h.MarksOf(1));

        // The view moves away from it: the note goes.
        h.View = (10, 12);
        h.Runner.ViewChanged();
        h.Drain();
        Assert.Null(h.Runner.UnsupportedLanguageNote);
    }

    [AvaloniaFact]
    public async Task TheTextOfATableAndTheWordsAroundAreChecked()
    {
        using var h = await SpellHarness.OpenAsync(
        [
            SpellHarness.R("wrold"),
            "</w:p><w:tbl><w:tblPr/><w:tblGrid><w:gridCol w:w=\"4000\"/></w:tblGrid><w:tr><w:tc><w:tcPr><w:tcW w:w=\"4000\" w:type=\"dxa\"/></w:tcPr><w:p>" + SpellHarness.R("blorp") + "</w:p></w:tc></w:tr></w:tbl><w:p>",
            SpellHarness.R("fine words"),
        ]);

        h.Drain();

        Assert.Single(h.MarksOf(0));
        var table = Assert.IsType<Table>(h.Tab.Docx.Model.Body.Blocks[2]);
        var cell = Assert.IsType<TableCell>(Assert.IsType<TableRow>(table.Rows[0]).Items[0]);
        var paragraph = Assert.IsType<Paragraph>(cell.Blocks[0]);
        Assert.Single(h.Runner.MarksOf(StoryRef.Body, paragraph));
        Assert.True(h.Runner.IsComplete);
    }

    [AvaloniaFact]
    public async Task AWordInAStoryThatIsNotCheckedHasNoMarks()
    {
        using var h = await SpellHarness.OpenAsync(Many(1));
        h.Drain();

        Assert.Empty(h.Runner.MarksOf(new StoryRef(StoryKind.Note, "footnote:1"), h.P(0)));
        Assert.Empty(h.Runner.MarksOf(StoryRef.Body, new Paragraph()));
    }

    [AvaloniaFact]
    public async Task ARunnerThatIsDisposedDoesNothingMore()
    {
        using var h = await SpellHarness.OpenAsync(Many(50), step: 1);
        Assert.True(h.RunOne());
        h.Runner.Dispose();

        h.Drain();

        Assert.Empty(h.MarksOf(0));
        h.Replace(0, 0, 0, "x");
        Assert.Equal(0, h.Clock.Created);
        Assert.Equal(0, h.Queued);
    }

    [AvaloniaFact]
    public async Task ClosingTheTabEndsTheRunner()
    {
        var h = await SpellHarness.OpenAsync(Many(20), step: 1);
        Assert.True(h.RunOne());
        h.Tab.Dispose();

        // What is left in the queue (a result, a turn) finds a runner that is gone.
        h.Drain();

        Assert.Equal(0, h.Runner.Failures);
        Assert.Empty(h.MarksOf(0));
        h.Dispose();
    }
}
