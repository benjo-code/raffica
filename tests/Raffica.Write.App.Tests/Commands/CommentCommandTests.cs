using System.Globalization;
using System.Xml.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Raffica.Shell.Frame;
using Raffica.Write;
using Raffica.Write.Commands;
using Raffica.Write.Documents;
using Raffica.Write.Editing;
using Raffica.Write.Model;
using Raffica.Write.Panes;
using Raffica.Write.Platform.MacOS;
using Raffica.WriteApp.Tests.Platform;
using Xunit;

namespace Raffica.WriteApp.Tests.Commands;

/// <summary>
/// The eight comment commands of the Review tab (milestone 4.6b, Task 8): the catalog entries, icons, wording and menu lines, the rules with a reason for every disabled state, the commands through the window (a new comment on the word
/// at the caret, reply, resolve or reopen, delete, the walk through the threads, the pane switch and the author's name) and the start cost.
/// </summary>
public sealed class CommentCommandTests
{
    private static readonly string[] Ids =
    [
        WriteCommandIds.CommentAdd, WriteCommandIds.CommentReply, WriteCommandIds.CommentResolve, WriteCommandIds.CommentDelete,
        WriteCommandIds.CommentNext, WriteCommandIds.CommentPrevious, WriteCommandIds.CommentPane, WriteCommandIds.CommentAuthorName,
    ];

    private static readonly CommentAuthor Ann = new("Ann Test", "AT");

    private static CatalogCommand Catalog(string id) => WriteCommandCatalog.Commands.Single(c => c.Id == id);

    private static CommandDefinition Command(WriteWindow window, string id) =>
        window.Ribbon.Definition!.Tabs.SelectMany(t => t.Groups).SelectMany(g => g.Commands).Single(c => c.Id == id);

    private static string T(string text) => $"<w:r><w:t xml:space=\"preserve\">{text}</w:t></w:r>";

    private static async Task<(WriteWindow Window, WriteTab Tab, EditSession Session)> OpenAsync(WindowFixture fixture, params string[] paragraphs)
    {
        var path = StyledDocx.Write(fixture.Folder, "doc.docx", StyledDocx.Styles, paragraphs.Length == 0 ? [T("alpha beta"), T("gamma delta"), T("epsilon zeta")] : paragraphs);
        var window = fixture.Show();
        window.AuthorCardOverride = (_, _) => Task.FromResult<(string Name, string Initials)?>((Ann.Name, Ann.Initials));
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

    private static IList<Comment> Comments(WriteTab tab) => tab.Docx.Model.Comments?.Comments ?? [];

    private static void Add(WriteWindow window, EditSession session, WriteTab tab, int paragraph, int from, int to, string text, CommentAuthor? author = null)
    {
        session.SetSelection(new TextRange(new TextPosition(StoryRef.Body, P(tab, paragraph), from), new TextPosition(StoryRef.Body, P(tab, paragraph), to)));
        Assert.NotNull(window.ActiveView!.ApplyOperation(ed => ed.AddComment(session.Selection!.Value, text, author ?? Ann)));
        WindowFixture.Pump();
    }

    private static void Press(Control control)
    {
        control.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        WindowFixture.Pump();
    }

    [Fact]
    public void TheCommentGroupIsDigitTwoOfTheReviewTabAndHasNoKeys()
    {
        var review = WriteCommandCatalog.Tabs.Single(t => t.Letter == WriteRibbon.ReviewLetter);
        Assert.Equal(["GroupChanges", "GroupComments", "GroupProofing"], review.Groups.Select(g => g.LabelKey).ToArray());
        var group = review.Groups[1];
        Assert.Equal("2", group.Digit);
        Assert.Equal(Ids, group.Commands.Select(c => c.Id).ToArray());
        Assert.Equal(["21", "22", "23", "24", "25", "26", "27", "28"], group.Commands.Select(c => c.FieldCode).ToArray());
        Assert.Equal(CommandSize.Large, Catalog(WriteCommandIds.CommentAdd).Size);
        Assert.Equal([WriteCommandIds.CommentPane], Ids.Where(id => Catalog(id).Toggle).ToArray());
        Assert.All(Ids, id =>
        {
            Assert.True(WriteCommandIds.IsComment(id));
            Assert.False(WriteCommandIds.IsReview(id));
            Assert.Null(Catalog(id).ShortcutFor(macOs: false));
            Assert.Null(Catalog(id).ShortcutFor(macOs: true));
            Assert.False(Catalog(id).TakesPayload);
        });

        // The key tips of the whole tab: every code is its own, and none begins another one.
        var codes = review.Groups.SelectMany(g => g.Commands.Select(c => c.FieldCode)).ToList();
        Assert.Equal(codes.Count, codes.Distinct().Count());
        foreach (var code in codes)
        {
            Assert.DoesNotContain(codes, other => other != code && other.StartsWith(code, StringComparison.Ordinal));
        }

        // No key of any system finds one of them (the page view and the frame own the keys).
        foreach (var key in Enum.GetValues<Key>())
        {
            Assert.DoesNotContain(WriteCommandCatalog.Find(key, KeyModifiers.Control, KeyModifiers.Control, macOs: false)?.Id, Ids);
            Assert.DoesNotContain(WriteCommandCatalog.Find(key, KeyModifiers.Meta, KeyModifiers.Meta, macOs: true)?.Id, Ids);
            Assert.DoesNotContain(WriteCommandCatalog.Find(key, KeyModifiers.None, KeyModifiers.Control, macOs: false)?.Id, Ids);
        }
    }

    [AvaloniaFact]
    public void EveryCommentCommandHasItsOwnIconAndAReasonInEveryDisabledState()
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
                foreach (var key in new[] { command.NameKey, command.DescriptionKey!, "GroupComments", "TabReview", "MenuReview" })
                {
                    Assert.False(string.IsNullOrWhiteSpace(WriteStrings.GetIn(key, culture)), key);
                }
            }

            Assert.NotEqual(WriteStrings.GetIn(command.NameKey, CultureInfo.GetCultureInfo("en")), WriteStrings.GetIn(command.NameKey, CultureInfo.GetCultureInfo("de")));
        }

        // Every state: a command that the rules refuse says why, in both languages; a command they allow says nothing.
        var asks = new List<CommentAsk> { CommentAsk.Clear };
        asks.AddRange(Enum.GetValues<CommentRefusal>().Where(r => r != CommentRefusal.None).Select(r => new CommentAsk(r, CommentGap.None)));
        asks.AddRange(Enum.GetValues<CommentGap>().Where(g => g != CommentGap.None).Select(g => new CommentAsk(CommentRefusal.None, g)));
        var current = CultureInfo.CurrentUICulture;
        try
        {
            foreach (var language in new[] { "en", "de" })
            {
                CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);

                // A wording for every refusal of the editor and every gap, each its own.
                var seen = new HashSet<string>();
                foreach (var refusal in Enum.GetValues<CommentRefusal>().Where(r => r != CommentRefusal.None))
                {
                    Assert.True(seen.Add(CommentWording.ReasonText(refusal)!), refusal.ToString());
                }

                foreach (var gap in Enum.GetValues<CommentGap>().Where(g => g != CommentGap.None))
                {
                    Assert.True(seen.Add(CommentAskWording.ReasonText(gap)!), gap.ToString());
                }

                foreach (var id in Ids)
                {
                    foreach (var blocked in new EditBlockedReason?[] { null, EditBlockedReason.StillOpening, EditBlockedReason.Faulted, EditBlockedReason.Saving })
                    {
                        foreach (var ask in asks)
                        {
                            var rules = new WriteCommandRules(() => true, () => 1.0, () => true, () => new EditCommandState(blocked, true, true, true), commentFacts: _ => ask);
                            var reason = rules.ReasonFor(id);
                            Assert.Equal(!rules.Allows(id), reason is not null);
                            if (reason is not null)
                            {
                                Assert.False(string.IsNullOrWhiteSpace(reason), $"{id} {blocked} {ask}");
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

        // The pane and the author's name change what is shown and the settings, never the document: a running save does not stop them, the commands on the document it does.
        var saving = new WriteCommandRules(() => true, () => 1.0, () => true, () => new EditCommandState(EditBlockedReason.Saving, true, true, true));
        Assert.True(saving.Allows(WriteCommandIds.CommentPane));
        Assert.True(saving.Allows(WriteCommandIds.CommentAuthorName));
        Assert.Null(saving.ReasonFor(WriteCommandIds.CommentPane));
        Assert.All(Ids.Take(6), id => Assert.Equal(WriteStrings.ReasonEditSaving, saving.ReasonFor(id)));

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
    public async Task AddIsDisabledInAHeaderAndWithAReasonDuringASave()
    {
        using var fixture = new WindowFixture();
        var window = fixture.Show();
        var tab = Assert.IsType<Opened>(await window.Flow.OpenAsync(WindowFixture.Thesis)).Tab;
        tab.Runner.LeaseWaitTimeout = TimeSpan.FromSeconds(60);
        tab.Runner.Start();
        await WindowFixture.WaitAsync(() => tab.Runner.FullModelReady || tab.Runner.IsFaulted);
        Assert.True(tab.Runner.FullModelReady);
        var session = tab.EnsureEditor();
        _ = session.Selection;

        // A caret in the text of the body takes a comment; the same command in a footer says why not.
        Caret(session, tab, 0, 0);
        var footer = tab.Docx.Model.HeadersFooters.First(h => h.Value.Kind == HeaderFooterKind.Footer && h.Value.Content.Blocks.OfType<Paragraph>().Any());
        var inFooter = new TextPosition(new StoryRef(StoryKind.HeaderFooter, footer.Key), footer.Value.Content.Blocks.OfType<Paragraph>().First(), 0);
        session.SetSelection(new TextRange(inFooter, inFooter));
        Settle(window);
        Assert.False(Command(window, WriteCommandIds.CommentAdd).IsEnabled);
        Assert.Equal(WriteStrings.ReasonCommentInHeaderOrFooter, Command(window, WriteCommandIds.CommentAdd).CurrentDisabledReason);
        Assert.False(window.RunCommand(WriteCommandIds.CommentAdd));
        Assert.Empty(Comments(tab));

        var inBody = new TextPosition(StoryRef.Body, tab.Docx.Model.Body.Blocks.OfType<Paragraph>().First(p => p.Inlines.Count > 0), 1);
        session.SetSelection(new TextRange(inBody, inBody));
        Settle(window);
        Assert.True(Command(window, WriteCommandIds.CommentAdd).IsEnabled, Command(window, WriteCommandIds.CommentAdd).CurrentDisabledReason);

        var save = session.BeginSave();
        Settle(window);
        foreach (var id in Ids.Take(6))
        {
            Assert.False(Command(window, id).IsEnabled, id);
            Assert.Equal(WriteStrings.ReasonEditSaving, Command(window, id).CurrentDisabledReason);
            Assert.False(window.RunCommand(id));
        }

        Assert.True(Command(window, WriteCommandIds.CommentPane).IsEnabled);
        save.Dispose();
        Settle(window);
        Assert.True(Command(window, WriteCommandIds.CommentAdd).IsEnabled);
    }

    [AvaloniaFact]
    public async Task AddOnTheWordAtTheCaretWhenNothingIsSelected()
    {
        using var fixture = new WindowFixture();
        var (window, tab, session) = await OpenAsync(fixture);
        Assert.Equal(string.Empty, window.Settings.App.AuthorName);
        Caret(session, tab, 0, 2);
        Settle(window);
        Assert.True(Command(window, WriteCommandIds.CommentAdd).IsEnabled);

        // The author's name is asked first (the card answers at once here), the pane and its composer open for the word at the caret.
        Assert.True(window.RunCommand(WriteCommandIds.CommentAdd));
        await WindowFixture.WaitAsync(() => window.CommentsOf(tab) is { IsComposerOpen: true });
        Assert.Equal("Ann Test", window.Settings.App.AuthorName);
        var pane = window.CommentsOf(tab)!;
        Assert.Equal(CommentPostKind.Add, pane.ComposerKind);
        window.UpdateLayout();
        WindowFixture.Pump();
        ((TextBox)pane.ControlOf("PART_Composer")!).Text = "look here";
        Press(pane.ControlOf("PART_Post")!);

        var comment = Assert.Single(Comments(tab));
        Assert.Equal("Ann Test", comment.Author);
        var range = session.Editor.RangeOfComment(comment)!.Value;
        Assert.Equal((0, 5), (range.Start.Offset, range.End.Offset));
        Assert.Equal(1, session.Editor.History.UndoCount);
    }

    [AvaloniaFact]
    public async Task ACancelledAuthorCardWritesNothingAndTheChangeMyNameCommandSavesOnlyAnAnswer()
    {
        using var fixture = new WindowFixture();
        var (window, tab, session) = await OpenAsync(fixture);
        var answers = new Queue<(string Name, string Initials)?>([null, ("Zed Quill", "ZQ"), null]);
        var shown = new List<(string, string)>();
        window.AuthorCardOverride = (name, initials) =>
        {
            shown.Add((name, initials));
            return Task.FromResult(answers.Dequeue());
        };

        Caret(session, tab, 0, 2);
        Settle(window);
        Assert.True(window.RunCommand(WriteCommandIds.CommentAdd));
        await WindowFixture.WaitAsync(() => shown.Count == 1);
        Assert.Equal(string.Empty, window.Settings.App.AuthorName);
        Assert.Null(window.CommentsOf(tab));
        Assert.Empty(Comments(tab));

        // The command always asks, with the saved name; an answer is saved and a Cancel is not.
        Assert.True(Command(window, WriteCommandIds.CommentAuthorName).IsEnabled);
        Assert.True(window.RunCommand(WriteCommandIds.CommentAuthorName));
        await WindowFixture.WaitAsync(() => window.Settings.App.AuthorName == "Zed Quill");
        Assert.Equal("ZQ", window.Settings.App.AuthorInitials);
        Assert.True(window.RunCommand(WriteCommandIds.CommentAuthorName));
        await WindowFixture.WaitAsync(() => shown.Count == 3);
        Assert.Equal(("Zed Quill", "ZQ"), shown[2]);
        Assert.Equal("Zed Quill", window.Settings.App.AuthorName);
        Assert.Empty(Comments(tab));
    }

    [AvaloniaFact]
    public async Task ReplyResolveAndDeleteActOnTheThreadAtTheCaret()
    {
        using var fixture = new WindowFixture();
        var (window, tab, session) = await OpenAsync(fixture);
        window.Settings.SetAuthor(Ann.Name, Ann.Initials);
        Add(window, session, tab, 0, 0, 5, "first");
        var rootId = Comments(tab).Single().Id;
        Assert.NotNull(window.ActiveView!.ApplyOperation(ed => ed.ReplyToComment(rootId, "answer", new CommentAuthor("Bob", "B"))));
        Assert.Equal(2, Comments(tab).Count);

        // Away from every comment the three commands say so.
        Caret(session, tab, 1, 2);
        Settle(window);
        foreach (var id in new[] { WriteCommandIds.CommentReply, WriteCommandIds.CommentResolve, WriteCommandIds.CommentDelete })
        {
            Assert.False(Command(window, id).IsEnabled, id);
            Assert.Equal(WriteStrings.ReasonCommentNoneAtCaret, Command(window, id).CurrentDisabledReason);
            Assert.False(window.RunCommand(id));
        }

        // In a comment they are offered. Resolve acts on the root and turns into Reopen for a resolved thread, one step each time.
        Caret(session, tab, 0, 2);
        Settle(window);
        Assert.All(new[] { WriteCommandIds.CommentReply, WriteCommandIds.CommentResolve, WriteCommandIds.CommentDelete }, id => Assert.True(Command(window, id).IsEnabled, id));
        var steps = session.Editor.History.UndoCount;
        Assert.True(window.RunCommand(WriteCommandIds.CommentResolve));
        WindowFixture.Pump();
        Assert.True(Comments(tab).Single(c => c.Id == rootId).Done);
        Assert.Equal(WriteStrings.NoteCommentResolved, window.Status.Hint);
        Assert.Equal(steps + 1, session.Editor.History.UndoCount);
        Assert.True(window.ActiveView!.IsFocused);
        Settle(window);
        Assert.True(window.RunCommand(WriteCommandIds.CommentResolve));
        WindowFixture.Pump();
        Assert.False(Comments(tab).Single(c => c.Id == rootId).Done);
        Assert.Equal(WriteStrings.NoteCommentReopened, window.Status.Hint);

        // Reply opens the composer of the pane for the thread and posts under the saved name.
        Assert.True(window.RunCommand(WriteCommandIds.CommentReply));
        await WindowFixture.WaitAsync(() => window.CommentsOf(tab) is { IsComposerOpen: true });
        var pane = window.CommentsOf(tab)!;
        Assert.Equal(CommentPostKind.Reply, pane.ComposerKind);
        window.UpdateLayout();
        WindowFixture.Pump();
        ((TextBox)pane.ControlOf("PART_Composer")!).Text = "second answer";
        Press(pane.ControlOf("PART_Post")!);
        Assert.Equal(3, Comments(tab).Count);
        Assert.Contains(Comments(tab), c => CommentText.PlainText(c) == "second answer" && c.Author == "Ann Test");

        // Delete takes the thread with its replies as one step, and undo brings all of them back; no question is asked.
        Caret(session, tab, 0, 2);
        Settle(window);
        steps = session.Editor.History.UndoCount;
        Assert.True(window.RunCommand(WriteCommandIds.CommentDelete));
        WindowFixture.Pump();
        Assert.Empty(Comments(tab));
        Assert.Equal(WriteStrings.NoteCommentDeleted, window.Status.Hint);
        Assert.Equal(steps + 1, session.Editor.History.UndoCount);
        Assert.NotNull(session.Editor.History.Undo());
        Assert.Equal(3, Comments(tab).Count);
    }


    [AvaloniaFact]
    public async Task ResolveAndDeleteBeforeAnyEditingSessionExistsNeverDoNothingSilently()
    {
        using var fixture = new WindowFixture();
        var path = Panes.CommentsPaneTests.WriteWithComments(fixture.Folder, "doc.docx", [Panes.CommentsPaneTests.CommentXml(1, "on the first word")], Panes.CommentsPaneTests.Marked(1, string.Empty, "alpha", " beta"), T("gamma delta"));
        var window = fixture.Show();
        var tab = Assert.IsType<Opened>(await window.Flow.OpenAsync(path)).Tab;
        tab.Runner.LeaseWaitTimeout = TimeSpan.FromSeconds(60);
        tab.Runner.Start();
        await WindowFixture.WaitAsync(() => tab.Runner.FullModelReady || tab.Runner.IsFaulted);
        await WindowFixture.WaitAsync(() => window.ActiveView is { IsLayoutComplete: true });
        window.ActiveView!.Focus();

        // Nothing has been edited, so no session exists; the command makes it and acts on the comment at the start (where the caret begins).
        Assert.Null(tab.Editor);
        Assert.True(window.RunCommand(WriteCommandIds.CommentResolve));
        WindowFixture.Pump();
        Assert.NotNull(tab.Editor);
        Assert.True(Comments(tab).Single().Done);
        Assert.Equal(WriteStrings.NoteCommentResolved, window.Status.Hint);

        // With the caret elsewhere the rules disable the command with its reason (a disabled button says why; nothing runs).
        Caret(tab.Editor!, tab, 1, 2);
        Settle(window);
        Assert.False(window.RunCommand(WriteCommandIds.CommentDelete));
        WindowFixture.Pump();
        Assert.Single(Comments(tab));
        Assert.Equal(WriteStrings.ReasonCommentNoneAtCaret, Command(window, WriteCommandIds.CommentDelete).CurrentDisabledReason);
    }

    [AvaloniaFact]
    public async Task TheCommentChosenInThePaneIsWhatTheCommandsActOn()
    {
        using var fixture = new WindowFixture();
        var (window, tab, session) = await OpenAsync(fixture);
        window.Settings.SetAuthor(Ann.Name, Ann.Initials);
        Add(window, session, tab, 0, 0, 5, "first");
        var rootId = Comments(tab).Single().Id;
        Assert.NotNull(window.ActiveView!.ApplyOperation(ed => ed.ReplyToComment(rootId, "answer", new CommentAuthor("Bob", "B"))));
        window.ShowComments();
        WindowFixture.Pump();
        var pane = window.CommentsOf(tab)!;
        pane.Refresh.Flush();
        WindowFixture.Pump();

        // The reply row is chosen: Delete takes that reply only, the root stays.
        ((ListBox)pane.ControlOf("PART_List")!).SelectedIndex = 1;
        WindowFixture.Pump();
        Assert.Equal("answer", CommentText.PlainText(pane.SelectedComment!));
        Settle(window);
        Assert.True(Command(window, WriteCommandIds.CommentDelete).IsEnabled);
        Assert.True(window.RunCommand(WriteCommandIds.CommentDelete));
        WindowFixture.Pump();
        Assert.Equal(["first"], Comments(tab).Select(CommentText.PlainText).ToArray());
    }

    [AvaloniaFact]
    public async Task NextAndPreviousMoveAcrossThreads()
    {
        using var fixture = new WindowFixture();
        var (window, tab, session) = await OpenAsync(fixture);
        Add(window, session, tab, 2, 0, 7, "third");
        Add(window, session, tab, 0, 1, 5, "first");
        Add(window, session, tab, 1, 6, 11, "second");
        Caret(session, tab, 0, 0);
        Settle(window);
        Assert.True(Command(window, WriteCommandIds.CommentNext).IsEnabled);
        Assert.True(Command(window, WriteCommandIds.CommentPrevious).IsEnabled);

        int Where() => (1000 * tab.Docx.Model.Body.Blocks.IndexOf(session.Caret!.Value.Paragraph)) + session.Selection!.Value.Start.Offset;

        // From before the first comment the walk goes to the first, then on in the order of the text (not of the part), and round with a note.
        Assert.True(window.RunCommand(WriteCommandIds.CommentNext));
        await WindowFixture.WaitAsync(() => Where() == 1 && session.Selection!.Value.End.Offset == 5);
        Assert.True(window.RunCommand(WriteCommandIds.CommentNext));
        await WindowFixture.WaitAsync(() => Where() == 1006);
        Assert.True(window.RunCommand(WriteCommandIds.CommentNext));
        await WindowFixture.WaitAsync(() => Where() == 2000);
        Assert.True(window.RunCommand(WriteCommandIds.CommentNext));
        await WindowFixture.WaitAsync(() => Where() == 1);
        Assert.Equal(WriteStrings.NoteCommentWrappedForward, window.Status.Hint);
        Assert.True(window.RunCommand(WriteCommandIds.CommentPrevious));
        await WindowFixture.WaitAsync(() => Where() == 2000);
        Assert.Equal(WriteStrings.NoteCommentWrappedBack, window.Status.Hint);
        Assert.True(window.RunCommand(WriteCommandIds.CommentPrevious));
        await WindowFixture.WaitAsync(() => Where() == 1006);

        // A walk changes no document, and the keyboard stays on the page.
        Assert.Equal(3, session.Editor.History.UndoCount);
        Assert.True(window.ActiveView!.IsFocused);
    }

    [AvaloniaFact]
    public async Task ThePaneSwitchFollowsThePaneAndTheWalkChoosesItsRow()
    {
        using var fixture = new WindowFixture();
        var (window, tab, session) = await OpenAsync(fixture);
        Add(window, session, tab, 0, 1, 5, "first");
        Add(window, session, tab, 1, 0, 5, "second");
        Caret(session, tab, 0, 0);
        Settle(window);
        Assert.False(Command(window, WriteCommandIds.CommentPane).IsChecked);
        Assert.True(window.RunCommand(WriteCommandIds.CommentPane));
        WindowFixture.Pump();
        Assert.Equal(RightPane.Comments, window.Current);
        Assert.True(Command(window, WriteCommandIds.CommentPane).IsChecked);
        var pane = window.CommentsOf(tab)!;
        pane.Refresh.Flush();
        WindowFixture.Pump();

        Assert.True(window.RunCommand(WriteCommandIds.CommentNext));
        await WindowFixture.WaitAsync(() => pane.SelectedIndex == 0);
        Assert.True(window.RunCommand(WriteCommandIds.CommentNext));
        await WindowFixture.WaitAsync(() => pane.SelectedIndex == 1);

        Assert.True(window.RunCommand(WriteCommandIds.CommentPane));
        WindowFixture.Pump();
        Assert.Equal(RightPane.None, window.Current);
        Assert.False(Command(window, WriteCommandIds.CommentPane).IsChecked);
    }

    [AvaloniaFact]
    public async Task StartupCreatesNoCommentWork()
    {
        using var fixture = new WindowFixture();
        var (window, tab, session) = await OpenAsync(fixture);
        Add(window, session, tab, 0, 0, 5, "first");
        Caret(session, tab, 0, 2);
        Settle(window);
        Assert.False(window.CommentFactsExist);
        Assert.Equal(0, window.CommentFactReads);

        // No pane, no slot and no card exist before the user asks.
        Assert.Null(window.CommentsOf(tab));
        Assert.Equal(RightPane.None, window.Current);
        Assert.Equal(WriteRibbon.HomeLetter, window.Ribbon.ActiveTab!.Letter);

        // The first question of a command that needs the facts reads the document once; the same caret and state read nothing more.
        Assert.True(Command(window, WriteCommandIds.CommentResolve).IsEnabled);
        var reads = window.CommentFactReads;
        Assert.Equal(1, reads);
        _ = Command(window, WriteCommandIds.CommentReply).IsEnabled;
        _ = Command(window, WriteCommandIds.CommentResolve).IsEnabled;
        Assert.Equal(reads, window.CommentFactReads);

        // A document with no comment answers without a look at the comments at all.
        Assert.NotNull(session.Editor.History.Undo());
        Settle(window);
        Assert.False(Command(window, WriteCommandIds.CommentNext).IsEnabled);
        Assert.Equal(WriteStrings.ReasonCommentNone, Command(window, WriteCommandIds.CommentNext).CurrentDisabledReason);
        Assert.Equal(reads, window.CommentFactReads);
    }
}
