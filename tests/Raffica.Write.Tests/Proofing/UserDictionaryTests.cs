using Raffica.Write.Proofing;
using Xunit;

namespace Raffica.Write.Tests.Proofing;

public sealed class UserDictionaryTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "raffica-userdict-" + Guid.NewGuid().ToString("N"));

    public UserDictionaryTests() => Directory.CreateDirectory(_folder);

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

    private string File1 => Path.Combine(_folder, "user.dic");

    [Fact]
    public void NothingIsReadBeforeTheFirstUse()
    {
        var user = new UserDictionary(File1);
        Assert.False(user.IsLoaded);
        Assert.Equal(0, user.Generation);
        Assert.True(user.Contains("x") == false);
        Assert.True(user.IsLoaded);
    }

    [Fact]
    public void AnAddedWordSurvivesARestartAndMatchesCapitalized()
    {
        var user = new UserDictionary(File1);
        Assert.True(user.Add("raffica"));
        Assert.True(user.Add("Zürich"));
        Assert.Equal(2, user.Generation);
        Assert.True(user.Add("raffica")); // already there: no change
        Assert.Equal(2, user.Generation);

        var again = new UserDictionary(File1);
        Assert.True(again.Contains("raffica"));
        Assert.True(again.Contains("Raffica"));
        Assert.True(again.Contains("Zürich"));
        Assert.False(again.Contains("zürich")); // a capitalized entry does not match a lower-case word
        Assert.False(again.Contains("other"));
        Assert.Equal(["raffica", "Zürich"], File.ReadAllLines(File1));
        Assert.False(File.ReadAllBytes(File1).AsSpan().StartsWith(new byte[] { 0xEF, 0xBB, 0xBF }));
        Assert.Equal([File1], Directory.GetFiles(_folder));
    }

    [Fact]
    public void AFileThatCannotBeWrittenKeepsTheWordAndGivesOneNote()
    {
        var path = Path.Combine(_folder, "isadirectory");
        Directory.CreateDirectory(path);
        var user = new UserDictionary(path);
        Assert.False(user.Add("hello"));
        Assert.True(user.Contains("hello"));
        Assert.True(user.TryTakeNote());
        Assert.False(user.TryTakeNote());
    }

    [Fact]
    public void WordsThatAreNotWordsAreRefused()
    {
        var user = new UserDictionary(File1);
        Assert.False(user.Add(string.Empty));
        Assert.False(user.Add("   "));
        Assert.False(user.Add(new string('a', UserDictionary.MaxWordLength + 1)));
        Assert.False(user.Add("a\nb"));
        Assert.False(user.Add("a\uD800"));
        Assert.False(user.Add("\uDC00a"));
        Assert.False(user.Add("a b"));
        Assert.False(user.Add("a\tb"));
        Assert.False(user.Add("a\u00A0b"));
        Assert.False(user.Add("a\uFEFFb"));
        Assert.False(user.Add("a\u2028b"));
        Assert.False(File.Exists(File1)); // a refused word writes nothing
        Assert.False(user.TryTakeNote());
        Assert.Equal(0, user.Generation);
        Assert.True(user.Add("\U0001F600ok"));
        Assert.True(user.Add(new string('a', UserDictionary.MaxWordLength)));
    }

    [Fact]
    public void ABrokenFileGivesAnEmptyOrPartialListAndNeverThrows()
    {
        // Invalid UTF-8, a lone surrogate encoded the way CESU does, an over-long line, and good lines around them.
        var bytes = new List<byte>();
        bytes.AddRange([0xEF, 0xBB, 0xBF]);
        bytes.AddRange("good\n"u8.ToArray());
        bytes.AddRange([0xFF, 0xFE, 0x41, (byte)'\n']);
        bytes.AddRange([0xED, 0xA0, 0x80, (byte)'\n']);
        bytes.AddRange(new string('x', 500).Select(c => (byte)c));
        bytes.Add((byte)'\n');
        bytes.AddRange("also\r\nlast"u8.ToArray());
        File.WriteAllBytes(File1, [.. bytes]);
        var user = new UserDictionary(File1);
        Assert.True(user.Contains("good"));
        Assert.True(user.Contains("also"));
        Assert.True(user.Contains("last"));
        Assert.False(user.Contains("A"));
        Assert.False(user.Contains(new string('x', 500)));
    }

    [Fact]
    public void AHugeFileIsReadOnlyUpToTheCapAndTheCountIsCapped()
    {
        using (var stream = new FileStream(File1, FileMode.Create))
        {
            var line = "word\n"u8.ToArray();
            for (long written = 0; written < 50L * 1024 * 1024; written += line.Length)
            {
                stream.Write(line);
            }
        }

        var user = new UserDictionary(File1);
        Assert.True(user.Contains("word"));
        Assert.False(user.Contains("words"));

        // 100,000 distinct words in 1 MB: the list is full after them and refuses more.
        File.WriteAllLines(File1, Enumerable.Range(0, UserDictionary.MaxWords + 5).Select(i => "w" + i));
        var full = new UserDictionary(File1);
        Assert.True(full.Contains("w0"));
        Assert.True(full.Contains("w" + (UserDictionary.MaxWords - 1)));
        Assert.False(full.Contains("w" + UserDictionary.MaxWords));
        Assert.False(full.Add("brandnew"));
        Assert.False(full.TryTakeNote());
    }

    [Fact]
    public void AnUnreadableOrMissingFileIsAnEmptyList()
    {
        Assert.False(new UserDictionary(Path.Combine(_folder, "missing", "user.dic")).Contains("a"));
        Directory.CreateDirectory(Path.Combine(_folder, "dir"));
        Assert.False(new UserDictionary(Path.Combine(_folder, "dir")).Contains("a"));
        using var locked = new FileStream(File1, FileMode.Create, FileAccess.Write, FileShare.None);
        Assert.False(new UserDictionary(File1).Contains("a"));
    }

    [Fact]
    public void AFileThatWasLockedWhenFirstReadIsNeverReplacedByTheWordsInMemory()
    {
        File.WriteAllLines(File1, ["alpha", "beta", "gamma"]);
        var before = File.ReadAllBytes(File1);
        var user = new UserDictionary(File1);
        using (var locked = new FileStream(File1, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.False(user.Contains("alpha"));
            Assert.False(user.Add("delta")); // kept in memory, not written, the one note
            Assert.True(user.Contains("delta"));
            Assert.True(user.TryTakeNote());
        }

        // Unlocked, the file is still what it was: the failed read made no write.
        Assert.Equal(before, File.ReadAllBytes(File1));

        // A later Add reads the file again, so the words of the file and the ones added meanwhile are all kept and writing resumes.
        Assert.True(user.Add("epsilon"));
        Assert.False(user.TryTakeNote());
        Assert.Equal(["alpha", "beta", "gamma", "delta", "epsilon"], File.ReadAllLines(File1));
        Assert.True(user.Contains("alpha"));
    }

    [Fact]
    public void AFileInUtf16IsNeverReplacedByTheWordsInMemory()
    {
        File.WriteAllText(File1, "alpha\nbeta\n", System.Text.Encoding.Unicode);
        var before = File.ReadAllBytes(File1);
        var user = new UserDictionary(File1);

        Assert.False(user.Contains("alpha"));
        Assert.False(user.Add("delta"));
        Assert.True(user.Contains("delta"));
        Assert.True(user.TryTakeNote());
        Assert.Equal(before, File.ReadAllBytes(File1));

        // The same for a UTF-16 file with the other byte order and with no byte order mark at all.
        File.WriteAllText(File1, "alpha\nbeta\n", new System.Text.UnicodeEncoding(false, false));
        before = File.ReadAllBytes(File1);
        var noMark = new UserDictionary(File1);
        Assert.False(noMark.Add("delta"));
        Assert.Equal(before, File.ReadAllBytes(File1));
    }

    [Fact]
    public void AFileOfOnlyUnusableLinesStaysTheOldBehaviourAndIsRewritten()
    {
        File.WriteAllText(File1, "two words\n" + new string('x', 500) + "\n");
        var user = new UserDictionary(File1);
        Assert.True(user.Add("fine"));
        Assert.Equal(["fine"], File.ReadAllLines(File1));
    }

    [Fact]
    public void AMissingFolderIsMadeOnTheFirstAdd()
    {
        var path = Path.Combine(_folder, "a", "b", "user.dic");
        Assert.True(new UserDictionary(path).Add("neu"));
        Assert.True(new UserDictionary(path).Contains("neu"));
    }
}
