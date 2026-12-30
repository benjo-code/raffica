namespace Raffica.Sheets.Model;

/// <summary>A cell format by the indices of its parts. <paramref name="ParentId"/> is the format of its named style; <paramref name="Xml"/> is the entry as the file has it.</summary>
public sealed record CellFormat(int NumberFormatId, int FontId, int FillId, int BorderId, int ParentId, string Xml);

/// <summary>A font, fill, border or differential format as XML.</summary>
public sealed record StyleEntry(string Xml);

/// <summary>How far the lists of a <see cref="StyleTable"/> went at some time.</summary>
internal readonly record struct StyleMarks(int CellFormats, int Fonts, int Fills, int Borders, int NumberFormats, int NextNumberFormat, long Revision);

/// <summary>The formats of a workbook. Entries are only added: an index once given never changes its meaning.</summary>
public sealed class StyleTable : IChangeOwner
{
    /// <summary>The first number format id a file may give; the ids below are built in.</summary>
    private const int FirstCustomNumberFormat = 164;

    private readonly List<CellFormat> _cellFormats = [];
    private readonly List<StyleEntry> _fonts = [];
    private readonly List<StyleEntry> _fills = [];
    private readonly List<StyleEntry> _borders = [];
    private readonly List<StyleEntry> _differentials = [];
    private readonly Dictionary<int, string> _numberFormats = [];
    private readonly Dictionary<int, IReadOnlyList<RawAttr>> _numberFormatAttributes = [];
    private readonly Dictionary<string, int> _numberFormatIds = new(StringComparer.Ordinal);

    /// <summary>The ids that <see cref="AddNumberFormat"/> has given, in their order.</summary>
    private readonly List<int> _addedNumberFormats = [];
    private int _nextNumberFormat = FirstCustomNumberFormat;
    private long _cleanRevision;

    internal StyleTable() => Unknown = new UnknownContent(this);

    /// <summary>The formats a cell, row or column refers to by its style index.</summary>
    public IReadOnlyList<CellFormat> CellFormats => _cellFormats;

    public IReadOnlyList<StyleEntry> Fonts => _fonts;

    public IReadOnlyList<StyleEntry> Fills => _fills;

    public IReadOnlyList<StyleEntry> Borders => _borders;

    /// <summary>The formats a colour rule or a table refers to.</summary>
    public IReadOnlyList<StyleEntry> Differentials => _differentials;

    /// <summary>The format codes of the file by id. The built-in formats are not in it.</summary>
    public IReadOnlyDictionary<int, string> NumberFormats => _numberFormats;

    /// <summary>What a number format of the file has besides its id and code, for those that have something: Excel keeps a second code for newer versions there.</summary>
    public IReadOnlyDictionary<int, IReadOnlyList<RawAttr>> NumberFormatAttributes => _numberFormatAttributes;

    /// <summary>What else the styles of the file hold: named styles, table styles, colours.</summary>
    public UnknownContent Unknown { get; }

    /// <summary>Rises with every added entry.</summary>
    public long Revision { get; private set; }

    /// <summary>Whether something was added since the file was read or saved.</summary>
    public bool IsDirty => Revision != _cleanRevision;

    /// <summary>The id of a format code: that of an equal code, or a new one from 164 on.</summary>
    public int AddNumberFormat(string code)
    {
        ArgumentNullException.ThrowIfNull(code);
        if (_numberFormatIds.TryGetValue(code, out var id))
        {
            return id;
        }

        // The smallest free id, not one past the largest: a file may use any id.
        while (_numberFormats.ContainsKey(_nextNumberFormat))
        {
            _nextNumberFormat++;
        }

        FillNumberFormat(_nextNumberFormat, code);
        _addedNumberFormats.Add(_nextNumberFormat);
        Revision++;
        return _nextNumberFormat;
    }

    /// <summary>The id of a format code of the table, null when it has none.</summary>
    internal int? NumberFormatIdOf(string code) => _numberFormatIds.TryGetValue(code, out var id) ? id : null;

    /// <summary>Adds a cell format and gives its style index.</summary>
    public int AddCellFormat(CellFormat format)
    {
        ArgumentNullException.ThrowIfNull(format);
        _cellFormats.Add(format);
        Revision++;
        return _cellFormats.Count - 1;
    }

    public int AddFont(string xml) => AddEntry(_fonts, xml);

    public int AddFill(string xml) => AddEntry(_fills, xml);

    public int AddBorder(string xml) => AddEntry(_borders, xml);

    public int AddDifferential(string xml) => AddEntry(_differentials, xml);

    internal StyleMarks Mark() => new(_cellFormats.Count, _fonts.Count, _fills.Count, _borders.Count, _addedNumberFormats.Count, _nextNumberFormat, Revision);

    /// <summary>
    /// Takes everything out that an edit has added before it was refused, as if it had never been there: cell formats with their parts, and number formats. Nothing may use
    /// one of them.
    /// </summary>
    internal void Revert(StyleMarks marks)
    {
        _cellFormats.RemoveRange(marks.CellFormats, _cellFormats.Count - marks.CellFormats);
        _fonts.RemoveRange(marks.Fonts, _fonts.Count - marks.Fonts);
        _fills.RemoveRange(marks.Fills, _fills.Count - marks.Fills);
        _borders.RemoveRange(marks.Borders, _borders.Count - marks.Borders);
        foreach (var id in _addedNumberFormats.Skip(marks.NumberFormats))
        {
            _numberFormatIds.Remove(_numberFormats[id]);
            _numberFormats.Remove(id);
        }

        _addedNumberFormats.RemoveRange(marks.NumberFormats, _addedNumberFormats.Count - marks.NumberFormats);
        (_nextNumberFormat, Revision) = (marks.NextNumberFormat, marks.Revision);
    }

    void IChangeOwner.CheckCanChange()
    {
    }

    void IChangeOwner.RaiseChanged() => Revision++;

    // For the readers: the same without raising the revision.

    /// <summary>Takes over a number format of the file. The first one of an id counts.</summary>
    internal void FillNumberFormat(int id, string code, IReadOnlyList<RawAttr>? otherAttributes = null)
    {
        if (_numberFormats.TryAdd(id, code))
        {
            _numberFormatIds.TryAdd(code, id);
            if (otherAttributes is { Count: > 0 })
            {
                _numberFormatAttributes.Add(id, otherAttributes);
            }
        }
    }

    internal void FillCellFormat(CellFormat format) => _cellFormats.Add(format);

    internal void FillFont(string xml) => _fonts.Add(new StyleEntry(xml));

    internal void FillFill(string xml) => _fills.Add(new StyleEntry(xml));

    internal void FillBorder(string xml) => _borders.Add(new StyleEntry(xml));

    internal void FillDifferential(string xml) => _differentials.Add(new StyleEntry(xml));

    /// <summary>Replaces a cell format by the same one in the form a file has it in: no revision.</summary>
    internal void RefillCellFormat(int index, CellFormat format) => _cellFormats[index] = format;

    /// <summary>Replaces the entries of a list from <paramref name="first"/> on by the same ones in the form a file has them in: no revision.</summary>
    internal static void RefillEntries(IReadOnlyList<StyleEntry> list, int first, Func<string, string> convert)
    {
        var entries = (List<StyleEntry>)list;
        for (var i = first; i < entries.Count; i++)
        {
            entries[i] = new StyleEntry(convert(entries[i].Xml));
        }
    }

    internal void MarkClean() => _cleanRevision = Revision;

    /// <summary>The same table for a frozen workbook: lists of its own with the same entries, which never change.</summary>
    internal StyleTable Freeze()
    {
        var frozen = new StyleTable { _nextNumberFormat = _nextNumberFormat, _cleanRevision = _cleanRevision, Revision = Revision };
        frozen._cellFormats.AddRange(_cellFormats);
        frozen._fonts.AddRange(_fonts);
        frozen._fills.AddRange(_fills);
        frozen._borders.AddRange(_borders);
        frozen._differentials.AddRange(_differentials);
        frozen._addedNumberFormats.AddRange(_addedNumberFormats);
        CopyTo(_numberFormats, frozen._numberFormats);
        CopyTo(_numberFormatAttributes, frozen._numberFormatAttributes);
        CopyTo(_numberFormatIds, frozen._numberFormatIds);
        frozen.Unknown.FillFrom(Unknown);
        return frozen;

        static void CopyTo<TKey, TValue>(Dictionary<TKey, TValue> from, Dictionary<TKey, TValue> to)
            where TKey : notnull
        {
            to.EnsureCapacity(from.Count);
            foreach (var (key, value) in from)
            {
                to.Add(key, value);
            }
        }
    }

    private int AddEntry(List<StyleEntry> entries, string xml)
    {
        ArgumentNullException.ThrowIfNull(xml);
        entries.Add(new StyleEntry(xml));
        Revision++;
        return entries.Count - 1;
    }
}
