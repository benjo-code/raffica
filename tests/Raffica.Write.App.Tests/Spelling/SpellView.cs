using Avalonia.Threading;
using Raffica.Write.Documents;
using Raffica.Write.Editing;
using Raffica.Write.Layout;
using Raffica.Write.Model;
using Raffica.Write.Proofing;
using Raffica.Write.Spelling;
using Raffica.WriteApp.Tests.Commands;
using Raffica.WriteApp.Tests.Viewing;
using Xunit;
using TextPosition = Raffica.Write.Model.TextPosition;

namespace Raffica.WriteApp.Tests.Spelling;

/// <summary>
/// A page view over a document of the given paragraphs with a real spell runner attached (its own dispatcher turns and pool), a checker with a user dictionary in a folder of its own, and the helpers the marks and menu tests need.
/// "wrold", "blorp" and "Hauss" are no words of the dictionaries the tests use.
/// </summary>
internal sealed class SpellView : IDisposable
{
    private readonly string _folder;

    private SpellView(string folder, ViewHarness harness, SpellChecker checker, UserDictionary user, SpellRunner runner)
    {
        _folder = folder;
        H = harness;
        Checker = checker;
        User = user;
        Runner = runner;
    }

    public ViewHarness H { get; }

    public SpellChecker Checker { get; }

    public UserDictionary User { get; }

    public SpellRunner Runner { get; }

    public Raffica.Write.Viewing.PageView View => H.View;

    public string UserDictionaryPath => Path.Combine(_folder, "user.txt");

    public static string R(string text, string language = "en-US") => SpellHarness.R(text, language);

    /// <summary>Opens a document of paragraphs (the XML inside each <c>w:p</c>), each on a page of its own when <paramref name="pages"/> is set, and waits until the first check is complete.</summary>
    public static async Task<SpellView> OpenAsync(string[] paragraphs, bool pages = false, double width = 900, double height = 600, string? userDictionary = null)
    {
        var folder = Directory.CreateTempSubdirectory("raffica-write-spellview-").FullName;
        var inner = pages ? [.. paragraphs.Select((p, i) => i == 0 ? p : "<w:pPr><w:pageBreakBefore/></w:pPr>" + p)] : paragraphs;
        var path = StyledDocx.Write(folder, "doc.docx", StyledDocx.Styles, inner);
        return await OpenFileAsync(path, folder, width, height, userDictionary);
    }

    /// <summary>Opens an existing file (the thesis, a corpus file) in the same way; the temporary folder holds the user dictionary and is removed with the view.</summary>
    public static async Task<SpellView> OpenFileAsync(string path, string? folder = null, double width = 900, double height = 600, string? userDictionary = null)
    {
        folder ??= Directory.CreateTempSubdirectory("raffica-write-spellview-").FullName;
        var h = new ViewHarness(path, width, height);
        h.Tab.Runner.LeaseWaitTimeout = TimeSpan.FromSeconds(60);
        await h.LayOutEverythingAsync();
        var user = new UserDictionary(userDictionary ?? Path.Combine(folder, "user.txt"));
        var checker = new SpellChecker(user, new IgnoreList());
        var view = h.View;
        var runner = new SpellRunner(h.Tab, checker, Dispatcher.UIThread)
        {
            VisibleBlocks = view.VisibleBlocks,
            LayoutSource = () => h.Tab.Runner.LayoutFor(LayoutMode.Pages),
        };
        view.ViewChanged += runner.ViewChanged;
        view.AttachSpelling(runner);
        var made = new SpellView(folder, h, checker, user, runner);
        await made.WaitCompleteAsync();
        return made;
    }

    public Task WaitCompleteAsync() => ViewHarness.WaitAsync(() => Runner.IsComplete, 30000);

    public Paragraph P(int index) => (Paragraph)H.Tab.Docx.Model.Body.Blocks[index];

    public TextPosition At(int paragraph, int offset) => new(StoryRef.Body, P(paragraph), offset);

    public string TextOf(int paragraph) => ParagraphProjection.Build(P(paragraph), H.Tab.Runner.PageLayout.ProjectionHost(StoryRef.Body, P(paragraph))).Text;

    /// <summary>The middle of a part of the character at the offset (0 its left edge, 1 its right edge), in view coordinates.</summary>
    public Avalonia.Point Character(int paragraph, int offset, double fraction = 0.5)
    {
        var left = View.CaretBounds(At(paragraph, offset))!.Value;
        var right = View.CaretBounds(At(paragraph, offset + 1))!.Value;
        return new Avalonia.Point(left.X + ((right.X - left.X) * fraction), left.Center.Y);
    }

    /// <summary>
    /// An edit the way the app makes it: through the view, which follows the session from its first command on and draws again in the same turn. After an edit of the bare session (<c>Tab.EnsureEditor().Apply</c>) a view that had no
    /// command yet draws again only when the rest of the layout has gone through the thread pool, which a capture does not wait for.
    /// </summary>
    public EditResult? Edit(Func<TextEditor, EditResult?> operation) => View.ApplyOperation(operation);

    public void Place(int paragraph, int from, int? to = null)
    {
        // The first command of a view attaches the session and resets its selection: attach it before the selection is set.
        View.ApplyOperation(_ => null);
        var session = H.Tab.EnsureEditor();
        session.SetSelection(new TextRange(At(paragraph, from), At(paragraph, to ?? from)));
        ViewHarness.Pump();
    }

    public void Dispose()
    {
        H.Dispose();
        Dispatcher.UIThread.RunJobs();
        try
        {
            Directory.Delete(_folder, recursive: true);
        }
        catch (IOException)
        {
            // A file a test left open; the system cleans the temp folder.
        }
    }
}
