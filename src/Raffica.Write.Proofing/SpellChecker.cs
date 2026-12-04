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

    /// <summary>The time one suggestion call may take.</summary>
    public static readonly TimeSpan DefaultSuggestionTimeout = TimeSpan.FromMilliseconds(250);

    private readonly UserDictionary _user = user ?? throw new ArgumentNullException(nameof(user));
    private readonly IgnoreList _ignore = ignore ?? throw new ArgumentNullException(nameof(ignore));
    private readonly Lock _loadGate = new();
    private readonly WordList?[] _lists = new WordList?[3];
    private readonly bool[] _loadAttempted = new bool[3];
    private readonly TimeSpan _suggestionTimeout = DefaultSuggestionTimeout;
    private int _engineFailures;
    private int _loads;

    internal SpellChecker(UserDictionary user, IgnoreList ignore, TimeSpan suggestionTimeout)
        : this(user, ignore)
    {
        _suggestionTimeout = suggestionTimeout;
    }

    /// <summary>Rises when the user dictionary or the ignore list changes: a mark computed earlier may be stale.</summary>
    public int Generation => _user.Generation + _ignore.Generation;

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

    /// <summary>At most <paramref name="max"/> suggestions for a word that is wrong in <paramref name="id"/>; empty when the word is right, unknown to the engine, or <paramref name="token"/> is cancelled. The engine stops looking after the timeout and gives what it found.</summary>
    public IReadOnlyList<string> Suggest(string word, SpellDictionaryId id, int max, CancellationToken token)
    {
        if (max <= 0 || string.IsNullOrWhiteSpace(word) || word.Length > MaxWordLength || token.IsCancellationRequested)
        {
            return [];
        }

        var list = ListFor(id);
        if (list is null)
        {
            return [];
        }

        // The engine's own time limit returns what it has found; the hard stop (the token) is only a backstop for a call that does not look at the clock.
        using var hard = CancellationTokenSource.CreateLinkedTokenSource(token);
        hard.CancelAfter(_suggestionTimeout + _suggestionTimeout + TimeSpan.FromMilliseconds(50));
        try
        {
            var options = new QueryOptions { TimeLimitSuggestGlobal = _suggestionTimeout };
            var found = new List<string>(max);
            foreach (var s in list.Suggest(Normalize(word), options, hard.Token))
            {
                if (!string.IsNullOrEmpty(s) && !found.Contains(s, StringComparer.Ordinal))
                {
                    found.Add(s);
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

    /// <summary>The engine reads the typographic apostrophe as a letter that is not in its words; the dictionaries spell the apostrophe as U+0027.</summary>
    private static string Normalize(string word) => word.Contains('’', StringComparison.Ordinal) ? word.Replace('’', '\'') : word;

    private WordList? ListFor(SpellDictionaryId id)
    {
        var index = (int)id;
        if ((uint)index >= (uint)_lists.Length)
        {
            throw new ArgumentOutOfRangeException(nameof(id));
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
                _lists[index] = WordList.CreateFromStreams(dic, aff);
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
