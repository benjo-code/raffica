using System.Xml;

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

    // What a save cannot move yet.
    private static readonly HashSet<string> s_moving = new(StringComparer.Ordinal) { "drawing", "vmlDrawing", "comments", "threadedComment" };

    private HashSet<string>? _sources;

    // Something that could be about every sheet.
    private bool _isEverywhere;

    /// <summary>Whether a sheet has a part with fixed places, or gives a pivot table its data.</summary>
    public bool Has(SheetPart sheet)
    {
        try
        {
            if (_sources is null)
            {
                ReadWorkbook();
            }

            return _isEverywhere || _sources!.Contains(sheet.Name) || package.Relationships(sheet.Part).Values.Any(relationship => !s_known.Contains(KindOf(relationship)));
        }
        catch (Exception ex) when (ex is XlsxFormatException or XlsxLimitException or XmlException)
        {
            // It is no reason not to open the sheet.
            _sources ??= [];
            return true;
        }
    }

    /// <summary>
    /// Whether pictures, charts, notes or controls of the file would have to follow when cells of some sheets move. A chart can read any sheet, wherever it stands.
    /// </summary>
    public bool HasToMove(IEnumerable<Uri> sheets) =>
        package.HasContentType("drawing", "chart", "controlproperties") || sheets.Any(sheet => package.Relationships(sheet).Values.Any(relationship => s_moving.Contains(KindOf(relationship))));

    private static string KindOf(PartRelationship relationship) => relationship.Type[(relationship.Type.LastIndexOf('/') + 1)..];

    private void ReadWorkbook()
    {
        _isEverywhere = true;
        var sources = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var isEverywhere = false;
        foreach (var relationship in package.Relationships(package.Workbook).Values)
        {
            switch (KindOf(relationship))
            {
                // Cells that get their values from another program, and the history of a workbook that several people changed at once.
                case "volatileDependencies" or "revisionHeaders":
                    isEverywhere = true;
                    break;
                case "pivotCacheDefinition":
                    isEverywhere |= !TryReadSources(relationship, sources);
                    break;
                case "connections":
                    isEverywhere |= AsksCells(relationship);
                    break;
            }
        }

        (_sources, _isEverywhere) = (sources, isEverywhere);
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

            sources.Add(XmlText.Unescape(sheet));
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
