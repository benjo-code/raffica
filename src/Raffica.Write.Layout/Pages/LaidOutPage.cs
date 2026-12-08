using Raffica.Write.Model;

namespace Raffica.Write.Layout;

/// <summary>Which body block fills a vertical range of a page (for <see cref="DocumentLayout.BlockAt"/>).</summary>
internal readonly record struct BlockSpan(int BodyIndex, float Top, float Bottom);

/// <summary>
/// One finished page (or, in the writing view, one strip of the text). Immutable once published, so any thread may read it while
/// the layout goes on.
/// </summary>
public sealed class LaidOutPage
{
    internal LaidOutPage(int index, string number, float width, float height, bool isStrip, PageItem[] items, string text, BlockSpan[] spans, bool isProvisional = false, TextLine[]? textLines = null, ChromeInfo? chrome = null, ObjectMap? objects = null)
    {
        Objects = objects ?? ObjectMap.Empty;
        Chrome = chrome;
        IsProvisional = isProvisional;
        ItemArray = items;
        Index = index;
        Number = number;
        Width = width;
        Height = height;
        IsStrip = isStrip;
        Items = items;
        Text = text;
        Spans = spans;
        TextLines = textLines ?? [];
    }

    /// <summary>The position in the document, from 0.</summary>
    public int Index { get; }

    /// <summary>The page number as printed: <c>"1"</c>, <c>"iii"</c>, <c>"C"</c>, after the restart and format of the section.</summary>
    public string Number { get; }

    public float Width { get; }

    public float Height { get; }

    /// <summary>True in the writing view: no paper, no margins, no header or footer; <see cref="Height"/> is the height of the text in the strip.</summary>
    public bool IsStrip { get; }

    public IReadOnlyList<PageItem> Items { get; }

    /// <summary>
    /// True for a page whose header or footer shows a page count (NUMPAGES, SECTIONPAGES) that was not known when it was published: it
    /// shows "…" there, and the layout replaces it by a final page object (this one stays as it is). False on the replacement and on
    /// every page of a document without such fields. See <see cref="DocumentLayout.Revision"/>.
    /// </summary>
    public bool IsProvisional { get; }

    internal PageItem[] ItemArray { get; }

    /// <summary>
    /// The pictures and tables of the body on this page, in page space (see <see cref="ObjectMap"/>); the shared <see cref="ObjectMap.Empty"/> for a page with
    /// none. Immutable like the page: a retained old page keeps the map it was made with, and a replacement page (a provisional one made final, a page whose header
    /// changed) carries the body's map over unchanged.
    /// </summary>
    public ObjectMap Objects { get; }

    /// <summary>
    /// The type of the header and footer parts the layout used for this page (the first-page parts, the even-page parts or the default ones), as it decided it from the section's different first page, the left and right pages
    /// flag and the page's own number; null for a page made without page chrome (a strip of the writing view). A reader that needs to know which part a page shows asks the page, never re-derives it.
    /// </summary>
    public HeaderFooterType? ChromeType => Chrome?.Type;

    /// <summary>The number of the page as a value (the number that <see cref="Number"/> prints in the format of its section, after a restart); null for a page made without page chrome.</summary>
    public int? NumberValue => Chrome?.Number;

    /// <summary>Where the header and footer sit in this page and what they were made with; null for a page made without page chrome (a strip of the writing view).</summary>
    internal ChromeInfo? Chrome { get; }

    /// <summary>
    /// The text of the page for the corpus comparison: the label of a numbered paragraph, a space, then the lines of each paragraph,
    /// one line per row, joined by <c>\n</c>. The hyphen that automatic hyphenation draws at a line end is not part of the text
    /// (the glyph run has <see cref="GlyphRun.IsHyphen"/> and an empty text range), so "hyphen" and "ation" appear without the "-"
    /// that Word's PDF text has; a comparison must account for it. Ghost text of the markup (deleted text shown in the layout, see <see cref="DocumentLayout.Markup"/>) is
    /// no text of the page either, but it can move words to another line, so with the markup on the rows (the line breaks) can differ from those of the accepted text while the words
    /// stay the same. A glyph run of ghost text has a real layout text range (it takes room in the paragraph's flat text): a consumer that reads <see cref="GlyphRun.TextStart"/> or
    /// <see cref="GlyphRun.TextEnd"/> must skip the runs with <see cref="GlyphRun.IsGhost"/> (like those of a hyphen).
    /// </summary>
    public string Text { get; }

    internal BlockSpan[] Spans { get; }

    /// <summary>The line records of the page in reading order (header, body, notes, footer): the way back from what is drawn to the model.</summary>
    internal TextLine[] TextLines { get; }

    // A page of more lines than this answers HostOf from a list made on the first question; a page of ordinary text has far fewer and is searched, which allocates nothing.
    private const int SearchedLines = 256;

    private Dictionary<(Paragraph Paragraph, StoryRef Story), IProjectionHost>? _hosts;

    /// <summary>The projection host of the first line of the paragraph on this page, or null when the page shows no such line.</summary>
    internal IProjectionHost? HostOf(StoryRef story, Paragraph paragraph)
    {
        if (TextLines.Length <= SearchedLines)
        {
            foreach (var line in TextLines)
            {
                if (ReferenceEquals(line.Paragraph, paragraph) && line.Story == story && line.Host is { } host)
                {
                    return host;
                }
            }

            return null;
        }

        // The page does not change, so a second maker of the list only does the work again. Without the list, asking for every paragraph of a page of very many lines costs the square of their number.
        var hosts = Volatile.Read(ref _hosts);
        if (hosts is null)
        {
            hosts = [];
            foreach (var line in TextLines)
            {
                if (line.Host is { } host)
                {
                    hosts.TryAdd((line.Paragraph, line.Story), host);
                }
            }

            Volatile.Write(ref _hosts, hosts);
        }

        return hosts.GetValueOrDefault((paragraph, story));
    }
}
