using System.Globalization;
using System.IO.Compression;
using System.Text;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Media;
using Avalonia.VisualTree;
using Raffica.Shell;
using Raffica.Write;
using Raffica.Write.Commands;
using Raffica.Write.Documents;
using Raffica.Write.Editing;
using Raffica.Write.Model;
using Raffica.Write.Panes;
using Raffica.Write.Settings;
using Raffica.WriteApp.Tests.Commands;
using Xunit;

namespace Raffica.WriteApp.Tests.Panes;

/// <summary>
/// The comments pane (milestone 4.6b, Task 7): the threads of the document in the right slot. It follows an add and its undo, shows a reply under its parent, dims a resolved thread and lets the filter hide it, posts through the
/// editor's operation (one undo step), cancels the composer with Esc and keeps the text, shows a comment that is not plain read-only with the reason, builds no control per comment of a big document, selects and scrolls to a
/// range, follows the caret, asks for the author once, reads nothing while hidden, rebuilds no row per typed character, refuses a stale row and a duplicate number, shows the date as the file has it, and joins the F6 ring.
/// </summary>
public sealed class CommentsPaneTests
{
    private const string Namespaces = "xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\"";

    private static readonly CommentAuthor Ann = new("Ann Test", "AT");

    internal static string Marked(int id, string before, string word, string after = "") =>
        $"<w:r><w:t xml:space=\"preserve\">{before}</w:t></w:r><w:commentRangeStart w:id=\"{id}\"/><w:r><w:t>{word}</w:t></w:r><w:commentRangeEnd w:id=\"{id}\"/><w:r><w:rPr><w:rStyle w:val=\"CommentReference\"/></w:rPr><w:commentReference w:id=\"{id}\"/></w:r><w:r><w:t xml:space=\"preserve\">{after}</w:t></w:r>";

    internal static string CommentXml(int id, string text, string author = "Ann", string date = "2026-03-05T14:32:00Z") =>
        $"<w:comment w:id=\"{id}\" w:author=\"{author}\" w:initials=\"A\" w:date=\"{date}\"><w:p><w:r><w:t>{text}</w:t></w:r></w:p></w:comment>";

    // A document that has comments: the plain test document with a comments part added to the package.
    internal static string WriteWithComments(string folder, string name, string[] comments, params string[] paragraphs)
    {
        var path = StyledDocx.Write(folder, name, StyledDocx.Styles, paragraphs);
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            Patch(zip, "[Content_Types].xml", text => text.Replace("</Types>", "<Override PartName=\"/word/comments.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.wordprocessingml.comments+xml\"/></Types>", StringComparison.Ordinal));
            Patch(zip, "word/_rels/document.xml.rels", text => text.Replace("</Relationships>", "<Relationship Id=\"rId90\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/comments\" Target=\"comments.xml\"/></Relationships>", StringComparison.Ordinal));
            var entry = zip.CreateEntry("word/comments.xml");
            using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(false));
            writer.Write($"<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><w:comments {Namespaces}>{string.Concat(comments)}</w:comments>");
        }

        return path;
    }

    private static void Patch(ZipArchive zip, string name, Func<string, string> change)
    {
        var entry = zip.GetEntry(name)!;
        string text;
        using (var reader = new StreamReader(entry.Open(), Encoding.UTF8))
        {
            text = reader.ReadToEnd();
        }

        entry.Delete();
        using var writer = new StreamWriter(zip.CreateEntry(name).Open(), new UTF8Encoding(false));
        writer.Write(change(text));
    }

    private static async Task<(WriteWindow Window, WriteTab Tab, EditSession Session)> OpenAsync(WindowFixture fixture, string[]? comments, params string[] paragraphs)
    {
        var path = comments is null ? StyledDocx.Write(fixture.Folder, "doc.docx", StyledDocx.Styles, paragraphs) : WriteWithComments(fixture.Folder, "doc.docx", comments, paragraphs);
        return await OpenFileAsync(fixture, path);
    }

    private static async Task<(WriteWindow Window, WriteTab Tab, EditSession Session)> OpenFileAsync(WindowFixture fixture, string path)
    {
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

    private static string T(string text) => $"<w:r><w:t xml:space=\"preserve\">{text}</w:t></w:r>";

    private static Paragraph P(WriteTab tab, int index) => (Paragraph)tab.Docx.Model.Body.Blocks[index];

    private static void Caret(EditSession session, WriteTab tab, int paragraph, int offset = 0)
    {
        var at = new TextPosition(StoryRef.Body, P(tab, paragraph), offset);
        session.SetSelection(new TextRange(at, at));
    }

    private static void Select(EditSession session, WriteTab tab, int paragraph, int from, int to) =>
        session.SetSelection(new TextRange(new TextPosition(StoryRef.Body, P(tab, paragraph), from), new TextPosition(StoryRef.Body, P(tab, paragraph), to)));

    private static IList<Comment> Comments(WriteTab tab) => tab.Docx.Model.Comments?.Comments ?? [];

    private static CommentsPane Open(WriteWindow window, WriteTab tab)
    {
        window.ShowComments();
        WindowFixture.Pump();
        var pane = window.CommentsOf(tab)!;
        Settle(window, pane);
        return pane;
    }

    private static void Settle(WriteWindow window, CommentsPane pane)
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

    private static IEnumerable<Button> Buttons(CommentsPane pane, string text) =>
        pane.GetVisualDescendants().OfType<Button>().Where(b => b.Content is string s && s == text);

    private static IReadOnlyList<Border> RowBorders(CommentsPane pane) => [.. pane.GetVisualDescendants().OfType<Border>().Where(b => b.Classes.Contains("comments-row"))];

    private static Border BorderOf(CommentsPane pane, string text) => RowBorders(pane).Single(b => b.DataContext is CommentRow row && row.Text == text);

    private static void Choose(CommentsPane pane, int row)
    {
        ((ListBox)pane.ControlOf("PART_List")!).SelectedIndex = row;
        WindowFixture.Pump();
    }

    private static void KeyDown(Control target, Key key, KeyModifiers modifiers = KeyModifiers.None) =>
        target.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key, KeyModifiers = modifiers });

    private static async Task AddAsync(WriteWindow window, EditSession session, WriteTab tab, int paragraph, int from, int to, string text)
    {
        Select(session, tab, paragraph, from, to);
        Assert.NotNull(window.ActiveView!.ApplyOperation(ed => ed.AddComment(session.Selection!.Value, text, Ann)));
        await Task.Yield();
        WindowFixture.Pump();
    }

    private static string[] ThreeParagraphs() => [T("alpha beta"), T("gamma delta"), T("epsilon zeta")];

    [AvaloniaFact]
    public async Task TheThreadsFollowAnAddAndItsUndo()
    {
        using var fixture = new WindowFixture();
        var (window, tab, session) = await OpenAsync(fixture, null, ThreeParagraphs());
        var pane = Open(window, tab);
        Assert.Empty(pane.Rows);
        Assert.Equal(WriteStrings.CommentsNone, pane.NoticeText);

        await AddAsync(window, session, tab, 1, 0, 5, "look here");
        Settle(window, pane);
        Assert.Single(pane.Rows);
        Assert.Equal("look here", pane.Rows[0].Text);
        Assert.Equal("Ann Test", pane.Rows[0].Author);
        Assert.Null(pane.NoticeText);

        Assert.True(window.RunCommand(WriteCommandIds.Undo));
        WindowFixture.Pump();
        Settle(window, pane);
        Assert.Empty(pane.Rows);
        Assert.Equal(WriteStrings.CommentsNone, pane.NoticeText);

        Assert.True(window.RunCommand(WriteCommandIds.Redo));
        WindowFixture.Pump();
        Settle(window, pane);
        Assert.Single(pane.Rows);
    }

    [AvaloniaFact]
    public async Task AReplyIsShownUnderItsParent()
    {
        using var fixture = new WindowFixture();
        var (window, tab, session) = await OpenAsync(fixture, null, ThreeParagraphs());
        await AddAsync(window, session, tab, 0, 0, 5, "first");
        await AddAsync(window, session, tab, 2, 0, 7, "second");
        var firstId = Comments(tab).Single(c => CommentText.PlainText(c) == "first").Id;
        Assert.NotNull(window.ActiveView!.ApplyOperation(ed => ed.ReplyToComment(firstId, "answer", new CommentAuthor("Bob", "B"))));
        var pane = Open(window, tab);

        Assert.Equal(["first", "answer", "second"], pane.Rows.Select(r => r.Text).ToArray());
        Assert.Equal([false, true, false], pane.Rows.Select(r => r.IsReply).ToArray());
        Assert.Equal("Bob", pane.Rows[1].Author);
        Assert.Equal(2, RowBorders(pane).Count(b => !b.Classes.Contains("reply")));
        Assert.Single(RowBorders(pane), b => b.Classes.Contains("reply"));
    }

    [AvaloniaFact]
    public async Task TheStateOfAThreadIsShownAfterAResolveAndItsUndoAndRedoWithNoOtherEdit()
    {
        using var fixture = new WindowFixture();
        var (window, tab, session) = await OpenAsync(fixture, null, ThreeParagraphs());
        await AddAsync(window, session, tab, 0, 0, 5, "first");
        var pane = Open(window, tab);
        Assert.False(pane.Rows[0].Done);
        var id = Comments(tab).Single().Id;

        // The operation goes through the session as the view's commands do: nothing asks the pane to read but the session's own word that the document changed.
        Assert.NotNull(session.Apply(e => e.SetCommentResolved(id, true), 0));
        Settle(window, pane);
        Assert.True(pane.Rows[0].Done);
        Assert.Contains("resolved", BorderOf(pane, "first").Classes);

        Assert.NotNull(session.Apply(e => e.History.Undo(), 0));
        Settle(window, pane);
        Assert.False(pane.Rows[0].Done);
        Assert.DoesNotContain("resolved", BorderOf(pane, "first").Classes);

        // With the filter on open threads only, the resolved one leaves the list and its undo brings it back.
        ((CheckBox)pane.ControlOf("PART_ShowResolved")!).IsChecked = false;
        Settle(window, pane);
        Assert.Single(pane.Rows);
        Assert.NotNull(session.Apply(e => e.History.Redo(), 0));
        Settle(window, pane);
        Assert.Empty(pane.Rows);
        Assert.NotNull(session.Apply(e => e.History.Undo(), 0));
        Settle(window, pane);
        Assert.Single(pane.Rows);
    }

    [AvaloniaFact]
    public async Task ResolveDimsAndTheFilterHidesIt()
    {
        using var fixture = new WindowFixture();
        var (window, tab, session) = await OpenAsync(fixture, null, ThreeParagraphs());
        await AddAsync(window, session, tab, 0, 0, 5, "first");
        await AddAsync(window, session, tab, 2, 0, 7, "second");
        var pane = Open(window, tab);
        Assert.Equal(2, pane.Rows.Count);

        Press(Buttons(pane, WriteStrings.CommentsResolve).First());
        Settle(window, pane);
        Assert.True(pane.Rows[0].Done);
        Assert.False(pane.Rows[1].Done);
        var done = BorderOf(pane, "first");
        var open = BorderOf(pane, "second");
        Assert.Contains("resolved", done.Classes);
        Assert.True(done.Opacity < 1);
        Assert.DoesNotContain("resolved", open.Classes);
        Assert.Equal(1, open.Opacity);
        Assert.Single(Buttons(pane, WriteStrings.CommentsReopen));

        // The filter hides the resolved thread; with every thread resolved it says so.
        ((CheckBox)pane.ControlOf("PART_ShowResolved")!).IsChecked = false;
        Settle(window, pane);
        Assert.Equal(["second"], pane.Rows.Select(r => r.Text).ToArray());
        Press(Buttons(pane, WriteStrings.CommentsResolve).First());
        Settle(window, pane);
        Assert.Empty(pane.Rows);
        Assert.Equal(WriteStrings.CommentsAllResolved, pane.NoticeText);

        ((CheckBox)pane.ControlOf("PART_ShowResolved")!).IsChecked = true;
        Settle(window, pane);
        Assert.Equal(2, pane.Rows.Count);
        Assert.All(pane.Rows, r => Assert.True(r.Done));
    }

    [AvaloniaFact]
    public async Task PostingCommitsThroughTheOperationAndOneUndoRemovesIt()
    {
        using var fixture = new WindowFixture();
        var (window, tab, session) = await OpenAsync(fixture, null, ThreeParagraphs());
        window.Settings.SetAuthor("Ann Test", "AT");
        Select(session, tab, 0, 6, 10);
        Assert.True(await window.BeginAddCommentAsync());
        WindowFixture.Pump();
        var pane = window.CommentsOf(tab)!;
        Assert.True(pane.IsComposerOpen);
        Assert.Equal(CommentPostKind.Add, pane.ComposerKind);

        var box = (TextBox)pane.ControlOf("PART_Composer")!;
        box.Text = "posted";
        WindowFixture.Pump();
        var revision = tab.Docx.Model.Edits.Revision;
        Press(pane.ControlOf("PART_Post")!);
        Settle(window, pane);

        Assert.False(pane.IsComposerOpen);
        Assert.True(tab.Docx.Model.Edits.Revision > revision);
        Assert.Equal(["posted"], Comments(tab).Select(CommentText.PlainText).ToArray());
        Assert.Equal("Ann Test", Comments(tab)[0].Author);
        Assert.Equal(["posted"], pane.Rows.Select(r => r.Text).ToArray());

        // One undo takes the comment (and its markers) away: the post was one history step.
        Assert.True(window.RunCommand(WriteCommandIds.Undo));
        WindowFixture.Pump();
        Settle(window, pane);
        Assert.Empty(Comments(tab));
        Assert.Empty(pane.Rows);
        Assert.False(session.Editor.History.CanUndo);
    }

    [AvaloniaFact]
    public async Task ControlEnterPostsAndAnEmptyTextDoesNot()
    {
        using var fixture = new WindowFixture();
        var (window, tab, session) = await OpenAsync(fixture, null, ThreeParagraphs());
        window.Settings.SetAuthor("Ann Test", "AT");
        Select(session, tab, 0, 0, 5);
        Assert.True(await window.BeginAddCommentAsync());
        WindowFixture.Pump();
        var pane = window.CommentsOf(tab)!;
        var box = (TextBox)pane.ControlOf("PART_Composer")!;

        // Empty: Post is disabled with its reason and the key says so and posts nothing.
        var post = (Button)pane.ControlOf("PART_Post")!;
        Assert.False(post.IsEnabled);
        Assert.Equal(WriteStrings.CommentsEmptyText, AutomationProperties.GetHelpText(post));
        KeyDown(box, Key.Enter, KeyModifiers.Control);
        Assert.Empty(Comments(tab));
        Assert.True(pane.IsComposerOpen);

        box.Text = "by key";
        WindowFixture.Pump();
        Assert.True(post.IsEnabled);
        KeyDown(box, Key.Enter, KeyModifiers.Meta);
        Settle(window, pane);
        Assert.Equal(["by key"], Comments(tab).Select(CommentText.PlainText).ToArray());
        Assert.False(pane.IsComposerOpen);
    }

    [AvaloniaFact]
    public async Task TheMenuLeavesTheKeysOfTheDocumentToTheComposerSoCmdReturnPostsAndNeverBreaksThePage()
    {
        using var fixture = new WindowFixture();
        var (window, tab, session) = await OpenAsync(fixture, null, ThreeParagraphs());
        window.Settings.SetAuthor("Ann Test", "AT");
        Select(session, tab, 0, 0, 5);
        var menu = (Raffica.Write.Platform.MacOS.IWriteMenuWindow)window;
        window.Ribbon.RefreshCommandStates();
        Assert.True(menu.CanRun(WriteCommandIds.PageBreak), "the page view has the keyboard: the key equivalent of the menu item runs");
        Assert.True(menu.CanRun(WriteCommandIds.Bold));

        Assert.True(await window.BeginAddCommentAsync());
        WindowFixture.Pump();
        var pane = window.CommentsOf(tab)!;
        var box = (TextBox)pane.ControlOf("PART_Composer")!;
        box.Focus();
        WindowFixture.Pump();
        Assert.True(box.IsFocused, "the composer has the keyboard");

        // A native key equivalent is handled before the app's key handlers, so the items that own a chord the box needs (Cmd+Return is the page break and the post chord) must be off while the box has the keyboard.
        Assert.False(menu.CanRun(WriteCommandIds.PageBreak));
        Assert.False(menu.CanRun(WriteCommandIds.Bold));
        Assert.False(menu.CanRun(WriteCommandIds.LinkInsert));
        Assert.False(menu.CanRun(WriteCommandIds.Paste));
        Assert.True(menu.CanRun(WriteCommandIds.ZoomIn));

        // With the item off the key reaches the box: the comment is posted and the document has no page break.
        var blocks = tab.Docx.Model.Body.Blocks.Count;
        box.Text = "post me";
        WindowFixture.Pump();
        KeyDown(box, Key.Enter, KeyModifiers.Meta);
        Settle(window, pane);
        Assert.Equal(["post me"], Comments(tab).Select(CommentText.PlainText).ToArray());
        Assert.Equal(blocks, tab.Docx.Model.Body.Blocks.Count);
        Assert.Equal(["alpha beta", "gamma delta", "epsilon zeta"], BodyText(tab).Split('|'));

        // Back on the page the items run again.
        window.ActiveView!.Focus();
        WindowFixture.Pump();
        Assert.True(menu.CanRun(WriteCommandIds.PageBreak));
    }

    [AvaloniaFact]
    public async Task EscCancelsTheComposerAndKeepsTheText()
    {
        using var fixture = new WindowFixture();
        var (window, tab, session) = await OpenAsync(fixture, null, ThreeParagraphs());
        window.Settings.SetAuthor("Ann Test", "AT");
        Select(session, tab, 0, 0, 5);
        Assert.True(await window.BeginAddCommentAsync());
        WindowFixture.Pump();
        var pane = window.CommentsOf(tab)!;
        var box = (TextBox)pane.ControlOf("PART_Composer")!;
        box.Text = "half a thought";
        WindowFixture.Pump();

        KeyDown(box, Key.Escape);
        Assert.False(pane.IsComposerOpen);
        Assert.Empty(Comments(tab));
        Assert.Equal("half a thought", pane.ComposerText);

        // The next new comment starts from what was typed.
        Select(session, tab, 1, 0, 5);
        Assert.True(await window.BeginAddCommentAsync());
        WindowFixture.Pump();
        Assert.True(pane.IsComposerOpen);
        Assert.Equal("half a thought", pane.ComposerText);
    }

    [AvaloniaFact]
    public async Task ACommentWithFormattedTextIsReadOnlyWithAReason()
    {
        using var fixture = new WindowFixture();
        var (window, tab, session) = await OpenAsync(fixture, null, ThreeParagraphs());
        await AddAsync(window, session, tab, 0, 0, 5, "plain one");
        await AddAsync(window, session, tab, 1, 0, 5, "bold one");
        var bold = Comments(tab).Single(c => CommentText.PlainText(c) == "bold one");
        var run = bold.Content.Blocks.OfType<Paragraph>().SelectMany(p => p.Inlines.OfType<Run>()).First(r => r.Content.OfType<TextContent>().Any());
        run.Properties.SetFlag(System.Xml.Linq.XName.Get("b", "http://schemas.openxmlformats.org/wordprocessingml/2006/main"), true);
        tab.Docx.Model.Edits.Raise();
        var pane = Open(window, tab);

        Assert.True(pane.Rows[0].IsPlain);
        Assert.False(pane.Rows[1].IsPlain);
        var edits = Buttons(pane, WriteStrings.CommentsEdit).ToList();
        Assert.True(edits[0].IsEnabled);
        Assert.False(edits[1].IsEnabled);
        Assert.Equal(WriteStrings.ReasonCommentNotPlain, AutomationProperties.GetHelpText(edits[1]));
        Assert.Contains(pane.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == WriteStrings.CommentsReadOnly);
        Press(edits[1]);
        Assert.False(pane.IsComposerOpen);
    }

    [AvaloniaFact]
    public async Task AThousandsOfCommentsDoNotBuildThousandsOfControls()
    {
        using var fixture = new WindowFixture();
        var count = 5000;
        var comments = Enumerable.Range(1, count).Select(i => CommentXml(i, "c" + i.ToString(CultureInfo.InvariantCulture))).ToArray();
        var paragraphs = Enumerable.Range(1, count).Select(i => Marked(i, "x ", "word")).ToArray();
        var (window, tab, _) = await OpenAsync(fixture, comments, paragraphs);
        var pane = Open(window, tab);

        Assert.Equal(CommentsSource.MaximumRows, pane.Rows.Count);
        Assert.Equal(WriteStrings.Fill(WriteStrings.CommentsTooMany, count, CommentsSource.MaximumRows), pane.NoticeText);
        Assert.Equal(1, pane.Source.Reads);
        var borders = RowBorders(pane);
        Assert.NotEmpty(borders);
        Assert.True(borders.Count < 200, $"{borders.Count} row controls for {count} comments");
        Assert.True(pane.RowsBuilt < 200, $"{pane.RowsBuilt} rows built");
        Assert.True(pane.GetVisualDescendants().Count() < 4000);
    }

    [AvaloniaFact]
    public async Task SelectingAThreadSelectsAndScrollsToItsRange()
    {
        using var fixture = new WindowFixture();
        var paragraphs = Enumerable.Range(0, 80).Select(i => i == 3 ? Marked(1, "one ", "near") : i == 78 ? Marked(2, "alpha ", "beta", " tail") : T("filler line " + i.ToString(CultureInfo.InvariantCulture))).ToArray();
        var (window, tab, session) = await OpenAsync(fixture, [CommentXml(1, "near"), CommentXml(2, "far")], paragraphs);
        var pane = Open(window, tab);
        Assert.Equal(2, pane.Rows.Count);
        Caret(session, tab, 0, 0);
        var before = window.ActiveView!.CurrentPage;

        Choose(pane, 1);
        await WindowFixture.WaitAsync(() => !window.ActiveView!.IsShowPending);
        var selection = session.Selection!.Value;
        Assert.Same(P(tab, 78), selection.Start.Paragraph);
        Assert.Equal(6, selection.Start.Offset);
        Assert.Equal(10, selection.End.Offset);
        Assert.True(window.ActiveView.CurrentPage > before, "the view scrolled to the range");
    }

    [AvaloniaFact]
    public async Task ACaretInsideARangeSelectsItsThread()
    {
        using var fixture = new WindowFixture();
        var (window, tab, session) = await OpenAsync(
            fixture,
            [CommentXml(1, "one"), CommentXml(2, "two"), CommentXml(3, "three")],
            Marked(1, "a ", "word"),
            Marked(2, "bb ", "second", " end"),
            Marked(3, "c ", "third"));
        var pane = Open(window, tab);
        Assert.Equal(3, pane.Rows.Count);

        Caret(session, tab, 1, 6);
        Assert.True(pane.CaretSync.IsPending, "the lookup waits for the caret to pause");
        var caret = session.Caret;
        pane.CaretSync.Flush();
        WindowFixture.Pump();
        Assert.Equal(1, pane.SelectedIndex);
        Assert.Equal(caret, session.Caret);

        // A caret outside every range leaves the row as it is; one in another range moves it.
        Caret(session, tab, 1, 2);
        pane.CaretSync.Flush();
        Assert.Equal(1, pane.SelectedIndex);
        Caret(session, tab, 2, 3);
        pane.CaretSync.Flush();
        WindowFixture.Pump();
        Assert.Equal(2, pane.SelectedIndex);
    }

    [AvaloniaFact]
    public async Task ChoosingTheOuterOfTwoNestedThreadsKeepsItWhileTheCaretStaysInItsRange()
    {
        using var fixture = new WindowFixture();

        // The inner range ends where the outer one ends: the caret at the end of the chosen range is in both.
        var nested = "<w:r><w:t xml:space=\"preserve\">a </w:t></w:r><w:commentRangeStart w:id=\"1\"/><w:r><w:t xml:space=\"preserve\">out </w:t></w:r><w:commentRangeStart w:id=\"2\"/><w:r><w:t>inner</w:t></w:r><w:commentRangeEnd w:id=\"2\"/><w:commentRangeEnd w:id=\"1\"/>"
            + "<w:r><w:commentReference w:id=\"1\"/></w:r><w:r><w:commentReference w:id=\"2\"/></w:r>";
        var (window, tab, session) = await OpenAsync(fixture, [CommentXml(1, "outer"), CommentXml(2, "inner")], nested, T("tail"));
        var pane = Open(window, tab);
        Assert.Equal(["outer", "inner"], pane.Rows.Select(r => r.Text).ToArray());

        Choose(pane, 0);
        await WindowFixture.WaitAsync(() => !window.ActiveView!.IsShowPending);
        Assert.Equal(0, pane.SelectedIndex);
        pane.CaretSync.Flush();
        WindowFixture.Pump();
        Assert.Equal(0, pane.SelectedIndex);

        // A real caret move into the inner range takes the inner thread, and one out of both leaves it.
        Caret(session, tab, 0, 8);
        pane.CaretSync.Flush();
        WindowFixture.Pump();
        Assert.Equal(1, pane.SelectedIndex);
        Caret(session, tab, 0, 3);
        pane.CaretSync.Flush();
        WindowFixture.Pump();
        Assert.Equal(0, pane.SelectedIndex);
    }

    [AvaloniaFact]
    public async Task TextTypedForANewCommentSurvivesOpeningAReply()
    {
        using var fixture = new WindowFixture();
        var (window, tab, session) = await OpenAsync(fixture, [CommentXml(1, "one")], Marked(1, "a ", "word"), T("two"));
        window.Settings.SetAuthor("Ann Test", "AT");
        Select(session, tab, 1, 0, 3);
        Assert.True(await window.BeginAddCommentAsync());
        WindowFixture.Pump();
        var pane = window.CommentsOf(tab)!;
        var box = (TextBox)pane.ControlOf("PART_Composer")!;
        box.Text = "half a thought";
        WindowFixture.Pump();

        Press(Buttons(pane, WriteStrings.CommentsReply).First());
        await WindowFixture.WaitAsync(() => pane.ComposerKind == CommentPostKind.Reply);
        Assert.Equal("half a thought", pane.ComposerText);
    }

    [AvaloniaFact]
    public async Task FocusLeavesTheComposerForALiveControlAfterPosting()
    {
        using var fixture = new WindowFixture();
        var (window, tab, session) = await OpenAsync(fixture, null, ThreeParagraphs());
        window.Settings.SetAuthor("Ann Test", "AT");
        Select(session, tab, 0, 6, 10);
        Assert.True(await window.BeginAddCommentAsync());
        WindowFixture.Pump();
        var pane = window.CommentsOf(tab)!;
        var box = (TextBox)pane.ControlOf("PART_Composer")!;
        box.Text = "posted";
        box.Focus();
        WindowFixture.Pump();
        Assert.True(box.IsFocused, "the composer has the focus before Post");
        Press(pane.ControlOf("PART_Post")!);
        Settle(window, pane);

        Assert.False(pane.IsComposerOpen);
        var focused = TopLevel.GetTopLevel(pane)!.FocusManager!.GetFocusedElement();
        Assert.NotNull(focused);
        Assert.False(ReferenceEquals(focused, box), "the hidden composer does not keep the focus");

        // The focus is on a control that is shown and can be typed in or moved from: the list or the page, never nothing.
        Assert.True(focused is Control { IsEffectivelyVisible: true, IsEffectivelyEnabled: true }, "the focus is on a live control");
        Assert.True(ReferenceEquals(focused, pane.ControlOf("PART_List")) || focused is Raffica.Write.Viewing.PageView, "the list or the page has the focus");
    }

    [AvaloniaFact]
    public async Task FocusGoesToThePageWhenTheComposerClosesAndNoListIsShown()
    {
        using var fixture = new WindowFixture();
        var (window, tab, session) = await OpenAsync(fixture, null, ThreeParagraphs());
        window.Settings.SetAuthor("Ann Test", "AT");
        Select(session, tab, 0, 6, 10);
        Assert.True(await window.BeginAddCommentAsync());
        WindowFixture.Pump();
        var pane = window.CommentsOf(tab)!;
        Assert.False(pane.ControlOf("PART_List")!.IsVisible, "there is no comment yet, so no list");

        // Esc closes the composer: a hidden list cannot take the focus, the page does.
        var box = (TextBox)pane.ControlOf("PART_Composer")!;
        box.Focus();
        WindowFixture.Pump();
        Assert.True(box.IsFocused, "the composer has the focus before Esc");
        box.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Escape });
        WindowFixture.Pump();
        Assert.False(pane.IsComposerOpen);
        Assert.IsType<Raffica.Write.Viewing.PageView>(TopLevel.GetTopLevel(pane)!.FocusManager!.GetFocusedElement());
    }

    // The window's own card and the ribbon as the opener: the host gives the focus back to the button that had it after the card closed, and the composer must still end up with the keyboard.
    private static async Task FocusAButtonOfTheRibbonAsync(WriteWindow window)
    {
        // The ribbon's band is built two frames after the first page: wait for a button to exist.
        static bool Usable(Button b) => b.Focusable && b.IsEffectivelyVisible && b.IsEffectivelyEnabled;
        await WindowFixture.WaitAsync(() => window.Ribbon.Band.GetVisualDescendants().OfType<Button>().Any(Usable));
        var button = window.Ribbon.Band.GetVisualDescendants().OfType<Button>().First(Usable);
        button.Focus();
        WindowFixture.Pump();
        Assert.True(button.IsKeyboardFocusWithin, "the opener has the focus");
    }

    private static async Task AnswerTheAuthorCardAsync(WriteWindow window, string name)
    {
        await WindowFixture.WaitAsync(() => window.Host.ActiveDialog is not null);
        var dialog = window.Host.ActiveDialog!;
        dialog.GetVisualDescendants().OfType<TextBox>().Single(b => b.Name == "PART_Name").Text = name;
        WindowFixture.Pump();
        dialog.GetVisualDescendants().Concat(((StackPanel)dialog.Footer!).Children).OfType<Button>().First(b => b.Name == "PART_Ok").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }

    private static async Task WaitForTheComposerAsync(WriteWindow window, WriteTab tab)
    {
        await WindowFixture.WaitAsync(() => window.CommentsOf(tab)?.IsComposerOpen == true);
        var pane = window.CommentsOf(tab)!;

        // Let everything the close of the card posted run (the host's focus restore, the window's own focus rule).
        for (var i = 0; i < 5; i++)
        {
            WindowFixture.Pump();
            await Task.Delay(20);
        }

        var focused = TopLevel.GetTopLevel(pane)!.FocusManager!.GetFocusedElement();
        Assert.True(focused is TextBox { Name: "PART_Composer" }, "the composer has the keyboard, not " + focused?.GetType().Name);
    }

    [AvaloniaFact]
    public async Task TheComposerHasTheKeyboardAfterTheAuthorCardWithTheRealCardAndTheClosedPane()
    {
        using var fixture = new WindowFixture();
        var (window, tab, session) = await OpenAsync(fixture, null, ThreeParagraphs());
        Select(session, tab, 0, 6, 10);
        Assert.Null(window.CommentsOf(tab));
        Assert.Null(window.AuthorCardOverride);
        await FocusAButtonOfTheRibbonAsync(window);

        Assert.True(window.RunCommand(WriteCommandIds.CommentAdd));
        await AnswerTheAuthorCardAsync(window, "Cy Writer");
        await WaitForTheComposerAsync(window, tab);
        Assert.Equal("Cy Writer", window.Settings.App.AuthorName);
        await window.Settings.FlushAsync();
    }

    [AvaloniaFact]
    public async Task TheComposerHasTheKeyboardAfterAReplyAndTheAuthorCardWithTheClosedPane()
    {
        using var fixture = new WindowFixture();
        var (window, tab, session) = await OpenAsync(fixture, [CommentXml(1, "one")], Marked(1, "a ", "word"), T("two"));
        Caret(session, tab, 0, 3);
        Assert.Null(window.CommentsOf(tab));
        await FocusAButtonOfTheRibbonAsync(window);

        Assert.True(window.RunCommand(WriteCommandIds.CommentReply));
        await AnswerTheAuthorCardAsync(window, "Cy Writer");
        await WaitForTheComposerAsync(window, tab);
        Assert.Equal(CommentPostKind.Reply, window.CommentsOf(tab)!.ComposerKind);
        await window.Settings.FlushAsync();
    }

    [AvaloniaFact]
    public async Task TheComposerHasTheKeyboardWithTheAuthorKnownAndTheClosedPane()
    {
        using var fixture = new WindowFixture();
        var (window, tab, session) = await OpenAsync(fixture, null, ThreeParagraphs());
        window.Settings.SetAuthor("Ann Test", "AT");
        Select(session, tab, 0, 6, 10);
        Assert.Null(window.CommentsOf(tab));
        await FocusAButtonOfTheRibbonAsync(window);

        Assert.True(window.RunCommand(WriteCommandIds.CommentAdd));
        await WaitForTheComposerAsync(window, tab);
    }

    [AvaloniaFact]
    public async Task TypingAfterTheCardGoesIntoTheComposerAndNotTheDocument()
    {
        using var fixture = new WindowFixture();
        var (window, tab, session) = await OpenAsync(fixture, null, ThreeParagraphs());
        Select(session, tab, 0, 6, 10);
        var before = BodyText(tab);
        await FocusAButtonOfTheRibbonAsync(window);

        Assert.True(window.RunCommand(WriteCommandIds.CommentAdd));
        await AnswerTheAuthorCardAsync(window, "Cy Writer");
        await WaitForTheComposerAsync(window, tab);

        window.KeyTextInput("note");
        WindowFixture.Pump();
        var pane = window.CommentsOf(tab)!;
        Assert.Equal("note", pane.ComposerText);
        Assert.Equal(before, BodyText(tab));
        await window.Settings.FlushAsync();
    }

    [AvaloniaFact]
    public async Task ControlEnterAfterTheCardPostsTheCommentAndInsertsNoPageBreak()
    {
        using var fixture = new WindowFixture();
        var (window, tab, session) = await OpenAsync(fixture, null, ThreeParagraphs());
        Select(session, tab, 0, 6, 10);
        var before = BodyText(tab);
        await FocusAButtonOfTheRibbonAsync(window);

        Assert.True(window.RunCommand(WriteCommandIds.CommentAdd));
        await AnswerTheAuthorCardAsync(window, "Cy Writer");
        await WaitForTheComposerAsync(window, tab);
        window.KeyTextInput("note");
        window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.Control);
        window.KeyReleaseQwerty(PhysicalKey.Enter, RawInputModifiers.Control);
        WindowFixture.Pump();

        var pane = window.CommentsOf(tab)!;
        Settle(window, pane);
        Assert.Equal(["note"], Comments(tab).Select(CommentText.PlainText).ToArray());
        Assert.Equal(before, BodyText(tab));
        Assert.DoesNotContain(tab.Docx.Model.Body.Blocks.OfType<Paragraph>().SelectMany(p => p.Inlines.OfType<Run>()).SelectMany(r => r.Content), c => c is BreakContent);
        await window.Settings.FlushAsync();
    }

    private static string BodyText(WriteTab tab) => string.Join("|", tab.Docx.Model.Body.Blocks.OfType<Paragraph>().Select(p => ParagraphProjection.Build(p, ProjectionHost.Plain).Text.Replace("￼", string.Empty, StringComparison.Ordinal)));

    [AvaloniaFact]
    public async Task AnUnreadableCommentsPartShowsItsReasonAndTakesNoComment()
    {
        using var fixture = new WindowFixture();
        var path = WriteWithComments(fixture.Folder, "broken.docx", [CommentXml(1, "x")], T("alpha beta"));
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            Patch(zip, "word/comments.xml", _ => "<w:comments " + Namespaces + "><w:comment w:id=\"1\"><w:p><w:r><w:t>broken");
        }

        var (window, tab, session) = await OpenFileAsync(fixture, path);
        window.Settings.SetAuthor("Ann Test", "AT");
        Select(session, tab, 0, 0, 5);
        var pane = Open(window, tab);

        // The pane says why there are no rows, and a new comment is refused with the same reason, in both languages.
        Assert.Empty(pane.Rows);
        Assert.Equal(WriteStrings.ReasonCommentCommentsPartUnreadable, pane.NoticeText);
        Assert.False(pane.BeginAdd());
        Assert.False(pane.IsComposerOpen);
        Assert.Equal(WriteStrings.ReasonCommentCommentsPartUnreadable, window.ActiveView!.CommentAddReason());
        var current = CultureInfo.CurrentUICulture;
        try
        {
            foreach (var language in new[] { "en", "de" })
            {
                CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
                Assert.False(string.IsNullOrWhiteSpace(CommentWording.ReasonText(CommentRefusal.CommentsPartUnreadable)));
            }
        }
        finally
        {
            CultureInfo.CurrentUICulture = current;
        }

        Assert.Null(tab.Docx.Model.Comments);
        Assert.True(tab.Docx.Model.CommentsUnreadable);
    }

    [AvaloniaFact]
    public async Task TheComposerTakesAtMostTheCapOfCharacters()
    {
        using var fixture = new WindowFixture();
        var (window, tab, session) = await OpenAsync(fixture, null, ThreeParagraphs());
        window.Settings.SetAuthor("Ann Test", "AT");
        Select(session, tab, 0, 6, 10);
        Assert.True(await window.BeginAddCommentAsync());
        WindowFixture.Pump();
        var box = (TextBox)window.CommentsOf(tab)!.ControlOf("PART_Composer")!;
        Assert.Equal(CommentsPane.MaxCommentLength, box.MaxLength);
        Assert.InRange(box.MaxLength, 1, 1_000_000);
    }

    [AvaloniaFact]
    public async Task AComposerThatNeverGotTheKeyboardStopsWaitingWhenThePaneIsHidden()
    {
        using var fixture = new WindowFixture();
        var (window, tab, session) = await OpenAsync(fixture, null, ThreeParagraphs());
        window.Settings.SetAuthor("Ann Test", "AT");
        Select(session, tab, 0, 6, 10);

        // The box cannot take the keyboard when it opens (as behind a card), so the composer waits for it.
        window.ShowComments();
        var pane = window.CommentsOf(tab)!;
        var box = (TextBox)pane.ControlOf("PART_Composer")!;
        box.Focusable = false;
        Assert.True(pane.BeginAdd());
        Assert.True(pane.IsWaitingForFocus, "the composer waits for the keyboard");

        pane.Hidden();
        Assert.False(pane.IsWaitingForFocus);
        box.Focusable = true;
        WindowFixture.Pump();
        pane.RetryComposerFocus();
        Assert.False(box.IsFocused, "a hidden pane takes no focus later");
    }

    [AvaloniaFact]
    public async Task TheFirstReplyAsksForTheAuthorOnce()
    {
        using var fixture = new WindowFixture();
        var (window, tab, session) = await OpenAsync(fixture, [CommentXml(1, "one")], Marked(1, "a ", "word"), T("two"));
        var asks = 0;
        window.AuthorCardOverride = (_, _) =>
        {
            asks++;
            return Task.FromResult<(string Name, string Initials)?>(("Cy Writer", "CW"));
        };
        Caret(session, tab, 1, 0);
        var pane = Open(window, tab);
        Assert.Equal(string.Empty, window.Settings.App.AuthorName);

        Press(Buttons(pane, WriteStrings.CommentsReply).First());
        await WindowFixture.WaitAsync(() => pane.IsComposerOpen);
        Assert.Equal(1, asks);
        Assert.Equal("Cy Writer", window.Settings.App.AuthorName);
        Assert.Equal("CW", window.Settings.App.AuthorInitials);
        Assert.Equal(CommentPostKind.Reply, pane.ComposerKind);

        // The answer is posted as the author of the reply and the card is not asked again.
        var box = (TextBox)pane.ControlOf("PART_Composer")!;
        box.Text = "a reply";
        WindowFixture.Pump();
        Press(pane.ControlOf("PART_Post")!);
        Settle(window, pane);
        Assert.Equal(["one", "a reply"], pane.Rows.Select(r => r.Text).ToArray());
        Assert.Equal("Cy Writer", pane.Rows[1].Author);
        Press(Buttons(pane, WriteStrings.CommentsReply).First());
        await WindowFixture.WaitAsync(() => pane.IsComposerOpen);
        Assert.Equal(1, asks);
        await window.Settings.FlushAsync();
    }

    [AvaloniaFact]
    public async Task CancellingTheAuthorCardAbortsTheReplyAndWritesNothing()
    {
        using var fixture = new WindowFixture();
        var (window, tab, session) = await OpenAsync(fixture, [CommentXml(1, "one")], Marked(1, "a ", "word"), T("two"));
        var asks = 0;
        window.AuthorCardOverride = (_, _) =>
        {
            asks++;
            return Task.FromResult<(string Name, string Initials)?>(null);
        };
        Caret(session, tab, 1, 0);
        var pane = Open(window, tab);
        var revision = tab.Docx.Model.Edits.Revision;

        Press(Buttons(pane, WriteStrings.CommentsReply).First());
        await WindowFixture.WaitAsync(() => asks == 1);
        await Task.Delay(50);
        WindowFixture.Pump();
        Assert.False(pane.IsComposerOpen);
        Assert.Equal(string.Empty, window.Settings.App.AuthorName);
        Assert.Equal(revision, tab.Docx.Model.Edits.Revision);
        Assert.Single(Comments(tab));

        // Adding a comment asks again (nothing was saved) and Cancel aborts that too.
        Select(session, tab, 1, 0, 3);
        Assert.False(await window.BeginAddCommentAsync());
        Assert.Equal(2, asks);
        Assert.False(pane.IsComposerOpen);
    }

    [AvaloniaFact]
    public async Task AHiddenPaneReadsNothing()
    {
        using var fixture = new WindowFixture();
        var (window, tab, session) = await OpenAsync(fixture, [CommentXml(1, "one")], Marked(1, "a ", "word"), T("two"));
        Caret(session, tab, 1, 0);
        var pane = Open(window, tab);
        window.ShowRightPane(RightPane.None);
        WindowFixture.Pump();
        var (reads, refreshes) = (pane.Source.Reads, pane.RefreshCount);

        Assert.NotNull(window.ActiveView!.ApplyOperation(ed => ed.InsertText(new TextRange(session.Caret!.Value, session.Caret!.Value), "x")));
        pane.RequestRefresh();
        Caret(session, tab, 0, 1);
        Assert.False(pane.Refresh.IsPending);
        Assert.False(pane.CaretSync.IsPending);
        await Task.Delay(300);
        WindowFixture.Pump();
        Assert.Equal(reads, pane.Source.Reads);
        Assert.Equal(refreshes, pane.RefreshCount);

        // Shown again, the pane reads once and shows the document as it is.
        window.ShowComments();
        WindowFixture.Pump();
        Assert.Equal(reads + 1, pane.Source.Reads);
    }

    [AvaloniaFact]
    public async Task TypingWithThePaneOpenDoesNotRebuildTheRows()
    {
        using var fixture = new WindowFixture();
        var (window, tab, session) = await OpenAsync(
            fixture,
            [CommentXml(1, "one"), CommentXml(2, "two"), CommentXml(3, "three")],
            Marked(1, "a ", "word"),
            Marked(2, "b ", "word"),
            Marked(3, "c ", "word"),
            T("tail"));
        Caret(session, tab, 3, 4);
        var pane = Open(window, tab);
        Assert.Equal(3, pane.Rows.Count);
        var list = (ListBox)pane.ControlOf("PART_List")!;
        Choose(pane, 1);
        Caret(session, tab, 3, 4);
        var (built, rebuilds, reads, revision) = (pane.RowsBuilt, pane.Rebuilds, pane.Source.Reads, tab.Docx.Model.Edits.Revision);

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
    }

    [AvaloniaFact]
    public async Task AStaleRowIsRefusedAndTheListIsReadAgain()
    {
        using var fixture = new WindowFixture();
        var (window, tab, session) = await OpenAsync(fixture, [CommentXml(1, "one")], Marked(1, "a ", "word"), T("two"));
        Caret(session, tab, 1, 0);
        var pane = Open(window, tab);
        var resolve = Buttons(pane, WriteStrings.CommentsResolve).First();

        // The comment is deleted behind the pane's back (no refresh has run): the row's button does nothing and says so.
        Assert.NotNull(window.ActiveView!.ApplyOperation(ed => ed.DeleteComment(1)));
        Press(resolve);
        Assert.Equal(WriteStrings.NoteCommentRowStale, window.Status.Hint);
        Assert.Empty(pane.Rows);
        Assert.Empty(Comments(tab));
    }

    [AvaloniaFact]
    public async Task TwoCommentsWithOneNumberAreToldApartByObject()
    {
        using var fixture = new WindowFixture();
        var (window, tab, session) = await OpenAsync(
            fixture,
            [CommentXml(7, "first"), CommentXml(7, "second")],
            Marked(7, "a ", "word"),
            Marked(7, "b ", "word"));
        Caret(session, tab, 1, 0);
        var pane = Open(window, tab);
        Assert.Equal(CommentProblem.DuplicateId, pane.Rows[1].Problem);

        // Resolve on the second row must never touch the first comment that has the number.
        Press(Buttons(pane, WriteStrings.CommentsResolve).Last());
        Assert.Equal(WriteStrings.CommentProblemDuplicateId, window.Status.Hint);
        Assert.All(Comments(tab), c => Assert.False(c.Done));

        // The first one acts on itself.
        Press(Buttons(pane, WriteStrings.CommentsResolve).First());
        Settle(window, pane);
        Assert.True(Comments(tab)[0].Done);
        Assert.False(Comments(tab)[1].Done);
    }

    [AvaloniaTheory]
    [InlineData(ThemeMode.Light)]
    [InlineData(ThemeMode.Dark)]
    public async Task TheProblemOfASelectedRowCanBeRead(ThemeMode mode)
    {
        try
        {
            using var fixture = new WindowFixture();
            var (window, tab, session) = await OpenAsync(fixture, [CommentXml(1, "lonely")], T("alpha"), "<w:r><w:commentReference w:id=\"1\"/></w:r>");
            ShellTheme.Apply(Application.Current!, mode, AppInk.Write, forceHighContrast: false);

            // The test app has no styles of the app's own.
            window.Styles.Add(new StyleInclude((Uri?)null) { Source = new Uri("avares://RafficaWrite/Styles/CommentsPane.axaml") });
            Caret(session, tab, 0, 0);
            var pane = Open(window, tab);
            var list = pane.GetVisualDescendants().OfType<ListBox>().Single();
            list.SelectedIndex = 0;
            WindowFixture.Pump();
            window.UpdateLayout();
            var row = Assert.IsType<ListBoxItem>(list.ContainerFromIndex(0));
            Assert.True(row.IsSelected);

            // Before it is selected the line is the colour of a problem.
            list.SelectedIndex = -1;
            WindowFixture.Pump();
            var danger = Solid((IBrush?)Application.Current!.FindResource(Application.Current!.ActualThemeVariant, "Raffica.Brush.Danger"));
            var problem = row.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Text == WriteStrings.CommentProblemNoMarkers);

            Assert.Equal(danger, Solid(problem.Foreground));
            list.SelectedIndex = 0;
            WindowFixture.Pump();
            window.UpdateLayout();

            static Color Solid(IBrush? brush) => Assert.IsType<ISolidColorBrush>(brush, exactMatch: false).Color;
            var tint = Solid((IBrush?)Application.Current!.FindResource(Application.Current!.ActualThemeVariant, "Raffica.Brush.Tint"));
            Assert.Equal(Application.Current!.ActualThemeVariant, problem.ActualThemeVariant);
            Assert.Equal(tint, Solid(row.GetVisualDescendants().OfType<ContentPresenter>().First().Background));
            Assert.InRange(Contrast(Solid(problem.Foreground), tint), 4.5, 21);
        }
        finally
        {
            ShellTheme.Apply(Application.Current!, ThemeMode.Light, AppInk.Write, forceHighContrast: false);
        }
    }

    // The contrast ratio of WCAG 2.
    private static double Contrast(Color a, Color b)
    {
        static double Channel(byte value)
        {
            var c = value / 255.0;
            return c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
        }

        static double Luminance(Color c) => (0.2126 * Channel(c.R)) + (0.7152 * Channel(c.G)) + (0.0722 * Channel(c.B));
        var (x, y) = (Luminance(a), Luminance(b));
        return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05);
    }

    [AvaloniaFact]
    public async Task ARowWithAProblemShowsItsReasonInBothLanguages()
    {
        using var fixture = new WindowFixture();
        var (window, tab, session) = await OpenAsync(fixture, [CommentXml(1, "lonely")], T("alpha"), "<w:r><w:commentReference w:id=\"1\"/></w:r>");
        Caret(session, tab, 0, 0);
        var pane = Open(window, tab);
        Assert.Equal(CommentProblem.NoMarkers, pane.Rows[0].Problem);
        Assert.Contains(pane.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == WriteStrings.CommentProblemNoMarkers);

        var current = CultureInfo.CurrentUICulture;
        try
        {
            foreach (var language in new[] { "en", "de" })
            {
                CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
                var words = Enum.GetValues<CommentProblem>().Where(p => p != CommentProblem.None).Select(CommentWording.ProblemReason).ToList();
                Assert.All(words, w => Assert.False(string.IsNullOrWhiteSpace(w)));
                Assert.Equal(words.Count, words.Distinct().Count());
                Assert.Null(CommentWording.ProblemReason(CommentProblem.None));
                var reasons = Enum.GetValues<CommentRefusal>().Where(r => r != CommentRefusal.None).Select(CommentWording.ReasonText).ToList();
                Assert.All(reasons, w => Assert.False(string.IsNullOrWhiteSpace(w)));
                Assert.Equal(reasons.Count, reasons.Distinct().Count());
            }
        }
        finally
        {
            CultureInfo.CurrentUICulture = current;
        }
    }

    [AvaloniaFact]
    public async Task ASaveDisablesTheControlsWithAReason()
    {
        using var fixture = new WindowFixture();
        var (window, tab, session) = await OpenAsync(fixture, [CommentXml(1, "one")], Marked(1, "a ", "word"), T("two"));
        Caret(session, tab, 1, 0);
        var pane = Open(window, tab);
        window.Settings.SetAuthor("Ann Test", "AT");
        Select(session, tab, 1, 0, 3);
        Assert.True(await window.BeginAddCommentAsync());
        ((TextBox)pane.ControlOf("PART_Composer")!).Text = "x";
        WindowFixture.Pump();

        using (session.BeginSave())
        {
            pane.RefreshButtons();
            foreach (var button in new[] { WriteStrings.CommentsReply, WriteStrings.CommentsResolve, WriteStrings.CommentsEdit, WriteStrings.CommentsDelete }.SelectMany(t => Buttons(pane, t)))
            {
                Assert.False(button.IsEnabled, (string?)button.Content);
                Assert.Equal(WriteStrings.ReasonEditSaving, AutomationProperties.GetHelpText(button));
            }

            var post = (Button)pane.ControlOf("PART_Post")!;
            Assert.False(post.IsEnabled);
            Assert.Equal(WriteStrings.ReasonEditSaving, AutomationProperties.GetHelpText(post));

            // Nothing is read while the save holds the document.
            var reads = pane.Source.Reads;
            pane.RequestRefresh();
            pane.Refresh.Flush();
            Assert.Equal(reads, pane.Source.Reads);
        }
    }

    [AvaloniaFact]
    public async Task TheDateIsShownAsTheFileHasItWithNoConversionInBothPanes()
    {
        using var fixture = new WindowFixture();
        var (window, tab, _) = await OpenAsync(fixture, [CommentXml(1, "dated", date: "2026-03-05T14:32:00+05:00")], Marked(1, "a ", "word"));
        var expected = new DateTime(2026, 3, 5, 14, 32, 0).ToString("g", CultureInfo.CurrentCulture);
        var pane = Open(window, tab);
        Assert.Equal(expected, CommentWording.Date(pane.Rows[0]));
        Assert.Contains(pane.GetVisualDescendants().OfType<TextBlock>(), t => t.Text != null && t.Text.StartsWith(expected, StringComparison.Ordinal));

        var revisionRow = new RevisionRow(0, RevisionKind.Insert, null, RevisionTarget.Content, "Ann", DateTimeOffset.Parse("2026-01-01T23:15:00+05:00", CultureInfo.InvariantCulture), string.Empty, RevisionSupport.Supported, StoryRef.Body);
        Assert.Equal(new DateTime(2026, 1, 1, 23, 15, 0).ToString("g", CultureInfo.CurrentCulture), RevisionRowWording.Date(revisionRow));
        Assert.Equal(string.Empty, RevisionRowWording.Date(revisionRow with { Date = null }));
    }

    [AvaloniaFact]
    public async Task NothingOfTheCommentsPaneExistsBeforeItIsAsked()
    {
        using var fixture = new WindowFixture();
        var (window, tab, session) = await OpenAsync(fixture, [CommentXml(1, "one")], Marked(1, "a ", "word"));
        Caret(session, tab, 0, 1);
        Assert.Null(window.CommentsOf(tab));
        Assert.Null(window.AuthorCardOverride);
        Assert.Equal(string.Empty, window.Settings.App.AuthorName);
        window.ShowRightPane(RightPane.Formatting);
        WindowFixture.Pump();
        Assert.Null(window.CommentsOf(tab));
        Assert.False(window.IsCommentsOpen);
    }

    [AvaloniaFact]
    public async Task ThePaneHasAccessibleNamesAndReachesF6()
    {
        using var fixture = new WindowFixture();
        var (window, tab, session) = await OpenAsync(fixture, [CommentXml(1, "one")], Marked(1, "a ", "word"), T("two"));
        Caret(session, tab, 1, 0);
        var pane = Open(window, tab);
        Assert.Equal(WriteStrings.CommentsTitle, window.FormattingHost.Title);
        Assert.Equal(WriteStrings.CommentsTitle, AutomationProperties.GetName(pane.ControlOf("PART_List")!));
        Assert.Equal(WriteStrings.CommentsShowResolved, AutomationProperties.GetName(pane.ControlOf("PART_ShowResolved")!));
        Assert.Equal(WriteStrings.CommentsComposerLabel, AutomationProperties.GetName(pane.ControlOf("PART_Composer")!));
        Assert.Equal(WriteStrings.CommentsPost, AutomationProperties.GetName(pane.ControlOf("PART_Post")!));
        var buttons = pane.GetVisualDescendants().OfType<Button>().Where(b => b.Tag is not null).ToList();
        Assert.Equal(4, buttons.Count);
        Assert.All(buttons, b => Assert.Contains("Ann", AutomationProperties.GetName(b), StringComparison.Ordinal));
        Assert.All(RowBorders(pane), b => Assert.False(string.IsNullOrWhiteSpace(AutomationProperties.GetName(b))));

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
}
