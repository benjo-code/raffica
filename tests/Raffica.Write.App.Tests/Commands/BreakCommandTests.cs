using System.Globalization;
using System.Xml.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media;
using Raffica.Shell.Frame;
using Raffica.Write;
using Raffica.Write.Commands;
using Raffica.Write.Documents;
using Raffica.Write.Editing;
using Raffica.Write.Model;
using Raffica.Write.Platform.MacOS;
using Raffica.WriteApp.Tests.Platform;
using Xunit;

namespace Raffica.WriteApp.Tests.Commands;

/// <summary>The page break command and the break keys (milestone 4.5c): the catalog entry, its icon, wording and menu line, the rules with a reason for every disabled state, the keys through the window and the start cost.</summary>
public sealed class BreakCommandTests
{
    private const string Id = WriteCommandIds.PageBreak;

    private static readonly RawInputModifiers CommandKey = OperatingSystem.IsMacOS() ? RawInputModifiers.Meta : RawInputModifiers.Control;

    private static CatalogCommand Catalog => WriteCommandCatalog.Commands.Single(c => c.Id == Id);

    private static CommandDefinition Command(WriteWindow window) =>
        window.Ribbon.Definition!.Tabs.SelectMany(t => t.Groups).SelectMany(g => g.Commands).Single(c => c.Id == Id);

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

    private static void Stroke(WriteWindow window, PhysicalKey key, RawInputModifiers modifiers)
    {
        window.KeyPressQwerty(key, modifiers);
        window.KeyReleaseQwerty(key, modifiers);
        WindowFixture.Pump();
    }

    private static string[] Texts(WriteTab tab) =>
        tab.Docx.Model.Body.Blocks.OfType<Paragraph>().Select(p => ParagraphProjection.Build(p, tab.Runner.PageLayout.ProjectionHost(StoryRef.Body, p)).Text).ToArray();

    [Fact]
    public void TheCommandIsOnTheInsertTabWithItsKeyAndNeverFoundByTheWindow()
    {
        Assert.Equal(WriteRibbon.InsertLetter, Catalog.Tab.Letter);
        Assert.Equal("GroupBreaks", Catalog.Group.LabelKey);
        Assert.Equal("5", Catalog.Group.Digit);
        Assert.Equal("51", Catalog.FieldCode);
        Assert.Equal("ScissorsLineDashed", Catalog.Icon);
        Assert.False(Catalog.TakesPayload);
        Assert.True(WriteCommandIds.IsBreak(Id));
        Assert.False(WriteCommandIds.IsBreak(WriteCommandIds.InsertPageNumber));
        Assert.False(WriteCommandIds.IsSection(Id));
        Assert.Equal("Ctrl+Enter", Catalog.ShortcutFor(macOs: false)!.Text(macOs: false));
        Assert.Equal("Meta+Enter", Catalog.ShortcutFor(macOs: true)!.Text(macOs: true));
        Assert.Null(WriteCommandCatalog.Find(Key.Enter, KeyModifiers.Control, KeyModifiers.Control, macOs: false));
        Assert.Null(WriteCommandCatalog.Find(Key.Enter, KeyModifiers.Meta, KeyModifiers.Meta, macOs: true));
    }

    [AvaloniaFact]
    public void TheCommandHasItsOwnIconBothLanguagesAndAMacMenuLine()
    {
        Assert.Single(WriteCommandCatalog.Commands, c => c.Icon == Catalog.Icon);
        var keys = XDocument.Load(RepoPaths.Combine("src", "Raffica.Shell", "Styles", "Icons.axaml")).Root!.Elements()
            .Select(e => (string?)e.Attribute(XName.Get("Key", "http://schemas.microsoft.com/winfx/2006/xaml"))).ToList();
        Assert.Single(keys, k => k == "Raffica.Icon." + Catalog.Icon);
        Assert.True(Application.Current!.TryGetResource("Raffica.Icon." + Catalog.Icon, Application.Current!.ActualThemeVariant, out var value));
        Assert.IsAssignableFrom<Geometry>(value);

        foreach (var language in new[] { "en", "de" })
        {
            var culture = CultureInfo.GetCultureInfo(language);
            foreach (var key in new[] { Catalog.NameKey, Catalog.DescriptionKey!, "GroupBreaks" })
            {
                Assert.False(string.IsNullOrWhiteSpace(WriteStrings.GetIn(key, culture)), key);
            }
        }

        var window = new WriteMacMenuTests.FakeWindow { HasTab = true };
        window.Allowed.Add(Id);
        var menu = new WriteMacMenu(() => window, () => Task.CompletedTask, WriteMenuPart.Window);
        menu.Refresh();
        var insert = menu.Menu.Items.OfType<NativeMenuItem>().Single(i => i.Header == WriteStrings.MenuInsert).Menu!.Items.OfType<NativeMenuItem>().ToList();
        var item = Assert.Single(insert, i => i.Header == Catalog.Name);
        Assert.Equal(KeyGesture.Parse("Meta+Enter"), item.Gesture);
        item.Command!.Execute(null);
        Assert.Equal("run " + Id, window.Calls[^1]);
    }

    // Every refusal of the editor has its own words in both languages, and the rules show them; a save, an opening and a failed session come first.
    [Fact]
    public void EveryRefusalHasAReason()
    {
        static string? Reason(BreakRefusal? refusal, EditBlockedReason? blocked = null) =>
            new WriteCommandRules(() => true, () => 1.0, () => true, () => new EditCommandState(blocked, true, true, true), breakFacts: () => refusal).ReasonFor(Id);

        var seen = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal) { ["en"] = [], ["de"] = [] };
        var current = CultureInfo.CurrentUICulture;
        try
        {
            foreach (var language in new[] { "en", "de" })
            {
                CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
                foreach (var refusal in Enum.GetValues<BreakRefusal>())
                {
                    var text = BreakWording.ReasonText(refusal);
                    Assert.False(string.IsNullOrWhiteSpace(text), refusal.ToString());
                    Assert.True(seen[language].Add(text), $"{language} {refusal}");
                }
            }
        }
        finally
        {
            CultureInfo.CurrentUICulture = current;
        }

        foreach (var key in new[] { "NotInBody", "InTableCell", "Control", "InsideField", "NoLineBreak", "Prefix", "Selection" })
        {
            Assert.NotEqual(WriteStrings.GetIn("ReasonBreak" + key, CultureInfo.GetCultureInfo("en")), WriteStrings.GetIn("ReasonBreak" + key, CultureInfo.GetCultureInfo("de")));
        }

        foreach (var refusal in Enum.GetValues<BreakRefusal>())
        {
            Assert.Equal(BreakWording.ReasonText(refusal), Reason(refusal));
        }

        Assert.Null(Reason(null));
        Assert.Equal(WriteStrings.ReasonEditOpening, Reason(null, EditBlockedReason.StillOpening));
        Assert.Equal(WriteStrings.EditUnavailable, Reason(null, EditBlockedReason.Faulted));
        Assert.Equal(WriteStrings.ReasonEditSaving, Reason(null, EditBlockedReason.Saving));
        Assert.Null(new WriteCommandRules(() => false, () => 1.0).ReasonFor(Id));
    }

    [AvaloniaFact]
    public async Task TheKeysInsertAndDoNotMoveTheFocus()
    {
        using var fixture = new WindowFixture();
        var (window, tab, session) = await OpenAsync(fixture, "<w:r><w:t>one two</w:t></w:r>", "<w:r><w:t>three</w:t></w:r>");
        var view = window.ActiveView!;
        Caret(session, tab, 0, 3);

        Stroke(window, PhysicalKey.Enter, RawInputModifiers.Shift);

        Assert.Equal(["one\n two", "three"], Texts(tab));
        Assert.Equal(4, session.Caret!.Value.Offset);
        Assert.True(view.IsFocused);

        Stroke(window, PhysicalKey.Enter, CommandKey);

        Assert.Equal(["one\n", "\n", " two", "three"], Texts(tab));
        Assert.Same(P(tab, 2), session.Caret!.Value.Paragraph);
        Assert.True(view.IsFocused);

        // The page the caret went to is laid out with the command.
        Assert.Equal(1, tab.Runner.PageLayout.Caret(session.Caret.Value, 0)?.Page);

        Assert.NotNull(session.Editor.History.Undo());
        Assert.NotNull(session.Editor.History.Undo());
    }

    [AvaloniaFact]
    public async Task TheRibbonRunsTheCommandAndGivesThePageViewTheFocus()
    {
        using var fixture = new WindowFixture();
        var (window, tab, session) = await OpenAsync(fixture, "<w:r><w:t>one two</w:t></w:r>");
        Caret(session, tab, 0, 3);
        Settle(window);
        Assert.True(Command(window).IsEnabled);

        Command(window).Run!();
        WindowFixture.Pump();

        Assert.Equal(["one", "\n", " two"], Texts(tab));
        Assert.True(window.ActiveView!.IsFocused);
    }

    [AvaloniaFact]
    public async Task ARefusedKeyChangesNothingAndSaysWhy()
    {
        using var fixture = new WindowFixture();
        var (window, tab, session) = await OpenAsync(
            fixture,
            "<w:r><w:t>one</w:t></w:r>",
            "<w:sdt><w:sdtPr><w:text/></w:sdtPr><w:sdtContent><w:r><w:t>plain words</w:t></w:r></w:sdtContent></w:sdt>");
        var notes = new List<string>();
        window.ActiveView!.StructureNote += notes.Add;
        var revision = tab.Docx.Model.Edits.Revision;
        Caret(session, tab, 1, 5);
        Settle(window);
        Assert.False(Command(window).IsEnabled);
        Assert.Equal(WriteStrings.ReasonBreakControl, Command(window).CurrentDisabledReason);

        // The key of the command shows the reason of the rules in the status bar; Shift+Enter that of the editor.
        Stroke(window, PhysicalKey.Enter, CommandKey);
        Assert.Equal(WriteStrings.ReasonBreakControl, window.Status.Hint);
        Stroke(window, PhysicalKey.Enter, RawInputModifiers.Shift);

        Assert.Equal([WriteStrings.ReasonBreakNoLineBreak], notes);
        Assert.Equal(WriteStrings.ReasonBreakNoLineBreak, window.Status.Hint);
        Assert.Equal(revision, tab.Docx.Model.Edits.Revision);
        Assert.False(session.Editor.History.CanUndo);
        Assert.True(window.ActiveView.IsFocused);
    }

    // Shift+Enter is typing: a save queues it like Enter. The page break is a command: disabled with its reason while the save runs, and its key does nothing but say so.
    [AvaloniaFact]
    public async Task ABreakDuringASaveIsQueuedForTheLineAndDisabledForThePage()
    {
        using var fixture = new WindowFixture();
        var (window, tab, session) = await OpenAsync(fixture, "<w:r><w:t>one two</w:t></w:r>");
        var notes = new List<string>();
        window.ActiveView!.StructureNote += notes.Add;
        Caret(session, tab, 0, 3);

        var save = session.BeginSave();
        Settle(window);
        Assert.False(Command(window).IsEnabled);
        Assert.Equal(WriteStrings.ReasonEditSaving, Command(window).CurrentDisabledReason);
        Assert.False(window.RunCommand(Id));
        Stroke(window, PhysicalKey.Enter, CommandKey);
        Assert.Equal(WriteStrings.ReasonEditSaving, window.Status.Hint);
        Stroke(window, PhysicalKey.Enter, RawInputModifiers.Shift);
        Assert.Equal(["one two"], Texts(tab));

        save.Dispose();
        WindowFixture.Pump();

        Assert.Equal(["one\n two"], Texts(tab));
        Assert.Empty(notes);
        Assert.Equal(1, session.Editor.History.UndoCount);
    }

    [AvaloniaFact]
    public async Task StartupCreatesNoBreakWork()
    {
        using var fixture = new WindowFixture();
        var (window, tab, session) = await OpenAsync(fixture, "<w:r><w:t>one</w:t></w:r>");
        Caret(session, tab, 0);
        Settle(window);
        Assert.Equal(0, window.BreakFactReads);

        Assert.True(Command(window).IsEnabled);
        var reads = window.BreakFactReads;
        Assert.Equal(1, reads);
        _ = Command(window).IsEnabled;
        Assert.Equal(reads, window.BreakFactReads);
    }
}
