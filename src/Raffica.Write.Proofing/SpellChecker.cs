using WeCantSpell.Hunspell;

namespace Raffica.Write.Proofing;

/// <summary>
/// Checks words against the shipped dictionaries, the user's own words and the session's ignore list. A dictionary is loaded on its first use
/// (under a lock, once) and a loaded one is only read, so <see cref="IsCorrect"/> and <see cref="Suggest"/> may run on any number of threads.
/// A failure inside the engine never reaches the caller: a word the engine could not judge counts as correct and a failed suggestion is empty
/// (<see cref="EngineFailures"/> counts both); no word, path or text goes into an exception.
/// </summary>
internal sealed class SpellChecker(UserDictionary user, IgnoreList ignore)
{
    /// <summary>A longer word is not a word (a URL, a pasted run); it counts as correct and is never given to the engine.</summary>
    public const int MaxWordLength = 100;

    /// <summary>The most suggestions one call returns, whatever the caller asks for.</summary>
    public const int MaxSuggestions = 100;

    private const char TypographicApostrophe = (char)0x2019;

    /// <summary>The time one suggestion call may take.</summary>
    public static readonly TimeSpan DefaultSuggestionTimeout = TimeSpan.FromMilliseconds(250);

    private readonly UserDictionary _user = user ?? throw new ArgumentNullException(nameof(user));
    private readonly IgnoreList _ignore = ignore ?? throw new ArgumentNullException(nameof(ignore));
    private readonly Lock _loadGate = new();
    private readonly WordList?[] _lists = new WordList?[3];
    private readonly bool[] _loadAttempted = new bool[3];
    private readonly TimeSpan _suggestionTimeout = DefaultSuggestionTimeout;
    private readonly Func<WordList, string, QueryOptions, CancellationToken, IEnumerable<string>> _engineSuggest = static (list, word, options, token) => list.Suggest(word, options, token);
    private int _engineFailures;
    private int _loads;

    internal SpellChecker(UserDictionary user, IgnoreList ignore, TimeSpan suggestionTimeout)
        : this(user, ignore)
    {
        _suggestionTimeout = suggestionTimeout;
    }

    /// <summary>Rises when the user dictionary or the ignore list changes: a mark computed earlier may be stale.</summary>
    public int Generation => _user.Generation + _ignore.Generation;

    /// <summary>Test seam: replaces the engine's suggestion call (list, normalized word, options, token).</summary>
    internal SpellChecker(UserDictionary user, IgnoreList ignore, TimeSpan suggestionTimeout, Func<WordList, string, QueryOptions, CancellationToken, IEnumerable<string>> engineSuggest)
        : this(user, ignore, suggestionTimeout)
    {
        _engineSuggest = engineSuggest;
    }

    /// <summary>Adds <paramref name="word"/> to the user's own words (see <see cref="UserDictionary.Add"/>); false when it was refused or could not be written (the word stays for this session then, <see cref="TryTakeUserDictionaryNote"/> says so once).</summary>
    public bool AddToUserDictionary(string word)
    {
        var saved = _user.Add(word);
        GenerationChanged?.Invoke();
        return saved;
    }

    /// <summary>Marks <paramref name="word"/> as right for the rest of the session (the ignore list is never written).</summary>
    public void IgnoreAll(string word)
    {
        _ignore.Add(word);
        GenerationChanged?.Invoke();
    }

    /// <summary>Raised on the calling thread after a word was added or ignored: whoever shows marks of this checker (every tab's spell check) checks again.</summary>
    public event Action? GenerationChanged;

    /// <summary>True once after the user dictionary could not be written.</summary>
    public bool TryTakeUserDictionaryNote() => _user.TryTakeNote();

    /// <summary>How many times the engine failed on a word or a dictionary could not be loaded (a probe for the tests).</summary>
    internal int EngineFailures => Volatile.Read(ref _engineFailures);

    /// <summary>How many dictionaries this checker has loaded (a probe for the tests: nothing is loaded before the first use).</summary>
    internal int Loads => Volatile.Read(ref _loads);

    /// <summary>Whether <paramref name="word"/> is right in the dictionary <paramref name="id"/>, the user's words or the ignore list.</summary>
    public bool IsCorrect(string word, SpellDictionaryId id)
    {
        if (string.IsNullOrWhiteSpace(word) || word.Length > MaxWordLength)
        {
            return true;
        }

        if (_ignore.Contains(word) || _user.Contains(word))
        {
            return true;
        }

        var list = ListFor(id);
        if (list is null)
        {
            return true;
        }

        try
        {
            return list.Check(Normalize(word));
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)
        {
            Interlocked.Increment(ref _engineFailures);
            return true;
        }
    }

    /// <summary>
    /// The engine's alternatives for <paramref name="word"/>, at most <paramref name="max"/> (and never more than <see cref="MaxSuggestions"/>; zero or less gives none).
    /// The method does not judge the word: for a correct word the engine still returns alternatives (case variants, similar words), so the caller asks
    /// <see cref="IsCorrect"/> first. The result is empty for a blank or over-long word, an unknown dictionary file, a cancelled <paramref name="token"/> and an engine failure.
    /// The engine stops looking after the timeout (250 ms) and gives what it found by then. A call that does not stop by itself is ended by a hard stop at twice
    /// the timeout plus 50 ms and then returns <b>nothing</b>, not the partial result (the engine yields its list only when it is done). When the word holds a
    /// typographic apostrophe (U+2019) the suggestions spell theirs the same way, so accepting one keeps the typing as the user made it.
    /// </summary>
    public IReadOnlyList<string> Suggest(string word, SpellDictionaryId id, int max, CancellationToken token)
    {
        if (max <= 0 || string.IsNullOrWhiteSpace(word) || word.Length > MaxWordLength || token.IsCancellationRequested)
        {
            return [];
        }

        max = Math.Min(max, MaxSuggestions);
        var list = ListFor(id);
        if (list is null)
        {
            return [];
        }

        using var hard = CancellationTokenSource.CreateLinkedTokenSource(token);
        hard.CancelAfter(_suggestionTimeout + _suggestionTimeout + TimeSpan.FromMilliseconds(50));
        try
        {
            var options = new QueryOptions { TimeLimitSuggestGlobal = _suggestionTimeout };
            var typographic = word.Contains(TypographicApostrophe, StringComparison.Ordinal);
            var found = new List<string>(Math.Min(max, 16));
            foreach (var s in _engineSuggest(list, Normalize(word), options, hard.Token))
            {
                if (string.IsNullOrEmpty(s))
                {
                    continue;
                }

                var shown = typographic ? s.Replace('\'', TypographicApostrophe) : s;
                if (!found.Contains(shown, StringComparer.Ordinal))
                {
                    found.Add(shown);
                    if (found.Count == max)
                    {
                        break;
                    }
                }
            }

            return found;
        }
        catch (OperationCanceledException)
        {
            return [];
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Interlocked.Increment(ref _engineFailures);
            return [];
        }
    }

    /// <summary>The dictionaries spell the apostrophe as U+0027; the engine happens to accept U+2019 for English (checked), but the one spelling is what the word lists hold, so the German and any later dictionary need no case of their own.</summary>
    private static string Normalize(string word) => word.Contains(TypographicApostrophe, StringComparison.Ordinal) ? word.Replace(TypographicApostrophe, '\'') : word;

    /// <summary>The loaded list or null. A loaded list is read without a lock; the load runs once under the gate and a failed load is remembered (counted in <see cref="EngineFailures"/>, never retried: the dictionaries are embedded, a second try would fail the same way).</summary>
    private WordList? ListFor(SpellDictionaryId id)
    {
        var index = (int)id;
        if ((uint)index >= (uint)_lists.Length)
        {
            throw new ArgumentOutOfRangeException(nameof(id));
        }

        var loaded = Volatile.Read(ref _lists[index]);
        if (loaded is not null)
        {
            return loaded;
        }

        lock (_loadGate)
        {
            if (_loadAttempted[index])
            {
                return _lists[index];
            }

            _loadAttempted[index] = true;
            try
            {
                using var dic = SpellDictionaries.OpenDic(id);
                using var aff = SpellDictionaries.OpenAff(id);
                Volatile.Write(ref _lists[index], WordList.CreateFromStreams(dic, aff));
                Interlocked.Increment(ref _loads);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                Interlocked.Increment(ref _engineFailures);
            }

            return _lists[index];
        }
    }
}
