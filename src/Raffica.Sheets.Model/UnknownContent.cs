namespace Raffica.Sheets.Model;

/// <summary>An attribute as the file has it. A namespace declaration is one too.</summary>
public readonly record struct RawAttr(string Prefix, string LocalName, string Namespace, string Value);

/// <summary>A child element the model does not understand, with its whole XML.</summary>
public sealed record UnknownElement(string LocalName, string Xml);

/// <summary>What the model does not understand of a part and a save must keep.</summary>
public sealed class UnknownContent
{
    internal UnknownContent(IChangeOwner owner)
    {
        Elements = new TrackedList<UnknownElement>(owner);
        RootAttributes = new TrackedList<RawAttr>(owner);
    }

    /// <summary>The unknown children of the root element, in the order of the file.</summary>
    public TrackedList<UnknownElement> Elements { get; }

    /// <summary>The attributes of the root element, its namespace declarations included.</summary>
    public TrackedList<RawAttr> RootAttributes { get; }

    internal void FillFrom(UnknownContent other)
    {
        Elements.FillFrom(other.Elements);
        RootAttributes.FillFrom(other.RootAttributes);
    }
}
