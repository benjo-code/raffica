using System.Xml;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Xlsx.Writing;

/// <summary>
/// What earlier saves made of the parts that belong to cells. The next one begins with the parts as they were before any cell moved, and follows every shift since then:
/// the note of a deleted row is there again when the deletion is taken back, and nothing is moved twice.
/// </summary>
/// <param name="Shifts">Every shift since the file was opened that is in the file now.</param>
/// <param name="Originals">The parts that differ for that reason, as they were, by the names of their entries.</param>
internal sealed record ShiftedParts(IReadOnlyList<RecordedShift> Shifts, IReadOnlyDictionary<string, KeptPart> Originals)
{
    public static ShiftedParts None { get; } = new([], new Dictionary<string, KeptPart>());
}

/// <summary>A part that a save writes because cells moved.</summary>
/// <param name="Name">Its entry.</param>
/// <param name="Original">What it was before any of them did.</param>
/// <param name="Places">Knows its places. Null when the part becomes the original again.</param>
/// <param name="Items">What the original has with the places it gets now, null for one that goes.</param>
internal sealed record MovedPart(string Name, KeptPart Original, PartPlaces? Places, IReadOnlyList<PlacedItem?> Items)
{
    public void Write(Stream target)
    {
        using var original = Original.Open();
        if (Places is null)
        {
            original.CopyTo(target);
            return;
        }

        Places.Write(target, original, Items);
    }
}

/// <summary>
/// Finds the parts of a file that belong to cells, or read them, and what they are after the shifts: the notes and pictures of the sheets whose cells moved, and the
/// charts and shapes of every sheet, which can read any of them. The elements of a sheet itself have followed in the model already. Nothing is changed here, and what
/// cannot be followed, or read, refuses the save.
/// </summary>
internal sealed class SheetPatch
{
    // Controls, and programs of others that are bound to cells: in formats, or in places, that are not followed.
    private static readonly string[] s_refused = ["controlproperties", "activeX", "webextension"];

    private readonly SaveSource _source;
    private readonly EntryNames _names;
    private readonly ShiftedParts _before;
    private readonly CancellationToken _token;
    private readonly List<RecordedShift> _shifts = [];
    private readonly CellMoves _moves;
    private readonly Dictionary<string, KeptPart> _originals;

    private SheetPatch(SaveSource source, EntryNames names, ShiftedParts before, IReadOnlyList<RecordedShift> shifts, CancellationToken token)
    {
        (_source, _names, _before, _token) = (source, names, before, token);
        _originals = new Dictionary<string, KeptPart>(before.Originals, StringComparer.Ordinal);
        foreach (var shift in before.Shifts.Concat(shifts))
        {
            // One that was made and taken back, with a save between perhaps.
            if (_shifts.Count > 0 && ReferenceEquals(_shifts[^1].Edit, shift.Edit))
            {
                _shifts.RemoveAt(_shifts.Count - 1);
            }
            else
            {
                _shifts.Add(shift);
            }
        }

        _moves = new CellMoves(_shifts, token);
    }

    private enum PartKind
    {
        Drawing,
        ChartShapes,
        Chart,
        Boxes,
        Comments,
        ThreadedComments,
    }

    /// <param name="source">The file as it is.</param>
    /// <param name="names">Its entries.</param>
    /// <param name="workbook">The workbook, with the shifts since the last save.</param>
    /// <param name="before">What that save left.</param>
    /// <param name="after">What this one leaves when it is done.</param>
    /// <param name="token">Asked while the parts are read.</param>
    /// <returns>The parts that are written.</returns>
    public static IReadOnlyList<MovedPart> Plan(SaveSource source, EntryNames names, Workbook workbook, ShiftedParts before, out ShiftedParts after, CancellationToken token)
    {
        after = before;
        if (workbook.Shifts.Count == 0)
        {
            return [];
        }

        try
        {
            var patch = new SheetPatch(source, names, before, workbook.Shifts, token);
            List<MovedPart> parts = [.. patch._shifts.Count == 0 ? patch.Restored() : patch.Followed(workbook)];
            after = new ShiftedParts(patch._shifts, patch._originals);
            return parts;
        }
        catch (Exception ex) when (ex is XlsxFormatException or XlsxLimitException or XmlException)
        {
            // Nobody can say what is in such a part. The exception is replaced, as it can hold content.
            throw Refused();
        }
    }

    private static XlsxSaveException Refused() => new(XlsxSaveProblem.CellsMoved);

    /// <summary>With no shift left, every part is what it was.</summary>
    private List<MovedPart> Restored()
    {
        List<MovedPart> parts = [.. _originals.Select(original => new MovedPart(original.Key, original.Value, null, []))];
        _originals.Clear();
        return parts;
    }

    private IEnumerable<MovedPart> Followed(Workbook workbook)
    {
        foreach (var (name, (part, kind, sheet)) in Find(workbook))
        {
            _token.ThrowIfCancellationRequested();
            if (Follow(name, part, kind, sheet) is { } moved)
            {
                yield return moved;
            }
        }
    }

    /// <summary>A part after the shifts, null when it is so already.</summary>
    private MovedPart? Follow(string name, Uri part, PartKind kind, int? sheet)
    {
        var map = kind switch
        {
            PartKind.Drawing => DrawingPatch.Drawing,
            PartKind.ChartShapes => DrawingPatch.ChartShapes,
            PartKind.Chart => ChartPatch.Chart,
            PartKind.Boxes => NotesPatch.Boxes,
            PartKind.Comments => NotesPatch.Comments,
            _ => NotesPatch.ThreadedComments,
        };
        var places = new PartPlaces(map, part.OriginalString, _source.Limits, _token);
        var present = places.Read(_source.Package.OpenPart(part));
        var original = _before.Originals.GetValueOrDefault(name);
        var items = original is null ? present : places.Read(original.Open());
        var now = kind switch
        {
            PartKind.Drawing or PartKind.ChartShapes => DrawingPatch.Follow(items, sheet, _moves),
            PartKind.Chart => ChartPatch.Follow(items, _moves),
            PartKind.Boxes when items.Exists(NotesPatch.HasLink) => null,
            PartKind.Boxes => sheet is { } index ? NotesPatch.FollowBoxes(items, index, _moves) : [.. items],
            _ => NotesPatch.Follow(items, sheet!.Value, _moves),
        } ?? throw Refused();

        // Compared as they are written: a note that goes is not there, and one that stays is the same.
        if (AreSame(present, now))
        {
            return null;
        }

        if (original is not null && AreSame(items, now))
        {
            _originals.Remove(name);
            return new MovedPart(name, original, null, []);
        }

        _originals[name] = original ??= KeptPart.Of(_source.Package.OpenPart(part));
        return new MovedPart(name, original, places, now);
    }

    private static bool AreSame(List<PlacedItem> items, List<PlacedItem?> others)
    {
        var i = 0;
        foreach (var other in others.OfType<PlacedItem>())
        {
            if (i == items.Count || !items[i].IsSame(other))
            {
                return false;
            }

            i++;
        }

        return i == items.Count;
    }

    /// <summary>The parts to look at, each once, by the names of their entries.</summary>
    private Dictionary<string, (Uri Part, PartKind Kind, int? Sheet)> Find(Workbook workbook)
    {
        var found = new Dictionary<string, (Uri Part, PartKind Kind, int? Sheet)>(StringComparer.Ordinal);
        foreach (var (part, type) in _source.Package.Parts())
        {
            if (s_refused.Any(word => type.Contains(word, StringComparison.OrdinalIgnoreCase)))
            {
                throw Refused();
            }

            PartKind? kind = type.EndsWith("officedocument.drawing+xml", StringComparison.OrdinalIgnoreCase) ? PartKind.Drawing
                : type.EndsWith(".chartshapes+xml", StringComparison.OrdinalIgnoreCase) ? PartKind.ChartShapes
                : type.EndsWith(".chart+xml", StringComparison.OrdinalIgnoreCase) || type.EndsWith(".chartex+xml", StringComparison.OrdinalIgnoreCase) ? PartKind.Chart
                : type.EndsWith(".vmlDrawing", StringComparison.OrdinalIgnoreCase) ? PartKind.Boxes
                : null;
            if (kind is { } known)
            {
                found[_names.Of(part)] = (part, known, null);
            }
        }

        var owners = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < _source.Package.Sheets.Count; i++)
        {
            _token.ThrowIfCancellationRequested();
            AddPartsOf(workbook.Sheets[i], found, owners);
        }

        return found;
    }

    private void AddPartsOf(Worksheet sheet, Dictionary<string, (Uri Part, PartKind Kind, int? Sheet)> found, Dictionary<string, int> owners)
    {
        var (index, own) = (sheet.Index, _source.Package.Sheets[sheet.Index].Part);
        var hasMoved = _moves.Sheets.Contains(index);
        HashSet<string>? ofPages = null;
        foreach (var (id, relationship) in _source.Package.Relationships(own))
        {
            PartKind? kind = FixedParts.KindOf(relationship) switch
            {
                "drawing" => PartKind.Drawing,
                "vmlDrawing" => PartKind.Boxes,
                "comments" => PartKind.Comments,
                "threadedComment" => PartKind.ThreadedComments,
                _ => null,
            };
            if (kind is not { } known || relationship.IsExternal)
            {
                continue;
            }

            var part = _source.Package.TargetOf(own, relationship);
            var name = _names.Of(part);

            // The pictures of headers and footers stand on no cell.
            var isOfPages = known == PartKind.Boxes && hasMoved && (ofPages ??= PagePictures(sheet)).Contains(id);
            if (!isOfPages && owners.TryGetValue(name, out var other) && other != index && (hasMoved || _moves.Sheets.Contains(other)))
            {
                throw Refused();
            }

            owners[name] = isOfPages ? owners.GetValueOrDefault(name, index) : index;
            if (hasMoved && !isOfPages)
            {
                found[name] = (part, known, index);
            }
            else if (known is PartKind.Drawing or PartKind.Boxes)
            {
                found.TryAdd(name, (part, known, null));
            }
        }
    }

    /// <summary>The relationships of a sheet to pictures of its headers and footers.</summary>
    private HashSet<string> PagePictures(Worksheet sheet)
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var element in sheet.Unknown.Elements.Where(element => element.LocalName == "legacyDrawingHF"))
        {
            if (Fragment.Parse(element.Xml, string.Empty, _source.Limits).Attribute(System.Xml.Linq.XName.Get("id", Names.Relationships)) is { } id)
            {
                ids.Add(id.Value);
            }
        }

        return ids;
    }
}
