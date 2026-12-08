using System.Globalization;
using System.Text;
using System.Xml.Linq;
using Raffica.TestSupport;
using Raffica.Write.Docx;
using Raffica.Write.Editing;
using Raffica.Write.Model;

namespace Raffica.Write.Tests.Support;

/// <summary>
/// The cases Word recorded for line and page breaks (<c>TestData/Word45c</c>, made by <c>tools/word-link-probe.ps1</c>): the body of every step, where Word's caret was and how many pages the
/// document had. Run splits and revision save ids are not part of what Word does, so <see cref="Canonical"/> leaves them out of a comparison.
/// </summary>
internal static class WordBreakFixtures
{
    private static readonly XNamespace W = XmlSnippets.W;

    /// <summary>One step of a case: what the document looked like and where the caret was after it.</summary>
    public sealed record Step(XElement Body, IReadOnlyList<XElement> Styles, int CaretParagraph, int CaretOffset, int Pages, int[] ParagraphPages);

    public static Step Load(string name, string step)
    {
        var document = XDocument.Load(Path.Combine(TestData.Root, "tests", "Raffica.Write.Tests", "TestData", "Word45c", name + ".xml"));
        var found = document.Root!.Elements("step").Single(e => (string?)e.Attribute("name") == step);
        int Number(string attribute) => int.TryParse((string?)found.Attribute(attribute), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value : 0;
        var pages = ((string?)found.Attribute("paragraphPages") ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(p => int.Parse(p, CultureInfo.InvariantCulture)).ToArray();
        return new Step(found.Element(W + "body")!, found.Descendants(W + "style").ToList(), Number("caretParagraph"), Number("caretOffset"), Number("pages"), pages);
    }

    /// <summary>The body XML (inside the body element) of a step, ready for a document builder.</summary>
    public static string BodyXml(Step step) => string.Concat(step.Body.Elements().Select(e => e.ToString(SaveOptions.DisableFormatting)));

    /// <summary>The styles part of a step's document: the styles the step names, with Word's default paragraph style <c>Standard</c> when the step does not name it.</summary>
    public static string StylesPart(Step step)
    {
        var styles = new StringBuilder();
        if (!step.Styles.Any(s => (string?)s.Attribute(W + "styleId") == "Standard"))
        {
            styles.Append("<w:style w:type=\"paragraph\" w:default=\"1\" w:styleId=\"Standard\"><w:name w:val=\"Normal\"/></w:style>");
        }

        foreach (var style in step.Styles)
        {
            styles.Append(style.ToString(SaveOptions.DisableFormatting));
        }

        return $"<w:styles xmlns:w=\"{XmlSnippets.W}\">{styles}</w:styles>";
    }

    /// <summary>The document of a step as an opened file.</summary>
    public static DocxFile Open(Step step)
    {
        using var folder = new TempFolder();
        var path = folder.File("case.docx");
        DocxBuilder.WithStylesAndNumbering(path, BodyXml(step), StylesPart(step), $"<w:numbering xmlns:w=\"{XmlSnippets.W}\"><w:abstractNum w:abstractNumId=\"0\"><w:lvl w:ilvl=\"0\"><w:start w:val=\"1\"/><w:numFmt w:val=\"decimal\"/><w:lvlText w:val=\"%1.\"/></w:lvl></w:abstractNum><w:num w:numId=\"1\"><w:abstractNumId w:val=\"0\"/></w:num></w:numbering>");
        return DocxFile.Open(File.ReadAllBytes(path));
    }

    /// <summary>The position of Word's caret in a document: the paragraph counted from 1 over the body and the offset in it.</summary>
    public static TextPosition At(WordDocument document, int paragraph, int offset) =>
        new(StoryRef.Body, ModelWalk.Blocks(document.Body.Blocks).OfType<Paragraph>().ElementAt(paragraph - 1), offset);

    /// <summary>The body of a saved main part in the form two documents are compared in: elements and attributes, adjacent runs of equal formatting joined, no revision ids, no body section properties.</summary>
    public static string Canonical(byte[] mainPart)
    {
        using var stream = new MemoryStream(mainPart);
        return Canonical(XDocument.Load(stream).Root!.Element(W + "body")!);
    }

    public static string Canonical(XElement body)
    {
        var copy = new XElement(body);
        copy.Elements(W + "sectPr").Remove();
        foreach (var paragraph in copy.Descendants(W + "p").ToList())
        {
            Join(paragraph);
        }

        var text = new StringBuilder();
        Write(text, copy, 0);
        return text.ToString();
    }

    private static void Join(XElement container)
    {
        foreach (var inner in container.Elements().Where(e => e.Name != W + "r" && e.Name != W + "pPr").ToList())
        {
            Join(inner.Element(W + "sdtContent") ?? inner);
        }

        XElement? previous = null;
        foreach (var run in container.Elements().ToList())
        {
            if (run.Name != W + "r")
            {
                previous = null;
                continue;
            }

            if (previous is not null && Properties(previous) == Properties(run))
            {
                previous.Add(run.Elements().Where(e => e.Name != W + "rPr"));
                run.Remove();
            }
            else
            {
                previous = run;
            }
        }

        foreach (var run in container.Elements(W + "r"))
        {
            XElement? last = null;
            foreach (var child in run.Elements().ToList())
            {
                if (child.Name == W + "t" && last is not null)
                {
                    last.Value += child.Value;
                    child.Remove();
                }
                else
                {
                    last = child.Name == W + "t" ? child : null;
                }
            }
        }
    }

    private static string Properties(XElement run)
    {
        var text = new StringBuilder();
        if (run.Element(W + "rPr") is { } properties)
        {
            Write(text, properties, 0);
        }

        return text.ToString();
    }

    private static void Write(StringBuilder text, XElement element, int depth)
    {
        if ((element.Name == W + "pPr" || element.Name == W + "rPr") && !element.HasElements)
        {
            return;
        }

        text.Append(' ', depth).Append(element.Name.LocalName);
        foreach (var attribute in element.Attributes().Where(a => !a.IsNamespaceDeclaration && a.Name.Namespace != XNamespace.Xml && !a.Name.LocalName.StartsWith("rsid", StringComparison.Ordinal) && a.Name.LocalName is not ("paraId" or "textId")).OrderBy(a => a.Name.LocalName, StringComparer.Ordinal))
        {
            text.Append(' ').Append(attribute.Name.LocalName).Append('=').Append(attribute.Value);
        }

        if (!element.HasElements && element.Value.Length > 0)
        {
            text.Append(" '").Append(element.Value).Append('\'');
        }

        text.Append('\n');
        foreach (var child in element.Elements())
        {
            Write(text, child, depth + 1);
        }
    }
}
