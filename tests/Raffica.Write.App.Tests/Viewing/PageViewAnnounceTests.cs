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

    private async Task<ViewHarness> OpenAsync(bool immediate = true)
    {
        var harness = new ViewHarness(Document(["Hello brave world", "Second paragraph here"]), 900, 1000);
        harness.View.Runner.LeaseWaitTimeout = GateTimeout;
        harness.View.Runner.Start();
        await ViewHarness.WaitAsync(() => harness.View.Runner.FullModelReady || harness.View.Runner.IsFaulted, 30000);
        Assert.True(harness.View.Runner.FullModelReady);
        var layout = harness.View.Runner.PageLayout;
        await ViewHarness.WaitAsync(() => layout.IsComplete || layout.LaidOutPages >= 1, 30000);
        if (immediate)
        {
            harness.View.FirstAnnouncementDelay = TimeSpan.Zero;
        }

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

        Stroke(h, PhysicalKey.ArrowRight, Command);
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
    public async Task TheFirstAnnouncementWaitsOnceForAReaderToFindTheLiveRegion()
    {
        using var h = await OpenAsync(immediate: false);
        Place(h, 0, 0);

        Stroke(h, PhysicalKey.ArrowRight);
        Assert.Equal("H", h.View.LastAnnouncement);
        Assert.Null(h.View.LiveRegionText);
        await ViewHarness.WaitAsync(() => h.View.LiveRegionText == "H", 5000);

        // Afterwards each announcement is at once.
        Stroke(h, PhysicalKey.ArrowRight);
        Assert.Equal("e", h.View.LiveRegionText);

        // A key within the delay replaces the pending text: the stale one is never spoken.
        using var second = await OpenAsync(immediate: false);
        Place(second, 0, 0);
        Stroke(second, PhysicalKey.ArrowRight);
        Stroke(second, PhysicalKey.ArrowRight);
        Assert.Equal("e", second.View.LastAnnouncement);
        await ViewHarness.WaitAsync(() => second.View.LiveRegionText is not null, 5000);
        Assert.Equal("e", second.View.LiveRegionText);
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
