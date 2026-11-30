using Avalonia.Headless.XUnit;
using Raffica.Write.Documents;
using Raffica.Write.Docx;
using Raffica.Write.Editing;
using Raffica.Write.Layout;
using Raffica.Write.Model;
using Raffica.Write.Viewing;
using Raffica.WriteApp.Tests.Viewing;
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

    // What a field refresh does after an edit, by hand: it changes the number of blocks above the changed paragraphs (and, with addBehind, puts as many behind them), tells the layout and rides on the newest step.
    private static void RefreshBlocks(EditSession session, WriteTab tab, bool addBehind)
    {
        var model = tab.Docx.Model;
        var blocks = model.Body.Blocks;
        var changes = new List<BlockChange>();
        using (tab.Runner.PauseForEdit())
        {
            var gone = blocks.Take(3).Select(b => b.Clone()).ToList();
            for (var i = 0; i < 3; i++)
            {
                blocks.RemoveAt(0);
            }

            changes.Add(new BlockChange(StoryRef.Body, blocks, 0, 3, 0, gone));
            if (addBehind)
            {
                for (var i = 0; i < 3; i++)
                {
                    var run = new Run();
                    run.Content.Add(new TextContent("added behind"));
                    var paragraph = new Paragraph();
                    paragraph.Inlines.Add(run);
                    blocks.Add(paragraph);
                }

                changes.Add(new BlockChange(StoryRef.Body, blocks, blocks.Count - 3, 0, 3, []));
            }

            model.Edits.RaiseDerived();
            model.Edits.AttributeDerived(changes);
            foreach (var change in changes)
            {
                tab.Runner.PageLayout.ApplyEdit(change, 0);
            }
        }

        Assert.Equal(AttachOutcome.Attached, session.Editor.History.AttachDerived(new DerivedRecord(changes)));
    }

    private static async Task AssertEqualToAFreshLayout(WriteTab tab)
    {
        var layout = tab.Runner.PageLayout;
        await layout.LayOutRestAsync(null, CancellationToken.None);
        var fresh = DocumentLayout.Create(tab.Docx.Model, tab.Fonts, new LayoutOptions(LayoutMode.Pages, LayoutRunner.FlowTextWidth, tab.Images.Read));
        await fresh.LayOutRestAsync(null, CancellationToken.None);
        FormattingSessionTests.AssertSameAsFresh(fresh, layout);
    }

    // The block changes of a redo have the indices the document had before the records are replayed (EditResult.DerivedChanges): nothing may be read at them afterwards.
    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ARedoWithARefreshThatMovesTheChangedParagraphsFollowsIt(bool addBehind)
    {
        using var fixture = new WindowFixture();
        var (session, tab) = await Document(fixture, 6);
        var blocks = tab.Docx.Model.Body.Blocks;
        var changed = Hits(session).Where(h => ReferenceEquals(h.Paragraph, blocks[^1]) || ReferenceEquals(h.Paragraph, blocks[^2])).ToList();
        Assert.Equal(2, session.ReplaceAll(changed, "much longer words", 0)!.Replaced);
        RefreshBlocks(session, tab, addBehind);
        var layout = tab.Runner.PageLayout;
        var applied = new List<int>();

        foreach (var redo in new[] { false, true, false, true })
        {
            var edits = layout.Stats.Edits;
            var result = session.Apply(e => redo ? e.History.Redo() : e.History.Undo(), 0);

            Assert.NotNull(result);
            Assert.True(session.CanEdit);
            Assert.Equal(redo ? !addBehind ? 3 : 6 : 6, blocks.Count);
            applied.Add(layout.Stats.Edits - edits);
            await AssertEqualToAFreshLayout(tab);
        }

        // Such a result starts the layout over, once.
        Assert.Equal([1, 1, 1, 1], applied);
    }

    // The same for the field refresh that follows: it is told to look at everything, not at the blocks at the old indices.
    [AvaloniaFact]
    public async Task ARedoWithARefreshTellsTheNextRefreshToLookAtEverything()
    {
        using var h = await FieldHarness.OpenAsync();
        var session = h.Tab.EnsureEditor();
        session.ActiveMode = LayoutMode.Flow;
        h.Tab.Runner.EnsureFlow();
        await ViewHarness.WaitAsync(() => h.Tab.Runner.FlowLayout is not null, 30000);
        var blocks = h.Tab.Docx.Model.Body.Blocks;
        var hit = Hits(session, "e").Last(found => found.Replaceable && found.Story == StoryRef.Body);
        Assert.NotNull(session.Replace(hit, "E", 0));
        var runner = h.Tab.EnsureFields();
        var seen = new List<IReadOnlyList<BlockChange>?>();
        runner.Refresher = (_, _, _, touched) =>
        {
            seen.Add(touched);
            return new FieldRefreshResult([], null, 0, 0, true);
        };

        // A record of one block more above everything.
        var added = new Paragraph();
        BlockChange change;
        using (h.Tab.Runner.PauseForEdit())
        {
            blocks.Insert(0, added);
            change = new BlockChange(StoryRef.Body, blocks, 0, 0, 1, []);
            h.Tab.Docx.Model.Edits.RaiseDerived();
            h.Tab.Docx.Model.Edits.AttributeDerived([change]);
            session.ActiveLayout?.ApplyEdit(change, 0);
        }

        Assert.Equal(AttachOutcome.Attached, session.Editor.History.AttachDerived(new DerivedRecord([change])));
        await h.FireUntilIdleAsync();
        foreach (var redo in new[] { false, true })
        {
            seen.Clear();
            Assert.NotNull(session.Apply(e => redo ? e.History.Redo() : e.History.Undo(), 0));

            await h.FireAsync();

            Assert.NotEmpty(seen);
            Assert.Null(seen[0]);
        }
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
