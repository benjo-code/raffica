using System.Diagnostics.CodeAnalysis;
using System.Xml;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Xlsx.Writing;

/// <summary>
/// What earlier saves made of the parts that belong to cells. The next one begins with the parts as they were before any of it, and follows every change since then:
/// the note of a deleted row is there again when the deletion is taken back, and nothing is moved twice.
/// </summary>
/// <param name="Changes">Every shift, new name of a sheet and removed sheet since the file was opened that is in the file now.</param>
/// <param name="Parts">The parts that differ for that reason, by the names of their entries.</param>
internal sealed record ShiftedParts(IReadOnlyList<RecordedChange> Changes, IReadOnlyDictionary<string, ShiftedPart> Parts)
{
    public static ShiftedParts None { get; } = new([], new Dictionary<string, ShiftedPart>());
}

/// <summary>A part that is another one in the file now, because cells moved or a sheet has another name or is gone.</summary>
/// <param name="Original">What it was before any of that.</param>
/// <param name="Items">What it has now, null for what is gone.</param>
internal sealed record ShiftedPart(KeptPart Original, IReadOnlyList<PlacedItem?> Items);

/// <summary>A part that a save writes for such a reason.</summary>
/// <param name="Name">Its entry.</param>
/// <param name="Original">What it was before any of that.</param>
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
/// The parts of a file that belong to cells, or read them, and what they are after the changes: the notes and pictures of the sheets whose cells move, and the charts
/// and shapes of every sheet, which can read any of them and say the names of their sheets. The elements of a sheet itself follow in the model. Nothing is changed here. An
/// edit asks <see cref="ObstacleTo"/> before it moves cells, renames a sheet or deletes one, and a save writes what that found out, so that no edit is made that could not be
/// saved.
/// </summary>
/// <remarks>
/// The parts are read once, at the first such edit, and kept for as long as the file is open. Where everything is by now is kept for the last two states, so an edit follows
/// its own change alone, after an undo too. After several undos everything is followed again from the start, but nothing is read again.
/// </remarks>
internal sealed class MovingParts
{
    // Controls, and programs of others that are bound to cells: in formats, or in places, that are not followed.
    private static readonly string[] s_refused = ["controlproperties", "activeX", "webextension"];

    private static readonly State s_none = new([], 0, new Dictionary<Part, IReadOnlyList<MovingItem>>());

    // Null before the first change.
    private List<Part>? _parts;

    // What cannot follow any change, whatever it is.
    private MoveObstacle _fixed;

    // The relationships of a sheet to pictures of its headers and footers.
    private readonly Dictionary<SheetId, HashSet<string>> _ofPages = [];

    private State _former = s_none;
    private State _last = s_none;

    private enum PartKind
    {
        Drawing,
        ChartShapes,
        Chart,
        Boxes,
        Comments,
        ThreadedComments,
    }

    /// <summary>For tests: how many parts were read.</summary>
    public int Reads { get; private set; }

    /// <summary>One that has read no part yet, for another thread. It knows what the workbook says no more.</summary>
    public MovingParts ForCopy()
    {
        var copy = new MovingParts();
        foreach (var (sheet, ids) in _ofPages)
        {
            copy._ofPages.Add(sheet, ids);
        }

        return copy;
    }

    /// <summary>What would keep a save from writing the file after one more change, <see cref="MoveObstacle.None"/> when nothing does.</summary>
    /// <param name="source">The file as it is.</param>
    /// <param name="workbook">The workbook, with the changes since the last save.</param>
    /// <param name="before">What that save left.</param>
    /// <param name="change">The change, which is not made yet.</param>
    /// <exception cref="IOException">The file cannot be read.</exception>
    public MoveObstacle ObstacleTo(SaveSource source, Workbook workbook, ShiftedParts before, RecordedChange change) =>
        Follow(source, workbook, before, Joined(before.Changes, [.. workbook.Changes, change]), CancellationToken.None, out _);

    /// <param name="source">The file as it is.</param>
    /// <param name="names">Its entries.</param>
    /// <param name="isInNewFile">Whether an entry is in the file after the save. Nothing is written of one that went with its sheet; it is kept as it was last.</param>
    /// <param name="workbook">The workbook, with the changes since the last save.</param>
    /// <param name="before">What that save left.</param>
    /// <param name="after">What this one leaves when it is done.</param>
    /// <param name="token">Asked while the parts are read.</param>
    /// <returns>The parts that are written.</returns>
    /// <exception cref="XlsxSaveException">Something cannot follow. An edit has asked before, so this is only for changes that came in another way.</exception>
    public IReadOnlyList<MovedPart> Plan(SaveSource source, EntryNames names, Func<string, bool> isInNewFile, Workbook workbook, ShiftedParts before, out ShiftedParts after, CancellationToken token)
    {
        after = before;
        if (workbook.Changes.Count == 0)
        {
            return [];
        }

        var changes = Joined(before.Changes, workbook.Changes);
        if (Follow(source, workbook, before, changes, token, out var state) != MoveObstacle.None)
        {
            throw new XlsxSaveException(XlsxSaveProblem.CellsMoved);
        }

        var shifted = new Dictionary<string, ShiftedPart>(StringComparer.Ordinal);
        var moved = new List<MovedPart>();
        foreach (var part in _parts!)
        {
            token.ThrowIfCancellationRequested();
            var former = before.Parts.GetValueOrDefault(part.Name);
            if (!isInNewFile(part.Name))
            {
                if (former is not null)
                {
                    shifted.Add(part.Name, former);
                }

                continue;
            }

            if (!state.Moved.TryGetValue(part, out var items) || AreSame(part.Items!, items))
            {
                if (former is not null)
                {
                    moved.Add(new MovedPart(part.Name, former.Original, null, []));
                }

                continue;
            }

            List<PlacedItem?> now = [.. items.Select(item => item.Now)];
            if (former is not null && AreSame(former.Items, now))
            {
                shifted.Add(part.Name, former);
                continue;
            }

            var original = former?.Original ?? KeptPart.Of(OpenOriginal(part, source, before));
            shifted.Add(part.Name, new ShiftedPart(original, now));
            moved.Add(new MovedPart(part.Name, original, new PartPlaces(MapOf(part.Kind), names.Of(part.Uri), source.Limits, token), now));
        }

        after = new ShiftedParts(changes, shifted);
        return moved;
    }

    /// <summary>All changes since the file was opened, without those that were made and taken back, with a save between perhaps.</summary>
    private static List<RecordedChange> Joined(IReadOnlyList<RecordedChange> saved, IReadOnlyList<RecordedChange> since)
    {
        var all = new List<RecordedChange>(saved.Count + since.Count);
        foreach (var change in saved.Concat(since))
        {
            if (all.Count > 0 && ReferenceEquals(all[^1].Edit, change.Edit))
            {
                all.RemoveAt(all.Count - 1);
            }
            else
            {
                all.Add(change);
            }
        }

        return all;
    }

    private static bool AreSame(IReadOnlyList<MovingItem> originals, IReadOnlyList<MovingItem> items) =>
        originals.Zip(items).All(pair => ReferenceEquals(pair.First, pair.Second) || (pair.Second.Now is { } now && pair.First.Original.IsSame(now)));

    // What is gone is not written, so it is the same whether it was there before.
    private static bool AreSame(IReadOnlyList<PlacedItem?> before, IReadOnlyList<PlacedItem?> now) =>
        before.Zip(now).All(pair => pair.First is { } first ? pair.Second is { } second && first.IsSame(second) : pair.Second is null);

    private static PlaceMap MapOf(PartKind kind) => kind switch
    {
        PartKind.Drawing => DrawingPatch.Drawing,
        PartKind.ChartShapes => DrawingPatch.ChartShapes,
        PartKind.Chart => ChartPatch.Chart,
        PartKind.Boxes => NotesPatch.Boxes,
        PartKind.Comments => NotesPatch.Comments,
        _ => NotesPatch.ThreadedComments,
    };

    // What the user sees of a part.
    private static MoveObstacle ObstacleOf(PartKind kind) => kind switch
    {
        PartKind.Drawing => MoveObstacle.Picture,
        PartKind.Chart or PartKind.ChartShapes => MoveObstacle.Chart,
        _ => MoveObstacle.Notes,
    };

    /// <summary>Finds where everything is after the changes, or what cannot follow them.</summary>
    private MoveObstacle Follow(SaveSource source, Workbook workbook, ShiftedParts before, List<RecordedChange> changes, CancellationToken token, out State state)
    {
        try
        {
            if (_parts is null)
            {
                // With one of these nothing else has to be looked at.
                _fixed = source.Parts().Any(part => s_refused.Any(word => part.ContentType.Contains(word, StringComparison.OrdinalIgnoreCase))) ? MoveObstacle.Controls : MoveObstacle.None;
                _parts = _fixed == MoveObstacle.None ? Find(source) : [];
            }
        }
        catch (Exception ex) when (IsUnreadable(ex))
        {
            (_parts, _fixed) = ([], MoveObstacle.Other);
        }

        state = _last.IsPartOf(changes) ? _last : _former.IsPartOf(changes) ? _former : s_none;
        if (_fixed != MoveObstacle.None && changes.Count > 0)
        {
            return _fixed;
        }

        while (state.Count < changes.Count)
        {
            if (Follow(source, workbook, before, state, changes, token, out var next) is var obstacle and not MoveObstacle.None)
            {
                return obstacle;
            }

            (_former, _last) = (state, next);
            state = next;
        }

        return MoveObstacle.None;
    }

    /// <summary>
    /// One more of the changes. It gives the same whenever it is followed: it has the names its sheets had, and the pictures of headers and footers are changed by no edit. So
    /// one of a sheet that was removed since is followed like any other. What stands on that sheet follows no more from its removal on: it is not in the file, and when the
    /// sheet comes back all later changes were taken back.
    /// </summary>
    private MoveObstacle Follow(SaveSource source, Workbook workbook, ShiftedParts before, State state, List<RecordedChange> changes, CancellationToken token, out State next)
    {
        next = state;
        var step = new CellStep(changes[state.Count]);
        HashSet<SheetId> removed = [.. changes.Take(state.Count + 1).OfType<RecordedRemoval>().Select(removal => removal.Sheet)];
        var moved = new Dictionary<Part, IReadOnlyList<MovingItem>>(state.Moved);
        foreach (var part in _parts!)
        {
            token.ThrowIfCancellationRequested();
            var isGone = part.ShownOn is { } shownOn && shownOn.IsSubsetOf(removed);

            // A control is in the way wherever it is, so the boxes have to be known.
            if (isGone && part.Kind != PartKind.Boxes)
            {
                continue;
            }

            if (!TryOwner(part, step, id => OfPages(workbook, id, source.Limits), out var sheet))
            {
                return ObstacleOf(part.Kind);
            }

            // Notes read no cells.
            if (sheet is null && part.Kind is PartKind.Comments or PartKind.ThreadedComments)
            {
                continue;
            }

            if (Read(part, source, before, token) is var unreadable and not MoveObstacle.None)
            {
                return unreadable;
            }

            if (isGone)
            {
                continue;
            }

            if (!TryFollow(moved.GetValueOrDefault(part, part.Items!), step, sheet, part.Home, out var items, out var held))
            {
                return part.Kind == PartKind.Boxes ? NotesPatch.ObstacleOf(held.Original) : ObstacleOf(part.Kind);
            }

            if (!ReferenceEquals(items, part.Items))
            {
                moved[part] = items;
            }
        }

        next = new State(changes, state.Count + 1, moved);
        return MoveObstacle.None;
    }

    private static bool TryFollow(IReadOnlyList<MovingItem> items, CellStep step, SheetId? sheet, SheetId? home, out IReadOnlyList<MovingItem> after, [NotNullWhen(false)] out MovingItem? held)
    {
        (after, held) = (items, null);
        MovingItem[]? changed = null;
        for (var i = 0; i < items.Count; i++)
        {
            if (items[i].Follow(step, sheet, home) is not { } now)
            {
                held = items[i];
                return false;
            }

            if (!ReferenceEquals(now, items[i]))
            {
                changed ??= [.. items];
                changed[i] = now;
            }
        }

        after = changed ?? items;
        return true;
    }

    /// <summary>The sheet with cells that move and that the part stands on, null when there is none. False when the part stands on another one too.</summary>
    private static bool TryOwner(Part part, CellStep step, Func<SheetId, HashSet<string>> ofPages, out SheetId? sheet)
    {
        sheet = null;
        foreach (var moving in step.Sheets)
        {
            foreach (var (owner, id) in part.Owners)
            {
                // The pictures of headers and footers stand on no cell.
                if (owner == moving && !(part.Kind == PartKind.Boxes && ofPages(moving).Contains(id)))
                {
                    sheet = moving;
                    break;
                }
            }
        }

        return sheet is null || part.Home is not null;
    }

    /// <summary>
    /// The relationships of a sheet to the pictures of its headers and footers. The sheet is loaded when its cells move, and an edit asks before it moves them, so they are
    /// known of a sheet that is removed later. A copy, which has no such sheet, begins with what is known (<see cref="ForCopy"/>).
    /// </summary>
    private HashSet<string> OfPages(Workbook workbook, SheetId id, XlsxLimits limits)
    {
        if (_ofPages.TryGetValue(id, out var ids))
        {
            return ids;
        }

        ids = new HashSet<string>(StringComparer.Ordinal);
        if (!workbook.TrySheet(id, out var sheet))
        {
            return ids;
        }

        _ofPages[id] = ids;
        try
        {
            foreach (var element in sheet.Unknown.Elements.Where(element => element.LocalName == "legacyDrawingHF"))
            {
                if (Fragment.Parse(element.Xml, string.Empty, limits).Attribute(System.Xml.Linq.XName.Get("id", Names.Relationships)) is { } relationship)
                {
                    ids.Add(relationship.Value);
                }
            }
        }
        catch (Exception ex) when (IsUnreadable(ex))
        {
            // Then they are looked at as the boxes of notes, and refused when they are none.
        }

        return ids;
    }

    /// <summary>
    /// A part as it was before the first change. In the file it is another one once a save has moved something of it: every change is followed from the start, so what is
    /// read there would be moved twice. A part no save has moved is in the file as it was.
    /// </summary>
    private static Stream OpenOriginal(Part part, SaveSource source, ShiftedParts before) =>
        before.Parts.TryGetValue(part.Name, out var shifted) ? shifted.Original.Open() : source.OpenPart(part.Uri);

    /// <summary>
    /// Reads the items of a part that was not looked at yet. That can be after a save: a copy begins with nothing read, whatever was saved before it. Says what it is
    /// when nobody can say what is in it.
    /// </summary>
    private MoveObstacle Read(Part part, SaveSource source, ShiftedParts before, CancellationToken token)
    {
        if (part.Items is null && part.Obstacle == MoveObstacle.None)
        {
            try
            {
                Reads++;
                using var content = OpenOriginal(part, source, before);
                var items = new PartPlaces(MapOf(part.Kind), part.Uri.OriginalString, source.Limits, token).Read(content);
                part.Obstacle = part.Kind == PartKind.Boxes && items.Exists(NotesPatch.HasLink) ? MoveObstacle.Controls : MoveObstacle.None;
                part.Items = items.ConvertAll<MovingItem>(part.Kind switch
                {
                    PartKind.Drawing or PartKind.ChartShapes => DrawingPatch.Begin,
                    PartKind.Chart => ChartPatch.Begin,
                    PartKind.Boxes => NotesPatch.BeginBox,
                    _ => NotesPatch.Begin,
                });
            }
            catch (Exception ex) when (IsUnreadable(ex))
            {
                part.Obstacle = ObstacleOf(part.Kind);
            }
        }

        return part.Obstacle;
    }

    // What is wrong with the file itself. That it cannot be read just now is an IOException.
    private static bool IsUnreadable(Exception ex) => ex is XlsxFormatException or XlsxLimitException or XmlException or InvalidDataException;

    /// <summary>The parts to look at, each once.</summary>
    private static List<Part> Find(SaveSource source)
    {
        var names = source.ReadNames();
        var found = new Dictionary<string, Part>(StringComparer.Ordinal);
        foreach (var (uri, type) in source.Parts())
        {
            PartKind? kind = type.EndsWith("officedocument.drawing+xml", StringComparison.OrdinalIgnoreCase) ? PartKind.Drawing
                : type.EndsWith(".chartshapes+xml", StringComparison.OrdinalIgnoreCase) ? PartKind.ChartShapes
                : type.EndsWith(".chart+xml", StringComparison.OrdinalIgnoreCase) || type.EndsWith(".chartex+xml", StringComparison.OrdinalIgnoreCase) ? PartKind.Chart
                : type.EndsWith(".vmlDrawing", StringComparison.OrdinalIgnoreCase) ? PartKind.Boxes
                : null;
            if (kind is { } known)
            {
                var name = names.Of(uri);
                found[name] = new Part(name, uri, known);
            }
        }

        foreach (var sheet in source.KnownSheets)
        {
            var own = source.Describe(sheet)!.Part;
            foreach (var (id, relationship) in source.Relationships(own))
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

                var uri = source.TargetOf(own, relationship);
                var name = names.Of(uri);
                if (!found.TryGetValue(name, out var part))
                {
                    found.Add(name, part = new Part(name, uri, known));
                }
                else if (part.Kind != known)
                {
                    throw new XlsxFormatException();
                }

                part.Home = part.Owners.Count == 0 || part.Home == sheet ? sheet : null;
                part.Owners.Add((sheet, id));
            }
        }

        foreach (var part in found.Values.Where(part => part.Owners.Count > 0))
        {
            part.ShownOn = [.. part.Owners.Select(owner => owner.Sheet)];
        }

        FindSheetsOfCharts(source, names, found);
        return [.. found.Values];
    }

    /// <summary>
    /// A chart stands on the sheets with the drawings that show it, and the shapes in it with the chart. When one of these parts does not say what it shows, every chart could
    /// be there too. Then a chart is followed as long as the file is open, and a reference without a sheet means nothing in its shapes.
    /// </summary>
    private static void FindSheetsOfCharts(SaveSource source, EntryNames names, Dictionary<string, Part> found)
    {
        var charts = found.Values.Where(part => part.Kind == PartKind.Chart).ToList();
        if (charts.Count > 0
            && TryHandOn(found.Values.Where(part => part.Kind == PartKind.Drawing), PartKind.Chart, "chart", "chartEx")
            && found.Values.Any(part => part.Kind == PartKind.ChartShapes)
            && TryHandOn(charts, PartKind.ChartShapes, "chartUserShapes"))
        {
            foreach (var shapes in found.Values.Where(part => part is { Kind: PartKind.ChartShapes, ShownOn.Count: 1 }))
            {
                shapes.Home = shapes.ShownOn!.Single();
            }
        }

        // False when one of the parts cannot say it. One that nobody knows the sheets of makes them unknown for what it shows.
        bool TryHandOn(IEnumerable<Part> from, PartKind to, params ReadOnlySpan<string> kinds)
        {
            var shown = new Dictionary<Part, HashSet<SheetId>?>();
            foreach (var part in from)
            {
                try
                {
                    foreach (var relationship in source.Relationships(part.Uri).Values)
                    {
                        if (relationship.IsExternal || !kinds.Contains(FixedParts.KindOf(relationship))
                            || !found.TryGetValue(names.Of(source.TargetOf(part.Uri, relationship)), out var target) || target.Kind != to)
                        {
                            continue;
                        }

                        shown.TryAdd(target, []);
                        if (part.ShownOn is null)
                        {
                            shown[target] = null;
                        }

                        shown[target]?.UnionWith(part.ShownOn!);
                    }
                }
                catch (Exception ex) when (IsUnreadable(ex))
                {
                    return false;
                }
            }

            foreach (var (part, sheets) in shown)
            {
                part.ShownOn = sheets;
            }

            return true;
        }
    }

    private sealed class Part(string name, Uri uri, PartKind kind)
    {
        public string Name => name;

        public Uri Uri => uri;

        public PartKind Kind => kind;

        /// <summary>The sheets it belongs to, with the relationship of each.</summary>
        public List<(SheetId Sheet, string Id)> Owners { get; } = [];

        /// <summary>The only sheet it belongs to, by itself or with its chart: null when there are several or none.</summary>
        public SheetId? Home { get; set; }

        /// <summary>All sheets it stands on, by itself or with its chart: null when that is not to be found out.</summary>
        public HashSet<SheetId>? ShownOn { get; set; }

        /// <summary>What was in it before the first change, null when it was not looked at yet.</summary>
        public IReadOnlyList<MovingItem>? Items { get; set; }

        /// <summary>What it is when it cannot follow anything, because nobody can say what is in it or it has a control.</summary>
        public MoveObstacle Obstacle { get; set; }
    }

    /// <summary>Where everything is after the first of some changes.</summary>
    /// <param name="Changes">The changes, of which there can be more.</param>
    /// <param name="Count">How many of them.</param>
    /// <param name="Moved">The parts in which something was moved.</param>
    private sealed record State(IReadOnlyList<RecordedChange> Changes, int Count, IReadOnlyDictionary<Part, IReadOnlyList<MovingItem>> Moved)
    {
        public bool IsPartOf(List<RecordedChange> changes)
        {
            for (var i = 0; i < Count; i++)
            {
                if (i == changes.Count || !ReferenceEquals(Changes[i], changes[i]))
                {
                    return false;
                }
            }

            return true;
        }
    }
}
