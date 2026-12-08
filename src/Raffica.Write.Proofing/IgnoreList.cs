namespace Raffica.Write.Proofing;

/// <summary>The words the user chose to ignore for this session: case-insensitive, never written anywhere.</summary>
internal sealed class IgnoreList
{
    private readonly Lock _gate = new();
    private readonly HashSet<string> _words = new(StringComparer.OrdinalIgnoreCase);
    private int _generation;

    /// <summary>Rises whenever a word is added that was not there.</summary>
    public int Generation => Volatile.Read(ref _generation);

    public void Add(string word)
    {
        if (string.IsNullOrEmpty(word))
        {
            return;
        }

        lock (_gate)
        {
            if (_words.Add(word))
            {
                Interlocked.Increment(ref _generation);
            }
        }
    }

    public bool Contains(string word)
    {
        if (string.IsNullOrEmpty(word))
        {
            return false;
        }

        lock (_gate)
        {
            return _words.Contains(word);
        }
    }
}
