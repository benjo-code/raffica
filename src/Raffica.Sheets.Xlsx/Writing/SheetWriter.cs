using Raffica.Sheets.Model;
using Raffica.Sheets.Xlsx.Reading;

namespace Raffica.Sheets.Xlsx.Writing;

/// <summary>Writes a worksheet part, straight to the stream. The constructor brings the sheet into the form of the file, so that a reader finds the same sheet again.</summary>
internal sealed partial class SheetWriter
{
    // Excel takes an empty tableParts element, and refuses the others when they are empty (probed 2026-12-23).
    private static readonly Dictionary<string, bool> s_lists = new() { ["tableParts"] = true };
    private static readonly string[] s_neverEmpty = ["cols", "mergeCells", "dataValidations", "hyperlinks"];

    private readonly Workbook _workbook;
    private readonly Worksheet _sheet;
    private readonly string _partName;
    private readonly XlsxLimits _limits;
    private readonly PlacedElements _elements;

    // The relationship of each hyperlink (null for one without) and of each table.
    private readonly IReadOnlyList<string?> _links;
    private readonly IReadOnlyList<string> _tables;

    public SheetWriter(Workbook workbook, Worksheet sheet, IReadOnlyList<string?> links, IReadOnlyList<string> tables, string partName, XlsxLimits limits)
    {
        (_workbook, _sheet, _links, _tables, _partName, _limits) = (workbook, sheet, links, tables, partName, limits);
        Tidy(sheet);
        sheet.FillView(ViewPatch.Apply(sheet.View, partName, limits));
        var lists = new Dictionary<string, bool>(s_lists);
        foreach (var name in s_neverEmpty)
        {
            lists[name] = name switch
            {
                "cols" => sheet.Columns.Count,
                "mergeCells" => sheet.Merges.Count,
                "dataValidations" => sheet.Validations.Count,
                _ => sheet.Hyperlinks.Count,
            } > 0;
        }

        _elements = new PlacedElements(sheet.Unknown, SchemaOrder.Worksheet, lists, partName, limits);
    }

    public void Write(Stream part, CancellationToken token)
    {
        using var writer = new PartWriter(part, "worksheet", _sheet.Unknown);
        _elements.Write(writer, (name, shell) => WriteKnown(writer, name, shell, token));
        writer.Finish();
    }

    /// <summary>What a file has no form for, or a second one, is made the same in the model; it means the same.</summary>
    private static void Tidy(Worksheet sheet)
    {
        foreach (var (row, info) in sheet.RowInfos.ToList())
        {
            var isStyled = info.Style is not null && info.OtherAttributes.Any(IsRawStyle);
            var tidy = isStyled ? info with { OtherAttributes = [.. info.OtherAttributes.Where(a => !IsRawStyle(a))] } : info;
            if (isStyled || tidy.IsDefault)
            {
                sheet.FillRow(row, tidy.IsDefault ? null : tidy);
            }
        }

        // After the rows, whose styles decide about blank cells.
        sheet.TidyCells();
        foreach (var (cell, extra) in sheet.ExtraItems.ToList())
        {
            var tidy = extra.RawValue is null ? extra with { RawType = null } : extra with { RawType = extra.RawType ?? "n" };
            if (tidy != extra || tidy == s_noExtra)
            {
                sheet.FillExtra(cell, tidy == s_noExtra ? null : tidy);
            }
        }

        if (!sheet.Columns.Zip(sheet.Columns.Skip(1)).All(pair => pair.First.Min <= pair.Second.Min))
        {
            sheet.Columns.Refill([.. sheet.Columns.OrderBy(c => c.Min)]);
        }

        // Excel refuses a group without a rule, and what has no ranges applies to nothing.
        if (sheet.ConditionalFormats.Any(f => f.Rules.Count == 0 || f.Ranges.Count == 0))
        {
            sheet.ConditionalFormats.Refill([.. sheet.ConditionalFormats.Where(f => f.Rules.Count > 0 && f.Ranges.Count > 0)]);
        }

        if (sheet.Validations.Any(v => v.Ranges.Count == 0))
        {
            sheet.Validations.Refill([.. sheet.Validations.Where(v => v.Ranges.Count > 0)]);
        }

        if (sheet.Hyperlinks.Any(h => h.Target is not null && h.OtherAttributes.Any(IsRelationship)))
        {
            sheet.Hyperlinks.Refill([.. sheet.Hyperlinks.Select(h => h.Target is null ? h : h with { OtherAttributes = [.. h.OtherAttributes.Where(a => !IsRelationship(a))] })]);
        }
    }

    private static bool IsRawStyle(RawAttr attribute) => attribute.Prefix.Length == 0 && attribute.LocalName is "s" or "customFormat";

    private static bool IsRelationship(RawAttr attribute) => attribute.LocalName == "id" && attribute.Namespace == Names.Relationships;

    private void WriteKnown(PartWriter writer, string name, UnknownElement? shell, CancellationToken token)
    {
        switch (name)
        {
            case "dimension":
                writer.Start(name);
                writer.Attribute("ref", UsedRange().ToString());
                writer.End();
                break;
            case "sheetViews":
                writer.Raw(_sheet.View.Xml);
                break;
            case "cols":
                ListWriter.Write(writer, name, shell, _sheet.Columns, column => WriteColumn(writer, column), _partName, _limits, hasCount: false);
                break;
            case "sheetData":
                writer.Start(name);
                WriteRows(writer, token);
                writer.End();
                break;
            case "mergeCells":
                ListWriter.Write(writer, name, shell, _sheet.Merges, range => WriteReference(writer, "mergeCell", range), _partName, _limits);
                break;
            case "conditionalFormatting":
                foreach (var format in _sheet.ConditionalFormats)
                {
                    WriteConditionalFormat(writer, format);
                }

                break;
            case "dataValidations":
                ListWriter.Write(writer, name, shell, _sheet.Validations, validation => WriteValidation(writer, validation), _partName, _limits);
                break;
            case "hyperlinks":
                var next = 0;
                ListWriter.Write(writer, name, shell, _sheet.Hyperlinks, link => WriteHyperlink(writer, link, _links[next++]), _partName, _limits, hasCount: false);
                break;
            case "tableParts":
                ListWriter.Write(writer, name, shell, _tables, id => WriteTablePart(writer, id), _partName, _limits);
                break;
        }
    }

    private CellRange UsedRange()
    {
        var used = _sheet.Cells.UsedRange();
        foreach (var cell in _sheet.ExtraItems.Keys)
        {
            var range = used ?? new CellRange(cell, cell);
            used = new CellRange(
                new CellRef(Math.Min(range.First.Row, cell.Row), Math.Min(range.First.Col, cell.Col)),
                new CellRef(Math.Max(range.Last.Row, cell.Row), Math.Max(range.Last.Col, cell.Col)));
        }

        return used ?? default;
    }

    private static void WriteColumn(PartWriter writer, ColumnInfo column)
    {
        writer.Start("col");
        writer.Attribute("min", column.Min + 1);
        writer.Attribute("max", column.Max + 1);
        writer.Attribute("width", column.Width);
        if (column.Style != 0)
        {
            writer.Attribute("style", column.Style);
        }

        writer.Flag("hidden", column.Hidden);
        writer.Flag("customWidth", column.CustomWidth);
        writer.Others(column.OtherAttributes);
        writer.End();
    }

    private static void WriteReference(PartWriter writer, string name, CellRange range)
    {
        writer.Start(name);
        writer.Attribute("ref", range.ToString());
        writer.End();
    }

    private static void WriteConditionalFormat(PartWriter writer, ConditionalFormat format)
    {
        writer.Start("conditionalFormatting");
        writer.Ranges("sqref", format.Ranges);
        writer.Others(format.OtherAttributes);
        foreach (var rule in format.Rules)
        {
            writer.Start("cfRule");
            writer.Attribute("type", rule.Type.Length == 0 ? null : rule.Type);
            if (rule.DxfId is { } dxf)
            {
                writer.Attribute("dxfId", dxf);
            }

            writer.Attribute("priority", rule.Priority);
            writer.Flag("stopIfTrue", rule.StopIfTrue);
            writer.Attribute("operator", rule.Operator);
            writer.Others(rule.OtherAttributes);
            foreach (var formula in rule.Formulas)
            {
                writer.Element("formula", formula);
            }

            writer.Raw(rule.ChildXml);
            writer.End();
        }

        writer.Raw(format.ChildXml);
        writer.End();
    }

    private static void WriteValidation(PartWriter writer, DataValidation validation)
    {
        writer.Start("dataValidation");
        writer.Attribute("type", validation.Type == "none" ? null : validation.Type);
        writer.Attribute("operator", validation.Operator);
        writer.Others(validation.OtherAttributes);
        writer.Ranges("sqref", validation.Ranges);

        // The alternative for a long list stands in the place of the first formula.
        writer.Raw(validation.ChildXml);
        if (validation.Formula1 is { } first)
        {
            writer.Element("formula1", first);
        }

        if (validation.Formula2 is { } second)
        {
            writer.Element("formula2", second);
        }

        writer.End();
    }

    private static void WriteHyperlink(PartWriter writer, Hyperlink link, string? id)
    {
        writer.Start("hyperlink");
        writer.Attribute("ref", link.Range.ToString());
        if (id is not null)
        {
            writer.Xml.WriteAttributeString("r", "id", Names.Relationships, id);
        }

        writer.Attribute("location", Escaped(link.Location));
        writer.Attribute("tooltip", Escaped(link.Tooltip));
        writer.Attribute("display", Escaped(link.Display));
        writer.Others(link.OtherAttributes);
        writer.End();
    }

    private static string? Escaped(string? text) => text is null ? null : EscapedText.Escape(text);

    private static void WriteTablePart(PartWriter writer, string id)
    {
        writer.Start("tablePart");
        writer.Xml.WriteAttributeString("r", "id", Names.Relationships, id);
        writer.End();
    }
}
