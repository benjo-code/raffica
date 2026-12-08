using System.Diagnostics;
using Raffica.Write.Model;
using Raffica.Write.Proofing;
using Raffica.Write.Tests.Editing;
using Xunit;

namespace Raffica.Write.Tests.Proofing;

[Collection(WallClockGroup.Name)]
public sealed class WordTokenizerTests
{
    private sealed class HidingHost(HashSet<Run> hidden) : IProjectionHost
    {
        public string? FieldValue(string instruction) => null;

        public string? NoteMarkText(RunContent reference) => null;

        public bool IsHidden(Run run) => hidden.Contains(run);
    }

    internal static Run R(string text)
    {
        var run = new Run();
        run.Content.Add(new TextContent(text));
        return run;
    }

    internal static Run Of(params RunContent[] content)
    {
        var run = new Run();
        foreach (var c in content)
        {
            run.Content.Add(c);
        }

        return run;
    }

    internal static ParagraphProjection Project(IProjectionHost? host, params Run[] runs)
    {
        var paragraph = new Paragraph();
        foreach (var run in runs)
        {
            paragraph.Inlines.Add(run);
        }

        return ParagraphProjection.Build(paragraph, host ?? ProjectionHost.Plain);
    }

    private static IReadOnlyList<SpellWord> Words(string text) => WordTokenizer.Words(Project(null, R(text)), _ => null, _ => false);

    private static string[] Texts(string text) => [.. Words(text).Select(w => w.Text)];

    [Fact]
    public void AWordSplitOverRunsIsOneWord()
    {
        var words = WordTokenizer.Words(Project(null, R("hel"), R("lo wor"), R("ld")), _ => "en-US", _ => false);
        Assert.Equal(["hello", "world"], words.Select(w => w.Text));
        Assert.Equal((0, 5), (words[0].Start, words[0].End));
        Assert.Equal((6, 11), (words[1].Start, words[1].End));
    }

    [Fact]
    public void AChangeOfLanguageEndsTheWord()
    {
        var first = R("hello");
        var second = R("world");
        var words = WordTokenizer.Words(Project(null, first, second), r => ReferenceEquals(r, first) ? "en-US" : "de-DE", _ => false);
        Assert.Equal(["hello", "world"], words.Select(w => w.Text));
        Assert.Equal(["en-US", "de-DE"], words.Select(w => w.Language));
    }

    [Fact]
    public void ApostrophesAndHyphensStayInsideWords()
    {
        Assert.Equal(["don't", "don\u2019t", "well-known", "e-mail", "rock'n'roll"], Texts("don't don\u2019t well-known e\u2011mail rock'n'roll"));
        Assert.Equal(["quoted", "dogs", "foo", "bar", "wait", "what"], Texts("'quoted' dogs' foo--bar wait- -what"));
        var typographic = Words("don\u2019t");
        Assert.Equal((0, 5), (typographic[0].Start, typographic[0].End));
    }

    [Fact]
    public void FieldResultsNoProofAndAddressesAreSkipped()
    {
        var field = new[]
        {
            Of(new FieldChar(FieldCharKind.Begin)),
            Of(new InstructionText(" AUTHOR ")),
            Of(new FieldChar(FieldCharKind.Separate)),
            R("fieldword"),
            Of(new FieldChar(FieldCharKind.End)),
        };
        var noProof = R("skipped");
        var runs = new List<Run> { R("before "), };
        runs.AddRange(field);
        runs.Add(R(" after "));
        runs.Add(noProof);
        runs.Add(R(" see https://example.com or www.example.org or me@example.org then end"));
        var words = WordTokenizer.Words(Project(null, [.. runs]), _ => null, r => ReferenceEquals(r, noProof));
        Assert.Equal(["before", "after", "see", "or", "or", "then", "end"], words.Select(w => w.Text));
    }

    [Fact]
    public void DigitsAndAllCapitalsAreSkipped()
    {
        Assert.Equal(["Word", "iPhone", "McDonald", "Ok"], Texts("test123 3D NASA US Word 42 iPhone foo_bar McDonald Ok"));
        Assert.Equal(["Ab"], Texts("A AB Ab"));
    }

    [Fact]
    public void WordsTheEngineWouldFlagAreTrimmedOrSkipped()
    {
        Assert.Equal(["foo", "bar"], Texts("foo. (bar)"));
        Assert.Empty(Texts("e.g. a.m. x"));
        Assert.Equal(["Straße", "café"], Texts("Straße cafe\u0301"));
    }

    [Fact]
    public void NonLatinWordsAreNotOffered()
    {
        Assert.Empty(Texts("\u05E9\u05DC\u05D5\u05DD \u0645\u0631\u062D\u0628\u0627 \u043F\u0440\u0438\u0432\u0435\u0442"));
        Assert.Equal(["abc"], Texts("\u05E9\u05DC\u05D5\u05DD abc \u05E9\u05DC\u05D5\u05DD"));
    }

    [Fact]
    public void HostileWordsDoNotHangOrMark()
    {
        var huge = new string('a', 10_000);
        var projection = Project(null, R(huge));
        Assert.Empty(WordTokenizer.Words(projection, _ => null, _ => false));
        var best = TimeSpan.MaxValue;
        for (var i = 0; i < 3; i++)
        {
            var watch = Stopwatch.StartNew();
            WordTokenizer.Words(projection, _ => null, _ => false);
            best = best < watch.Elapsed ? best : watch.Elapsed;
        }

        Assert.True(best < TimeSpan.FromMilliseconds(50), best.ToString());

        var million = Project(null, R(new string('b', 1_000_000)), R(new string('-', 1_000_000)));
        var watch2 = Stopwatch.StartNew();
        Assert.Empty(WordTokenizer.Words(million, _ => null, _ => false));
        Assert.True(watch2.ElapsedMilliseconds < 5000);

        Assert.Empty(Words(new string('x', 99) + "1 " + new string('y', 101)));
        Assert.Single(Words(new string('x', 100)));
        Assert.Empty(Words("\uD83D\uD83D \uDE00 \uD83D\uDE00\uD83D\uDE00 a 1 123 \u200D\u200B \u0301"));
        Assert.Equal(["ab"], Texts("a\uD83D\uDE00 ab\uD83D\uDE00"));
        Assert.Equal(["ab"], Texts("a\u200D\u200Bb \u200Bx\u00AD"));
        var combining = "a" + new string('\u0301', 50_000) + "b";
        _ = WordTokenizer.Words(Project(null, R(combining)), _ => null, _ => false);
        Assert.Equal(["Ab"], Texts("\uDC00Ab\uD800"));
    }

    [Fact]
    public void OffsetsAreProjectionOffsetsWithHiddenTextAndAtomicPieces()
    {
        var hidden = R("secret ");
        var host = new HidingHost([hidden]);
        var tab = Of(new TabContent());
        var projection = Project(host, R("one "), hidden, R("two"), tab, R("thr"), R("ee\u00ADx four"), Of(new Picture(new System.Xml.Linq.XElement(System.Xml.Linq.XNamespace.Get("http://schemas.openxmlformats.org/wordprocessingml/2006/main") + "drawing")), new TextContent("fi")), R(" ve"), R(" a\u00ADb-c"));
        var words = WordTokenizer.Words(projection, _ => null, _ => false);
        foreach (var w in words)
        {
            Assert.Equal(w.Text.Replace("-", string.Empty), projection.Text[w.Start..w.End].Replace("\u00AD", string.Empty).Replace("-", string.Empty));
        }

        Assert.Equal(["one", "two", "threex", "four", "fi", "ve", "ab-c"], words.Select(w => w.Text));
        var three = words.Single(w => w.Text == "threex");
        Assert.Equal("ee\u00ADx", projection.Text.Substring(three.Start + 3, three.End - three.Start - 3));
        Assert.Equal(7, three.End - three.Start);
    }

    [Fact]
    public void AHiddenPieceInsideAWordSkipsTheWord()
    {
        var hidden = R("zz");
        var host = new HidingHost([hidden]);
        var words = WordTokenizer.Words(Project(host, R("hel"), hidden, R("lo and more")), _ => null, _ => false);
        Assert.Equal(["and", "more"], words.Select(w => w.Text));
    }

    [Fact]
    public void AWordTouchingANoProofRunIsSkippedWhole()
    {
        var no = R("lo");
        var words = WordTokenizer.Words(Project(null, R("hel"), no, R(" yes")), _ => null, r => ReferenceEquals(r, no));
        Assert.Equal(["yes"], words.Select(w => w.Text));
    }

    [Fact]
    public void AnEmptyRunNeitherCutsNorHidesAWord()
    {
        var split = WordTokenizer.Words(Project(null, R("hel"), R(""), R("lo world")), _ => null, _ => false);
        Assert.Equal(["hello", "world"], split.Select(w => w.Text));
        Assert.Equal((0, 5), (split[0].Start, split[0].End));
        Assert.Equal((6, 11), (split[1].Start, split[1].End));

        var edges = WordTokenizer.Words(Project(null, R(""), R("hello"), R("")), _ => null, _ => false);
        Assert.Equal((0, 5), (Assert.Single(edges).Start, edges[0].End));

        var between = WordTokenizer.Words(Project(null, R("one"), R(""), R(" two"), R(" "), R(""), R("three")), _ => null, _ => false);
        Assert.Equal(["one", "two", "three"], between.Select(w => w.Text));
    }

    [Fact]
    public void TheModifierApostropheIsAnApostrophe()
    {
        var word = Assert.Single(Words("don\u02BCt"));
        Assert.Equal("don't", word.Text);
        Assert.Equal((0, 5), (word.Start, word.End));
    }

    [Fact]
    public void ADecomposedLetterAndAnEmojiKeepTheirOffsets()
    {
        var umlaut = Assert.Single(Words("u\u0308ber"));
        Assert.Equal("\u00FCber", umlaut.Text);
        Assert.Equal((0, 5), (umlaut.Start, umlaut.End));

        var words = Words("ab\uD83D\uDE00 cd");
        Assert.Equal((0, 2), (words[0].Start, words[0].End));
        Assert.Equal((5, 7), (words[1].Start, words[1].End));
    }

    [Fact]
    public void AFieldInTheMiddleOfAWordSplitsIt()
    {
        var runs = new[]
        {
            R("hel"),
            Of(new FieldChar(FieldCharKind.Begin)),
            Of(new InstructionText(" AUTHOR ")),
            Of(new FieldChar(FieldCharKind.Separate)),
            R("xx"),
            Of(new FieldChar(FieldCharKind.End)),
            R("lo"),
        };
        var words = WordTokenizer.Words(Project(null, runs), _ => null, _ => false);
        Assert.Equal(["hel", "lo"], words.Select(w => w.Text));
        Assert.Equal((0, 3), (words[0].Start, words[0].End));
        Assert.Equal((5, 7), (words[1].Start, words[1].End));
    }

    [Fact]
    public void ANoProofRunBetweenTwoWordsOfOneLanguageSkipsOnlyItself()
    {
        var no = R("skip");
        var words = WordTokenizer.Words(Project(null, R("one "), no, R(" two")), _ => "en-US", r => ReferenceEquals(r, no));
        Assert.Equal(["one", "two"], words.Select(w => w.Text));
        Assert.Equal([(0, 3), (9, 12)], words.Select(w => (w.Start, w.End)));
    }

    [Fact]
    public void ATrackedDeletionInsideAWordIsNotInTheTextSoTheWordIsWhole()
    {
        var paragraph = new Paragraph();
        paragraph.Inlines.Add(R("hel"));
        var deleted = new TrackedChange(TrackedChangeKind.Delete, new RevisionInfo(1, "a", null));
        deleted.Inlines.Add(R("xx"));
        paragraph.Inlines.Add(deleted);
        paragraph.Inlines.Add(R("lo"));
        var projection = ParagraphProjection.Build(paragraph, ProjectionHost.Plain);
        var word = Assert.Single(WordTokenizer.Words(projection, _ => null, _ => false));
        Assert.Equal("hello", word.Text);
        Assert.Equal((0, 5), (word.Start, word.End));
    }
}
