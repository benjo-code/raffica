using Avalonia;
using Avalonia.Headless;
using Avalonia.Input;
using Raffica.Write;
using Raffica.Write.Documents;
using Raffica.Write.Editing;
using Raffica.Write.Find;
using Raffica.Write.Model;
using Raffica.Write.Viewing;
using Raffica.WriteApp.Tests.Commands;
using Xunit;
using TextPosition = Raffica.Write.Model.TextPosition;

namespace Raffica.WriteApp.Tests.Find;

/// <summary>A window with one open, fully laid out document, for the tests of the find bar.</summary>
internal sealed record FindHarness(WriteWindow Window, WriteTab Tab, EditSession Session)
{
    /// <summary>The command key of the keys the page view handles itself (formatting, page break, select all): ⌘ on a Mac.</summary>
    public static readonly RawInputModifiers CommandKey = OperatingSystem.IsMacOS() ? RawInputModifiers.Meta : RawInputModifiers.Control;

    /// <summary>The command key of the window's catalog shortcuts, the find keys among them. The window takes it from the platform settings, which a headless run on macOS reports as Ctrl, so ask the same source.</summary>
    public static RawInputModifiers WindowCommandKey => (RawInputModifiers)(int)Application.Current!.PlatformSettings!.HotkeyConfiguration.CommandModifiers;

    public PageView View => Window.ActiveView!;

    public FindController Find => Window.ActiveFind!;

    public static string R(string text) => $"<w:r><w:t xml:space=\"preserve\">{text}</w:t></w:r>";

    /// <summary>A run of hidden text.</summary>
    public static string Hidden(string text) => $"<w:r><w:rPr><w:vanish/></w:rPr><w:t xml:space=\"preserve\">{text}</w:t></w:r>";

    public static string Field(string result) => $"<w:fldSimple w:instr=\" AUTHOR \">{R(result)}</w:fldSimple>";

    public static async Task<FindHarness> OpenAsync(WindowFixture fixture, params string[] paragraphs) =>
        await OpenPathAsync(fixture, StyledDocx.Write(fixture.Folder, "doc.docx", StyledDocx.StylesWithHeading2, paragraphs.Length > 0 ? paragraphs : [R("alpha beta"), R("gamma alpha")]));

    public static async Task<FindHarness> OpenPathAsync(WindowFixture fixture, string path)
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
        WindowFixture.Pump();
        return new FindHarness(window, tab, session);
    }

    /// <summary>
    /// Makes <paramref name="edit"/>, which cuts pages, and takes the edit lease, so that they are not there again while the lease is held. The background
    /// layout is held before its next step meanwhile: otherwise it can lay them out again between the edit and the lease.
    /// </summary>
    public EditLease CutAndHold(Action edit)
    {
        var held = new TaskCompletionSource();
        Tab.Runner.BeforeBackgroundStep = () => held.Task.Wait(TimeSpan.FromSeconds(60));
        try
        {
            edit();
            return Tab.Runner.PauseForEdit();
        }
        finally
        {
            Tab.Runner.BeforeBackgroundStep = null;
            held.SetResult();
        }
    }

    /// <summary>Adds a footnote with the text behind the third character of the first paragraph and puts the caret back at the start of the body.</summary>
    public async Task AddFootnoteAsync(string text)
    {
        Select(0, 3);
        Assert.NotNull(View.ApplyOperation(ed => ed.InsertNote(Session.Caret!.Value, NoteType.Footnote)));
        Assert.NotNull(View.ApplyOperation(ed => ed.InsertText(new TextRange(Session.Caret!.Value, Session.Caret!.Value), text)));
        var view = View;
        await WindowFixture.WaitAsync(() => view.IsLayoutComplete);
        Select(0, 0);
    }

    public Paragraph P(int index) => (Paragraph)Tab.Docx.Model.Body.Blocks[index];

    public void Select(int paragraph, int from, int? to = null)
    {
        Session.SetSelection(new TextRange(new TextPosition(StoryRef.Body, P(paragraph), from), new TextPosition(StoryRef.Body, P(paragraph), to ?? from)));
        WindowFixture.Pump();
    }

    public string TextOf(int paragraph) => ParagraphProjection.Build(P(paragraph), ProjectionHost.Plain).Text;

    /// <summary>The selection as (body paragraph, start, end).</summary>
    public (int Paragraph, int Start, int End) Selected()
    {
        var range = Session.Selection!.Value;
        Assert.Same(range.Start.Paragraph, range.End.Paragraph);
        return (Tab.Docx.Model.Body.Blocks.IndexOf(range.Start.Paragraph), range.Start.Offset, range.End.Offset);
    }

    public void Stroke(PhysicalKey key, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        Window.KeyPressQwerty(key, modifiers);
        Window.KeyReleaseQwerty(key, modifiers);
        Settle();
    }

    /// <summary>Runs a waiting search now and lets every posted slice and event happen.</summary>
    public void Settle()
    {
        WindowFixture.Pump();
        Window.ActiveFind?.Flush();
        WindowFixture.Pump();
    }

    /// <summary>Opens the bar (without a key) and searches for a text.</summary>
    public FindController Search(string text, bool replace = false)
    {
        Assert.True(Window.RunCommand(replace ? Raffica.Write.Commands.WriteCommandIds.FindReplace : Raffica.Write.Commands.WriteCommandIds.FindOpen));
        WindowFixture.Pump();
        Find.SetQuery(text);
        Settle();
        return Find;
    }
}
