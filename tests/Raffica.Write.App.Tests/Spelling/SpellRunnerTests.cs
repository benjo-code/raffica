using Avalonia.Headless.XUnit;
using Raffica.Write.Editing;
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
    public async Task TheViewIsCheckedWhenEveryParagraphInViewHasItsEntryAndNotBefore()
    {
        using var h = await SpellHarness.OpenAsync(Many(100), step: 1, view: (60, 62));

        // Nothing is read yet.
        Assert.False(h.Runner.IsViewChecked());

        // The first turn reads the view and its neighbours and hands them to the pool; the entries exist only once the result is applied.
        Assert.True(h.RunOne());
        Assert.False(h.Runner.IsViewChecked());
        Assert.True(h.RunOne());
        Assert.True(h.RunOne());
        Assert.True(h.Runner.IsViewChecked());
        Assert.False(h.Runner.IsComplete, "the rest of the body is still to be checked");

        // A word added to the user dictionary starts a new generation: the entries of the old one do not count.
        h.Runner.Checker.AddToUserDictionary("wrold");
        Assert.False(h.Runner.IsViewChecked());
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

    private static string[] Thousands() => [.. Enumerable.Range(0, 2000).Select(i => SpellHarness.R($"line wrold {i}"))];

    [AvaloniaFact]
    public async Task AnEditReadsOnlyTheParagraphItChanged()
    {
        using var h = await SpellHarness.OpenAsync(Thousands());
        h.Drain();
        Assert.True(h.Runner.IsComplete);
        Assert.True(h.Runner.ParagraphsProjected >= 2000);
        var projected = h.Runner.ParagraphsProjected;
        var batches = h.Runner.Batches;

        // One key in the middle of 2,000 paragraphs: after the pause the sweep reads that paragraph (and applies its result), not the document.
        h.Replace(1000, 0, 0, "x");
        await h.WaitLayoutAsync();
        h.Clock.Fire();
        h.Drain();

        Assert.True(h.Runner.IsComplete);
        Assert.InRange(h.Runner.ParagraphsProjected - projected, 1, 4);
        Assert.Equal(batches + 1, h.Runner.Batches);
        Assert.Single(h.MarksOf(1000));

        // The same for a second key, and for a key that changes nothing the checker would see.
        projected = h.Runner.ParagraphsProjected;
        h.Replace(1500, 0, 0, "y");
        await h.WaitLayoutAsync();
        h.Clock.Fire();
        h.Drain();
        Assert.InRange(h.Runner.ParagraphsProjected - projected, 1, 4);
        Assert.Equal(0, h.Runner.Failures);
    }

    [AvaloniaFact]
    public async Task AnEditInACellReadsTheTablesAndNotTheParagraphsAround()
    {
        const string Cell = "</w:p><w:tbl><w:tblPr/><w:tblGrid><w:gridCol w:w=\"4000\"/></w:tblGrid><w:tr><w:tc><w:tcPr><w:tcW w:w=\"4000\" w:type=\"dxa\"/></w:tcPr><w:p>";
        const string Close = "</w:p></w:tc></w:tr></w:tbl><w:p>";
        string[] paragraphs = [.. Enumerable.Range(0, 600).Select(i => SpellHarness.R($"line wrold {i}")), Cell + SpellHarness.R("blorp") + Close, .. Enumerable.Range(0, 600).Select(i => SpellHarness.R($"more wrold {i}"))];
        using var h = await SpellHarness.OpenAsync(paragraphs);
        h.Drain();
        Assert.True(h.Runner.IsComplete);
        var projected = h.Runner.ParagraphsProjected;

        var table = Assert.IsType<Table>(h.Tab.Docx.Model.Body.Blocks[601]);
        var cell = Assert.IsType<TableCell>(Assert.IsType<TableRow>(table.Rows[0]).Items[0]);
        var paragraph = Assert.IsType<Paragraph>(cell.Blocks[0]);
        var position = new TextPosition(StoryRef.Body, paragraph, 0);
        Assert.NotNull(h.Session.Apply(e => e.InsertText(new TextRange(position, position), "q"), 0));
        await h.WaitLayoutAsync();
        h.Clock.Fire();
        h.Drain();

        Assert.True(h.Runner.IsComplete);
        Assert.InRange(h.Runner.ParagraphsProjected - projected, 1, 6);
    }

    [AvaloniaFact]
    public async Task AnUndoAndAnEnterSplitAreCheckedToo()
    {
        using var h = await SpellHarness.OpenAsync([SpellHarness.R("hello world"), .. Many(30, "fine words")]);
        h.Drain();
        Assert.Empty(h.MarksOf(0));

        // A typo, then its undo and redo: the marks follow each step.
        h.Replace(0, 6, 11, "wrold");
        await h.WaitLayoutAsync();
        h.Clock.Fire();
        h.Drain();
        h.Select(0, 0);
        Assert.Single(h.MarksOf(0));

        var projected = h.Runner.ParagraphsProjected;
        Assert.NotNull(h.Session.Apply(e => e.History.Undo(), 0));
        await h.WaitLayoutAsync();
        h.Clock.Fire();
        h.Drain();
        Assert.Empty(h.MarksOf(0));
        Assert.InRange(h.Runner.ParagraphsProjected - projected, 1, 6);

        Assert.NotNull(h.Session.Apply(e => e.History.Redo(), 0));
        await h.WaitLayoutAsync();
        h.Clock.Fire();
        h.Drain();
        h.Select(0, 0);
        Assert.Single(h.MarksOf(0));

        // Enter in the middle of the paragraph: two paragraphs, each with its own mark, found by the sweep of the changed blocks.
        h.Select(0, 0);
        var split = new TextRange(h.At(0, 5), h.At(0, 5));
        Assert.NotNull(h.Session.Apply(e => e.SplitParagraph(split), 0));
        await h.WaitLayoutAsync();
        h.Clock.Fire();
        h.Drain();
        h.Select(2, 0);
        Assert.Empty(h.MarksOf(0));
        Assert.Single(h.MarksOf(1));
        Assert.True(h.Runner.IsComplete);
        Assert.Equal(0, h.Runner.Failures);
    }

    [AvaloniaFact]
    public async Task AnEditFarFromTheViewIsCheckedInTheEnd()
    {
        using var h = await SpellHarness.OpenAsync([.. Many(80, "fine words")], step: 1, view: (0, 2));
        h.Drain();
        Assert.True(h.Runner.IsComplete);

        h.Replace(70, 0, 0, "wrold ");
        await h.WaitLayoutAsync();
        h.Clock.Fire();
        h.Drain();

        h.Select(0, 0);
        Assert.Single(h.MarksOf(70));
        Assert.True(h.Runner.IsComplete);
    }

    [AvaloniaFact]
    public async Task AChangeNobodyCanPlaceIsReadEverywhere()
    {
        // A raise nobody attributed to a block range (what a style change looks like to the tracker) cannot be placed, so the sweep after it reads every paragraph.
        using var h = await SpellHarness.OpenAsync([SpellHarness.R("wrold"), .. Many(20)]);
        h.Drain();
        var projected = h.Runner.ParagraphsProjected;

        h.Tab.Docx.Model.Edits.Raise();
        h.Tab.NotifyFieldsRefreshed();
        h.Clock.Fire();
        h.Drain();

        Assert.True(h.Runner.ParagraphsProjected - projected >= 20);
        Assert.True(h.Runner.IsComplete);
    }

    [AvaloniaFact]
    public async Task TheCaretLeavingAndComingBackMarksTheWordAgain()
    {
        using var h = await SpellHarness.OpenAsync([SpellHarness.R("hello wrold foo")]);
        h.Drain();

        h.Select(0, 11);
        h.Replace(0, 11, 11, "x");
        await h.WaitLayoutAsync();
        h.Clock.Fire();
        h.Drain();
        Assert.Empty(h.MarksOf(0));

        // The caret leaves the word: the mark is back, and it stays when the caret returns to the very place typing left.
        h.Select(0, 0);
        Assert.Single(h.MarksOf(0));
        h.Select(0, 12);
        Assert.Single(h.MarksOf(0));
    }

    [AvaloniaFact]
    public async Task AWordMarkedNoProofByItsRunIsNeverMarked()
    {
        const string NoProof = "<w:r><w:rPr><w:noProof/></w:rPr><w:t xml:space=\"preserve\">wrold </w:t></w:r>";
        using var h = await SpellHarness.OpenAsync([NoProof + SpellHarness.R("blorp")]);

        h.Drain();

        // Only the run's own noProof is read: the word of the other run is marked and "wrold" is not.
        Assert.Equal([(6, 11)], h.MarksOf(0).Select(m => (m.Start, m.End)).ToArray());
    }

    [AvaloniaFact]
    public async Task ALanguageSetOnAWordClearsItsMarkAfterTheEditWasReconciled()
    {
        // "Haus" is German: with its language set it is a word. The text of the paragraph is the same, so only a comparison of the words notices.
        using var h = await SpellHarness.OpenAsync([SpellHarness.R("A wrold with Haus in it")]);
        h.Drain();
        Assert.Equal(2, h.MarksOf(0).Count);

        Assert.NotNull(h.Session.Apply(e => e.SetLanguage(new TextRange(h.At(0, 13), h.At(0, 17)), "de-DE"), 0));
        h.Runner.Reconcile();
        await h.WaitLayoutAsync();
        h.Clock.Fire();
        h.Drain();

        Assert.True(h.Runner.IsComplete);
        Assert.Equal([(2, 7)], h.MarksOf(0).Select(m => (m.Start, m.End)).ToArray());
    }

    [AvaloniaFact]
    public async Task ALanguageSetWhileABatchIsInFlightClearsTheMarkToo()
    {
        using var h = await SpellHarness.OpenAsync([SpellHarness.R("A wrold with Haus in it")], start: false);
        h.Start();

        // The first turn reads the paragraph and hands its words to the pool (the result waits in the queue); the language is set before it arrives.
        Assert.True(h.RunOne());
        Assert.Equal(1, h.Runner.Batches);
        Assert.NotNull(h.Session.Apply(e => e.SetLanguage(new TextRange(h.At(0, 13), h.At(0, 17)), "de-DE"), 0));
        h.Runner.Reconcile();
        await h.WaitLayoutAsync();
        h.Clock.Fire();
        h.Drain();

        Assert.True(h.Runner.IsComplete);
        Assert.Equal([(2, 7)], h.MarksOf(0).Select(m => (m.Start, m.End)).ToArray());
    }

    [AvaloniaFact]
    public async Task AStyleEditInTheBurstOfATypedKeyLeavesTheMarksOfTheOtherParagraphsDrawn()
    {
        using var h = await SpellHarness.OpenAsync([SpellHarness.R("one wrold"), SpellHarness.R("two blorp"), SpellHarness.R("three wrold")], styles: Commands.StyledDocx.StylesWithHeading2);
        h.Drain();
        Assert.Single(h.Runner.MarksForDraw(StoryRef.Body, h.P(1)));

        // A key in the first paragraph, then a style step (it changes no block), both before the pause is over, each reconciled as the view does.
        h.Replace(0, 0, 0, "x");
        h.Runner.Reconcile();
        Assert.NotNull(h.Session.Apply(e => e.SetHeadingNumbering(true, h.At(0, 1)), 0));
        h.Runner.Reconcile();
        await h.WaitLayoutAsync();
        h.Clock.Fire();
        h.Drain();

        Assert.True(h.Runner.IsComplete);
        Assert.Single(h.Runner.MarksForDraw(StoryRef.Body, h.P(1)));
        Assert.Single(h.Runner.MarksForDraw(StoryRef.Body, h.P(2)));
        Assert.Single(h.Runner.MarksForDraw(StoryRef.Body, h.P(0)));
    }

    [AvaloniaFact]
    public async Task TheNoteNamesTheLanguageInTheUiLanguage()
    {
        var saved = WriteStrings.Culture;
        try
        {
            WriteStrings.Culture = System.Globalization.CultureInfo.GetCultureInfo("de");
            using var h = await SpellHarness.OpenAsync([SpellHarness.R("bonjour tout le monde", "fr-FR"), SpellHarness.R("wrold")], view: (0, 1));

            h.Drain();

            Assert.Equal("Französisch", h.Runner.UnsupportedLanguageNote);
        }
        finally
        {
            WriteStrings.Culture = saved;
        }
    }

    [AvaloniaFact]
    public async Task AMalformedLanguageTagIsCleanedAndCutBeforeItIsShown()
    {
        var huge = "q\t\u200B" + new string('x', 10_000);
        using var h = await SpellHarness.OpenAsync([SpellHarness.R("bonjour tout le monde", huge), SpellHarness.R("wrold")], view: (0, 1));

        h.Drain();

        var note = h.Runner.UnsupportedLanguageNote;
        Assert.NotNull(note);
        Assert.True(note.Length <= LanguageNamesLimit + 1, note.Length.ToString(System.Globalization.CultureInfo.InvariantCulture));
        Assert.EndsWith("\u2026", note, StringComparison.Ordinal);
        Assert.DoesNotContain('\t', note);
        Assert.DoesNotContain('\u200B', note);
        // The attribute reading turns the tab into a space, the zero-width space is dropped, the rest is cut at the limit.
        Assert.Equal("q " + new string('x', LanguageNamesLimit - 2) + "\u2026", note);
    }

    private const int LanguageNamesLimit = Raffica.Write.Spelling.LanguageNames.MaxShown;

    [AvaloniaFact]
    public async Task AViewChangeOfADisposedRunnerQueuesNothing()
    {
        using var h = await SpellHarness.OpenAsync(Many(5));
        h.Drain();
        h.Runner.Dispose();

        h.Runner.ViewChanged();

        Assert.Equal(0, h.Queued);
    }
}
