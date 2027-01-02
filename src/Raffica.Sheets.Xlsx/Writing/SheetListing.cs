using System.Globalization;
using System.IO.Packaging;
using System.Xml;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Xlsx.Writing;

/// <summary>
/// The sheets of the new file, and what becomes of the parts of the old one for that reason. A sheet that was there keeps its part, number and relationship, one that comes back
/// gets those it had, and a new one gets its own. With a removed sheet go the parts that nothing else leads to.
/// </summary>
internal sealed class SheetListing
{
    private readonly SaveSource _source;
    private readonly EntryNames _names;
    private readonly Dictionary<SheetId, SheetPart> _byId = [];
    private readonly HashSet<string> _removedSheets = new(StringComparer.Ordinal);

    /// <param name="source">The file as it is.</param>
    /// <param name="workbook">The workbook to save.</param>
    /// <param name="names">All entries of the file and those not to be given. Gets those of the new sheets.</param>
    public SheetListing(SaveSource source, Workbook workbook, EntryNames names)
    {
        (_source, _names) = (source, names);
        var restored = new List<SheetPart>();
        var added = new List<Worksheet>();
        foreach (var sheet in workbook.Sheets)
        {
            if (source.Describe(sheet.Id) is not { } part)
            {
                added.Add(sheet);
                continue;
            }

            part = part with { Name = sheet.Name, Visibility = sheet.Visibility };
            _byId.Add(sheet.Id, part);
            if (source.Find(sheet.Id) is null)
            {
                restored.Add(part);
            }
        }

        New = added;
        if (added.Count > 0)
        {
            AddNew(workbook);
        }

        Sheets = [.. workbook.Sheets.Select(sheet => _byId[sheet.Id])];
        IsChanged = Sheets.Count != source.Package.Sheets.Count || Sheets.Zip(source.Package.Sheets).Any(pair => pair.First != pair.Second);
        var removed = source.Sheets.Where(sheet => !_byId.ContainsKey(sheet)).Select(sheet => source.Find(sheet)!.Part).ToList();
        _removedSheets.UnionWith(removed.Select(names.Of));
        FindParts(removed, restored);
        AddedSheets = [.. restored, .. added.Select(sheet => _byId[sheet.Id])];
    }

    /// <summary>In the order of the workbook.</summary>
    public IReadOnlyList<SheetPart> Sheets { get; }

    /// <summary>Whether the list is another one than that of the file.</summary>
    public bool IsChanged { get; }

    /// <summary>The sheets that no file has had yet.</summary>
    public IReadOnlyList<Worksheet> New { get; }

    /// <summary>The sheets that the file does not have: those that come back and the new ones.</summary>
    public IReadOnlyList<SheetPart> AddedSheets { get; }

    /// <summary>The entries that go with the removed sheets.</summary>
    public HashSet<string> Removed { get; } = new(StringComparer.Ordinal);

    /// <summary>The parts that come back with a sheet, by the names of their entries.</summary>
    public Dictionary<string, FormerPart> Restored { get; } = new(StringComparer.Ordinal);

    public SheetPart Of(SheetId sheet) => _byId[sheet];

    /// <summary>Whether a relationship of the workbook leads to a sheet that is removed.</summary>
    public bool IsOfRemoved(PartRelationship relationship) =>
        _removedSheets.Count > 0 && !relationship.IsExternal && PackageIndex.PartNamed(_source.Package.Workbook, relationship) is { } part && _names.Find(part.OriginalString) is { } entry
            && _removedSheets.Contains(entry);

    /// <summary>What a later save has to know of the sheets that are not in the file after this one.</summary>
    /// <exception cref="InvalidDataException">A part cannot be read.</exception>
    public FormerParts KeepRemoved()
    {
        if (_removedSheets.Count == 0 && Restored.Count == 0)
        {
            return _source.Former;
        }

        var sheets = _source.Former.Sheets.Where(former => !_byId.ContainsKey(former.Key)).ToDictionary();
        foreach (var sheet in _source.Sheets.Where(sheet => !_byId.ContainsKey(sheet)))
        {
            sheets[sheet] = _source.Find(sheet)!;
        }

        var types = _source.Package.Parts().Select(part => (Entry: _names.Find(part.Part.OriginalString), part)).Where(each => each.Entry is not null && Removed.Contains(each.Entry));
        return new FormerParts(
            sheets,
            _source.Former.Parts.Where(part => !Restored.ContainsKey(part.Entry))
                .Concat(types.Select(each => new FormerPart(each.Entry!, each.part.ContentType, KeptPart.Of(_source.Package.OpenPart(each.part.Part))))));
    }

    private void AddNew(Workbook workbook)
    {
        var (main, entry) = (_source.Package.Workbook, _names.Of(_source.Package.Workbook));
        var (folder, entryFolder) = (main.OriginalString[..(main.OriginalString.LastIndexOf('/') + 1)], entry[..(entry.LastIndexOf('/') + 1)]);
        var ids = UsedRelationshipIds(_source);
        var numbers = _byId.Values.Concat(_source.Former.Sheets.Values).Concat(_source.Package.Sheets).Select(sheet => sheet.Number).ToHashSet();
        var (file, id) = (0, 0);
        foreach (var sheet in New)
        {
            string name;
            do
            {
                name = string.Create(CultureInfo.InvariantCulture, $"worksheets/sheet{++file}.xml");
            }
            while (_names.Find(folder + name) is not null || _names.Find($"{folder}worksheets/_rels/sheet{file.ToString(CultureInfo.InvariantCulture)}.xml.rels") is not null);

            while (!ids.Add("rId" + (++id).ToString(CultureInfo.InvariantCulture)))
            {
            }

            var number = _source.Numbers.Of(sheet.Id, numbers);
            numbers.Add(number);
            _names.Add(entryFolder + name);
            _byId.Add(sheet.Id, new SheetPart(sheet.Name, new Uri(folder + name, UriKind.Relative), sheet.Visibility, Names.WorksheetType)
            {
                Number = number,
                RelationshipId = "rId" + id.ToString(CultureInfo.InvariantCulture),
            });
        }
    }

    /// <summary>The ids that the workbook part gives its relationships, or gave to those of sheets that are not in the file any more.</summary>
    public static HashSet<string> UsedRelationshipIds(SaveSource source) =>
        source.Package.Relationships(source.Package.Workbook).Keys.Concat(source.Former.Sheets.Values.Select(sheet => sheet.RelationshipId)).ToHashSet(StringComparer.Ordinal);

    private void FindParts(List<Uri> removed, List<SheetPart> restored)
    {
        if (removed.Count == 0 && restored.Count == 0)
        {
            return;
        }

        Dictionary<string, Uri> parts = new(StringComparer.Ordinal);
        foreach (var (part, _) in _source.Parts())
        {
            if (!PackUriHelper.IsRelationshipPartUri(part) && _names.Find(part.OriginalString) is { } entry)
            {
                parts.TryAdd(entry, part);
            }
        }

        // What the sheets that come back lead to, and is not in the file.
        TryReach(restored.Select(sheet => sheet.Part), parts, out var back);
        foreach (var entry in back.Where(entry => !_source.Package.HasPart(parts[entry])))
        {
            Restored.Add(entry, _source.Former.Find(entry)!);
            if (RelationshipsOf(parts[entry]) is { } own && _source.Former.Find(own) is { } relationships)
            {
                Restored.Add(own, relationships);
            }
        }

        if (removed.Count == 0)
        {
            return;
        }

        TryReach(removed, parts, out var gone);

        // Everything that is not theirs stays, also what nothing leads to, and whatever that needs.
        var others = parts.Where(part => !gone.Contains(part.Key) && _source.Package.HasPart(part.Value)).Select(part => part.Value);
        var roots = _source.Package.Relationships(PackageIndex.Root).Values.Where(relationship => !relationship.IsExternal)
            .Select(relationship => PackageIndex.PartNamed(PackageIndex.Root, relationship)).OfType<Uri>();
        var isKnown = TryReach(roots.Concat(others).Concat(restored.Select(sheet => sheet.Part)), parts, out var kept);
        foreach (var entry in gone.Where(entry => _source.Package.HasPart(parts[entry]) && (isKnown ? !kept.Contains(entry) : _removedSheets.Contains(entry))))
        {
            Removed.Add(entry);
            if (RelationshipsOf(parts[entry]) is { } own)
            {
                Removed.Add(own);
            }
        }

        string? RelationshipsOf(Uri part) => _names.RelationshipsOf(part) is (var name, true) ? name : null;
    }

    /// <summary>
    /// The entries of some parts and of all that they lead to, without the way from the workbook to a removed sheet. False when one of them does not say what it leads to, so that
    /// there can be more.
    /// </summary>
    private bool TryReach(IEnumerable<Uri> from, Dictionary<string, Uri> parts, out HashSet<string> reached)
    {
        reached = new HashSet<string>(StringComparer.Ordinal);
        var isKnown = true;
        var open = new Stack<Uri>(from);
        while (open.TryPop(out var next))
        {
            if (_names.Find(next.OriginalString) is not { } entry || !parts.TryGetValue(entry, out var part) || !reached.Add(entry))
            {
                continue;
            }

            try
            {
                var isWorkbook = part == _source.Package.Workbook;
                foreach (var relationship in _source.Relationships(part).Values.Where(relationship => !relationship.IsExternal && !(isWorkbook && IsOfRemoved(relationship))))
                {
                    if (PackageIndex.PartNamed(part, relationship) is { } target)
                    {
                        open.Push(target);
                    }
                }
            }
            catch (Exception ex) when (ex is XlsxFormatException or XlsxLimitException or XmlException or InvalidDataException)
            {
                isKnown = false;
            }
        }

        return isKnown;
    }
}
