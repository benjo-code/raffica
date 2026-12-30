using System.Xml;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Xlsx;

/// <summary>
/// Finds what a file has with places on its sheets that no edit moves. Rows, columns and cells of such a sheet are neither inserted nor deleted, because a file with old
/// places in it would show wrong values without a word.
/// </summary>
internal sealed class FixedParts(PackageIndex package)
{
    // What hangs on a sheet and has no places, or places that the model or a save moves. By the last part of the type: newer ones have an address of their own.
    private static readonly HashSet<string> s_known = new(StringComparer.Ordinal)
    {
        "hyperlink", "table", "printerSettings", "image", "customProperty", "queryTable", "drawing", "vmlDrawing", "comments", "threadedComment",
    };

    private HashSet<string>? _sources;

    // Something that could be about every sheet.
    private MoveObstacle _everywhere;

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

    /// <summary>What a relationship is about: the last part of its type.</summary>
    public static string KindOf(PartRelationship relationship) => relationship.Type[(relationship.Type.LastIndexOf('/') + 1)..];

    private static MoveObstacle ObstacleOf(string kind) => kind switch
    {
        "pivotTable" => MoveObstacle.PivotTable,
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
                case "connections" when AsksCells(relationship):
                    everywhere = MoveObstacle.Other;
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
        }

        return true;
    }

    /// <summary>Whether a query takes a value from a cell.</summary>
    private bool AsksCells(PartRelationship relationship)
    {
        using var reader = package.CreateReader(package.TargetOf(package.Workbook, relationship), new NameTable());
        while (reader.Read())
        {
            if (reader.NodeType == XmlNodeType.Element && reader.LocalName == "parameter" && reader.GetAttribute("cell") is not null)
            {
                return true;
            }
        }

        return false;
    }
}
