using System.Globalization;
using Raffica.TestSupport;
using SkiaSharp;
using WriteLayoutBench;
using Xunit;

namespace Raffica.Write.Tests.Layout;

public sealed class EngineBenchTests
{
    private static string Thesis => Path.Combine(TestData.Root, "testdata", "write-corpus", "thesis", "thesis.docx");

    private static (int Code, string Out, string Error) Run(params string[] args)
    {
        using var output = new StringWriter(CultureInfo.InvariantCulture);
        using var error = new StringWriter(CultureInfo.InvariantCulture);
        var code = Program.Run(args, output, error);
        return (code, output.ToString(), error.ToString());
    }

    [Fact]
    public void CheckPassesOnTheThesis()
    {
        var (code, output, error) = Run("check", "--file", Thesis);
        Assert.True(code == 0, error + output);
        Assert.Contains("pages=", output, StringComparison.Ordinal);
    }

    [Fact]
    public void CheckAssertsTheBudgetOnlyWhenAskedFor()
    {
        var (okCode, _, okError) = Run("check", "--file", Thesis, "--budget-ms", "600000");
        Assert.True(okCode == 0, okError);

        var (code, output, error) = Run("check", "--file", Thesis, "--budget-ms", "0");
        Assert.Equal(1, code);
        Assert.Contains("pages=", output, StringComparison.Ordinal);
        Assert.Contains("budget of 0 ms", error, StringComparison.Ordinal);
    }

    [Fact]
    public void CheckRefusesAMissingFile()
    {
        var (code, _, error) = Run("check", "--file", Path.Combine(TestData.Root, "no-such.docx"));
        Assert.Equal(2, code);
        Assert.NotEmpty(error);
    }

    [Fact]
    public void RunRefusesAJitBuild()
    {
        var (code, output, error) = Run("run", "--file", Thesis, "--runs", "1", "--warmup", "0");
        Assert.Equal(2, code);
        Assert.Contains("Native AOT", error, StringComparison.Ordinal);
        Assert.DoesNotContain("median", output, StringComparison.Ordinal);
    }

    [Fact]
    public void PdfRefusesAJitBuild()
    {
        var target = Path.Combine(Path.GetTempPath(), "raffica-bench-pdf-" + Guid.NewGuid().ToString("N") + ".pdf");
        var (code, output, error) = Run("pdf", "--file", Thesis, "--out", target, "--runs", "1", "--warmup", "0");
        Assert.Equal(2, code);
        Assert.Contains("Native AOT", error, StringComparison.Ordinal);
        Assert.DoesNotContain("median", output, StringComparison.Ordinal);
        Assert.False(File.Exists(target));
    }

    [Fact]
    public void PhasesRefusesAJitBuild()
    {
        var (code, output, error) = Run("phases", "--file", Thesis, "--runs", "1");
        Assert.Equal(2, code);
        Assert.Contains("Native AOT", error, StringComparison.Ordinal);
        Assert.DoesNotContain("median", output, StringComparison.Ordinal);
    }

    [Fact]
    public void EditRefusesAJitBuild()
    {
        var (code, output, error) = Run("edit", "--file", Thesis, "--runs", "1");
        Assert.Equal(2, code);
        Assert.Contains("Native AOT", error, StringComparison.Ordinal);
        Assert.DoesNotContain("median", output, StringComparison.Ordinal);
    }

    [Fact]
    public void EditTypesAtEveryCaseOfTheThesisInBothViews()
    {
        using var error = new StringWriter(CultureInfo.InvariantCulture);
        var rows = EditCommand.Measure(Thesis, 4, error);

        Assert.Equal(string.Empty, error.ToString());
        Assert.Equal(["after-open", "after-switch"], rows.Where(r => r.IsFirst).Select(r => r.When));
        Assert.All(rows.Where(r => r.IsFirst), r => Assert.Single(r.Millis));
        foreach (var view in new[] { "page", "writing" })
        {
            Assert.Equal(EditCases.Names, rows.Where(r => !r.IsFirst && r.View == view).Select(r => r.Case));
        }

        Assert.All(rows.Where(r => !r.IsFirst), r =>
        {
            Assert.Equal(4, r.Millis.Length);
            Assert.All(r.Millis, ms => Assert.True(ms >= 0 && double.IsFinite(ms)));
            Assert.Equal(4, r.Edits);
            Assert.InRange(r.Restarts, 0, r.Edits);
            Assert.True(r.P95 >= r.Median && r.Max >= r.P95);
        });

        // The same seed gives the same keystrokes (the table is comparable between runs).
        var a = new Random(4242);
        var b = new Random(4242);
        Assert.Equal(Enumerable.Range(0, 30).Select(i => EditCases.KeyText(a, i)), Enumerable.Range(0, 30).Select(i => EditCases.KeyText(b, i)));
    }

    [Fact]
    public void FormatCasesExistInTheBenchAndRun()
    {
        Assert.Equal(["format-word", "format-paragraph"], EditCases.FormatNames);
        using var error = new StringWriter(CultureInfo.InvariantCulture);
        var report = EditCommand.MeasureFormat(Thesis, 3, error);

        Assert.Equal(string.Empty, error.ToString());
        foreach (var view in new[] { "page", "writing" })
        {
            foreach (var kind in EditCases.FormatNames)
            {
                // The same places as the typing cases, in the same order.
                Assert.Equal(EditCases.Names, report.Rows.Where(r => r.View == view && r.Case.StartsWith(kind + "/", StringComparison.Ordinal)).Select(r => r.Case[(kind.Length + 1)..]));
            }
        }

        Assert.All(report.Rows, r =>
        {
            Assert.Equal(3, r.Millis.Length);
            Assert.All(r.Millis, ms => Assert.True(ms >= 0 && double.IsFinite(ms)));
            Assert.True(r.P95 >= r.Median && r.Max >= r.P95);
        });

        // The style update is recorded, not judged: the editor call, the time to the pages in view and to the full layout, one value per repetition.
        Assert.NotNull(report.StyleUpdate);
        Assert.Equal(3, report.StyleUpdate.EditorMillis.Length);
        Assert.Equal(3, report.StyleUpdate.ViewMillis.Length);
        Assert.Equal(3, report.StyleUpdate.FullMillis.Length);
        Assert.All(report.StyleUpdate.FullMillis.Zip(report.StyleUpdate.ViewMillis), p => Assert.True(p.First >= p.Second));
    }

    [Fact]
    public void StructureCasesExistInTheBenchAndRun()
    {
        // The app keeps a near copy (StructurePlaces in the Write app, plus its far-caret case; measure.cs StructureNames has all seven): change the three together.
        string[] names = ["move-first-to-last", "move-middle", "move-last-to-first", "numbering-on", "numbering-off", "toggle-list"];
        Assert.Equal(names, StructureCases.Names);
        using var error = new StringWriter(CultureInfo.InvariantCulture);
        var rows = EditCommand.MeasureStructure(Thesis, 2, error);

        Assert.Equal(string.Empty, error.ToString());
        Assert.Equal(StructureCases.Names, rows.Select(r => r.Case));
        Assert.All(rows, r =>
        {
            Assert.Equal("page", r.View);
            Assert.Equal(2, r.Millis.Length);
            Assert.All(r.Millis, ms => Assert.True(ms >= 0 && double.IsFinite(ms)));
        });

        // The rows go into the csv of edit like the typing and format rows.
        var csv = EditCommand.Csv(rows);
        Assert.All(StructureCases.Names, n => Assert.Contains("\n" + n + ",page,", csv, StringComparison.Ordinal));
    }

    [Fact]
    public void SectionCasesExistInTheBenchAndRun()
    {
        // The app keeps a near copy (SectionPlaces in the Write app; measure.cs WriteRun.SectionsNames has the same six): change the three together.
        string[] names = ["number-from-page-3", "appendix-prefix", "remove-marker", "page-setup-whole", "page-setup-section", "insert-page-number"];
        Assert.Equal(names, SectionCases.Names);
        using var error = new StringWriter(CultureInfo.InvariantCulture);
        var rows = EditCommand.MeasureSections(Thesis, 2, error);

        Assert.Equal(string.Empty, error.ToString());
        Assert.Equal(SectionCases.Names, rows.Select(r => r.Case));
        Assert.All(rows, r =>
        {
            Assert.Equal("page", r.View);
            Assert.Equal(2, r.Millis.Length);
            Assert.All(r.Millis, ms => Assert.True(ms >= 0 && double.IsFinite(ms)));
        });

        var csv = EditCommand.Csv(rows);
        Assert.All(SectionCases.Names, n => Assert.Contains("\n" + n + ",page,", csv, StringComparison.Ordinal));
    }

    [Fact]
    public void FieldCasesExistInTheBenchAndRun()
    {
        // The app keeps a near copy (FieldPlaces in the Write app, which also has the far-view case; measure.cs WriteRun.FieldsNames): change them together.
        string[] names = ["caption-insert", "xref-insert", "toc-insert", "bookmark-add", "refresh-heading-edit", "refresh-pages", "first-settle"];
        Assert.Equal(names, FieldCases.Names);
        using var error = new StringWriter(CultureInfo.InvariantCulture);
        var rows = EditCommand.MeasureFields(Thesis, 2, error);

        Assert.Equal(string.Empty, error.ToString());
        Assert.Equal(FieldCases.Names, rows.Select(r => r.Case));
        Assert.All(rows, r =>
        {
            Assert.Equal("page", r.View);
            Assert.Equal(2, r.Millis.Length);
            Assert.All(r.Millis, ms => Assert.True(ms >= 0 && double.IsFinite(ms)));
        });

        var csv = EditCommand.Csv(rows);
        Assert.All(FieldCases.Names, n => Assert.Contains("\n" + n + ",page,", csv, StringComparison.Ordinal));
    }

    [Fact]
    public void FindCasesExistInTheBenchAndRun()
    {
        // The app keeps a near copy (FindPlaces in the Write app; measure.cs WriteRun.FindNames has the same four): change them together.
        string[] names = ["first-hit", "next-far", "replace-all", "link-insert"];
        Assert.Equal(names, FindCases.Names);
        using var error = new StringWriter(CultureInfo.InvariantCulture);
        var rows = EditCommand.MeasureFind(Thesis, 2, error);

        Assert.Equal(string.Empty, error.ToString());
        Assert.Equal(FindCases.Names, rows.Select(r => r.Case));
        Assert.All(rows, r =>
        {
            Assert.Equal("page", r.View);
            Assert.Equal(2, r.Millis.Length);
            Assert.All(r.Millis, ms => Assert.True(ms >= 0 && double.IsFinite(ms)));
        });

        var csv = EditCommand.Csv(rows);
        Assert.All(FindCases.Names, n => Assert.Contains("\n" + n + ",page,", csv, StringComparison.Ordinal));
    }

    [Fact]
    public void ReviewCasesExistInTheBenchAndRun()
    {
        // The app keeps a near copy (ReviewPlaces in the Write app; measure.cs WriteRun.ReviewNames has the same six): change them together.
        string[] names = ["accept-one", "reject-one", "accept-all", "reject-all", "toggle-markup", "next-change"];
        Assert.Equal(names, ReviewCases.Names);
        using var error = new StringWriter(CultureInfo.InvariantCulture);
        var rows = EditCommand.MeasureReview(Thesis, 2, error);

        Assert.Equal(string.Empty, error.ToString());
        Assert.Equal(ReviewCases.Names, rows.Select(r => r.Case));
        Assert.All(rows, r =>
        {
            Assert.Equal("page", r.View);
            Assert.Equal(2, r.Millis.Length);
            Assert.All(r.Millis, ms => Assert.True(ms >= 0 && double.IsFinite(ms)));
        });

        var csv = EditCommand.Csv(rows);
        Assert.All(ReviewCases.Names, n => Assert.Contains("\n" + n + ",page,", csv, StringComparison.Ordinal));
    }

    [Fact]
    public void TheReviewSeedOfTheBenchMakesTheDocumentOfTheApp()
    {
        // The app's ReviewSeed (Write app, MeasurementTests pins the same text) is a near copy of this one: both must put the same 200 changes into the thesis.
        using var docx = Raffica.Write.Docx.DocxFile.Open(Thesis);
        Assert.Equal(ReviewSeed.Count, ReviewSeed.Add(docx.Model, ReviewSeed.Count));
        var scan = Raffica.Write.Model.RevisionScanner.Scan(docx.Model);
        var blocks = docx.Model.Body.Blocks;
        var text = string.Join(';', scan.Items.Select(i => string.Create(CultureInfo.InvariantCulture, $"{i.Kind}|{i.Author}|{i.Id}|{blocks.ToList().FindIndex(b => ReferenceEquals(b, i.Position.Paragraph))}|{i.Position.Offset}")));
        Assert.Equal(200, scan.Count);
        Assert.Equal("50B9DE28FA6BA0B2", Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(text)))[..16]);
    }


    [Fact]
    public void CommentCasesExistInTheBenchAndRun()
    {
        // The app keeps the first four (CommentPlaces in the Write app, which adds the opening of the pane; measure.cs WriteRun.CommentsNames has the same five): change them together.
        string[] names = ["add", "reply", "resolve", "delete-thread", "edit-text", "anchors-walk"];
        Assert.Equal(names, CommentCases.Names);
        using var error = new StringWriter(CultureInfo.InvariantCulture);
        var rows = EditCommand.MeasureComments(Thesis, 2, error);

        Assert.Equal(string.Empty, error.ToString());
        Assert.Equal(CommentCases.Names, rows.Select(r => r.Case));
        Assert.All(rows, r =>
        {
            Assert.Equal("page", r.View);
            Assert.Equal(2, r.Millis.Length);
            Assert.All(r.Millis, ms => Assert.True(ms >= 0 && double.IsFinite(ms)));
        });

        var csv = EditCommand.Csv(rows);
        Assert.All(CommentCases.Names, n => Assert.Contains("\n" + n + ",page,", csv, StringComparison.Ordinal));
    }

    private sealed class NoRoom : Raffica.Write.Model.IProjectionHost
    {
        public string? FieldValue(string instruction) => null;

        public string? NoteMarkText(Raffica.Write.Model.RunContent reference) => null;

        public bool IsHidden(Raffica.Write.Model.Run run) => false;

        public bool HasText(Raffica.Write.Model.RunContent content) => content is not Raffica.Write.Model.CommentReference;
    }

    [Fact]
    public void TheCommentSeedOfTheBenchMakesTheDocumentOfTheApp()
    {
        // The app's CommentSeed (Write app, MeasurementTests pins the same text) is a near copy of this one: both must put the same 300 comments into the thesis.
        using var docx = Raffica.Write.Docx.DocxFile.Open(Thesis);
        var model = docx.Model;
        Assert.Equal(CommentSeed.Count, CommentSeed.Add(model, CommentSeed.Count));
        var blocks = model.Body.Blocks;
        var view = Raffica.Write.Editing.CommentAnchors.View(model, static (_, _) => new NoRoom());
        var text = string.Join(';', model.Comments!.Comments.Select(c =>
        {
            var anchor = view.AnchorOf(c)!;
            return string.Create(CultureInfo.InvariantCulture, $"{c.Id}|{c.Author}|{c.Done}|{c.ParentParaId is not null}|{blocks.ToList().FindIndex(b => ReferenceEquals(b, anchor.Start.Paragraph))}|{anchor.Start.Offset}|{anchor.End.Offset}");
        }));
        Assert.Equal(300, model.Comments.Comments.Count);
        Assert.Equal("4C6809668ED4053F", Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(text)))[..16]);
    }
    [Fact]
    public void SelectAllBoldIsMeasuredOnTheThesisAndUndone()
    {
        var result = EditCommand.MeasureSelectAll(Thesis);

        Assert.True(result.PlainToggleMs >= 0 && result.PlainUndoMs >= 0 && result.LayoutToggleMs >= 0 && result.LayoutApplyMs >= 0 && result.LayoutUndoMs >= 0 && result.LayoutUndoApplyMs >= 0);
        Assert.Contains("select-all", EditCommand.SelectAllTable(result), StringComparison.Ordinal);
    }

    [Fact]
    public void TheBenchAndTheAppUseTheSamePlaces()
    {
        // The app keeps a near copy (TypingPlaces in the Write app, its test pins the same two lists): change both together.
        Assert.Equal(["middle", "page-break", "section-break", "chapter-end", "table-cell", "footnote", "header", "footer"], EditCases.Names);
        Assert.Equal(["format-word", "format-paragraph"], EditCases.FormatNames);
    }

    [Fact]
    public void EditBackgroundRefusesAJitBuild()
    {
        var (code, output, error) = Run("edit", "--background", "--file", Thesis, "--runs", "1");
        Assert.Equal(2, code);
        Assert.Contains("Native AOT", error, StringComparison.Ordinal);
        Assert.DoesNotContain("background", output, StringComparison.Ordinal);
    }

    [Fact]
    public void EditBackgroundTypesWhileTheLayoutRunsAndSeparatesTheLeaseWait()
    {
        var result = EditCommand.MeasureBackground(Thesis, 6);

        Assert.Equal(6, result.Millis.Length);
        Assert.Equal(6, result.LeaseMillis.Length);
        Assert.All(result.Millis, ms => Assert.True(ms >= 0 && double.IsFinite(ms)));
        Assert.All(result.LeaseMillis, ms => Assert.True(ms >= 0 && double.IsFinite(ms)));
        for (var i = 0; i < 6; i++)
        {
            // The lease wait is part of the keystroke.
            Assert.True(result.LeaseMillis[i] <= result.Millis[i] + 0.001);
        }

        Assert.InRange(result.IncompleteKeys, 0, 6);
        Assert.Contains("background", EditCommand.BackgroundTable(result), StringComparison.Ordinal);
    }

    [Fact]
    public void EditPercentilesAreNearestRankAndTheMeanOfTheMiddleForTheMedian()
    {
        Assert.Equal(2.5, EditRow.Percentile([4, 1, 3, 2], 0.5));
        Assert.Equal(3, EditRow.Percentile([5, 1, 3, 2, 4], 0.5));
        Assert.Equal(19, EditRow.Percentile([.. Enumerable.Range(1, 20).Select(i => (double)i)], 0.95));
    }

    [Fact]
    public void FirstPageChildPrintsDone()
    {
        using (var result = FirstPage.Draw(Thesis, new PhaseTimes()))
        {
            Assert.True(result.Milliseconds > 0);
            Assert.InRange(result.Bitmap.Width, 700, 900);
            Assert.InRange(result.Bitmap.Height, 1000, 1200);
            var white = (uint)SKColors.White;
            var inked = false;
            for (var y = 0; y < result.Bitmap.Height && !inked; y++)
            {
                for (var x = 0; x < result.Bitmap.Width; x++)
                {
                    if ((uint)result.Bitmap.GetPixel(x, y) != white)
                    {
                        inked = true;
                        break;
                    }
                }
            }

            Assert.True(inked, "page 1 is blank");
        }

        var (code, output, error) = Run("first-page", "--file", Thesis);
        Assert.True(code == 0, error);
        Assert.Matches(@"^done ms=\d+(\.\d+)?\r?\n$", output);
    }

    [Fact]
    public void PhasesNamesEveryPhase()
    {
        var times = new PhaseTimes();
        using var result = FirstPage.Draw(Thesis, times);
        var text = Phases.Format([times]);
        foreach (var name in PhaseTimes.Names)
        {
            Assert.Contains(name, text, StringComparison.Ordinal);
        }

        Assert.NotNull(PhaseTimes.Parse(times.Serialize()));
    }

    [Fact]
    public void RenderWritesAPng()
    {
        var target = Path.Combine(Path.GetTempPath(), "wlb-" + Guid.NewGuid().ToString("N") + ".png");
        try
        {
            var (code, _, error) = Run("render", "3", target, "--file", Thesis);
            Assert.True(code == 0, error);
            using var image = SKBitmap.Decode(target);
            Assert.NotNull(image);
            Assert.InRange(image.Width, 700, 900);
        }
        finally
        {
            File.Delete(target);
        }
    }
}
