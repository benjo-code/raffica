using System.Globalization;
using System.Text;
using System.Xml;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Xlsx.Writing;

/// <summary>
/// Writes one part to a stream: its root element with the attributes and namespace declarations it had, and then what it is told to. An element of the main namespace
/// gets the prefix the root has for it. A cell costs no object: names are constants and numbers go through one buffer.
/// </summary>
internal sealed class PartWriter : IDisposable
{
    // A carriage return is written as a character reference, or the next reader would make a line feed of it.
    public static readonly XmlWriterSettings Settings = new() { Encoding = new UTF8Encoding(false), NewLineHandling = NewLineHandling.Entitize };

    private const string MainDeclaration = " xmlns=\"" + Names.Main + "\"";

    private readonly char[] _chars = new char[64];
    private readonly string _prefix;

    public PartWriter(Stream part, string root, UnknownContent content)
    {
        _prefix = MainPrefix(content.RootAttributes);
        Xml = XmlWriter.Create(part, Settings);
        Xml.WriteStartDocument(standalone: true);
        Start(root);
        Others(content.RootAttributes);
    }

    public XmlWriter Xml { get; }

    /// <summary>Gives a part that is new the attribute this writes at its root anyway, so that a reader finds the same.</summary>
    public static void FillRoot(UnknownContent content)
    {
        if (content.RootAttributes.Count == 0)
        {
            content.RootAttributes.Fill(new RawAttr(string.Empty, "xmlns", Names.Xmlns, Names.Main));
        }
    }

    /// <summary>Ends the root element.</summary>
    public void Finish()
    {
        Xml.WriteEndDocument();
        Xml.Flush();
    }

    public void Dispose() => Xml.Dispose();

    public void Start(string name) => Xml.WriteStartElement(_prefix, name, Names.Main);

    public void End() => Xml.WriteEndElement();

    /// <summary>An attribute, left out when it is null. The value is written as it is; a text of the user goes through <see cref="EscapedText.Escape"/> first.</summary>
    public void Attribute(string name, string? value)
    {
        if (value is not null)
        {
            Xml.WriteStartAttribute(string.Empty, name, string.Empty);
            Xml.WriteString(value);
            Xml.WriteEndAttribute();
        }
    }

    public void Attribute(string name, int value)
    {
        Xml.WriteStartAttribute(string.Empty, name, string.Empty);
        value.TryFormat(_chars, out var length, provider: CultureInfo.InvariantCulture);
        Xml.WriteChars(_chars, 0, length);
        Xml.WriteEndAttribute();
    }

    public void Attribute(string name, double? value)
    {
        if (value is { } number)
        {
            Xml.WriteStartAttribute(string.Empty, name, string.Empty);
            Number(number);
            Xml.WriteEndAttribute();
        }
    }

    /// <summary>A logical attribute, left out when it is false.</summary>
    public void Flag(string name, bool value) => Attribute(name, value ? "1" : null);

    public void Reference(string name, int row, int col)
    {
        // The letters from the right, in front of them the place for three.
        var start = 3;
        for (var n = col + 1; n > 0; n = (n - 1) / 26)
        {
            _chars[--start] = (char)('A' + ((n - 1) % 26));
        }

        (row + 1).TryFormat(_chars.AsSpan(3), out var digits, provider: CultureInfo.InvariantCulture);
        Xml.WriteStartAttribute(string.Empty, name, string.Empty);
        Xml.WriteChars(_chars, start, 3 - start + digits);
        Xml.WriteEndAttribute();
    }

    public void Ranges(string name, IReadOnlyList<CellRange> ranges) => Attribute(name, string.Join(' ', ranges));

    /// <summary>Attributes kept from a file, namespace declarations included.</summary>
    public void Others(IReadOnlyList<RawAttr> attributes)
    {
        for (var i = 0; i < attributes.Count; i++)
        {
            var attribute = attributes[i];
            Xml.WriteAttributeString(attribute.Prefix, attribute.LocalName, attribute.Namespace, attribute.Value);
        }
    }

    /// <summary>A number in the shortest form that gives the same number again.</summary>
    public void Number(double number)
    {
        if (!double.IsFinite(number))
        {
            throw new InvalidOperationException("A number that is not finite cannot be saved.");
        }

        number.TryFormat(_chars, out var length, "R", CultureInfo.InvariantCulture);
        Xml.WriteChars(_chars, 0, length);
    }

    /// <summary>The text of the element just started: escaped, and with <c>xml:space</c> when a reader would cut its outer white space.</summary>
    public void Text(string text)
    {
        var escaped = EscapedText.Escape(text);
        if (escaped.Length > 0 && (escaped[0] <= ' ' || escaped[^1] <= ' '))
        {
            Xml.WriteAttributeString("xml", "space", null, "preserve");
        }

        Xml.WriteString(escaped);
    }

    public void Element(string name, string text)
    {
        Start(name);
        Text(text);
        End();
    }

    /// <summary>
    /// XML kept from a file or made by <see cref="Fragment"/>; null writes nothing. It declares its namespaces itself; the declaration of the main one is left out where
    /// the root says the same, because a list may have a hundred thousand such entries.
    /// </summary>
    public void Raw(string? xml)
    {
        if (xml is null)
        {
            return;
        }

        // A > in an attribute is always written as &gt;, so the first one ends the start tag.
        var end = xml.IndexOf('>', StringComparison.Ordinal);
        var start = xml.AsSpan(0, Math.Max(end, 0)).TrimEnd("/ ");
        if (_prefix.Length == 0 && start.EndsWith(MainDeclaration))
        {
            start = start[..^MainDeclaration.Length];
            Xml.WriteRaw(string.Concat(start, xml.AsSpan(start.Length + MainDeclaration.Length)));
        }
        else
        {
            Xml.WriteRaw(xml);
        }
    }

    private static string MainPrefix(IReadOnlyList<RawAttr> root)
    {
        // The default namespace before a prefix, which is what nearly every file has.
        var isDefault = !root.Any(a => a.Namespace == Names.Xmlns && a.Prefix.Length > 0 && a.Value == Names.Main)
            || root.Any(a => a.Prefix.Length == 0 && a.LocalName == "xmlns" && a.Value == Names.Main);
        return isDefault ? string.Empty : root.First(a => a.Namespace == Names.Xmlns && a.Prefix.Length > 0 && a.Value == Names.Main).LocalName;
    }
}
