using System.Globalization;
using Raffica.Write.Model;
using Raffica.Write.Proofing;
using Raffica.Write.Tests.Editing;
using Xunit;

namespace Raffica.Write.Tests.Proofing;

[Collection(WallClockGroup.Name)]
public sealed class ParagraphSpellingTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "raffica-spell-" + Guid.NewGuid().ToString("N"));

    public ParagraphSpellingTests() => Directory.CreateDirectory(_folder);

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

    private SpellChecker Make(UserDictionary? user = null, IgnoreList? ignore = null) =>
        new(user ?? new UserDictionary(Path.Combine(_folder, "user.dic")), ignore ?? new IgnoreList());

    [Fact]
    public void TheLanguageOfEachRunDecidesItsDictionary()
    {
        var british = WordTokenizerTests.R("colour color ");
        var german = WordTokenizerTests.R("Haus house ");
        var plain = WordTokenizerTests.R("color");
        var projection = WordTokenizerTests.Project(null, british, german, plain);
        var words = WordTokenizer.Words(projection, r => ReferenceEquals(r, british) ? "en-GB" : ReferenceEquals(r, german) ? "de-DE" : null, _ => false);
        var marks = ParagraphSpelling.Marks(words, Make(), CultureInfo.GetCultureInfo("en-US"));
        Assert.Equal(["color", "house"], marks.Select(m => projection.Text[m.Start..m.End]));
        Assert.Equal([SpellDictionaryId.EnglishGb, SpellDictionaryId.German], marks.Select(m => m.Dictionary));
    }

    [Fact]
    public void AWordInAnotherLanguageOrTheIgnoreListGetsNoMark()
    {
        var ignore = new IgnoreList();
        var projection = WordTokenizerTests.Project(null, WordTokenizerTests.R("xqzvw bonjour qwxzt"));
        var words = WordTokenizer.Words(projection, _ => null, _ => false);
        var checker = Make(ignore: ignore);
        Assert.Equal(3, ParagraphSpelling.Marks(words, checker, CultureInfo.GetCultureInfo("en-US")).Count);
        Assert.Empty(ParagraphSpelling.Marks(words, checker, CultureInfo.GetCultureInfo("fr-FR")));
        ignore.Add("xqzvw");
        var marks = ParagraphSpelling.Marks(words, checker, CultureInfo.GetCultureInfo("en-US"));
        Assert.DoesNotContain(marks, m => m.Start == 0);
        Assert.Equal(marks.OrderBy(m => m.Start), marks);
    }

    [Fact]
    public void HostileParagraphsAreNeverMarked()
    {
        var projection = WordTokenizerTests.Project(null, WordTokenizerTests.R(new string('q', 10_000) + " \uD83D\uDE00 \u05E9\u05DC\u05D5\u05DD a 12345"));
        var words = WordTokenizer.Words(projection, _ => null, _ => false);
        Assert.Empty(ParagraphSpelling.Marks(words, Make(), CultureInfo.GetCultureInfo("en-US")));
    }
}
