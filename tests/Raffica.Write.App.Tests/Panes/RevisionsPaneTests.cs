using System.Globalization;
using System.Text;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Raffica.Shell.Frame;
using Raffica.Write;
using Raffica.Write.Commands;
using Raffica.Write.Documents;
using Raffica.Write.Docx.Xml;
using Raffica.Write.Editing;
using Raffica.Write.Model;
using Raffica.Write.Panes;
using Raffica.Write.Settings;
using Raffica.Write.Viewing;
using Raffica.WriteApp.Tests.Commands;
using Xunit;

namespace Raffica.WriteApp.Tests.Panes;

/// <summary>
/// The revisions pane (milestone 4.6a, Task 10): the list of tracked changes in the right slot. It follows accept, reject and undo, hides formatting changes until the kind filter shows them, filters by author, moves the
/// caret and scrolls on a selected row, refuses a stale row, gives a disabled button its reason, reads nothing while hidden, rebuilds no row per typed character and joins the F6 ring.
/// </summary>
public sealed class RevisionsPaneTests
{
    private const string Date = "w:date=\"2026-01-01T00:00:00Z\"";

    private static string Text(string text) => $"<w:r><w:t>{text}</w:t></w:r>";

    private static string Ins(int id, string author, string text) => $"<w:ins w:id=\"{id}\" w:author=\"{author}\" {Date}><w:r><w:t>{text}</w:t></w:r></w:ins>";

    private static string Del(int id, string author, string text) => $"<w:del w:id=\"{id}\" w:author=\"{author}\" {Date}><w:r><w:delText>{text}</w:delText></w:r></w:del>";

    private static string Format(int id, string author, string text) => $"<w:r><w:rPr><w:b/><w:rPrChange w:id=\"{id}\" w:author=\"{author}\" {Date}><w:rPr/></w:rPrChange></w:rPr><w:t>{text}</w:t></w:r>";

    private static async Task<(WriteWindow Window, WriteTab Tab, EditSession Session)> OpenAsync(WindowFixture fixture, params string[] paragraphs)
    {
        var path = StyledDocx.Write(fixture.Folder, "doc.docx", StyledDocx.Styles, paragraphs);
        var window = fixture.Show();
        var tab = Assert.IsType<Opened>(await window.Flow.OpenAsync(path)).Tab;
        tab.Runner.LeaseWaitTimeout = TimeSpan.FromSeconds(60);
        tab.Runner.Start();
        await WindowFixture.WaitAsync(() => tab.Runner.FullModelReady || tab.Runner.IsFaulted);
        Assert.True(tab.Runner.FullModelReady);
        await WindowFixture.WaitAsync(() => window.ActiveView is { IsLayoutComplete: true });
        var session = tab.EnsureEditor();
        _ = session.Selection;
        window.ActiveView!.Focus();
        return (window, tab, session);
    }

    private static Paragraph P(WriteTab tab, int index) => (Paragraph)tab.Docx.Model.Body.Blocks[index];

    private static void Caret(EditSession session, WriteTab tab, int paragraph, int offset = 0)
    {
        var at = new TextPosition(StoryRef.Body, P(tab, paragraph), offset);
        session.SetSelection(new TextRange(at, at));
    }

    private static RevisionScan Scan(WriteTab tab) => RevisionScanner.Scan(tab.Docx.Model);

    private static RevisionsPane Open(WriteWindow window, WriteTab tab)
    {
        if (!window.IsRevisionsOpen)
        {
            Assert.True(window.RunCommand(WriteCommandIds.RevisionsPane));
        }

        WindowFixture.Pump();
        var pane = window.RevisionsOf(tab)!;
        Settle(window, pane);
        return pane;
    }

    private static void Settle(WriteWindow window, RevisionsPane pane)
    {
        pane.Refresh.Flush();
        WindowFixture.Pump();
        window.UpdateLayout();
        WindowFixture.Pump();
    }

    private static void Press(Control control)
    {
        control.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        WindowFixture.Pump();
    }

    private static void Select(RevisionsPane pane, int row)
    {
        ((ListBox)pane.ControlOf("PART_List")!).SelectedIndex = row;
        WindowFixture.Pump();
    }

    private static void Choose(RevisionsPane pane, string name, string text)
    {
        var box = (ComboBox)pane.ControlOf(name)!;
        var index = box.Items.Cast<object>().Select(i => i.ToString()).ToList().IndexOf(text);
        Assert.True(index >= 0, text);
        box.SelectedIndex = index;
        WindowFixture.Pump();
    }

    // A pane on its own is laid out in a slot 300 DIPs wide, as the window makes it.
    private static Window Host(RevisionsPane pane)
    {
        var window = new Window { Width = 300, Height = 900, Content = new Pane { Title = WriteStrings.RevisionsTitle, Width = 300, Content = pane } };
        window.Show();
        window.UpdateLayout();
        WindowFixture.Pump();
        return window;
    }

    private static RevisionsPaneActions Actions(Func<string?>? blocked = null, Func<RevisionRowAction, bool>? run = null, Action<string>? note = null) =>
        new(blocked ?? (() => null), run ?? (_ => true), _ => true, _ => true, () => true, note);

    [AvaloniaFact]
    public async Task TheListFollowsAnAcceptAndItsUndo()
    {
        using var fixture = new WindowFixture();
        var (window, tab, session) = await OpenAsync(fixture, Text("one ") + Ins(1, "Ann", "new"), Del(2, "Bob", "old") + Text(" end"));
        Caret(session, tab, 0, 0);
        var pane = Open(window, tab);
        Assert.Equal(2, pane.Rows.Count);
        Assert.Equal(["Ann", "Bob"], pane.Rows.Select(r => r.Author).ToArray());
        Assert.Equal(RevisionKind.Insert, pane.Rows[0].Kind);
        Assert.Equal("new", pane.Rows[0].Excerpt);

        // Accept the first row: the document has one change left and the list shows it at once, without waiting for the pause.
        Select(pane, 0);
        Press(pane.ControlOf("PART_Accept")!);
        Assert.Equal(1, Scan(tab).Count);
        Assert.Equal(["Bob"], pane.Rows.Select(r => r.Author).ToArray());

        // Undo brings the change back and the list follows once the edits pause.
        Assert.True(window.RunCommand(WriteCommandIds.Undo));
        WindowFixture.Pump();
        Settle(window, pane);
        Assert.Equal(2, Scan(tab).Count);
        Assert.Equal(["Ann", "Bob"], pane.Rows.Select(r => r.Author).ToArray());

        // Redo takes it away again.
        Assert.True(window.RunCommand(WriteCommandIds.Redo));
        WindowFixture.Pump();
        Settle(window, pane);
        Assert.Equal(["Bob"], pane.Rows.Select(r => r.Author).ToArray());
    }

    [AvaloniaFact]
    public async Task FormattingChangesAreHiddenByDefaultAndShownByTheFilter()
    {
        using var fixture = new WindowFixture();
        var (window, tab, _) = await OpenAsync(fixture, Text("one ") + Ins(1, "Ann", "new"), Format(2, "Cy", "bold") + Text(" end"), Format(3, "Cy", "more"));
        var pane = Open(window, tab);

        // The default hides them and says how many.
        Assert.Single(pane.Rows);
        Assert.Equal(RevisionKind.Insert, pane.Rows[0].Kind);
        Assert.Equal(WriteStrings.Fill(WriteStrings.RevisionsFormattingHiddenMany, 2), pane.HiddenText);

        // The kind filter shows them: all changes, or the formatting changes alone.
        Choose(pane, "PART_Kind", WriteStrings.RevisionsKindAll);
        Assert.Equal(3, pane.Rows.Count);
        Assert.Null(pane.HiddenText);
        Choose(pane, "PART_Kind", WriteStrings.RevisionsKindFormatting);
        Assert.Equal(2, pane.Rows.Count);
        Assert.All(pane.Rows, r => Assert.Equal(RevisionKind.PropertyChange, r.Kind));
        Assert.Null(pane.HiddenText);

        // Back to the default: hidden again, and a single one is worded in the singular.
        Choose(pane, "PART_Kind", WriteStrings.RevisionsKindChanges);
        Assert.Single(pane.Rows);
        Assert.Equal(WriteStrings.Fill(WriteStrings.RevisionsFormattingHiddenMany, 2), pane.HiddenText);
        Choose(pane, "PART_Kind", WriteStrings.RevisionsKindDeletions);
        Assert.Empty(pane.Rows);
        Assert.Equal(WriteStrings.RevisionsNoneListed, pane.NoticeText);
        Assert.Equal(WriteStrings.Fill(WriteStrings.RevisionsFormattingHiddenMany, 2), pane.HiddenText);
    }

    [AvaloniaFact]
    public async Task OneHiddenFormattingChangeIsWordedInTheSingular()
    {
        using var fixture = new WindowFixture();
        var (window, tab, _) = await OpenAsync(fixture, Text("one ") + Ins(1, "Ann", "new"), Format(2, "Cy", "bold"));
        var pane = Open(window, tab);
        Assert.Equal(WriteStrings.RevisionsFormattingHiddenOne, pane.HiddenText);
    }

    [AvaloniaFact]
    public async Task TheAuthorFilterListsOnlyThatAuthor()
    {
        using var fixture = new WindowFixture();
        var (window, tab, _) = await OpenAsync(
            fixture,
            Text("one ") + Ins(1, "Ann", "a1"),
            Del(2, "Bob", "b1") + Text(" ") + Ins(3, "Ann", "a2"),
            "<w:ins w:id=\"4\"><w:r><w:t>nameless</w:t></w:r></w:ins>");
        var pane = Open(window, tab);
        Assert.Equal(4, pane.Rows.Count);
        Assert.Equal(
            new[] { WriteStrings.RevisionsAllAuthors, "Ann", "Bob", WriteStrings.RevisionsUnknownAuthor },
            ((ComboBox)pane.ControlOf("PART_Author")!).Items.Cast<object>().Select(i => i.ToString()!).ToArray());

        Choose(pane, "PART_Author", "Ann");
        Assert.Equal(["a1", "a2"], pane.Rows.Select(r => r.Excerpt).ToArray());
        Assert.All(pane.Rows, r => Assert.Equal("Ann", r.Author));

        Choose(pane, "PART_Author", "Bob");
        Assert.Equal(["b1"], pane.Rows.Select(r => r.Excerpt).ToArray());

        Choose(pane, "PART_Author", WriteStrings.RevisionsUnknownAuthor);
        Assert.Equal(["nameless"], pane.Rows.Select(r => r.Excerpt).ToArray());

        Choose(pane, "PART_Author", WriteStrings.RevisionsAllAuthors);
        Assert.Equal(4, pane.Rows.Count);
    }

    [AvaloniaFact]
    public async Task ALongAuthorNameIsShortenedOnlyWhereItIsShownAndTheFilterStillMatchesTheFullName()
    {
        var longName = new string('A', 200);
        using var fixture = new WindowFixture();
        var (window, tab, _) = await OpenAsync(fixture, Text("one ") + Ins(1, longName, "x"), Ins(2, "Bob", "y"));
        var pane = Open(window, tab);
        var shown = RevisionRowWording.Shown(longName);
        Assert.Equal(80, shown.Length);
        Assert.EndsWith("\u2026", shown, StringComparison.Ordinal);
        Assert.StartsWith(new string('A', 79), shown, StringComparison.Ordinal);
        Assert.Equal("Bob", RevisionRowWording.Shown("Bob"));

        var items = ((ComboBox)pane.ControlOf("PART_Author")!).Items.Cast<object>().Select(i => i.ToString()!).ToArray();
        Assert.Contains(shown, items);
        Assert.DoesNotContain(longName, items);

        var row = pane.Rows.Single(r => r.Excerpt == "x");
        Assert.Equal(longName, row.Author);
        Assert.Equal(shown, RevisionRowWording.Author(row));
        Assert.Contains(shown, RevisionRowWording.Title(row), StringComparison.Ordinal);

        Choose(pane, "PART_Author", shown);
        Assert.Equal(["x"], pane.Rows.Select(r => r.Excerpt).ToArray());
        Assert.All(pane.Rows, r => Assert.Equal(longName, r.Author));
    }

    [Fact]
    public void TheShortenedAuthorNeverCutsASurrogatePair()
    {
        var name = new string('A', 78) + "\U0001F600" + new string('B', 50);
        var shown = RevisionRowWording.Shown(name);
        Assert.True(shown.Length <= 80);
        Assert.EndsWith("\u2026", shown, StringComparison.Ordinal);
        Assert.False(char.IsHighSurrogate(shown[^2]));
    }

    [AvaloniaFact]
    public async Task SelectingARowMovesTheCaretAndScrolls()
    {
        using var fixture = new WindowFixture();
        var paragraphs = Enumerable.Range(0, 70).Select(i => i == 62 ? Text("far away ") + Ins(1, "Ann", "needle") : Text("filler line " + i.ToString(CultureInfo.InvariantCulture))).ToArray();
        var (window, tab, session) = await OpenAsync(fixture, paragraphs);
        var view = window.ActiveView!;
        Caret(session, tab, 0, 0);
        view.ScrollToStart();
        WindowFixture.Pump();
        var pane = Open(window, tab);
        Assert.Single(pane.Rows);
        var before = view.OffsetY;
        Assert.True(before < 10, "the view is at the start");

        Select(pane, 0);
        await WindowFixture.WaitAsync(() => !view.IsShowPending);
        Assert.Equal(StoryRef.Body, session.Caret!.Value.Story);
        Assert.Same(P(tab, 62), session.Caret.Value.Paragraph);
        Assert.Equal(9, session.Caret.Value.Offset);
        Assert.True(view.OffsetY > before + 100, "the view scrolled to the change");
    }

    [AvaloniaFact]
    public async Task AStaleRowIsRefused()
    {
        using var fixture = new WindowFixture();
        var (window, tab, session) = await OpenAsync(fixture, Text("one ") + Ins(1, "Ann", "new"), Del(2, "Bob", "old") + Text(" end"));
        Caret(session, tab, 0, 0);
        var pane = Open(window, tab);
        Select(pane, 1);
        var accept = pane.ControlOf("PART_Accept")!;
        Assert.True(accept.IsEnabled);

        // The document changes behind the pane (the refresh waits for typing to pause): the first change goes, so the row that was the second is the first now.
        var view = window.ActiveView!;
        var first = Scan(tab).Items[0];
        Assert.NotNull(view.ApplyOperation(ed => ed.ResolveRevisions(RevisionAction.Accept, new RevisionSelector.One(first))));
        Assert.True(pane.Refresh.IsPending);
        Assert.Equal(1, Scan(tab).Count);
        var revision = tab.Docx.Model.Edits.Revision;

        // The click names the row as it was; the pane reads again first, finds that row is not there as it was, and changes nothing.
        Press(accept);
        Assert.Equal(revision, tab.Docx.Model.Edits.Revision);
        Assert.Equal(1, Scan(tab).Count);
        Assert.Equal(WriteStrings.NoteRevisionRowStale, window.Status.Hint);

        // The row made now acts on the change it names.
        Select(pane, 0);
        Press(accept);
        Assert.Equal(0, Scan(tab).Count);
    }

    [AvaloniaFact]
    public async Task ADisabledButtonShowsItsReason()
    {
        using var fixture = new WindowFixture();
        var (window, tab, _) = await OpenAsync(fixture, Text("one ") + Ins(1, "Ann", "new"));
        _ = window;
        string? blocked = null;
        using var pane = new RevisionsPane(tab, Actions(() => blocked));
        var host = Host(pane);
        var accept = pane.ControlOf("PART_Accept")!;
        var reject = pane.ControlOf("PART_Reject")!;
        var next = pane.ControlOf("PART_Next")!;
        var previous = pane.ControlOf("PART_Previous")!;

        // No row is selected: accept and reject say so; going to a change needs none.
        Assert.False(accept.IsEnabled);
        Assert.False(reject.IsEnabled);
        Assert.Equal(WriteStrings.RevisionsSelectRow, ToolTip.GetTip(accept));
        Assert.Equal(WriteStrings.RevisionsSelectRow, ToolTip.GetTip(reject));
        Assert.Equal(WriteStrings.RevisionsSelectRow, AutomationProperties.GetHelpText(accept));
        Assert.True(ToolTip.GetShowOnDisabled(accept));
        Assert.True(next.IsEnabled);
        Assert.True(previous.IsEnabled);
        Assert.Equal(WriteStrings.CmdNextChange, ToolTip.GetTip(next));
        Assert.Equal(WriteStrings.CmdPreviousChange, ToolTip.GetTip(previous));

        Select(pane, 0);
        Assert.True(accept.IsEnabled);
        Assert.True(reject.IsEnabled);
        Assert.Null(ToolTip.GetTip(accept));

        // A save, an opening or a failed session blocks all four with that reason; the filters stay usable.
        blocked = WriteStrings.ReasonEditSaving;
        pane.RefreshButtons();
        foreach (var button in new[] { accept, reject, next, previous })
        {
            Assert.False(button.IsEnabled);
            Assert.Equal(WriteStrings.ReasonEditSaving, ToolTip.GetTip(button));
            Assert.Equal(WriteStrings.ReasonEditSaving, AutomationProperties.GetHelpText(button));
        }

        Assert.True(pane.ControlOf("PART_Author")!.IsEnabled);
        Assert.True(pane.ControlOf("PART_Kind")!.IsEnabled);
        blocked = null;
        pane.RefreshButtons();
        Assert.True(accept.IsEnabled);
        host.Close();
    }

    [AvaloniaFact]
    public async Task ADocumentWithoutChangesDisablesTheWalkWithItsReason()
    {
        using var fixture = new WindowFixture();
        var (window, tab, _) = await OpenAsync(fixture, Text("plain"));
        _ = window;
        using var pane = new RevisionsPane(tab, Actions());
        var host = Host(pane);
        Assert.Equal(WriteStrings.ReasonReviewNone, pane.NoticeText);
        Assert.False(pane.ControlOf("PART_Next")!.IsEnabled);
        Assert.Equal(WriteStrings.ReasonReviewNone, ToolTip.GetTip(pane.ControlOf("PART_Next")!));
        Assert.False(pane.ControlOf("PART_Previous")!.IsEnabled);
        host.Close();
    }

    [AvaloniaFact]
    public async Task AnUnsupportedRowShowsItsReasonAndAcceptLeavesIt()
    {
        using var fixture = new WindowFixture();
        var numbering = $"<w:pPr><w:numPr><w:ins w:id=\"9\" w:author=\"Ann\" {Date}/></w:numPr></w:pPr>" + Text("listed");
        var (window, tab, session) = await OpenAsync(fixture, Text("one ") + Ins(1, "Bob", "new"), numbering);
        Caret(session, tab, 0, 0);
        var pane = Open(window, tab);

        // A change of list numbering is a property change: the default hides it, the kind filter shows it.
        Assert.Single(pane.Rows);
        Choose(pane, "PART_Kind", WriteStrings.RevisionsKindAll);
        Assert.Equal(2, pane.Rows.Count);
        var row = pane.Rows.Single(r => r.Support == RevisionSupport.UnsupportedNumbering);
        Assert.Equal(WriteStrings.RevSupportNumbering, RevisionRowWording.SupportReason(row.Support));
        Assert.Null(RevisionRowWording.SupportReason(RevisionSupport.Supported));

        // The row carries the reason as its tooltip; accepting it is refused with the same reason, nothing changes.
        var border = pane.GetVisualDescendants().OfType<Border>().First(b => b.Classes.Contains("revisions-row") && Equals(ToolTip.GetTip(b), WriteStrings.RevSupportNumbering));
        Assert.NotNull(border);
        var revision = tab.Docx.Model.Edits.Revision;
        Select(pane, 1);
        Press(pane.ControlOf("PART_Accept")!);
        Assert.Equal(revision, tab.Docx.Model.Edits.Revision);
        Assert.Equal(2, Scan(tab).Count);
        Assert.Equal(WriteStrings.RevSupportNumbering, window.Status.Hint);
    }

    [AvaloniaFact]
    public async Task AHiddenPaneReadsNothing()
    {
        using var fixture = new WindowFixture();
        var (window, tab, session) = await OpenAsync(fixture, Text("one ") + Ins(1, "Ann", "new"), Text("two"));
        Caret(session, tab, 1, 0);
        var pane = Open(window, tab);
        var reads = pane.Source.Reads;
        var refreshes = pane.RefreshCount;

        pane.Hidden();
        Assert.False(pane.Refresh.IsPending);
        for (var i = 0; i < 3; i++)
        {
            Assert.NotNull(window.ActiveView!.ApplyOperation(ed => ed.InsertText(new TextRange(session.Caret!.Value, session.Caret!.Value), "x")));
        }

        pane.RequestRefresh();
        Assert.False(pane.Refresh.IsPending);
        await Task.Delay(300);
        WindowFixture.Pump();
        Assert.Equal(reads, pane.Source.Reads);
        Assert.Equal(refreshes, pane.RefreshCount);

        // Shown reads once and follows the edits again.
        pane.Shown();
        Assert.Equal(reads + 1, pane.Source.Reads);
        Assert.Equal(refreshes + 1, pane.RefreshCount);
        Assert.NotNull(window.ActiveView!.ApplyOperation(ed => ed.InsertText(new TextRange(session.Caret!.Value, session.Caret!.Value), "y")));
        Assert.True(pane.Refresh.IsPending);
    }

    [AvaloniaFact]
    public async Task AnotherTabTakingTheSlotHidesThePaneAndDropsItsWaitingRefresh()
    {
        using var fixture = new WindowFixture();
        var (window, tab, session) = await OpenAsync(fixture, Text("one ") + Ins(1, "Ann", "new"));
        Caret(session, tab, 0, 0);
        var pane = Open(window, tab);
        pane.RequestRefresh();
        Assert.True(pane.Refresh.IsPending);
        var reads = pane.Source.Reads;

        var other = StyledDocx.Write(fixture.Folder, "other.docx", StyledDocx.Styles, Text("x") + Ins(5, "Zed", "z"));
        var second = Assert.IsType<Opened>(await window.Flow.OpenAsync(other)).Tab;
        WindowFixture.Pump();
        Assert.False(pane.Refresh.IsPending);
        Assert.Same(window.RevisionsOf(second), window.FormattingHost.Content);
        await Task.Delay(300);
        WindowFixture.Pump();
        Assert.Equal(reads, pane.Source.Reads);
    }

    [AvaloniaFact]
    public async Task TypingWithThePaneOpenDoesNotRebuildTheRows()
    {
        using var fixture = new WindowFixture();
        var (window, tab, session) = await OpenAsync(
            fixture,
            Text("a ") + Ins(1, "Ann", "one"),
            Text("b ") + Del(2, "Bob", "two"),
            Text("c ") + Ins(3, "Cy", "three"),
            Text("tail"));
        Caret(session, tab, 3, 4);
        var pane = Open(window, tab);
        Assert.Equal(3, pane.Rows.Count);
        var list = (ListBox)pane.ControlOf("PART_List")!;
        Select(pane, 1);
        Caret(session, tab, 3, 4);
        var (built, rebuilds, reads, revision) = (pane.RowsBuilt, pane.Rebuilds, pane.Source.Reads, tab.Docx.Model.Edits.Revision);

        // Every key makes a new revision and a new scan after the pause, and the rows are as they were: no row is made again, the selection and the list stay.
        for (var i = 0; i < 4; i++)
        {
            Assert.NotNull(window.ActiveView!.ApplyOperation(ed => ed.InsertText(new TextRange(session.Caret!.Value, session.Caret!.Value), "x")));
            Settle(window, pane);
        }

        Assert.True(tab.Docx.Model.Edits.Revision > revision);
        Assert.True(pane.Source.Reads > reads, "the pane did read again");
        Assert.Equal(built, pane.RowsBuilt);
        Assert.Equal(rebuilds, pane.Rebuilds);
        Assert.Same(list, pane.ControlOf("PART_List"));
        Assert.Equal(1, list.SelectedIndex);

        // The row still names its change as the document is now: accepting it works after the typing.
        Press(pane.ControlOf("PART_Accept")!);
        Assert.Equal(2, Scan(tab).Count);
        Assert.Equal(["Ann", "Cy"], pane.Rows.Select(r => r.Author).ToArray());
    }

    [AvaloniaFact]
    public async Task MoreRowsThanTheLimitShowTheRealCountAndTheFirstOnes()
    {
        using var fixture = new WindowFixture();
        var paragraphs = Enumerable.Range(0, RevisionsSource.MaximumRows + 5).Select(i => Ins(i + 1, "Ann", "i" + i.ToString(CultureInfo.InvariantCulture))).ToArray();
        var (window, tab, _) = await OpenAsync(fixture, paragraphs);
        var pane = Open(window, tab);
        Assert.Equal(RevisionsSource.MaximumRows, pane.Rows.Count);
        Assert.Equal("i0", pane.Rows[0].Excerpt);
        Assert.Equal(WriteStrings.Fill(WriteStrings.RevisionsTooMany, RevisionsSource.MaximumRows + 5, RevisionsSource.MaximumRows), pane.NoticeText);
    }

    [AvaloniaFact]
    public async Task AChangeInANoteIsListedAndTheWritingViewSaysItCannotGoThere()
    {
        using var fixture = new WindowFixture();
        var (window, tab, session) = await OpenAsync(fixture, Text("aa ") + Ins(1, "Ann", "one"), Text("bb"));
        const string W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
        using (var notes = new MemoryStream(Encoding.UTF8.GetBytes($"<w:footnotes xmlns:w=\"{W}\"><w:footnote w:id=\"1\"><w:p>{Ins(3, "Bob", "note")}</w:p></w:footnote></w:footnotes>")))
        {
            tab.Docx.Model.Footnotes = NotesXml.Read(notes, "footnotes");
        }

        window.SetView(WriteView.Writing);
        await WindowFixture.WaitAsync(() => window.ActiveView is { Mode: WriteView.Writing, IsLayoutComplete: true });
        Caret(session, tab, 1, 0);
        var pane = Open(window, tab);
        Assert.Equal(2, pane.Rows.Count);
        var caret = session.Caret;

        // The row of the note cannot be gone to in the writing view: the caret stays and the note says why; the row of the body can be.
        Select(pane, 1);
        Assert.Equal(WriteStrings.NoteRevisionNotShown, window.Status.Hint);
        Assert.Equal(caret, session.Caret);
        Select(pane, 0);
        await WindowFixture.WaitAsync(() => !window.ActiveView!.IsShowPending);
        Assert.Same(P(tab, 0), session.Caret!.Value.Paragraph);
    }

    [AvaloniaFact]
    public async Task ThePaneHasAccessibleNamesAndReachesF6()
    {
        using var fixture = new WindowFixture();
        var (window, tab, session) = await OpenAsync(fixture, Text("one ") + Ins(1, "Ann", "new"));
        Caret(session, tab, 0, 0);
        var pane = Open(window, tab);
        Assert.Equal(WriteStrings.RevisionsTitle, window.FormattingHost.Title);
        Assert.Equal(WriteStrings.RevisionsTitle, AutomationProperties.GetName(pane.ControlOf("PART_List")!));
        Assert.Equal(WriteStrings.RevisionsAuthorLabel, AutomationProperties.GetName(pane.ControlOf("PART_Author")!));
        Assert.Equal(WriteStrings.RevisionsKindLabel, AutomationProperties.GetName(pane.ControlOf("PART_Kind")!));
        Assert.Equal(WriteStrings.CmdAcceptChange, AutomationProperties.GetName(pane.ControlOf("PART_Accept")!));
        Assert.Equal(WriteStrings.CmdRejectChange, AutomationProperties.GetName(pane.ControlOf("PART_Reject")!));
        Assert.Equal(WriteStrings.CmdNextChange, AutomationProperties.GetName(pane.ControlOf("PART_Next")!));
        Assert.Equal(WriteStrings.CmdPreviousChange, AutomationProperties.GetName(pane.ControlOf("PART_Previous")!));
        Assert.All(pane.Rows, row => Assert.False(string.IsNullOrWhiteSpace(RevisionRowWording.Title(row))));

        window.ActiveView!.Focus();
        WindowFixture.Pump();
        Assert.Same(pane, window.FormattingHost.Content);
        for (var i = 0; i < 3 && !window.FormattingHost.IsPaneFocused; i++)
        {
            window.KeyPressQwerty(PhysicalKey.F6, RawInputModifiers.None);
            WindowFixture.Pump();
        }

        Assert.True(window.FormattingHost.IsPaneFocused);
        Assert.True(window.FormattingHost.IsKeyboardFocusWithin);
    }

    [AvaloniaFact]
    public async Task EveryKindAndEverySupportReasonHasWordingInBothLanguages()
    {
        using var fixture = new WindowFixture();
        _ = await OpenAsync(fixture, Text("one"));
        var current = CultureInfo.CurrentUICulture;
        try
        {
            foreach (var language in new[] { "en", "de" })
            {
                CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
                var titles = new HashSet<string>();
                foreach (var target in Enum.GetValues<RevisionTarget>())
                {
                    foreach (var kind in Enum.GetValues<RevisionKind>())
                    {
                        foreach (var change in new TrackedChangeKind?[] { null, TrackedChangeKind.Insert, TrackedChangeKind.Delete, TrackedChangeKind.MoveFrom, TrackedChangeKind.MoveTo })
                        {
                            var row = new RevisionRow(0, kind, change, target, "Ann", null, string.Empty, RevisionSupport.Supported, StoryRef.Body);
                            var kindWords = RevisionRowWording.Kind(row);
                            Assert.False(string.IsNullOrWhiteSpace(kindWords), $"{target} {kind} {change}");
                            titles.Add(kindWords);
                        }
                    }
                }

                Assert.True(titles.Count >= 20);
                foreach (var support in Enum.GetValues<RevisionSupport>().Where(s => s != RevisionSupport.Supported))
                {
                    Assert.False(string.IsNullOrWhiteSpace(RevisionRowWording.SupportReason(support)), support.ToString());
                }

                Assert.Equal(Enum.GetValues<RevisionSupport>().Length - 1, Enum.GetValues<RevisionSupport>().Where(s => s != RevisionSupport.Supported).Select(RevisionRowWording.SupportReason).Distinct().Count());
            }
        }
        finally
        {
            CultureInfo.CurrentUICulture = current;
        }
    }

    [AvaloniaFact]
    public async Task EveryChoiceOfTheFilterBoxesFitsTheBoxInEnglishAndGerman()
    {
        var previous = WriteStrings.Culture;
        try
        {
            foreach (var language in new[] { "en", "de" })
            {
                using var fixture = new WindowFixture();
                // The pane is made at its first opening, so the words of the language are the ones the box is built with.
                WriteStrings.Culture = CultureInfo.GetCultureInfo(language);
                var (window, tab, _) = await OpenAsync(fixture, Text("one ") + Ins(1, "Ann", "new") + Format(2, "Cy", "bold"));
                var pane = Open(window, tab);
                Assert.True(pane.Bounds.Width <= 298.5, $"{language}: the pane is {pane.Bounds.Width} wide");

                var kinds = new[] { WriteStrings.RevisionsKindChanges, WriteStrings.RevisionsKindInsertions, WriteStrings.RevisionsKindDeletions, WriteStrings.RevisionsKindMoves, WriteStrings.RevisionsKindFormatting, WriteStrings.RevisionsKindAll };
                var kind = (ComboBox)pane.ControlOf("PART_Kind")!;
                var author = (ComboBox)pane.ControlOf("PART_Author")!;
                for (var i = 0; i < kinds.Length; i++)
                {
                    kind.SelectedIndex = i;
                    Settle(window, pane);
                    AssertTheChoiceFits(kind, kinds[i], language);
                }

                for (var i = 0; i < author.ItemCount; i++)
                {
                    author.SelectedIndex = i;
                    Settle(window, pane);
                    AssertTheChoiceFits(author, (string)author.SelectedItem!, language);
                }
            }
        }
        finally
        {
            WriteStrings.Culture = previous;
        }
    }

    // The text of the chosen item, measured without a limit, must be no wider than the box that shows it (a box that is too small clips it or, with an ellipsis, shortens it).
    private static void AssertTheChoiceFits(ComboBox box, string text, string language)
    {
        var shown = box.GetVisualDescendants().OfType<TextBlock>().First(t => t.Text == text && t.IsEffectivelyVisible);
        var natural = new TextBlock { Text = text, FontFamily = shown.FontFamily, FontSize = shown.FontSize, FontWeight = shown.FontWeight, FontStyle = shown.FontStyle };
        natural.Measure(Size.Infinity);
        Assert.True(natural.DesiredSize.Width <= shown.Bounds.Width + 0.5, $"{language}: \"{text}\" needs {natural.DesiredSize.Width:0.0} and the box shows it in {shown.Bounds.Width:0.0}");
    }

    [AvaloniaFact]
    public async Task AnUndoInsideTheDebounceDoesNotLeaveAStaleScanBehindAFilterChange()
    {
        using var fixture = new WindowFixture();
        var (window, tab, session) = await OpenAsync(fixture, Text("one ") + Ins(1, "Ann", "new") + Format(2, "Cy", "bold"));
        Caret(session, tab, 0, 0);
        var pane = Open(window, tab);
        Assert.True(pane.ControlOf("PART_Next")!.IsEnabled);

        // An edit and its undo before the pause is over: the stamp is the one the pane read, but the paragraphs of the document are new objects.
        var at = new TextPosition(StoryRef.Body, P(tab, 0), 0);
        Assert.NotNull(window.ActiveView!.ApplyOperation(ed => ed.InsertText(new TextRange(at, at), "x")));
        Assert.True(window.RunCommand(WriteCommandIds.Undo));
        WindowFixture.Pump();
        Assert.True(pane.Refresh.IsPending);

        // A change of the filter reads again: the scan must be the one of this state, so the walk still finds the changes.
        Choose(pane, "PART_Kind", WriteStrings.RevisionsKindAll);
        Assert.Equal(2, pane.Rows.Count);
        Assert.True(pane.ControlOf("PART_Next")!.IsEnabled);
        Assert.True(pane.ControlOf("PART_Previous")!.IsEnabled);
        Assert.Equal(WriteStrings.CmdNextChange, ToolTip.GetTip(pane.ControlOf("PART_Next")!));
    }

    [AvaloniaFact]
    public async Task ARefreshDuringASaveReadsNothingAndTheEndOfTheSaveReadsOnce()
    {
        using var fixture = new WindowFixture();
        var (window, tab, session) = await OpenAsync(fixture, Text("one ") + Ins(1, "Ann", "new"), Text("two"));
        Caret(session, tab, 1, 0);
        string? blocked = null;
        using var pane = new RevisionsPane(tab, Actions(() => blocked));
        var host = Host(pane);
        var reads = pane.Source.Reads;
        Assert.Single(pane.Rows);

        // The blocked check the pane is given holds a refresh back: the model is not read, the rows stay.
        blocked = WriteStrings.ReasonEditSaving;
        Assert.NotNull(window.ActiveView!.ApplyOperation(ed => ed.InsertText(new TextRange(session.Caret!.Value, session.Caret!.Value), "x")));
        Assert.True(pane.Refresh.IsPending);
        pane.Refresh.Flush();
        Assert.Equal(reads, pane.Source.Reads);
        Assert.Single(pane.Rows);

        // Once the block is over the next refresh reads.
        blocked = null;
        pane.RequestRefresh();
        pane.Refresh.Flush();
        Assert.Equal(reads + 1, pane.Source.Reads);
        host.Close();
    }

    [AvaloniaFact]
    public async Task ARowSelectedWhileTheDocumentIsBlockedShowsTheReasonAndGoesNowhere()
    {
        using var fixture = new WindowFixture();
        var (window, tab, _) = await OpenAsync(fixture, Text("one ") + Ins(1, "Ann", "new"));
        _ = window;
        string? blocked = null;
        var notes = new List<string>();
        var went = 0;
        var actions = new RevisionsPaneActions(() => blocked, _ => true, _ => { went++; return true; }, _ => true, () => true, notes.Add);
        using var pane = new RevisionsPane(tab, actions);
        var host = Host(pane);
        blocked = WriteStrings.ReasonEditSaving;
        pane.RefreshButtons();
        Select(pane, 0);
        Assert.Equal([WriteStrings.ReasonEditSaving], notes);
        Assert.Equal(0, went);

        blocked = null;
        pane.RefreshButtons();
        Select(pane, -1);
        Select(pane, 0);
        Assert.Equal(1, went);
        host.Close();
    }

    [Fact]
    public void WhatTheEditorLeavesIsNamedByItsReasonOnlyWhenTheReasonHolds()
    {
        // The shapes Write cannot resolve are always named; the half of a move with no partner and the last mark are resolved on their own, so a "left" for them has another cause and gets the plain note.
        Assert.Equal(WriteStrings.RevSupportNumbering, RevisionRowWording.LeftReason(RevisionSupport.UnsupportedNumbering, RevisionAction.Reject));
        Assert.Equal(WriteStrings.RevSupportInComment, RevisionRowWording.LeftReason(RevisionSupport.UnsupportedInComment, RevisionAction.Accept));
        Assert.Equal(WriteStrings.RevSupportMarkBeforeTable, RevisionRowWording.LeftReason(RevisionSupport.UnsupportedMarkBeforeTable, RevisionAction.Accept));
        Assert.Null(RevisionRowWording.LeftReason(RevisionSupport.UnsupportedMarkBeforeTable, RevisionAction.Reject));
        Assert.Null(RevisionRowWording.LeftReason(RevisionSupport.UnpairedMove, RevisionAction.Accept));
        Assert.Null(RevisionRowWording.LeftReason(RevisionSupport.UnsupportedMarkAtBodyEnd, RevisionAction.Reject));
        Assert.Null(RevisionRowWording.LeftReason(RevisionSupport.Supported, RevisionAction.Accept));
    }
}
