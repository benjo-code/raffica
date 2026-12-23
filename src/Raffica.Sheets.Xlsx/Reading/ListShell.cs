using System.Xml;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Xlsx.Reading;

/// <summary>
/// Goes through the elements of a part that are lists, one after the other, and keeps what such an element has besides the items the model takes from it
/// (<c>disablePrompts</c> of <c>dataValidations</c>, an extension): the element without its items and without their count. Nearly always there is nothing.
/// </summary>
internal sealed class ListShell(UnknownContent unknown, ReadTotals totals, string partName) : IDisposable
{
    private readonly XmlCapture _capture = new(partName);

    /// <summary>
    /// Reads the list the reader stands on, which is then behind the reader. <paramref name="readItem"/> is called on every <paramref name="item"/>, counted when
    /// <paramref name="counts"/>.
    /// </summary>
    public void Read(XmlReader reader, string item, Action<XmlReader> readItem, bool counts = true)
    {
        var name = reader.LocalName;
        var hasContent = false;
        _capture.CopyStart(reader, (attribute, _) =>
        {
            var isCount = attribute.LocalName == "count" && attribute.Prefix.Length == 0;
            hasContent |= !isCount && !ElementAttributes.IsDeclaration(attribute);
            return isCount;
        });

        var depth = reader.Depth;
        if (reader.Enter())
        {
            while (reader.NextChild(depth))
            {
                var isItem = reader.IsMain(item);
                if (!isItem || counts)
                {
                    totals.AddItems(1, partName);
                }

                if (isItem)
                {
                    readItem(reader);
                }
                else if (reader.LocalName == "AlternateContent" && reader.NamespaceURI == Names.MarkupCompatibility)
                {
                    hasContent |= !ReadAlternative(XmlCapture.Element(reader, partName), item, readItem, counts);
                }
                else
                {
                    hasContent = true;
                    _capture.Copy(reader);
                }
            }
        }

        _capture.Writer.WriteEndElement();
        var xml = _capture.Take(isWanted: hasContent);
        if (xml is not null)
        {
            totals.AddItems(1, partName);
            unknown.Elements.Fill(new UnknownElement(name, xml));
        }
    }

    /// <summary>
    /// Takes the items an alternative has for a program that knows none of its choices (Hancom Office writes formats this way): they count, and what refers to a
    /// later item by its number would be wrong without them. The choices are not kept: a rewrite of the part writes the items of the fallback and loses the content
    /// of every <c>mc:Choice</c>. False when it has no item for such a program; the alternative is then kept as it is.
    /// </summary>
    private bool ReadAlternative(string xml, string item, Action<XmlReader> readItem, bool counts)
    {
        var found = false;
        using var reader = XmlExtensions.OpenFragment(xml, partName, totals.Limits);
        reader.MoveToContent();
        if (reader.Enter())
        {
            while (reader.NextChild(0))
            {
                if (reader.LocalName != "Fallback" || reader.NamespaceURI != Names.MarkupCompatibility)
                {
                    reader.Skip();
                }
                else if (reader.Enter())
                {
                    while (reader.NextChild(1))
                    {
                        if (!reader.IsMain(item))
                        {
                            reader.Skip();
                            continue;
                        }

                        if (counts)
                        {
                            totals.AddItems(1, partName);
                        }

                        found = true;
                        readItem(reader);
                    }
                }
            }
        }

        if (!found)
        {
            using var kept = XmlExtensions.OpenFragment(xml, partName, totals.Limits);
            kept.MoveToContent();
            _capture.Copy(kept);
        }

        return found;
    }

    public void Dispose() => _capture.Dispose();
}
