using System.Text;
using System.Xml;
using System.Xml.Linq;
using Raffica.Sheets.Xlsx.Reading;

namespace Raffica.Sheets.Xlsx.Writing;

/// <summary>A piece of XML the model keeps, as a tree for the few places where a save has to change something in it.</summary>
internal static class Fragment
{
    public static readonly XNamespace Main = Names.Main;

    // Inside this, a new entry that says nothing about namespaces (<font><b/></font>) is one of the main namespace.
    private const string Open = "<x xmlns=\"" + Names.Main + "\">";

    private static readonly XmlWriterSettings s_settings = new() { OmitXmlDeclaration = true, NewLineHandling = NewLineHandling.Entitize };

    public static XElement Parse(string xml, string partName, XlsxLimits limits)
    {
        using var reader = XmlExtensions.OpenFragment(xml, partName, limits);
        return XElement.Load(reader, LoadOptions.PreserveWhitespace);
    }

    /// <summary>The element as a reader would keep it, so that a file saved with it gives the same text again.</summary>
    public static string TextOf(XElement element, string partName, XlsxLimits limits)
    {
        var xml = new StringBuilder();
        using (var writer = XmlWriter.Create(xml, s_settings))
        {
            element.WriteTo(writer);
        }

        using var reader = XmlExtensions.OpenFragment(xml.ToString(), partName, limits);
        reader.MoveToContent();
        return XmlCapture.Element(reader, partName);
    }

    /// <summary>An entry someone added to the model, as a reader would keep it.</summary>
    public static string Normalize(string xml, string partName, XlsxLimits limits)
    {
        using var reader = XmlExtensions.OpenFragment(Open + xml + "</x>", partName, limits);
        reader.MoveToContent();
        return reader.Enter() && reader.NextChild(0) ? XmlCapture.Element(reader, partName) : throw XlsxFormatException.ForPart(partName);
    }
}
