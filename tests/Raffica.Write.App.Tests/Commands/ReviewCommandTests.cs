using System.Globalization;
using System.Text;
using System.Xml.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media;
using Raffica.Shell.Frame;
using Raffica.Write;
using Raffica.Write.Commands;
using Raffica.Write.Documents;
using Raffica.Write.Docx.Xml;
using Raffica.Write.Editing;
using Raffica.Write.Model;
using Raffica.Write.Panes;
using Raffica.Write.Platform.MacOS;
using Raffica.Write.Settings;
using Raffica.WriteApp.Tests.Platform;
using Xunit;

namespace Raffica.WriteApp.Tests.Commands;

/// <summary>The Review tab and its ten commands (milestone 4.6a): the catalog entries, icons, wording and menu lines, the rules with a reason for every disabled state, the commands through the window and the start cost.</summary>
public sealed class ReviewCommandTests
{
    private static readonly string[] Ids =
    [
        WriteCommandIds.ShowMarkup, WriteCommandIds.RevisionsPane, WriteCommandIds.AcceptChange, WriteCommandIds.RejectChange, WriteCommandIds.AcceptAll,
        WriteCommandIds.RejectAll, WriteCommandIds.AcceptAuthor, WriteCommandIds.RejectAuthor, WriteCommandIds.NextChange, WriteCommandIds.PreviousChange,
    ];

    private const string Date = "w:date=\"2026-01-01T00:00:00Z\"";

    private static string Ins(int id, string author, string text) => $"<w:ins w:id=\"{id}\" w:author=\"{author}\" {Date}><w:r><w:t>{text}</w:t></w:r></w:ins>";

    private static string Del(int id, string author, string text) => $"<w:del w:id=\"{id}\" w:author=\"{author}\" {Date}><w:r><w:delText>{text}</w:delText></w:r></w:del>";

    private static CatalogCommand Catalog(string id) => WriteCommandCatalog.Commands.Single(c => c.Id == id);

    private static CommandDefinition Command(WriteWindow window, string id) =>
        window.Ribbon.Definition!.Tabs.SelectMany(t => t.Groups).SelectMany(g => g.Commands).Single(c => c.Id == id);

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

    private static void Settle(WriteWindow window)
    {
        window.FormatRefresh?.Flush();
        window.ViewStatesRefresh?.Flush();
        WindowFixture.Pump();
        window.Ribbon.RefreshCommandStates();
        WindowFixture.Pump();
    }

    private static string[] Texts(WriteTab tab) =>
        tab.Docx.Model.Body.Blocks.OfType<Paragraph>().Select(p => ParagraphProjection.Build(p, tab.Runner.PageLayout.ProjectionHost(StoryRef.Body, p)).Text).ToArray();

    [Fact]
    public void TheReviewTabIsBetweenReferencesAndViewWithKeyTipE()
    {
        var letters = WriteCommandCatalog.Tabs.Select(t => t.Letter).ToList();
        var review = letters.IndexOf(WriteRibbon.ReviewLetter);
        Assert.Equal("E", WriteRibbon.ReviewLetter);
        Assert.Equal(letters.IndexOf(WriteRibbon.ReferencesLetter) + 1, review);
        Assert.Equal(letters.IndexOf(WriteRibbon.ViewLetter) - 1, review);
        Assert.Equal(Ids, WriteCommandCatalog.Tabs[review].Groups.Single().Commands.Select(c => c.Id).ToArray());
        Assert.Equal("GroupChanges", WriteCommandCatalog.Tabs[review].Groups.Single().LabelKey);
        Assert.Equal("1", WriteCommandCatalog.Tabs[review].Groups.Single().Digit);
        Assert.All(Ids, id =>
        {
            Assert.True(WriteCommandIds.IsReview(id));
            Assert.Null(Catalog(id).ShortcutFor(macOs: false));
            Assert.Null(Catalog(id).ShortcutFor(macOs: true));
            Assert.False(Catalog(id).TakesPayload);
        });
        Assert.Equal([true, true], Ids.Take(2).Select(id => Catalog(id).Toggle).ToArray());
        Assert.All(Ids.Skip(2), id => Assert.False(Catalog(id).Toggle));

        // No key of any system finds one of them (the page view and the frame own the keys).
        foreach (var key in Enum.GetValues<Key>())
        {
            Assert.DoesNotContain(WriteCommandCatalog.Find(key, KeyModifiers.Control, KeyModifiers.Control, macOs: false)?.Id, Ids);
            Assert.DoesNotContain(WriteCommandCatalog.Find(key, KeyModifiers.Meta, KeyModifiers.Meta, macOs: true)?.Id, Ids);
        }
    }

    [AvaloniaFact]
    public void EveryReviewCommandHasItsOwnIconAndAReasonInEveryDisabledState()
    {
        var keys = XDocument.Load(RepoPaths.Combine("src", "Raffica.Shell", "Styles", "Icons.axaml")).Root!.Elements()
            .Select(e => (string?)e.Attribute(XName.Get("Key", "http://schemas.microsoft.com/winfx/2006/xaml"))).ToList();
        foreach (var id in Ids)
        {
            var command = Catalog(id);
            Assert.Single(WriteCommandCatalog.Commands, c => c.Icon == command.Icon);
            Assert.Single(keys, k => k == "Raffica.Icon." + command.Icon);
            Assert.True(Application.Current!.TryGetResource("Raffica.Icon." + command.Icon, Application.Current!.ActualThemeVariant, out var value));
            Assert.IsAssignableFrom<Geometry>(value);
            foreach (var language in new[] { "en", "de" })
            {
                var culture = CultureInfo.GetCultureInfo(language);
                foreach (var key in new[] { command.NameKey, command.DescriptionKey!, "GroupChanges", "TabReview", "MenuReview" })
                {
                    Assert.False(string.IsNullOrWhiteSpace(WriteStrings.GetIn(key, culture)), key);
                }
            }

            Assert.NotEqual(WriteStrings.GetIn(command.NameKey, CultureInfo.GetCultureInfo("en")), WriteStrings.GetIn(command.NameKey, CultureInfo.GetCultureInfo("de")));
        }

        // Every state: a command that the rules refuse says why, in both languages; a command they allow says nothing.
        var current = CultureInfo.CurrentUICulture;
        try
        {
            foreach (var language in new[] { "en", "de" })
            {
                CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
                var seen = new HashSet<string>();
                foreach (var refusal in Enum.GetValues<ReviewRefusal>())
                {
                    Assert.True(seen.Add(ReviewWording.ReasonText(refusal)), refusal.ToString());
                }

                foreach (var id in Ids)
                {
                    foreach (var blocked in new EditBlockedReason?[] { null, EditBlockedReason.StillOpening, EditBlockedReason.Faulted, EditBlockedReason.Saving })
                    {
                        foreach (var refusal in new ReviewRefusal?[] { null, ReviewRefusal.PrefixDocument, ReviewRefusal.NoChanges, ReviewRefusal.NoneAtCaret })
                        {
                            var rules = new WriteCommandRules(() => true, () => 1.0, () => true, () => new EditCommandState(blocked, true, true, true), reviewFacts: _ => refusal);
                            var reason = rules.ReasonFor(id);
                            Assert.Equal(!rules.Allows(id), reason is not null);
                            if (reason is not null)
                            {
                                Assert.False(string.IsNullOrWhiteSpace(reason), $"{id} {blocked} {refusal}");
                            }
                        }
                    }
                }
            }
        }
        finally
        {
            CultureInfo.CurrentUICulture = current;
        }

        var none = new WriteCommandRules(() => false, () => 1.0);
        Assert.All(Ids, id => Assert.Null(none.ReasonFor(id)));

        // The two switches (the markup and the pane) change what is shown and need a document only: a running save does not disable them, the changes themselves it does.
        var open = new WriteCommandRules(() => true, () => 1.0, () => true, () => new EditCommandState(EditBlockedReason.Saving, true, true, true));
        Assert.True(open.Allows(WriteCommandIds.ShowMarkup));
        Assert.True(open.Allows(WriteCommandIds.RevisionsPane));
        Assert.Null(open.ReasonFor(WriteCommandIds.RevisionsPane));
        Assert.Equal(WriteStrings.ReasonEditSaving, open.ReasonFor(WriteCommandIds.AcceptAll));

        var menuWindow = new WriteMacMenuTests.FakeWindow { HasTab = true };
        menuWindow.Allowed.UnionWith(Ids);
        var menu = new WriteMacMenu(() => menuWindow, () => Task.CompletedTask, WriteMenuPart.Window);
        menu.Refresh();
        var review = menu.Menu.Items.OfType<NativeMenuItem>().Single(i => i.Header == WriteStrings.MenuReview).Menu!.Items.OfType<NativeMenuItem>().ToList();
        foreach (var id in Ids)
        {
            var item = Assert.Single(review, i => i.Header == Catalog(id).Name);
            Assert.Null(item.Gesture);
            item.Command!.Execute(null);
            Assert.Equal("run " + id, menuWindow.Calls[^1]);
        }
    }

    [AvaloniaFact]
    public async Task AcceptAndRejectAreDisabledWithoutARevisionAtTheCaret()
    {
        using var fixture = new WindowFixture();
        var (window, tab, session) = await OpenAsync(fixture, "<w:r><w:t>plain</w:t></w:r>", "<w:r><w:t>one </w:t></w:r>" + Ins(1, "Ann", "new") + "<w:r><w:t> end</w:t></w:r>");
        Caret(session, tab, 0, 2);
        Settle(window);
        foreach (var id in new[] { WriteCommandIds.AcceptChange, WriteCommandIds.RejectChange, WriteCommandIds.AcceptAuthor, WriteCommandIds.RejectAuthor })
        {
            Assert.False(Command(window, id).IsEnabled, id);
            Assert.Equal(WriteStrings.ReasonReviewNoneAtCaret, Command(window, id).CurrentDisabledReason);
            Assert.False(window.RunCommand(id));
        }

        // The change is in the document: the commands for the whole document and the walk are offered.
        Assert.True(Command(window, WriteCommandIds.AcceptAll).IsEnabled);
        Assert.True(Command(window, WriteCommandIds.NextChange).IsEnabled);

        Caret(session, tab, 1, 5);
        Settle(window);
        Assert.All(new[] { WriteCommandIds.AcceptChange, WriteCommandIds.RejectChange, WriteCommandIds.AcceptAuthor, WriteCommandIds.RejectAuthor }, id => Assert.True(Command(window, id).IsEnabled, id));

        // Reject takes the inserted text away, in one step that undo brings back; the focus goes back to the page.
        Command(window, WriteCommandIds.RejectChange).Run!();
        WindowFixture.Pump();
        Assert.Equal(["plain", "one  end"], Texts(tab));
        Assert.True(window.ActiveView!.IsFocused);
        Assert.Equal(1, session.Editor.History.UndoCount);
        Assert.NotNull(session.Editor.History.Undo());
        Assert.Equal(["plain", "one new end"], Texts(tab));
        Assert.Single(RevisionScanner.Scan(tab.Docx.Model).Items);
    }

    [AvaloniaFact]
    public async Task AcceptByAuthorResolvesOnlyThatAuthorsChanges()
    {
        using var fixture = new WindowFixture();
        var (window, tab, session) = await OpenAsync(fixture, Ins(1, "Ann", "aa") + "<w:r><w:t> x </w:t></w:r>" + Ins(2, "Ben", "bb") + "<w:r><w:t> y </w:t></w:r>" + Ins(3, "Ann", "cc"));
        Caret(session, tab, 0, 1);
        Settle(window);
        Assert.True(window.RunCommand(WriteCommandIds.AcceptAuthor));
        WindowFixture.Pump();

        var left = RevisionScanner.Scan(tab.Docx.Model);
        Assert.Equal("Ben", Assert.Single(left.Items).Author);
        Assert.Equal(["aa x bb y cc"], Texts(tab));
        Assert.Equal(1, session.Editor.History.UndoCount);
    }

    [AvaloniaFact]
    public async Task AcceptAllIsDisabledWhileASaveRuns()
    {
        using var fixture = new WindowFixture();
        var (window, tab, session) = await OpenAsync(fixture, "<w:r><w:t>one </w:t></w:r>" + Ins(1, "Ann", "new"));
        Caret(session, tab, 0, 5);
        Settle(window);
        Assert.True(Command(window, WriteCommandIds.AcceptAll).IsEnabled);

        var save = session.BeginSave();
        Settle(window);
        foreach (var id in Ids.Skip(2))
        {
            Assert.False(Command(window, id).IsEnabled, id);
            Assert.Equal(WriteStrings.ReasonEditSaving, Command(window, id).CurrentDisabledReason);
            Assert.False(window.RunCommand(id));
        }

        // The two switches change what is shown, not the document: a save does not stop the markup.
        Assert.True(Command(window, WriteCommandIds.ShowMarkup).IsEnabled);
        Assert.Single(RevisionScanner.Scan(tab.Docx.Model).Items);

        save.Dispose();
        Settle(window);
        Assert.True(Command(window, WriteCommandIds.AcceptAll).IsEnabled);
    }

    [AvaloniaFact]
    public async Task TheTitleShowsHowManyChangesWereLeft()
    {
        using var fixture = new WindowFixture();

        // The mark of the last paragraph of the body can never take effect: "Accept all" resolves the insertion and says it left that one.
        var markAtEnd = $"<w:pPr><w:rPr><w:del w:id=\"9\" w:author=\"Ann\" {Date}/></w:rPr></w:pPr><w:r><w:t>last</w:t></w:r>";
        var (window, tab, session) = await OpenAsync(fixture, "<w:r><w:t>one </w:t></w:r>" + Ins(1, "Ann", "new"), markAtEnd);
        Caret(session, tab, 0, 0);
        Settle(window);
        Assert.True(window.RunCommand(WriteCommandIds.AcceptAll));
        WindowFixture.Pump();

        Assert.Equal(WriteStrings.NoteReviewLeftOne, window.Status.Hint);
        Assert.Equal("one new", Texts(tab)[0]);
        var remaining = Assert.Single(RevisionScanner.Scan(tab.Docx.Model).Items);
        Assert.Equal(RevisionKind.ParagraphMark, remaining.Kind);

        // The count is in the words, in both languages.
        foreach (var language in new[] { "en", "de" })
        {
            var culture = CultureInfo.GetCultureInfo(language);
            var current = CultureInfo.CurrentUICulture;
            try
            {
                CultureInfo.CurrentUICulture = culture;
                Assert.Contains("3", ReviewWording.LeftNote(3), StringComparison.Ordinal);
                Assert.DoesNotContain("{0}", ReviewWording.LeftNote(3), StringComparison.Ordinal);
                Assert.NotEqual(ReviewWording.LeftNote(1), ReviewWording.LeftNote(2));
            }
            finally
            {
                CultureInfo.CurrentUICulture = current;
            }
        }
    }

    [AvaloniaFact]
    public async Task NextAndPreviousMoveTheCaretInDocumentOrderAndGoRound()
    {
        using var fixture = new WindowFixture();
        var (window, tab, session) = await OpenAsync(
            fixture,
            "<w:r><w:t>aaa </w:t></w:r>" + Ins(1, "Ann", "first"),
            "<w:r><w:t>bbb</w:t></w:r>",
            Del(2, "Ben", "gone") + "<w:r><w:t>ccc</w:t></w:r>");
        Caret(session, tab, 0, 0);
        Settle(window);

        int Where() => session.Caret!.Value.Offset + (1000 * Array.IndexOf(tab.Docx.Model.Body.Blocks.ToArray(), session.Caret.Value.Paragraph));

        Assert.True(window.RunCommand(WriteCommandIds.NextChange));
        await WindowFixture.WaitAsync(() => Where() == 4);
        Assert.True(window.RunCommand(WriteCommandIds.NextChange));
        await WindowFixture.WaitAsync(() => Where() == 2000);
        Assert.True(window.RunCommand(WriteCommandIds.NextChange));
        await WindowFixture.WaitAsync(() => Where() == 4);
        Assert.True(window.RunCommand(WriteCommandIds.PreviousChange));
        await WindowFixture.WaitAsync(() => Where() == 2000);
        Assert.True(window.RunCommand(WriteCommandIds.PreviousChange));
        await WindowFixture.WaitAsync(() => Where() == 4);

        // A walk changes no document.
        Assert.False(session.Editor.History.CanUndo);
        Assert.True(window.ActiveView!.IsFocused);
    }

    [AvaloniaFact]
    public async Task TheMarkupSwitchFlipsTheWindowStateOnly()
    {
        using var fixture = new WindowFixture();
        var (window, tab, _) = await OpenAsync(fixture, "<w:r><w:t>one</w:t></w:r>");
        var revision = tab.Docx.Model.Edits.Revision;
        Assert.True(window.MarkupOn);
        Assert.True(Command(window, WriteCommandIds.ShowMarkup).IsChecked);

        Command(window, WriteCommandIds.ShowMarkup).Run!();
        WindowFixture.Pump();
        Assert.False(window.MarkupOn);
        Assert.False(Command(window, WriteCommandIds.ShowMarkup).IsChecked);
        Assert.Equal(revision, tab.Docx.Model.Edits.Revision);

        // The pane switch needs a document only; it toggles the choice of the right slot and the command follows it.
        Assert.True(Command(window, WriteCommandIds.RevisionsPane).IsEnabled);
        Assert.False(Command(window, WriteCommandIds.RevisionsPane).IsChecked);
        Assert.True(window.RunCommand(WriteCommandIds.RevisionsPane));
        WindowFixture.Pump();
        Assert.Equal(RightPane.Revisions, window.Current);
        Assert.True(window.IsRevisionsOpen);
        Assert.True(Command(window, WriteCommandIds.RevisionsPane).IsChecked);
        Assert.True(window.RunCommand(WriteCommandIds.RevisionsPane));
        WindowFixture.Pump();
        Assert.Equal(RightPane.None, window.Current);
        Assert.False(Command(window, WriteCommandIds.RevisionsPane).IsChecked);
    }

    [AvaloniaFact]
    public async Task StartupCreatesNoReviewWork()
    {
        using var fixture = new WindowFixture();
        var (window, tab, session) = await OpenAsync(fixture, "<w:r><w:t>one </w:t></w:r>" + Ins(1, "Ann", "new"));
        Caret(session, tab, 0, 5);
        Settle(window);
        Assert.False(window.ReviewFactsExist);
        Assert.Equal(0, window.ReviewFactReads);

        // The page view draws the markup of this file (it opened with one), and that asked for nothing of the review: no scan of the revisions, no facts, and the whole file was not walked for it (the first read held the revision).
        Assert.True(tab.Runner.PageLayout.Markup);
        Assert.Equal(0, tab.Runner.MarkupScans);
        Assert.Equal(WriteRibbon.HomeLetter, window.Ribbon.ActiveTab!.Letter);

        // No pane, no slot and no choice exist before the user asks for the revisions pane.
        Assert.Null(window.RevisionsOf(tab));
        Assert.Equal(RightPane.None, window.Current);
        Assert.Null(window.FormattingHost);

        // The first question of a command that needs the facts reads the document once; the same caret and stamp read nothing more.
        Assert.True(Command(window, WriteCommandIds.AcceptChange).IsEnabled);
        var reads = window.ReviewFactReads;
        Assert.Equal(1, reads);
        _ = Command(window, WriteCommandIds.RejectAll).IsEnabled;
        _ = Command(window, WriteCommandIds.AcceptAuthor).IsEnabled;
        Assert.Equal(reads, window.ReviewFactReads);
    }

    [AvaloniaFact]
    public async Task AnUndoInsideThePauseDoesNotLeaveAStaleScanBehindTheFacts()
    {
        using var fixture = new WindowFixture();
        var (window, tab, session) = await OpenAsync(fixture, "<w:r><w:t>one </w:t></w:r>" + Ins(1, "Ann", "new"));
        Caret(session, tab, 0, 5);
        Settle(window);
        Assert.True(Command(window, WriteCommandIds.NextChange).IsEnabled);
        Assert.True(Command(window, WriteCommandIds.AcceptChange).IsEnabled);

        // An edit and its undo bring back the stamp the facts were read at, with the paragraphs of the document replaced by new objects: the walk must count the changes of this state.
        var at = new TextPosition(StoryRef.Body, P(tab, 0), 0);
        Assert.NotNull(window.ActiveView!.ApplyOperation(ed => ed.InsertText(new TextRange(at, at), "x")));
        Assert.True(window.RunCommand(WriteCommandIds.Undo));
        WindowFixture.Pump();
        Caret(session, tab, 0, 5);
        Settle(window);
        Assert.True(Command(window, WriteCommandIds.NextChange).IsEnabled);
        Assert.True(Command(window, WriteCommandIds.PreviousChange).IsEnabled);
        Assert.True(Command(window, WriteCommandIds.AcceptChange).IsEnabled);
    }

    private static void AddFootnote(WriteTab tab, string inner)
    {
        const string W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
        using var notes = new MemoryStream(Encoding.UTF8.GetBytes($"<w:footnotes xmlns:w=\"{W}\"><w:footnote w:id=\"1\"><w:p>{inner}</w:p></w:footnote></w:footnotes>"));
        tab.Docx.Model.Footnotes = NotesXml.Read(notes, "footnotes");
    }

    [AvaloniaFact]
    public async Task InTheWritingViewNextNeverStopsInANoteItDoesNotDraw()
    {
        using var fixture = new WindowFixture();
        var (window, tab, session) = await OpenAsync(fixture, "<w:r><w:t>aa </w:t></w:r>" + Ins(1, "Ann", "one"), "<w:r><w:t>bb </w:t></w:r>" + Ins(2, "Ann", "two"));
        AddFootnote(tab, Ins(3, "Ann", "note"));
        window.SetView(WriteView.Writing);
        await WindowFixture.WaitAsync(() => window.ActiveView is { Mode: WriteView.Writing, IsLayoutComplete: true });
        Caret(session, tab, 1, 3);
        Settle(window);

        // The last change of the body is under the caret and a note change follows it in the file: Next goes round to the first change of the body.
        Assert.True(Command(window, WriteCommandIds.NextChange).IsEnabled);
        Assert.True(window.RunCommand(WriteCommandIds.NextChange));
        await WindowFixture.WaitAsync(() => ReferenceEquals(session.Caret!.Value.Paragraph, P(tab, 0)));
        Assert.Equal(StoryRef.Body, session.Caret!.Value.Story);
        Assert.Equal(3, session.Caret.Value.Offset);

        Assert.True(window.RunCommand(WriteCommandIds.PreviousChange));
        await WindowFixture.WaitAsync(() => ReferenceEquals(session.Caret!.Value.Paragraph, P(tab, 1)));
        Assert.Equal(StoryRef.Body, session.Caret!.Value.Story);

        // The page view offers the note as well.
        Assert.Equal(3, RevisionLocator.Navigable(tab.Docx.Model, RevisionScanner.Scan(tab.Docx.Model)));
        Assert.Equal(2, RevisionLocator.Navigable(tab.Docx.Model, RevisionScanner.Scan(tab.Docx.Model), includeNotes: false));
    }

    [AvaloniaFact]
    public async Task WhenEveryChangeIsInANoteTheWalkIsDisabledInTheWritingViewOnly()
    {
        using var fixture = new WindowFixture();
        var (window, tab, session) = await OpenAsync(fixture, "<w:r><w:t>plain</w:t></w:r>");
        AddFootnote(tab, Ins(3, "Ann", "note"));
        Caret(session, tab, 0, 0);
        Settle(window);
        Assert.True(Command(window, WriteCommandIds.NextChange).IsEnabled);
        Assert.True(Command(window, WriteCommandIds.PreviousChange).IsEnabled);

        window.SetView(WriteView.Writing);
        await WindowFixture.WaitAsync(() => window.ActiveView is { Mode: WriteView.Writing, IsLayoutComplete: true });
        Settle(window);
        foreach (var id in new[] { WriteCommandIds.NextChange, WriteCommandIds.PreviousChange })
        {
            Assert.False(Command(window, id).IsEnabled, id);
            Assert.Equal(WriteStrings.ReasonReviewNone, Command(window, id).CurrentDisabledReason);
            Assert.False(window.RunCommand(id));
        }

        // Accept all still sees the change in the note (the operation does not depend on what is drawn).
        Assert.True(Command(window, WriteCommandIds.AcceptAll).IsEnabled);

        window.SetView(WriteView.Page);
        await WindowFixture.WaitAsync(() => window.ActiveView is { Mode: WriteView.Page, IsLayoutComplete: true });
        Settle(window);
        Assert.True(Command(window, WriteCommandIds.NextChange).IsEnabled);
    }

    [AvaloniaFact]
    public async Task MovingTheCaretNeverScansAgainAndAnEditDoes()
    {
        using var fixture = new WindowFixture();
        var (window, tab, session) = await OpenAsync(fixture, "<w:r><w:t>aa </w:t></w:r>" + Ins(1, "Ann", "one"), "<w:r><w:t>bb</w:t></w:r>");
        Caret(session, tab, 0, 4);
        Settle(window);
        Assert.True(Command(window, WriteCommandIds.AcceptChange).IsEnabled);
        Assert.Equal(1, window.ReviewFactReads);

        Caret(session, tab, 1, 1);
        Settle(window);
        Assert.False(Command(window, WriteCommandIds.AcceptChange).IsEnabled);
        Caret(session, tab, 0, 5);
        Settle(window);
        Assert.True(Command(window, WriteCommandIds.AcceptChange).IsEnabled);
        _ = Command(window, WriteCommandIds.AcceptAll).IsEnabled;
        _ = Command(window, WriteCommandIds.NextChange).IsEnabled;
        Assert.Equal(1, window.ReviewFactReads);

        Assert.NotNull(window.ActiveView!.ApplyOperation(ed => ed.InsertText(session.Selection!.Value, "x")));
        Settle(window);
        _ = Command(window, WriteCommandIds.AcceptChange).IsEnabled;
        Assert.Equal(2, window.ReviewFactReads);
    }

    [AvaloniaFact]
    public async Task AcceptKeepsTheTextRejectAllAndRejectByAuthorUndoAsOneStep()
    {
        using var fixture = new WindowFixture();
        var (window, tab, session) = await OpenAsync(fixture, "<w:r><w:t>aa </w:t></w:r>" + Ins(1, "Ann", "one"), "<w:r><w:t>bb </w:t></w:r>" + Ins(2, "Ben", "two") + Del(3, "Ann", "gone"));
        Caret(session, tab, 0, 4);
        Settle(window);
        Assert.True(window.RunCommand(WriteCommandIds.AcceptChange));
        WindowFixture.Pump();
        Assert.Equal(["aa one", "bb two"], Texts(tab));
        Assert.Equal(2, RevisionScanner.Scan(tab.Docx.Model).Count);
        Assert.NotNull(session.Editor.History.Undo());

        Caret(session, tab, 1, 4);
        Settle(window);
        Assert.True(window.RunCommand(WriteCommandIds.RejectAuthor));
        WindowFixture.Pump();
        Assert.Equal("Ann", Assert.Single(RevisionScanner.Scan(tab.Docx.Model).Items.Select(i => i.Author).Distinct()));

        Assert.True(window.RunCommand(WriteCommandIds.RejectAll));
        WindowFixture.Pump();
        Assert.Equal(0, RevisionScanner.Scan(tab.Docx.Model).Count);
        Assert.Equal(["aa ", "bb gone"], Texts(tab));
    }

    [AvaloniaFact]
    public async Task APrefixDocumentAndAFailedSessionAndAMissingChangeSayWhy()
    {
        using var fixture = new WindowFixture();
        var (window, tab, session) = await OpenAsync(fixture, "<w:r><w:t>aa </w:t></w:r>" + Ins(1, "Ann", "one"), "<w:r><w:t>bb</w:t></w:r>");
        var notes = new List<string>();
        window.ActiveView!.StructureNote += notes.Add;
        var revision = tab.Docx.Model.Edits.Revision;

        // No change at the caret (the rules would have said so; the view says it when asked anyway).
        Caret(session, tab, 1, 1);
        Assert.True(window.ActiveView.RunReviewCommand(WriteCommandIds.AcceptChange));
        Assert.Equal([WriteStrings.ReasonReviewNoneAtCaret], notes);

        // A prefix document changes nothing.
        window.ActiveView.PrefixProbe = () => true;
        Assert.True(window.ActiveView.RunReviewCommand(WriteCommandIds.AcceptAll));
        Assert.Equal(WriteStrings.ReasonReviewPrefix, notes[^1]);
        window.ActiveView.PrefixProbe = null;
        Assert.Equal(revision, tab.Docx.Model.Edits.Revision);

        // A failed session is disabled with the reason of the failure, and the commands do nothing.
        tab.Runner.FailEdit(new InvalidOperationException("layout failed"));
        Settle(window);
        Assert.False(Command(window, WriteCommandIds.AcceptAll).IsEnabled);
        Assert.Equal(WriteStrings.EditUnavailable, Command(window, WriteCommandIds.AcceptAll).CurrentDisabledReason);
        Assert.Equal(WriteStrings.EditUnavailable, Command(window, WriteCommandIds.NextChange).CurrentDisabledReason);
        Assert.Equal(revision, tab.Docx.Model.Edits.Revision);
    }
}
