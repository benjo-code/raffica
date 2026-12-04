using System.Xml.Linq;
using Raffica.Write.Model;

namespace Raffica.Write.Editing;

/// <summary>
/// The text of a comment, as the comments pane shows and edits it. Nothing here changes the comment. A comment is <em>plain</em> when Write's own text edit (a new text, one paragraph for each line) loses nothing the
/// comment holds: only paragraphs of text and tabs, with no formatting a reader can see (a line break is not plain: a rewrite would make it a paragraph break and change the last paragraph, which is the key of the thread). Anything else (a link, a field, a picture, a table, a tracked change, a bookmark, bold, a colour, a paragraph
/// property) makes the comment read-only: it is shown but never rewritten.
/// </summary>
public static class CommentText
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";

    // Run properties that only choose the face and size of the comment text (the pane shows its own, and Word's comment styles decide the rest). They are neutral ON ONE CONDITION: a rewrite of the text (the comment
    // operations of Task 4, SetCommentText) must give every new run the run properties of the FIRST text run it replaces, so a LibreOffice comment keeps its font and size. A language (w:lang) and w:noProof change what
    // a reader or the proofing sees, so they are not neutral: a comment that holds one is read-only.
    private static readonly HashSet<string> s_typography = new(StringComparer.Ordinal) { "rFonts", "sz", "szCs", "kern" };

    private static readonly HashSet<string> s_switches = new(StringComparer.Ordinal)
    {
        "b", "bCs", "i", "iCs", "caps", "smallCaps", "strike", "dstrike", "outline", "shadow", "emboss", "imprint", "vanish", "webHidden", "specVanish", "snapToGrid", "rtl", "cs",
    };

    /// <summary>The paragraphs of the comment in order (a table or a content control is read through, so a read-only comment is still readable). A tab is <c>\t</c> and a line break inside a paragraph is <c>\n</c>.</summary>
    public static IReadOnlyList<string> Paragraphs(Comment comment)
    {
        ArgumentNullException.ThrowIfNull(comment);
        var result = new List<string>();
        foreach (var paragraph in BookmarkOperations.ParagraphsOf(comment.Content.Blocks))
        {
            // A picture, a note reference or a placeholder is the object character: it has no text here.
            result.Add(ParagraphProjection.Build(paragraph, ProjectionHost.Plain).Text.Replace(ParagraphProjection.ObjectChar.ToString(), string.Empty, StringComparison.Ordinal));
        }

        return result;
    }

    /// <summary>The paragraphs joined by <c>\n</c>; no paragraph is the empty text.</summary>
    public static string PlainText(Comment comment) => string.Join('\n', Paragraphs(comment));

    /// <summary>True when a new text can replace the content of the comment without losing anything it holds (see the type).</summary>
    public static bool IsPlain(Comment comment)
    {
        ArgumentNullException.ThrowIfNull(comment);
        var content = comment.Content;
        if (content.LeadingContent.Count > 0 || content.TrailingContent.Count > 0)
        {
            return false;
        }

        for (var i = 0; i < content.Blocks.Count; i++)
        {
            if (content.Blocks[i] is not Paragraph paragraph || !IsPlain(paragraph, i == 0))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsPlain(Paragraph paragraph, bool first)
    {
        if (paragraph.SectionBreak is not null || !ParagraphPropertiesAreNeutral(paragraph.Properties))
        {
            return false;
        }

        var seenRun = false;
        foreach (var inline in paragraph.Inlines)
        {
            if (inline is not Run run)
            {
                return false;
            }

            // The first run of the first paragraph may be Word's reference to its own comment (the annotation mark, in the style Word gives it).
            var reference = first && !seenRun && run.Content.Count > 0 && run.Content[0] is UnknownRunContent { Content.Element.Name.LocalName: "annotationRef" };
            seenRun = true;
            if (!RunIsPlain(run, reference))
            {
                return false;
            }
        }

        return true;
    }

    private static bool RunIsPlain(Run run, bool reference)
    {
        foreach (var property in run.Properties.Children)
        {
            if (!(reference && property.Name == W + "rStyle") && !IsNeutral(property))
            {
                return false;
            }
        }

        for (var i = 0; i < run.Content.Count; i++)
        {
            var allowed = run.Content[i] switch
            {
                TextContent or TabContent => true,
                UnknownRunContent { Content.Element.Name.LocalName: "annotationRef" } => reference && i == 0,
                _ => false,
            };
            if (!allowed)
            {
                return false;
            }
        }

        return true;
    }

    // Only the paragraph's style and the properties of its mark: any other property (alignment, indent, numbering, spacing) is formatting.
    private static bool ParagraphPropertiesAreNeutral(PropertyBag properties)
    {
        foreach (var child in properties.Children)
        {
            if (child.Name == W + "pStyle")
            {
                continue;
            }

            if (child.Name == W + "rPr" && child.Elements().All(IsNeutral))
            {
                continue;
            }

            return false;
        }

        return true;
    }

    private static bool IsNeutral(XElement property)
    {
        if (property.Name.Namespace != W)
        {
            return false;
        }

        var name = property.Name.LocalName;
        var value = (string?)property.Attribute(W + "val");
        if (s_typography.Contains(name))
        {
            return true;
        }

        return name switch
        {
            _ when s_switches.Contains(name) => value is "0" or "false" or "off",
            "u" => value == "none",
            "vertAlign" => value == "baseline",
            "em" => value == "none",
            "color" => value == "auto",
            "spacing" or "position" => value == "0",
            "w" => value == "100",
            _ => false,
        };
    }
}
