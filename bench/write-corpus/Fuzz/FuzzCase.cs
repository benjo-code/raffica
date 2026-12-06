using Raffica.Write.Docx;
using Raffica.Write.Editing;
using Raffica.Write.Layout;
using Raffica.Write.Model;
using SkiaSharp;

namespace WriteCorpus.Fuzz;

/// <summary>The steps one mutant goes through. Every typed refusal ends the case quietly; anything else escapes to the verdict.</summary>
internal static class FuzzCase
{
    private static readonly Lazy<FontCatalog> s_fonts = new(() => FontCatalog.CreateShipped());

    /// <summary>
    /// Returns false when the whole file was refused with a typed exception. Opens the bytes as a prefix and whole, lays out the first page and then the whole document (with <paramref name="token"/>), draws page 1 and one more page into a small bitmap, makes three edits (type, delete a range, split a
    /// paragraph) on the model, saves to <paramref name="scratch"/> and opens the result again.
    /// </summary>
    public static bool Run(byte[] bytes, ulong seed, string scratch, CancellationToken token)
    {
        var rng = new Rng(seed ^ 0x5DEECE66DUL);
        // The prefix may be refused while the whole file opens (the reader of a prefix has its own refusals), so go on either way.
        _ = Typed(() =>
        {
            using var prefix = DocxFile.OpenPrefix(bytes, 64);
            var layout = DocumentLayout.Create(prefix.Model, s_fonts.Value, new LayoutOptions());
            layout.LayOutFirstPage();
        });

        DocxFile? opened = null;
        if (!Typed(() => opened = DocxFile.Open(bytes)))
        {
            return false;
        }

        using var docx = opened!;
        var layoutAll = DocumentLayout.Create(docx.Model, s_fonts.Value, new LayoutOptions());
        layoutAll.LayOutFirstPage();
        using var images = new ImageCache(_ => ReadOnlyMemory<byte>.Empty);
        Draw(layoutAll, 0, images);
        layoutAll.LayOutRestAsync(null, token).GetAwaiter().GetResult();
        if (layoutAll.LaidOutPages > 1)
        {
            Draw(layoutAll, rng.Below(layoutAll.LaidOutPages), images);
        }

        Edit(docx, rng);

        var target = Path.Combine(scratch, "case.docx");
        try
        {
            docx.SaveAsync(target, token).GetAwaiter().GetResult();
            try
            {
                using var again = DocxFile.Open(target);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                throw new FuzzStepException("the saved file does not open again", ex);
            }
        }
        finally
        {
            File.Delete(target);
        }

        return true;
    }

    private static void Draw(DocumentLayout layout, int index, ImageCache images)
    {
        var page = layout.Page(index);
        var scale = 160f / Math.Max(page.Width, 1f);
        if (!float.IsFinite(scale) || scale <= 0)
        {
            return;
        }

        using var bitmap = new SKBitmap(160, 220);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.White);
        PageRenderer.Draw(canvas, page, scale, images);
    }

    private static void Edit(DocxFile docx, Rng rng)
    {
        var editor = new TextEditor(docx.Model, (_, _) => ProjectionHost.Plain);
        for (var step = 0; step < 3; step++)
        {
            var paragraphs = docx.Model.Body.Blocks.OfType<Paragraph>().ToList();
            if (paragraphs.Count == 0)
            {
                return;
            }

            var paragraph = paragraphs[rng.Below(paragraphs.Count)];
            var length = ParagraphProjection.Build(paragraph, ProjectionHost.Plain).Text.Length;
            var from = rng.Below(length + 1);
            TextPosition At(int offset) => new(StoryRef.Body, paragraph, offset);
            switch (step)
            {
                case 0:
                    editor.InsertText(new TextRange(At(from), At(from)), "x");
                    break;
                case 1:
                    editor.Delete(new TextRange(At(from), At(Math.Min(length, from + 1 + rng.Below(5)))));
                    break;
                default:
                    editor.SplitParagraph(new TextRange(At(from), At(from)));
                    break;
            }
        }
    }

    /// <summary>Runs a step; a typed refusal gives false (after the verdict checked it is no relabelled bug of ours), any other exception escapes.</summary>
    private static bool Typed(Action step)
    {
        try
        {
            step();
            return true;
        }
        catch (Exception ex) when (ex is DocxFormatException or DocxLimitException)
        {
            if (FuzzVerdict.Judge(ex).IsFinding)
            {
                throw;
            }

            return false;
        }
    }
}

/// <summary>A step after the open that failed in a way the file cannot excuse (a saved file that does not open); wraps the cause.</summary>
internal sealed class FuzzStepException : Exception
{
    public FuzzStepException()
        : base("A step of a fuzz case failed.")
    {
    }

    public FuzzStepException(string message)
        : base(message)
    {
    }

    public FuzzStepException(string message, Exception inner)
        : base(message, inner)
    {
    }
}
