using System.Globalization;
using System.IO.Compression;
using System.Text;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Raffica.Write;
using Raffica.Write.Documents;
using Raffica.Write.Editing;
using Xunit;

namespace Raffica.WriteApp.Tests.Editing;

/// <summary>
/// The "edits are not tracked" bar (milestone 4.6a, Task 11): a document with <c>w:trackRevisions</c> on gets one bar after its first sharp page, it says that edits made in Write are not tracked, it is dismissed per document session, and it shares the
/// frame's one notification slot with the fields bar (the fields bar first).
/// </summary>
public sealed class TrackingBarTests
{
    private static readonly CultureInfo English = CultureInfo.GetCultureInfo("en");
    private static readonly CultureInfo German = CultureInfo.GetCultureInfo("de");

    // Adds a settings part with <w:trackRevisions/> (or without) to a package made by the field test documents.
    internal static byte[] WithSettings(byte[] docx, bool trackRevisions)
    {
        using var stream = new MemoryStream();
        stream.Write(docx);
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Update, leaveOpen: true))
        {
            Rewrite(zip, "[Content_Types].xml", text => text.Replace("</Types>", "<Override PartName=\"/word/settings.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.wordprocessingml.settings+xml\"/></Types>", StringComparison.Ordinal));
            const string relationship = "<Relationship Id=\"rIdSettings\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/settings\" Target=\"settings.xml\"/>";
            if (zip.GetEntry("word/_rels/document.xml.rels") is not null)
            {
                Rewrite(zip, "word/_rels/document.xml.rels", text => text.Replace("</Relationships>", relationship + "</Relationships>", StringComparison.Ordinal));
            }
            else
            {
                Write(zip, "word/_rels/document.xml.rels", "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">" + relationship + "</Relationships>");
            }

            Write(zip, "word/settings.xml", "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><w:settings xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\"><w:zoom w:percent=\"100\"/>" + (trackRevisions ? "<w:trackRevisions/>" : string.Empty) + "</w:settings>");
        }

        return stream.ToArray();
    }

    private static void Rewrite(ZipArchive zip, string name, Func<string, string> change)
    {
        var entry = zip.GetEntry(name)!;
        string text;
        using (var reader = new StreamReader(entry.Open(), Encoding.UTF8))
        {
            text = reader.ReadToEnd();
        }

        entry.Delete();
        Write(zip, name, change(text));
    }

    private static void Write(ZipArchive zip, string name, string text)
    {
        var entry = zip.CreateEntry(name);
        using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(false));
        writer.Write(text);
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

    private static Button DismissOf(Control bar) => bar.GetLogicalDescendants().OfType<Button>().Single();

    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    [AvaloniaFact]
    public async Task TheBarShowsOnceForADocumentWithTrackRevisionsOn()
    {
        using var fixture = new WindowFixture();
        var window = fixture.Show();
        var tab = await OpenAsync(window, fixture, "tracked.docx", WithSettings(FieldTestDocument.PlainBytes(), trackRevisions: true));
        await WindowFixture.WaitAsync(() => window.ShownTrackingBar is not null);

        var bar = window.ShownTrackingBar!;
        Assert.True(bar.IsShown);
        Assert.Same(window.Frame.Notification, window.TrackingBarControl(tab));
        Assert.Equal(1, window.TrackingBarReads);

        // Once per document session: a second offer (a view made again, a later first look) reads nothing and makes no second bar.
        window.OfferTrackingBar(tab);
        WindowFixture.Pump();
        Assert.Same(bar, window.ShownTrackingBar);
        Assert.Equal(1, window.TrackingBarReads);
    }

    [AvaloniaFact]
    public async Task TheBarNamesThatEditsAreNotTracked()
    {
        // The wording is pinned in both languages, and holds no document text and no author.
        Assert.Equal("Track changes is on in this document. Edits you make in Write are not tracked.", WriteStrings.GetIn("TrackingBarText", English));
        Assert.Equal("Die Änderungsverfolgung ist in diesem Dokument eingeschaltet. Änderungen, die Sie in Write vornehmen, werden nicht nachverfolgt.", WriteStrings.GetIn("TrackingBarText", German));
        Assert.Equal("Dismiss", WriteStrings.GetIn("TrackingBarDismiss", English));
        Assert.Equal("Ausblenden", WriteStrings.GetIn("TrackingBarDismiss", German));

        using var fixture = new WindowFixture();
        var window = fixture.Show();
        var tab = await OpenAsync(window, fixture, "tracked.docx", WithSettings(FieldTestDocument.PlainBytes(), trackRevisions: true));
        await WindowFixture.WaitAsync(() => window.ShownTrackingBar is not null);

        var bar = window.ShownTrackingBar!;
        Assert.Equal(WriteStrings.TrackingBarText, bar.Text);
        var control = window.TrackingBarControl(tab)!;
        var label = control.GetLogicalDescendants().OfType<TextBlock>().Single(t => t.Text == WriteStrings.TrackingBarText);
        Assert.Equal(WriteStrings.TrackingBarText, label.Text);

        // Accessible: a polite live region for the sentence and a named dismiss button.
        Assert.Equal(AutomationLiveSetting.Polite, AutomationProperties.GetLiveSetting(label));
        var dismiss = DismissOf(control);
        Assert.Equal(WriteStrings.TrackingBarDismiss, dismiss.Content);
        Assert.Equal(WriteStrings.TrackingBarDismiss, AutomationProperties.GetName(dismiss));
    }

    [AvaloniaFact]
    public async Task DismissingTheBarKeepsItDismissedForThatDocument()
    {
        using var fixture = new WindowFixture();
        var window = fixture.Show();
        var tab = await OpenAsync(window, fixture, "tracked.docx", WithSettings(FieldTestDocument.PlainBytes(), trackRevisions: true));
        await WindowFixture.WaitAsync(() => window.ShownTrackingBar is not null);
        var bar = window.ShownTrackingBar!;

        Click(DismissOf(window.TrackingBarControl(tab)!));
        WindowFixture.Pump();

        Assert.True(bar.IsDismissed);
        Assert.False(bar.IsShown);
        Assert.Null(window.ShownTrackingBar);
        Assert.Null(window.Frame.Notification);

        // It does not come back: not through another offer, not through a switch of tab and back.
        window.OfferTrackingBar(tab);
        var other = await OpenAsync(window, fixture, "plain.docx", FieldTestDocument.PlainBytes());
        Assert.NotSame(tab, other);
        window.Workspace.Select(tab);
        WindowFixture.Pump();
        Assert.Null(window.ShownTrackingBar);
        Assert.Null(window.Frame.Notification);
    }

    [AvaloniaFact]
    public async Task AFieldsBarAndTheTrackingBarShareTheSlotInOrder()
    {
        using var fixture = new WindowFixture();
        var window = fixture.Show();
        var path = fixture.Write("both.docx", WithSettings(FieldTestDocument.Bytes(), trackRevisions: true));
        var tab = Assert.IsType<Opened>(await window.Flow.OpenAsync(path)).Tab;
        var clock = new ManualFieldClock();
        tab.FieldClock = clock;
        WindowFixture.Pump();
        await WindowFixture.WaitAsync(() => window.ViewOf(tab) is not null);
        await WindowFixture.WaitAsync(() => window.ShownTrackingBar is not null);
        var tracking = window.ShownTrackingBar!;

        // The first look at the fields comes later: the fields bar takes the slot, the tracking bar waits behind it.
        tab.Runner.Start();
        await WindowFixture.WaitAsync(() => tab.Fields is not null);
        clock.Fire();
        WindowFixture.Pump();
        var fields = Assert.IsType<FieldsBar>(window.ShownFieldsBar);
        Assert.Null(window.ShownTrackingBar);
        Assert.True(tracking.IsShown);
        Assert.Same(window.FieldsBarControl(tab), window.Frame.Notification);

        // Dismissing the fields bar hands the slot to the tracking bar; dismissing that one empties it.
        Click(DismissOf(window.FieldsBarControl(tab)!));
        WindowFixture.Pump();
        Assert.True(fields.IsDismissed);
        Assert.Same(tracking, window.ShownTrackingBar);
        Assert.Same(window.TrackingBarControl(tab), window.Frame.Notification);

        Click(DismissOf(window.TrackingBarControl(tab)!));
        WindowFixture.Pump();
        Assert.Null(window.Frame.Notification);
        Assert.Null(window.ShownFieldsBar);
        Assert.Null(window.ShownTrackingBar);
    }

    [AvaloniaFact]
    public async Task ASwitchOfTabShowsThatTabsBar()
    {
        using var fixture = new WindowFixture();
        var window = fixture.Show();
        var tracked = await OpenAsync(window, fixture, "tracked.docx", WithSettings(FieldTestDocument.PlainBytes(), trackRevisions: true));
        await WindowFixture.WaitAsync(() => window.ShownTrackingBar is not null);
        var trackedControl = window.TrackingBarControl(tracked);
        Assert.Same(trackedControl, window.Frame.Notification);

        // A second document without the setting is active now: the slot is empty.
        var plain = await OpenAsync(window, fixture, "plain.docx", WithSettings(FieldTestDocument.PlainBytes(), trackRevisions: false));
        Assert.Same(plain, window.Workspace.Active);
        Assert.Null(window.Frame.Notification);
        Assert.Null(window.ShownTrackingBar);

        // A third one with the setting brings its own bar, not the first one's.
        var second = await OpenAsync(window, fixture, "tracked2.docx", WithSettings(FieldTestDocument.PlainBytes(), trackRevisions: true));
        await WindowFixture.WaitAsync(() => window.ShownTrackingBar is not null);
        var secondControl = window.TrackingBarControl(second);
        Assert.NotSame(trackedControl, secondControl);
        Assert.Same(secondControl, window.Frame.Notification);

        window.Workspace.Select(plain);
        WindowFixture.Pump();
        Assert.Null(window.Frame.Notification);

        window.Workspace.Select(tracked);
        WindowFixture.Pump();
        Assert.Same(trackedControl, window.Frame.Notification);

        // Closing the active tab takes its bar out of the slot.
        window.Workspace.Close(tracked);
        WindowFixture.Pump();
        Assert.DoesNotContain(window.Frame.Notification, new[] { trackedControl });
    }

    [AvaloniaFact]
    public async Task NoBarWithoutTrackRevisions()
    {
        using var fixture = new WindowFixture();
        var window = fixture.Show();
        var tab = await OpenAsync(window, fixture, "plain.docx", WithSettings(FieldTestDocument.PlainBytes(), trackRevisions: false));
        await WindowFixture.WaitAsync(() => window.TrackingBarReads == 1);
        WindowFixture.Pump();

        Assert.Null(window.ShownTrackingBar);
        Assert.Null(window.TrackingBarControl(tab));
        Assert.Null(window.Frame.Notification);

        // A document with no settings part at all reads the same way.
        var bare = await OpenAsync(window, fixture, "bare.docx", FieldTestDocument.PlainBytes());
        await WindowFixture.WaitAsync(() => window.TrackingBarReads == 2);
        Assert.Null(window.TrackingBarControl(bare));
        Assert.Null(window.Frame.Notification);
    }

    [AvaloniaFact]
    public async Task OpeningADocumentCreatesNoBarWorkBeforeTheFirstSharpPage()
    {
        using var fixture = new WindowFixture();
        var window = fixture.Show();
        var drawn = false;
        var readsBefore = -1;
        var shownBefore = true;
        var slotBefore = true;
        window.FirstSharpPageDrawn += shown =>
        {
            drawn = true;
            readsBefore = window.TrackingBarReads;
            shownBefore = window.TrackingBarControl(shown) is not null;
            slotBefore = window.NoticeSlotExists;
        };
        var path = fixture.Write("tracked.docx", WithSettings(FieldTestDocument.PlainBytes(), trackRevisions: true));
        var tab = Assert.IsType<Opened>(await window.Flow.OpenAsync(path)).Tab;
        tab.FieldClock = new ManualFieldClock();
        WindowFixture.Pump();
        await WindowFixture.WaitAsync(() => drawn);

        // Nothing of the bar exists when the first sharp page is drawn: the setting is not read and no control is made.
        Assert.Equal(0, readsBefore);
        Assert.False(shownBefore);
        Assert.False(slotBefore);

        // Right after it the offer is made, and it never touched the editing session or the dirty flag.
        await WindowFixture.WaitAsync(() => window.ShownTrackingBar is not null);
        Assert.Null(tab.Editor);
        Assert.False(tab.IsDirty);
    }
}
