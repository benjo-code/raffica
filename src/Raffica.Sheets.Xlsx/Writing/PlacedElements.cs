using System.Xml;
using Raffica.Sheets.Model;
using Raffica.Sheets.Xlsx.Reading;

namespace Raffica.Sheets.Xlsx.Writing;

/// <summary>
/// The children of a root element the model does not understand, each with its place in the schema order. One that carries the name of a list the model holds is the
/// shell of that list (<see cref="ListShell"/>) and is written together with its items: twice the same element makes Excel refuse the part.
/// </summary>
internal sealed class PlacedElements
{
    private readonly string[] _order;
    private readonly List<(int Slot, bool IsShell, UnknownElement Element)> _placed = [];

    /// <summary>Places the elements and puts them into that order in the model too, where the next reader will find them.</summary>
    /// <param name="content">The elements.</param>
    /// <param name="order">A list of <see cref="SchemaOrder"/>.</param>
    /// <param name="lists">The lists of the model by name, with whether Excel takes an empty one. The shell of a list that is empty and must not be goes.</param>
    /// <param name="partName">For a failure.</param>
    /// <param name="limits">For reading the elements.</param>
    public PlacedElements(UnknownContent content, string[] order, IReadOnlyDictionary<string, bool> lists, string partName, XlsxLimits limits)
    {
        _order = order;
        var shells = new HashSet<string>(StringComparer.Ordinal);
        var waiting = new List<UnknownElement>();
        var previous = -1;
        foreach (var element in content.Elements)
        {
            var (slot, isMain) = SlotOf(element, partName, limits);
            if (isMain && lists.TryGetValue(element.LocalName, out var isWritten) && shells.Add(element.LocalName))
            {
                if (isWritten)
                {
                    _placed.Add((slot, true, element));
                }

                previous = slot;
                continue;
            }

            if (slot < 0 && previous < 0)
            {
                waiting.Add(element);
                continue;
            }

            // An element nobody knows stays behind the one it followed.
            previous = slot < 0 ? previous : slot;
            _placed.AddRange(waiting.Select(w => (previous, false, w)));
            waiting.Clear();
            _placed.Add((previous, false, element));
        }

        _placed.AddRange(waiting.Select(w => (order.Length - 1, false, w)));
        _placed = [.. _placed.OrderBy(p => p.Slot).ThenBy(p => !p.IsShell)];
        content.Elements.Refill([.. _placed.Select(p => p.Element)]);
    }

    /// <summary>Writes the children: for every place first what <paramref name="writeKnown"/> has for the name, given the shell of the list, and then the kept elements.</summary>
    public void Write(PartWriter writer, Action<string, UnknownElement?> writeKnown, Action<UnknownElement>? writeKept = null)
    {
        var next = 0;
        for (var slot = 0; slot < _order.Length; slot++)
        {
            var isShell = next < _placed.Count && _placed[next].Slot == slot && _placed[next].IsShell;
            writeKnown(_order[slot], isShell ? _placed[next++].Element : null);
            for (; next < _placed.Count && _placed[next].Slot == slot; next++)
            {
                var element = _placed[next].Element;
                if (writeKept is null)
                {
                    writer.Raw(element.Xml);
                }
                else
                {
                    writeKept(element);
                }
            }
        }
    }

    // An alternative stands where what it offers would stand (controls and oleObjects mostly).
    private (int Slot, bool IsMain) SlotOf(UnknownElement element, string partName, XlsxLimits limits)
    {
        using var reader = XmlExtensions.OpenFragment(element.Xml, partName, limits);
        reader.MoveToContent();
        if (reader.IsMain())
        {
            return (Array.IndexOf(_order, element.LocalName), true);
        }

        if (element.LocalName == "AlternateContent")
        {
            while (reader.Read())
            {
                if (reader.NodeType == XmlNodeType.Element && reader.Depth == 2)
                {
                    var slot = reader.IsMain() ? Array.IndexOf(_order, reader.LocalName) : -1;
                    if (slot >= 0)
                    {
                        return (slot, false);
                    }
                }
            }
        }

        return (-1, false);
    }
}
