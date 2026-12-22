namespace Engine.CSharp.Store;

/// <summary>Shared strings: each distinct text once, cells hold its id.</summary>
public sealed class StringPool
{
    readonly Dictionary<string, int> _ids = new(StringComparer.Ordinal);
    readonly List<string> _strings = [];

    public int Count => _strings.Count;

    public int Intern(string s)
    {
        if (_ids.TryGetValue(s, out int id)) return id;
        id = _strings.Count;
        _strings.Add(s);
        _ids.Add(s, id);
        return id;
    }

    public string this[int id] => _strings[id];
}
