using System.Globalization;
using System.Xml;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Xlsx.Reading;

/// <summary>
/// The attributes of an element: the known ones are taken out by name, <see cref="Rest"/> are the others. A number that cannot be read is an
/// <see cref="XlsxFormatException"/>. Namespace declarations are left out: a kept attribute carries its namespace,
/// and the prefixes a value names are declared among the others (<see cref="NamedPrefixes"/>).
/// </summary>
internal sealed class ElementAttributes
{
    private readonly List<RawAttr> _attributes;
    private readonly string _partName;

    /// <summary>Takes attributes that were read already; the list stays as it is.</summary>
    public ElementAttributes(IEnumerable<RawAttr> attributes, string partName)
    {
        _attributes = [.. attributes];
        _partName = partName;
    }

    /// <summary>Reads the attributes of the element the reader stands on. The reader stays.</summary>
    public ElementAttributes(XmlReader reader, string partName)
        : this([], partName)
    {
        for (var more = reader.MoveToFirstAttribute(); more; more = reader.MoveToNextAttribute())
        {
            if (!IsDeclaration(reader))
            {
                _attributes.Add(Raw(reader));
                NamedPrefixes.AddTo(_attributes, reader);
            }
        }

        reader.MoveToElement();
    }

    public static bool IsDeclaration(XmlReader reader) => reader.Prefix == "xmlns" || (reader.Prefix.Length == 0 && reader.LocalName == "xmlns");

    /// <summary>The attribute the reader stands on.</summary>
    public static RawAttr Raw(XmlReader reader) => new(reader.Prefix, reader.LocalName, reader.NamespaceURI, reader.Value);

    /// <summary>All attributes of the root element the reader stands on, declarations included. The reader stays.</summary>
    public static void FillRoot(XmlReader reader, UnknownContent unknown)
    {
        for (var more = reader.MoveToFirstAttribute(); more; more = reader.MoveToNextAttribute())
        {
            unknown.RootAttributes.Fill(Raw(reader));
        }

        reader.MoveToElement();
    }

    public string? Take(string localName, string @namespace = "")
    {
        for (var i = 0; i < _attributes.Count; i++)
        {
            if (_attributes[i].LocalName == localName && _attributes[i].Namespace == @namespace)
            {
                var value = _attributes[i].Value;
                _attributes.RemoveAt(i);
                return value;
            }
        }

        return null;
    }

    public string TakeRequired(string localName, string @namespace = "") => Take(localName, @namespace) ?? throw Broken();

    /// <summary>A text whose escapes are decoded.</summary>
    public string? TakeText(string localName) => Take(localName) is { } value ? EscapedText.Unescape(value) : null;

    public bool TakeBool(string localName, bool absent = false) => Take(localName) is { } value ? IsTrue(value) : absent;

    public int? TakeInt(string localName) => Take(localName) is { } value ? Int(value, _partName) : null;

    public double? TakeDouble(string localName) => Take(localName) is { } value ? Double(value, _partName) : null;

    /// <summary>A cell that only says what to show: one that cannot be read or lies outside a sheet counts as missing.</summary>
    public CellRef? TakePlace(string localName) => CellRef.TryParse(Take(localName), out var cell) ? cell : null;

    public CellRange TakeRange(string localName) =>
        RangeText.TryParse(TakeRequired(localName), out var range) ? range : throw Broken();

    /// <summary>The ranges of an <c>sqref</c>, which must hold at least one.</summary>
    public IReadOnlyList<CellRange> TakeRanges(string localName)
    {
        var text = TakeRequired(localName).AsSpan();
        var ranges = new List<CellRange>();
        foreach (var part in text.SplitAny(" \t\n\r"))
        {
            if (part.Start.Value == part.End.Value)
            {
                continue;
            }

            ranges.Add(RangeText.TryParse(text[part], out var range) ? range : throw Broken());
        }

        return ranges.Count > 0 ? ranges : throw Broken();
    }

    public void PutBack(RawAttr attribute) => _attributes.Add(attribute);

    public IReadOnlyList<RawAttr> Rest() => _attributes.Count == 0 ? [] : _attributes.ToArray();

    public static bool IsTrue(ReadOnlySpan<char> value) => value is "1" or "true";

    public static int Int(ReadOnlySpan<char> value, string partName) =>
        int.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number) ? number : throw XlsxFormatException.ForPart(partName);

    public static double Double(ReadOnlySpan<char> value, string partName) =>
        double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) && double.IsFinite(number) ? number : throw XlsxFormatException.ForPart(partName);

    private XlsxFormatException Broken() => XlsxFormatException.ForPart(_partName);
}
