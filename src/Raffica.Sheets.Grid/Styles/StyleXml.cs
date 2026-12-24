using System.Globalization;
using System.Xml;

namespace Raffica.Sheets.Grid;

/// <summary>An element of a style entry with its attributes and children: only the main namespace, only as far down and as many as a style needs.</summary>
internal sealed class StyleXml
{
    private const string Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private const int MaxDepth = 5;

    /// <summary>A palette has some 70 elements, every other entry far fewer.</summary>
    private const int MaxElements = 1024;

    private readonly Dictionary<string, string> _attributes = new(StringComparer.Ordinal);
    private readonly List<StyleXml> _children = [];

    private StyleXml(string name) => Name = name;

    public string Name { get; }

    public IReadOnlyList<StyleXml> Children => _children;

    public string? this[string attribute] => _attributes.GetValueOrDefault(attribute);

    public StyleXml? Child(string name) => _children.Find(c => c.Name == name);

    /// <summary>A boolean attribute, <paramref name="missing"/> when it is not there.</summary>
    public bool Flag(string attribute, bool missing = false) => this[attribute] switch
    {
        null => missing,
        "0" or "false" => false,
        _ => true,
    };

    public double? Number(string attribute) =>
        double.TryParse(this[attribute], NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && double.IsFinite(value) ? value : null;

    public int? Integer(string attribute) =>
        int.TryParse(this[attribute], NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value : null;

    /// <summary>The root of an entry, null for XML that cannot be read to its end.</summary>
    public static StyleXml? Parse(string xml)
    {
        var settings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            IgnoreComments = true,
            IgnoreProcessingInstructions = true,
        };
        try
        {
            using var reader = XmlReader.Create(new StringReader(xml), settings);
            var path = new StyleXml?[MaxDepth];
            var count = 0;
            while (reader.Read())
            {
                var depth = reader.NodeType == XmlNodeType.Element ? reader.Depth : MaxDepth;
                if (depth >= MaxDepth)
                {
                    continue;
                }

                // Null for what is left out, so that its children are left out too.
                path[depth] = null;
                if (count >= MaxElements || reader.NamespaceURI is not (Main or "") || (depth > 0 && path[depth - 1] is null))
                {
                    continue;
                }

                var element = new StyleXml(reader.LocalName);
                for (var more = reader.MoveToFirstAttribute(); more; more = reader.MoveToNextAttribute())
                {
                    if (reader.NamespaceURI.Length == 0)
                    {
                        element._attributes[reader.LocalName] = reader.Value;
                    }
                }

                reader.MoveToElement();
                count++;
                path[depth] = element;
                if (depth > 0)
                {
                    path[depth - 1]!._children.Add(element);
                }
            }

            return path[0];
        }
        catch (XmlException)
        {
            return null;
        }
    }
}
