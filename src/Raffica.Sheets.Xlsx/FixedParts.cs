using System.Xml;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Xlsx;

/// <summary>
/// Finds what a file has with places on its sheets that no edit moves. Rows, columns and cells of such a sheet are neither inserted nor deleted, and a sheet gets no other
/// name and is not deleted when something says its name, because a file with old places in it would show wrong values without a word.
/// </summary>
internal sealed class FixedParts(PackageIndex package)
{
    private const string PivotTable = "pivotTable";

    // What hangs on a sheet and has no places, or places that the model or a save moves. By the last part of the type: newer ones have an address of their own.
    private static readonly HashSet<string> s_known = new(StringComparer.Ordinal)
    {
        "hyperlink", "table", "printerSettings", "image", "customProperty", "queryTable", "drawing", "vmlDrawing", "comments", "threadedComment",
    };

    private HashSet<string>? _sources;

    // Something that could be about every sheet.
    private MoveObstacle _everywhere;

    // Something that could say the name of any sheet.
    private MoveObstacle _names;

    /// <summary>What a sheet has with fixed places: a part, or cells that give a pivot table its data.</summary>
    public MoveObstacle On(SheetPart sheet)
    {
        try
        {
            if (_sources is null)
            {
                ReadWorkbook();
            }

            return _sources!.Contains(sheet.Name) ? MoveObstacle.PivotTable
                : package.Relationships(sheet.Part).Values.Select(KindOf).FirstOrDefault(kind => !s_known.Contains(kind)) is { } kind ? ObstacleOf(kind)
                : _everywhere;
        }
        catch (Exception ex) when (ex is XlsxFormatException or XlsxLimitException or XmlException)
        {
            // It is no reason not to open the sheet.
            _sources ??= [];
            return MoveObstacle.Other;
        }
    }

    /// <summary>What keeps a sheet from getting another name or being deleted: something that says its name, or nobody knows what it says.</summary>
    /// <param name="sheet">The sheet, null for one that is not in the file yet.</param>
    /// <param name="name">Its name, which can be another one in the file.</param>
    /// <param name="newName">The name it gets, null when it is deleted. What says that one reads nothing now, and would begin to read the sheet.</param>
    public MoveObstacle OnSheetChange(SheetPart? sheet, string name, string? newName)
    {
        try
        {
            if (_sources is null)
            {
                ReadWorkbook();
            }

            if (_sources!.Any(source => IsSame(source, name) || (newName is not null && IsSame(source, newName)))
                || (sheet is not null && package.Relationships(sheet.Part).Values.Any(relationship => KindOf(relationship) == PivotTable)))
            {
                return MoveObstacle.PivotTable;
            }

            // A pivot table of another sheet says only what it reads, and that was looked at.
            return package.Sheets.SelectMany(each => package.Relationships(each.Part).Values).Select(KindOf).FirstOrDefault(kind => kind != PivotTable && !s_known.Contains(kind)) is { } unknown
                ? ObstacleOf(unknown)
                : _everywhere != MoveObstacle.None ? _everywhere : _names;
        }
        catch (Exception ex) when (ex is XlsxFormatException or XlsxLimitException or XmlException)
        {
            _sources ??= [];
            return MoveObstacle.Other;
        }

        static bool IsSame(string one, string other) => string.Equals(one, other, StringComparison.OrdinalIgnoreCase) || ExcelCase.ForSearch(one) == ExcelCase.ForSearch(other);
    }

    /// <summary>What a relationship is about: the last part of its type.</summary>
    public static string KindOf(PartRelationship relationship) => relationship.Type[(relationship.Type.LastIndexOf('/') + 1)..];

    private static MoveObstacle ObstacleOf(string kind) => kind switch
    {
        PivotTable => MoveObstacle.PivotTable,
        "control" or "ctrlProp" or "oleObject" or "package" => MoveObstacle.Controls,
        _ => MoveObstacle.Other,
    };

    private void ReadWorkbook()
    {
        // As long as it is not read to its end, anything may be in it.
        _everywhere = MoveObstacle.Other;
        var sources = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var everywhere = MoveObstacle.None;
        foreach (var relationship in package.Relationships(package.Workbook).Values)
        {
            switch (KindOf(relationship))
            {
                // Cells that get their values from another program, and the history of a workbook that several people changed at once.
                case "volatileDependencies" or "revisionHeaders":
                case "connections" when Connects(relationship, "parameter", "cell"):
                    everywhere = MoveObstacle.Other;
                    break;
                case "connections" when Connects(relationship, "rangePr", "sourceName"):
                    _names = MoveObstacle.Other;
                    break;
                case "pivotCacheDefinition" when !TryReadSources(relationship, sources):
                    everywhere = everywhere == MoveObstacle.None ? MoveObstacle.PivotTable : everywhere;
                    break;
            }
        }

        (_sources, _everywhere) = (sources, everywhere);
    }

    /// <summary>The sheets a pivot table reads. False when one of its sources does not say where it is, as a name does not.</summary>
    private bool TryReadSources(PartRelationship relationship, HashSet<string> sources)
    {
        using var reader = package.CreateReader(package.TargetOf(package.Workbook, relationship), new NameTable());
        while (reader.Read() && !(reader.NodeType == XmlNodeType.EndElement && reader.LocalName == "cacheSource"))
        {
            if (reader.NodeType != XmlNodeType.Element || reader.LocalName is not ("worksheetSource" or "rangeSet") || reader.GetAttribute("id", Names.Relationships) is not null)
            {
                continue;
            }

            if (reader.GetAttribute("sheet") is not { } sheet)
            {
                return false;
            }

            sources.Add(EscapedText.Unescape(sheet));

            // A name that the sheet has can read any other.
            _names = _names == MoveObstacle.None && reader.GetAttribute("name") is not null ? MoveObstacle.PivotTable : _names;
        }

        return true;
    }

    /// <summary>Whether a connection has to do with cells: a query that takes a value from one, or the data model that reads a range.</summary>
    private bool Connects(PartRelationship relationship, string element, string attribute)
    {
        using var reader = package.CreateReader(package.TargetOf(package.Workbook, relationship), new NameTable());
        while (reader.Read())
        {
            if (reader.NodeType == XmlNodeType.Element && reader.LocalName == element && reader.GetAttribute(attribute) is not null)
            {
                return true;
            }
        }

        return false;
    }
}
