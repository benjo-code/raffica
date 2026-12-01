using System.Xml.Linq;
using Raffica.Write.Model;

namespace Raffica.Write.Editing;

/// <summary>The character style of a link: the built-in style <c>Hyperlink</c>, found by name as the built-in styles of the fields are (<see cref="FieldStyles"/>), never by id.</summary>
internal static class LinkStyle
{
    private const string Name = "Hyperlink";

    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";

    /// <summary>The id of the first character style named <c>Hyperlink</c> (in any case) that is not a custom one, or null when the document has none.</summary>
    public static string? Find(WordDocument document)
    {
        foreach (var style in document.Styles?.Styles ?? [])
        {
            if (IsCharacterStyle(style) && style.Id.Length > 0 && string.Equals(style.Name, Name, StringComparison.OrdinalIgnoreCase) && !FieldStyles.IsCustom(style))
            {
                return style.Id;
            }
        }

        return null;
    }

    /// <summary>
    /// Adds the style to the style sheet, in the shape Word gives it, when the document has none. Returns the change a step records (old and new are equal clones: the style is made in place) or null when the style exists or the
    /// document has no style sheet; <paramref name="styleId"/> is the id the runs of a link take (null without a style sheet).
    /// </summary>
    public static StyleChange? Ensure(WordDocument document, out string? styleId)
    {
        styleId = Find(document);
        if (styleId is not null || document.Styles is not { } sheet)
        {
            return null;
        }

        // The id Hyperlink may be taken by another style: the link style then gets the first free Hyperlink1, Hyperlink2, ...
        var id = new FieldStyles(document).FreeId(Name);
        var based = sheet.Styles.FirstOrDefault(s => IsCharacterStyle(s) && s.IsDefault && s.Id.Length > 0)?.Id;
        var style = new Style { Id = id, Type = "character", Name = Name, BasedOn = based };
        style.RunProperties.Set(W + "color", new XElement(W + "color", new XAttribute(W + "val", "467886"), new XAttribute(W + "themeColor", "hyperlink")));
        style.RunProperties.Set(W + "u", new XElement(W + "u", new XAttribute(W + "val", "single")));
        style.KeptChildren.Add(new KeptChild(OrderedElement.NewPosition, new UnknownContent(new XElement(W + "uiPriority", new XAttribute(W + "val", "99")))));
        style.KeptChildren.Add(new KeptChild(OrderedElement.NewPosition, new UnknownContent(new XElement(W + "unhideWhenUsed"))));
        sheet.Styles.Add(style);
        styleId = id;
        return new StyleChange(style.Clone(), style.Clone());
    }

    private static bool IsCharacterStyle(Style style) => string.Equals(style.Type, "character", StringComparison.OrdinalIgnoreCase);
}
