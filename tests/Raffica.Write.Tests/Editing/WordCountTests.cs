using Raffica.TestSupport;
using Raffica.Write.Docx;
using Raffica.Write.Editing;
using Raffica.Write.Layout;
using Raffica.Write.Model;
using Raffica.Write.Tests.Layout;
using Xunit;

namespace Raffica.Write.Tests.Editing;

/// <summary>What a word is, and which text of a block counts.</summary>
public sealed class WordCountTests
{
    private static string R(string text) => $"<w:r><w:t xml:space=\"preserve\">{text}</w:t></w:r>";

    private static string P(string inner) => $"<w:p>{inner}</w:p>";

    private static string Note(int id) => $"<w:r><w:footnoteReference w:id=\"{id}\"/></w:r>";

    private const string Picture = "<w:r><w:drawing><wp:inline xmlns:wp=\"http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing\" xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\" xmlns:pic=\"http://schemas.openxmlformats.org/drawingml/2006/picture\"><wp:extent cx=\"914400\" cy=\"914400\"/><wp:docPr id=\"1\" name=\"P\"/><a:graphic><a:graphicData uri=\"http://schemas.openxmlformats.org/drawingml/2006/picture\"><pic:pic><pic:nvPicPr><pic:cNvPr id=\"1\" name=\"P\"/><pic:cNvPicPr/></pic:nvPicPr><pic:blipFill/><pic:spPr/></pic:pic></a:graphicData></a:graphic></wp:inline></w:drawing></w:r>";

    private static TextCounts CountOf(string body, Func<StoryRef, Paragraph, IProjectionHost>? hosts = null)
    {
        var counts = default(TextCounts);
        foreach (var block in LayoutModel.Document(body).Body.Blocks)
        {
            counts += WordCount.OfBlock(block, hosts ?? ((_, _) => ProjectionHost.Plain));
        }

        return counts;
    }

    /// <summary>A host that gives every note reference the same number, hides it, or gives a field a value: what differs between the layouts of the two views.</summary>
    private sealed class ViewHost(string? mark, bool shown, string? field = null) : IProjectionHost
    {
        public string? FieldValue(string instruction) => field;

        public bool IsHidden(Run run) => false;

        public bool HasText(RunContent content) => shown;

        public string? NoteMarkText(RunContent reference) => mark;
    }

    [Fact]
    public void AnEmptyTextHasNoWords() => Assert.Equal(default, WordCount.Of(string.Empty));

    [Fact]
    public void WhiteSpaceSeparatesWords() => Assert.Equal(new TextCounts(3, 3, 8, 0), WordCount.Of(" a  b\tc "));

    [Theory]
    [InlineData("a\u00A0b", 2, 2, 3)] // no-break space
    [InlineData("a\u3000b", 2, 2, 3)] // ideographic space
    [InlineData("a\nb", 2, 2, 3)]
    [InlineData("a\u00ADb", 1, 3, 3)] // soft hyphen
    [InlineData("a-b", 1, 3, 3)]
    public void TheCharacterBetweenTwoLettersDecides(string text, int words, int characters, int withSpaces) =>
        Assert.Equal(new TextCounts(words, characters, withSpaces, 0), WordCount.Of(text));

    // Word's numbers (ComputeStatistics).
    [Theory]
    [InlineData("ab\uFFFCcd", 1, 4, 4)] // a picture is nothing and splits nothing
    [InlineData("\uFFFC", 0, 0, 0)]
    [InlineData("ab \uFFFC cd", 2, 4, 6)]
    [InlineData("\U0001F600", 1, 1, 1)] // a surrogate pair is one character
    [InlineData("a\U0001F600\U0001F600b c", 2, 5, 6)]
    public void PicturesAndSurrogatePairsCountAsInWord(string text, int words, int characters, int withSpaces) =>
        Assert.Equal(new TextCounts(words, characters, withSpaces, 0), WordCount.Of(text));

    // Not a row of the theory: the runner cannot pass a lone half on.
    [Fact]
    public void HalvesThatMakeNoPairAreCharactersOfTheirOwn() => Assert.Equal(new TextCounts(1, 4, 4, 0), WordCount.Of("a\uD83Db\uDE00"));

    [Fact]
    public void OnlyAParagraphWithAWordCounts()
    {
        Assert.Equal(new TextCounts(2, 2, 2, 2), CountOf(P(R("a")) + P(string.Empty) + P(R("b"))));
        Assert.Equal(new TextCounts(2, 2, 5, 2), CountOf(P(R("a")) + P(R("   ")) + P(R("b"))));
    }

    [Fact]
    public void APictureIsNoWordAndNoCharacter()
    {
        Assert.Equal(new TextCounts(1, 4, 4, 1), CountOf(P(R("ab") + Picture + R("cd"))));
        Assert.Equal(default, CountOf(P(Picture)));
    }

    [Fact]
    public void ANoteReferenceIsOneCharacterAndNoWord()
    {
        Assert.Equal(new TextCounts(1, 14, 14, 1), CountOf(P(R("ab") + string.Concat(Enumerable.Range(1, 12).Select(Note)))));
        Assert.Equal(new TextCounts(0, 1, 1, 0), CountOf(P(Note(1))));
        Assert.Equal(new TextCounts(2, 3, 5, 1), CountOf(P(R("a ") + Note(1) + R(" b"))));
        Assert.Equal(new TextCounts(1, 3, 3, 1), CountOf(P(R("a") + Note(1) + R("b"))));
    }

    [Fact]
    public void TheCountIsTheSameWhateverLayoutTheHostCameFrom()
    {
        const string page = "<w:fldSimple w:instr=\" PAGE \"><w:r><w:t>7</w:t></w:r></w:fldSimple>";
        var body = P(R("on ") + page + R(" a") + Note(1));
        var expected = new TextCounts(3, 5, 7, 1);
        Assert.Equal(expected, CountOf(body));
        Assert.Equal(expected, CountOf(body, (_, _) => new ViewHost("123", shown: true, field: "4711")));
        Assert.Equal(expected, CountOf(body, (_, _) => new ViewHost(null, shown: true)));
        Assert.Equal(new TextCounts(0, 1, 1, 0), CountOf(P(Note(1)), (_, _) => new ViewHost(null, shown: false)));
    }

    [Fact]
    public void AWordOfSeveralRunsIsOneWord() => Assert.Equal(new TextCounts(1, 6, 6, 1), CountOf(P(R("wor") + R("ds!"))));

    [Fact]
    public void DeletedTextIsNotCounted()
    {
        const string deleted = "<w:del w:id=\"1\" w:author=\"A\"><w:r><w:delText xml:space=\"preserve\">gone for good </w:delText></w:r></w:del>";
        const string inserted = "<w:ins w:id=\"2\" w:author=\"A\"><w:r><w:t xml:space=\"preserve\">new </w:t></w:r></w:ins>";
        Assert.Equal(new TextCounts(3, 10, 12, 1), CountOf(P(R("one ") + deleted + inserted + R("last"))));
    }

    [Fact]
    public void TablesAndControlsAreCounted()
    {
        static string Cell(string inner) => $"<w:tc>{inner}</w:tc>";
        static string Control(string inner) => $"<w:sdt><w:sdtContent>{inner}</w:sdtContent></w:sdt>";
        static string Table(params string[] cells) => $"<w:tbl><w:tr>{string.Concat(cells)}</w:tr></w:tbl>";

        var nested = Table(Cell(P(R("inner table"))));
        var table = Table(Cell(P(R("a b"))), Cell(nested + P(string.Empty)), Cell(Control(P(R("cell control")))));
        var control = Control(P(R("block control")) + Table(Cell(P(R("x")))));

        // a b / inner table / cell control / block control / x; the empty paragraph of the second cell does not count
        Assert.Equal(new TextCounts(9, 2 + 10 + 11 + 12 + 1, 3 + 11 + 12 + 13 + 1, 5), CountOf(table + control));
    }

    [Fact]
    public async Task TheThesisCountIsStable()
    {
        using var file = DocxFile.Open(Path.Combine(TestData.Root, "testdata", "write-corpus", "thesis", "thesis.docx"));
        var layout = DocumentLayout.Create(file.Model, PageTestKit.ShippedFonts, new LayoutOptions(LayoutMode.Pages));
        await layout.LayOutRestAsync(null, TestContext.Current.CancellationToken);

        var counts = default(TextCounts);
        foreach (var block in file.Model.Body.Blocks)
        {
            counts += WordCount.OfBlock(block, layout.ProjectionHost);
        }

        Assert.Equal(new TextCounts(91446, 779585, 867789, 3243), counts);
    }
}
