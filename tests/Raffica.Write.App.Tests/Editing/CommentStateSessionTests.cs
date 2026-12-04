using Avalonia.Headless.XUnit;
using Raffica.Write.Documents;
using Raffica.Write.Docx;
using Raffica.Write.Editing;
using Raffica.Write.Model;
using Raffica.WriteApp.Tests.Panes;
using Xunit;

namespace Raffica.WriteApp.Tests.Editing;

/// <summary>
/// A comment's state (resolved or open) changes no block, so its result has no block change: the session must still treat it as a change of the document (milestone 4.6b, the fix after Task 9). The tab is dirty, the session and
/// the tab say so once, undo and redo do the same, the revision and the moves rise (the views key on them), and a save writes the state.
/// </summary>
public sealed class CommentStateSessionTests
{
    private static async Task<(WriteWindow Window, WriteTab Tab, EditSession Session)> OpenAsync(WindowFixture fixture)
    {
        var path = CommentsPaneTests.WriteWithComments(
            fixture.Folder,
            "doc.docx",
            [CommentsPaneTests.CommentXml(1, "look here")],
            CommentsPaneTests.Marked(1, "alpha ", "beta", " gamma"),
            "<w:r><w:t>second paragraph</w:t></w:r>");
        var window = fixture.Show();
        var tab = Assert.IsType<Opened>(await window.Flow.OpenAsync(path)).Tab;
        tab.Runner.LeaseWaitTimeout = TimeSpan.FromSeconds(60);
        tab.Runner.Start();
        await WindowFixture.WaitAsync(() => tab.Runner.FullModelReady || tab.Runner.IsFaulted);
        Assert.True(tab.Runner.FullModelReady);
        await WindowFixture.WaitAsync(() => window.ActiveView is { IsLayoutComplete: true });
        var session = tab.EnsureEditor();
        _ = session.Selection;
        return (window, tab, session);
    }

    private static Comment Root(WriteTab tab) => tab.Docx.Model.Comments!.Comments.Single();

    [AvaloniaFact]
    public async Task ResolvingMakesTheTabDirtyAndTellsTheSessionAndTheTabOnceAndUndoAndRedoDoTheSame()
    {
        using var fixture = new WindowFixture();
        var (_, tab, session) = await OpenAsync(fixture);
        var edits = tab.Docx.Model.Edits;
        Assert.False(tab.IsDirty);
        var changed = 0;
        var edited = 0;
        session.Changed += () => changed++;
        tab.ModelEdited += () => edited++;
        var id = Root(tab).Id;

        var moves = edits.Moves;
        var revision = edits.Revision;
        var result = session.Apply(e => e.SetCommentResolved(id, true), 0);
        Assert.NotNull(result);
        Assert.True(Root(tab).Done);
        Assert.True(edits.Revision > revision);
        Assert.True(edits.Moves > moves);
        Assert.True(tab.IsDirty);
        Assert.Equal(1, changed);
        Assert.Equal(1, edited);

        moves = edits.Moves;
        Assert.NotNull(session.Apply(e => e.History.Undo(), 0));
        Assert.False(Root(tab).Done);
        Assert.True(edits.Moves > moves);
        Assert.False(tab.IsDirty);
        Assert.Equal(2, changed);
        Assert.Equal(2, edited);

        moves = edits.Moves;
        Assert.NotNull(session.Apply(e => e.History.Redo(), 0));
        Assert.True(Root(tab).Done);
        Assert.True(edits.Moves > moves);
        Assert.True(tab.IsDirty);
        Assert.Equal(3, changed);
        Assert.Equal(3, edited);
    }

    [AvaloniaFact]
    public async Task ReopeningAndItsUndoAreChangesToo()
    {
        using var fixture = new WindowFixture();
        var (_, tab, session) = await OpenAsync(fixture);
        var id = Root(tab).Id;
        Assert.NotNull(session.Apply(e => e.SetCommentResolved(id, true), 0));
        var changed = 0;
        session.Changed += () => changed++;

        Assert.NotNull(session.Apply(e => e.SetCommentResolved(id, false), 0));
        Assert.False(Root(tab).Done);
        Assert.Equal(1, changed);

        Assert.NotNull(session.Apply(e => e.History.Undo(), 0));
        Assert.True(Root(tab).Done);
        Assert.Equal(2, changed);
    }

    [AvaloniaFact]
    public async Task ASaveAfterResolvingWritesTheResolvedStateAndAnUndoneOneWritesTheOpenState()
    {
        using var fixture = new WindowFixture();
        var (_, tab, session) = await OpenAsync(fixture);
        var id = Root(tab).Id;
        Assert.NotNull(session.Apply(e => e.SetCommentResolved(id, true), 0));

        var resolved = Path.Combine(fixture.Folder, "resolved.docx");
        await tab.Docx.SaveAsync(resolved);
        using (var reopened = DocxFile.Open(resolved))
        {
            Assert.True(reopened.Model.Comments!.Comments.Single().Done);
        }

        Assert.NotNull(session.Apply(e => e.History.Undo(), 0));
        var open = Path.Combine(fixture.Folder, "open.docx");
        await tab.Docx.SaveAsync(open);
        using var again = DocxFile.Open(open);
        Assert.False(again.Model.Comments!.Comments.Single().Done);
    }
}
