using System.Text;
using System.Xml;

namespace Raffica.Sheets.Xlsx.Writing;

/// <summary>
/// Something in a part that says where it belongs, or a formula: the text of an element or an attribute. Or what hangs on such a formula and is made anew with it: an element
/// with all in it. The text of that one is empty as long as it stays as it is, and else the XML it gets, of elements of its own namespace and without a prefix.
/// </summary>
internal readonly record struct Place(string Name, string Text);

/// <summary>What goes together: a note, the box of one, a picture with its anchor, or a formula by itself.</summary>
internal sealed record PlacedItem(string Kind, IReadOnlyList<Place> Places)
{
    /// <summary>The text of a place that is there once at most. False when it is there twice.</summary>
    public bool TryGet(string name, out string? text)
    {
        text = null;
        foreach (var place in Places)
        {
            if (place.Name == name)
            {
                if (text is not null)
                {
                    return false;
                }

                text = place.Text;
            }
        }

        return true;
    }

    /// <summary>Whether another item says the same.</summary>
    public bool IsSame(PlacedItem other) => ReferenceEquals(this, other) || (Kind == other.Kind && Places.SequenceEqual(other.Places));

    /// <summary>The item with other texts, itself when they are the ones it has.</summary>
    public PlacedItem With(Func<Place, string> change)
    {
        var places = Places.Select(place => place with { Text = change(place) }).ToList();
        return places.SequenceEqual(Places) ? this : this with { Places = places };
    }
}

/// <summary>Knows the places of one kind of part. What it does not expect is an <see cref="XlsxFormatException"/>.</summary>
internal abstract class PlaceMap
{
    /// <summary>Whether an element is the root of such a part.</summary>
    public abstract bool IsRoot(XmlReader reader);

    /// <summary>What begins at an element that is in no item, null for nothing.</summary>
    public virtual string? ItemAt(XmlReader reader) => null;

    /// <summary>The name of the place that is an element with all in it, null when it is none. Asked only in an item.</summary>
    /// <param name="reader">Stands on the element.</param>
    /// <param name="parent">The element it is in.</param>
    public virtual string? BlockAt(XmlReader reader, string parent) => null;

    /// <summary>The name of the place that is the text of an element, null when it is none.</summary>
    /// <param name="reader">Stands on the element.</param>
    /// <param name="parent">The element it is in.</param>
    /// <param name="above">All that it is in, from the root on.</param>
    public virtual string? TextAt(XmlReader reader, string parent, IReadOnlyList<string> above) => null;

    /// <summary>The attribute of an element that is a place, null for none. It has no namespace.</summary>
    public virtual string? AttributeAt(XmlReader reader) => null;
}

/// <summary>
/// Goes through a part node by node and says which of them are places. Items can be left out, with the white space behind them. One pass, and nothing is kept but the
/// place it stands on.
/// </summary>
internal sealed class PlaceWalker(XmlReader reader, PlaceMap map, string partName, XlsxLimits limits, Func<int, bool>? isLeftOut, CancellationToken token)
{
    // No formula is longer, and every other place is short.
    private const int MaxText = 8192;

    private readonly List<string> _path = [];
    private readonly char[] _buffer = new char[1024];
    private int _items;
    private int _places;
    private int _itemDepth = -1;
    private bool _isItemOver;
    private bool _isBehindGap;

    public XmlReader Reader => reader;

    /// <summary>The item of the node, by its number, or -1.</summary>
    public int Item { get; private set; } = -1;

    public string Kind { get; private set; } = string.Empty;

    /// <summary>The name of the place the node has, null for none, and its number in the item.</summary>
    public string? Name { get; private set; }

    public int Number => _places - 1;

    /// <summary>The attribute that is the place. Null when it is the text, which <see cref="ReadText"/> gives and which has to be read then, or a whole element.</summary>
    public string? Attribute { get; private set; }

    /// <summary>Whether the place is the whole element. What is in it comes next, unless <see cref="Skip"/> or <see cref="ReadXml"/> takes it.</summary>
    public bool IsBlock { get; private set; }

    /// <summary>Whether the place is the text of the element.</summary>
    public bool IsText => Name is not null && Attribute is null && !IsBlock;

    public bool Next()
    {
        while (Step())
        {
            if (Item >= 0 && isLeftOut?.Invoke(Item) == true)
            {
                if (IsText)
                {
                    ReadText();
                }

                _isBehindGap = true;
                continue;
            }

            var isGap = _isBehindGap && reader.NodeType is XmlNodeType.Whitespace or XmlNodeType.SignificantWhitespace;
            _isBehindGap = false;
            if (!isGap)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>The text of the element the reader stands on, which has nothing else in it. The reader is at its end afterwards.</summary>
    public string ReadText()
    {
        var depth = reader.Depth;
        _isItemOver |= depth == _itemDepth;
        if (reader.IsEmptyElement)
        {
            return string.Empty;
        }

        var text = new StringBuilder();
        while (reader.Read() && !(reader.NodeType == XmlNodeType.EndElement && reader.Depth == depth))
        {
            if (reader.NodeType is not (XmlNodeType.Text or XmlNodeType.CDATA or XmlNodeType.Whitespace or XmlNodeType.SignificantWhitespace))
            {
                throw XlsxFormatException.ForPart(partName);
            }

            int count;
            while ((count = reader.ReadValueChunk(_buffer, 0, _buffer.Length)) > 0)
            {
                if (text.Append(_buffer, 0, count).Length > MaxText)
                {
                    throw XlsxFormatException.ForPart(partName);
                }
            }
        }

        return text.ToString();
    }

    /// <summary>Goes to the end of the element the reader stands on.</summary>
    public void Skip()
    {
        var depth = reader.Depth;
        _isItemOver |= depth == _itemDepth;
        if (reader.IsEmptyElement)
        {
            return;
        }

        while (reader.Read() && !(reader.NodeType == XmlNodeType.EndElement && reader.Depth == depth))
        {
            token.ThrowIfCancellationRequested();
        }
    }

    /// <summary>
    /// What is in the element the reader stands on, in the form that the text of such a place has. The reader is at its end afterwards. Null, and the reader anywhere, when it
    /// is longer than <paramref name="length"/> or something else than elements of its namespace with text.
    /// </summary>
    public string? ReadXml(int length)
    {
        var (depth, space, xml) = (reader.Depth, reader.NamespaceURI, new StringBuilder());
        _isItemOver |= depth == _itemDepth;
        if (reader.IsEmptyElement)
        {
            return string.Empty;
        }

        while (reader.Read() && !(reader.NodeType == XmlNodeType.EndElement && reader.Depth == depth))
        {
            switch (reader.NodeType)
            {
                case XmlNodeType.Element when reader.NamespaceURI == space:
                    xml.Append('<').Append(reader.LocalName);
                    var isEmpty = reader.IsEmptyElement;
                    while (reader.MoveToNextAttribute())
                    {
                        xml.Append(' ').Append(reader.Name).Append("=\"").Append(reader.Value).Append('"');
                    }

                    reader.MoveToElement();
                    xml.Append(isEmpty ? "/>" : ">");
                    break;
                case XmlNodeType.EndElement:
                    xml.Append("</").Append(reader.LocalName).Append('>');
                    break;
                case XmlNodeType.Text:
                    xml.Append(reader.Value);
                    break;
                default:
                    return null;
            }

            if (xml.Length > length)
            {
                return null;
            }
        }

        return xml.ToString();
    }

    private bool Step()
    {
        token.ThrowIfCancellationRequested();
        if (_isItemOver)
        {
            (_isItemOver, _itemDepth, Item) = (false, -1, -1);
        }

        (Name, Attribute, IsBlock) = (null, null, false);
        if (!reader.Read())
        {
            return false;
        }

        var depth = reader.Depth;
        if (reader.NodeType == XmlNodeType.Element)
        {
            if (depth == 0 && !map.IsRoot(reader))
            {
                throw XlsxFormatException.ForPart(partName);
            }

            Element(depth);
        }

        _isItemOver |= depth == _itemDepth && reader.NodeType == XmlNodeType.EndElement;
        return true;
    }

    private void Element(int depth)
    {
        if (Item < 0 && depth > 0 && map.ItemAt(reader) is { } kind)
        {
            Begin(kind, depth);
        }

        var parent = depth > 0 ? _path[depth - 1] : string.Empty;
        _path.RemoveRange(depth, _path.Count - depth);
        if (map.TextAt(reader, parent, _path) is { } text)
        {
            Name = text;
        }
        else if (map.AttributeAt(reader) is { } attribute && reader.GetAttribute(attribute) is not null)
        {
            (Name, Attribute) = (attribute, attribute);
        }
        else if (Item >= 0 && map.BlockAt(reader, parent) is { } block)
        {
            (Name, IsBlock) = (block, true);
        }

        if (Name is not null)
        {
            if (Item < 0)
            {
                Begin(Name, depth);
            }

            _places++;
        }

        _path.Add(reader.LocalName);

        // The end of an element without content is the element itself.
        _isItemOver |= depth == _itemDepth && reader.IsEmptyElement;
    }

    private void Begin(string kind, int depth)
    {
        if (_items == limits.MaxItems)
        {
            throw new XlsxLimitException(XlsxLimitKind.Items, partName);
        }

        (Item, Kind, _itemDepth, _places) = (_items++, kind, depth, 0);
    }
}

/// <summary>Reads the items of a part, writes the part with other places in it, and compares the two. Everything that is no place stays as it is.</summary>
internal sealed class PartPlaces(PlaceMap map, string partName, XlsxLimits limits, CancellationToken token)
{
    private static readonly XmlReaderSettings s_fragment = new() { ConformanceLevel = ConformanceLevel.Fragment, DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null };

    public PlaceMap Map => map;

    public List<PlacedItem> Read(Stream part)
    {
        using var reader = Open(part);
        var walker = Walk(reader);
        var items = new List<PlacedItem>();
        var places = new List<Place>();
        while (walker.Next())
        {
            if (walker.Item == items.Count)
            {
                places = [];
                items.Add(new PlacedItem(walker.Kind, places));
            }

            if (walker.Name is { } name)
            {
                places.Add(new Place(name, walker.Attribute is { } attribute ? reader.GetAttribute(attribute)! : walker.IsBlock ? string.Empty : walker.ReadText()));
            }
        }

        return items;
    }

    /// <param name="target">Gets the new part.</param>
    /// <param name="part">The old one.</param>
    /// <param name="items">Its items with the places they are to have, null for one that goes.</param>
    public void Write(Stream target, Stream part, IReadOnlyList<PlacedItem?> items)
    {
        using var reader = Open(part);
        var walker = Walk(reader, items);
        var more = walker.Next();
        var settings = PartWriter.Settings.Clone();

        // A part of notes has no declaration in Excel's files, and is not one that every program reads as XML.
        settings.OmitXmlDeclaration = reader.NodeType != XmlNodeType.XmlDeclaration;
        using var writer = XmlWriter.Create(target, settings);
        if (!settings.OmitXmlDeclaration)
        {
            writer.WriteStartDocument(standalone: true);
        }

        var buffer = new char[4096];
        for (; more; more = walker.Next())
        {
            switch (reader.NodeType)
            {
                case XmlNodeType.Element:
                    writer.WriteStartElement(reader.Prefix, reader.LocalName, reader.NamespaceURI);
                    WriteAttributes(writer, walker, items);
                    var isEmpty = reader.IsEmptyElement;
                    if (walker.IsText || (walker.IsBlock && IsReplaced(walker, items)))
                    {
                        var text = items[walker.Item]!.Places[walker.Number].Text;
                        if (walker.IsBlock)
                        {
                            var (prefix, space) = (reader.Prefix, reader.NamespaceURI);
                            walker.Skip();
                            WriteXml(writer, prefix, space, text);
                        }
                        else
                        {
                            walker.ReadText();
                            writer.WriteString(text);
                        }

                        if (!isEmpty)
                        {
                            writer.WriteFullEndElement();
                        }
                    }

                    if (isEmpty)
                    {
                        writer.WriteEndElement();
                    }

                    break;
                case XmlNodeType.EndElement:
                    writer.WriteFullEndElement();
                    break;
                case XmlNodeType.Text:
                    CopyText(reader, writer, buffer);
                    break;
                case XmlNodeType.Whitespace or XmlNodeType.SignificantWhitespace:
                    writer.WriteWhitespace(reader.Value);
                    break;
                case XmlNodeType.CDATA:
                    writer.WriteCData(reader.Value);
                    break;
                case XmlNodeType.Comment:
                    writer.WriteComment(reader.Value);
                    break;
                case XmlNodeType.ProcessingInstruction:
                    writer.WriteProcessingInstruction(reader.LocalName, reader.Value);
                    break;
                case XmlNodeType.XmlDeclaration:
                    break;
                default:
                    throw XlsxFormatException.ForPart(partName);
            }
        }
    }

    /// <summary>Whether a written part is the old one with <paramref name="items"/> in it. It is read by itself, and the writer is not asked.</summary>
    public bool Matches(Stream part, Stream written, IReadOnlyList<PlacedItem?> items)
    {
        using var before = Open(part);
        using var after = Open(written);
        var (old, now) = (Walk(before, items), Walk(after));
        var (first, second) = (new char[4096], new char[4096]);
        while (true)
        {
            var (hasOld, hasNow) = (NextContent(old), NextContent(now));
            if (!hasOld || !hasNow)
            {
                return hasOld == hasNow;
            }

            var isReplaced = old.IsBlock && IsReplaced(old, items);
            if ((before.NodeType, before.Prefix, before.LocalName, before.NamespaceURI, before.AttributeCount, !isReplaced && before.IsEmptyElement)
                != (after.NodeType, after.Prefix, after.LocalName, after.NamespaceURI, after.AttributeCount, after.IsEmptyElement)
                || (old.Name, old.Attribute, old.IsBlock) != (now.Name, now.Attribute, now.IsBlock))
            {
                return false;
            }

            var expected = old.Name is null ? null : items[old.Item]!.Places[old.Number].Text;
            if (before.NodeType == XmlNodeType.Element
                ? !HasAttributes(before, after, old.Attribute, expected) || (old.IsText && (old.ReadText(), now.ReadText()).Item2 != expected)
                : before.HasValue && !HasText(before, after, first, second))
            {
                return false;
            }

            if (isReplaced)
            {
                old.Skip();
                if (now.ReadXml(expected!.Length) != expected)
                {
                    return false;
                }
            }
        }
    }

    private static bool IsReplaced(PlaceWalker walker, IReadOnlyList<PlacedItem?> items) => items[walker.Item]!.Places[walker.Number].Text.Length > 0;

    /// <summary>Writes the elements of a place that is a whole element, in its namespace.</summary>
    private static void WriteXml(XmlWriter writer, string prefix, string space, string xml)
    {
        using var reader = XmlReader.Create(new StringReader(xml), s_fragment);
        while (reader.Read())
        {
            switch (reader.NodeType)
            {
                case XmlNodeType.Element:
                    writer.WriteStartElement(prefix, reader.LocalName, space);
                    var isEmpty = reader.IsEmptyElement;
                    while (reader.MoveToNextAttribute())
                    {
                        writer.WriteAttributeString(reader.LocalName, reader.Value);
                    }

                    if (isEmpty)
                    {
                        writer.WriteEndElement();
                    }

                    break;
                case XmlNodeType.EndElement:
                    writer.WriteFullEndElement();
                    break;
                default:
                    writer.WriteString(reader.Value);
                    break;
            }
        }
    }

    private static bool NextContent(PlaceWalker walker)
    {
        while (walker.Next())
        {
            if (walker.Reader.NodeType != XmlNodeType.XmlDeclaration)
            {
                return true;
            }
        }

        return false;
    }

    // In the order of the file, which the writer keeps: a look-up for each would take the square of their number.
    private static bool HasAttributes(XmlReader before, XmlReader after, string? place, string? expected)
    {
        while (before.MoveToNextAttribute())
        {
            var value = place is not null && before.Prefix.Length == 0 && before.LocalName == place ? expected : before.Value;
            if (!after.MoveToNextAttribute() || (before.Prefix, before.LocalName, before.NamespaceURI, value) != (after.Prefix, after.LocalName, after.NamespaceURI, after.Value))
            {
                return false;
            }
        }

        before.MoveToElement();
        after.MoveToElement();
        return true;
    }

    private static bool HasText(XmlReader before, XmlReader after, char[] first, char[] second)
    {
        while (true)
        {
            var (length, other) = (Fill(before, first), Fill(after, second));
            if (!first.AsSpan(0, length).SequenceEqual(second.AsSpan(0, other)))
            {
                return false;
            }

            if (length < first.Length)
            {
                return true;
            }
        }
    }

    private static int Fill(XmlReader reader, char[] buffer)
    {
        var (length, count) = (0, 0);
        while (length < buffer.Length && (count = reader.ReadValueChunk(buffer, length, buffer.Length - length)) > 0)
        {
            length += count;
        }

        return length;
    }

    private static void WriteAttributes(XmlWriter writer, PlaceWalker walker, IReadOnlyList<PlacedItem?> items)
    {
        var reader = walker.Reader;
        while (reader.MoveToNextAttribute())
        {
            var isPlace = walker.Attribute is { } name && reader.Prefix.Length == 0 && reader.LocalName == name;
            writer.WriteAttributeString(reader.Prefix, reader.LocalName, reader.NamespaceURI, isPlace ? items[walker.Item]!.Places[walker.Number].Text : reader.Value);
        }

        reader.MoveToElement();
    }

    private static void CopyText(XmlReader reader, XmlWriter writer, char[] buffer)
    {
        var (kept, count) = (0, 0);
        while ((count = reader.ReadValueChunk(buffer, kept, buffer.Length - kept)) > 0)
        {
            // The writer wants both halves of a character at once.
            var length = kept + count;
            kept = char.IsHighSurrogate(buffer[length - 1]) ? 1 : 0;
            writer.WriteChars(buffer, 0, length - kept);
            buffer[0] = buffer[length - 1];
        }
    }

    private XmlReader Open(Stream part) => LimitedReader.CreateReader(part, partName, new NameTable(), limits, keepsComments: true);

    private PlaceWalker Walk(XmlReader reader, IReadOnlyList<PlacedItem?>? items = null) =>
        new(reader, map, partName, limits, items is null ? null : item => items[item] is null, token);
}
