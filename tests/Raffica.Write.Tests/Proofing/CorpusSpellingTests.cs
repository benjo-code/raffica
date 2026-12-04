using System.Globalization;
using System.Text;
using Raffica.TestSupport;
using Raffica.Write.Docx;
using Raffica.Write.Layout;
using Raffica.Write.Model;
using Raffica.Write.Proofing;
using Raffica.Write.Tests.Editing;
using Raffica.Write.Tests.Layout;
using Raffica.Write.Tests.Support;
using WriteCorpus;
using Xunit;

namespace Raffica.Write.Tests.Proofing;

/// <summary>
/// The tokenizer and the marks over the whole compatibility corpus: every body paragraph (tables and block content controls included) is projected with the host of a complete layout and the
/// language of the layout's effective format, exactly as the app's runner reads it, and every offset must lie in the projection's text.
/// </summary>
[Collection(WallClockGroup.Name)]
public sealed class CorpusSpellingTests(Xunit.ITestOutputHelper output) : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "raffica-spell-corpus-" + Guid.NewGuid().ToString("N"));

    private static readonly System.Xml.Linq.XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";

    private static string Root => Path.Combine(TestData.Root, "testdata", "write-corpus");

    public void Dispose()
    {
        try
        {
            Directory.Delete(_folder, true);
        }
        catch (IOException)
        {
        }
    }

    // What SpellWord.Text must be for a range of the projection: no format characters (soft hyphen, zero-width characters), the hyphens of the lookup are U+002D, the modifier apostrophe is U+0027, NFC.
    private static string Expected(string projected)
    {
        var builder = new StringBuilder();
        foreach (var rune in projected.EnumerateRunes())
        {
            if (Rune.GetUnicodeCategory(rune) == UnicodeCategory.Format)
            {
                continue;
            }

            builder.Append(rune.Value switch
            {
                0x2010 or 0x2011 => "-",
                0x02BC => "'",
                _ => rune.ToString(),
            });
        }

        return builder.ToString().Normalize(NormalizationForm.FormC);
    }

    private sealed class Census
    {
        public int Paragraphs;
        public int Words;
        public int Marks;
        public int GermanWords;
        public int GermanMarks;
        public int OtherLanguageWords;
    }

    private static async Task<Census> CheckFileAsync(string id, SpellChecker checker)
    {
        using var file = DocxFile.Open(Path.Combine(Root, id, id + ".docx"));
        var model = file.Model;
        var layout = DocumentLayout.Create(model, PageTestKit.Fonts, new LayoutOptions(LayoutMode.Pages));
        await layout.LayOutRestAsync(null, CancellationToken.None);
        Assert.True(layout.IsComplete, id);
        var format = new LayoutEffectiveFormat(model);
        var census = new Census();
        var ui = CultureInfo.GetCultureInfo("en-US");
        foreach (var paragraph in ModelWalk.Blocks(model.Body.Blocks).OfType<Paragraph>())
        {
            var host = layout.ProjectionHost(StoryRef.Body, paragraph);
            var projection = ParagraphProjection.Build(paragraph, host);
            var runs = format.RunsOf(StoryRef.Body, paragraph);
            var words = WordTokenizer.Words(projection, run => runs(run).Language, run => run.Properties.Get(W + "noProof") is not null);
            var marks = ParagraphSpelling.Marks(words, checker, ui);
            census.Paragraphs++;
            census.Words += words.Count;
            census.Marks += marks.Count;
            var text = projection.Text;
            var previousEnd = 0;
            foreach (var word in words)
            {
                var where = $"{id}: word at {word.Start}-{word.End} of a paragraph of {text.Length}";
                Assert.True(word.Start >= previousEnd && word.Start < word.End && word.End <= text.Length, where);
                previousEnd = word.End;
                Assert.False(char.IsLowSurrogate(text[word.Start]), where);
                Assert.False(word.End < text.Length && char.IsLowSurrogate(text[word.End]), where);
                Assert.Equal(Expected(text[word.Start..word.End]), word.Text);
                if (word.Language is { } language && language.StartsWith("de", StringComparison.OrdinalIgnoreCase))
                {
                    census.GermanWords++;
                    Assert.Equal(SpellDictionaryId.German, SpellLanguages.For(language, ui));
                }
                else if (word.Language is { Length: > 0 } other && !other.StartsWith("en", StringComparison.OrdinalIgnoreCase))
                {
                    census.OtherLanguageWords++;
                }
            }

            previousEnd = 0;
            foreach (var mark in marks)
            {
                var where = $"{id}: mark at {mark.Start}-{mark.End} of a paragraph of {text.Length}";
                Assert.True(mark.Start >= previousEnd && mark.Start < mark.End && mark.End <= text.Length, where);
                previousEnd = mark.End;
                Assert.False(char.IsLowSurrogate(text[mark.Start]), where);
                Assert.Contains(words, w => w.Start == mark.Start && w.End == mark.End);
                if (mark.Dictionary == SpellDictionaryId.German)
                {
                    census.GermanMarks++;
                }
            }
        }

        return census;
    }

    [Fact]
    public async Task EveryCorpusFileIsCheckedWithoutAnExceptionAndWithOffsetsInRange()
    {
        Directory.CreateDirectory(_folder);
        var checker = new SpellChecker(new UserDictionary(Path.Combine(_folder, "user.dic")), new IgnoreList());
        var total = new Census();
        var withText = 0;
        foreach (var entry in CorpusManifest.Load(Root).Files)
        {
            var census = await CheckFileAsync(entry.Id, checker);
            output.WriteLine($"{entry.Id}: {census.Paragraphs} paragraphs, {census.Words} words, {census.Marks} marks, {census.GermanWords} German words ({census.GermanMarks} marks), {census.OtherLanguageWords} words of other languages");
            total.Paragraphs += census.Paragraphs;
            total.Words += census.Words;
            total.Marks += census.Marks;
            total.GermanWords += census.GermanWords;
            total.GermanMarks += census.GermanMarks;
            if (census.Words > 0)
            {
                withText++;
            }
        }

        output.WriteLine($"total: {total.Paragraphs} paragraphs, {total.Words} words, {total.Marks} marks, {total.GermanWords} German words, {withText} files with words");
        Assert.True(total.Words > 1000, "a vacuous pass: " + total.Words);
        Assert.True(total.Marks > 0, "no mark in the whole corpus");
        Assert.True(withText >= 10, "too few files with words: " + withText);
    }

    [Fact]
    public async Task GermanTextOfACorpusFileGetsTheGermanDictionary()
    {
        // A paragraph of German text is checked with the German dictionary whatever the document's own language: "Straße" is right and "Strase" is not.
        Directory.CreateDirectory(_folder);
        var checker = new SpellChecker(new UserDictionary(Path.Combine(_folder, "user.dic")), new IgnoreList());
        var run = WordTokenizerTests.R("Straße Strase");
        var projection = WordTokenizerTests.Project(null, run);
        var words = WordTokenizer.Words(projection, _ => "de-DE", _ => false);
        var marks = ParagraphSpelling.Marks(words, checker, CultureInfo.GetCultureInfo("en-US"));
        Assert.Equal(["Strase"], marks.Select(m => projection.Text[m.Start..m.End]));
        Assert.Equal(SpellDictionaryId.German, marks[0].Dictionary);
        await Task.CompletedTask;
    }
}
