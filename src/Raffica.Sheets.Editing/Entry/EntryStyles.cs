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
    private const string QuoteAttribute = "quotePrefix";

    /// <summary>The numbers of formats that Excel shows alike in every language and that an entry can get. Those of days and times are not among them.</summary>
    private static readonly int[] s_builtIn = [1, 2, 3, 4, 9, 10, 11, 12, 13, 46];

    /// <summary>The number format of a style.</summary>
    public static NumberFormat FormatOf(StyleTable styles, int style, CultureInfo culture) => NumberFormat.Parse(CodeOf(styles, style, culture));

    /// <summary>The code of the number format of a style.</summary>
    public static string CodeOf(StyleTable styles, int style, CultureInfo culture)
    {
        var id = style >= 0 && style < styles.CellFormats.Count ? styles.CellFormats[style].NumberFormatId : 0;

        // A currency format of a language whose code is not known: a number, but no General one that an entry may replace.
        return styles.NumberFormats.GetValueOrDefault(id) ?? BuiltInFormats.CodeOf(id, culture) ?? "0";
    }

    /// <summary>Whether a style says that its text was typed behind an apostrophe.</summary>
    public static bool IsQuoted(StyleTable styles, int style) =>
        Of(styles, style) is var format && format.Xml.Contains(QuoteAttribute, StringComparison.Ordinal) && Read(format.Xml).Attribute(QuoteAttribute)?.Value is "1" or "true";

    /// <summary>The style for a value that is no text: as another one, but with a number format unless <paramref name="code"/> is null; null when the table has none yet.</summary>
    public static int? Find(StyleTable styles, int style, string? code)
    {
        if (code is not null && IdOf(styles, code) is null)
        {
            return null;
        }

        var wanted = With(Of(styles, style), code is null ? null : IdOf(styles, code));
        XElement? xml = null;
        for (var i = 0; i < styles.CellFormats.Count; i++)
        {
            // A save writes the text of an added format anew, so the texts alone say nothing.
            var each = styles.CellFormats[i];
            if (each.NumberFormatId == wanted.NumberFormatId && each.FontId == wanted.FontId && each.FillId == wanted.FillId && each.BorderId == wanted.BorderId && each.ParentId == wanted.ParentId
                && (each.Xml == wanted.Xml || AreSame(Read(each.Xml), xml ??= Read(wanted.Xml))))
            {
                return i;
            }
        }

        return null;
    }

    /// <summary>Adds the style that <see cref="Find"/> did not find, and gives its index.</summary>
    public static int Add(StyleTable styles, int style, string? code)
    {
        // The first entry is the default of every cell, so it cannot be this one.
        var basis = Of(styles, style);
        if (styles.CellFormats.Count == 0)
        {
            styles.AddCellFormat(basis);
        }

        return styles.AddCellFormat(With(basis, code is null ? null : IdOf(styles, code) ?? styles.AddNumberFormat(code)));
    }

    private static CellFormat Of(StyleTable styles, int style) =>
        style >= 0 && style < styles.CellFormats.Count ? styles.CellFormats[style] : new CellFormat(0, 0, 0, 0, 0, "<xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\"/>");

    /// <summary>The id of a number format that shows the same in every language, null when the table has none.</summary>
    public static int? IdOf(StyleTable styles, string code)
    {
        foreach (var id in s_builtIn)
        {
            if (!styles.NumberFormats.ContainsKey(id) && BuiltInFormats.CodeOf(id, CultureInfo.InvariantCulture) == code)
            {
                return id;
            }
        }

        return styles.NumberFormatIdOf(code);
    }

    private static CellFormat With(CellFormat format, int? numberFormat)
    {
        var element = Read(format.Xml);
        element.SetAttributeValue(QuoteAttribute, null);
        if (numberFormat is { } id)
        {
            element.SetAttributeValue(NumberFormatAttribute, id.ToString(CultureInfo.InvariantCulture));
            element.SetAttributeValue("applyNumberFormat", "1");
        }

        return format with { NumberFormatId = numberFormat ?? format.NumberFormatId, Xml = element.ToString(SaveOptions.DisableFormatting) };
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
