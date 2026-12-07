using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Raffica.Write;
using Raffica.Write.Documents;
using Raffica.Write.Docx;
using Raffica.Write.Editing;
using Raffica.Write.Model;
using Raffica.Write.Rtl;
using Raffica.WriteApp.Tests.Editing;
using Xunit;

namespace Raffica.WriteApp.Tests.Rtl;

/// <summary>
/// The right-to-left note (milestone 4.8, Task 9): a document with Hebrew or Arabic text, or with <c>w:bidi</c> or <c>w:rtl</c> markers, gets one dismissible note after its whole model is there; a Latin document gets none; the note is the lowest
/// priority of the notification row; the scan reads no model before the whole model is there; and a file with the markers saves with them intact.
/// </summary>
public sealed class RtlNoteTests
{
    private const string Sentence = "This document contains right-to-left text. Raffica Write shows it left to right; the file keeps it unchanged.";
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private static readonly CultureInfo English = CultureInfo.GetCultureInfo("en");
    private static readonly CultureInfo German = CultureInfo.GetCultureInfo("de");

    // ---- the scan (pure) ----

    private static bool Scan(WordDocument document) => RtlNote.Scan(document, TestContext.Current.CancellationToken);

    private static Story NewStory(string root = "document") => new(new OoxmlRoot(W + root, []));

    private static WordDocument Document(params Block[] blocks)
    {
        var story = NewStory();
        foreach (var block in blocks)
        {
            story.Blocks.Add(block);
        }

        return new WordDocument(story);
    }

    private static Paragraph Paragraph(string text, bool bidi = false, bool rtl = false)
    {
        var paragraph = new Paragraph();
        paragraph.Properties.SetFlag(W + "bidi", bidi);
        var run = new Run();
        run.Properties.SetFlag(W + "rtl", rtl);
        run.Content.Add(new TextContent(text));
        paragraph.Inlines.Add(run);
        return paragraph;
    }

    [Theory]
    [InlineData(0x05D0, "Hebrew letter alef")]
    [InlineData(0x0590, "first of the Hebrew block")]
    [InlineData(0x0627, "Arabic letter alef")]
    [InlineData(0x0710, "Syriac")]
    [InlineData(0x0780, "Thaana")]
    [InlineData(0x07C0, "N'Ko")]
    [InlineData(0x08A0, "Arabic extended A")]
    [InlineData(0x08FF, "last of the range")]
    [InlineData(0xFB1D, "Hebrew presentation form, first")]
    [InlineData(0xFB50, "Arabic presentation forms A")]
    [InlineData(0xFDFF, "last of presentation forms A")]
    [InlineData(0xFE70, "Arabic presentation forms B, first")]
    [InlineData(0xFEFB, "Arabic ligature lam with alef, in presentation forms B")]
    [InlineData(0xFEFC, "last of presentation forms B")]
    public void TheStrongRightToLeftRangesAreFound(int codePoint, string why)
    {
        var document = Document(Paragraph("abc " + (char)codePoint + " def"));
        Assert.True(Scan(document), why);
    }

    [Theory]
    [InlineData(0x058F, "Armenian dram sign, just below the range")]
    [InlineData(0x0900, "Devanagari, just above the range")]
    [InlineData(0x0041, "Latin")]
    [InlineData(0x00E4, "Latin with a diaeresis")]
    [InlineData(0x0416, "Cyrillic")]
    [InlineData(0xFB1C, "just below the Hebrew presentation forms")]
    [InlineData(0xFE00, "variation selector")]
    [InlineData(0xFE6F, "just below presentation forms B")]
    [InlineData(0xFEFD, "just above presentation forms B")]
    [InlineData(0xFEFF, "byte order mark, a zero width no-break space")]
    [InlineData(0xFF21, "fullwidth Latin")]
    [InlineData(0x4E2D, "CJK")]
    public void ALetterOutsideTheRangesIsNoRightToLeftText(int codePoint, string why)
    {
        var document = Document(Paragraph("abc " + (char)codePoint + " def"));
        Assert.False(Scan(document), why);
    }

    [Fact]
    public void TheMarkersCountWithLatinText()
    {
        Assert.True(Scan(Document(Paragraph("Latin only", bidi: true))));
        Assert.True(Scan(Document(Paragraph("Latin only", rtl: true))));

        // A marker that is switched off is none.
        var off = Paragraph("Latin only");
        off.Properties.Set(W + "bidi", new XElement(W + "bidi", new XAttribute(W + "val", "0")));
        Assert.False(Scan(Document(off)));
    }

    [Fact]
    public void ALatinDocumentHoldsNone()
    {
        Assert.False(Scan(Document(Paragraph("Hello, world. Grüße, Zürich 123."), Paragraph(string.Empty))));
        Assert.False(Scan(Document()));
    }

    [Fact]
    public void RightToLeftTextIsFoundWhereverItIs()
    {
        // A table cell.
        var table = new Table();
        var row = new TableRow();
        var cell = new TableCell();
        cell.Blocks.Add(Paragraph("שלום"));
        row.Items.Add(cell);
        table.Rows.Add(row);
        Assert.True(Scan(Document(Paragraph("x"), table)));

        // A block content control, a content control in a paragraph, a hyperlink, a field and a tracked change.
        var block = new ContentControlBlock();
        block.Content.Add(Paragraph("مرحبا"));
        Assert.True(Scan(Document(block)));

        foreach (var inner in new Func<Run, Inline>[]
        {
            run => { var c = new ContentControlInline(); c.Inlines.Add(run); return c; },
            run => { var h = new Hyperlink(); h.Inlines.Add(run); return h; },
            run => { var f = new SimpleField("PAGE"); f.Inlines.Add(run); return f; },
            run => { var t = new TrackedChange(TrackedChangeKind.Insert, new RevisionInfo(1, "a", "2026-01-01T00:00:00Z")); t.Inlines.Add(run); return t; },
        })
        {
            var rtlRun = new Run();
            rtlRun.Content.Add(new TextContent("שלום"));
            var paragraph = new Paragraph();
            paragraph.Inlines.Add(inner(rtlRun));
            Assert.True(Scan(Document(paragraph)));
        }

        // A deleted text, a footnote and a header.
        var deleted = new Run();
        deleted.Content.Add(new DeletedText("שלום"));
        var withDeleted = new Paragraph();
        withDeleted.Inlines.Add(deleted);
        Assert.True(Scan(Document(withDeleted)));

        var inNote = Document(Paragraph("body"));
        var noteContent = NewStory("footnote");
        noteContent.Blocks.Add(Paragraph("שלום"));
        inNote.Footnotes = new NoteCollection(new OoxmlRoot(W + "footnotes", []));
        inNote.Footnotes.Notes.Add(new Note(2, NoteKind.Normal, noteContent));
        Assert.True(Scan(inNote));

        var inHeader = Document(Paragraph("body"));
        var headerContent = NewStory("hdr");
        headerContent.Blocks.Add(Paragraph("مرحبا"));
        var header = new HeaderFooterPart(headerContent);
        inHeader.HeadersFooters["rIdHeader"] = header;
        Assert.True(Scan(inHeader));
    }

    [Fact]
    public void AHostileDocumentIsScannedInBoundedTimeWithoutAllocatingPerCharacter()
    {
        // 1,000,000 Latin characters in 1,000 paragraphs, 1,000 runs of 1,000 characters.
        var text = new string('a', 1000);
        var blocks = new List<Block>();
        for (var i = 0; i < 1000; i++)
        {
            blocks.Add(Paragraph(text));
        }

        var big = Document([.. blocks]);
        Assert.False(Scan(big));

        var before = GC.GetAllocatedBytesForCurrentThread();
        var watch = Stopwatch.StartNew();
        var found = Scan(big);
        watch.Stop();
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.False(found);
        Assert.True(watch.ElapsedMilliseconds < 500, $"the scan of 1,000,000 characters took {watch.ElapsedMilliseconds} ms");
        Assert.True(allocated < 64 * 1024, $"the scan allocated {allocated} bytes for 1,000,000 characters");

        // One paragraph of 5,000,000 characters is read in place, not copied.
        var single = Document(Paragraph(new string('b', 5_000_000)));
        before = GC.GetAllocatedBytesForCurrentThread();
        Assert.False(Scan(single));
        Assert.True(GC.GetAllocatedBytesForCurrentThread() - before < 64 * 1024);

        // The last character decides: a hit at the very end is found.
        var late = Document(Paragraph(new string('c', 2_000_000) + "ש"));
        Assert.True(Scan(late));
    }

    [Fact]
    public void ADeeplyNestedDocumentDoesNotOverflowTheStack()
    {
        // 20,000 content controls inside each other, Latin text at the bottom: the walk is explicit, so the depth costs no stack, and what lies deeper than the limit is not looked at.
        var inner = Paragraph("Latin");
        ContentControlBlock? top = null;
        for (var i = 0; i < 20_000; i++)
        {
            var control = new ContentControlBlock();
            control.Content.Add((Block?)top ?? inner);
            top = control;
        }

        Assert.False(Scan(Document(top!)));
    }

    [Fact]
    public void ACancelledScanThrowsAndTouchesNothing()
    {
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();
        Assert.Throws<OperationCanceledException>(() => RtlNote.Scan(Document(Paragraph("abc"), Paragraph("def")), cancel.Token));
    }

    // ---- the window ----

    private static byte[] WithBody(byte[] docx, string xml)
    {
        using var stream = new MemoryStream();
        stream.Write(docx);
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Update, leaveOpen: true))
        {
            var entry = zip.GetEntry("word/document.xml")!;
            string text;
            using (var reader = new StreamReader(entry.Open(), Encoding.UTF8))
            {
                text = reader.ReadToEnd();
            }

            entry.Delete();
            var created = zip.CreateEntry("word/document.xml");
            using var writer = new StreamWriter(created.Open(), new UTF8Encoding(false));
            writer.Write(text.Replace("<w:body>", "<w:body>" + xml, StringComparison.Ordinal));
        }

        return stream.ToArray();
    }

    private static async Task<WriteTab> OpenAsync(WriteWindow window, WindowFixture fixture, string name, byte[] bytes)
    {
        var path = fixture.Write(name, bytes);
        var tab = Assert.IsType<Opened>(await window.Flow.OpenAsync(path)).Tab;
        tab.FieldClock = new ManualFieldClock();
        WindowFixture.Pump();
        await WindowFixture.WaitAsync(() => window.ViewOf(tab) is not null);
        return tab;
    }

    private static Button DismissOf(Control control) => control.GetLogicalDescendants().OfType<Button>().Single();

    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    [AvaloniaFact]
    public async Task ADocumentWithHebrewOrArabicTextShowsTheNoteOnce()
    {
        using var fixture = new WindowFixture();
        var window = fixture.Show();
        var path = fixture.Copy(RepoPaths.Corpus("generated-rtl"), "generated-rtl.docx");
        var tab = Assert.IsType<Opened>(await window.Flow.OpenAsync(path)).Tab;
        await WindowFixture.WaitAsync(() => window.ShownRtlNote is not null);

        var note = window.ShownRtlNote!;
        Assert.Equal(Sentence, note.Text);
        Assert.Same(window.Frame.Notification, window.RtlNoteControl(tab));
        Assert.Equal(1, tab.Runner.RightToLeftScans);

        // The wording is pinned in both languages and holds no document text.
        Assert.Equal(Sentence, WriteStrings.GetIn("RtlNoteText", English));
        Assert.Equal("Dieses Dokument enthält Text, der von rechts nach links geschrieben wird. Raffica Write zeigt ihn von links nach rechts an; die Datei behält ihn unverändert.", WriteStrings.GetIn("RtlNoteText", German));
        var label = window.RtlNoteControl(tab)!.GetLogicalDescendants().OfType<TextBlock>().Single(t => t.Text == Sentence);
        Assert.Equal(Sentence, label.Text);
        Assert.Equal(AutomationLiveSetting.Polite, AutomationProperties.GetLiveSetting(label));
        var dismiss = DismissOf(window.RtlNoteControl(tab)!);
        Assert.Equal(WriteStrings.RtlNoteDismiss, AutomationProperties.GetName(dismiss));

        // Once: a second offer makes no second note.
        window.OfferRtlNote(tab);
        WindowFixture.Pump();
        Assert.Same(note, window.ShownRtlNote);
        Assert.Equal(1, tab.Runner.RightToLeftScans);
    }

    [AvaloniaTheory]
    [InlineData("<w:p><w:r><w:t>שלום עולם</w:t></w:r></w:p>")]
    [InlineData("<w:p><w:r><w:t>مرحبا</w:t></w:r></w:p>")]
    [InlineData("<w:p><w:pPr><w:bidi/></w:pPr><w:r><w:t>Latin text in a right-to-left paragraph</w:t></w:r></w:p>")]
    [InlineData("<w:p><w:r><w:rPr><w:rtl/></w:rPr><w:t>Latin text in a right-to-left run</w:t></w:r></w:p>")]
    public async Task TextAndMarkersEachShowTheNote(string body)
    {
        using var fixture = new WindowFixture();
        var window = fixture.Show();
        await OpenAsync(window, fixture, "rtl.docx", WithBody(FieldTestDocument.PlainBytes(), body));
        await WindowFixture.WaitAsync(() => window.ShownRtlNote is not null);
        Assert.Equal(Sentence, window.ShownRtlNote!.Text);
    }

    [AvaloniaFact]
    public async Task ALatinDocumentShowsNoNote()
    {
        using var fixture = new WindowFixture();
        var window = fixture.Show();
        var tab = await OpenAsync(window, fixture, "plain.docx", FieldTestDocument.PlainBytes());
        await WindowFixture.WaitAsync(() => tab.Runner.RightToLeftScans == 1);
        WindowFixture.Pump();

        Assert.Null(window.ShownRtlNote);
        Assert.Null(window.RtlNoteControl(tab));
        Assert.Null(window.Frame.Notification);
        Assert.False(tab.Runner.HoldsRightToLeft);
    }

    [AvaloniaFact]
    public async Task TheNoteIsDismissibleAndNeverReturnsForThatTab()
    {
        using var fixture = new WindowFixture();
        var window = fixture.Show();
        var tab = await OpenAsync(window, fixture, "rtl.docx", WithBody(FieldTestDocument.PlainBytes(), "<w:p><w:r><w:t>שלום</w:t></w:r></w:p>"));
        await WindowFixture.WaitAsync(() => window.ShownRtlNote is not null);
        var note = window.ShownRtlNote!;

        Click(DismissOf(window.RtlNoteControl(tab)!));
        WindowFixture.Pump();
        Assert.True(note.IsDismissed);
        Assert.False(note.IsShown);
        Assert.Null(window.ShownRtlNote);
        Assert.Null(window.Frame.Notification);

        // It does not come back: not through another offer, not through a switch of tab and back, not through a layout that completes later.
        window.OfferRtlNote(tab);
        var other = await OpenAsync(window, fixture, "plain.docx", FieldTestDocument.PlainBytes());
        Assert.NotSame(tab, other);
        window.Workspace.Select(tab);
        WindowFixture.Pump();
        tab.Runner.NotifyContentChanged();
        WindowFixture.Pump();
        Assert.Null(window.ShownRtlNote);
        Assert.Null(window.Frame.Notification);
    }

    [AvaloniaFact]
    public async Task ASwitchOfTabShowsThatTabsNote()
    {
        using var fixture = new WindowFixture();
        var window = fixture.Show();
        var rtl = await OpenAsync(window, fixture, "rtl.docx", WithBody(FieldTestDocument.PlainBytes(), "<w:p><w:r><w:t>שלום</w:t></w:r></w:p>"));
        await WindowFixture.WaitAsync(() => window.ShownRtlNote is not null);
        var plain = await OpenAsync(window, fixture, "plain.docx", FieldTestDocument.PlainBytes());
        Assert.Same(plain, window.Workspace.Active);
        Assert.Null(window.Frame.Notification);

        window.Workspace.Select(rtl);
        WindowFixture.Pump();
        Assert.Same(window.RtlNoteControl(rtl), window.Frame.Notification);
    }

    [Fact]
    public void TheNoteComesAfterEveryOtherKindOfNotice()
    {
        Assert.True(NoticeKind.RightToLeft > NoticeKind.Tracking);
        Assert.True(NoticeKind.RightToLeft > NoticeKind.Fields);
        Assert.True(NoticeKind.RightToLeft > NoticeKind.Job);
    }

    [AvaloniaFact]
    public async Task TheNoteDoesNotHideAJobOrTrackingNotice()
    {
        using var fixture = new WindowFixture();
        var window = fixture.Show();
        var bytes = TrackingBarTests.WithSettings(WithBody(FieldTestDocument.PlainBytes(), "<w:p><w:r><w:t>שלום</w:t></w:r></w:p>"), trackRevisions: true);
        var tab = await OpenAsync(window, fixture, "both.docx", bytes);
        await WindowFixture.WaitAsync(() => window.TrackingBarControl(tab) is not null && window.RtlNoteControl(tab) is not null);
        WindowFixture.Pump();

        // The tracking bar holds the row; the note waits behind it, whichever came first.
        Assert.Same(window.TrackingBarControl(tab), window.Frame.Notification);
        Assert.Null(window.ShownRtlNote);

        // A job card takes the row from both; clearing it hands the row back in order.
        var job = new TextBlock { Text = "job" };
        window.Notices.Offer(tab, NoticeKind.Job, job);
        window.Notices.Sync(tab);
        Assert.Same(job, window.Frame.Notification);
        window.Notices.Clear(tab, NoticeKind.Job);
        window.Notices.Sync(tab);
        Assert.Same(window.TrackingBarControl(tab), window.Frame.Notification);

        // Dismissing the tracking bar hands the row to the note; dismissing that empties it.
        Click(DismissOf(window.TrackingBarControl(tab)!));
        WindowFixture.Pump();
        Assert.Same(window.RtlNoteControl(tab), window.Frame.Notification);
        Assert.NotNull(window.ShownRtlNote);

        // A job that starts while the note is shown replaces it for the time of the job.
        window.Notices.Offer(tab, NoticeKind.Job, job);
        window.Notices.Sync(tab);
        Assert.Same(job, window.Frame.Notification);
        window.Notices.Clear(tab, NoticeKind.Job);
        window.Notices.Sync(tab);
        Assert.Same(window.RtlNoteControl(tab), window.Frame.Notification);

        Click(DismissOf(window.RtlNoteControl(tab)!));
        WindowFixture.Pump();
        Assert.Null(window.Frame.Notification);
    }

    [AvaloniaFact]
    public async Task TheNoteStaysBehindTheFieldsBar()
    {
        using var fixture = new WindowFixture();
        var window = fixture.Show();
        var bytes = WithBody(FieldTestDocument.Bytes(), "<w:p><w:r><w:t>שלום</w:t></w:r></w:p>");
        var path = fixture.Write("fields-rtl.docx", bytes);
        var tab = Assert.IsType<Opened>(await window.Flow.OpenAsync(path)).Tab;
        var clock = new ManualFieldClock();
        tab.FieldClock = clock;
        WindowFixture.Pump();
        await WindowFixture.WaitAsync(() => window.ViewOf(tab) is not null);
        await WindowFixture.WaitAsync(() => window.RtlNoteControl(tab) is not null);
        tab.Runner.Start();
        await WindowFixture.WaitAsync(() => tab.Fields is not null);
        clock.Fire();
        WindowFixture.Pump();

        Assert.NotNull(window.ShownFieldsBar);
        Assert.Same(window.FieldsBarControl(tab), window.Frame.Notification);
        Click(DismissOf(window.FieldsBarControl(tab)!));
        WindowFixture.Pump();
        Assert.Same(window.RtlNoteControl(tab), window.Frame.Notification);
    }

    [AvaloniaFact]
    public async Task TheRtlFileSavesWithItsMarkersIntact()
    {
        using var fixture = new WindowFixture();
        var source = RepoPaths.Corpus("generated-rtl");
        var target = Path.Combine(fixture.Folder, "saved-rtl.docx");
        int Count(string path, string name)
        {
            using var zip = ZipFile.OpenRead(path);
            using var reader = new StreamReader(zip.GetEntry("word/document.xml")!.Open(), Encoding.UTF8);
            var xml = XDocument.Parse(reader.ReadToEnd());
            return xml.Descendants(W + name).Count();
        }

        Assert.Equal(5, Count(source, "bidi"));
        Assert.Equal(6, Count(source, "rtl"));
        Assert.Equal(1, Count(source, "bidiVisual"));
        using (var file = DocxFile.Open(source))
        {
            await file.SaveAsync(target);
        }

        Assert.Equal(Count(source, "bidi"), Count(target, "bidi"));
        Assert.Equal(Count(source, "rtl"), Count(target, "rtl"));
        Assert.Equal(Count(source, "bidiVisual"), Count(target, "bidiVisual"));

        // Reading the model for the scan changes nothing: the document is not dirty after the note was offered.
        var window = fixture.Show();
        var tab = Assert.IsType<Opened>(await window.Flow.OpenAsync(fixture.Copy(source, "open-rtl.docx"))).Tab;
        await WindowFixture.WaitAsync(() => window.ShownRtlNote is not null);
        Assert.False(tab.Docx.Model.Edits.IsDirty);
    }

    [AvaloniaFact]
    public async Task TheScanReadsNoModelBeforeTheFullModelIsThere()
    {
        using var gate = new ManualResetEventSlim();
        using var fixture = new WindowFixture();
        var window = fixture.Show();
        WordDocument? scanned = null;
        var prefixWhenScanned = true;
        window.FirstSharpPageDrawn += tab =>
        {
            tab.Runner.BeforeFullOpen = () => gate.Wait(TimeSpan.FromSeconds(30));
            tab.Runner.BeforeRightToLeftScan = model =>
            {
                scanned = model;
                prefixWhenScanned = tab.Docx.IsPrefix;
            };
        };

        var path = fixture.Copy(WindowFixture.Thesis, "thesis.docx");
        var tab = Assert.IsType<Opened>(await window.Flow.OpenAsync(path)).Tab;
        WindowFixture.Pump();
        await WindowFixture.WaitAsync(() => tab.Runner.BeforeFullOpen is not null);
        Assert.True(tab.Docx.IsPrefix);

        // The runner is started and the whole file is held back: nothing reads the prefix model for the scan.
        for (var i = 0; i < 12; i++)
        {
            await Task.Delay(25);
            WindowFixture.Pump();
        }

        Assert.Equal(0, tab.Runner.RightToLeftScans);
        Assert.Null(scanned);
        Assert.False(tab.Runner.FullModelReady);

        gate.Set();
        await WindowFixture.WaitAsync(() => tab.Runner.RightToLeftScans == 1);
        Assert.NotNull(scanned);
        Assert.False(prefixWhenScanned);
        Assert.Same(tab.Docx.Model, scanned);
        Assert.True(tab.Runner.FullModelReady);

        // The thesis is Latin: no note, and no second scan however often the layout reports.
        tab.Runner.NotifyContentChanged();
        WindowFixture.Pump();
        Assert.Equal(1, tab.Runner.RightToLeftScans);
        Assert.Null(window.ShownRtlNote);
    }

    [AvaloniaFact]
    public async Task ADocumentOpenedWholeIsScannedOnceAfterTheFirstSharpPageAndNeverBefore()
    {
        using var fixture = new WindowFixture();
        var window = fixture.Show();
        var scansAtFirstSharpPage = -1;
        window.FirstSharpPageDrawn += tab => scansAtFirstSharpPage = tab.Runner.RightToLeftScans;
        var tab = await OpenAsync(window, fixture, "rtl.docx", WithBody(FieldTestDocument.PlainBytes(), "<w:p><w:r><w:t>שלום</w:t></w:r></w:p>"));
        await WindowFixture.WaitAsync(() => window.ShownRtlNote is not null);
        Assert.Equal(0, scansAtFirstSharpPage);
        Assert.Equal(1, tab.Runner.RightToLeftScans);
    }
}
