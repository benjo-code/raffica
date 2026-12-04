using Avalonia.Headless.XUnit;
using Raffica.Write.Documents;
using Raffica.Write.Editing;
using Raffica.Write.Model;
using Raffica.WriteApp.Tests.Panes;
using Xunit;

namespace Raffica.WriteApp.Tests.Editing;

/// <summary>The session side of accepting and rejecting revisions (milestone 4.6a): a result that removes a block and its undo, which replaces nothing, are brought into the layout.</summary>
public sealed class RevisionSessionTests
{
    private const string Mark = "w:id=\"1\" w:author=\"Ann\" w:date=\"2026-03-02T09:00:00Z\"";

    [AvaloniaFact]
    public async Task AcceptingAllThatRemovesATableAndItsUndoAndRedoReachTheLayout()
    {
        using var fixture = new WindowFixture();
        var body = "<w:p><w:r><w:t>Before the table.</w:t></w:r></w:p>"
            + $"<w:tbl><w:tblPr/><w:tblGrid><w:gridCol w:w=\"2400\"/></w:tblGrid><w:tr><w:trPr><w:del {Mark}/></w:trPr><w:tc><w:tcPr><w:tcW w:w=\"2400\" w:type=\"dxa\"/></w:tcPr>"
            + $"<w:p><w:pPr><w:rPr><w:del {Mark}/></w:rPr></w:pPr><w:del {Mark}><w:r><w:delText>gone</w:delText></w:r></w:del></w:p></w:tc></w:tr></w:tbl>"
            + "<w:p><w:r><w:t>After the table.</w:t></w:r></w:p>";
        var path = OutlinePaneTests.WriteDocx(fixture.Folder, "table-revision.docx", body);
        var window = fixture.Show();
        var tab = Assert.IsType<Opened>(await window.Flow.OpenAsync(path)).Tab;
        tab.Runner.LeaseWaitTimeout = TimeSpan.FromSeconds(60);
        tab.Runner.Start();
        await WindowFixture.WaitAsync(() => tab.Runner.FullModelReady || tab.Runner.IsFaulted);
        Assert.True(tab.Runner.FullModelReady);
        var session = tab.EnsureEditor();
        var blocks = tab.Docx.Model.Body.Blocks;
        Assert.Equal(3, blocks.Count);

        Assert.NotNull(session.Apply(e => e.ResolveRevisions(RevisionAction.Accept, new RevisionSelector.All()), 0));
        Assert.Equal(2, blocks.Count);
        Assert.NotNull(session.Apply(e => e.History.Undo(), 0));
        Assert.Equal(3, blocks.Count);
        Assert.NotNull(session.Apply(e => e.History.Redo(), 0));
        Assert.Equal(2, blocks.Count);
        Assert.False(tab.Runner.IsFaulted);
    }
}
