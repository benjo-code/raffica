using System.Xml;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Xlsx.Reading;

/// <summary>A table of a sheet with the relationship that leads to its part.</summary>
internal sealed record TablePart(int Id, string RelationshipId, Uri Part);

// The elements in front of and behind the rows.
internal sealed partial class SheetReader
{
    private readonly HashSet<string> _tableParts = new(StringComparer.OrdinalIgnoreCase);
    private IReadOnlyDictionary<string, PartRelationship>? _relationships;

    private IReadOnlyDictionary<string, PartRelationship> Relationships => _relationships ??= _package.Relationships(_part);

    private void ReadElement(XmlReader reader, bool isTail)
    {
        switch (reader.IsMain() ? reader.LocalName : string.Empty)
        {
            case "dimension":
                // Never believed, and computed again by a save.
                reader.Skip();
                break;
            case "sheetData" when isTail:
                throw XlsxFormatException.ForPart(_partName);
            case "sheetViews":
                _sheet.FillView(ViewReader.Read(_inner.Take(reader), _partName, _limits));
                break;
            case "cols":
                _lists.Read(reader, "col", ReadColumn);
                break;
            case "mergeCells":
                _lists.Read(reader, "mergeCell", ReadMerge);
                break;
            case "conditionalFormatting":
                ReadConditionalFormat(reader);
                break;
            case "dataValidations":
                _lists.Read(reader, "dataValidation", ReadValidation);
                break;
            case "hyperlinks":
                _lists.Read(reader, "hyperlink", ReadHyperlink);
                break;
            case "tableParts":
                _lists.Read(reader, "tablePart", ReadTable);
                break;
            default:
                _totals.AddItems(1, _partName);
                var name = reader.LocalName;
                _sheet.Unknown.Elements.Fill(new UnknownElement(name, _inner.Take(reader)));
                break;
        }
    }

    private void ReadColumn(XmlReader reader)
    {
        var attributes = new ElementAttributes(reader, _partName);
        var (min, max) = (attributes.TakeInt("min") ?? 0, attributes.TakeInt("max") ?? 0);
        if (max > CellRef.MaxColumns)
        {
            throw new XlsxLimitException(XlsxLimitKind.Column, _partName);
        }

        // Columns that do not overlap are never more than the sheet has.
        if (min < 1 || min > max || _sheet.Columns.Count == CellRef.MaxColumns)
        {
            throw XlsxFormatException.ForPart(_partName);
        }

        var style = attributes.TakeInt("style") ?? 0;
        CheckStyle(style);
        _sheet.Columns.Fill(new ColumnInfo(
            min - 1,
            max - 1,
            attributes.TakeDouble("width"),
            attributes.TakeBool("customWidth"),
            attributes.TakeBool("hidden"),
            style,
            attributes.Rest()));
        reader.Skip();
    }

    private void ReadMerge(XmlReader reader)
    {
        _sheet.Merges.Fill(new ElementAttributes(reader, _partName).TakeRange("ref"));
        reader.Skip();
    }

    private void ReadConditionalFormat(XmlReader reader)
    {
        var attributes = new ElementAttributes(reader, _partName);
        var ranges = Ranges(attributes);
        _totals.AddItems(1, _partName);
        var rules = new List<ConditionalRule>();
        var depth = reader.Depth;
        if (reader.Enter())
        {
            while (reader.NextChild(depth))
            {
                if (reader.IsMain("cfRule"))
                {
                    _totals.AddItems(1, _partName);
                    rules.Add(ReadRule(reader));
                }
                else
                {
                    _outer.Copy(reader);
                }
            }
        }

        _sheet.ConditionalFormats.Fill(new ConditionalFormat(ranges, rules) { OtherAttributes = attributes.Rest(), ChildXml = _outer.Take() });
    }

    private ConditionalRule ReadRule(XmlReader reader)
    {
        var attributes = new ElementAttributes(reader, _partName);
        var (formulas, childXml) = ReadFormulas(reader, "formula", null);
        return new ConditionalRule(
            attributes.Take("type") ?? string.Empty,
            ElementAttributes.Int(attributes.TakeRequired("priority"), _partName),
            attributes.TakeInt("dxfId"),
            attributes.TakeBool("stopIfTrue"),
            attributes.Take("operator"),
            [.. formulas.Select(f => f.Text)],
            attributes.Rest(),
            childXml);
    }

    private void ReadValidation(XmlReader reader)
    {
        var attributes = new ElementAttributes(reader, _partName);
        var (formulas, childXml) = ReadFormulas(reader, "formula1", "formula2");
        _sheet.Validations.Fill(new DataValidation(
            Ranges(attributes),
            attributes.Take("type") ?? "none",
            attributes.Take("operator"),
            formulas.LastOrDefault(f => f.Name == "formula1").Text,
            formulas.LastOrDefault(f => f.Name == "formula2").Text,
            attributes.Rest())
        {
            ChildXml = childXml,
        });
    }

    /// <summary>The formula children of the element the reader stands on, and the XML of its other children.</summary>
    private (List<(string Name, string Text)> Formulas, string? ChildXml) ReadFormulas(XmlReader reader, string name, string? otherName)
    {
        var formulas = new List<(string Name, string Text)>();
        var depth = reader.Depth;
        if (reader.Enter())
        {
            while (reader.NextChild(depth))
            {
                var child = reader.LocalName;
                if (reader.IsMain() && (child == name || child == otherName))
                {
                    _totals.AddItems(1, _partName);
                    formulas.Add((child, _text.ReadFormula(reader).ToString()));
                }
                else
                {
                    _inner.Copy(reader);
                }
            }
        }

        return (formulas, _inner.Take());
    }

    private IReadOnlyList<CellRange> Ranges(ElementAttributes attributes)
    {
        var ranges = attributes.TakeRanges("sqref");
        _totals.AddItems(ranges.Count - 1, _partName);
        return ranges;
    }

    private void ReadHyperlink(XmlReader reader)
    {
        var attributes = new ElementAttributes(reader, _partName);
        string? target = null;
        if (attributes.Take("id", Names.Relationships) is { } id)
        {
            if (Relationships.TryGetValue(id, out var relationship) && relationship.IsExternal)
            {
                target = relationship.Target;
            }
            else
            {
                attributes.PutBack(new RawAttr("r", "id", Names.Relationships, id));
            }
        }

        _sheet.Hyperlinks.Fill(new Hyperlink(attributes.TakeRange("ref"), target, attributes.TakeText("location"), attributes.TakeText("display"), attributes.TakeText("tooltip"))
        {
            OtherAttributes = attributes.Rest(),
        });
        reader.Skip();
    }

    private void ReadTable(XmlReader reader)
    {
        var id = new ElementAttributes(reader, _partName).TakeRequired("id", Names.Relationships);
        if (!Relationships.TryGetValue(id, out var relationship) || relationship.IsExternal)
        {
            throw XlsxFormatException.ForPart(_partName);
        }

        var part = _package.TargetOf(_part, relationship);
        if (!_tableParts.Add(part.OriginalString))
        {
            // Once per table: a large part named again and again would be read each time.
            throw XlsxFormatException.ForPart(_partName);
        }

        using (var table = _package.CreateReader(part, new NameTable()))
        {
            _sheet.Tables.Fill(TableReader.Read(table, part.OriginalString, _limits, _totals));
        }

        TableParts.Add(new TablePart(_sheet.Tables[^1].Id, id, part));
        reader.Skip();
    }
}
