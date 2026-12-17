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

    private static TextCounts CountOf(string body)
    {
        var counts = default(TextCounts);
        foreach (var block in LayoutModel.Document(body).Body.Blocks)
        {
            counts += WordCount.OfBlock(block, (_, _) => ProjectionHost.Plain);
        }

        return counts;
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

    [Fact]
    public void AnEmptyParagraphCountsAsOne() => Assert.Equal(new TextCounts(2, 6, 7, 2), CountOf(P(R("one two")) + P(string.Empty)));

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

        // a b / inner table / empty / cell control / block control / x
        Assert.Equal(new TextCounts(9, 2 + 10 + 11 + 12 + 1, 3 + 11 + 12 + 13 + 1, 6), CountOf(table + control));
    }

    [Fact]
    public async Task TheThesisCountIsStable()
    {
        using var file = DocxFile.Open(Path.Combine(TestData.Root, "testdata", "write-corpus", "thesis", "thesis.docx"));
        var layout = DocumentLayout.Create(file.Model, PageTestKit.Fonts, new LayoutOptions(LayoutMode.Pages));
        await layout.LayOutRestAsync(null, TestContext.Current.CancellationToken);

        var counts = default(TextCounts);
        foreach (var block in file.Model.Body.Blocks)
        {
            counts += WordCount.OfBlock(block, layout.ProjectionHost);
        }

        Assert.Equal(new TextCounts(91451, 779682, 867886, 3271), counts);
    }
}
