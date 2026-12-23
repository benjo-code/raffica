using System.Xml;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Xlsx.Reading;

/// <summary>
/// The prefixes a value names (<c>Requires="x12ac"</c>, <c>mc:Ignorable="x14ac xr"</c>). Nothing else shows that they are used, and Excel refuses a file in which one of
/// them is not declared (probed 2026-12-23), so what is taken out of a part has to bring their declarations along.
/// </summary>
internal static class NamedPrefixes
{
    /// <summary>Whether the attribute the reader stands on has such a value.</summary>
    public static bool IsIn(XmlReader attribute) => attribute.NamespaceURI switch
    {
        Names.MarkupCompatibility => attribute.LocalName is "Ignorable" or "MustUnderstand" or "ProcessContent" or "PreserveElements" or "PreserveAttributes",
        "" => attribute.LocalName == "Requires",
        _ => false,
    };

    /// <summary>The declarations of the prefixes in the value of the attribute the reader stands on, as attributes of the element. A prefix nobody declared is left out.</summary>
    public static IEnumerable<RawAttr> Declarations(XmlReader attribute)
    {
        foreach (var name in attribute.Value.Split([' ', '\t', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries))
        {
            // ProcessContent names elements and not only prefixes.
            var prefix = name.Split(':')[0];
            if (prefix is not ("" or "xml" or "xmlns") && attribute.LookupNamespace(prefix) is { Length: > 0 } uri)
            {
                yield return new RawAttr("xmlns", prefix, Names.Xmlns, uri);
            }
        }
    }

    /// <summary>Adds the declarations behind the attributes of an element the model takes apart, each once.</summary>
    public static void AddTo(List<RawAttr> attributes, XmlReader attribute)
    {
        if (IsIn(attribute))
        {
            attributes.AddRange(Declarations(attribute).Except(attributes).ToList());
        }
    }
}
