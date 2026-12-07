using System.IO.Compression;
using System.Text;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using Raffica.Write;
using Raffica.Write.Documents;
using Raffica.Write.Editing;
using Raffica.Write.Model;
using Raffica.Write.Viewing;
using Xunit;

namespace Raffica.WriteApp.Tests.Viewing;

/// <summary>The caret announcement of the page view (milestone 4.8, Task 8): one announcement per navigation key, none for typing and undo, nothing before the first key.</summary>
public sealed class PageViewAnnounceTests : IDisposable
{
    private static readonly TimeSpan GateTimeout = TimeSpan.FromSeconds(60);
    private static readonly RawInputModifiers Command = OperatingSystem.IsMacOS() ? RawInputModifiers.Meta : RawInputModifiers.Control;
    // The key that makes words: Ctrl on Windows and Linux, Option on macOS (where the command key moves to the line ends: EditingKeys.For).
    private static readonly RawInputModifiers WordKey = OperatingSystem.IsMacOS() ? RawInputModifiers.Alt : RawInputModifiers.Control;
    private readonly string _folder = Directory.CreateTempSubdirectory("raffica-write-announce-").FullName;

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

    // The real first delay is 120 ms; a test that must see the state inside it makes it long, so that CPU load cannot let the timer fire early.
    private static readonly TimeSpan LongFirstDelay = TimeSpan.FromSeconds(2);

    private async Task<ViewHarness> OpenAsync(bool immediate = true)
    {
        var harness = new ViewHarness(Document(["Hello brave world", "Second paragraph here"]), 900, 1000);
        harness.View.Runner.LeaseWaitTimeout = GateTimeout;
        harness.View.Runner.Start();
        await ViewHarness.WaitAsync(() => harness.View.Runner.FullModelReady || harness.View.Runner.IsFaulted, 30000);
        Assert.True(harness.View.Runner.FullModelReady);
        var layout = harness.View.Runner.PageLayout;
        await ViewHarness.WaitAsync(() => layout.IsComplete || layout.LaidOutPages >= 1, 30000);
        harness.View.FirstAnnouncementDelay = immediate ? TimeSpan.Zero : LongFirstDelay;

        return harness;
    }

    private static void Stroke(ViewHarness h, PhysicalKey key, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        h.Window.KeyPressQwerty(key, modifiers);
        h.Window.KeyReleaseQwerty(key, modifiers);
        ViewHarness.Pump();
    }

    private static EditSession Place(ViewHarness h, int paragraph, int offset)
    {
        var session = h.View.Tab.EnsureEditor();
        _ = session.Selection;
        var position = new TextPosition(StoryRef.Body, P(h, paragraph), offset);
        session.SetSelection(new TextRange(position, position));
        h.View.Focus();
        return session;
    }

    private static Paragraph P(ViewHarness h, int index) => (Paragraph)h.View.Tab.Docx.Model.Body.Blocks[index];

    private static TextBlock? LiveRegionOf(PageView view) => view.GetVisualChildren().OfType<TextBlock>().FirstOrDefault(t => AutomationProperties.GetLiveSetting(t) != AutomationLiveSetting.Off);

    [AvaloniaFact]
    public async Task ANavigationKeyRaisesOneAnnouncement()
    {
        using var h = await OpenAsync();
        Place(h, 0, 0);

        Stroke(h, PhysicalKey.ArrowRight);
        Assert.Equal(1, h.View.AnnouncementCount);
        Assert.Equal("H", h.View.LastAnnouncement);
        Assert.Equal("H", h.View.LiveRegionText);

        // One key, one announcement: the next key says the next character, and a key that moves nothing says nothing.
        Stroke(h, PhysicalKey.ArrowRight);
        Assert.Equal(2, h.View.AnnouncementCount);
        Assert.Equal("e", h.View.LastAnnouncement);
        Place(h, 1, 21);
        Stroke(h, PhysicalKey.ArrowRight);
        Assert.Equal(2, h.View.AnnouncementCount);
    }

    [AvaloniaFact]
    public async Task TheNavigationKeysAnnounceWhatTheirMovesPass()
    {
        using var h = await OpenAsync();
        Place(h, 0, 0);

        Stroke(h, PhysicalKey.ArrowRight, WordKey);
        Assert.Equal("Hello", h.View.LastAnnouncement);

        Stroke(h, PhysicalKey.ArrowRight, RawInputModifiers.Shift);
        Assert.Equal(WriteStrings.Fill(WriteStrings.AnnounceSelectedFormat, "b"), h.View.LastAnnouncement);

        // Back over what was selected: the text leaves the selection.
        Stroke(h, PhysicalKey.ArrowLeft, RawInputModifiers.Shift);
        Assert.Equal(WriteStrings.Fill(WriteStrings.AnnounceUnselectedFormat, "b"), h.View.LastAnnouncement);

        Place(h, 0, 3);
        Stroke(h, PhysicalKey.ArrowDown);
        Assert.Equal("Second paragraph here", h.View.LastAnnouncement);

        // A selection that a plain arrow collapses says nothing.
        Place(h, 0, 0);
        Stroke(h, PhysicalKey.ArrowRight, RawInputModifiers.Shift);
        var count = h.View.AnnouncementCount;
        Stroke(h, PhysicalKey.ArrowRight);
        Assert.Equal(count, h.View.AnnouncementCount);
    }

    [AvaloniaFact]
    public async Task TypingAndUndoAnnounceNothing()
    {
        using var h = await OpenAsync();
        Place(h, 0, 5);

        h.Window.KeyTextInput("x");
        ViewHarness.Pump();
        Stroke(h, PhysicalKey.Backspace);
        h.Window.KeyTextInput("y");
        ViewHarness.Pump();
        Stroke(h, PhysicalKey.Z, Command);
        Stroke(h, PhysicalKey.Y, Command);
        Stroke(h, PhysicalKey.Enter);

        Assert.Equal(0, h.View.AnnouncementCount);
        Assert.False(h.View.HasAnnouncer);
    }

    [AvaloniaFact]
    public async Task NothingIsCreatedBeforeTheFirstNavigationKey()
    {
        using var h = await OpenAsync();
        Assert.False(h.View.HasAnnouncer);
        Assert.Null(LiveRegionOf(h.View));

        // A caret placed (a click makes the session) is no navigation key.
        Place(h, 0, 2);
        ViewHarness.Pump();
        Assert.False(h.View.HasAnnouncer);
        Assert.Equal(0, h.View.AnnouncementCount);
        Assert.Null(LiveRegionOf(h.View));

        Stroke(h, PhysicalKey.ArrowRight);
        Assert.True(h.View.HasAnnouncer);
        Assert.NotNull(LiveRegionOf(h.View));
    }

    [AvaloniaFact]
    public async Task StartupCreatesNoAnnouncerWork()
    {
        // The window of the app: a document is opened, shown and laid out, a caret is placed and text typed; no navigation key was pressed, so no live region and no text exist.
        using var fixture = new WindowFixture();
        var window = fixture.Show();
        var tab = Assert.IsType<Opened>(await window.Flow.OpenAsync(Document(["Hello brave world"]))).Tab;
        tab.Runner.LeaseWaitTimeout = GateTimeout;
        tab.Runner.Start();
        await WindowFixture.WaitAsync(() => tab.Runner.FullModelReady);
        var view = window.ActiveView!;
        await WindowFixture.WaitAsync(() => view.FirstSharpPageShown);
        WindowFixture.Pump();
        Assert.False(view.HasAnnouncer);
        Assert.Equal(0, view.AnnouncementCount);
        Assert.Null(LiveRegionOf(view));

        view.Focus();
        window.KeyTextInput("x");
        WindowFixture.Pump();
        Assert.False(view.HasAnnouncer);
    }

    [AvaloniaFact]
    public void TheFirstAnnouncementDelayIs120MillisecondsInProduction()
    {
        using var untouched = new ViewHarness(Document(["Hello"]), 900, 1000);

        Assert.Equal(TimeSpan.FromMilliseconds(120), untouched.View.FirstAnnouncementDelay);
    }

    [AvaloniaFact]
    public async Task TheFirstAnnouncementWaitsOnceForAReaderToFindTheLiveRegion()
    {
        using var h = await OpenAsync(immediate: false);
        Place(h, 0, 0);

        Stroke(h, PhysicalKey.ArrowRight);
        Assert.Equal("H", h.View.LastAnnouncement);
        Assert.Null(h.View.LiveRegionText);
        await ViewHarness.WaitAsync(() => h.View.LiveRegionText == "H", 10000);

        // Afterwards each announcement is at once.
        Stroke(h, PhysicalKey.ArrowRight);
        Assert.Equal("e", h.View.LiveRegionText);

        Assert.Equal(2, h.View.LiveRegionSpeaks);
    }

    [AvaloniaFact]
    public async Task AKeyInsideTheFirstDelayOnlyReplacesThePendingText()
    {
        using var h = await OpenAsync(immediate: false);
        Place(h, 0, 0);
        Stroke(h, PhysicalKey.ArrowRight);
        Stroke(h, PhysicalKey.ArrowRight);
        Stroke(h, PhysicalKey.ArrowRight);

        // The reader cannot find the region yet: nothing is spoken at once, the newest text waits.
        Assert.Equal("l", h.View.LastAnnouncement);
        Assert.Equal(0, h.View.LiveRegionSpeaks);
        Assert.Null(h.View.LiveRegionText);

        // After the delay the one firing speaks the newest text, once.
        await ViewHarness.WaitAsync(() => h.View.LiveRegionText is not null, 10000);
        await Task.Delay(300);
        ViewHarness.Pump();
        Assert.Equal("l", h.View.LiveRegionText);
        Assert.Equal(1, h.View.LiveRegionSpeaks);

        // Later keys are spoken at once.
        Stroke(h, PhysicalKey.ArrowRight);
        Assert.Equal("l", h.View.LastAnnouncement);
        Assert.Equal(2, h.View.LiveRegionSpeaks);
    }

    private static void Select(ViewHarness h, int anchorParagraph, int anchorOffset, int caretParagraph, int caretOffset)
    {
        var session = h.View.Tab.EnsureEditor();
        _ = session.Selection;
        session.SetSelection(new TextRange(new TextPosition(StoryRef.Body, P(h, anchorParagraph), anchorOffset), new TextPosition(StoryRef.Body, P(h, caretParagraph), caretOffset)));
        h.View.Focus();
    }

    [AvaloniaFact]
    public async Task AShrinkingSelectionAcrossParagraphsIsUnselectedAndAGrowingOneIsSelected()
    {
        using var h = await OpenAsync();
        var shift = RawInputModifiers.Shift;

        // Anchor in the first paragraph, caret at the start of the second: Shift+Left gives back the paragraph end.
        Select(h, 0, 6, 1, 0);
        Stroke(h, PhysicalKey.ArrowLeft, shift);
        Assert.Equal(WriteStrings.Fill(WriteStrings.AnnounceUnselectedFormat, WriteStrings.AnnounceParagraphEnd), h.View.LastAnnouncement);

        // The caret before the anchor (the selection was made backwards across paragraphs): Shift+Right shrinks it too.
        Select(h, 1, 3, 0, 16);
        Stroke(h, PhysicalKey.ArrowRight, shift);
        Assert.Equal(WriteStrings.Fill(WriteStrings.AnnounceUnselectedFormat, "d"), h.View.LastAnnouncement);

        // Growing: the caret at the end of the first paragraph, anchor before it: Shift+Right passes the paragraph end.
        Select(h, 0, 10, 0, 17);
        Stroke(h, PhysicalKey.ArrowRight, shift);
        Assert.Equal(WriteStrings.Fill(WriteStrings.AnnounceSelectedFormat, WriteStrings.AnnounceParagraphEnd), h.View.LastAnnouncement);

        // Growing across paragraphs backwards: the anchor in the second paragraph, the caret at its start moves up into the first.
        Select(h, 1, 5, 1, 0);
        Stroke(h, PhysicalKey.ArrowLeft, shift);
        Assert.Equal(WriteStrings.Fill(WriteStrings.AnnounceSelectedFormat, WriteStrings.AnnounceParagraphEnd), h.View.LastAnnouncement);
    }

    [AvaloniaFact]
    public async Task AnOrderThatCannotBeToldIsAGrowAndNeverUnselected()
    {
        using var h = await OpenAsync();
        var shift = RawInputModifiers.Shift;

        // The layout shows no caret box for a position of another paragraph, so the order of the anchor (second paragraph) and the caret (first) is unknown.
        h.View.CaretBoxSource = (_, _) => null;

        // Selected backwards from the second paragraph: Shift+Left grows the selection, the caret goes from 17 to 16. A guess that the anchor lies before it said "unselected".
        Select(h, 1, 3, 0, 17);
        Stroke(h, PhysicalKey.ArrowLeft, shift);
        Assert.Equal(WriteStrings.Fill(WriteStrings.AnnounceSelectedFormat, "d"), h.View.LastAnnouncement);

        // Shift+Right in the same state would shrink it, but nothing proves that, so it is not said to.
        Select(h, 1, 3, 0, 16);
        Stroke(h, PhysicalKey.ArrowRight, shift);
        Assert.Equal(WriteStrings.Fill(WriteStrings.AnnounceSelectedFormat, "d"), h.View.LastAnnouncement);

        // With the boxes known again, the same shrink is told as one.
        h.View.CaretBoxSource = null;
        Select(h, 1, 3, 0, 16);
        Stroke(h, PhysicalKey.ArrowRight, shift);
        Assert.Equal(WriteStrings.Fill(WriteStrings.AnnounceUnselectedFormat, "d"), h.View.LastAnnouncement);
    }

    [AvaloniaFact]
    public async Task CrossingTheAnchorIsANewSelectionAndNeverUnselected()
    {
        using var h = await OpenAsync();
        var word = RawInputModifiers.Shift | WordKey;

        // "Hello brave world": the anchor at 8, the caret at 11 (3 away); the word move goes to 6 (2 away on the other side): the text from the anchor is selected.
        Select(h, 0, 8, 0, 11);
        Stroke(h, PhysicalKey.ArrowLeft, word);
        Assert.Equal(WriteStrings.Fill(WriteStrings.AnnounceSelectedFormat, "br"), h.View.LastAnnouncement);

        // The same distance on the other side (2 and 2) is no shrink either.
        Select(h, 0, 8, 0, 10);
        Stroke(h, PhysicalKey.ArrowLeft, word);
        Assert.Equal(WriteStrings.Fill(WriteStrings.AnnounceSelectedFormat, "br"), h.View.LastAnnouncement);

        // Back to the anchor itself takes the whole selection out.
        Select(h, 0, 8, 0, 9);
        Stroke(h, PhysicalKey.ArrowLeft, RawInputModifiers.Shift);
        Assert.Equal(WriteStrings.Fill(WriteStrings.AnnounceUnselectedFormat, "a"), h.View.LastAnnouncement);
    }

    [AvaloniaFact]
    public async Task TheSameTextTwiceInARowStillChangesTheLiveRegion()
    {
        using var h = await OpenAsync();
        Place(h, 0, 2);

        // "Hello": the two l are passed one after the other.
        Stroke(h, PhysicalKey.ArrowRight);
        var l1 = LiveRegionOf(h.View)!.Text!;
        Stroke(h, PhysicalKey.ArrowRight);
        var l2 = LiveRegionOf(h.View)!.Text!;
        Assert.Equal("l", l1.TrimEnd());
        Assert.Equal("l", l2.TrimEnd());
        Assert.NotEqual(l1, l2);
    }

    [AvaloniaFact]
    public async Task TheLiveRegionIsOnePixelHiddenAndTakesNeitherFocusNorInput()
    {
        using var h = await OpenAsync();
        Place(h, 0, 0);
        Stroke(h, PhysicalKey.ArrowRight);
        var block = LiveRegionOf(h.View)!;

        Assert.Equal(1, block.Width);
        Assert.Equal(1, block.Height);
        Assert.Equal(0, block.Opacity);
        Assert.False(block.Focusable);
        Assert.False(block.IsHitTestVisible);
        Assert.Equal(AutomationLiveSetting.Assertive, AutomationProperties.GetLiveSetting(block));

        // For a reader it is a text element named with what to say.
        var peer = ControlAutomationPeer.CreatePeerForElement(block);
        Assert.Equal(AutomationControlType.Text, peer.GetAutomationControlType());
        Assert.Equal("H", peer.GetName());

        // The corner it sits in still belongs to the page view, and focus stays where it was.
        h.Window.UpdateLayout();
        Assert.Same(h.View, h.View.InputHitTest(new Point(0, 0)) is Visual hit ? hit.FindAncestorOfType<PageView>(includeSelf: true) : null);
        Assert.True(h.View.IsFocused);
        Assert.DoesNotContain(h.View.GetVisualChildren().OfType<TextBlock>(), c => c.Focusable);
    }

    [AvaloniaFact]
    public async Task TheAnnouncerReadsNoModelInTheRenderPass()
    {
        using var h = await OpenAsync();
        Place(h, 0, 0);
        Stroke(h, PhysicalKey.ArrowRight);
        var (count, text) = (h.View.AnnouncementCount, h.View.LiveRegionText);

        // Frames render the view without announcing anything and without touching the live region.
        for (var i = 0; i < 3; i++)
        {
            h.View.InvalidateVisual();
            _ = h.Capture();
        }

        Assert.Equal(count, h.View.AnnouncementCount);
        Assert.Equal(text, h.View.LiveRegionText);

        // And the code says so: only the navigation key calls Announce.
        var source = Path.Combine(RepoPaths.Root, "src", "Raffica.Write", "Viewing");
        foreach (var file in Directory.EnumerateFiles(source, "*.cs"))
        {
            var name = Path.GetFileName(file);
            if (name is "PageView.Keys.cs" or "PageView.Announce.cs")
            {
                continue;
            }

            Assert.DoesNotContain("Announce(", File.ReadAllText(file), StringComparison.Ordinal);
        }
    }

    private string Document(string[] paragraphs)
    {
        var path = Path.Combine(_folder, "announce.docx");
        var body = string.Concat(paragraphs.Select(p => $"<w:p><w:r><w:t>{p}</w:t></w:r></w:p>"));
        using (var stream = File.Create(path))
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create))
        {
            Entry(zip, "[Content_Types].xml", """
                <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
                <Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">
                  <Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/>
                  <Default Extension="xml" ContentType="application/xml"/>
                  <Override PartName="/word/document.xml" ContentType="application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml"/>
                </Types>
                """);
            Entry(zip, "_rels/.rels", """
                <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
                <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
                  <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="word/document.xml"/>
                </Relationships>
                """);
            Entry(zip, "word/document.xml", $"""
                <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
                <w:document xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main">
                  <w:body>
                    {body}
                    <w:sectPr>
                      <w:pgSz w:w="12240" w:h="15840"/>
                      <w:pgMar w:top="1440" w:right="1440" w:bottom="1440" w:left="1440" w:header="720" w:footer="720" w:gutter="0"/>
                    </w:sectPr>
                  </w:body>
                </w:document>
                """);
        }

        return path;
    }

    private static void Entry(ZipArchive zip, string name, string text)
    {
        var entry = zip.CreateEntry(name);
        using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(false));
        writer.Write(text.TrimStart());
    }
}
