using Avalonia.Headless.XUnit;
using Raffica.Write.Documents;
using Raffica.Write.Docx;
using Raffica.Write.Editing;
using Raffica.Write.Layout;
using Raffica.Write.Model;
using Xunit;

namespace Raffica.WriteApp.Tests.Editing;

/// <summary>The session side of a replace (milestone 4.5c): how the layout follows few and many changed paragraphs, and when a replace is refused.</summary>
public sealed class ReplaceSessionTests
{
    // A new document with that many paragraphs, each with one "ab".
    private static async Task<(EditSession Session, WriteTab Tab)> Document(WindowFixture fixture, int paragraphs)
    {
        var window = fixture.Show();
        var tab = await window.Flow.NewDocumentAsync(PaperSize.A4, CancellationToken.None);
        WindowFixture.Pump();
        Assert.NotNull(tab);
        tab.Runner.Start();
        await WindowFixture.WaitAsync(() => tab.Runner.FullModelReady || tab.Runner.IsFaulted);
        Assert.True(tab.Runner.FullModelReady);
        var session = tab.EnsureEditor();
        var caret = session.Selection!.Value;
        Assert.NotNull(session.Apply(e => e.InsertText(caret, string.Join("\n", Enumerable.Repeat("an ab here", paragraphs))), 0));
        return (session, tab);
    }

    private static List<SearchHit> Hits(EditSession session, string text = "ab")
    {
        var run = session.Editor.Search(new SearchQuery(text), SearchScope.BodyAndNotes);
        while (!run.IsDone)
        {
            run.Step(100);
        }

        return [.. run.Hits];
    }

    private static string Text(WordDocument model, int block) => ParagraphProjection.Build((Paragraph)model.Body.Blocks[block], ProjectionHost.Plain).Text;

    [AvaloniaFact]
    public async Task FewChangedParagraphsAreLaidOutOneByOneAndManyStartTheLayoutOver()
    {
        using var fixture = new WindowFixture();
        var few = EditSession.BatchRestartThreshold;
        var (session, tab) = await Document(fixture, few + 1);
        var layout = tab.Runner.PageLayout;

        var edits = layout.Stats.Edits;
        var result = session.ReplaceAll(Hits(session).Take(few).ToList(), "cd", 0);
        Assert.Equal(few, result!.Replaced);
        Assert.Equal(few, layout.Stats.Edits - edits);

        Assert.NotNull(session.Apply(e => e.History.Undo(), 0));
        edits = layout.Stats.Edits;
        var restarts = layout.Stats.Restarts;
        result = session.ReplaceAll(Hits(session), "cd", 0);
        Assert.Equal(few + 1, result!.Replaced);
        Assert.Equal(1, layout.Stats.Edits - edits);
        Assert.Equal(1, layout.Stats.Restarts - restarts);
        Assert.Equal("an cd here", Text(tab.Docx.Model, few));

        // Undo and redo go the same way.
        foreach (var redo in new[] { false, true })
        {
            edits = layout.Stats.Edits;
            restarts = layout.Stats.Restarts;
            Assert.NotNull(session.Apply(e => redo ? e.History.Redo() : e.History.Undo(), 0));
            Assert.Equal(1, layout.Stats.Edits - edits);
            Assert.Equal(1, layout.Stats.Restarts - restarts);
        }

        Assert.True(tab.IsDirty);
    }

    [AvaloniaFact]
    public async Task AReplaceMovesTheCaretBehindTheNewTextAndAStaleHitDoesNoHarm()
    {
        using var fixture = new WindowFixture();
        var (session, tab) = await Document(fixture, 3);
        var hits = Hits(session);

        var replaced = session.Replace(hits[1], "xyz", 0);

        Assert.NotNull(replaced);
        Assert.Equal(replaced.Caret, session.Caret);
        Assert.Equal(6, session.Caret!.Value.Offset);
        var changes = 0;
        session.Changed += () => changes++;
        Assert.Null(session.Replace(hits[0], "no", 0));
        var all = session.ReplaceAll(hits, "no", 0);
        Assert.Equal((0, 3), (all!.Replaced, all.Skipped));
        Assert.Null(all.Result);
        Assert.Equal(0, changes);
        Assert.True(session.CanEdit);
        Assert.Equal("an ab here", Text(tab.Docx.Model, 0));
    }

    [AvaloniaFact]
    public async Task AReplaceIsRefusedAndNotQueuedWhileASaveRuns()
    {
        using var fixture = new WindowFixture();
        var (session, tab) = await Document(fixture, 2);
        var hits = Hits(session);

        using (session.BeginSave())
        {
            Assert.Null(session.Replace(hits[0], "cd", 0));
            Assert.Null(session.ReplaceAll(hits, "cd", 0));
            Assert.Equal(0, session.PendingCount);
        }

        Assert.Equal("an ab here", Text(tab.Docx.Model, 0));
        Assert.Equal(2, session.ReplaceAll(hits, "cd", 0)!.Replaced);
    }

    // A change of a note the layout does not show starts it over, each time: more than one change of a note (or of a paragraph that ends a section) starts it over once instead.
    [AvaloniaTheory]
    [InlineData("notes")]
    [InlineData("sections")]
    public async Task SeveralChangesThatWouldEachStartTheLayoutOverStartItOverOnce(string kind)
    {
        using var fixture = new WindowFixture();
        var (session, tab) = await Document(fixture, 4);
        var model = tab.Docx.Model;
        // The later paragraph first: a split before a paragraph may move the ones behind it.
        foreach (var i in new[] { 3, 1 })
        {
            var paragraph = (Paragraph)model.Body.Blocks[i];
            var end = new TextPosition(StoryRef.Body, paragraph, "an ab here".Length);
            var middle = new TextPosition(StoryRef.Body, paragraph, "an ab".Length);
            if (kind == "notes")
            {
                var note = session.Apply(e => e.InsertNote(end, NoteType.Footnote), 0)!;
                Assert.NotNull(session.Apply(e => e.InsertText(new TextRange(note.Caret, note.Caret), "ab"), 0));
            }
            else
            {
                Assert.NotNull(session.Apply(e => e.InsertSectionBreak(middle, SectionBreakKind.NextPage), 0));
            }
        }

        var hits = kind == "notes"
            ? Hits(session).Where(h => h.Story.Kind == StoryKind.Note).ToList()
            : Hits(session).Where(h => h.Paragraph.SectionBreak is not null).ToList();
        Assert.Equal(2, hits.Count);
        var layout = tab.Runner.PageLayout;
        var edits = layout.Stats.Edits;
        var restarts = layout.Stats.Restarts;

        Assert.Equal(2, session.ReplaceAll(hits, "cd", 0)!.Replaced);

        Assert.Equal((1, 1), (layout.Stats.Edits - edits, layout.Stats.Restarts - restarts));
        edits = layout.Stats.Edits;
        Assert.NotNull(session.Apply(e => e.History.Undo(), 0));
        Assert.Equal(1, layout.Stats.Edits - edits);
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AReplaceThatFailsHalfWayFaultsTheSession(bool all)
    {
        using var fixture = new WindowFixture();
        var (session, tab) = await Document(fixture, 3);
        var hits = Hits(session);
        var changes = 0;
        var dropped = new List<EditBlockedReason>();
        session.Changed += () => changes++;
        session.InputDropped += dropped.Add;
        var revision = tab.Docx.Model.Edits.Revision;

        // The first paragraph is rewritten, then the operation fails: the model has changed and no edit was raised.
        session.Editor.AfterParagraphRewritten = () => throw new InvalidOperationException("test");
        if (all)
        {
            Assert.Null(session.ReplaceAll(hits, "cd", 0));
        }
        else
        {
            Assert.Null(session.Replace(hits[0], "cd", 0));
        }

        Assert.Equal("an cd here", Text(tab.Docx.Model, 0));
        Assert.Equal(revision, tab.Docx.Model.Edits.Revision);
        Assert.Equal(EditBlockedReason.Faulted, session.BlockedReason);
        Assert.True(tab.Runner.IsFaulted);
        Assert.True(tab.Runner.FaultedByEdit);
        Assert.Equal(1, changes);
        Assert.Equal([EditBlockedReason.Faulted], dropped);
        Assert.Null(session.ReplaceAll(hits, "cd", 0));
    }

    // The one exception that faults nothing: the editor's refusal of a stale position, thrown before any change (here thrown by the seam to stand for it).
    [AvaloniaFact]
    public async Task AStalePositionRefusalDoesNotFaultTheSession()
    {
        using var fixture = new WindowFixture();
        var (session, tab) = await Document(fixture, 1);
        var hits = Hits(session);
        var changes = 0;
        session.Changed += () => changes++;
        session.Editor.AfterParagraphRewritten = () => throw new StalePositionException("test");

        Assert.Null(session.Replace(hits[0], "cd", 0));
        Assert.Null(session.ReplaceAll(hits, "cd", 0));

        Assert.True(session.CanEdit);
        Assert.False(tab.Runner.IsFaulted);
        Assert.Equal(0, changes);
    }

    [AvaloniaFact]
    public async Task AFaultedSessionReplacesNothing()
    {
        using var fixture = new WindowFixture();
        var (session, tab) = await Document(fixture, 1);
        var hits = Hits(session);
        tab.Runner.FailEdit(new InvalidOperationException("test"));

        Assert.Null(session.Replace(hits[0], "cd", 0));
        Assert.Null(session.ReplaceAll(hits, "cd", 0));
        Assert.Equal("an ab here", Text(tab.Docx.Model, 0));
    }
}
