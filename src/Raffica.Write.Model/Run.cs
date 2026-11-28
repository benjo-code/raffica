namespace Raffica.Write.Model;

/// <summary>A <c>w:r</c>: run properties and the content in order.</summary>
public sealed class Run : Inline
{
    public PropertyBag Properties { get; } = new(PropertyKind.Run);

    public IList<RunContent> Content { get; } = new List<RunContent>();

    public override Run Clone()
    {
        var copy = new Run();
        Properties.CopyStateTo(copy.Properties);
        CopyAttributesTo(copy);
        // By index, here and in the other clones: a step copies hundreds of blocks, and an enumerator of an IList is a new object each time.
        for (var i = 0; i < Content.Count; i++)
        {
            copy.Content.Add(Content[i].Clone());
        }

        return copy;
    }
}
