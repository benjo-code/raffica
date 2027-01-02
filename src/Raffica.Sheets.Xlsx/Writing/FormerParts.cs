using Raffica.Sheets.Model;

namespace Raffica.Sheets.Xlsx.Writing;

/// <summary>A part that a save took out of the file.</summary>
/// <param name="Entry">The name of its entry.</param>
/// <param name="ContentType">What the package said of it.</param>
/// <param name="Content">What was in it.</param>
internal sealed record FormerPart(string Entry, string ContentType, KeptPart Content);

/// <summary>
/// The sheets that saves took out of the file, and the parts that went with them: pictures, charts, notes, tables, settings of a printer. The sheet of the model comes
/// back with an undo, and the next save then needs what the model does not hold. Nothing in it ever changes.
/// </summary>
internal sealed class FormerParts
{
    private readonly Dictionary<string, FormerPart> _parts = new(StringComparer.OrdinalIgnoreCase);

    public FormerParts(IReadOnlyDictionary<SheetId, SheetPart> sheets, IEnumerable<FormerPart> parts)
    {
        Sheets = sheets;
        foreach (var part in parts)
        {
            _parts[Uri.UnescapeDataString(part.Entry)] = part;
        }
    }

    public static FormerParts None { get; } = new(new Dictionary<SheetId, SheetPart>(), []);

    /// <summary>What the file said of each of the sheets.</summary>
    public IReadOnlyDictionary<SheetId, SheetPart> Sheets { get; }

    public IReadOnlyCollection<FormerPart> Parts => _parts.Values;

    /// <summary>The part of a name, which can begin with a slash; null when no save took one of that name.</summary>
    public FormerPart? Find(string partName) => _parts.Count == 0 ? null : _parts.GetValueOrDefault(Uri.UnescapeDataString(partName.TrimStart('/')));
}
