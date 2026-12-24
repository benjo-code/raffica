using System.Globalization;
using System.Runtime.CompilerServices;
using Raffica.TestSupport;
using Raffica.Write.Docx;
using Raffica.Write.Editing;
using Raffica.Write.Layout;
using Raffica.Write.Model;
using Raffica.Write.Tests.Layout;
using Raffica.Write.Tests.Support;
using WriteCorpus;
using Xunit;
using static Raffica.Write.Tests.Support.TocDocument;

namespace Raffica.Write.Tests.Editing;

/// <summary>The search of the visible text (milestone 4.5c): where a hit lies, what is never found and which hits cannot be replaced (<c>Docs/write-word-check.md</c>, "Replace").</summary>
public sealed class SearchTests
{
    private const string Hidden = "<w:style w:type=\"character\" w:styleId=\"Unseen\"><w:rPr><w:vanish/></w:rPr></w:style>";

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private static string Root => Path.Combine(TestData.Root, "testdata", "write-corpus");

    private static string R(string text, string rPr = "") => $"<w:r>{(rPr.Length == 0 ? string.Empty : "<w:rPr>" + rPr + "</w:rPr>")}<w:t xml:space=\"preserve\">{text}</w:t></w:r>";

    private static string P(string inner) => $"<w:p>{inner}</w:p>";

    private static string Mark(string kind) => $"<w:r><w:fldChar w:fldCharType=\"{kind}\"/></w:r>";

    private static string Code(string instruction) => $"<w:r><w:instrText xml:space=\"preserve\"> {instruction} </w:instrText></w:r>";

    private static string Field(string instruction, string result) => Mark("begin") + Code(instruction) + Mark("separate") + R(result) + Mark("end");

    private static string Simple(string inner) => $"<w:fldSimple w:instr=\" DATE \">{inner}</w:fldSimple>";

    private static string Link(string inner) => $"<w:hyperlink w:anchor=\"x\">{inner}</w:hyperlink>";

    private static string Sdt(string inner) => $"<w:sdt><w:sdtPr/><w:sdtContent>{inner}</w:sdtContent></w:sdt>";

    private static string Ins(string inner) => $"<w:ins w:id=\"1\" w:author=\"A\">{inner}</w:ins>";

    private static string Del(string text) => $"<w:del w:id=\"2\" w:author=\"A\"><w:r><w:delText>{text}</w:delText></w:r></w:del>";

    private static string MoveTo(string inner) => $"<w:moveTo w:id=\"3\" w:author=\"A\">{inner}</w:moveTo>";

    private static string Cell(string inner) => $"<w:tc>{inner}</w:tc>";

    private static string Table(string cells) => $"<w:tbl><w:tblPr/><w:tblGrid><w:gridCol w:w=\"3000\"/></w:tblGrid><w:tr>{cells}</w:tr></w:tbl>";

    private static WordDocument Doc(string body) => LayoutModel.Document(body, LayoutModel.StylesPart(Hidden));

    private static TextEditor EditorOf(WordDocument document, Func<StoryRef, Paragraph, IProjectionHost>? hosts = null) =>
        new(document, hosts ?? ((_, _) => ProjectionHost.Plain), format: new LayoutEffectiveFormat(document));

    private static Paragraph Para(WordDocument document, int index) => (Paragraph)document.Body.Blocks[index];

    private static SearchRun Run(TextEditor editor, string text, bool matchCase = false, bool wholeWord = false, SearchScope scope = SearchScope.BodyAndNotes)
    {
        var run = editor.Search(new SearchQuery(text, matchCase, wholeWord), scope);
        while (!run.IsDone)
        {
            run.Step(7);
        }

        return run;
    }

    private static IReadOnlyList<SearchHit> Find(WordDocument document, string text, bool matchCase = false, bool wholeWord = false) => Run(EditorOf(document), text, matchCase, wholeWord).Hits;

    [Fact]
    public void TheWatchedParagraphSaysHowManyHitsStandBeforeIt()
    {
        var document = Doc(P(R("aa aa")) + Table(Cell(P(R("none")))) + P(R("aa")) + P(R("last")));
        var editor = EditorOf(document);
        foreach (var (block, before) in new[] { (0, 0), (2, 2), (3, 3) })
        {
            var run = editor.Search(new SearchQuery("aa"), SearchScope.Body);
            run.Watched = Para(document, block);
            while (!run.IsDone)
            {
                run.Step(1);
            }

            Assert.Equal(before, run.HitsBeforeWatched);
        }

        // A paragraph the run does not search is never reached.
        var other = editor.Search(new SearchQuery("aa"), SearchScope.Body);
        other.Watched = new Paragraph();
        other.Step(100);
        Assert.True(other.IsDone);
        Assert.Null(other.HitsBeforeWatched);
    }

    private static string Text(TextEditor editor, SearchHit hit, Func<StoryRef, Paragraph, IProjectionHost>? hosts = null)
    {
        var range = editor.RangeOf(hit);
        Assert.NotNull(range);
        var (start, end) = (range.Value.Start, range.Value.End);
        Assert.Same(start.Paragraph, end.Paragraph);
        var projection = ParagraphProjection.Build(start.Paragraph, hosts?.Invoke(start.Story, start.Paragraph) ?? ProjectionHost.Plain);
        return projection.Text[start.Offset..end.Offset];
    }

    private static (int Start, int End) Offsets(TextEditor editor, SearchHit hit)
    {
        var range = editor.RangeOf(hit)!.Value;
        return (range.Start.Offset, range.End.Offset);
    }

    private static List<bool> Replaceable(string body, string text) => [.. Find(Doc(body), text).Select(h => h.Replaceable)];

    // The find bar releases the search when it closes: what the search read of every paragraph goes, with the paragraphs the document does not hold any more.
    [Fact]
    public void ReleasingTheSearchDropsWhatItKeptAndTheNextOneReadsAgain()
    {
        var document = Doc(P(R("lost one")) + P(R("kept one")));
        var editor = EditorOf(document);
        var (gone, hit) = SearchAndRemove(document, editor);
        Collect();
        Assert.True(gone.IsAlive, "the search keeps what it read until it is released");
        Assert.True(editor.HoldsSearch);

        editor.ReleaseSearch();
        Collect();

        Assert.False(editor.HoldsSearch);
        Assert.False(gone.IsAlive, "nothing keeps the text of a released search");

        // A hit of before still finds its place, and a new search reads the document again.
        Assert.NotNull(editor.RangeOf(hit));
        Assert.Same(Para(document, 0), Assert.Single(Run(editor, "one").Hits).Paragraph);
        Assert.NotNull(editor.Replace(hit, "two"));
        Assert.Empty(Run(editor, "one").Hits);
        editor.ReleaseSearch();
        editor.ReleaseSearch();
    }

    // Not inlined: no local of the test may keep the removed paragraph alive.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (WeakReference Gone, SearchHit Kept) SearchAndRemove(WordDocument document, TextEditor editor)
    {
        var hits = Run(editor, "one").Hits;
        Assert.Equal(2, hits.Count);
        var gone = new WeakReference(Para(document, 0));
        document.Body.Blocks.RemoveAt(0);
        return (gone, hits[1]);
    }

    private static void Collect()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
    }

    [Fact]
    public void ExactTextWithinOneParagraph()
    {
        var document = Doc(P(R("The meth") + R("od and the me", "<w:b/>") + R("thod.")) + P(R("meth")) + P(R("od")));
        var editor = EditorOf(document);

        var hits = Run(editor, "method").Hits;

        // Two hits in the first paragraph, over run edges; none over the paragraph break between the second and the third.
        Assert.Equal(2, hits.Count);
        Assert.All(hits, h => Assert.Same(Para(document, 0), h.Paragraph));
        Assert.All(hits, h => Assert.Equal(StoryRef.Body, h.Story));
        Assert.All(hits, h => Assert.True(h.Replaceable));
        Assert.All(hits, h => Assert.Equal(document.Edits.Stamp, h.Stamp));
        Assert.Equal([(4, 10), (19, 25)], hits.Select(h => Offsets(editor, h)).ToList());
        var runs = Para(document, 0).Inlines.Cast<Run>().ToList();
        Assert.Same(runs[0].Content[0], hits[0].StartContent);
        Assert.Equal(4, hits[0].StartOffset);
        Assert.Same(runs[1].Content[0], hits[0].EndContent);
        Assert.Equal(2, hits[0].EndOffset);
    }

    [Fact]
    public void MatchCaseOffIgnoresCaseWithoutACulture()
    {
        var document = Doc(P(R("INDEX index Index ındex İNDEX")));
        var culture = CultureInfo.CurrentCulture;
        try
        {
            foreach (var name in new[] { "", "tr-TR" })
            {
                CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(name);
                Assert.Equal(3, Find(document, "index").Count);
                Assert.Equal(3, Find(document, "INDEX").Count);
                Assert.Single(Find(document, "index", matchCase: true));
                Assert.Single(Find(document, "Index", matchCase: true));
            }
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
        }
    }

    [Fact]
    public void WholeWordUsesTheEditorsRule()
    {
        var document = Doc(P(R("cat cats concat cat_1 cat's (cat) cat9 ca\u0301t cat")));
        var editor = EditorOf(document);

        var hits = Run(editor, "cat", wholeWord: true).Hits;

        Assert.Equal([0, 22, 29, 44], hits.Select(h => Offsets(editor, h).Start).ToList());

        // Punctuation and blanks are runs of their own kind: a hit of them is whole when the kind changes on both sides.
        Assert.Single(Find(Doc(P(R("a,,b,c"))), ",,", wholeWord: true));
        Assert.Single(Find(Doc(P(R("a,,b,c"))), ",", wholeWord: true));
        Assert.Equal(2, Find(Doc(P(R("x cat dog, cat dogs, cat dog"))), "cat dog", wholeWord: true).Count);
    }

    [Fact]
    public void AWordFollowedByAFootnoteMarkIsAWholeWord()
    {
        var document = ChromeTestKit.Document(
            P(R("Methode") + ChromeTestKit.FootnoteRef(1) + R("n and Methode.") + ChromeTestKit.EndnoteRef(1)),
            footnotes: Notes("footnotes", "footnote", (1, "<w:r><w:footnoteRef/></w:r>" + R("Methode"))),
            endnotes: Notes("endnotes", "endnote", (1, "<w:r><w:endnoteRef/></w:r>" + R("Methode"))));
        var editor = EditorOf(document);

        var hits = Run(editor, "Methode", wholeWord: true).Hits;

        // The mark of the note ends the word, in front of the text and behind it, also the note's own mark.
        Assert.Equal(4, hits.Count);
        Assert.All(hits, h => Assert.True(h.Replaceable));
        Assert.Empty(Find(document, "Methoden"));
        Assert.Empty(Find(document, "Methode." + "\uFFFC"));

        // So does a mark next to punctuation.
        var punctuation = ChromeTestKit.Document(P(R("end.") + ChromeTestKit.FootnoteRef(1) + R("Next")));
        Assert.Single(Find(punctuation, ".", wholeWord: true));
    }

    [Fact]
    public void TheNumberOfANoteMarkIsNeverFound()
    {
        var document = ChromeTestKit.Document(
            P(R("Text") + ChromeTestKit.FootnoteRef(1) + R(" more") + ChromeTestKit.EndnoteRef(1)),
            footnotes: Notes("footnotes", "footnote", (1, "<w:r><w:footnoteRef/></w:r>" + R(" note"))),
            endnotes: Notes("endnotes", "endnote", (1, "<w:r><w:endnoteRef/></w:r>" + R(" end"))));
        var laid = ChromeTestKit.Laid(document);

        foreach (var editor in new[] { EditorOf(document), EditorOf(document, laid.ProjectionHost) })
        {
            Assert.Empty(Run(editor, "1").Hits);
            Assert.Empty(Run(editor, "i").Hits);
            Assert.Empty(Run(editor, "Text more").Hits);
        }
    }

    [Fact]
    public void DeletedAndHiddenTextAreNotFound()
    {
        var document = Doc(
            P(R("se") + Del("gone") + R("en") + R("unseen", "<w:rStyle w:val=\"Unseen\"/>") + R("direct", "<w:vanish/>"))
            + P(R("ab") + R("x", "<w:rStyle w:val=\"Unseen\"/>") + R("cd")));

        Assert.Empty(Find(document, "gone"));
        Assert.Empty(Find(document, "unseen"));
        Assert.Empty(Find(document, "direct"));

        // A table row with a tracked deletion is not shown, also where its text is not marked as deleted.
        var rows = Doc("<w:tbl><w:tblPr/><w:tblGrid><w:gridCol w:w=\"3000\"/></w:tblGrid><w:tr><w:trPr><w:del w:id=\"4\" w:author=\"A\"/></w:trPr>" + Cell(P(R("row"))) + "</w:tr><w:tr>" + Cell(P(R("row"))) + "</w:tr></w:tbl>");
        Assert.Single(Find(rows, "row"));

        // What is around deleted or hidden text is one text. A deletion between stays when the hit is replaced; hidden text between makes it not replaceable.
        Assert.True(Assert.Single(Find(document, "seen")).Replaceable);
        var editor = EditorOf(document, (_, _) => new HidesUnseen());
        var hit = Assert.Single(Run(editor, "abcd").Hits);
        Assert.False(hit.Replaceable);
        Assert.Equal("abcd", Text(editor, hit, (_, _) => new HidesUnseen()));
    }

    [Fact]
    public void TablesAndContentControlsInBodyOrderThenFootnotesThenEndnotes()
    {
        var document = ChromeTestKit.Document(
            P(R("hit a") + ChromeTestKit.EndnoteRef(1) + ChromeTestKit.FootnoteRef(2))
            + Table(Cell(P(R("hit b") + ChromeTestKit.FootnoteRef(1)) + Table(Cell(P(R("hit c")))) + P(R("hit d"))) + Cell(Sdt(P(R("hit e")))))
            + Sdt(P(R("hit f")) + Table(Cell(P(R("hit g")))))
            + P(Sdt(R("hit h")) + R(" ") + Link(R("hit i"))),
            footnotes: Notes("footnotes", "footnote", (1, P(R("hit k"))), (2, P(R("hit j")) + Table(Cell(P(R("hit j2"))))), (3, P(R("hit nobody")))),
            endnotes: Notes("endnotes", "endnote", (1, P(R("hit l")))));
        var editor = EditorOf(document);

        var run = Run(editor, "hit");

        var shown = run.Hits.Select(h => ParagraphProjection.Build(h.Paragraph, ProjectionHost.Plain).Text.Replace("\uFFFC", string.Empty, StringComparison.Ordinal)).ToList();

        // The notes follow in the order of their references; a note nothing refers to is not shown anywhere and not searched.
        Assert.Equal(["hit a", "hit b", "hit c", "hit d", "hit e", "hit f", "hit g", "hit h hit i", "hit h hit i", "hit j", "hit j2", "hit k", "hit l"], shown);
        Assert.Equal(new StoryRef(StoryKind.Note, "2"), run.Hits[9].Story);
        Assert.Equal(new StoryRef(StoryKind.Note, "1"), run.Hits[11].Story);
        Assert.Equal(new StoryRef(StoryKind.Note, "endnote:1"), run.Hits[12].Story);
        Assert.All(run.Hits, h => Assert.Equal("hit", Text(editor, h)));
        Assert.Equal(9, Run(editor, "hit", scope: SearchScope.Body).Hits.Count);
    }

    [Fact]
    public void HeadersFootersAndCommentsAreNotSearched()
    {
        var document = ChromeTestKit.Document(
            P(R("body")),
            parts: new Dictionary<string, string> { ["rId1"] = ChromeTestKit.HeaderPart(P(R("secret"))) });
        using (var stream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes($"<w:comments xmlns:w=\"{LayoutModel.W}\"><w:comment w:id=\"0\" w:author=\"A\">{P(R("secret"))}</w:comment></w:comments>")))
        {
            document.Comments = Raffica.Write.Docx.Xml.CommentsXml.Read(stream, null);
        }

        Assert.Single(document.Comments);
        Assert.Empty(Find(document, "secret"));
        Assert.Single(Find(document, "body"));
    }

    [Fact]
    public void OverlappingOccurrencesGiveNonOverlappingHits()
    {
        var document = Doc(P(R("aaaaa")));
        var editor = EditorOf(document);

        Assert.Equal([(0, 2), (2, 4)], Run(editor, "aa").Hits.Select(h => Offsets(editor, h)).ToList());
        Assert.Empty(Run(editor, "aa", wholeWord: true).Hits);
        Assert.Single(Run(editor, "aaaaa", wholeWord: true).Hits);
    }

    [Fact]
    public void FieldResultsAndLaterParagraphsOfABibliographyAreFoundButNotReplaceable()
    {
        var document = Doc(
            P(R("word ") + Field("DATE", "word") + R(" ") + Simple(R("word")))
            + P(R("word ") + Mark("begin") + Code("BIBLIOGRAPHY") + Mark("separate") + R("word first"))
            + P(R("word second"))
            + Table(Cell(P(R("word in a cell"))))
            + Sdt(P(R("word in a control")))
            + P(R("word last") + Mark("end") + R(" word"))
            + P(R("word"))
            + Table(
                Cell(Sdt(P(R("word free"))))
                + Cell(P(Mark("begin") + Code("INDEX") + Mark("separate") + R("word")) + Table(Cell(P(R("word deep")))) + P(R("word") + Mark("end")) + P(R("word free")))));

        var hits = Find(document, "word");

        Assert.Equal(
            [true, false, false, false, false, false, false, false, false, false, true, true, false, false, false, true],
            hits.Select(h => h.Replaceable).ToList());
    }

    [Fact]
    public void AHitAcrossAFieldIsNotReplaceable()
    {
        // A field without any result between the two ends, simple and complex, an unclosed field and one that is hidden.
        Assert.Equal([false], Replaceable(P(R("ab") + Field("DATE", string.Empty) + R("cd")), "bc"));
        Assert.Equal([false], Replaceable(P(R("ab") + Simple(string.Empty) + R("cd")), "bc"));
        Assert.Equal([false], Replaceable(P(R("ab") + Mark("begin") + Code("DATE") + Mark("end") + R("cd")), "bc"));
        Assert.Equal([false], Replaceable(P(R("ab") + Field("DATE", "x") + R("cd")), "bxc"));
        Assert.Equal([false], Replaceable(P(R("ab") + Field("DATE", "cd")), "bc"));
        Assert.Equal([false], Replaceable(P(Simple(R("ab")) + R("cd")), "bc"));
        Assert.Equal([false], Replaceable(P(R("ab") + Del("x") + Mark("begin") + Mark("end") + R("cd")), "bc"));

        // Beside a field a hit is plain text.
        Assert.Equal([true, true], Replaceable(P(R("ab") + Field("DATE", "x") + R("ab")), "ab"));
    }

    [Fact]
    public void UnknownContentInsideAHitMakesItNotReplaceable()
    {
        Assert.Equal([false], Replaceable(P(R("ab") + "<w:r><w:softHyphen/></w:r>" + R("cd")), "bc"));
        Assert.Equal([false], Replaceable(P(R("ab") + "<w:r><w:sym w:font=\"Symbol\" w:char=\"F061\"/></w:r>" + R("cd")), "bc"));
        Assert.Equal([false], Replaceable(P(R("ab") + "<w:smartTag><w:r><w:t>x</w:t></w:r></w:smartTag>" + R("cd")), "bc"));
        Assert.Equal([false], Replaceable(P("<w:r><w:t>ab</w:t><w:noBreakHyphen/><w:t>cd</w:t></w:r>"), "b\u2011c"));
        Assert.Equal([false], Replaceable(P("<w:r><w:t>ab</w:t><w:noBreakHyphen/><w:t>cd</w:t></w:r>"), "\u2011"));
        Assert.Equal([true], Replaceable(P("<w:r><w:t>ab</w:t><w:noBreakHyphen/><w:t>cd</w:t></w:r>"), "cd"));

        // The marks Word leaves inside words (spelling, the cached page break) hold nothing.
        Assert.Equal([true], Replaceable(P(R("ab") + "<w:proofErr w:type=\"spellStart\"/>" + "<w:r><w:lastRenderedPageBreak/><w:t>cd</w:t></w:r>"), "bc"));
    }

    [Fact]
    public void AHitAcrossTheEdgeOfALinkOrAControlIsFoundButNotReplaceable()
    {
        foreach (var wrap in new Func<string, string>[] { Link, Sdt })
        {
            var body = P(R("ab") + wrap(R("cd") + R("ef")) + R("gh"));
            Assert.Equal([true], Replaceable(body, "cdef"));
            Assert.Equal([true], Replaceable(body, "de"));
            Assert.Equal([true], Replaceable(body, "c"));
            Assert.Equal([true], Replaceable(body, "ab"));
            Assert.Equal([true], Replaceable(body, "gh"));
            Assert.Equal([false], Replaceable(body, "bc"));
            Assert.Equal([false], Replaceable(body, "fg"));
            Assert.Equal([false], Replaceable(body, "bcdefg"));
            Assert.Equal([false], Replaceable(body, "abcdef"));

            // Also one without any text between the two ends.
            Assert.Equal([false], Replaceable(P(R("ab") + wrap(string.Empty) + R("cd")), "bc"));
        }

        // Two of them side by side are two.
        Assert.Equal([false], Replaceable(P(Link(R("ab")) + Link(R("cd"))), "bc"));
    }

    [Fact]
    public void NestedLinksAndControlsAreJudgedByTheInnermostEdge()
    {
        foreach (var (outer, inner) in new (Func<string, string>, Func<string, string>)[] { (Link, Sdt), (Sdt, Link), (Sdt, Sdt), (Ins, Link) })
        {
            var body = P(R("ab") + outer(R("cd") + inner(R("ef")) + R("gh")) + R("ij"));
            Assert.Equal([true], Replaceable(body, "ef"));
            Assert.Equal([true], Replaceable(body, "cd"));
            Assert.Equal([true], Replaceable(body, "gh"));
            Assert.Equal([false], Replaceable(body, "de"));
            Assert.Equal([false], Replaceable(body, "fg"));
            Assert.Equal([false], Replaceable(body, "cdefgh"));
            Assert.Equal([false], Replaceable(body, "bc"));
        }
    }

    [Fact]
    public void AHitAcrossATrackedChangeBoundaryIsNotReplaceable()
    {
        // An insertion: inside it a hit is replaced as typing there would, across its edge it is not.
        var inserted = P(R("ab") + Ins(R("cd")) + R("ef"));
        Assert.Equal([true], Replaceable(inserted, "cd"));
        Assert.Equal([false], Replaceable(inserted, "bc"));
        Assert.Equal([false], Replaceable(inserted, "de"));
        Assert.Equal([false], Replaceable(inserted, "bcde"));

        // Moved text: never, and neither is a hit across the markers of a moved range.
        var moved = P(R("ab") + MoveTo(R("cd")) + R("ef"));
        Assert.Equal([false], Replaceable(moved, "cd"));
        Assert.Equal([false], Replaceable(moved, "c"));
        Assert.Equal([false], Replaceable(moved, "bc"));
        Assert.Equal([true], Replaceable(moved, "ab"));
        Assert.Equal([false], Replaceable(P(R("ab") + "<w:moveFromRangeStart w:id=\"7\" w:name=\"m\"/>" + R("cd")), "bc"));

        // A deletion between the two ends stays as it is: the hit is replaced around it.
        Assert.Equal([true], Replaceable(P(R("ab") + Del("x") + R("cd")), "bc"));
    }

    [Fact]
    public void HiddenContentBetweenTheEndsMakesAHitNotReplaceable()
    {
        const string Vanish = "<w:rPr><w:vanish/></w:rPr>";
        foreach (var hidden in new[]
        {
            R("SECRET", "<w:vanish/>"),
            R("SECRET", "<w:rStyle w:val=\"Unseen\"/>"),
            $"<w:r>{Vanish}<w:tab/></w:r>",
            $"<w:r>{Vanish}<w:br/></w:r>",
            $"<w:r>{Vanish}<w:footnoteReference w:id=\"1\"/></w:r>",
            Link(R("SECRET", "<w:vanish/>")),
            Del("x") + R("SECRET", "<w:vanish/>"),
        })
        {
            // Whatever host the editor has: one that hides nothing would let a replace delete what Write does not show.
            var body = P(R("ab") + hidden + R("cd"));
            Assert.Equal([false], Replaceable(body, "bc"));
            Assert.Equal([false], Replaceable(body, "abcd"));
            Assert.Equal([true], Replaceable(body, "ab"));
            Assert.Equal([true], Replaceable(body, "cd"));
        }

        // Hidden text before the first or behind the last character of a hit does not matter, and neither does a comment reference or a text with nothing in it.
        Assert.Equal([true], Replaceable(P(R("x", "<w:vanish/>") + R("ab") + R("y", "<w:vanish/>")), "ab"));
        Assert.Equal([true], Replaceable(P(R("ab") + $"<w:r>{Vanish}<w:commentReference w:id=\"0\"/></w:r>" + R("cd")), "bc"));
        Assert.Equal([true], Replaceable(P(R("ab") + R(string.Empty) + R("cd")), "bc"));
    }

    [Fact]
    public void ANonBreakingHyphenIsFoundInAFieldResultAsInText()
    {
        const string Word = "<w:r><w:t>E</w:t><w:noBreakHyphen/><w:t>Mail</w:t></w:r>";
        var document = Doc(P(Word) + P(Mark("begin") + Code("REF x") + Mark("separate") + Word + Mark("end")) + P(Simple(Word)));
        var editor = EditorOf(document);

        var hits = Run(editor, "E\u2011Mail").Hits;

        Assert.Equal(3, hits.Count);
        Assert.All(hits, h => Assert.Equal("E\u2011Mail", Text(editor, h)));
        Assert.All(hits, h => Assert.False(h.Replaceable));

        // Also where the editor shows a value in place of a result that holds one.
        var values = new Values();
        var shown = Doc(P(Mark("begin") + Code("PAGE") + Mark("separate") + Word + Mark("end")));
        var replaced = EditorOf(shown, (_, _) => values);
        var hit = Assert.Single(Run(replaced, "\u2011").Hits);
        Assert.Equal((0, 1), Offsets(replaced, hit));
    }

    [Fact]
    public void BookmarksAndCommentMarksInsideAHitDoNotMatter()
    {
        var body = P(R("ab") + "<w:bookmarkStart w:id=\"1\" w:name=\"m\"/><w:commentRangeStart w:id=\"0\"/>" + R("cd") + "<w:bookmarkEnd w:id=\"1\"/><w:commentRangeEnd w:id=\"0\"/><w:r><w:commentReference w:id=\"0\"/></w:r>" + R("ef"));

        Assert.Equal([true], Replaceable(body, "bc"));
        Assert.Equal([true], Replaceable(body, "de"));
        Assert.Equal([true], Replaceable(body, "abcdef"));
    }

    [Fact]
    public void RangesAreTheSameBeforeAndAfterLayout()
    {
        var document = ChromeTestKit.Document(
            P(R("First") + ChromeTestKit.FootnoteRef(1) + "<w:r><w:commentReference w:id=\"0\"/></w:r>" + R(" then the target ") + Field("PAGE", "77") + R(" target")),
            footnotes: Notes("footnotes", "footnote", (1, "<w:r><w:footnoteRef/></w:r>" + R(" the target of the note"))));
        var fresh = DocumentLayout.Create(document, PageTestKit.ShippedFonts, new LayoutOptions());
        var laid = ChromeTestKit.Laid(document);

        var before = EditorOf(document, fresh.ProjectionHost);
        var after = EditorOf(document, laid.ProjectionHost);
        var first = Run(before, "target").Hits;
        var second = Run(after, "target").Hits;

        Assert.Equal(3, first.Count);
        Assert.Equal(first, second);
        for (var i = 0; i < first.Count; i++)
        {
            Assert.Equal("target", Text(before, first[i], fresh.ProjectionHost));
            Assert.Equal("target", Text(after, second[i], laid.ProjectionHost));
        }

        // The hits in the body lie at the same offsets: the mark is one character laid out or not, and the comment reference takes room only before.
        var hit = first[0];
        Assert.Equal(before.RangeOf(hit)!.Value.Start.Offset - 1, after.RangeOf(hit)!.Value.Start.Offset);

        var plain = ChromeTestKit.Document(P(R("First") + ChromeTestKit.FootnoteRef(1) + R(" then the target")), footnotes: Notes("footnotes", "footnote", (1, P(R("note")))));
        var plainFresh = DocumentLayout.Create(plain, PageTestKit.ShippedFonts, new LayoutOptions());
        var plainBefore = EditorOf(plain, plainFresh.ProjectionHost);
        var plainAfter = EditorOf(plain, ChromeTestKit.Laid(plain).ProjectionHost);
        var only = Assert.Single(Run(plainBefore, "target").Hits);
        Assert.Equal(plainBefore.RangeOf(only), plainAfter.RangeOf(only));
        Assert.Equal((16, 22), Offsets(plainAfter, only));
    }

    [Fact]
    public void AHitInAFieldWhoseValueTheLayoutShowsIsTheWholeValue()
    {
        var document = Doc(P(R("a ") + Mark("begin") + Code("PAGE") + Mark("separate") + R("12") + R("34") + Mark("end") + R(" b ") + Simple(R("12")) + R(" 34")));
        var values = new Values();
        var editor = EditorOf(document, (_, _) => values);
        var hits = Run(editor, "34").Hits;

        // The first lies in the second text of a result that shows as "v" or "w": the range is that of the value.
        Assert.Equal(2, hits.Count);
        Assert.Equal((2, 3), Offsets(editor, hits[0]));
        Assert.Equal("34", Text(editor, hits[1], (_, _) => values));
        var first = Run(editor, "12").Hits;
        Assert.Equal([(2, 3), (6, 8)], first.Select(h => Offsets(editor, h)).ToList());
    }

    [Fact]
    public void SteppingGivesTheSameHitsAsOneStep()
    {
        using var file = DocxFile.Open(Path.Combine(Root, "thesis", "thesis.docx"));
        var editor = EditorOf(file.Model);

        var whole = editor.Search(new SearchQuery("um"), SearchScope.BodyAndNotes);
        whole.Step(int.MaxValue);
        Assert.True(whole.IsDone);
        var small = editor.Search(new SearchQuery("um"), SearchScope.BodyAndNotes);
        var steps = 0;
        var counts = new List<int>();
        while (!small.IsDone)
        {
            small.Step(13);
            counts.Add(small.Hits.Count);
            steps++;
        }

        Assert.True(whole.Hits.Count > 100, $"only {whole.Hits.Count} hits");
        Assert.True(steps > 50, $"only {steps} steps");
        Assert.Equal(counts.Order(), counts);
        Assert.Equal(whole.Hits, small.Hits);
        small.Step(1);
        Assert.Equal(whole.Hits.Count, small.Hits.Count);

        // One step of one paragraph reads one paragraph.
        var one = EditorOf(Doc(P(R("a")) + P(R("a")) + P(R("a")))).Search(new SearchQuery("a"), SearchScope.Body);
        one.Step(1);
        Assert.Single(one.Hits);
        one.Step(1);
        Assert.Equal(2, one.Hits.Count);
        Assert.False(one.IsDone);
    }

    [Fact]
    public void AnEditMakesTheRunStale()
    {
        var document = Doc(P(R("one two")) + P(R("two")));
        var editor = EditorOf(document);
        var run = editor.Search(new SearchQuery("two"), SearchScope.Body);
        run.Step(1);
        Assert.False(run.IsStale);
        var hit = Assert.Single(run.Hits);

        editor.InsertText(new TextRange(new TextPosition(StoryRef.Body, Para(document, 0), 0), new TextPosition(StoryRef.Body, Para(document, 0), 0)), "two ");

        Assert.True(run.IsStale);
        run.Step(10);
        Assert.False(run.IsDone);
        Assert.Same(hit, Assert.Single(run.Hits));
        Assert.NotEqual(document.Edits.Stamp, hit.Stamp);

        // A new run reads the text as it is now.
        Assert.Equal(3, Run(editor, "two").Hits.Count);

        // Undo is an edit too, and so is a derived change.
        var after = Run(editor, "two");
        editor.History.Undo();
        Assert.True(after.IsStale);
        var derived = Run(editor, "two");
        document.Edits.RaiseDerived();
        Assert.True(derived.IsStale);
    }

    [Fact]
    public void AnUndoneEditLeavesTheRunStaleAndItsRangesRight()
    {
        var document = Doc(P(R("two")) + P(R("two")));
        var editor = EditorOf(document);
        var run = Run(editor, "two");
        var first = Para(document, 0);

        editor.InsertText(new TextRange(new TextPosition(StoryRef.Body, first, 0), new TextPosition(StoryRef.Body, first, 0)), "x");
        editor.History.Undo();

        // The revision is back, the paragraph is a new object.
        Assert.Equal(run.Hits[0].Stamp, document.Edits.Stamp);
        Assert.NotSame(first, Para(document, 0));
        Assert.True(run.IsStale);
        Assert.Null(editor.RangeOf(run.Hits[0]));
        Assert.NotNull(editor.RangeOf(run.Hits[1]));
    }

    [Fact]
    public void ARangeFollowsItsContentAndIsNullWhenItIsGone()
    {
        var document = Doc(P(R("head ") + R("target", "<w:b/>")) + P(R("target")) + Table(Cell(P(R("target")))));
        var editor = EditorOf(document);
        var hits = Run(editor, "target").Hits;
        var first = Para(document, 0);

        editor.InsertText(new TextRange(new TextPosition(StoryRef.Body, first, 0), new TextPosition(StoryRef.Body, first, 0)), "more ");
        Assert.Equal((10, 16), Offsets(editor, hits[0]));

        // The paragraph is gone: no range. The others stay.
        var second = Para(document, 1);
        document.Body.Blocks.Remove(second);
        document.Edits.Raise();
        Assert.Null(editor.RangeOf(hits[1]));
        Assert.NotNull(editor.RangeOf(hits[2]));

        // The text got shorter than the hit.
        ((TextContent)hits[2].StartContent).Text = "tar";
        Assert.Null(editor.RangeOf(hits[2]));

        // The content is gone from its paragraph.
        first.Inlines.RemoveAt(first.Inlines.Count - 1);
        document.Edits.Raise();
        Assert.Null(editor.RangeOf(hits[0]));

        // A hit of another document, whatever its stamp says.
        var other = Assert.Single(Run(EditorOf(Doc(P(R("target")))), "target").Hits);
        Assert.Null(editor.RangeOf(other));
        Assert.Null(editor.RangeOf(other with { Stamp = document.Edits.Stamp }));
        Assert.Null(editor.RangeOf(other with { Story = new StoryRef(StoryKind.Note, "4") }));
    }

    [Fact]
    public void ManyRangesAtOnceAreTheSameAsOneByOne()
    {
        var document = Doc(P(R("a a a")) + P(R("a")));
        var editor = EditorOf(document);
        var hits = Run(editor, "a").Hits;
        var gone = hits[0] with { Paragraph = new Paragraph() };

        var ranges = editor.RangesOf([.. hits, gone]);

        Assert.Equal([.. hits.Select(editor.RangeOf), null], ranges);
    }

    [Fact]
    public void ASeparatorInTheQueryFindsNothing()
    {
        var document = Doc(P(R("a") + "<w:r><w:br/></w:r>" + R("b") + "<w:r><w:br w:type=\"page\"/></w:r>" + R("c") + "<w:r><w:cr/></w:r>" + R("d\te")) + P(R("literal \uFFFC here")));

        Assert.Empty(Find(document, "\uFFFC"));
        Assert.Empty(Find(document, "a\uFFFCb"));
        Assert.Empty(Find(document, "ab"));
        Assert.Empty(Find(document, "a\nb"));
        Assert.Empty(Find(document, "bc"));
        Assert.Empty(Find(document, "cd"));
        Assert.Empty(Find(document, string.Empty));
        Assert.Single(Find(document, "b", wholeWord: true));

        // A tab is a character like any other.
        Assert.Single(Find(document, "d\te"));
    }

    [Fact]
    public void ASearchWithoutAFormatThrows()
    {
        var editor = new TextEditor(Doc(P(R("a"))), (_, _) => ProjectionHost.Plain);

        Assert.Throws<InvalidOperationException>(() => editor.Search(new SearchQuery("a"), SearchScope.Body));
    }

    [Fact]
    public async Task EveryHitOfTheCorpusHasTheTextOfTheQuery()
    {
        var total = 0;
        foreach (var entry in CorpusManifest.Load(Root).Files)
        {
            using var file = DocxFile.Open(Path.Combine(Root, entry.Id, entry.Id + ".docx"));
            var layout = DocumentLayout.Create(file.Model, PageTestKit.ShippedFonts, new LayoutOptions());
            await layout.LayOutRestAsync(null, Cancel);
            var editor = EditorOf(file.Model, layout.ProjectionHost);
            foreach (var (query, wholeWord) in new[] { ("e", false), ("th", false), ("the", true), (" ", false), ("1", false) })
            {
                var hits = Run(editor, query, wholeWord: wholeWord).Hits;
                var ranges = editor.RangesOf(hits);
                Assert.Equal(hits.Count, ranges.Count);
                string? text = null;
                Paragraph? of = null;
                for (var i = 0; i < hits.Count; i++)
                {
                    Assert.True(ranges[i] is not null, $"{entry.Id}: a hit without a range");
                    var (start, end) = (ranges[i]!.Value.Start, ranges[i]!.Value.End);
                    if (!ReferenceEquals(of, start.Paragraph))
                    {
                        of = start.Paragraph;
                        text = ParagraphProjection.Build(of, layout.ProjectionHost(start.Story, of)).Text;
                    }

                    Assert.True(string.Equals(query, text![start.Offset..end.Offset], StringComparison.OrdinalIgnoreCase), $"{entry.Id}: another text than asked for");
                    total++;
                }
            }
        }

        Assert.True(total > 10000, $"only {total} hits");
    }

    private static string Notes(string root, string name, params (int Id, string Content)[] notes) =>
        $"<w:{root} xmlns:w=\"{LayoutModel.W}\">"
        + string.Concat(notes.Select(n => $"<w:{name} w:id=\"{n.Id}\">{(n.Content.StartsWith("<w:p>", StringComparison.Ordinal) ? n.Content : P(n.Content))}</w:{name}>"))
        + $"</w:{root}>";

    private sealed class HidesUnseen : IProjectionHost
    {
        public string? FieldValue(string instruction) => null;

        public string? NoteMarkText(RunContent reference) => null;

        public bool IsHidden(Run run) => run.Properties.StyleId == "Unseen";
    }

    private sealed class Values : IProjectionHost
    {
        public string? FieldValue(string instruction) => instruction.Trim() == "PAGE" ? "v" : null;

        public string? NoteMarkText(RunContent reference) => null;

        public bool IsHidden(Run run) => false;
    }
}
