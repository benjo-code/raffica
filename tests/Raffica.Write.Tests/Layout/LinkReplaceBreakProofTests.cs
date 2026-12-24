using System.Globalization;
using System.Xml.Linq;
using Raffica.Write.Docx;
using Raffica.Write.Editing;
using Raffica.Write.Layout;
using Raffica.Write.Model;
using Raffica.Write.Tests.Support;
using Xunit;
using TextPosition = Raffica.Write.Model.TextPosition;

namespace Raffica.Write.Tests.Layout;

/// <summary>
/// The first acceptance criterion of milestone 4.5c, command by command: after every link, replace and break command, after its undo and after its redo, the incremental layout equals a full layout, the body of a recovery copy
/// (written from the warm block cache) equals a full write, and the saved file read again gives the same model, the addresses of the links included.
/// </summary>
public sealed class LinkReplaceBreakProofTests
{
    private const string Address = "https://example.org/address";
    private const string Other = "https://example.org/other#part";
    private const string Linked = "an address";

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    public static TheoryData<string> Commands() => new()
    {
        "link-wrap", "link-replace-text", "link-at-caret", "link-new-style", "link-heading", "link-bookmark", "link-edit-text", "link-edit-address", "link-edit-to-place", "link-remove",
        "replace-one", "replace-in-link", "replace-all", "replace-all-empty",
        "line-break", "line-break-selection", "line-break-across", "line-break-control",
        "page-break-start", "page-break-middle", "page-break-end", "page-break-empty", "page-break-selection", "page-break-across", "page-break-control", "page-break-document-end",
    };

    private static string Run(string text) => $"<w:r><w:t xml:space=\"preserve\">{text}</w:t></w:r>";

    private static string P(string inner) => $"<w:p>{inner}</w:p>";

    // A document of several pages: a heading, a bookmark, paragraphs to link and break, hits in the body, a table cell and a content control, an empty paragraph and many paragraphs no command touches.
    private static string Body()
    {
        var filler = string.Concat(Enumerable.Range(1, 160).Select(n => P(Run(string.Create(CultureInfo.InvariantCulture, $"Filler {n}: the river runs past the old mill until the evening falls on the valley.")))));
        return "<w:p><w:pPr><w:pStyle w:val=\"berschrift1\"/></w:pPr>" + Run("Chapter") + "</w:p>"
            + P("<w:bookmarkStart w:id=\"0\" w:name=\"x\"/>" + Run("A marked place.") + "<w:bookmarkEnd w:id=\"0\"/>")
            + P(Run("Here is " + Linked + " to change."))
            + P(Run("plain words ") + "<w:r><w:rPr><w:b/></w:rPr><w:t>and bold</w:t></w:r>")
            + P(Run("A needle in the middle, and a needle again."))
            + "<w:tbl><w:tblPr/><w:tblGrid><w:gridCol w:w=\"3000\"/></w:tblGrid><w:tr><w:tc>" + P(Run("A needle in a cell.")) + "</w:tc></w:tr></w:tbl>"
            + "<w:sdt><w:sdtPr/><w:sdtContent>" + P(Run("A control with a needle inside.")) + "</w:sdtContent></w:sdt>"
            + "<w:p/>"
            + filler
            + P(Run("The needle at the end."));
    }

    [Theory]
    [MemberData(nameof(Commands))]
    public async Task TheCommandItsUndoAndItsRedoKeepLayoutRecoveryCopyAndSavedFile(string command)
    {
        using var folder = new TempFolder();
        var source = folder.File("source.docx");
        DocxBuilder.WithStyles(source, Body(), LayoutModel.StylesPart("<w:style w:type=\"paragraph\" w:styleId=\"berschrift1\"><w:name w:val=\"heading 1\"/></w:style>"));
        using var file = DocxFile.Open(source);
        var model = file.Model;
        var options = new LayoutOptions();
        var layout = DocumentLayout.Create(model, PageTestKit.ShippedFonts, options);
        await layout.LayOutRestAsync(null, Cancel);
        Assert.True(layout.LaidOutPages > 2);
        var format = new FormattingSteps.RefreshableFormat(model);
        var editor = new TextEditor(model, (s, p) => layout.ProjectionHost(s, p), format: format) { AcceptsAddress = a => a.StartsWith("https://", StringComparison.Ordinal) };

        async Task Bring(EditResult result)
        {
            if (result.Style is not null)
            {
                format.Invalidate();
                layout.Restyle(2);
            }
            else
            {
                foreach (var change in result.ChangesInApplyOrder())
                {
                    layout.ApplyEdit(change, 2);
                }
            }

            await layout.LayOutRestAsync(null, Cancel);
        }

        // What the commands work on, made before the command under test: a footnote with a hit and, but for the command that makes the link style, a link to change.
        var note = editor.InsertNote(At(Para(model, "The needle at the end."), 4), NoteType.Footnote)!;
        await Bring(note);
        await Bring(editor.InsertText(Caret(note.Caret), "A needle in a note."));
        if (command != "link-new-style")
        {
            var linked = Para(model, "Here is " + Linked + " to change.");
            await Bring(editor.InsertLink(Range(linked, 8, 8 + Linked.Length), Linked, new LinkDestination(Address, null))!);
        }

        file.SerialiseMainForTest(cached: true);
        file.SerialiseMainForTest(cached: true);
        Assert.Equal(0, file.LastSnapshotPass.Written);
        var before = Dump(model);

        async Task Check(EditResult? result, string label)
        {
            Assert.True(result is not null, label + ": the editor refused");
            Assert.True(result.Changes.Count > 0 || result.Style is not null, label + ": nothing changed");
            await Bring(result);
            LayoutOracle.AssertEqualToFull(layout, model, options, label);

            var cached = file.SerialiseMainForTest(cached: true);
            Assert.True(file.LastSnapshotPass.Reused > 0, label + ": the whole body was written again");
            Assert.True(cached.AsSpan().SequenceEqual(file.SerialiseMainForTest(cached: false)), label + ": the recovery copy's body differs from a full write");

            var saved = folder.File(label.Replace(' ', '-') + ".docx");
            await file.SaveAsync(saved, Cancel);
            using var reopened = DocxFile.Open(saved);
            Assert.True(Dump(model) == Dump(reopened.Model), label + ": the file read again gives another model");
            Assert.Equal(Links(model), Links(reopened.Model));
        }

        await Check(Apply(editor, model, command), command);
        var made = Dump(model);
        Assert.NotEqual(before, made);

        await Check(editor.History.Undo(), command + " undo");

        // An undo gives the document back, but for the link style the first link added: such a style stays, as the styles a first note or table adds do.
        if (command == "link-new-style")
        {
            Assert.Contains(model.Styles!.Styles, s => s.Name == "Hyperlink");
            Assert.NotEqual(before, Dump(model));
        }

        Assert.Equal(before, Dump(model, without: command == "link-new-style" ? "Hyperlink" : null));

        await Check(editor.History.Redo(), command + " redo");
        Assert.Equal(made, Dump(model));
    }

    private static EditResult? Apply(TextEditor editor, WordDocument model, string command)
    {
        var plain = Para(model, "plain words and bold");
        var needles = Para(model, "A needle in the middle, and a needle again.");
        var inControl = Para(model, "A control with a needle inside.");
        var empty = ModelWalk.Blocks(model.Body.Blocks).OfType<Paragraph>().First(p => TextOf(p).Length == 0);
        var heading = new LinkDestination(null, new LinkPlace(LinkPlaceKind.Heading, At(Para(model, "Chapter"), 0), null, "Chapter"));
        var web = new LinkDestination(Address, null);
        TextPosition InLink() => At(ModelWalk.Blocks(model.Body.Blocks).OfType<Paragraph>().Single(p => p.Inlines.OfType<Hyperlink>().Any()), 10);

        SearchHit Hit(string text, int index) => Hits(editor, text)[index];

        return command switch
        {
            "link-wrap" or "link-new-style" => editor.InsertLink(Range(plain, 0, 5), "plain", web),
            "link-replace-text" => editor.InsertLink(Range(plain, 6, 11), "other", web),
            "link-at-caret" => editor.InsertLink(Caret(At(plain, 3)), "new", web),
            "link-heading" => editor.InsertLink(Range(plain, 0, 5), "plain", heading),
            "link-bookmark" => editor.InsertLink(Range(plain, 0, 5), "plain", new LinkDestination(null, new LinkPlace(LinkPlaceKind.Bookmark, null, "x", "x"))),
            "link-edit-text" => editor.EditLink(InLink(), "a changed address", web),
            "link-edit-address" => editor.EditLink(InLink(), Linked, new LinkDestination(Other, null)),
            "link-edit-to-place" => editor.EditLink(InLink(), Linked, heading),
            "link-remove" => editor.RemoveLink(InLink()),
            "replace-one" => editor.Replace(Hit("needle", 1), "thread"),
            "replace-in-link" => editor.Replace(Hit("address", 0), "ADDRESS"),
            "replace-all" => editor.ReplaceAll(Hits(editor, "needle"), "much longer thread\twith a tab").Result,
            "replace-all-empty" => editor.ReplaceAll(Hits(editor, "needle"), string.Empty).Result,
            "line-break" => editor.InsertLineBreak(Caret(At(plain, 5))),
            "line-break-selection" => editor.InsertLineBreak(Range(plain, 2, 8)),
            "line-break-across" => editor.InsertLineBreak(new TextRange(At(plain, 2), At(needles, 3))),
            "line-break-control" => editor.InsertLineBreak(Caret(At(inControl, 5))),
            "page-break-start" => editor.InsertPageBreak(Caret(At(plain, 0))),
            "page-break-middle" => editor.InsertPageBreak(Caret(At(plain, 5))),
            "page-break-end" => editor.InsertPageBreak(Caret(At(plain, TextOf(plain).Length))),
            "page-break-empty" => editor.InsertPageBreak(Caret(At(empty, 0))),
            "page-break-selection" => editor.InsertPageBreak(Range(plain, 2, 8)),
            "page-break-across" => editor.InsertPageBreak(new TextRange(At(plain, 2), At(needles, 3))),
            "page-break-control" => editor.InsertPageBreak(Caret(At(inControl, 5))),
            _ => editor.InsertPageBreak(Caret(At(ModelWalk.Blocks(model.Body.Blocks).OfType<Paragraph>().Last(), TextOf(ModelWalk.Blocks(model.Body.Blocks).OfType<Paragraph>().Last()).Length))),
        };
    }

    private static List<SearchHit> Hits(TextEditor editor, string text)
    {
        var run = editor.Search(new SearchQuery(text), SearchScope.BodyAndNotes);
        while (!run.IsDone)
        {
            run.Step(500);
        }

        Assert.NotEmpty(run.Hits);
        return [.. run.Hits];
    }

    private static string TextOf(Paragraph paragraph) => ParagraphProjection.Build(paragraph, ProjectionHost.Plain).Text;

    // The paragraph of the body that reads so (a note reference counts as one object character, which is left out here).
    private static Paragraph Para(WordDocument model, string text) =>
        ModelWalk.Blocks(model.Body.Blocks).OfType<Paragraph>().Single(p => TextOf(p).Replace(ParagraphProjection.ObjectChar.ToString(), string.Empty, StringComparison.Ordinal).Replace("1", string.Empty, StringComparison.Ordinal) == text);

    private static TextPosition At(Paragraph paragraph, int offset) => new(StoryRef.Body, paragraph, offset);

    private static TextRange Range(Paragraph paragraph, int start, int end) => new(At(paragraph, start), At(paragraph, end));

    private static TextRange Caret(TextPosition at) => new(at, at);

    // The model as text; where a namespace is declared is not part of it (a part Write makes declares one at the element).
    private static string Dump(WordDocument model, string? without = null)
    {
        var snapshot = ModelSnapshot.Of(model);
        snapshot.Descendants().Attributes().Where(a => a.IsNamespaceDeclaration).Remove();
        if (without is not null)
        {
            snapshot.Descendants().Where(e => e.Name.LocalName == "style" && e.Attributes().Any(a => a.Name.LocalName == "styleId" && a.Value == without)).Remove();
        }

        return snapshot.ToString(SaveOptions.DisableFormatting);
    }

    // Every link of the body and the notes with the address its relationship names: the snapshot above holds the ids only.
    private static List<(string Story, string? Id, string? Anchor, string? Target)> Links(WordDocument model)
    {
        var stories = new List<(StoryRef Story, IEnumerable<Block> Blocks)> { (StoryRef.Body, model.Body.Blocks) };
        foreach (var note in model.Footnotes?.Notes ?? [])
        {
            stories.Add((new StoryRef(StoryKind.Note, note.Id.ToString(CultureInfo.InvariantCulture)), note.Content.Blocks));
        }

        return stories
            .SelectMany(s => ModelWalk.Blocks(s.Blocks).OfType<Paragraph>().SelectMany(p => ModelWalk.Inlines(p.Inlines)).OfType<Hyperlink>()
                .Select(l => (s.Story.Key ?? "body", l.RelationshipId, l.Anchor, l.RelationshipId is { } id ? model.Links.TargetOf(s.Story, id) : null)))
            .ToList();
    }
}
