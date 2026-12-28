using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using Raffica.Sheets.Engine.Formats;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Editing.Entry;

/// <summary>The styles that cells get with an entry: that of the cell with another number format.</summary>
internal static class EntryStyles
{
    private const string NumberFormatAttribute = "numFmtId";

    /// <summary>The numbers of formats that Excel shows alike in every language and that an entry can get. Those of days and times are not among them.</summary>
    private static readonly int[] s_builtIn = [1, 2, 3, 4, 9, 10, 11, 12, 13, 46];

    /// <summary>The number format of a style.</summary>
    public static NumberFormat FormatOf(StyleTable styles, int style, CultureInfo culture)
    {
        var id = style >= 0 && style < styles.CellFormats.Count ? styles.CellFormats[style].NumberFormatId : 0;
        var code = styles.NumberFormats.GetValueOrDefault(id) ?? BuiltInFormats.CodeOf(id, culture);

        // A currency format of a language whose code is not known: a number, but no General one that an entry may replace.
        return NumberFormat.Parse(code ?? "0");
    }

    /// <summary>The style that is as another one but for its number format; null when the table has none yet.</summary>
    public static int? Find(StyleTable styles, int style, string code)
    {
        if (IdOf(styles, code) is not { } id)
        {
            return null;
        }

        var wanted = With(Of(styles, style), id);
        XElement? xml = null;
        for (var i = 0; i < styles.CellFormats.Count; i++)
        {
            // A save writes the text of an added format anew, so the texts alone say nothing.
            var each = styles.CellFormats[i];
            if (each with { Xml = wanted.Xml } == wanted && (each.Xml == wanted.Xml || AreSame(Read(each.Xml), xml ??= Read(wanted.Xml))))
            {
                return i;
            }
        }

        return null;
    }

    /// <summary>Adds the style that <see cref="Find"/> did not find, and gives its index.</summary>
    public static int Add(StyleTable styles, int style, string code)
    {
        // The first entry is the default of every cell, so it cannot be this one.
        var basis = Of(styles, style);
        if (styles.CellFormats.Count == 0)
        {
            styles.AddCellFormat(basis);
        }

        return styles.AddCellFormat(With(basis, IdOf(styles, code) ?? styles.AddNumberFormat(code)));
    }

    private static CellFormat Of(StyleTable styles, int style) =>
        style >= 0 && style < styles.CellFormats.Count ? styles.CellFormats[style] : new CellFormat(0, 0, 0, 0, 0, "<xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\"/>");

    private static int? IdOf(StyleTable styles, string code)
    {
        foreach (var id in s_builtIn)
        {
            if (!styles.NumberFormats.ContainsKey(id) && BuiltInFormats.CodeOf(id, CultureInfo.InvariantCulture) == code)
            {
                return id;
            }
        }

        foreach (var (id, each) in styles.NumberFormats)
        {
            if (each == code)
            {
                return id;
            }
        }

        return null;
    }

    private static CellFormat With(CellFormat format, int numberFormat)
    {
        var element = Read(format.Xml);
        element.SetAttributeValue(NumberFormatAttribute, numberFormat.ToString(CultureInfo.InvariantCulture));
        element.SetAttributeValue("applyNumberFormat", "1");
        return format with { NumberFormatId = numberFormat, Xml = element.ToString(SaveOptions.DisableFormatting) };
    }

    private static XElement Read(string xml)
    {
        try
        {
            using var reader = UnknownXml.Open(new UnknownElement("xf", xml));
            return XElement.Load(reader, LoadOptions.PreserveWhitespace);
        }
        catch (XmlException)
        {
            // An entry that says nothing but its numbers.
            return new XElement("xf");
        }
    }

    /// <summary>Whether two entries whose numbers are equal say the same besides them, in whatever order.</summary>
    private static bool AreSame(XElement one, XElement other)
    {
        return Attributes(one).SetEquals(Attributes(other)) && one.Nodes().SequenceEqual(other.Nodes(), XNode.EqualityComparer);

        static HashSet<(XName, string)> Attributes(XElement element) =>
            [.. from attribute in element.Attributes()
                where !attribute.IsNamespaceDeclaration && attribute.Name.LocalName is not (NumberFormatAttribute or "fontId" or "fillId" or "borderId" or "xfId")
                select (attribute.Name, attribute.Value)];
    }
}
