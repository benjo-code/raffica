using System.Diagnostics;
using Raffica.Write.Proofing;
using Raffica.Write.Tests.Editing;
using WeCantSpell.Hunspell;
using Xunit;

namespace Raffica.Write.Tests.Proofing;

/// <summary>Opens dictionaries, so it runs beside no class that asserts on the opened-streams probe (<see cref="WallClockGroup"/>).</summary>
[Collection(WallClockGroup.Name)]
public sealed class SpellCheckerTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "raffica-spell-" + Guid.NewGuid().ToString("N"));

    public SpellCheckerTests() => Directory.CreateDirectory(_folder);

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

    private SpellChecker Make(TimeSpan? timeout = null, UserDictionary? user = null, IgnoreList? ignore = null) =>
        new(user ?? new UserDictionary(Path.Combine(_folder, "user.dic")), ignore ?? new IgnoreList(), timeout ?? SpellChecker.DefaultSuggestionTimeout);

    [Fact]
    public void ConstructingLoadsNothing()
    {
        var before = SpellDictionaries.StreamsOpened;
        var user = new UserDictionary(Path.Combine(_folder, "user.dic"));
        var checker = Make(user: user);
        Assert.Equal(before, SpellDictionaries.StreamsOpened);
        Assert.Equal(0, checker.Loads);
        Assert.False(user.IsLoaded);
        Assert.True(checker.IsCorrect("color", SpellDictionaryId.EnglishUs));
        Assert.Equal(1, checker.Loads);
        Assert.True(checker.IsCorrect("color", SpellDictionaryId.EnglishUs));
        Assert.Equal(1, checker.Loads);
    }

    [Fact]
    public void AnEnglishWordIsRightInOneVarietyAndWrongInTheOther()
    {
        var c = Make();
        Assert.True(c.IsCorrect("color", SpellDictionaryId.EnglishUs));
        Assert.False(c.IsCorrect("colour", SpellDictionaryId.EnglishUs));
        Assert.True(c.IsCorrect("colour", SpellDictionaryId.EnglishGb));
        Assert.False(c.IsCorrect("color", SpellDictionaryId.EnglishGb));
        Assert.True(c.IsCorrect("honor", SpellDictionaryId.EnglishUs));
        Assert.False(c.IsCorrect("honour", SpellDictionaryId.EnglishUs));
        Assert.True(c.IsCorrect("honour", SpellDictionaryId.EnglishGb));
        Assert.False(c.IsCorrect("honor", SpellDictionaryId.EnglishGb));
    }

    [Fact]
    public void GermanWordsRightAndWrongWithTheExpectedSuggestion()
    {
        var c = Make();
        Assert.True(c.IsCorrect("Hauptstadt", SpellDictionaryId.German));
        Assert.False(c.IsCorrect("Hauptstat", SpellDictionaryId.German));
        Assert.Contains("Hauptstadt", c.Suggest("Hauptstat", SpellDictionaryId.German, 8, CancellationToken.None));
        Assert.True(c.IsCorrect("Bundesregierung", SpellDictionaryId.German));
        Assert.False(c.IsCorrect("Bundesregirung", SpellDictionaryId.German));
        Assert.Contains("Bundesregierung", c.Suggest("Bundesregirung", SpellDictionaryId.German, 8, CancellationToken.None));
        Assert.True(c.IsCorrect("Straße", SpellDictionaryId.German));
    }

    [Fact]
    public void ATypographicApostropheIsTheSameAsTheStraightOne()
    {
        var c = Make();
        Assert.True(c.IsCorrect("don't", SpellDictionaryId.EnglishUs));
        Assert.True(c.IsCorrect("don’t", SpellDictionaryId.EnglishUs));
        Assert.True(c.IsCorrect("don’t", SpellDictionaryId.EnglishGb));
        Assert.False(c.IsCorrect("dont’", SpellDictionaryId.EnglishUs));
    }

    [Fact]
    public void ASuggestionIsBoundedInTimeAndCount()
    {
        var c = Make();
        Assert.True(c.Suggest("recieve", SpellDictionaryId.EnglishUs, 3, CancellationToken.None).Count <= 3);
        Assert.Contains("receive", c.Suggest("recieve", SpellDictionaryId.EnglishUs, 10, CancellationToken.None));
        Assert.Empty(c.Suggest("recieve", SpellDictionaryId.EnglishUs, 0, CancellationToken.None));
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        Assert.Empty(c.Suggest("recieve", SpellDictionaryId.EnglishUs, 5, cancelled.Token));

        // A tiny timeout returns without throwing, quickly, with at most what was found.
        var tiny = Make(TimeSpan.FromMilliseconds(1));
        _ = tiny.IsCorrect("warmup", SpellDictionaryId.German); // load before the timed call
        var watch = Stopwatch.StartNew();
        var found = tiny.Suggest("Bundesregirungsverantwortung", SpellDictionaryId.German, 5, CancellationToken.None);
        watch.Stop();
        Assert.True(found.Count <= 5);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5), "a suggestion with a 1 ms limit took " + watch.Elapsed);
        Assert.Equal(0, tiny.EngineFailures);

        // A word over the length cap is not given to the engine.
        Assert.Empty(c.Suggest(new string('a', 101), SpellDictionaryId.EnglishUs, 5, CancellationToken.None));
        Assert.True(c.IsCorrect(new string('a', 101), SpellDictionaryId.EnglishUs));
        Assert.True(c.IsCorrect(string.Empty, SpellDictionaryId.EnglishUs));
        Assert.True(c.IsCorrect("   ", SpellDictionaryId.EnglishUs));
    }

    [Fact]
    public void AHugeOrNegativeMaxIsClampedAndNeverThrows()
    {
        var c = Make();
        var huge = c.Suggest("recieve", SpellDictionaryId.EnglishUs, int.MaxValue, CancellationToken.None);
        Assert.InRange(huge.Count, 1, SpellChecker.MaxSuggestions);
        Assert.Empty(c.Suggest("recieve", SpellDictionaryId.EnglishUs, 0, CancellationToken.None));
        Assert.Empty(c.Suggest("recieve", SpellDictionaryId.EnglishUs, -1, CancellationToken.None));
        Assert.Empty(c.Suggest("recieve", SpellDictionaryId.EnglishUs, int.MinValue, CancellationToken.None));
        Assert.Equal(0, c.EngineFailures);
    }

    [Fact]
    public void SuggestionsKeepTheTypographicApostropheOfTheInput()
    {
        var c = Make();
        var typographic = c.Suggest("dont’", SpellDictionaryId.EnglishUs, 10, CancellationToken.None);
        var straight = c.Suggest("don'tt", SpellDictionaryId.EnglishUs, 10, CancellationToken.None);
        var curly = c.Suggest("don’tt", SpellDictionaryId.EnglishUs, 10, CancellationToken.None);
        Assert.Contains(straight, s => s.Contains('\'', StringComparison.Ordinal));
        Assert.Contains(curly, s => s.Contains('’', StringComparison.Ordinal));
        Assert.DoesNotContain(curly, s => s.Contains('\'', StringComparison.Ordinal));
        Assert.DoesNotContain(typographic, s => s.Contains('\'', StringComparison.Ordinal));
        // A word without the typographic mark gets the engine's words unchanged.
        Assert.DoesNotContain(straight, s => s.Contains('’', StringComparison.Ordinal));
    }

    [Fact]
    public void AnEngineThatDoesNotLookAtTheClockIsStoppedAndGivesNothing()
    {
        QueryOptions? seen = null;
        var c = new SpellChecker(new UserDictionary(Path.Combine(_folder, "user.dic")), new IgnoreList(), TimeSpan.FromMilliseconds(20),
            (_, _, options, token) =>
            {
                seen = options;
                token.WaitHandle.WaitOne();
                token.ThrowIfCancellationRequested();
                return [];
            });
        var watch = Stopwatch.StartNew();
        var result = c.Suggest("recieve", SpellDictionaryId.EnglishUs, 5, CancellationToken.None);
        watch.Stop();
        Assert.Empty(result);
        Assert.NotNull(seen);
        Assert.Equal(TimeSpan.FromMilliseconds(20), seen.TimeLimitSuggestGlobal);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(10), "the hard stop did not end the call: " + watch.Elapsed);
        Assert.Equal(0, c.EngineFailures); // a stop is not a failure

        // The caller's token ends it too.
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(30));
        var slow = new SpellChecker(new UserDictionary(Path.Combine(_folder, "user.dic")), new IgnoreList(), TimeSpan.FromMinutes(5),
            (_, _, _, token) =>
            {
                token.WaitHandle.WaitOne();
                token.ThrowIfCancellationRequested();
                return [];
            });
        Assert.Empty(slow.Suggest("recieve", SpellDictionaryId.EnglishUs, 5, cts.Token));
    }

    [Fact]
    public void AnEngineThatFailsMidwayGivesNothingAndCountsTheFailure()
    {
        var c = new SpellChecker(new UserDictionary(Path.Combine(_folder, "user.dic")), new IgnoreList(), SpellChecker.DefaultSuggestionTimeout,
            (_, _, _, _) => throw new InvalidOperationException());
        Assert.Empty(c.Suggest("recieve", SpellDictionaryId.EnglishUs, 5, CancellationToken.None));
        Assert.Equal(1, c.EngineFailures);
    }

    [Fact]
    public void AddedWordsAreAcceptedInEveryLanguageAndSurviveRestart()
    {
        var path = Path.Combine(_folder, "user.dic");
        var user = new UserDictionary(path);
        var c = Make(user: user);
        Assert.False(c.IsCorrect("Raffica", SpellDictionaryId.EnglishUs));
        var generation = c.Generation;
        Assert.True(user.Add("Raffica"));
        Assert.True(c.Generation > generation);
        foreach (var id in new[] { SpellDictionaryId.EnglishUs, SpellDictionaryId.EnglishGb, SpellDictionaryId.German })
        {
            Assert.True(c.IsCorrect("Raffica", id));
        }

        var restarted = Make(user: new UserDictionary(path));
        foreach (var id in new[] { SpellDictionaryId.EnglishUs, SpellDictionaryId.EnglishGb, SpellDictionaryId.German })
        {
            Assert.True(restarted.IsCorrect("Raffica", id));
        }

        Assert.False(restarted.IsCorrect("Raffika", SpellDictionaryId.EnglishUs));
    }

    [Fact]
    public void ABrokenUserDictionaryNeverBreaksSpelling()
    {
        var cases = new Action<string>[]
        {
            p => Directory.CreateDirectory(p),
            p => File.WriteAllBytes(p, [0xFF, 0xFE, 0xFD, (byte)'\n', 0xC3]),
            p => File.WriteAllBytes(p, [0xED, 0xA0, 0x80, (byte)'\n', 0xED, 0xB0, 0x80]),
            p =>
            {
                using var s = new FileStream(p, FileMode.Create);
                var chunk = new byte[1024 * 1024];
                Array.Fill(chunk, (byte)'q');
                for (var i = 0; i < 50; i++)
                {
                    s.Write(chunk);
                }
            },
        };
        for (var i = 0; i < cases.Length; i++)
        {
            var path = Path.Combine(_folder, "broken" + i);
            cases[i](path);
            var c = Make(user: new UserDictionary(path));
            Assert.True(c.IsCorrect("color", SpellDictionaryId.EnglishUs));
            Assert.False(c.IsCorrect("colour", SpellDictionaryId.EnglishUs));
            Assert.False(c.IsCorrect("Hauptstat", SpellDictionaryId.German));
        }

        var missing = Make(user: new UserDictionary(Path.Combine(_folder, "nope", "user.dic")));
        Assert.False(missing.IsCorrect("colour", SpellDictionaryId.EnglishUs));
    }

    [Fact]
    public void IgnoreAllIsCaseInsensitiveAndSessionOnly()
    {
        var ignore = new IgnoreList();
        var c = Make(ignore: ignore);
        Assert.False(c.IsCorrect("Zorblax", SpellDictionaryId.EnglishUs));
        var generation = c.Generation;
        ignore.Add("zorblax");
        Assert.True(c.Generation > generation);
        Assert.True(c.IsCorrect("Zorblax", SpellDictionaryId.EnglishUs));
        Assert.True(c.IsCorrect("ZORBLAX", SpellDictionaryId.German));
        Assert.True(ignore.Contains("zOrBlAx"));
        var g = ignore.Generation;
        ignore.Add("ZORBLAX");
        Assert.Equal(g, ignore.Generation);

        // A new session has an empty list and nothing was written next to the user dictionary.
        Assert.False(Make().IsCorrect("Zorblax", SpellDictionaryId.EnglishUs));
        Assert.Empty(Directory.GetFiles(_folder));
    }

    [Fact]
    public async Task ConcurrentChecksAgree()
    {
        var c = Make();
        string[] words = ["color", "colour", "Hauptstat", "Hauptstadt", "don’t", "recieve", "receive"];
        var expected = words.Select(w => c.IsCorrect(w, SpellDictionaryId.EnglishUs)).ToArray();
        var fresh = Make(); // concurrent first use of every dictionary
        var tasks = Enumerable.Range(0, 8).Select(t => Task.Run(() =>
        {
            for (var i = 0; i < 200; i++)
            {
                for (var w = 0; w < words.Length; w++)
                {
                    Assert.Equal(expected[w], fresh.IsCorrect(words[w], SpellDictionaryId.EnglishUs));
                }

                if (i % 50 == 0)
                {
                    Assert.Contains("receive", fresh.Suggest("recieve", SpellDictionaryId.EnglishUs, 10, CancellationToken.None));
                    _ = fresh.IsCorrect("Hauptstat", SpellDictionaryId.German);
                    _ = fresh.IsCorrect("colour", SpellDictionaryId.EnglishGb);
                }
            }
        })).ToArray();
        await Task.WhenAll(tasks);
        Assert.Equal(3, fresh.Loads);
        Assert.Equal(0, fresh.EngineFailures);
    }
}
