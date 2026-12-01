using System.Xml.Linq;
using Raffica.TestSupport;
using Raffica.Write.Docx;
using Raffica.Write.Editing;
using Raffica.Write.Layout;
using Raffica.Write.Model;
using Raffica.Write.Tests.Layout;
using Raffica.Write.Tests.Support;
using Xunit;

namespace Raffica.Write.Tests.Editing;

/// <summary>
/// Replace and replace all leave the content of a content control whose lock forbids editing it (<c>w:lock</c> <c>contentLocked</c> or <c>sdtContentLocked</c>), at any depth: the hit is found, not replaceable and counted as
/// skipped (milestone 4.5c). Typing there stays as it was.
/// </summary>
public sealed class ReplaceLockedContentTests
{
    private const string Styles = "<w:style w:type=\"paragraph\" w:default=\"1\" w:styleId=\"Normal\"><w:name w:val=\"Normal\"/></w:style>";

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private static string R(string text) => $"<w:r><w:t xml:space=\"preserve\">{text}</w:t></w:r>";

    private static string P(string inner) => $"<w:p>{inner}</w:p>";

    private static string Sdt(string properties, string inner) => $"<w:sdt><w:sdtPr>{properties}</w:sdtPr><w:sdtContent>{inner}</w:sdtContent></w:sdt>";

    private static string Lock(string value) => $"<w:lock w:val=\"{value}\"/>";

    private static string Table(string cell) => $"<w:tbl><w:tblPr/><w:tblGrid><w:gridCol w:w=\"3000\"/></w:tblGrid><w:tr><w:tc>{cell}</w:tc></w:tr></w:tbl>";

    private static TextEditor EditorOf(WordDocument document) => new(document, (_, _) => ProjectionHost.Plain, format: new LayoutEffectiveFormat(document));

    private static IReadOnlyList<SearchHit> Find(TextEditor editor, string text)
    {
        var run = editor.Search(new SearchQuery(text), SearchScope.BodyAndNotes);
        while (!run.IsDone)
        {
            run.Step(50);
        }

        return run.Hits;
    }

    private static string Dump(WordDocument document) => ModelSnapshot.Of(document).ToString(SaveOptions.DisableFormatting);

    private static string AllText(WordDocument document) =>
        string.Join("|", BookmarkOperations.ParagraphsOf(document.Body.Blocks).Select(p => ParagraphProjection.Build(p, ProjectionHost.Plain).Text));

    /// <summary>A body with one "ab" that a lock holds, at each place and depth.</summary>
    public static TheoryData<string, string> Held()
    {
        var data = new TheoryData<string, string>();
        foreach (var value in new[] { "contentLocked", "sdtContentLocked" })
        {
            var locked = Lock(value);
            data.Add(value + " inline", P(Sdt(locked, R("ab"))));
            data.Add(value + " block", Sdt(locked, P(R("ab"))));
            data.Add(value + " inline in an inline", P(Sdt(locked, Sdt(string.Empty, R("ab")))));
            data.Add(value + " inline in an unlocked inline", P(Sdt(Lock("unlocked"), Sdt(locked, R("ab")))));
            data.Add(value + " link in an inline", P(Sdt(locked, "<w:hyperlink w:anchor=\"x\">" + R("ab") + "</w:hyperlink>")));
            data.Add(value + " insertion in an inline", P(Sdt(locked, "<w:ins w:id=\"1\" w:author=\"A\">" + R("ab") + "</w:ins>")));
            data.Add(value + " inline in a link", P("<w:hyperlink w:anchor=\"x\">" + Sdt(locked, R("ab")) + "</w:hyperlink>"));
            data.Add(value + " unlocked block in a block", Sdt(locked, Sdt(Lock("unlocked"), P(R("ab")))));
            data.Add(value + " block in an unlocked block", Sdt(string.Empty, Sdt(locked, P(R("ab")))));
            data.Add(value + " table in a block", Sdt(locked, Table(P(R("ab")))));
            data.Add(value + " block in a cell", Table(Sdt(locked, P(R("ab")))));
            data.Add(value + " inline in a block in a block", Sdt(locked, P(Sdt(string.Empty, R("ab")))));
            data.Add(value + " inline in a cell in a table in a block", Sdt(string.Empty, Table(P(Sdt(locked, R("ab"))))));
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Held))]
    public void AHitInLockedContentIsFoundSkippedAndLeft(string what, string body)
    {
        // One hit in front of the locked one and one behind it, which are replaced.
        var document = LayoutModel.Document(P(R("ab first")) + body + P(R("ab last")), LayoutModel.StylesPart(Styles));
        var editor = EditorOf(document);
        var original = Dump(document);
        var hits = Find(editor, "ab");
        Assert.Equal([true, false, true], hits.Select(h => h.Replaceable).ToArray());
        Assert.NotNull(editor.RangeOf(hits[1]));

        // A hit that claims to be replaceable is refused too.
        var forged = hits[1] with { Replaceable = true };
        Assert.Null(editor.Replace(hits[1], "xy"));
        Assert.Null(editor.Replace(forged, "xy"));
        Assert.Equal(original, Dump(document));
        Assert.False(editor.History.CanUndo);

        var result = editor.ReplaceAll([hits[0], forged, hits[2]], "xy");

        Assert.True((2, 1) == (result.Replaced, result.Skipped), $"{what}: {result.Replaced} replaced, {result.Skipped} skipped");
        Assert.Equal("xy first|ab|xy last", AllText(document));
        Assert.NotNull(editor.History.Undo());
        Assert.Equal(original, Dump(document));
    }

    [Theory]
    [InlineData("<w:lock w:val=\"unlocked\"/>")]
    [InlineData("<w:lock w:val=\"sdtLocked\"/>")]
    [InlineData("<w:showingPlcHdr/>")]
    [InlineData("<w:dataBinding w:xpath=\"/a\" w:storeItemID=\"{00000000-0000-0000-0000-000000000000}\"/>")]
    [InlineData("<w:text/>")]
    [InlineData("")]
    public void ContentThatNoLockHoldsIsReplaced(string properties)
    {
        var document = LayoutModel.Document(P(Sdt(properties, R("ab"))) + Sdt(properties, P(R("ab"))), LayoutModel.StylesPart(Styles));
        var editor = EditorOf(document);

        var result = editor.ReplaceAll(Find(editor, "ab"), "xy");

        Assert.Equal((2, 0), (result.Replaced, result.Skipped));
        Assert.Equal("xy|xy", AllText(document));
    }

    // A control beside the hit locks only its own content.
    [Fact]
    public void TextBesideALockedControlIsReplaced()
    {
        var document = LayoutModel.Document(P(R("ab ") + Sdt(Lock("contentLocked"), R("ab")) + R(" ab")), LayoutModel.StylesPart(Styles));
        var editor = EditorOf(document);
        var hits = Find(editor, "ab");

        Assert.Equal([true, false, true], hits.Select(h => h.Replaceable).ToArray());
        var result = editor.ReplaceAll(hits, "xy");

        Assert.Equal((2, 1), (result.Replaced, result.Skipped));
        Assert.Equal("xy ab xy", AllText(document));
    }

    // Typing in a locked control is as it was; only replace skips it.
    [Fact]
    public void TypingInLockedContentIsAsBefore()
    {
        var document = LayoutModel.Document(Sdt(Lock("sdtContentLocked"), P(R("ab"))), LayoutModel.StylesPart(Styles));
        var editor = EditorOf(document);
        var paragraph = BookmarkOperations.ParagraphsOf(document.Body.Blocks).Single();
        var at = new TextPosition(StoryRef.Body, paragraph, 1);

        Assert.NotEmpty(editor.InsertText(new TextRange(at, at), "x").Changes);

        Assert.Equal("axb", AllText(document));
    }

    // A control around a row or a cell is content the model keeps without reading: nothing in it is searched, locked or not.
    [Fact]
    public void RowsAndCellsInAControlAreNotSearched()
    {
        var cell = "<w:tc>" + P(R("ab")) + "</w:tc>";
        var table = "<w:tbl><w:tblPr/><w:tblGrid><w:gridCol w:w=\"3000\"/></w:tblGrid>" + Sdt(Lock("contentLocked"), "<w:tr>" + cell + "</w:tr>") + "<w:tr>" + Sdt(Lock("contentLocked"), cell) + cell + "</w:tr></w:tbl>";
        var document = LayoutModel.Document(table + P(R("end")), LayoutModel.StylesPart(Styles));

        Assert.True(Assert.Single(Find(EditorOf(document), "ab")).Replaceable);
    }

    [Fact]
    public async Task ReplaceAllSavesTheLockedContentAsItWas()
    {
        using var folder = new TempFolder();
        var path = folder.File("source.docx");
        DocxBuilder.WithStyles(path, P(R("ab open")) + Sdt(Lock("sdtContentLocked"), P(R("ab block"))) + P(R("ab ") + Sdt(Lock("contentLocked"), R("ab inline"))), LayoutModel.StylesPart(Styles));
        using var file = DocxFile.Open(path);
        var editor = EditorOf(file.Model);
        var original = Dump(file.Model);

        var result = editor.ReplaceAll(Find(editor, "ab"), "xy");

        Assert.Equal((2, 2), (result.Replaced, result.Skipped));
        await file.SaveAsync(folder.File("replaced.docx"), Cancel);
        using (var reopened = DocxFile.Open(folder.File("replaced.docx")))
        {
            Assert.Equal("xy open|ab block|xy ab inline", AllText(reopened.Model));
            Assert.True(XNode.DeepEquals(ModelSnapshot.Of(file.Model), ModelSnapshot.Of(reopened.Model)));
        }

        Assert.NotNull(editor.History.Undo());
        Assert.Equal(original, Dump(file.Model));
    }
}
