using Raffica.Write.Documents;
using Raffica.Write.Editing;
using Raffica.Write.Model;
using Raffica.Write.Proofing;
using Raffica.Write.Spelling;
using Raffica.WriteApp.Tests.Commands;
using Raffica.WriteApp.Tests.Editing;
using Raffica.WriteApp.Tests.Viewing;
using Xunit;
using TextPosition = Raffica.Write.Model.TextPosition;

namespace Raffica.WriteApp.Tests.Spelling;

/// <summary>
/// A tab with its whole model and a complete layout, a runner whose turns, timer, clock and pool are driven by hand: a turn runs when the test says so, the pool runs on the spot and posts its result into the same queue, and
/// the clock moves by <see cref="Step"/> each time the runner looks at it.
/// </summary>
internal sealed class SpellHarness : IDisposable
{
    private readonly Queue<Action> _queue = new();
    private double _now;

    private SpellHarness(string folder, WriteTab tab, SpellChecker checker, UserDictionary user)
    {
        Folder = folder;
        Tab = tab;
        Checker = checker;
        User = user;
    }

    public string Folder { get; }

    public WriteTab Tab { get; }

    public SpellChecker Checker { get; }

    public UserDictionary User { get; }

    public ManualFieldClock Clock { get; } = new();

    public SpellRunner Runner { get; private set; } = null!;

    /// <summary>How far the clock moves each time the runner reads it, in milliseconds.</summary>
    public double Step { get; set; }

    /// <summary>The turns and results that wait for the dispatcher.</summary>
    public int Queued => _queue.Count;

    public (int First, int Last)? View { get; set; }

    public static string R(string text, string language = "en-US") =>
        $"<w:r><w:rPr><w:lang w:val=\"{language}\"/></w:rPr><w:t xml:space=\"preserve\">{text}</w:t></w:r>";

    public static async Task<SpellHarness> OpenAsync(string[] paragraphs, double step = 0, (int First, int Last)? view = null, bool start = true, string? styles = null)
    {
        var folder = Directory.CreateTempSubdirectory("raffica-write-spell-").FullName;
        var path = StyledDocx.Write(folder, "spell.docx", styles, paragraphs);
        var attempt = DocumentOpener.Open(path, new OpenWork(), DocumentOpener.DefaultMaxFileLength, CancellationToken.None);
        Assert.NotNull(attempt.Document);
        var tab = new WriteTab(path, attempt.Document!);
        tab.Runner.LeaseWaitTimeout = TimeSpan.FromSeconds(60);
        tab.Runner.Start();
        await ViewHarness.WaitAsync(() => tab.Runner.IsFaulted || (tab.Runner.FullModelReady && tab.Runner.PageLayout.IsComplete), 30000);
        Assert.True(tab.Runner.PageLayout.IsComplete);
        var user = new UserDictionary(Path.Combine(folder, "user.txt"));
        var harness = new SpellHarness(folder, tab, new SpellChecker(user, new IgnoreList()), user) { Step = step, View = view };
        if (start)
        {
            harness.Start();
        }

        return harness;
    }

    /// <summary>Makes the runner (its first turn is queued, not run).</summary>
    public SpellRunner Start()
    {
        var seams = new SpellRunnerSeams
        {
            Timers = Clock,
            Milliseconds = () => _now += Step,
            Post = _queue.Enqueue,
            Pool = action => action(),
        };
        Runner = new SpellRunner(Tab, Checker, Avalonia.Threading.Dispatcher.UIThread, seams) { VisibleBlocks = () => View };
        return Runner;
    }

    /// <summary>Runs the next queued turn or result; false when nothing waits.</summary>
    public bool RunOne()
    {
        if (_queue.Count == 0)
        {
            return false;
        }

        _queue.Dequeue()();
        return true;
    }

    /// <summary>Runs everything that is queued until nothing is (a turn that has more to do queues the next one).</summary>
    public int Drain()
    {
        var n = 0;
        while (RunOne())
        {
            Assert.True(++n < 100_000, "the runner does not come to rest");
        }

        return n;
    }

    public Paragraph P(int index) => (Paragraph)Tab.Docx.Model.Body.Blocks[index];

    public IReadOnlyList<SpellMark> MarksOf(int index) => Runner.MarksOf(StoryRef.Body, P(index));

    public EditSession Session => Tab.EnsureEditor();

    public TextPosition At(int paragraph, int offset) => new(StoryRef.Body, P(paragraph), offset);

    public void Select(int paragraph, int from, int? to = null) =>
        Session.SetSelection(new TextRange(At(paragraph, from), At(paragraph, to ?? from)));

    /// <summary>Puts <paramref name="text"/> in place of the characters from to of a paragraph (one edit through the session).</summary>
    public EditResult Replace(int paragraph, int from, int to, string text)
    {
        var session = Session;
        var range = new TextRange(At(paragraph, from), At(paragraph, to));
        var result = session.Apply(e => e.InsertText(range, text), 0);
        Assert.NotNull(result);
        return result;
    }

    /// <summary>Waits until the layout the runner reads is complete (an edit makes it incomplete until its background pass is over).</summary>
    public Task WaitLayoutAsync() => ViewHarness.WaitAsync(() => Tab.Runner.IsFaulted || Tab.Runner.PageLayout.IsComplete, 60000);

    public static void Pump() => ViewHarness.Pump();

    public void Dispose()
    {
        Tab.Dispose();
        Pump();
        try
        {
            Directory.Delete(Folder, recursive: true);
        }
        catch (IOException)
        {
            // A file the test left open; the temporary folder is cleaned up by the system later.
        }
    }
}
