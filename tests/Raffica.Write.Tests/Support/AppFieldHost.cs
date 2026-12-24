using Raffica.Write.Editing;
using Raffica.Write.Layout;
using Raffica.Write.Model;
using static Raffica.Write.Tests.Layout.PageTestKit;

namespace Raffica.Write.Tests.Support;

/// <summary>What the app's field host answers: the labels and note marks of the layout's own counter and the pages of a complete pages layout (the files of the Word check are made with it).</summary>
internal sealed class AppFieldHost(WordDocument document, DocumentLayout layout) : IFieldHost
{
    private readonly FieldLabels _labels = new(document);
    private readonly FieldPages _pages = new(document, layout);
    private readonly LineMeasure _measure = new(document, ShippedFonts);

    /// <summary>A host over a complete pages layout of its own.</summary>
    public static AppFieldHost Of(WordDocument document) => new(document, Finish(DocumentLayout.Create(document, ShippedFonts, new LayoutOptions())));

    public bool IsComplete => layout.IsComplete;

    public string? NumberLabel(Paragraph paragraph) => _labels.NumberLabel(paragraph);

    public string? ChapterNumber(Paragraph paragraph) => _labels.ChapterNumber(paragraph);

    public bool LabelEndsInTab(Paragraph paragraph) => _labels.LabelEndsInTab(paragraph);

    public LineGeometry MeasureLine(Paragraph paragraph, string text) => _measure.Measure(paragraph, text);

    public (int PageIndex, string PageText)? PageOf(TextPosition position) => position.Story.Kind == StoryKind.Body ? _pages.PageOf(position.Paragraph) : null;

    public long? PageSignature => _pages.Signature();

    public string? NoteMarkText(int noteId, NoteType type) => _labels.NoteMarkText(noteId, type);
}
