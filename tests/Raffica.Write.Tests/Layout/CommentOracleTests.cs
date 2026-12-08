using System.Collections.Concurrent;
using System.Text;
using System.Xml.Linq;
using Raffica.TestSupport;
using Raffica.Write.Docx;
using Raffica.Write.Docx.Xml;
using Raffica.Write.Editing;
using Raffica.Write.Layout;
using Raffica.Write.Model;
using WriteCorpus;
using Xunit;

namespace Raffica.Write.Tests.Layout;

/// <summary>
/// The gate of milestone 4.6b: over every corpus file and the generated documents below, every comment step (add, reply, reply to a reply, resolve, reopen, edit the text, delete a reply, delete a root, undo and redo) is brought
/// into the layout as the session does and compared, exactly, with a full layout, and what <see cref="CommentAnchors"/> reads (anchors and threads) is equal after an undo and a redo to what it read before and after the step.
/// </summary>
public sealed class CommentOracleTests
{
    private const int StepsPerFile = 14;
    private const int StepsOnTheThesis = 4;

    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";

    // One run per document, shared by the case of the document and by the check of the totals, whichever comes first.
    private static readonly ConcurrentDictionary<string, Lazy<Task<RunResult>>> s_runs = new(StringComparer.Ordinal);

    private sealed record RunResult(int Compared, int[] RanPerKind, int[] RefusedPerKind, int Restarts, Dictionary<CommentRefusal, int> Reasons)
    {
        public string ReasonsText => string.Join(", ", Reasons.Select(r => r.Key + " " + r.Value));
    }

    private static string Root => Path.Combine(TestData.Root, "testdata", "write-corpus");

    private static readonly string[] s_nothingToCommentOn = ["poi-table-columns", "poi-fld-simple", "poi-tika-792"];

    private static readonly string[] s_generated = ["comments-gen-plain", "comments-gen-threads", "comments-gen-reply"];

    /// <summary>The corpus files and the generated documents.</summary>
    public static TheoryData<string> Names()
    {
        var data = new TheoryData<string>();
        foreach (var name in AllNames())
        {
            data.Add(name);
        }

        return data;
    }

    private static List<string> AllNames() => [.. CorpusManifest.Load(Root).Files.Select(e => e.Id), .. s_generated];

    private static uint Fnv1a(string text)
    {
        var hash = 2166136261u;
        foreach (var c in text)
        {
            hash = unchecked((hash ^ c) * 16777619u);
        }

        return hash;
    }

    private static Random RandomFor(string name) => new(unchecked((int)Fnv1a("comments " + name)));

    private static string P(string text) => $"<w:p><w:r><w:t xml:space=\"preserve\">{text}</w:t></w:r></w:p>";

    private static string Cell(string text) => $"<w:tc><w:tcPr><w:tcW w:w=\"3000\" w:type=\"dxa\"/></w:tcPr>{P(text)}</w:tc>";

    private const string Normal = "<w:style w:type=\"paragraph\" w:default=\"1\" w:styleId=\"Normal\"><w:name w:val=\"Normal\"/><w:pPr><w:spacing w:after=\"120\"/></w:pPr></w:style>";

    private static WordDocument Plain()
    {
        var body = new StringBuilder();
        for (var i = 1; i <= 6; i++)
        {
            body.Append(P($"Paragraph {i} reads a few plain words that a comment can be put on and moved around."));
        }

        body.Append("<w:tbl><w:tblPr/><w:tblGrid><w:gridCol w:w=\"3000\"/><w:gridCol w:w=\"3000\"/></w:tblGrid>");
        body.Append("<w:tr>" + Cell("cell one text") + Cell("cell two text") + "</w:tr><w:tr>" + Cell("cell three text") + Cell("cell four text") + "</w:tr></w:tbl>");
        body.Append("<w:sdt><w:sdtPr/><w:sdtContent>" + P("Inside a content control with words") + P("Another paragraph in the control") + "</w:sdtContent></w:sdt>");
        body.Append(P("The last paragraph of the document."));
        return LayoutModel.Document(body.ToString(), LayoutModel.StylesPart(Normal));
    }

    // A document of Word's own: the state of a step of a fixture of the probe (Docs/write-word-check.md, "Comments (milestone 4.6b)").
    private static WordDocument FromWord(string file, string step)
    {
        var xml = XDocument.Load(Path.Combine(TestData.Root, "tests", "Raffica.Write.Tests", "TestData", "Word46b", file + ".xml"));
        var found = xml.Root!.Elements("step").Single(e => (string?)e.Attribute("name") == step);
        var body = string.Concat(found.Element(W + "body")!.Elements().Select(e => e.ToString(SaveOptions.DisableFormatting)));
        var styles = LayoutModel.StylesPart(string.Concat(found.Element("styles")!.Elements().Select(e => e.ToString(SaveOptions.DisableFormatting))));
        var document = LayoutModel.Document(body, styles);
        using var comments = new MemoryStream(Encoding.UTF8.GetBytes(found.Element("comments")!.Elements().Single().ToString(SaveOptions.DisableFormatting)));
        using var extended = found.Element("commentsExtended")?.Elements().SingleOrDefault() is { } ext ? new MemoryStream(Encoding.UTF8.GetBytes(ext.ToString(SaveOptions.DisableFormatting))) : null;
        document.Comments = CommentsXml.Read(comments, extended);
        return document;
    }

    private static (WordDocument Model, DocxFile? File) Open(string name) => name switch
    {
        "comments-gen-plain" => (Plain(), null),
        "comments-gen-threads" => (FromWord("two-threads-and-a-plain-comment", "saved"), null),
        "comments-gen-reply" => (FromWord("reply-to-reply", "after"), null),
        _ => OpenCorpus(name),
    };

    private static (WordDocument Model, DocxFile? File) OpenCorpus(string name)
    {
        var file = DocxFile.Open(Path.Combine(Root, name, name + ".docx"));
        return (file.Model, file);
    }

    private static Task<RunResult> RunAsync(string name) => s_runs.GetOrAdd(name, n => new Lazy<Task<RunResult>>(() => Task.Run(async () =>
    {
        var (model, file) = Open(n);
        using (file)
        {
            var layout = CommentSteps.Laid(model);
            var steps = new CommentSteps(model, layout);
            var compared = await steps.RunAsync(RandomFor(n), n == "thesis" ? StepsOnTheThesis : StepsPerFile, n);
            TestContext.Current.SendDiagnosticMessage($"{n}: {compared} steps compared, refused {steps.RefusedPerKind.Sum()} ({string.Join(", ", steps.Reasons.Select(r => r.Key + " " + r.Value))}), restarts {steps.Restarts}");
            return new RunResult(compared, steps.RanPerKind, steps.RefusedPerKind, steps.Restarts, steps.Reasons);
        }
    }))).Value;

    [Theory]
    [MemberData(nameof(Names))]
    public async Task CommentStepsEqualAFullLayoutAndKeepTheAnchorsAndThreadsThroughUndoAndRedo(string name)
    {
        var run = await RunAsync(name);

        if (run.Compared == 0)
        {
            // Nothing in these files can take a comment: no text at all (an empty selection finds no word) or nothing but fields (a marker inside a field would cut it). Every add is refused for that reason and nothing else can start.
            Assert.True(s_nothingToCommentOn.Contains(name, StringComparer.Ordinal), $"{name}: no step changed anything ({run.ReasonsText})");
            Assert.True(run.RefusedPerKind[(int)CommentStepKind.Add] > 0 && run.Reasons.Keys.All(r => r is CommentRefusal.NoRange or CommentRefusal.CrossesField), $"{name}: refused for other reasons ({run.ReasonsText})");
            return;
        }

        if (s_generated.Contains(name, StringComparer.Ordinal))
        {
            // A generated document has something for every kind: a pass that skipped one would prove less than it claims.
            foreach (var kind in Enum.GetValues<CommentStepKind>())
            {
                Assert.True(run.RanPerKind[(int)kind] > 0, $"{name}: the step kind {kind} never ran (refused {run.RefusedPerKind[(int)kind]} times)");
            }
        }
    }

    [Fact]
    public async Task EveryCommentStepKindRanOnTheCorpus()
    {
        var totals = new int[CommentSteps.Kinds];
        foreach (var name in AllNames())
        {
            var run = await RunAsync(name);
            for (var k = 0; k < totals.Length; k++)
            {
                totals[k] += run.RanPerKind[k];
            }
        }

        foreach (var kind in Enum.GetValues<CommentStepKind>())
        {
            Assert.True(totals[(int)kind] > 0, $"the step kind {kind} never ran a step that changed something (ran per kind: {string.Join(", ", Enum.GetValues<CommentStepKind>().Select(k => k + " " + totals[(int)k]))})");
        }

        TestContext.Current.SendDiagnosticMessage("steps per kind: " + string.Join(", ", Enum.GetValues<CommentStepKind>().Select(k => k + " " + totals[(int)k])));
    }

    [Theory]
    [InlineData("comments-gen-plain")]
    [InlineData("comments-gen-threads")]
    [InlineData("comments-gen-reply")]
    public async Task UndoAllThenRedoAllReturnsToTheSameAnchorsAndThreads(string name)
    {
        var (model, file) = Open(name);
        using (file)
        {
            var layout = CommentSteps.Laid(model);
            var steps = new CommentSteps(model, layout);
            var start = steps.Signature();
            var random = RandomFor("undo " + name);
            await steps.RunAsync(random, StepsPerFile / 2, name);
            while (steps.Editor.History.CanRedo)
            {
                Assert.True(await steps.RunKindAsync(CommentStepKind.Redo, random, name + " settle"));
            }

            var final = steps.Signature();
            var undoable = steps.Editor.History.UndoCount;
            var undone = 0;
            while (steps.Editor.History.CanUndo)
            {
                Assert.True(await steps.RunKindAsync(CommentStepKind.Undo, random, $"{name} undo all {undone}"), $"{name}: undo {undone} changed nothing");
                undone++;
            }

            Assert.Equal(undoable, undone);
            Assert.Equal(start, steps.Signature());
            var redone = 0;
            while (steps.Editor.History.CanRedo)
            {
                Assert.True(await steps.RunKindAsync(CommentStepKind.Redo, random, $"{name} redo all {redone}"), $"{name}: redo {redone} changed nothing");
                redone++;
            }

            Assert.Equal(undoable, redone);
            Assert.Equal(final, steps.Signature());
        }
    }
}
