using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.VisualTree;
using Raffica.Core.Text;
using Raffica.Shell.Controls;
using Raffica.Shell.Frame;
using Raffica.Write;
using Raffica.Write.Commands;
using Raffica.Write.Documents;
using Raffica.Write.Editing;
using Raffica.Write.Model;
using Raffica.Write.Platform.MacOS;
using Raffica.WriteApp.Tests.Editing;
using Raffica.WriteApp.Tests.Platform;
using Xunit;
using TextPosition = Raffica.Write.Model.TextPosition;

namespace Raffica.WriteApp.Tests.Commands;

/// <summary>The link commands of the Insert tab (milestone 4.5c): the catalog entries, their icons, wording and menu lines, the rules with a reason for every disabled state, Ctrl+K through the card and the start cost.</summary>
public sealed class LinkCommandTests
{
    private const string Web = "https://example.org/page";

    private static readonly string[] Ids = [WriteCommandIds.LinkInsert, WriteCommandIds.LinkOpen, WriteCommandIds.LinkRemove];

    private static readonly RawInputModifiers CommandKey = OperatingSystem.IsMacOS() ? RawInputModifiers.Meta : RawInputModifiers.Control;

    private static CatalogCommand Of(string id) => WriteCommandCatalog.Commands.Single(c => c.Id == id);

    private static CommandDefinition Command(WriteWindow window, string id) =>
        window.Ribbon.Definition!.Tabs.SelectMany(t => t.Groups).SelectMany(g => g.Commands).Single(c => c.Id == id);

    private static async Task<(WriteWindow Window, WriteTab Tab, EditSession Session)> OpenAsync(WindowFixture fixture, params string[] paragraphs)
    {
        var path = StyledDocx.Write(fixture.Folder, "doc.docx", StyledDocx.StylesWithHeading2, paragraphs.Length > 0 ? paragraphs : [R("Go to the example page now."), R("Second paragraph.")]);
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

    private static string R(string text) => $"<w:r><w:t xml:space=\"preserve\">{text}</w:t></w:r>";

    private static Paragraph P(WriteTab tab, int index) => (Paragraph)tab.Docx.Model.Body.Blocks[index];

    private static void Select(EditSession session, WriteTab tab, int paragraph, int from, int? to = null)
    {
        session.SetSelection(new TextRange(new TextPosition(StoryRef.Body, P(tab, paragraph), from), new TextPosition(StoryRef.Body, P(tab, paragraph), to ?? from)));
        WindowFixture.Pump();
    }

    private static void Settle(WriteWindow window)
    {
        window.FormatRefresh?.Flush();
        window.ViewStatesRefresh?.Flush();
        WindowFixture.Pump();
        window.Ribbon.RefreshCommandStates();
        WindowFixture.Pump();
    }

    private static void Stroke(WriteWindow window, PhysicalKey key, RawInputModifiers modifiers)
    {
        window.KeyPressQwerty(key, modifiers);
        window.KeyReleaseQwerty(key, modifiers);
        WindowFixture.Pump();
    }

    private static Hyperlink[] Links(WriteTab tab, int paragraph) => P(tab, paragraph).Inlines.OfType<Hyperlink>().ToArray();

    private static string TextOf(Paragraph paragraph) => ParagraphProjection.Build(paragraph, ProjectionHost.Plain).Text;

    private sealed class FakeCards : ILinkCards
    {
        public Func<LinkEditContext, LinkEditRequest?>? Answer { get; set; }

        public List<LinkEditContext> Seen { get; } = [];

        public List<ExternalLink> Confirmed { get; } = [];

        public TaskCompletionSource<bool>? Confirmation { get; set; }

        public Action? WhileOpen { get; set; }

        public Task<LinkEditRequest?> AskLinkAsync(LinkEditContext context)
        {
            Seen.Add(context);
            var answer = Answer?.Invoke(context);
            WhileOpen?.Invoke();
            return Task.FromResult(answer);
        }

        public Task<bool> ConfirmOpenAsync(ExternalLink link)
        {
            Confirmed.Add(link);
            return Confirmation?.Task ?? Task.FromResult(true);
        }
    }

    private static LinkEditRequest Apply(string text, string address) => new(LinkEditAction.Apply, text, address, null);

    [Fact]
    public void TheCommandsAreInTheLinksGroupOfTheInsertTabBetweenTheNotesAndTheBreaks()
    {
        var insert = WriteCommandCatalog.Tabs.Single(t => t.Letter == WriteRibbon.InsertLetter);
        Assert.Equal(["GroupTable", "GroupPicture", "GroupNotes", "GroupLinks", "GroupBreaks"], insert.Groups.Select(g => g.LabelKey).ToArray());
        var group = insert.Groups[3];
        Assert.Equal("4", group.Digit);
        Assert.Equal(Ids, group.Commands.Select(c => c.Id).ToArray());
        Assert.Equal(["41", "42", "43"], group.Commands.Select(c => c.FieldCode).ToArray());
        Assert.Equal(["Link2", "MousePointerClick", "Unlink"], group.Commands.Select(c => c.Icon).ToArray());
        foreach (var id in Ids)
        {
            Assert.True(WriteCommandIds.IsLink(id), id);
            Assert.False(WriteCommandIds.TakesPayload(id), id);
            Assert.False(Of(id).Toggle, id);
        }

        Assert.False(WriteCommandIds.IsLink(WriteCommandIds.BookmarkInsert));
        Assert.Equal("Ctrl+K", Of(WriteCommandIds.LinkInsert).ShortcutFor(macOs: false)!.Text(macOs: false));
        Assert.Equal("Meta+K", Of(WriteCommandIds.LinkInsert).ShortcutFor(macOs: true)!.Text(macOs: true));
        Assert.Null(Of(WriteCommandIds.LinkOpen).ShortcutFor(macOs: false));
        Assert.Null(Of(WriteCommandIds.LinkRemove).ShortcutFor(macOs: true));

        // The key belongs to the page view: the window never matches it, and AltGr is no command key.
        Assert.Null(WriteCommandCatalog.Find(Key.K, KeyModifiers.Control, KeyModifiers.Control, macOs: false));
        Assert.Null(WriteCommandCatalog.Find(Key.K, KeyModifiers.Meta, KeyModifiers.Meta, macOs: true));
        Assert.Equal(EditActionKind.Command, EditingKeys.For(Key.K, KeyModifiers.Control, macOs: false)!.Value.Kind);
        Assert.Equal(WriteCommandIds.LinkInsert, EditingKeys.For(Key.K, KeyModifiers.Meta, macOs: true)!.Value.CommandId);
        Assert.False(EditingKeys.For(Key.K, KeyModifiers.Control, macOs: false)!.Value.AllowsRepeat);
        Assert.Null(EditingKeys.For(Key.K, KeyModifiers.Control | KeyModifiers.Alt, macOs: false));
        Assert.Null(EditingKeys.For(Key.K, KeyModifiers.Control | KeyModifiers.Shift, macOs: false));
        Assert.Null(EditingKeys.For(Key.K, KeyModifiers.Meta | KeyModifiers.Shift, macOs: true));
        Assert.Null(EditingKeys.For(Key.K, KeyModifiers.Control, macOs: true));
        Assert.Null(EditingKeys.For(Key.K, KeyModifiers.None, macOs: false));
    }

    [AvaloniaFact]
    public void TheCommandsHaveTheirOwnIconsBothLanguagesAndMacMenuLines()
    {
        var keys = XDocument.Load(RepoPaths.Combine("src", "Raffica.Shell", "Styles", "Icons.axaml")).Root!.Elements()
            .Select(e => (string?)e.Attribute(XName.Get("Key", "http://schemas.microsoft.com/winfx/2006/xaml"))).ToList();
        var window = new WriteMacMenuTests.FakeWindow { HasTab = true };
        var menu = new WriteMacMenu(() => window, () => Task.CompletedTask, WriteMenuPart.Window);
        foreach (var id in Ids)
        {
            var command = Of(id);
            Assert.Single(WriteCommandCatalog.Commands, c => c.Icon == command.Icon);
            Assert.Single(keys, k => k == "Raffica.Icon." + command.Icon);
            Assert.True(Application.Current!.TryGetResource("Raffica.Icon." + command.Icon, Application.Current!.ActualThemeVariant, out var value));
            Assert.IsAssignableFrom<Geometry>(value);
            foreach (var language in new[] { "en", "de" })
            {
                var culture = CultureInfo.GetCultureInfo(language);
                foreach (var key in new[] { command.NameKey, command.DescriptionKey!, "GroupLinks" })
                {
                    Assert.False(string.IsNullOrWhiteSpace(WriteStrings.GetIn(key, culture)), key);
                }
            }

            window.Allowed.Clear();
            window.Allowed.Add(id);
            menu.Refresh();
            var items = menu.Menu.Items.OfType<NativeMenuItem>().Single(i => i.Header == WriteStrings.MenuInsert).Menu!.Items.OfType<NativeMenuItem>().ToList();
            var item = Assert.Single(items, i => i.Header == command.Name);
            Assert.Equal(id == WriteCommandIds.LinkInsert ? KeyGesture.Parse("Meta+K") : null, item.Gesture);
            Assert.True(item.Command!.CanExecute(null));
            item.Command.Execute(null);
            Assert.Equal("run " + id, window.Calls[^1]);
        }
    }

    [Fact]
    public void TheGermanTextIsInTheSieForm()
    {
        var du = new Regex(
            @"\b(du|dich|dir|dein\w*)\b|\b(wähle|gib|öffne|beende|verwirf|wende|lass|klicke|drücke|schließe|speichere|prüfe|versuche|gehe|starte|markiere|zeige|setze|nimm|verwende|warte)\b",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        var german = XDocument.Load(RepoPaths.Combine("src", "Raffica.Write", "Resources", "Strings.de.resx")).Root!.Elements("data")
            .ToDictionary(d => (string)d.Attribute("name")!, d => (string?)d.Element("value") ?? string.Empty);
        var fresh = german.Keys.Where(k => k.StartsWith("Link", StringComparison.Ordinal) || k.StartsWith("ReasonLink", StringComparison.Ordinal) || k.StartsWith("NoteLink", StringComparison.Ordinal)
            || k.StartsWith("CmdLink", StringComparison.Ordinal) || k.StartsWith("DescLink", StringComparison.Ordinal) || k == "NotePasteLinksAsText").ToList();
        Assert.True(fresh.Count >= 25, fresh.Count.ToString(CultureInfo.InvariantCulture));
        foreach (var key in fresh)
        {
            var hit = du.Match(german[key]);
            Assert.False(hit.Success, $"{key}: \"{german[key]}\" is in the du form ({hit.Value})");
            Assert.DoesNotContain("  ", german[key], StringComparison.Ordinal);
        }
    }

    [Fact]
    public void EveryRefusalHasAReason()
    {
        static string? Reason(string id, LinkBlock block, EditBlockedReason? blocked = null) =>
            new WriteCommandRules(() => true, () => 1.0, () => true, () => new EditCommandState(blocked, true, true, true), linkFacts: _ => block).ReasonFor(id);

        var current = CultureInfo.CurrentUICulture;
        try
        {
            foreach (var language in new[] { "en", "de" })
            {
                CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
                var seen = new HashSet<string>(StringComparer.Ordinal);
                foreach (var refusal in Enum.GetValues<LinkRefusal>())
                {
                    var text = LinkWording.ReasonText(refusal);
                    Assert.False(string.IsNullOrWhiteSpace(text), refusal.ToString());
                    Assert.True(seen.Add(text), $"{language} {refusal}");
                    foreach (var id in Ids)
                    {
                        Assert.Equal(text, Reason(id, new LinkBlock(false, refusal)));
                    }
                }

                Assert.True(seen.Add(WriteStrings.ReasonLinkNone), language);
                Assert.Null(Reason(WriteCommandIds.LinkInsert, new LinkBlock(false, null)));
                Assert.Equal(WriteStrings.ReasonLinkNone, Reason(WriteCommandIds.LinkOpen, new LinkBlock(true, null)));
                Assert.Equal(WriteStrings.ReasonLinkNone, Reason(WriteCommandIds.LinkRemove, new LinkBlock(true, null)));

                foreach (var id in Ids)
                {
                    Assert.Equal(WriteStrings.ReasonEditOpening, Reason(id, default, EditBlockedReason.StillOpening));
                    Assert.Equal(WriteStrings.ReasonEditSaving, Reason(id, default, EditBlockedReason.Saving));
                    Assert.Equal(WriteStrings.EditUnavailable, Reason(id, default, EditBlockedReason.Faulted));
                }
            }
        }
        finally
        {
            CultureInfo.CurrentUICulture = current;
        }

        var none = new WriteCommandRules(() => false, () => 1.0, () => true, () => new EditCommandState(null, false, false, false));
        Assert.All(Ids, id => Assert.Null(none.ReasonFor(id)));
    }

    [AvaloniaFact]
    public async Task TheRulesFollowTheSelectionAndReadOncePerState()
    {
        using var fixture = new WindowFixture();
        var (window, tab, session) = await OpenAsync(fixture);
        window.LinkCards = new FakeCards { Answer = _ => Apply("example", Web) };
        Select(session, tab, 0, 10, 17);
        Settle(window);
        Assert.True(Command(window, WriteCommandIds.LinkInsert).IsEnabled);
        Assert.False(Command(window, WriteCommandIds.LinkOpen).IsEnabled);
        Assert.False(Command(window, WriteCommandIds.LinkRemove).IsEnabled);
        var reads = window.LinkFactReads;
        Settle(window);
        Assert.Equal(reads, window.LinkFactReads);

        Assert.True(window.RunCommand(WriteCommandIds.LinkInsert));
        await WindowFixture.WaitAsync(() => Links(tab, 0).Length == 1);
        Select(session, tab, 0, 12);
        Settle(window);
        Assert.All(Ids, id => Assert.True(Command(window, id).IsEnabled, id));

        // A selection over two paragraphs takes no link.
        session.SetSelection(new TextRange(new TextPosition(StoryRef.Body, P(tab, 0), 2), new TextPosition(StoryRef.Body, P(tab, 1), 3)));
        Settle(window);
        Assert.All(Ids, id => Assert.False(Command(window, id).IsEnabled, id));
    }

    [AvaloniaFact]
    public async Task CtrlKOpensTheCardAndInsertsOneStep()
    {
        using var fixture = new WindowFixture();
        var (window, tab, session) = await OpenAsync(fixture);
        var cards = new FakeCards { Answer = c => Apply(c.Text, Web) };
        window.LinkCards = cards;
        Select(session, tab, 0, 10, 17);
        var steps = session.Editor.History.UndoCount;

        Stroke(window, PhysicalKey.K, CommandKey);
        await WindowFixture.WaitAsync(() => Links(tab, 0).Length == 1);

        var context = Assert.Single(cards.Seen);
        Assert.Equal(("example", string.Empty, (string?)null, false), (context.Text, context.Address, context.Anchor, context.Editing));
        Assert.Equal(steps + 1, session.Editor.History.UndoCount);
        Assert.Equal(Web, tab.Docx.Model.Links.TargetOf(StoryRef.Body, Links(tab, 0)[0].RelationshipId!));
        Assert.Equal("Go to the example page now.", TextOf(P(tab, 0)));
        Assert.True(window.ActiveView!.IsFocused);

        Assert.True(window.RunCommand(WriteCommandIds.Undo));
        WindowFixture.Pump();
        Assert.Empty(Links(tab, 0));

        // A cancelled card changes nothing.
        cards.Answer = _ => null;
        Select(session, tab, 0, 0);
        Stroke(window, PhysicalKey.K, CommandKey);
        Assert.Equal(2, cards.Seen.Count);
        Assert.Equal(steps, session.Editor.History.UndoCount);
        Assert.Equal(string.Empty, cards.Seen[1].Text);
    }

    [AvaloniaFact]
    public async Task TheRealCardInsertsAndKeepsALineBreakOfTheSelection()
    {
        using var fixture = new WindowFixture();
        var (window, tab, session) = await OpenAsync(fixture, "<w:r><w:t>first</w:t><w:br/><w:t>second</w:t></w:r>");
        var text = TextOf(P(tab, 0));
        Select(session, tab, 0, 0, text.Length);

        Stroke(window, PhysicalKey.K, CommandKey);
        await WindowFixture.WaitAsync(() => window.Host.IsOpen);
        var dialog = window.Host.ActiveDialog!;
        TextBox Box(string name) => dialog.GetVisualDescendants().OfType<TextBox>().Single(b => b.Name == name);
        await WindowFixture.WaitAsync(() => dialog.GetVisualDescendants().OfType<TextBox>().Any(b => b.Name == "PART_Address" && b.IsFocused));

        // The box cannot keep the break: it is shown and not editable, and the address has the keyboard.
        Assert.True(Box("PART_Text").IsReadOnly);
        Box("PART_Address").Text = "www.example.org";
        dialog.GetVisualDescendants().Concat(((StackPanel)dialog.Footer!).Children).OfType<Button>().First(b => b.Name == "PART_Ok").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await WindowFixture.WaitAsync(() => Links(tab, 0).Length == 1);

        // The content was wrapped, not replaced: the break is still a break, inside the link.
        Assert.Equal(text, TextOf(P(tab, 0)));
        Assert.Contains(Links(tab, 0)[0].Inlines.OfType<Run>().SelectMany(r => r.Content), c => c is BreakContent);
        await WindowFixture.WaitAsync(() => window.ActiveView!.IsFocused);
    }

    // A footnote mark in the selection: the card shows the text read-only, and an answer with another text is refused with the reason while the note stays.
    [AvaloniaFact]
    public async Task AnotherTextOverAFootnoteIsRefusedWithItsReason()
    {
        using var fixture = new WindowFixture();
        var (window, tab, session) = await OpenAsync(fixture, R("Reference") + "<w:r><w:footnoteReference w:id=\"1\"/></w:r>" + R(" here"));
        var cards = new FakeCards { Answer = c => Apply("REFERENCE", Web) };
        window.LinkCards = cards;
        var text = TextOf(P(tab, 0));
        Select(session, tab, 0, 0, text.IndexOf(' ', StringComparison.Ordinal));
        var steps = session.Editor.History.UndoCount;

        Assert.True(window.RunCommand(WriteCommandIds.LinkInsert));
        await WindowFixture.WaitAsync(() => window.Status.Hint == LinkWording.ReasonText(LinkRefusal.TextCannotBeChanged));

        Assert.True(Assert.Single(cards.Seen).TextFixed);
        Assert.Empty(Links(tab, 0));
        Assert.Equal(steps, session.Editor.History.UndoCount);
        Assert.Single(P(tab, 0).Inlines.OfType<Run>().SelectMany(r => r.Content).OfType<FootnoteReference>());

        // The text as the card got it makes the link around the note; editing it later is held the same way.
        cards.Answer = c => Apply(c.Text, Web);
        Assert.True(window.RunCommand(WriteCommandIds.LinkInsert));
        await WindowFixture.WaitAsync(() => Links(tab, 0).Length == 1);
        Assert.Single(Links(tab, 0)[0].Inlines.OfType<Run>().SelectMany(r => r.Content).OfType<FootnoteReference>());

        cards.Answer = _ => null;
        cards.Seen.Clear();
        Select(session, tab, 0, 2);
        Assert.True(window.RunCommand(WriteCommandIds.LinkInsert));
        WindowFixture.Pump();
        Assert.Equal((true, true), (Assert.Single(cards.Seen).Editing, cards.Seen[0].TextFixed));

        // Plain words take another text.
        cards.Seen.Clear();
        var all = TextOf(P(tab, 0));
        Select(session, tab, 0, all.Length - 4, all.Length);
        Assert.True(window.RunCommand(WriteCommandIds.LinkInsert));
        WindowFixture.Pump();
        Assert.False(Assert.Single(cards.Seen).TextFixed);
    }

    [AvaloniaFact]
    public async Task CtrlKInALinkEditsIt()
    {
        using var fixture = new WindowFixture();
        var (window, tab, session) = await OpenAsync(fixture);
        var cards = new FakeCards { Answer = c => Apply(c.Text, Web) };
        window.LinkCards = cards;
        Select(session, tab, 0, 10, 17);
        Stroke(window, PhysicalKey.K, CommandKey);
        await WindowFixture.WaitAsync(() => Links(tab, 0).Length == 1);

        // A caret in the link, at either edge, and a selection inside it or over all of it: the same link is edited.
        foreach (var (from, to) in new[] { (12, 12), (10, 10), (17, 17), (11, 14), (10, 17) })
        {
            cards.Answer = _ => null;
            cards.Seen.Clear();
            Select(session, tab, 0, from, to);
            Stroke(window, PhysicalKey.K, CommandKey);
            var seen = Assert.Single(cards.Seen);
            Assert.True(seen.Editing, $"{from} {to}");
            Assert.Equal(("example", Web), (seen.Text, seen.Address));
        }

        cards.Answer = c => Apply("sample", "https://example.org/other");
        Select(session, tab, 0, 12);
        var steps = session.Editor.History.UndoCount;
        Stroke(window, PhysicalKey.K, CommandKey);
        await WindowFixture.WaitAsync(() => TextOf(P(tab, 0)) == "Go to the sample page now.");
        Assert.Equal(steps + 1, session.Editor.History.UndoCount);
        Assert.Equal("https://example.org/other", tab.Docx.Model.Links.TargetOf(StoryRef.Body, Assert.Single(Links(tab, 0)).RelationshipId!));

        // Remove link on the card, and the command.
        cards.Answer = c => new LinkEditRequest(LinkEditAction.Remove, c.Text, null, null);
        Select(session, tab, 0, 12);
        Stroke(window, PhysicalKey.K, CommandKey);
        await WindowFixture.WaitAsync(() => Links(tab, 0).Length == 0);
        Assert.True(window.RunCommand(WriteCommandIds.Undo));
        WindowFixture.Pump();
        Select(session, tab, 0, 12);
        Assert.True(window.RunCommand(WriteCommandIds.LinkRemove));
        WindowFixture.Pump();
        Assert.Empty(Links(tab, 0));
        Assert.Equal("Go to the sample page now.", TextOf(P(tab, 0)));
    }

    // A keyboard or drag selection of a whole paragraph can end at the start of the next one, in either direction: it is the link of that paragraph for all three commands.
    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ASelectionToTheStartOfTheNextParagraphOverAWholeLinkIsThatLink(bool backwards)
    {
        using var fixture = new WindowFixture();
        var (window, tab, session) = await OpenAsync(fixture);
        var cards = new FakeCards { Answer = c => Apply(c.Text, Web), Confirmation = new TaskCompletionSource<bool>() };
        window.LinkCards = cards;
        var length = TextOf(P(tab, 0)).Length;
        Select(session, tab, 0, 0, length);
        Assert.True(window.RunCommand(WriteCommandIds.LinkInsert));
        await WindowFixture.WaitAsync(() => Links(tab, 0).Length == 1);

        void SelectToTheNext()
        {
            var first = new TextPosition(StoryRef.Body, P(tab, 0), 0);
            var next = new TextPosition(StoryRef.Body, P(tab, 1), 0);
            session.SetSelection(backwards ? new TextRange(next, first) : new TextRange(first, next));
            Settle(window);
        }

        SelectToTheNext();
        Assert.All(Ids, id => Assert.True(Command(window, id).IsEnabled, id + " " + Command(window, id).CurrentDisabledReason));

        Assert.True(window.RunCommand(WriteCommandIds.LinkOpen));
        Assert.Equal(Web, Assert.Single(cards.Confirmed).Url);

        cards.Answer = c => Apply("changed", "https://example.org/other");
        cards.Seen.Clear();
        SelectToTheNext();
        Stroke(window, PhysicalKey.K, CommandKey);
        await WindowFixture.WaitAsync(() => TextOf(P(tab, 0)) == "changed");
        var seen = Assert.Single(cards.Seen);
        Assert.Equal((true, "Go to the example page now.", Web), (seen.Editing, seen.Text, seen.Address));
        Assert.Single(Links(tab, 0));

        SelectToTheNext();
        Assert.True(window.RunCommand(WriteCommandIds.LinkRemove));
        WindowFixture.Pump();
        Assert.Empty(Links(tab, 0));
        Assert.Equal("changed", TextOf(P(tab, 0)));
        Assert.Equal("Second paragraph.", TextOf(P(tab, 1)));
    }

    [AvaloniaFact]
    public async Task APlaceOfTheCardIsAHeadingTheLinkGoesTo()
    {
        using var fixture = new WindowFixture();
        var (window, tab, session) = await OpenAsync(fixture, R("see here"), "<w:pPr><w:pStyle w:val=\"Heading1\"/></w:pPr>" + R("Target"));
        var cards = new FakeCards { Answer = c => new LinkEditRequest(LinkEditAction.Apply, c.Text, null, c.Places.Single(p => p.Kind == LinkPlaceKind.Heading)) };
        window.LinkCards = cards;
        Select(session, tab, 0, 4, 8);

        Assert.True(window.RunCommand(WriteCommandIds.LinkInsert));
        await WindowFixture.WaitAsync(() => Links(tab, 0).Length == 1);
        Assert.StartsWith("_Ref", Links(tab, 0)[0].Anchor, StringComparison.Ordinal);

        // Open link goes to the place, without a card of confirmation.
        Select(session, tab, 0, 5);
        Assert.True(window.RunCommand(WriteCommandIds.LinkOpen));
        WindowFixture.Pump();
        Assert.Same(P(tab, 1), session.Selection!.Value.Start.Paragraph);
        Assert.Empty(cards.Confirmed);
    }

    [AvaloniaFact]
    public async Task OpenLinkAsksBeforeAWebAddressAndGoesToAPlace()
    {
        using var fixture = new WindowFixture();
        var (window, tab, session) = await OpenAsync(
            fixture,
            "<w:hyperlink w:anchor=\"mark\">" + R("to the mark") + "</w:hyperlink>",
            R("Go to the example page now."),
            "<w:bookmarkStart w:id=\"1\" w:name=\"mark\"/>" + R("Here.") + "<w:bookmarkEnd w:id=\"1\"/>");
        var cards = new FakeCards { Answer = c => Apply(c.Text, Web), Confirmation = new TaskCompletionSource<bool>() };
        window.LinkCards = cards;
        var launched = new List<Uri>();
        window.ActiveView!.LinkLauncher = launched.Add;
        Select(session, tab, 1, 10, 17);
        Assert.True(window.RunCommand(WriteCommandIds.LinkInsert));
        await WindowFixture.WaitAsync(() => Links(tab, 1).Length == 1);

        Select(session, tab, 1, 12);
        Assert.True(window.RunCommand(WriteCommandIds.LinkOpen));
        WindowFixture.Pump();
        Assert.Equal(Web, Assert.Single(cards.Confirmed).Url);
        Assert.Empty(launched);
        cards.Confirmation.SetResult(true);
        await WindowFixture.WaitAsync(() => launched.Count > 0);
        Assert.Equal(Web, Assert.Single(launched).OriginalString);

        cards.Confirmation = new TaskCompletionSource<bool>();
        Assert.True(window.RunCommand(WriteCommandIds.LinkOpen));
        cards.Confirmation.SetResult(false);
        WindowFixture.Pump();
        Assert.Single(launched);

        Select(session, tab, 0, 2);
        Assert.True(window.RunCommand(WriteCommandIds.LinkOpen));
        WindowFixture.Pump();
        Assert.Same(P(tab, 2), session.Selection!.Value.Start.Paragraph);
        Assert.Equal(2, cards.Confirmed.Count);
    }

    [AvaloniaFact]
    public async Task AKeyThatIsRefusedSaysWhyAndOpensNoCard()
    {
        using var fixture = new WindowFixture();
        var (window, tab, session) = await OpenAsync(fixture);
        var cards = new FakeCards();
        window.LinkCards = cards;
        session.SetSelection(new TextRange(new TextPosition(StoryRef.Body, P(tab, 0), 2), new TextPosition(StoryRef.Body, P(tab, 1), 3)));

        Stroke(window, PhysicalKey.K, CommandKey);

        Assert.Equal(LinkWording.ReasonText(LinkRefusal.SeveralParagraphs), window.Status.Hint);
        Assert.Empty(cards.Seen);

        // During a save the commands wait.
        Select(session, tab, 0, 1);
        using (session.BeginSave())
        {
            Stroke(window, PhysicalKey.K, CommandKey);
            Assert.Equal(WriteStrings.ReasonEditSaving, window.Status.Hint);
            Assert.All(Ids, id => Assert.False(window.RunCommand(id), id));
        }

        Assert.Empty(cards.Seen);
    }

    [AvaloniaFact]
    public async Task AnAnswerAfterTheDocumentChangedIsNotApplied()
    {
        using var fixture = new WindowFixture();
        var (window, tab, session) = await OpenAsync(fixture);
        var cards = new FakeCards { Answer = c => Apply("new", Web) };
        window.LinkCards = cards;
        cards.WhileOpen = () => window.ActiveView!.ApplyOperation(ed => ed.InsertText(session.Selection!.Value, "x"));
        Select(session, tab, 0, 0);

        Assert.True(window.RunCommand(WriteCommandIds.LinkInsert));
        WindowFixture.Pump();

        Assert.Empty(Links(tab, 0));
        Assert.Equal(WriteStrings.NoteCardStale, window.Status.Hint);
    }

    [AvaloniaFact]
    public async Task ASecondRunWhileTheCardIsOpenQueuesNoSecondCard()
    {
        using var fixture = new WindowFixture();
        var (window, tab, session) = await OpenAsync(fixture);
        Select(session, tab, 0, 0);

        Assert.True(window.RunCommand(WriteCommandIds.LinkInsert));
        await WindowFixture.WaitAsync(() => window.Host.IsOpen);
        window.RunCommand(WriteCommandIds.LinkInsert);
        WindowFixture.Pump();
        window.Host.ActiveDialog!.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Escape });
        WindowFixture.Pump();

        Assert.False(window.Host.IsOpen);
    }

    [AvaloniaFact]
    public async Task StartupCreatesNoLinkOrFindWork()
    {
        using var fixture = new WindowFixture();
        var window = fixture.Show();
        var drawn = false;
        window.FirstSharpPageDrawn += _ => drawn = true;
        var path = StyledDocx.Write(fixture.Folder, "doc.docx", StyledDocx.Styles, "<w:hyperlink w:anchor=\"x\">" + R("a link") + "</w:hyperlink>");
        var tab = Assert.IsType<Opened>(await window.Flow.OpenAsync(path)).Tab;
        await WindowFixture.WaitAsync(() => drawn);
        await WindowFixture.WaitAsync(() => tab.Runner.PageLayout.IsComplete);
        Settle(window);
        var view = window.ActiveView!;
        view.Focus();
        WindowFixture.Pump();

        Assert.False(window.LinkCardsExist);
        Assert.Equal(0, window.LinkFactReads);
        Assert.Equal(0, view.LinkLookups);
        Assert.Null(tab.Editor);
        Assert.Null(tab.Fields);

        // Typing reads no link facts on the key path either: they wait for the ribbon's refresh.
        var session = tab.EnsureEditor();
        _ = session.Selection;
        Settle(window);
        var reads = window.LinkFactReads;
        window.KeyTextInput("abc");
        Assert.Equal(reads, window.LinkFactReads);
        Assert.Equal(0, view.LinkLookups);
        Assert.False(window.LinkCardsExist);

        // Nothing of find exists before its first use: no controller, no bar, no mark.
        Assert.Equal(0, window.FindControllersMade);
        Assert.Null(window.ActiveFind);
        Assert.Empty(view.FindMarks);
        Assert.False(view.IsShowPending);
        Assert.Same(view, Assert.Single(Assert.IsType<Avalonia.Controls.DockPanel>(window.DocumentPane.Content).Children));

        Assert.True(window.RunCommand(WriteCommandIds.FindOpen));
        Assert.Equal(1, window.FindControllersMade);
    }
}
