using Avalonia;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Raffica.Core.Text;
using Raffica.Write;
using Raffica.Write.Editing;
using Raffica.Write.Model;
using Raffica.Write.Viewing;
using Raffica.WriteApp.Tests.Commands;
using Xunit;
using TextPosition = Raffica.Write.Model.TextPosition;

namespace Raffica.WriteApp.Tests.Viewing;

/// <summary>
/// Following a link in the page view (milestone 4.5c): only the command key with a click on the characters of a link follows it, an address only after the card, a place by going there; the hand cursor shows only with the
/// key held, and a pointer that moves without it reads nothing.
/// </summary>
public sealed class PageViewLinkTests : IDisposable
{
    private const string Web = "https://example.org/page";
    private const string Line = "Go to the example page now.";

    private static readonly TimeSpan GateTimeout = TimeSpan.FromSeconds(60);
    private readonly string _folder = Directory.CreateTempSubdirectory("raffica-write-links-").FullName;

    public void Dispose()
    {
        try
        {
            Directory.Delete(_folder, recursive: true);
        }
        catch (IOException)
        {
            // The system cleans the temp folder.
        }
    }

    private sealed class Follower
    {
        public List<ExternalLink> Asked { get; } = [];

        public List<Uri> Launched { get; } = [];

        public List<string> Notes { get; } = [];

        // Null: every card answers at once with Open.
        public TaskCompletionSource<bool>? Card { get; set; }

        public void Attach(PageView view)
        {
            view.ConfirmOpenLink = link =>
            {
                Asked.Add(link);
                return Card?.Task ?? Task.FromResult(true);
            };
            view.LinkLauncher = Launched.Add;
            view.StructureNote += Notes.Add;
        }
    }

    private static string R(string text) => $"<w:r><w:t xml:space=\"preserve\">{text}</w:t></w:r>";

    private async Task<ViewHarness> OpenAsync(params string[] paragraphs)
    {
        var path = StyledDocx.Write(_folder, Guid.NewGuid().ToString("N") + ".docx", StyledDocx.StylesWithHeading2, paragraphs.Length > 0 ? paragraphs : [R(Line), R("Second paragraph.")]);
        var harness = new ViewHarness(path, 900, 1000);
        harness.View.Runner.LeaseWaitTimeout = GateTimeout;
        harness.View.Runner.Start();
        await ViewHarness.WaitAsync(() => harness.View.Runner.FullModelReady || harness.View.Runner.IsFaulted, 30000);
        Assert.True(harness.View.Runner.FullModelReady);
        var layout = harness.View.Runner.PageLayout;
        await ViewHarness.WaitAsync(() => layout.IsComplete, 30000);
        return harness;
    }

    private static Paragraph P(ViewHarness h, int index) => (Paragraph)h.View.Tab.Docx.Model.Body.Blocks[index];

    private static TextPosition At(ViewHarness h, int paragraph, int offset) => new(StoryRef.Body, P(h, paragraph), offset);

    private static void Link(ViewHarness h, int paragraph, int from, int to, string address)
    {
        var text = ParagraphProjection.Build(P(h, paragraph), ProjectionHost.Plain).Text[from..to];
        Assert.NotNull(h.View.ApplyOperation(ed => ed.InsertLink(new TextRange(At(h, paragraph, from), At(h, paragraph, to)), text, new LinkDestination(address, null))));
        ViewHarness.Pump();
    }

    // A caret at the start of the second paragraph: a click that places the caret would move it away.
    private static EditSession Park(ViewHarness h, int paragraph = 1)
    {
        var session = h.View.Tab.EnsureEditor();
        session.SetSelection(new TextRange(At(h, paragraph, 0), At(h, paragraph, 0)));
        h.View.Focus();
        ViewHarness.Pump();
        return session;
    }

    // The middle of a part of the character at the offset (0 its left edge, 1 its right edge), in view coordinates.
    private static Point Character(ViewHarness h, int paragraph, int offset, double fraction = 0.5)
    {
        var left = h.View.CaretBounds(At(h, paragraph, offset))!.Value;
        var right = h.View.CaretBounds(At(h, paragraph, offset + 1))!.Value;
        return new Point(left.X + ((right.X - left.X) * fraction), left.Center.Y);
    }

    private static KeyModifiers CommandKey(ViewHarness h) => h.View.MacOsKeys ? KeyModifiers.Meta : KeyModifiers.Control;

    private static void CommandClick(ViewHarness h, Point point, int clicks = 1)
    {
        h.View.HandlePress(point, clicks, CommandKey(h), rightButton: false);
        ViewHarness.Pump();
    }

    [AvaloniaFact]
    public async Task APlainClickOnlyPlacesTheCaret()
    {
        using var h = await OpenAsync();
        Link(h, 0, 10, 17, Web);
        var session = Park(h);
        var follower = new Follower();
        follower.Attach(h.View);

        h.View.HandlePress(Character(h, 0, 12), 1, KeyModifiers.None, rightButton: false);
        ViewHarness.Pump();

        Assert.Same(P(h, 0), session.Caret!.Value.Paragraph);
        Assert.InRange(session.Caret!.Value.Offset, 12, 13);
        Assert.Empty(follower.Asked);
        Assert.Empty(follower.Launched);

        // A right click with the command key follows nothing either.
        h.View.HandlePress(Character(h, 0, 12), 1, CommandKey(h), rightButton: true);
        ViewHarness.Pump();
        Assert.Empty(follower.Asked);
    }

    [AvaloniaFact]
    public async Task CtrlClickOnAWebLinkShowsTheCardAndLaunchesOnlyAfterOpen()
    {
        using var h = await OpenAsync();
        Link(h, 0, 10, 17, Web);
        var session = Park(h);
        var follower = new Follower { Card = new TaskCompletionSource<bool>() };
        follower.Attach(h.View);

        CommandClick(h, Character(h, 0, 12));

        Assert.Equal(Web, Assert.Single(follower.Asked).Url);
        Assert.Empty(follower.Launched);
        Assert.Same(P(h, 1), session.Caret!.Value.Paragraph);

        follower.Card.SetResult(true);
        await ViewHarness.WaitAsync(() => follower.Launched.Count > 0);
        Assert.Equal(Web, Assert.Single(follower.Launched).OriginalString);

        // Cancel opens nothing.
        follower.Card = new TaskCompletionSource<bool>();
        CommandClick(h, Character(h, 0, 10, 0.2));
        follower.Card.SetResult(false);
        ViewHarness.Pump();
        Assert.Equal(2, follower.Asked.Count);
        Assert.Single(follower.Launched);

        // The last character, also on its right half.
        follower.Card = null;
        CommandClick(h, Character(h, 0, 16, 0.8));
        Assert.Equal(3, follower.Asked.Count);
    }

    [AvaloniaFact]
    public async Task TwoLinksSideBySideEachFollowTheirOwnCharacters()
    {
        using var h = await OpenAsync();
        Link(h, 0, 10, 13, "https://example.org/a");
        Link(h, 0, 13, 17, "https://example.org/b");
        Park(h);
        var follower = new Follower();
        follower.Attach(h.View);

        CommandClick(h, Character(h, 0, 12, 0.8));
        CommandClick(h, Character(h, 0, 13, 0.2));

        Assert.Equal(["https://example.org/a", "https://example.org/b"], follower.Asked.Select(l => l.Url).ToArray());
    }

    [AvaloniaFact]
    public async Task CtrlClickBesideTheLinkTextFollowsNothing()
    {
        // A paragraph that is a link from its start to its end, and one with a link in the middle.
        using var h = await OpenAsync(R("whole line"), R(Line), R("Last."));
        Link(h, 0, 0, 10, Web);
        Link(h, 1, 10, 17, Web);
        Park(h, 2);
        var follower = new Follower();
        follower.Attach(h.View);
        var start = h.View.CaretBounds(At(h, 0, 0))!.Value;
        var end = h.View.CaretBounds(At(h, 0, 10))!.Value;
        var last = h.View.CaretBounds(At(h, 2, 5))!.Value;

        foreach (var point in new[]
        {
            new Point(start.X - 12, start.Center.Y),
            new Point(end.X + 3, end.Center.Y),
            new Point(end.X + 150, end.Center.Y),
            Character(h, 1, 9, 0.8),
            Character(h, 1, 17, 0.2),
            new Point(end.X - 5, last.Bottom + 200),
        })
        {
            Park(h, 2);
            CommandClick(h, point);
            Assert.True(follower.Asked.Count == 0, point.ToString());
        }

        // The click does what a click does: the caret went to the nearest place.
        Assert.Empty(follower.Launched);
        Assert.Empty(follower.Notes);
    }

    [AvaloniaFact]
    public async Task OnTheMacTheCommandKeyFollowsAndControlDoesNot()
    {
        using var h = await OpenAsync();
        Link(h, 0, 10, 17, Web);
        Park(h);
        var follower = new Follower();
        follower.Attach(h.View);
        h.View.MacOsKeys = true;

        h.View.HandlePress(Character(h, 0, 12), 1, KeyModifiers.Control, rightButton: false);
        Assert.Empty(follower.Asked);
        h.View.HandlePress(Character(h, 0, 12), 1, KeyModifiers.Meta, rightButton: false);
        Assert.Single(follower.Asked);

        h.View.MacOsKeys = false;
        h.View.HandlePress(Character(h, 0, 12), 1, KeyModifiers.Meta, rightButton: false);
        Assert.Single(follower.Asked);
        h.View.HandlePress(Character(h, 0, 12), 1, KeyModifiers.Control, rightButton: false);
        Assert.Equal(2, follower.Asked.Count);
    }

    [AvaloniaFact]
    public async Task CtrlClickOnATocEntryGoesToTheHeading()
    {
        const string begin = "<w:r><w:fldChar w:fldCharType=\"begin\"/></w:r><w:r><w:instrText xml:space=\"preserve\"> TOC \\o \"1-3\" \\h </w:instrText></w:r><w:r><w:fldChar w:fldCharType=\"separate\"/></w:r>";
        const string end = "<w:r><w:fldChar w:fldCharType=\"end\"/></w:r>";
        using var h = await OpenAsync(
            begin + "<w:hyperlink w:anchor=\"_Toc1\">" + R("Chapter one") + "</w:hyperlink>",
            "<w:hyperlink w:anchor=\"_Toc2\">" + R("Chapter two") + "</w:hyperlink>" + end,
            R("Text between."),
            "<w:pPr><w:pStyle w:val=\"Heading1\"/></w:pPr><w:bookmarkStart w:id=\"1\" w:name=\"_Toc1\"/>" + R("Chapter one") + "<w:bookmarkEnd w:id=\"1\"/>");
        var session = Park(h, 2);
        var follower = new Follower();
        follower.Attach(h.View);

        CommandClick(h, Character(h, 0, 3));

        Assert.Same(P(h, 3), session.Selection!.Value.Start.Paragraph);
        Assert.Same(P(h, 3), session.Selection!.Value.End.Paragraph);
        Assert.Empty(follower.Asked);
        Assert.Empty(follower.Notes);

        // An entry whose bookmark is gone says so and stays.
        Park(h, 2);
        CommandClick(h, Character(h, 1, 3));
        Assert.Same(P(h, 2), session.Caret!.Value.Paragraph);
        Assert.Equal([WriteStrings.NoteBookmarkMissing], follower.Notes);
    }

    [AvaloniaFact]
    public async Task ARefusedTargetShowsANoteAndLaunchesNothing()
    {
        using var h = await OpenAsync(R(Line), R("Second paragraph."), "<w:hyperlink r:id=\"rIdNone\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\">" + R("no relationship") + "</w:hyperlink>");
        Link(h, 0, 10, 17, Web);
        var session = Park(h);
        var follower = new Follower();
        follower.Attach(h.View);

        // The address of a link from elsewhere (the editor itself writes only what the gate accepts).
        var model = h.View.Tab.Docx.Model;
        var link = P(h, 0).Inlines.OfType<Hyperlink>().Single();
        link.RelationshipId = model.Links.Add(StoryRef.Body, "file:///C:/secret.txt");

        CommandClick(h, Character(h, 0, 12));
        Park(h);
        CommandClick(h, Character(h, 2, 3));

        Assert.Equal([WriteStrings.NoteLinkNotOpened, WriteStrings.NoteLinkNotOpened], follower.Notes);
        Assert.Empty(follower.Asked);
        Assert.Empty(follower.Launched);
        Assert.Same(P(h, 1), session.Caret!.Value.Paragraph);
    }

    [AvaloniaFact]
    public async Task ASecondClickQueuesNoSecondCard()
    {
        using var h = await OpenAsync();
        Link(h, 0, 10, 17, Web);
        var session = Park(h);
        var follower = new Follower { Card = new TaskCompletionSource<bool>() };
        follower.Attach(h.View);

        CommandClick(h, Character(h, 0, 12));
        CommandClick(h, Character(h, 0, 12));
        CommandClick(h, Character(h, 0, 12), clicks: 2);

        Assert.Single(follower.Asked);
        Assert.Same(P(h, 1), session.Caret!.Value.Paragraph);
        follower.Card.SetResult(true);
        await ViewHarness.WaitAsync(() => follower.Launched.Count > 0);
        Assert.Single(follower.Launched);

        // The card is gone: the next click asks again.
        follower.Card = null;
        CommandClick(h, Character(h, 0, 12));
        Assert.Equal(2, follower.Asked.Count);
    }

    [AvaloniaFact]
    public async Task TheHandCursorNeedsTheCommandKey()
    {
        using var h = await OpenAsync();
        Link(h, 0, 10, 17, Web);
        Park(h);
        var link = Character(h, 0, 12);
        var beside = Character(h, 0, 3);
        var raw = h.View.MacOsKeys ? RawInputModifiers.Meta : RawInputModifiers.Control;
        var key = h.View.MacOsKeys ? PhysicalKey.MetaLeft : PhysicalKey.ControlLeft;

        void Move(Point point, RawInputModifiers modifiers)
        {
            h.Window.MouseMove(h.View.TranslatePoint(point, h.Window)!.Value, modifiers);
            ViewHarness.Pump();
        }

        Move(link, RawInputModifiers.None);
        Assert.Equal(StandardCursorType.Ibeam, h.View.CursorTypeNow);
        Move(link, raw);
        Assert.Equal(StandardCursorType.Hand, h.View.CursorTypeNow);
        Move(beside, raw);
        Assert.Equal(StandardCursorType.Ibeam, h.View.CursorTypeNow);

        // The key alone, with the pointer resting over the link.
        Move(link, RawInputModifiers.None);
        h.Window.KeyPressQwerty(key, raw);
        ViewHarness.Pump();
        Assert.Equal(StandardCursorType.Hand, h.View.CursorTypeNow);
        h.Window.KeyReleaseQwerty(key, RawInputModifiers.None);
        ViewHarness.Pump();
        Assert.Equal(StandardCursorType.Ibeam, h.View.CursorTypeNow);
    }

    [AvaloniaFact]
    public async Task APointerMoveWithoutTheKeyReadsNoModel()
    {
        using var h = await OpenAsync("<w:hyperlink w:anchor=\"x\">" + R("a link of the file") + "</w:hyperlink>", R("Second paragraph."));
        var point = Character(h, 0, 3);

        for (var i = 0; i < 20; i++)
        {
            h.Window.MouseMove(h.View.TranslatePoint(point + new Point(i, 0), h.Window)!.Value, RawInputModifiers.None);
            h.Window.MouseMove(h.View.TranslatePoint(point, h.Window)!.Value, RawInputModifiers.Shift);
        }

        ViewHarness.Pump();
        Assert.Equal(0, h.View.LinkLookups);
        Assert.Null(h.View.Tab.Editor);

        // With the key it reads, and the hand shows before the first caret, without making an editing session.
        h.Window.MouseMove(h.View.TranslatePoint(point + new Point(1, 0), h.Window)!.Value, h.View.MacOsKeys ? RawInputModifiers.Meta : RawInputModifiers.Control);
        ViewHarness.Pump();
        Assert.True(h.View.LinkLookups > 0);
        Assert.Equal(StandardCursorType.Hand, h.View.CursorTypeNow);
        Assert.Null(h.View.Tab.Editor);
    }

    private sealed class FakeClipboard : IEditClipboard
    {
        public ClipboardContent? Content { get; set; }

        public Task<ClipboardContent?> ReadAsync() => Task.FromResult(Content);

        public Task<bool> WriteAsync(ClipboardContent content)
        {
            Content = content;
            return Task.FromResult(true);
        }
    }

    [AvaloniaFact]
    public async Task APasteThatTurnsALinkIntoTextSaysSo()
    {
        var clipboard = new FakeClipboard();
        using (var source = await OpenAsync())
        {
            Link(source, 0, 10, 17, Web);
            var from = Park(source);
            from.SetSelection(new TextRange(At(source, 0, 0), At(source, 0, Line.Length)));
            source.View.EditClipboard = clipboard;
            Assert.True(await source.View.RunEditCommandAsync(Raffica.Write.Commands.WriteCommandIds.Copy));
        }

        using var h = await OpenAsync();
        Park(h);
        var follower = new Follower();
        follower.Attach(h.View);
        h.View.EditClipboard = clipboard;

        Assert.True(await h.View.RunEditCommandAsync(Raffica.Write.Commands.WriteCommandIds.Paste));
        ViewHarness.Pump();

        Assert.Empty(P(h, 1).Inlines.OfType<Hyperlink>());
        Assert.Equal([WriteStrings.NotePasteLinksAsText], follower.Notes);
    }

    [AvaloniaFact]
    public async Task APasteOfALinkIntoABlockControlOfOneParagraphSaysSo()
    {
        const string control = "<w:sdt><w:sdtPr><w:text/></w:sdtPr><w:sdtContent><w:p><w:r><w:t>inside</w:t></w:r></w:p></w:sdtContent></w:sdt>";
        using var h = await OpenAsync(R(Line), "<w:r><w:t>Before.</w:t></w:r></w:p>" + control + "<w:p><w:r><w:t>After.</w:t></w:r>");
        Link(h, 0, 10, 17, Web);
        var session = Park(h, 0);
        var clipboard = new FakeClipboard();
        h.View.EditClipboard = clipboard;
        session.SetSelection(new TextRange(At(h, 0, 0), At(h, 0, Line.Length)));
        Assert.True(await h.View.RunEditCommandAsync(Raffica.Write.Commands.WriteCommandIds.Copy));
        var inside = (Paragraph)((ContentControlBlock)h.View.Tab.Docx.Model.Body.Blocks[2]).Content[0];
        var at = new TextPosition(StoryRef.Body, inside, 6);
        session.SetSelection(new TextRange(at, at));
        var follower = new Follower();
        follower.Attach(h.View);

        Assert.True(await h.View.RunEditCommandAsync(Raffica.Write.Commands.WriteCommandIds.Paste));
        ViewHarness.Pump();

        var pasted = (Paragraph)((ContentControlBlock)h.View.Tab.Docx.Model.Body.Blocks[2]).Content[0];
        Assert.Empty(pasted.Inlines.OfType<Hyperlink>());
        Assert.Equal([WriteStrings.NotePasteLinksAsText], follower.Notes);
    }
}
