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
