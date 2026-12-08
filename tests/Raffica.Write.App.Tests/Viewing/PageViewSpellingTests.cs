using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Raffica.Write.Editing;
using Raffica.Write.Layout;
using Raffica.Write.Model;
using Raffica.Write.Spelling;
using Raffica.WriteApp.Tests.Spelling;
using Xunit;

namespace Raffica.WriteApp.Tests.Viewing;

/// <summary>
/// The marks of the spell check (milestone 4.6c, Task 7): a wavy line in the danger colour under each marked word of the pages in view, drawn by the overlay and never part of a laid out page, from boxes that are worked out once for a state
/// of the layout and the marks, so a frame and a pointer move read nothing from the model.
/// </summary>
public sealed class PageViewSpellingTests
{
    // Pixels that are clearly red on white: what a mark in the danger colour leaves, however the edge is smoothed.
    private static int Reddish(FrameShot shot)
    {
        var count = 0;
        for (var y = 0; y < shot.Height; y++)
        {
            for (var x = 0; x < shot.Width; x++)
            {
                var c = shot.At(x, y);
                int r = (int)((c >> 16) & 0xFF), g = (int)((c >> 8) & 0xFF), b = (int)(c & 0xFF);
                if (r > g + 70 && r > b + 60 && r > 120)
                {
                    count++;
                }
            }
        }

        return count;
    }

    private static string[] ThreePages() =>
    [
        SpellView.R("Near the top wrold is wrong"),
        SpellView.R("Middle page blorp is wrong"),
        SpellView.R("Far away wrold is wrong"),
    ];

    [AvaloniaFact]
    public async Task MarksAreDrawnForThePagesInViewOnly()
    {
        using var v = await SpellView.OpenAsync(ThreePages(), pages: true);
        var shot = v.H.Capture();
        Assert.True(Reddish(shot) > 8, "the first page shows a wavy line under its word");

        // Only the pages in view had their boxes worked out; the far page waits until it is scrolled to. The pages the draws touched count, not how many draws it took: every result the sweep applied while the
        // window was drawn made the boxes stale once (a cold process draws more often than a warm one, so a cumulative count of passes depends on the machine's speed).
        Assert.True(v.View.SpellBoxesKnownFor(0), "the page in view has its boxes");
        Assert.False(v.View.SpellBoxesKnownFor(2), "the far page waits");
        Assert.True(v.View.SpellLinesDrawn >= 1);

        // The check is complete, so another draw finds the boxes kept and works nothing out.
        var passes = v.View.SpellBoxPasses;
        _ = v.H.Capture();
        Assert.Equal(passes, v.View.SpellBoxPasses);

        v.View.ScrollToPage(2);
        ViewHarness.Pump();
        _ = v.H.Capture();
        Assert.True(v.View.SpellBoxesKnownFor(2), "scrolled to, the far page has its boxes");
        Assert.True(v.View.SpellBoxPasses > passes);
        Assert.True(v.View.SpellLinesDrawn >= 1);
    }

    [AvaloniaFact]
    public async Task TheMarkIsInTheOverlayAndNotInALaidOutPage()
    {
        using var v = await SpellView.OpenAsync(ThreePages(), pages: true);
        var layout = v.H.Tab.Runner.PageLayout;
        var before = layout.Page(0);
        var revision = layout.Revision;
        var itemsBefore = before.Items.Count;

        _ = v.H.Capture();
        Assert.True(v.View.SpellLinesDrawn >= 1);

        // The page the layout made is the very object it made before the marks were drawn: nothing was added to it, so print and export, which lay out the same pages, see no mark.
        Assert.Same(before, layout.Page(0));
        Assert.Equal(revision, layout.Revision);
        Assert.Equal(itemsBefore, layout.Page(0).Items.Count);

        // A document with no misspelled word has the same page items as one with marks.
        using var clean = await SpellView.OpenAsync([SpellView.R("Near the top world is right"), SpellView.R("Middle page blurb is right"), SpellView.R("Far away world is right")], pages: true);
        _ = clean.H.Capture();
        Assert.Equal(0, clean.View.SpellLinesDrawn);
        Assert.Equal(clean.H.Tab.Runner.PageLayout.Page(0).Items.Count, itemsBefore);
    }

    [AvaloniaFact]
    public async Task AFrameAndAPointerMoveReadNoModel()
    {
        using var v = await SpellView.OpenAsync(ThreePages(), pages: true);
        _ = v.H.Capture();
        var (passes, lookups, moves) = (v.View.SpellBoxPasses, v.View.SpellMarkLookups, v.H.Tab.Docx.Model.Edits.Moves);
        var parsed = v.Runner.ParagraphsProjected;
        var rendered = v.View.OverlayRenderCount;

        for (var i = 0; i < 20; i++)
        {
            v.H.Window.MouseMove(new Avalonia.Point(100 + (i * 7), 150 + (i * 3)));
            ViewHarness.Pump();
        }

        _ = v.H.Capture();
        _ = v.H.Capture();
        Assert.Equal(passes, v.View.SpellBoxPasses);
        Assert.Equal(lookups, v.View.SpellMarkLookups);
        Assert.Equal(moves, v.H.Tab.Docx.Model.Edits.Moves);
        Assert.Equal(parsed, v.Runner.ParagraphsProjected);
        Assert.True(v.View.OverlayRenderCount >= rendered);
        Assert.True(v.View.SpellLinesDrawn >= 1);
    }

    [AvaloniaFact]
    public async Task TypingReadsOnlyTheEditedParagraphAndTheRenderPassReadsNothing()
    {
        var paragraphs = Enumerable.Range(0, 30).Select(i => SpellView.R($"Line {i} has a wrold in it")).ToArray();
        using var v = await SpellView.OpenAsync(paragraphs, width: 900, height: 2000);
        _ = v.H.Capture();
        Assert.True(v.View.SpellLinesDrawn >= 20, $"many marks are in view ({v.View.SpellLinesDrawn})");
        v.Place(0, v.TextOf(0).Length);
        v.View.Focus();
        _ = v.H.Capture();
        var (projected, lookups, inRender) = (v.Runner.ParagraphsProjected, v.View.SpellMarkLookups, v.Runner.ProjectionsInRenderPass);
        const int keys = 6;
        for (var i = 0; i < keys; i++)
        {
            v.H.Window.KeyTextInput("x");
            ViewHarness.Pump();
            _ = v.H.Capture();
        }

        Assert.EndsWith("xxxxxx", v.TextOf(0), StringComparison.Ordinal);
        Assert.InRange(v.Runner.ParagraphsProjected - projected, 0, keys * 2);
        Assert.InRange(v.View.SpellMarkLookups - lookups, 0, keys * 2);
        Assert.Equal(inRender, v.Runner.ProjectionsInRenderPass);
        Assert.Equal(0, v.Runner.ProjectionsInRenderPass);

        // The marks of the other paragraphs stayed through the typing, at their own places.
        Assert.True(v.View.SpellLinesDrawn >= 20, $"the other marks are still drawn ({v.View.SpellLinesDrawn})");
    }

    // Paragraph i is "Alpha. wrold": a note is inserted behind the period of paragraphs 1 to count, so the word that is marked stands after the number of its note.
    private static async Task<SpellView> NotedAsync(int count)
    {
        var v = await SpellView.OpenAsync([.. Enumerable.Range(0, count + 1).Select(_ => SpellView.R("Alpha. wrold"))]);
        await v.H.LayOutEverythingAsync();
        var session = v.H.Tab.EnsureEditor();
        for (var i = 1; i <= count; i++)
        {
            var at = v.At(i, 6);
            Assert.NotNull(session.Apply(e => e.InsertNote(at, NoteType.Footnote), 0));
        }

        await v.WaitCompleteAsync();
        return v;
    }

    // Every mark that is shown stands on the word it was found for; with all = true each paragraph shows its one.
    private static void AssertMarksOnTheirWords(SpellView v, bool all)
    {
        var count = v.H.Tab.Docx.Model.Body.Blocks.Count;
        for (var i = 0; i < count; i++)
        {
            var text = v.TextOf(i);
            var marks = v.Runner.MarksForDraw(StoryRef.Body, v.P(i));
            Assert.All(marks, m => Assert.Equal("wrold", text[m.Start..m.End]));
            if (all)
            {
                Assert.Single(marks);
            }
        }
    }

    [AvaloniaFact]
    public async Task AFootnoteInsertedBeforeNoteNineMakesItNoteTenAndTheMarksFollow()
    {
        using var v = await NotedAsync(9);
        AssertMarksOnTheirWords(v, all: true);
        Assert.Equal("Alpha.9 wrold", v.TextOf(9));

        var session = v.H.Tab.EnsureEditor();
        Assert.NotNull(session.Apply(e => e.InsertNote(v.At(0, 6), NoteType.Footnote), 0));
        _ = v.H.Capture();
        Assert.Equal("Alpha.10 wrold", v.TextOf(9));
        AssertMarksOnTheirWords(v, all: false);

        await v.WaitCompleteAsync();
        _ = v.H.Capture();
        AssertMarksOnTheirWords(v, all: true);

        // Undo and redo renumber again; the marks are never at the old offsets and come back.
        Assert.NotNull(v.View.ApplyOperation(e => e.History.Undo()));
        Assert.Equal("Alpha.9 wrold", v.TextOf(9));
        AssertMarksOnTheirWords(v, all: false);
        await v.WaitCompleteAsync();
        AssertMarksOnTheirWords(v, all: true);
        Assert.NotNull(v.View.ApplyOperation(e => e.History.Redo()));
        Assert.Equal("Alpha.10 wrold", v.TextOf(9));
        AssertMarksOnTheirWords(v, all: false);
        await v.WaitCompleteAsync();
        AssertMarksOnTheirWords(v, all: true);
    }

    [AvaloniaFact]
    public async Task ANoteNinetyNineBecomesOneHundredAndTheMarksFollow()
    {
        using var v = await NotedAsync(99);
        AssertMarksOnTheirWords(v, all: true);
        Assert.Equal("Alpha.99 wrold", v.TextOf(99));

        var session = v.H.Tab.EnsureEditor();
        Assert.NotNull(session.Apply(e => e.InsertNote(v.At(0, 6), NoteType.Footnote), 0));
        await v.H.LayOutEverythingAsync();
        Assert.Equal("Alpha.100 wrold", v.TextOf(99));
        AssertMarksOnTheirWords(v, all: false);
        await v.WaitCompleteAsync();
        AssertMarksOnTheirWords(v, all: true);
    }

    [AvaloniaFact]
    public async Task DeletingANoteRenumbersTheLaterOnesAndTheMarksFollow()
    {
        using var v = await NotedAsync(10);
        Assert.Equal("Alpha.10 wrold", v.TextOf(10));
        AssertMarksOnTheirWords(v, all: true);

        // The first reference goes with its note: the tenth becomes the ninth.
        var session = v.H.Tab.EnsureEditor();
        Assert.NotNull(session.Apply(e => e.InsertText(new TextRange(v.At(1, 6), v.At(1, 7)), string.Empty), 0));
        Assert.Equal("Alpha.9 wrold", v.TextOf(10));
        AssertMarksOnTheirWords(v, all: false);
        await v.WaitCompleteAsync();
        AssertMarksOnTheirWords(v, all: true);

        Assert.NotNull(v.View.ApplyOperation(e => e.History.Undo()));
        Assert.Equal("Alpha.10 wrold", v.TextOf(10));
        AssertMarksOnTheirWords(v, all: false);
        await v.WaitCompleteAsync();
        AssertMarksOnTheirWords(v, all: true);
        Assert.NotNull(v.View.ApplyOperation(e => e.History.Redo()));
        Assert.Equal("Alpha.9 wrold", v.TextOf(10));
        AssertMarksOnTheirWords(v, all: false);
        await v.WaitCompleteAsync();
        AssertMarksOnTheirWords(v, all: true);
    }

    [AvaloniaFact]
    public async Task AnEditNobodyCanPlaceHidesTheMarksAndTheCheckBringsThemBack()
    {
        using var v = await SpellView.OpenAsync(ThreePages(), pages: true);
        _ = v.H.Capture();
        Assert.True(v.View.SpellLinesDrawn >= 1);
        Assert.Single(v.Runner.MarksForDraw(StoryRef.Body, v.P(1)));

        // A note added in the first paragraph renumbers notes everywhere: the runner cannot place the edit, so no mark is drawn until the check has been through the document.
        var session = v.H.Tab.EnsureEditor();
        Assert.NotNull(session.Apply(e => e.InsertNote(v.At(0, 3), NoteType.Footnote), 0));
        _ = v.H.Capture();
        Assert.Empty(v.Runner.MarksForDraw(StoryRef.Body, v.P(1)));
        Assert.Equal(0, v.View.SpellLinesDrawn);
        await v.WaitCompleteAsync();
        _ = v.H.Capture();
        Assert.Single(v.Runner.MarksForDraw(StoryRef.Body, v.P(1)));
        Assert.True(v.View.SpellLinesDrawn >= 1);
        Assert.Equal(0, v.Runner.ProjectionsInRenderPass);
    }

    [AvaloniaFact]
    public async Task AnEditOfANoteTextHidesNoMarkOfTheBody()
    {
        using var v = await NotedAsync(2);
        var session = v.H.Tab.EnsureEditor();
        _ = v.H.Capture();
        var before = v.View.SpellLinesDrawn;
        Assert.True(before >= 2);

        var note = v.H.Tab.Docx.Model.Footnotes!.Notes.Last(n => n.Content.Blocks.OfType<Paragraph>().Any());
        var paragraph = note.Content.Blocks.OfType<Paragraph>().First();
        var caret = new TextPosition(new StoryRef(StoryKind.Note, note.Id.ToString(System.Globalization.CultureInfo.InvariantCulture)), paragraph, 0);
        Assert.NotNull(session.Apply(e => e.InsertText(new TextRange(caret, caret), "Q"), 0));
        _ = v.H.Capture();
        Assert.Equal(before, v.View.SpellLinesDrawn);
    }

    [AvaloniaFact]
    public async Task ADrawOfTheSameBoxesMakesNoNewWaveGeometry()
    {
        using var v = await SpellView.OpenAsync(ThreePages(), pages: true);
        _ = v.H.Capture();
        var built = v.View.SpellWavesBuilt;
        Assert.True(built >= 1);
        for (var i = 0; i < 3; i++)
        {
            v.View.InvalidateOverlayForTest();
            _ = v.H.Capture();
        }

        Assert.Equal(built, v.View.SpellWavesBuilt);
        Assert.True(v.View.SpellLinesDrawn >= 1);
    }

    [AvaloniaFact]
    public async Task AWordThatChangesIsMarkedOrClearedWithoutAFreshPassOverTheWholeDocument()
    {
        using var v = await SpellView.OpenAsync(ThreePages(), pages: true);
        _ = v.H.Capture();
        var wordStart = v.TextOf(0).IndexOf("wrold", StringComparison.Ordinal);
        var session = v.H.Tab.EnsureEditor();
        Assert.NotNull(session.Apply(e => e.InsertText(new TextRange(v.At(0, wordStart), v.At(0, wordStart + 5)), "world"), 0));
        await v.WaitCompleteAsync();
        _ = v.H.Capture();
        Assert.Empty(v.Runner.MarksOf(StoryRef.Body, v.P(0)));
        Assert.Equal(0, v.View.SpellLinesDrawn);
    }

    [AvaloniaFact]
    public async Task SetLanguageChangesTheMarksOfTheSelection()
    {
        using var v = await SpellView.OpenAsync([SpellView.R("A wrold with Haus in it")]);
        var marks = v.Runner.MarksOf(StoryRef.Body, v.P(0));
        Assert.Equal(2, marks.Count);
        Assert.Contains(marks, m => m.Dictionary == Raffica.Write.Proofing.SpellDictionaryId.EnglishUs);

        // "Haus" is German: with its language set it is a word, the English one is marked still.
        var text = v.TextOf(0);
        var haus = text.IndexOf("Haus", StringComparison.Ordinal);
        v.Place(0, haus, haus + 4);
        Assert.True(v.View.SetSpellLanguage("de-DE"));

        // The caret leaves the word, so the answer is the runner's and not the hiding of the word at the caret.
        v.Place(0, 0);
        await v.WaitCompleteAsync();
        Assert.Single(v.Runner.MarksOf(StoryRef.Body, v.P(0)));
        var after = v.Runner.MarksOf(StoryRef.Body, v.P(0));
        Assert.Single(after);
        Assert.True(after[0].Start < haus);

        // A tag that is none of the three changes nothing and a payload that is not a string is refused.
        Assert.False(v.View.SetSpellLanguage("fr-FR"));
        Assert.False(v.View.SetSpellLanguage(null));
        Assert.False(v.View.SetSpellLanguage(7));
    }

    [AvaloniaFact]
    public void TheMarkIsReadOnWhiteInTheLightAndTheDarkTheme()
    {
        // The pages are white in both themes, so the line takes the danger brush of the light theme in both: it contrasts with white far above the 3:1 a graphic needs.
        var ink = ((ISolidColorBrush)SpellSquiggle.BrushFor(new Avalonia.Controls.Border())).Color;
        static double Channel(byte c)
        {
            var s = c / 255.0;
            return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        }

        var luminance = (0.2126 * Channel(ink.R)) + (0.7152 * Channel(ink.G)) + (0.0722 * Channel(ink.B));
        var ratio = 1.05 / (luminance + 0.05);
        Assert.True(ratio >= 4.5, $"contrast {ratio:0.00}:1 on white");
    }
}
