using System.Globalization;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Xlsx.Writing;

/// <summary>How many entries of each list of the styles are in the form a reader keeps them in. Those behind them were added since.</summary>
internal readonly record struct StyleCounts(int CellFormats, int Fonts, int Fills, int Borders, int Differentials)
{
    public static StyleCounts Of(StyleTable styles) =>
        new(styles.CellFormats.Count, styles.Fonts.Count, styles.Fills.Count, styles.Borders.Count, styles.Differentials.Count);
}

/// <summary>Writes the styles part: every entry as its XML, in the order of the indices.</summary>
internal sealed class StylesWriter
{
    private static readonly Dictionary<string, bool> s_lists = new()
    {
        ["numFmts"] = true,
        ["fonts"] = true,
        ["fills"] = true,
        ["borders"] = true,
        ["cellXfs"] = true,
        ["dxfs"] = true,
    };

    private readonly StyleTable _styles;
    private readonly string _partName;
    private readonly XlsxLimits _limits;
    private readonly PlacedElements _elements;

    /// <summary>Brings the entries behind <paramref name="known"/> into the form of the file. An entry that is no XML is an <see cref="XlsxFormatException"/>.</summary>
    public StylesWriter(StyleTable styles, StyleCounts known, string partName, XlsxLimits limits)
    {
        (_styles, _partName, _limits) = (styles, partName, limits);
        string Normalize(string xml) => Fragment.Normalize(xml, partName, limits);
        StyleTable.RefillEntries(styles.Fonts, known.Fonts, Normalize);
        StyleTable.RefillEntries(styles.Fills, known.Fills, Normalize);
        StyleTable.RefillEntries(styles.Borders, known.Borders, Normalize);
        StyleTable.RefillEntries(styles.Differentials, known.Differentials, Normalize);
        for (var i = known.CellFormats; i < styles.CellFormats.Count; i++)
        {
            styles.RefillCellFormat(i, WithIds(styles.CellFormats[i]));
        }

        _elements = new PlacedElements(styles.Unknown, SchemaOrder.StyleSheet, s_lists, partName, limits);
    }

    public void Write(Stream part)
    {
        using var writer = new PartWriter(part, "styleSheet", _styles.Unknown);
        _elements.Write(writer, (name, shell) =>
        {
            switch (name)
            {
                case "numFmts":
                    ListWriter.Write(writer, name, shell, _styles.NumberFormats, item => WriteNumberFormat(writer, item), _partName, _limits);
                    break;
                case "fonts":
                    WriteEntries(_styles.Fonts);
                    break;
                case "fills":
                    WriteEntries(_styles.Fills);
                    break;
                case "borders":
                    WriteEntries(_styles.Borders);
                    break;
                case "cellXfs":
                    ListWriter.Write(writer, name, shell, _styles.CellFormats, item => writer.Raw(item.Xml), _partName, _limits);
                    break;
                case "dxfs":
                    WriteEntries(_styles.Differentials);
                    break;
            }

            void WriteEntries(IReadOnlyList<StyleEntry> entries) => ListWriter.Write(writer, name, shell, entries, item => writer.Raw(item.Xml), _partName, _limits);
        });
        writer.Finish();
    }

    private void WriteNumberFormat(PartWriter writer, KeyValuePair<int, string> format)
    {
        writer.Start("numFmt");
        writer.Attribute("numFmtId", format.Key);
        writer.Attribute("formatCode", XmlText.Escape(format.Value));
        writer.Others(_styles.NumberFormatAttributes.GetValueOrDefault(format.Key, []));
        writer.End();
    }

    /// <summary>The numbers of a new format count, whatever its XML says: they are what the model shows.</summary>
    private CellFormat WithIds(CellFormat format)
    {
        var element = Fragment.Parse(Fragment.Normalize(format.Xml.Length == 0 ? "<xf/>" : format.Xml, _partName, _limits), _partName, _limits);
        Set("numFmtId", format.NumberFormatId);
        Set("fontId", format.FontId);
        Set("fillId", format.FillId);
        Set("borderId", format.BorderId);
        Set("xfId", format.ParentId);
        return format with { Xml = Fragment.TextOf(element, _partName, _limits) };

        void Set(string name, int id)
        {
            var attribute = element.Attribute(name);
            if (id != 0 || (attribute is not null && attribute.Value != "0"))
            {
                element.SetAttributeValue(name, id.ToString(CultureInfo.InvariantCulture));
            }
        }
    }
}
