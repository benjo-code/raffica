using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using Raffica.Write.Docx;
using Raffica.Write.Editing;
using Raffica.Write.Model;
using Raffica.Write.Tests.Support;
using Xunit;

namespace Raffica.Write.Tests;

/// <summary>New hyperlink addresses (<see cref="WordDocument.Links"/>) and what a save writes of them.</summary>
public sealed class LinkPartTests
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private static StoryRef Footnote(int id) => new(StoryKind.Note, id.ToString(System.Globalization.CultureInfo.InvariantCulture));

    private static StoryRef Endnote(int id) => new(StoryKind.Note, "endnote:" + id.ToString(System.Globalization.CultureInfo.InvariantCulture));

    private static StoryRef HeaderOrFooter(string id) => new(StoryKind.HeaderFooter, id);

    [Fact]
    public void AFilesAddressesAreReadPerPart()
    {
        using var folder = new TempFolder();
        var path = LinkFiles.Create(folder.File("links.docx"));
        using var file = DocxFile.Open(path);
        var links = file.Model.Links;

        Assert.Equal(LinkFiles.BodyTarget, links.TargetOf(StoryRef.Body, "rIdBody"));
        Assert.Equal(LinkFiles.HeaderTarget, links.TargetOf(HeaderOrFooter("rIdHeader"), "rIdHead"));
        Assert.Equal(LinkFiles.EndnoteTarget, links.TargetOf(Endnote(1), "rIdEnd"));
        Assert.Null(links.TargetOf(Footnote(1), "rIdEnd"));
        Assert.Null(links.TargetOf(StoryRef.Body, "rIdHead"));
        Assert.Null(links.TargetOf(StoryRef.Body, "rIdHeader"));
        Assert.Null(links.TargetOf(HeaderOrFooter("rIdNowhere"), "rIdHead"));
        Assert.Null(links.TargetOf(new StoryRef(StoryKind.Comment, "0"), "rIdBody"));
        Assert.False(file.Model.HasNewLinks);
        Assert.Empty(links.Added);

        using var withNotes = DocxFile.Open(LinkFiles.Create(folder.File("foot.docx"), footnoteLink: true));
        Assert.Equal(LinkFiles.FootnoteTarget, withNotes.Model.Links.TargetOf(Footnote(1), "rIdFoot"));
        Assert.Null(withNotes.Model.Links.TargetOf(StoryRef.Body, "rIdFoot"));
    }

    [Theory]
    [InlineData("body")]
    [InlineData("footnotes without rels")]
    [InlineData("created footnotes")]
    [InlineData("created endnotes")]
    [InlineData("header")]
    [InlineData("created footer")]
    public async Task ANewLinkIsWrittenAsAnExternalHyperlinkRelationshipAndReadBack(string where)
    {
        using var folder = new TempFolder();
        var source = LinkFiles.Create(folder.File("source.docx"), withFootnotes: where is not ("created footnotes" or "created endnotes"));
        var target = folder.File("saved.docx");
        const string Address = "https://example.org/new?a=1&b=2";
        StoryRef story;
        string id;
        using (var file = DocxFile.Open(source))
        {
            Paragraph paragraph;
            (story, paragraph) = LinkFiles.Place(file.Model, where);
            id = file.Model.Links.Add(story, Address);
            paragraph.Inlines.Add(LinkFiles.Link(id, "new link"));

            Assert.True(file.Model.HasNewLinks);
            Assert.Equal(Address, file.Model.Links.TargetOf(story, id));
            await file.SaveAsync(target, Cancel);
        }

        var part = LinkFiles.PartOf(target, story);
        var relationship = Assert.Single(LinkFiles.Relationships(target, part), r => r.Id == id);
        Assert.Equal((LinkFiles.HyperlinkType, Address, "External"), (relationship.Type, relationship.Target, relationship.Mode));
        using var reopened = DocxFile.Open(target);
        var key = story.Kind == StoryKind.HeaderFooter && where == "created footer" ? HeaderOrFooter(reopened.Model.Body.FinalSection!.HeaderFooterReferences.Single(r => r.Kind == HeaderFooterKind.Footer).RelationshipId) : story;
        Assert.Contains(LinkFiles.LinksOf(reopened.Model, key), l => l.RelationshipId == id);
        Assert.Equal(Address, reopened.Model.Links.TargetOf(key, id));
        Assert.False(reopened.Model.HasNewLinks);
    }

    [Theory]
    [InlineData("https://example.org/page#section")]
    [InlineData("https://example.org/page#one#two")]
    [InlineData("https://example.org/page#")]
    [InlineData("https://example.org/page?q=a&r=b#part-two")]
    [InlineData("mailto:someone@example.org?subject=A%20question")]
    [InlineData("https://example.org/Straße/日本?q=ä#ü")]
    [InlineData("https://bücher.example/%C3%A4")]
    [InlineData("HTTPS://Example.ORG:443/A/../b")]
    public async Task ATargetIsKeptExactlyAsWritten(string address)
    {
        using var folder = new TempFolder();
        var first = folder.File("first.docx");
        var second = folder.File("second.docx");
        string body;
        string foot;
        using (var file = DocxFile.Open(LinkFiles.Create(folder.File("source.docx"))))
        {
            var (_, paragraph) = LinkFiles.Place(file.Model, "body");
            body = file.Model.Links.Add(StoryRef.Body, address);
            paragraph.Inlines.Add(LinkFiles.Link(body, "a"));
            var (story, note) = LinkFiles.Place(file.Model, "footnotes without rels");
            foot = file.Model.Links.Add(story, address);
            note.Inlines.Add(LinkFiles.Link(foot, "b"));
            await file.SaveAsync(first, Cancel);
        }

        // A second save of the saved file, with a new part (the package layer then rewrites the relationships of the main part).
        using (var file = DocxFile.Open(first))
        {
            Assert.Equal(address, file.Model.Links.TargetOf(StoryRef.Body, body));
            Assert.Equal(address, file.Model.Links.TargetOf(Footnote(1), foot));
            LinkFiles.Place(file.Model, "created footer");
            await file.SaveAsync(second, Cancel);
        }

        using var reopened = DocxFile.Open(second);
        Assert.Equal(address, reopened.Model.Links.TargetOf(StoryRef.Body, body));
        Assert.Equal(address, reopened.Model.Links.TargetOf(Footnote(1), foot));
    }

    [Fact]
    public async Task ALinkNothingUsesWritesNothing()
    {
        using var folder = new TempFolder();
        var source = LinkFiles.Create(folder.File("source.docx"));
        var plain = folder.File("plain.docx");
        var unused = folder.File("unused.docx");
        using (var file = DocxFile.Open(source))
        {
            await file.SaveAsync(plain, Cancel);
        }

        using (var file = DocxFile.Open(source))
        {
            file.Model.Links.Add(StoryRef.Body, "https://example.org/unused");
            file.Model.Links.Add(Footnote(1), "https://example.org/unused");
            file.Model.Links.Add(HeaderOrFooter("rIdHeader"), "file:///never/written");
            await file.SaveAsync(unused, Cancel);
        }

        var expected = LinkFiles.Entries(plain);
        var actual = LinkFiles.Entries(unused);
        Assert.Equal(expected.Keys.Order(StringComparer.Ordinal), actual.Keys.Order(StringComparer.Ordinal));
        foreach (var (name, bytes) in expected)
        {
            Assert.True(bytes.AsSpan().SequenceEqual(actual[name]), name);
        }
    }

    [Fact]
    public async Task ALinkOfOnePartIsNotWrittenForAReferenceInAnother()
    {
        using var folder = new TempFolder();
        var target = folder.File("saved.docx");
        using var file = DocxFile.Open(LinkFiles.Create(folder.File("source.docx")));
        var id = file.Model.Links.Add(Footnote(1), "https://example.org/foot");
        LinkFiles.Place(file.Model, "body").Paragraph.Inlines.Add(LinkFiles.Link(id, "elsewhere"));

        await file.SaveAsync(target, Cancel);

        Assert.DoesNotContain(LinkFiles.Relationships(target, "word/document.xml"), r => r.Id == id);
        Assert.DoesNotContain(LinkFiles.Entries(target).Keys, k => k == "word/_rels/footnotes.xml.rels");
    }

    [Fact]
    public async Task ExistingRelationshipsStayByteForByteWhenNoLinkIsNew()
    {
        using var folder = new TempFolder();
        var source = LinkFiles.Create(folder.File("source.docx"), footnoteLink: true);
        var target = folder.File("saved.docx");
        using (var file = DocxFile.Open(source))
        {
            Assert.NotNull(file.Model.Links.TargetOf(StoryRef.Body, "rIdBody"));
            await file.SaveAsync(target, Cancel);
        }

        var before = LinkFiles.Entries(source);
        var after = LinkFiles.Entries(target);
        var relationships = before.Keys.Where(k => k.EndsWith(".rels", StringComparison.Ordinal)).ToList();
        Assert.Contains("word/_rels/document.xml.rels", relationships);
        Assert.Contains("word/_rels/footnotes.xml.rels", relationships);
        foreach (var name in relationships.Append("[Content_Types].xml"))
        {
            Assert.True(before[name].AsSpan().SequenceEqual(after[name]), name);
        }
    }

    [Fact]
    public async Task ANewLinkJoinsTheRelationshipsThePartHas()
    {
        using var folder = new TempFolder();
        var source = LinkFiles.Create(folder.File("source.docx"), footnoteLink: true);
        var target = folder.File("saved.docx");
        using (var file = DocxFile.Open(source))
        {
            foreach (var where in new[] { "body", "footnotes without rels", "header" })
            {
                var (story, paragraph) = LinkFiles.Place(file.Model, where);
                paragraph.Inlines.Add(LinkFiles.Link(file.Model.Links.Add(story, "https://example.org/added"), "added"));
            }

            await file.SaveAsync(target, Cancel);
        }

        foreach (var part in new[] { "word/document.xml", "word/footnotes.xml", "word/header1.xml" })
        {
            var before = LinkFiles.Relationships(source, part);
            var after = LinkFiles.Relationships(target, part);
            Assert.All(before, r => Assert.Contains(r, after));
            Assert.Equal(before.Count + 1, after.Count);
        }
    }

    [Fact]
    public async Task TwoSavesGiveTheSameRelationships()
    {
        using var folder = new TempFolder();
        var first = folder.File("first.docx");
        var second = folder.File("second.docx");
        var third = folder.File("third.docx");
        using var file = DocxFile.Open(LinkFiles.Create(folder.File("source.docx"), withFootnotes: false));
        foreach (var where in new[] { "body", "created footnotes", "header", "created footer" })
        {
            var (story, paragraph) = LinkFiles.Place(file.Model, where);
            paragraph.Inlines.Add(LinkFiles.Link(file.Model.Links.Add(story, "https://example.org/two"), "two"));
        }

        await file.SaveAsync(first, Cancel);
        await file.SaveAsync(second, Cancel);
        await file.SaveAsAsync(third, replaceExisting: false, Cancel);

        var names = LinkFiles.Entries(first).Keys.Where(k => k.EndsWith(".rels", StringComparison.Ordinal)).Order(StringComparer.Ordinal).ToList();
        foreach (var path in new[] { second, third })
        {
            Assert.Equal(names, LinkFiles.Entries(path).Keys.Where(k => k.EndsWith(".rels", StringComparison.Ordinal)).Order(StringComparer.Ordinal));
            foreach (var name in names.Where(n => n.StartsWith("word/", StringComparison.Ordinal)))
            {
                // The ids of the parts a save creates are made by the package layer, so only the relationships that point outside are compared.
                Assert.Equal(LinkFiles.External(first, name), LinkFiles.External(path, name));
            }
        }
    }

    [Fact]
    public async Task ARecoverySnapshotHoldsTheNewLink()
    {
        using var folder = new TempFolder();
        var copy = folder.File("copy.docx");
        var saved = folder.File("saved.docx");
        using var file = DocxFile.Open(LinkFiles.Create(folder.File("source.docx")));
        var added = new List<(StoryRef Story, string Id)>();
        foreach (var where in new[] { "body", "footnotes without rels", "header", "created footer" })
        {
            var (story, paragraph) = LinkFiles.Place(file.Model, where);
            var id = file.Model.Links.Add(story, "https://example.org/copy");
            paragraph.Inlines.Add(LinkFiles.Link(id, "copy"));
            added.Add((story, id));
        }

        await file.SaveSnapshotAsync(copy, Cancel);
        await file.SaveAsync(saved, Cancel);

        foreach (var (story, id) in added)
        {
            foreach (var path in new[] { copy, saved })
            {
                Assert.Single(LinkFiles.Relationships(path, LinkFiles.PartOf(path, story)), r => r.Id == id && r.Target == "https://example.org/copy" && r.Mode == "External");
            }
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheLinksAreTakenWhileTheModelIsHeld(bool snapshot)
    {
        using var folder = new TempFolder();
        using var file = DocxFile.Open(LinkFiles.Create(folder.File("source.docx")));
        var (_, paragraph) = LinkFiles.Place(file.Model, "body");
        paragraph.Inlines.Add(LinkFiles.Link(file.Model.Links.Add(StoryRef.Body, "https://example.org/held"), "held"));

        // The body already names the id the late address will get: only the moment the links are taken keeps it out of this save.
        paragraph.Inlines.Add(LinkFiles.Link("rLink2", "late"));
        string? late = null;
        file.AfterModelRead = () => late = file.Model.Links.Add(StoryRef.Body, "https://example.org/late");
        var target = folder.File("saved.docx");
        await (snapshot ? file.SaveSnapshotAsync(target, Cancel) : file.SaveAsync(target, Cancel));

        Assert.Equal("rLink2", late);
        Assert.Contains("rLink2", System.Text.Encoding.UTF8.GetString(LinkFiles.Entries(target)["word/document.xml"]), StringComparison.Ordinal);
        var relationships = LinkFiles.Relationships(target, "word/document.xml");
        Assert.Contains(relationships, r => r.Id == "rLink1" && r.Target == "https://example.org/held");
        Assert.DoesNotContain(relationships, r => r.Id == "rLink2" || r.Target == "https://example.org/late");
    }

    [Fact]
    public async Task ManyNewLinksReadTheFilesRelationshipsOncePerPart()
    {
        using var folder = new TempFolder();
        var target = folder.File("many.docx");
        using var file = DocxFile.Open(LinkFiles.Create(folder.File("source.docx")));
        var model = file.Model;
        var links = model.Links;
        var targets = 0;
        var ids = 0;
        var readTargets = links.Existing!;
        var readIds = links.ExistingIds!;
        links.Existing = story =>
        {
            targets++;
            return readTargets(story);
        };
        links.ExistingIds = story =>
        {
            ids++;
            return readIds(story);
        };
        var copy = HeaderFooterParts.Create(model, HeaderFooterKind.Header, model.HeadersFooters["rIdHeader"].Content);
        model.Body.FinalSection!.HeaderFooterReferences.Add(new HeaderFooterReference(HeaderFooterKind.Header, HeaderFooterType.First, copy));
        var places = new[]
        {
            (Story: StoryRef.Body, Paragraph: (Paragraph)model.Body.Blocks[0]),
            (Story: Footnote(1), Paragraph: (Paragraph)model.Footnotes!.Find(1)!.Content.Blocks[0]),
            (Story: HeaderOrFooter(copy), Paragraph: (Paragraph)model.HeadersFooters[copy].Content.Blocks[0]),
        };

        // No wall-clock bound: the cost is pinned by the reads of the file, one per part whatever the number of links (the copy and the header it was copied from are two parts).
        const int Count = 3000;
        foreach (var (story, paragraph) in places)
        {
            var made = new HashSet<string>(StringComparer.Ordinal);
            for (var i = 0; i < Count; i++)
            {
                var address = "https://example.org/" + i.ToString(System.Globalization.CultureInfo.InvariantCulture);
                var id = links.Add(story, address);
                Assert.True(made.Add(id));
                Assert.Equal(id, links.Add(story, address));
                Assert.Equal(address, links.TargetOf(story, id));
                Assert.Null(links.TargetOf(story, "rIdNowhere"));
                paragraph.Inlines.Add(LinkFiles.Link(id, "x"));
            }
        }

        Assert.Equal(4, ids);
        Assert.Equal(4, targets);
        Assert.Equal(places.Length * Count, links.Added.Count);

        await file.SaveAsync(target, Cancel);

        foreach (var (story, _) in places)
        {
            Assert.Equal(Count, LinkFiles.Relationships(target, LinkFiles.PartOf(target, story)).Count(r => r.Id.StartsWith("rLink", StringComparison.Ordinal)));
        }
    }

    [Theory]
    [InlineData("rLink9223372036854775807", "rLink1")]
    [InlineData("rLink9223372036854775806", "rLink9223372036854775807")]
    [InlineData("rLink999999999999999999", "rLink1000000000000000000")]
    public async Task AHugeLinkNumberOfTheFileIsNeverMadeAgain(string first, string second)
    {
        using var folder = new TempFolder();
        var source = LinkFiles.Create(folder.File("source.docx"), bodyLinkId: first, otherRelationshipId: second);
        var target = folder.File("saved.docx");
        using var file = DocxFile.Open(source);
        var paragraph = LinkFiles.Place(file.Model, "body").Paragraph;
        var made = new List<string>();
        for (var i = 0; i < 3; i++)
        {
            var id = file.Model.Links.Add(StoryRef.Body, "https://example.org/" + i.ToString(System.Globalization.CultureInfo.InvariantCulture));
            made.Add(id);
            paragraph.Inlines.Add(LinkFiles.Link(id, "x"));
        }

        Assert.Equal(3, made.Distinct(StringComparer.Ordinal).Count());
        Assert.DoesNotContain(first, made);
        Assert.DoesNotContain(second, made);
        await file.SaveAsync(target, Cancel);
    }

    [Fact]
    public async Task ALinkAndAPictureInTheMainPartAreBothWritten()
    {
        using var folder = new TempFolder();
        var target = folder.File("both.docx");
        using var file = DocxFile.Open(BlankDocument.Create(PaperSize.A4));
        var media = file.Model.Media.Add(TestPictures.Png(1, 1), "image/png");
        var drawing = new XElement(
            XName.Get("drawing", XmlSnippets.W),
            new XElement(XName.Get("blip", "http://schemas.openxmlformats.org/drawingml/2006/main"), new XAttribute(XName.Get("embed", LinkFiles.OfficeRelationships), media.RelationshipId)));
        var run = new Run();
        run.Content.Add(new Picture(drawing));
        var paragraph = new Paragraph();
        paragraph.Inlines.Add(run);
        var link = file.Model.Links.Add(StoryRef.Body, "https://example.org/with-picture");
        paragraph.Inlines.Add(LinkFiles.Link(link, "link"));
        file.Model.Body.Blocks.Add(paragraph);

        await file.SaveAsync(target, Cancel);

        var relationships = LinkFiles.Relationships(target, "word/document.xml");
        Assert.Single(relationships, r => r.Id == media.RelationshipId);
        Assert.Single(relationships, r => r.Id == link && r.Type == LinkFiles.HyperlinkType);
        Assert.NotEqual(media.RelationshipId, link);
    }

    [Fact]
    public void TheSameTargetInOnePartHasOneId()
    {
        using var folder = new TempFolder();
        using var file = DocxFile.Open(LinkFiles.Create(folder.File("source.docx")));
        var links = file.Model.Links;

        var body = links.Add(StoryRef.Body, "https://example.org/a");
        Assert.Equal("rLink1", body);
        Assert.Equal(body, links.Add(StoryRef.Body, "https://example.org/a"));
        Assert.Equal("rLink2", links.Add(StoryRef.Body, "https://example.org/A"));
        var foot = links.Add(Footnote(1), "https://example.org/a");
        Assert.Equal("rLink1", foot);
        Assert.Equal(foot, links.Add(Footnote(2), "https://example.org/a"));
        Assert.Equal("https://example.org/a", links.TargetOf(Footnote(7), foot));
        var end = links.Add(Endnote(1), "https://example.org/end");
        Assert.Equal(end, links.Add(Endnote(2), "https://example.org/end"));
        Assert.Null(links.TargetOf(Footnote(1), "rLink2"));
        Assert.Equal(
            [
                new NewLink(StoryRef.Body, "rLink1", "https://example.org/a"),
                new NewLink(StoryRef.Body, "rLink2", "https://example.org/A"),
                new NewLink(Footnote(1), "rLink1", "https://example.org/a"),
                new NewLink(Endnote(1), "rLink1", "https://example.org/end"),
            ],
            links.Added);
    }

    [Fact]
    public void TwoRelationshipIdsOfOneHeaderPartShareTheirLinks()
    {
        using var folder = new TempFolder();
        var path = folder.File("shared.docx");
        DocxBuilder.SharedHeader(path);
        using var file = DocxFile.Open(path);
        var links = file.Model.Links;

        var first = links.Add(HeaderOrFooter("rIdA"), "https://example.org/a");

        Assert.Equal(first, links.Add(HeaderOrFooter("rIdB"), "https://example.org/a"));
        Assert.NotEqual(first, links.Add(HeaderOrFooter("rIdB"), "https://example.org/b"));
        Assert.Equal("https://example.org/a", links.TargetOf(HeaderOrFooter("rIdB"), first));
    }

    [Fact]
    public async Task ANewIdStaysAboveEveryLinkIdThePartHas()
    {
        using var folder = new TempFolder();
        var source = LinkFiles.Create(folder.File("source.docx"), bodyLinkId: "rLink7", otherRelationshipId: "rLink9");
        var target = folder.File("saved.docx");
        using var file = DocxFile.Open(source);

        var id = file.Model.Links.Add(StoryRef.Body, "https://example.org/next");

        Assert.Equal("rLink10", id);
        Assert.Equal("rLink1", file.Model.Links.Add(HeaderOrFooter("rIdHeader"), "https://example.org/next"));
        LinkFiles.Place(file.Model, "body").Paragraph.Inlines.Add(LinkFiles.Link(id, "next"));
        await file.SaveAsync(target, Cancel);
    }

    // The guard accepts an external relationship of a created part only as an exact repeat of one the file has, so whatever a foreign file holds must come through the copy as it was.
    [Theory]
    [InlineData("https://example.org/Stra\u00dfe/\u65e5\u672c#\u00fc")]
    [InlineData("HTTPS://Example.ORG:443/A/../b%c3%a4?x=a b")]
    [InlineData("file:///C:\\Users\\a b\\other.docx")]
    [InlineData("..\\other%20file.docx")]
    [InlineData("\\\\server\\share\\x.docx")]
    [InlineData("other.docx#part")]
    [InlineData("#part")]
    [InlineData("ftp://example.org/<x>|{y}")]
    public async Task ACopiedHeaderRepeatsWhateverAddressTheFileHas(string address)
    {
        using var folder = new TempFolder();
        var source = LinkFiles.Create(folder.File("source.docx"));
        var escaped = address.Replace("&", "&amp;", StringComparison.Ordinal).Replace("<", "&lt;", StringComparison.Ordinal).Replace(">", "&gt;", StringComparison.Ordinal);
        var relationships = System.Text.Encoding.UTF8.GetString(LinkFiles.Entries(source)["word/_rels/header1.xml.rels"]).Replace(LinkFiles.HeaderTarget, escaped, StringComparison.Ordinal);
        DocxBuilder.EditInPlace(source, "word/_rels/header1.xml.rels", System.Text.Encoding.UTF8.GetBytes(relationships));
        var target = folder.File("saved.docx");
        string copy;
        using (var file = DocxFile.Open(source))
        {
            Assert.Equal(address, file.Model.Links.TargetOf(HeaderOrFooter("rIdHeader"), "rIdHead"));
            copy = HeaderFooterParts.Create(file.Model, HeaderFooterKind.Header, file.Model.HeadersFooters["rIdHeader"].Content);
            file.Model.Body.FinalSection!.HeaderFooterReferences.Add(new HeaderFooterReference(HeaderFooterKind.Header, HeaderFooterType.First, copy));
            Assert.Equal(address, file.Model.Links.TargetOf(HeaderOrFooter(copy), "rIdHead"));
            await file.SaveAsync(target, Cancel);
        }

        using var reopened = DocxFile.Open(target);
        Assert.Equal(address, reopened.Model.Links.TargetOf(HeaderOrFooter(copy), "rIdHead"));
    }

    // Entries that end in .rels but are no relationships of a part a header can be copied from: the guard never reads them, so they cannot refuse a save.
    [Theory]
    [InlineData("__MACOSX/word/_rels/._header1.xml.rels", "\u0000\u0005\u0016\u0007 not xml", false)]
    [InlineData("__MACOSX/word/_rels/._header1.xml.rels", "\u0000\u0005\u0016\u0007 not xml", true)]
    [InlineData("customXml/_rels/stray.xml.rels", "", false)]
    [InlineData("customXml/_rels/stray.xml.rels", "<Relationships>", true)]
    public async Task AnUnreadableRelationshipsEntryNothingUsesDoesNotRefuseACopiedHeader(string entry, string content, bool snapshot)
    {
        using var folder = new TempFolder();
        var source = LinkFiles.Create(folder.File("source.docx"));
        DocxBuilder.EditInPlace(source, entry, System.Text.Encoding.UTF8.GetBytes(content));
        var target = folder.File("saved.docx");
        using var file = DocxFile.Open(source);
        var copy = HeaderFooterParts.Create(file.Model, HeaderFooterKind.Header, file.Model.HeadersFooters["rIdHeader"].Content);
        file.Model.Body.FinalSection!.HeaderFooterReferences.Add(new HeaderFooterReference(HeaderFooterKind.Header, HeaderFooterType.First, copy));

        await (snapshot ? file.SaveSnapshotAsync(target, Cancel) : file.SaveAsync(target, Cancel));

        Assert.Single(LinkFiles.Relationships(target, LinkFiles.PartOf(target, HeaderOrFooter(copy))), r => r.Id == "rIdHead" && r.Target == LinkFiles.HeaderTarget);
        Assert.Equal(System.Text.Encoding.UTF8.GetBytes(content), LinkFiles.Entries(target)[entry]);
    }

    [Theory]
    [InlineData(HeaderFooterKind.Header)]
    [InlineData(HeaderFooterKind.Footer)]
    public async Task ALinkNewInThisSessionResolvesInACopyOfItsHeader(HeaderFooterKind kind)
    {
        using var folder = new TempFolder();
        var target = folder.File("saved.docx");
        using var file = DocxFile.Open(LinkFiles.Create(folder.File("source.docx")));
        var model = file.Model;

        // The source is a part of the file for the header and a part made in this session for the footer.
        string sourceId;
        if (kind == HeaderFooterKind.Header)
        {
            sourceId = "rIdHeader";
        }
        else
        {
            sourceId = HeaderFooterParts.Create(model, kind, null);
        }

        var source = model.HeadersFooters[sourceId];
        var first = model.Links.Add(HeaderOrFooter(sourceId), "https://example.org/first");
        ((Paragraph)source.Content.Blocks[0]).Inlines.Add(LinkFiles.Link(first, "first"));
        var copyId = HeaderFooterParts.Create(model, kind, source.Content);
        var copyOfCopy = HeaderFooterParts.Create(model, kind, model.HeadersFooters[copyId].Content);
        Assert.Equal("https://example.org/first", model.Links.TargetOf(HeaderOrFooter(copyId), first));
        Assert.Equal("https://example.org/first", model.Links.TargetOf(HeaderOrFooter(copyOfCopy), first));

        // The copy gets an id of its own for a new link, and a later link of the source never changes what the copy shows.
        var own = model.Links.Add(HeaderOrFooter(copyId), "https://example.org/own");
        Assert.NotEqual(first, own);
        ((Paragraph)model.HeadersFooters[copyId].Content.Blocks[0]).Inlines.Add(LinkFiles.Link(own, "own"));
        var later = model.Links.Add(HeaderOrFooter(sourceId), "https://example.org/later");
        ((Paragraph)source.Content.Blocks[0]).Inlines.Add(LinkFiles.Link(later, "later"));
        Assert.Equal("https://example.org/own", model.Links.TargetOf(HeaderOrFooter(copyId), own));
        if (kind == HeaderFooterKind.Header)
        {
            Assert.Equal(LinkFiles.HeaderTarget, model.Links.TargetOf(HeaderOrFooter(copyOfCopy), "rIdHead"));
        }

        var section = model.Body.FinalSection!;
        section.HeaderFooterReferences.Clear();
        section.HeaderFooterReferences.Add(new HeaderFooterReference(kind, HeaderFooterType.Default, sourceId));
        section.HeaderFooterReferences.Add(new HeaderFooterReference(kind, HeaderFooterType.First, copyId));
        section.HeaderFooterReferences.Add(new HeaderFooterReference(kind, HeaderFooterType.Even, copyOfCopy));
        await file.SaveAsync(target, Cancel);

        using var reopened = DocxFile.Open(target);
        foreach (var (key, count) in new[] { (sourceId, 2), (copyId, 2), (copyOfCopy, 1) })
        {
            var found = LinkFiles.LinksOf(reopened.Model, HeaderOrFooter(key)).ToList();
            Assert.Equal(count + (kind == HeaderFooterKind.Header ? 1 : 0), found.Count);
            foreach (var link in found)
            {
                Assert.Equal(model.Links.TargetOf(HeaderOrFooter(key), link.RelationshipId!), reopened.Model.Links.TargetOf(HeaderOrFooter(key), link.RelationshipId!));
                Assert.NotNull(reopened.Model.Links.TargetOf(HeaderOrFooter(key), link.RelationshipId!));
            }
        }
    }
}

/// <summary>A small document with a hyperlink in the body, a header and an endnote, and the helpers the link tests share.</summary>
internal static class LinkFiles
{
    public const string OfficeRelationships = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    public const string HyperlinkType = OfficeRelationships + "/hyperlink";
    public const string BodyTarget = "https://example.org/body#part";
    public const string HeaderTarget = "https://example.org/header";
    public const string FootnoteTarget = "https://example.org/footnote";
    public const string EndnoteTarget = "mailto:someone@example.org";

    private static readonly XNamespace Rels = "http://schemas.openxmlformats.org/package/2006/relationships";

    /// <summary>Body, a header, endnotes and (optionally) footnotes; the footnotes part has no relationships part unless <paramref name="footnoteLink"/>.</summary>
    public static string Create(string path, bool withFootnotes = true, bool footnoteLink = false, string bodyLinkId = "rIdBody", string? otherRelationshipId = null)
    {
        const string Namespaces = " xmlns:w=\"" + XmlSnippets.W + "\" xmlns:r=\"" + OfficeRelationships + "\"";
        using var package = WordprocessingDocument.Create(path, WordprocessingDocumentType.Document);
        var main = package.AddMainDocumentPart();
        main.AddHyperlinkRelationship(new Uri(BodyTarget), isExternal: true, bodyLinkId);
        if (otherRelationshipId is not null)
        {
            main.AddExternalRelationship(OfficeRelationships + "/image", new Uri("http://127.0.0.1:1/x.png"), otherRelationshipId);
        }

        var header = main.AddNewPart<HeaderPart>("rIdHeader");
        header.AddHyperlinkRelationship(new Uri(HeaderTarget), isExternal: true, "rIdHead");
        Write(header, "<w:hdr" + Namespaces + "><w:p><w:hyperlink r:id=\"rIdHead\"><w:r><w:t>head</w:t></w:r></w:hyperlink></w:p></w:hdr>");
        if (withFootnotes)
        {
            var footnotes = main.AddNewPart<FootnotesPart>();
            var content = "<w:r><w:t>foot</w:t></w:r>";
            if (footnoteLink)
            {
                footnotes.AddHyperlinkRelationship(new Uri(FootnoteTarget), isExternal: true, "rIdFoot");
                content = "<w:hyperlink r:id=\"rIdFoot\">" + content + "</w:hyperlink>";
            }

            Write(footnotes, "<w:footnotes" + Namespaces + "><w:footnote w:id=\"1\"><w:p>" + content + "</w:p></w:footnote></w:footnotes>");
        }

        var endnotes = main.AddNewPart<EndnotesPart>();
        endnotes.AddHyperlinkRelationship(new Uri(EndnoteTarget), isExternal: true, "rIdEnd");
        Write(endnotes, "<w:endnotes" + Namespaces + "><w:endnote w:id=\"1\"><w:p><w:hyperlink r:id=\"rIdEnd\"><w:r><w:t>end</w:t></w:r></w:hyperlink></w:p></w:endnote></w:endnotes>");
        Write(main, "<w:document" + Namespaces + "><w:body><w:p><w:hyperlink r:id=\"" + bodyLinkId + "\"><w:r><w:t>body</w:t></w:r></w:hyperlink></w:p>"
            + "<w:sectPr><w:headerReference w:type=\"default\" r:id=\"rIdHeader\"/></w:sectPr></w:body></w:document>");
        return path;
    }

    private static void Write(OpenXmlPart part, string xml)
    {
        using var stream = part.GetStream(FileMode.Create, FileAccess.Write);
        stream.Write(new UTF8Encoding(false).GetBytes(xml));
    }

    public static Hyperlink Link(string relationshipId, string text)
    {
        var run = new Run();
        run.Content.Add(new TextContent(text));
        var link = new Hyperlink { RelationshipId = relationshipId };
        link.Inlines.Add(run);
        return link;
    }

    /// <summary>The story and a paragraph of it to put a link into; "created ..." makes the part in the model.</summary>
    public static (StoryRef Story, Paragraph Paragraph) Place(WordDocument model, string where)
    {
        switch (where)
        {
            case "body":
                return (StoryRef.Body, (Paragraph)model.Body.Blocks[0]);
            case "header":
                return (new StoryRef(StoryKind.HeaderFooter, "rIdHeader"), (Paragraph)model.HeadersFooters["rIdHeader"].Content.Blocks[0]);
            case "footnotes without rels":
                return (new StoryRef(StoryKind.Note, "1"), (Paragraph)model.Footnotes!.Find(1)!.Content.Blocks[0]);
            case "copied header":
                {
                    var copy = HeaderFooterParts.Create(model, HeaderFooterKind.Header, model.HeadersFooters["rIdHeader"].Content);
                    model.Body.FinalSection!.HeaderFooterReferences.Add(new HeaderFooterReference(HeaderFooterKind.Header, HeaderFooterType.First, copy));
                    return (new StoryRef(StoryKind.HeaderFooter, copy), (Paragraph)model.HeadersFooters[copy].Content.Blocks[0]);
                }

            case "created footnotes":
            case "created endnotes":
                {
                    var type = where == "created footnotes" ? NoteType.Footnote : NoteType.Endnote;
                    if (type == NoteType.Endnote)
                    {
                        model.Endnotes = null;
                    }

                    var notes = NotesParts.Ensure(model, type);
                    var story = new StoryRef(StoryKind.Note, (type == NoteType.Endnote ? "endnote:" : string.Empty) + "-1");
                    return (story, (Paragraph)notes.Find(NotesParts.SeparatorId)!.Content.Blocks[0]);
                }

            default:
                {
                    var id = HeaderFooterParts.Create(model, HeaderFooterKind.Footer, null);
                    model.Body.FinalSection!.HeaderFooterReferences.Add(new HeaderFooterReference(HeaderFooterKind.Footer, HeaderFooterType.Default, id));
                    return (new StoryRef(StoryKind.HeaderFooter, id), (Paragraph)model.HeadersFooters[id].Content.Blocks[0]);
                }
        }
    }

    public static IEnumerable<Hyperlink> LinksOf(WordDocument model, StoryRef story)
    {
        var blocks = story.Kind switch
        {
            StoryKind.Body => model.Body.Blocks,
            StoryKind.HeaderFooter => model.HeadersFooters[story.Key!].Content.Blocks,
            _ when story.Key!.StartsWith("endnote:", StringComparison.Ordinal) => model.Endnotes!.Notes.SelectMany(n => n.Content.Blocks).ToList(),
            _ => model.Footnotes!.Notes.SelectMany(n => n.Content.Blocks).ToList(),
        };
        return blocks.OfType<Paragraph>().SelectMany(p => p.Inlines.OfType<Hyperlink>());
    }

    /// <summary>The entry name of the part of a story in a saved package.</summary>
    public static string PartOf(string path, StoryRef story)
    {
        if (story.Kind == StoryKind.Body)
        {
            return "word/document.xml";
        }

        var main = Relationships(path, "word/document.xml");
        var relationship = story.Kind == StoryKind.HeaderFooter
            ? main.Single(r => r.Id == story.Key)
            : main.Single(r => r.Type == OfficeRelationships + (story.Key!.StartsWith("endnote:", StringComparison.Ordinal) ? "/endnotes" : "/footnotes"));
        return new Uri(new Uri("http://p/word/"), relationship.Target).AbsolutePath.TrimStart('/');
    }

    public static List<(string Id, string Type, string Target, string? Mode)> Relationships(string path, string part)
    {
        var slash = part.LastIndexOf('/');
        var entries = Entries(path);
        return entries.TryGetValue(part[..(slash + 1)] + "_rels/" + part[(slash + 1)..] + ".rels", out var bytes) ? Parse(bytes) : [];
    }

    public static List<(string Id, string Type, string Target, string? Mode)> External(string path, string relationshipsEntry) =>
        [.. Parse(Entries(path)[relationshipsEntry]).Where(r => r.Mode == "External").OrderBy(r => r.Id, StringComparer.Ordinal)];

    private static List<(string Id, string Type, string Target, string? Mode)> Parse(byte[] bytes) =>
        [.. XDocument.Load(new MemoryStream(bytes)).Root!.Elements(Rels + "Relationship")
            .Select(e => ((string)e.Attribute("Id")!, (string)e.Attribute("Type")!, (string)e.Attribute("Target")!, (string?)e.Attribute("TargetMode")))];

    public static Dictionary<string, byte[]> Entries(string path)
    {
        using var archive = ZipFile.OpenRead(path);
        var entries = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        foreach (var entry in archive.Entries.Where(e => !e.FullName.EndsWith('/')))
        {
            using var stream = entry.Open();
            using var memory = new MemoryStream();
            stream.CopyTo(memory);
            entries[entry.FullName] = memory.ToArray();
        }

        return entries;
    }
}
