using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Raffica.TestSupport;
using Raffica.Write.Docx;
using Raffica.Write.Editing;
using Raffica.Write.Layout;
using Raffica.Write.Model;
using Raffica.Write.Tests.Layout;
using Raffica.Write.Tests.Support;
using Xunit;

namespace Raffica.Write.Tests.Editing;

/// <summary>Replace and replace all (milestone 4.5c), with the shapes Word makes (<c>Docs/write-word-check.md</c>, "Replace").</summary>
public sealed class ReplaceTests
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private static string R(string text, string rPr = "") => $"<w:r>{(rPr.Length == 0 ? string.Empty : "<w:rPr>" + rPr + "</w:rPr>")}<w:t xml:space=\"preserve\">{text}</w:t></w:r>";

    private static string P(string inner) => $"<w:p>{inner}</w:p>";

    private static string Mark(string kind) => $"<w:r><w:fldChar w:fldCharType=\"{kind}\"/></w:r>";

    private static string Code(string instruction) => $"<w:r><w:instrText xml:space=\"preserve\"> {instruction} </w:instrText></w:r>";

    private static string Field(string instruction, string result) => Mark("begin") + Code(instruction) + Mark("separate") + R(result) + Mark("end");

    private static string Link(string inner) => $"<w:hyperlink w:anchor=\"x\">{inner}</w:hyperlink>";

    private static string Sdt(string inner, string properties = "") => $"<w:sdt><w:sdtPr>{properties}</w:sdtPr><w:sdtContent>{inner}</w:sdtContent></w:sdt>";

    private static string Ins(string inner) => $"<w:ins w:id=\"1\" w:author=\"A\">{inner}</w:ins>";

    private static string Del(string text) => $"<w:del w:id=\"2\" w:author=\"A\"><w:r><w:delText>{text}</w:delText></w:r></w:del>";

    private static string Start(int id) => $"<w:bookmarkStart w:id=\"{id}\" w:name=\"m{id}\"/>";

    private static string End(int id) => $"<w:bookmarkEnd w:id=\"{id}\"/>";

    private static string CommentStart(int id) => $"<w:commentRangeStart w:id=\"{id}\"/>";

    private static string CommentEnd(int id) => $"<w:commentRangeEnd w:id=\"{id}\"/><w:r><w:commentReference w:id=\"{id}\"/></w:r>";

    private static string Cell(string inner) => $"<w:tbl><w:tblPr/><w:tblGrid><w:gridCol w:w=\"3000\"/></w:tblGrid><w:tr><w:tc>{inner}</w:tc></w:tr></w:tbl>";

    private static WordDocument Doc(string body) => LayoutModel.Document(body, LayoutModel.StylesPart(string.Empty));

    private static TextEditor EditorOf(WordDocument document) => new(document, (_, _) => ProjectionHost.Plain, format: new LayoutEffectiveFormat(document));

    private static Paragraph Para(WordDocument document, int index) => (Paragraph)document.Body.Blocks[index];

    private static IReadOnlyList<SearchHit> Find(TextEditor editor, string text, bool matchCase = false)
    {
        var run = editor.Search(new SearchQuery(text, matchCase), SearchScope.BodyAndNotes);
        while (!run.IsDone)
        {
            run.Step(50);
        }

        return run.Hits;
    }

    private static string Text(Paragraph paragraph) => ParagraphProjection.Build(paragraph, ProjectionHost.Plain).Text;

    private static string Dump(WordDocument document) => ModelSnapshot.Of(document).ToString(SaveOptions.DisableFormatting);

    // The inlines as text: "*" a bold run, "/" an italic one, ";" the end of a run, "|" a break, "_" a tab, "^" a field mark, "<1" ">1" bookmark markers, "[1" "]1" comment range markers, "@1" a comment reference.
    private static string Shape(IEnumerable<Inline> inlines) => string.Concat(inlines.Select(inline => inline switch
    {
        Run run => (run.Properties.Bold ? "*" : string.Empty) + (run.Properties.Children.Any(c => c.Name.LocalName == "i") ? "/" : string.Empty)
            + string.Concat(run.Content.Select(c => c switch { TextContent t => t.Text, DeletedText d => d.Text, BreakContent => "|", TabContent => "_", FieldChar => "^", InstructionText => "i", CommentReference r => "@" + r.Id, _ => "?" })) + ";",
        Hyperlink link => "LINK(" + Shape(link.Inlines) + ")",
        ContentControlInline control => "SDT(" + Shape(control.Inlines) + ")",
        TrackedChange change => (change.Kind == TrackedChangeKind.Delete ? "DEL(" : "INS(") + Shape(change.Inlines) + ")",
        BookmarkStart s => "<" + s.Id,
        BookmarkEnd e => ">" + e.Id,
        CommentRangeStart s => "[" + s.Id,
        CommentRangeEnd e => "]" + e.Id,
        _ => "?",
    }));

    // Replaces every hit of <paramref name="find"/> in a one-paragraph body and gives the shape of the paragraph; undo gives the document back, redo the replaced one.
    private static string Replaced(string inner, string find, string by, int replaced = 1, int skipped = 0)
    {
        var document = Doc(P(inner));
        var editor = EditorOf(document);
        var before = Dump(document);

        var result = editor.ReplaceAll(Find(editor, find), by);

        Assert.Equal((replaced, skipped), (result.Replaced, result.Skipped));
        var after = Dump(document);
        var shape = Shape(Para(document, 0).Inlines);
        if (replaced > 0)
        {
            Assert.NotNull(editor.History.Undo());
            Assert.Equal(before, Dump(document));
            Assert.NotNull(editor.History.Redo());
            Assert.Equal(after, Dump(document));
        }
        else
        {
            Assert.Null(result.Result);
            Assert.Equal(before, after);
            Assert.False(editor.History.CanUndo);
        }

        return shape;
    }

    private static (string Find, string By) ActionOf(string name)
    {
        var action = (string)XDocument.Load(Path.Combine(TestData.Root, "tests", "Raffica.Write.Tests", "TestData", "Word45c", name + ".xml")).Root!.Attribute("action")!;
        var match = Regex.Match(action, @"of \[(?<find>[^\]]*)\] by \[(?<by>[^\]]*)\]", RegexOptions.None, TimeSpan.FromSeconds(1));
        Assert.True(match.Success, action);
        return (match.Groups["find"].Value, match.Groups["by"].Value);
    }

    // Runs Word's case: its document before, a replace all of its words, and the body it left, compared in canonical form; then saves and reads the file again.
    private static async Task<ReplaceAllResult> AsWord(string name)
    {
        var (find, by) = ActionOf(name);
        using var file = WordBreakFixtures.Open(WordBreakFixtures.Load(name, "before"));
        using var folder = new TempFolder();
        var editor = EditorOf(file.Model);
        var hits = Find(editor, find, matchCase: true);
        Assert.NotEmpty(hits);

        var result = editor.ReplaceAll(hits, by);

        Assert.Equal(
            WordBreakFixtures.Canonical(WordBreakFixtures.Load(name, "replaced").Body),
            WordBreakFixtures.Canonical(file.SerialiseMainForTest(cached: false)));
        var path = folder.File("replaced.docx");
        await file.SaveAsync(path, Cancel);
        using var reopened = DocxFile.Open(path);
        Assert.True(XNode.DeepEquals(ModelSnapshot.Of(file.Model), ModelSnapshot.Of(reopened.Model)), name + ": the file read again gives another model");
        return result;
    }

    [Theory]
    [InlineData("replace-mixed-bold-first")]
    [InlineData("replace-mixed-plain-first")]
    [InlineData("replace-mixed-inside-word")]
    public async Task TheNewTextTakesTheFormattingOfTheFirstReplacedCharacter(string name) => Assert.Equal(1, (await AsWord(name)).Replaced);

    [Theory]
    [InlineData("replace-link-inside")]
    [InlineData("replace-link-from-start")]
    [InlineData("replace-link-to-end")]
    [InlineData("replace-link-whole")]
    [InlineData("replace-link-whole-empty")]
    [InlineData("replace-control-inside")]
    [InlineData("replace-control-whole")]
    public async Task AHitInsideALinkOrControlStaysInside(string name) => Assert.Equal(1, (await AsWord(name)).Replaced);

    [Theory]
    [InlineData("replace-link-over-end")]
    [InlineData("replace-link-over-end-long")]
    [InlineData("replace-link-over-end-short")]
    [InlineData("replace-link-over-start")]
    [InlineData("replace-link-around")]
    [InlineData("replace-control-over-end")]
    [InlineData("replace-control-over-start")]
    [InlineData("replace-control-around")]
    [InlineData("replace-plain-control-over-end")]
    [InlineData("replace-plain-control-over-start")]
    public async Task HitsAcrossABoundaryDoAsWordDoes(string name)
    {
        var result = await AsWord(name);

        Assert.Equal(0, result.Replaced);
        Assert.True(result.Skipped > 0);
        Assert.Null(result.Result);
    }

    // Word puts the new text outside a bookmark whose start or end the hit crosses.
    [Theory]
    [InlineData("replace-bookmark-over")]
    [InlineData("replace-bookmark-over-end")]
    public async Task ABookmarkTheHitCrossesKeepsItsOtherCharactersAsInWord(string name) => Assert.Equal(1, (await AsWord(name)).Replaced);

    [Fact]
    public void BookmarksAndCommentMarksSurvive()
    {
        // Wholly inside the hit (Word removes them; Write keeps them behind the new text).
        Assert.Equal("a NEW;<1>1 d;", Replaced(R("a b") + Start(1) + R("c") + End(1) + R("x d"), "bcx", "NEW"));
        Assert.Equal("a NEW;[1]1@1; d;", Replaced(R("a b") + CommentStart(1) + R("c") + CommentEnd(1) + R("x d"), "bcx", "NEW"));

        // Crossing an edge: the new text goes outside the range.
        Assert.Equal("a NEW;<1d;>1 e;", Replaced(R("a bc") + Start(1) + R("xd") + End(1) + R(" e"), "bcx", "NEW"));
        Assert.Equal("a ;<1b;>1NEW; e;", Replaced(R("a ") + Start(1) + R("bc") + End(1) + R("xd e"), "cxd", "NEW"));
        Assert.Equal("a ;[1b;]1@1;NEW; e;", Replaced(R("a ") + CommentStart(1) + R("bc") + CommentEnd(1) + R("xd e"), "cxd", "NEW"));
        Assert.Equal("a NEW;[1d;]1@1; e;", Replaced(R("a bc") + CommentStart(1) + R("xd") + CommentEnd(1) + R(" e"), "bcx", "NEW"));

        // An end, then a whole range, then a start inside one hit: the new text is behind the end and in front of the whole range and of the start.
        Assert.Equal(
            "<1a;>1NEW;<2>2<3f;>3",
            Replaced(Start(1) + R("ab") + End(1) + Start(2) + R("c") + End(2) + R("d") + Start(3) + R("ef") + End(3), "bcde", "NEW"));

        // A start in front of an end (ranges that overlap): the new text is outside both.
        Assert.Equal("<1x;>1NEW;<2d;>2", Replaced(Start(1) + R("xa") + Start(2) + R("b") + End(1) + R("cd") + End(2), "abc", "NEW"));

        // The marks at the outer edges of a hit stay where they are, around the new text.
        Assert.Equal("a ;<1NEW;>1 e;", Replaced(R("a ") + Start(1) + R("bc") + End(1) + R(" e"), "bc", "NEW"));

        // An empty replacement removes the text and keeps the marks.
        Assert.Equal("a;<1>1", Replaced(R("a") + Start(1) + R("bc") + End(1), "bc", string.Empty));
    }

    [Fact]
    public void AReplaceInsideATrackedInsertionStaysInside()
    {
        Assert.Equal("a ;INS(NEW c;) d;", Replaced(R("a ") + Ins(R("bb c")) + R(" d"), "bb", "NEW"));
        Assert.Equal("a ;INS(NEW;) d;", Replaced(R("a ") + Ins(R("bb")) + R(" d"), "bb", "NEW"));

        // An insertion emptied by the replace goes, as it does when its text is deleted.
        Assert.Equal("a ; d;", Replaced(R("a ") + Ins(R("bb")) + R(" d"), "bb", string.Empty));

        // A tracked deletion between the ends stays where it is.
        Assert.Equal("NEW;DEL(gone;) z;", Replaced(R("ab") + Del("gone") + R("cd z"), "abcd", "NEW"));

        // Across the edge of an insertion nothing is replaced.
        Assert.Equal("a ;INS(bb;) d;", Replaced(R("a ") + Ins(R("bb")) + R(" d"), "a bb", "NEW", replaced: 0, skipped: 1));
    }

    [Theory]
    [InlineData("aaaa", "aa", "aa", "aaaa", 2)]
    [InlineData("aaaa", "aa", "aaa", "aaaaaa", 2)]
    [InlineData("aaaaa", "aa", "b", "bba", 2)]
    [InlineData("aaaa", "a", "aa", "aaaaaaaa", 4)]
    [InlineData("xaxax", "a", "xax", "xxaxxxaxx", 2)]
    [InlineData("aaaa", "aa", "", "", 2)]
    [InlineData("abababa", "aba", "x", "xbx", 2)]
    public void ReplaceAllReplacesEachOriginalHitOnce(string text, string find, string by, string expected, int count)
    {
        var document = Doc(P(R(text)) + P(R(text)));
        var editor = EditorOf(document);
        var hits = Find(editor, find);

        // The same hits twice: every original place is replaced once.
        var result = editor.ReplaceAll([.. hits, .. hits], by);

        Assert.Equal((count * 2, count * 2), (result.Replaced, result.Skipped));
        Assert.Equal(expected, Text(Para(document, 0)));
        Assert.Equal(expected, Text(Para(document, 1)));
        Assert.Equal(2, result.Result!.Changes.Count);
        Assert.All(result.Result.Changes, c => Assert.Equal((1, 1, 1), (c.Removed, c.Added, c.OldBlocks.Count)));
        Assert.Equal(1, editor.History.UndoCount);
        Assert.NotNull(editor.History.Undo());
        Assert.Equal(text, Text(Para(document, 0)));
    }

    [Fact]
    public void HitsOfOneRunOverManyRunsAndInAnyOrderAreReplaced()
    {
        var document = Doc(P(R("ab-a", "<w:b/>") + R("b-") + R("a", "<w:i/>") + R("b-ab")) + P(R("ab")));
        var editor = EditorOf(document);
        var hits = Find(editor, "ab");
        var shuffled = new[] { hits[4], hits[2], hits[0], hits[3], hits[1] };

        var result = editor.ReplaceAll(shuffled, "xy");

        Assert.Equal((5, 0), (result.Replaced, result.Skipped));
        Assert.Equal("*xy-xy;-;/xy;-xy;", Shape(Para(document, 0).Inlines));
        Assert.Equal("xy", Text(Para(document, 1)));
    }

    [Fact]
    public void TheCaretEndsBehindTheFirstNewTextAndUndoPutsItBack()
    {
        var document = Doc(P(R("none")) + P(R("an ab here")) + P(R("ab")));
        var editor = EditorOf(document);

        var result = editor.ReplaceAll(Find(editor, "ab"), "xyz").Result!;

        Assert.Equal(new TextPosition(StoryRef.Body, Para(document, 1), 6), result.Caret);
        Assert.False(result.KeepSelection);
        var undone = editor.History.Undo()!;
        Assert.Equal(new TextPosition(StoryRef.Body, Para(document, 1), 3), undone.Caret);
        var redone = editor.History.Redo()!;
        Assert.Equal(new TextPosition(StoryRef.Body, Para(document, 1), 6), redone.Caret);
    }

    [Fact]
    public void ReplaceChangesOnlyTheGivenHit()
    {
        var document = Doc(P(R("ab ab ab")));
        var editor = EditorOf(document);

        var result = editor.Replace(Find(editor, "ab")[1], "x");

        Assert.NotNull(result);
        Assert.Equal("ab x ab", Text(Para(document, 0)));
        Assert.Equal(4, result.Caret.Offset);
        Assert.Equal(1, editor.History.UndoCount);
    }

    [Fact]
    public void AStaleHitIsNeverReplaced()
    {
        var document = Doc(P(R("ab one")) + P(R("ab two")));
        var editor = EditorOf(document);
        var hits = Find(editor, "ab");

        void Refused(IReadOnlyList<SearchHit> stale)
        {
            var before = Dump(document);
            var revision = document.Edits.Revision;
            var steps = editor.History.UndoCount;
            var redo = editor.History.CanRedo;
            foreach (var hit in stale)
            {
                Assert.Null(editor.Replace(hit, "x"));
            }

            var all = editor.ReplaceAll(stale, "x");
            Assert.Null(all.Result);
            Assert.Equal((0, stale.Count), (all.Replaced, all.Skipped));
            Assert.Equal(before, Dump(document));
            Assert.Equal((revision, steps, redo), (document.Edits.Revision, editor.History.UndoCount, editor.History.CanRedo));
        }

        // Typing, also in another paragraph.
        var end = new TextPosition(StoryRef.Body, Para(document, 1), 6);
        editor.InsertText(new TextRange(end, end), "!");
        Refused(hits);

        // The undo brings the state back: the untouched paragraph is the same object and its hit holds again, the typed one is a new object.
        Assert.NotNull(editor.History.Undo());
        Assert.Equal(hits[0].Stamp, document.Edits.Stamp);
        Refused([hits[1]]);

        // A redo is another state with other objects.
        var fresh = Find(editor, "ab");
        Assert.NotNull(editor.History.Redo());
        Refused(fresh);

        // A field refresh.
        var refreshed = Find(editor, "ab");
        document.Edits.RaiseDerived();
        Refused(refreshed);

        // A paragraph of another document, whose state has the same numbers.
        var other = Doc(P(R("ab one")) + P(R("ab two")));
        var foreign = Find(EditorOf(other), "ab");
        var untouched = Doc(P(R("ab one")) + P(R("ab two")));
        var untouchedEditor = EditorOf(untouched);
        Assert.Equal(foreign[0].Stamp, untouched.Edits.Stamp);
        var result = untouchedEditor.ReplaceAll(foreign, "x");
        Assert.Equal((0, 2), (result.Replaced, result.Skipped));
        Assert.Equal("ab one", Text(Para(untouched, 0)));
        Assert.Equal("ab one", Text(Para(other, 0)));

        // Current hits beside stale ones: only the current ones.
        var current = Find(editor, "ab");
        var mixed = editor.ReplaceAll([hits[1], current[0], foreign[1]], "x");
        Assert.Equal((1, 2), (mixed.Replaced, mixed.Skipped));
        Assert.Equal("x one", Text(Para(document, 0)));
        Assert.Equal("ab two!", Text(Para(document, 1)));
    }

    [Fact]
    public void FieldHitsAreSkippedAndCounted()
    {
        var body = P(R("ab ") + Field("DATE", "ab") + R(" ") + "<w:fldSimple w:instr=\" DATE \">" + R("ab") + "</w:fldSimple>")
            + "<w:p>" + Mark("begin") + Code("BIBLIOGRAPHY") + Mark("separate") + R("ab first") + "</w:p>"
            + P(R("ab middle"))
            + Cell(P(R("ab cell inside the field")))
            + "<w:p>" + R("ab last") + Mark("end") + "</w:p>"
            + "<w:p>" + Mark("begin") + Code("TOC \\o \"1-3\"") + Mark("separate") + R("ab entry") + "</w:p>"
            + "<w:p>" + R("ab entry") + Mark("end") + "</w:p>"
            + P(R("ab"));
        var document = Doc(body);
        var editor = EditorOf(document);
        var hits = Find(editor, "ab");
        Assert.Equal(2, hits.Count(h => h.Replaceable));
        var before = Dump(document);

        // A hit that claims to be replaceable and lies in a field is refused too.
        var forged = hits.Where(h => !h.Replaceable).Select(h => h with { Replaceable = true }).ToList();
        var refused = editor.ReplaceAll(forged, "x");
        Assert.Null(refused.Result);
        Assert.Equal((0, forged.Count), (refused.Replaced, refused.Skipped));
        Assert.All(forged, h => Assert.Null(editor.Replace(h, "x")));
        Assert.Equal(before, Dump(document));

        var result = editor.ReplaceAll(hits, "x");

        Assert.Equal((2, hits.Count - 2), (result.Replaced, result.Skipped));
        Assert.Equal(2, result.Result!.Changes.Count);
        Assert.Equal("x", Text(Para(document, document.Body.Blocks.Count - 1)));
        Assert.StartsWith("x ", Text(Para(document, 0)), StringComparison.Ordinal);
    }

    [Fact]
    public void AForgedHitAcrossAnEdgeOrWithImpossibleOffsetsIsRefused()
    {
        var document = Doc(P(R("ab ") + Link(R("cd")) + R(" ef") + Sdt(R("gh")) + R("ij")) + P(R("kl")));
        var editor = EditorOf(document);
        var cd = Find(editor, "cd")[0];
        var ab = Find(editor, "ab")[0];
        var ef = Find(editor, "ef")[0];
        var ij = Find(editor, "ij")[0];
        var kl = Find(editor, "kl")[0];
        var before = Dump(document);
        SearchHit[] forged =
        [
            ab with { EndContent = cd.EndContent, EndOffset = cd.EndOffset },
            ab with { EndContent = ef.EndContent, EndOffset = ef.EndOffset },
            ef with { EndContent = ij.EndContent, EndOffset = ij.EndOffset },
            ab with { EndContent = kl.EndContent },
            ab with { EndOffset = 99 },
            ab with { StartOffset = -1 },
            ab with { StartOffset = 2, EndOffset = 1 },
            ef with { StartContent = ij.StartContent },
        ];

        var result = editor.ReplaceAll(forged, "x");

        Assert.Equal((0, forged.Length), (result.Replaced, result.Skipped));
        Assert.Equal(before, Dump(document));
    }

    [Fact]
    public async Task AnEmptyReplacementDeletesAndKeepsAnEmptiedParagraph()
    {
        using var folder = new TempFolder();
        var path = folder.File("empty.docx");
        DocxBuilder.WithBody(path, P(R("gone")) + "<w:p><w:pPr><w:jc w:val=\"center\"/></w:pPr>" + R("go") + R("ne", "<w:b/>") + "</w:p>" + P(Link(R("gone"))) + P(Sdt(R("gone"))) + Cell(P(R("gone"))) + P(R("stays gone")));
        using var file = DocxFile.Open(path);
        var editor = EditorOf(file.Model);
        var count = file.Model.Body.Blocks.Count;

        var result = editor.ReplaceAll(Find(editor, "gone"), string.Empty);

        Assert.Equal((6, 0), (result.Replaced, result.Skipped));
        Assert.Equal(count, file.Model.Body.Blocks.Count);
        Assert.Empty(Para(file.Model, 0).Inlines);
        Assert.Empty(Para(file.Model, 1).Inlines);
        Assert.NotEmpty(Para(file.Model, 1).Properties.Children);

        // The link and the control stay, without text (Word leaves the same empty link).
        Assert.Empty(Assert.IsType<Hyperlink>(Assert.Single(Para(file.Model, 2).Inlines)).Inlines);
        Assert.Empty(Assert.IsType<ContentControlInline>(Assert.Single(Para(file.Model, 3).Inlines)).Inlines);
        Assert.Equal("stays ", Text(Para(file.Model, 5)));
        var saved = folder.File("saved.docx");
        await file.SaveAsync(saved, Cancel);
        using var reopened = DocxFile.Open(saved);
        Assert.True(XNode.DeepEquals(ModelSnapshot.Of(file.Model), ModelSnapshot.Of(reopened.Model)));
    }

    [Theory]
    [InlineData("one\ttwo", "one_two")]
    [InlineData("\t", "_")]
    [InlineData("one\r\ntwo\nthree\r", "one two three")]
    [InlineData("a{0}b{B}c{C}d{1F}e{D800}f{DC00}g{FFFE}h{FFFF}i", "abcdefghi")]
    [InlineData("😀 <&> \"", "😀 <&> \"")]
    [InlineData("  two blanks  ", "  two blanks  ")]
    [InlineData("\n", "")]
    public async Task AReplacementWithTabsBecomesTabContent(string by, string expected)
    {
        // {hex} stands for that character: neither a lone surrogate nor most of these can stand in the data of an attribute.
        by = Regex.Replace(by, @"\{([0-9A-F]+)\}", m => ((char)int.Parse(m.Groups[1].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture)).ToString(), RegexOptions.None, TimeSpan.FromSeconds(1));
        using var folder = new TempFolder();
        var path = folder.File("tabs.docx");
        DocxBuilder.WithBody(path, P(R("[X]")) + P(Sdt(R("[X]"), "<w:text/>")));
        using var file = DocxFile.Open(path);
        var editor = EditorOf(file.Model);

        var result = editor.ReplaceAll(Find(editor, "X"), by);

        Assert.Equal(2, result.Replaced);
        Assert.Equal(2, file.Model.Body.Blocks.Count);
        static string Shown(IEnumerable<Inline> inlines) => string.Concat(inlines.OfType<Run>().SelectMany(r => r.Content).Select(c => c switch { TextContent t => t.Text, TabContent => "_", _ => "?" }));
        Assert.Equal("[" + expected + "]", Shown(Para(file.Model, 0).Inlines));
        Assert.Equal("[" + expected + "]", Shown(Assert.IsType<ContentControlInline>(Assert.Single(Para(file.Model, 1).Inlines)).Inlines));
        var saved = folder.File("saved.docx");
        await file.SaveAsync(saved, Cancel);
        using var reopened = DocxFile.Open(saved);
        Assert.True(XNode.DeepEquals(ModelSnapshot.Of(file.Model), ModelSnapshot.Of(reopened.Model)));
    }

    // A query of one half of a surrogate pair finds a place no replace may touch: the other half would stay alone, and a document with a lone surrogate cannot be saved.
    [Theory]
    [InlineData("high")]
    [InlineData("low")]
    [InlineData("before and high")]
    [InlineData("low and behind")]
    public async Task AHitThatSplitsASurrogatePairIsNeverReplaced(string kind)
    {
        // U+1F600, spelled by its two halves.
        var (high, low) = (((char)0xD83D).ToString(), ((char)0xDE00).ToString());
        var pair = high + low;
        var query = kind switch { "high" => high, "low" => low, "before and high" => "a" + high, _ => low + "b" };
        using var folder = new TempFolder();
        var path = folder.File("pair.docx");
        DocxBuilder.WithBody(path, P(R("a" + pair + "b a" + pair + "b")) + P(R("a" + pair, "<w:b/>") + R("b")));
        using var file = DocxFile.Open(path);
        var editor = EditorOf(file.Model);
        var hits = Find(editor, query);
        Assert.Equal(3, hits.Count);
        var before = Dump(file.Model);

        // The search says so, and the editor refuses a hit that claims otherwise.
        Assert.All(hits, h => Assert.False(h.Replaceable));
        var forged = hits.Select(h => h with { Replaceable = true }).ToList();
        var result = editor.ReplaceAll(forged, "x");
        Assert.Equal((0, 3), (result.Replaced, result.Skipped));
        Assert.Null(result.Result);
        Assert.All(forged, h => Assert.Null(editor.Replace(h, string.Empty)));
        Assert.Equal(before, Dump(file.Model));

        // The whole pair is replaced like any character, and the file saves.
        Assert.Equal(3, editor.ReplaceAll(Find(editor, pair), pair + "!").Replaced);
        var saved = folder.File("saved.docx");
        await file.SaveAsync(saved, Cancel);
        using var reopened = DocxFile.Open(saved);
        Assert.True(XNode.DeepEquals(ModelSnapshot.Of(file.Model), ModelSnapshot.Of(reopened.Model)));
    }

    // Halves of a pair in two texts (no file holds that, but a model could): a hit of one half is refused, a hit of both takes the pair away.
    [Fact]
    public async Task AHitThatSplitsAPairOverTwoTextsIsNeverReplaced()
    {
        var (high, low) = (((char)0xD83D).ToString(), ((char)0xDE00).ToString());
        using var folder = new TempFolder();
        var path = folder.File("pair.docx");
        DocxBuilder.WithBody(path, P(R("a") + R("b", "<w:b/>")));
        using var file = DocxFile.Open(path);
        var runs = Para(file.Model, 0).Inlines.Cast<Run>().ToList();
        ((TextContent)runs[0].Content[0]).Text = "a" + high;
        ((TextContent)runs[1].Content[0]).Text = low + "b";
        var editor = EditorOf(file.Model);
        foreach (var query in new[] { high, low, "a" + high, low + "b" })
        {
            var hits = Find(editor, query);
            Assert.False(Assert.Single(hits).Replaceable);
            Assert.Null(editor.Replace(hits[0] with { Replaceable = true }, "x"));
        }

        var both = Assert.Single(Find(editor, high + low));
        Assert.True(both.Replaceable);
        Assert.NotNull(editor.Replace(both, "x"));
        Assert.Equal("axb", Text(Para(file.Model, 0)));
        await file.SaveAsync(folder.File("saved.docx"), Cancel);
    }

    [Fact]
    public void ReplaceAllOfNothingRecordsNoStep()
    {
        var document = Doc(P(R("text")));
        var editor = EditorOf(document);

        var result = editor.ReplaceAll([], "x");

        Assert.Null(result.Result);
        Assert.Equal((0, 0), (result.Replaced, result.Skipped));
        Assert.Equal(0, document.Edits.Revision);
        Assert.False(editor.History.CanUndo);
    }
}
