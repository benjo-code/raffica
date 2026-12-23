using System.Text;
using System.Xml;

namespace Raffica.Sheets.Xlsx.Reading;

/// <summary>Walking through a part: a method that handles an element is called on its start tag and leaves the reader behind the element.</summary>
internal static class XmlExtensions
{
    /// <summary>Steps into the element the reader stands on. False for an empty one, which is then behind the reader.</summary>
    public static bool Enter(this XmlReader reader)
    {
        var hasContent = !reader.IsEmptyElement;
        reader.Read();
        return hasContent;
    }

    /// <summary>Goes to the next child of the element at <paramref name="depth"/>. False when there is none left; the element is then behind the reader.</summary>
    public static bool NextChild(this XmlReader reader, int depth)
    {
        while (true)
        {
            switch (reader.NodeType)
            {
                case XmlNodeType.Element:
                    return true;
                case XmlNodeType.EndElement when reader.Depth == depth:
                    reader.Read();
                    return false;
                default:
                    if (!reader.Read())
                    {
                        return false;
                    }

                    break;
            }
        }
    }

    public static bool IsMain(this XmlReader reader) => reader.NamespaceURI == Names.Main;

    public static bool IsMain(this XmlReader reader, string localName) => reader.LocalName == localName && reader.IsMain();

    /// <summary>Goes to the root element, which must be <paramref name="localName"/> of the main namespace.</summary>
    public static void MoveToRoot(this XmlReader reader, string localName, string partName)
    {
        if (reader.MoveToContent() != XmlNodeType.Element || !reader.IsMain(localName))
        {
            throw XlsxFormatException.ForPart(partName);
        }
    }

    /// <summary>A reader over a piece of XML that came out of a part.</summary>
    public static XmlReader OpenFragment(string xml, string partName, XlsxLimits limits) =>
        LimitedReader.CreateReader(new MemoryStream(Encoding.UTF8.GetBytes(xml)), partName, new NameTable(), limits);
}
