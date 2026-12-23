using System.Text;
using System.Xml;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Xlsx.Reading;

/// <summary>
/// Copies elements out of a part as text that stands on its own: every element at the top declares the namespaces it uses. Capturing what was captured gives the
/// same text again. One capture serves for many elements, one after the other: a writer is far too large to make one for each.
/// A prefix that is named only inside a value (<c>Requires="x14"</c>) is declared on the element that names it, see <see cref="NamedPrefixes"/>.
/// </summary>
internal sealed class XmlCapture(string partName) : IDisposable
{
    /// <summary>The most characters one capture may hold.</summary>
    private const int MaxLength = 256 * 1024 * 1024;

    // A carriage return is written as a character reference, or the next reader would make a line feed of it.
    private static readonly XmlWriterSettings s_settings = new()
    {
        ConformanceLevel = ConformanceLevel.Fragment,
        OmitXmlDeclaration = true,
        NewLineHandling = NewLineHandling.Entitize,
    };

    /// <summary>A larger buffer is not kept for the next capture.</summary>
    private const int KeptCapacity = 64 * 1024;

    private StringBuilder _xml = new();
    private char[]? _chunk;
    private XmlWriter? _writer;

    /// <summary>Whether a <c>t</c> in which <c>xml:space="preserve"</c> is in force says so itself, for a copy that goes into another element.</summary>
    public bool KeepsSpace { get; init; }

    public XmlWriter Writer => _writer ??= XmlWriter.Create(_xml, s_settings);

    /// <summary>The element the reader stands on, which is then behind the reader.</summary>
    public static string Element(XmlReader reader, string partName, Func<XmlReader, int, bool>? leaveOut = null)
    {
        using var capture = new XmlCapture(partName);
        return capture.Take(reader, leaveOut);
    }

    /// <summary>The element the reader stands on, which is then behind the reader. Nothing may have been copied before it.</summary>
    public string Take(XmlReader reader, Func<XmlReader, int, bool>? leaveOut = null)
    {
        Copy(reader, leaveOut: leaveOut);
        return Take()!;
    }

    /// <summary>What was copied since the last call, null for nothing; when it is not <paramref name="isWanted"/> it is dropped.</summary>
    public string? Take(bool isWanted = true)
    {
        if (_writer is null)
        {
            return null;
        }

        _writer.Flush();
        var xml = isWanted && _xml.Length > 0 ? _xml.ToString() : null;
        if (_xml.Capacity > KeptCapacity)
        {
            Dispose();
            _xml = new StringBuilder();
        }

        _xml.Clear();
        return xml;
    }

    public void Dispose()
    {
        _writer?.Dispose();
        _writer = null;
    }

    /// <summary>Copies the element the reader stands on. With <paramref name="text"/> the decoded text of every <c>t</c> element in it is added there.</summary>
    /// <param name="reader">Stands behind the element afterwards.</param>
    /// <param name="text">Takes the text of a cell.</param>
    /// <param name="leaveOut">Asked on every attribute whether it is not copied; the number counts the elements of the copy from 0.</param>
    public void Copy(XmlReader reader, TextBuffer? text = null, Func<XmlReader, int, bool>? leaveOut = null)
    {
        var depth = reader.Depth;
        var (textStart, textDepth) = (-1, 0);
        var element = 0;
        do
        {
            switch (reader.NodeType)
            {
                case XmlNodeType.Element:
                    var isEmpty = reader.IsEmptyElement;
                    var isText = textStart < 0 && !isEmpty && KeepsSpace && reader.IsMain("t");
                    if (isText && text is not null)
                    {
                        (textStart, textDepth) = (text.Length, reader.Depth);
                    }

                    CopyStart(reader, leaveOut, element++);
                    if (isText && reader.XmlSpace == XmlSpace.Preserve && reader.GetAttribute("xml:space") is null)
                    {
                        Writer.WriteAttributeString("xml", "space", null, "preserve");
                    }

                    if (isEmpty)
                    {
                        Writer.WriteEndElement();
                    }

                    break;
                case XmlNodeType.EndElement:
                    if (textStart >= 0 && reader.Depth == textDepth)
                    {
                        text!.Trim(textStart, reader);
                        text.Unescape(textStart);
                        textStart = -1;
                    }

                    Writer.WriteFullEndElement();
                    break;
                case XmlNodeType.Text or XmlNodeType.CDATA or XmlNodeType.Whitespace or XmlNodeType.SignificantWhitespace:
                    CopyText(reader, textStart >= 0 && reader.Depth == textDepth + 1 ? text : null);
                    break;
            }

            if (_xml.Length > MaxLength)
            {
                throw new XlsxLimitException(XlsxLimitKind.PartSize, partName);
            }
        }
        while (reader.Read() && (reader.Depth > depth || (reader.Depth == depth && reader.NodeType == XmlNodeType.EndElement)));
    }

    /// <summary>Opens an element like the one the reader stands on, with its attributes. The reader stays.</summary>
    public void CopyStart(XmlReader reader, Func<XmlReader, int, bool>? leaveOut = null, int element = 0)
    {
        Writer.WriteStartElement(reader.Prefix, reader.LocalName, reader.NamespaceURI);
        List<RawAttr>? declarations = null;
        for (var more = reader.MoveToFirstAttribute(); more; more = reader.MoveToNextAttribute())
        {
            if (leaveOut?.Invoke(reader, element) != true)
            {
                Writer.WriteStartAttribute(reader.Prefix, reader.LocalName, reader.NamespaceURI);
                Writer.WriteString(reader.Value);
                Writer.WriteEndAttribute();
                if (NamedPrefixes.IsIn(reader))
                {
                    (declarations ??= []).AddRange(NamedPrefixes.Declarations(reader));
                }
            }
        }

        reader.MoveToElement();
        foreach (var declaration in declarations?.Distinct() ?? [])
        {
            if (reader.GetAttribute(declaration.LocalName, Names.Xmlns) is null)
            {
                Writer.WriteAttributeString(declaration.Prefix, declaration.LocalName, declaration.Namespace, declaration.Value);
            }
        }
    }

    private void CopyText(XmlReader reader, TextBuffer? text)
    {
        _chunk ??= new char[1024];
        for (int read; (read = reader.ReadValueChunk(_chunk, 0, _chunk.Length)) > 0;)
        {
            Writer.WriteChars(_chunk, 0, read);
            text?.Append(_chunk.AsSpan(0, read), CellLimits.RawText, XlsxLimitKind.CellText);
            if (_xml.Length > MaxLength)
            {
                throw new XlsxLimitException(XlsxLimitKind.PartSize, partName);
            }
        }
    }
}
