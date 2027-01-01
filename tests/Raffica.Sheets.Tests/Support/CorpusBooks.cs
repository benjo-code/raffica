using System.Collections.Concurrent;
using Raffica.Sheets.Csv;
using Raffica.Sheets.Editing;
using Raffica.Sheets.Tests.Editing;
using Raffica.Sheets.Xlsx;
using Raffica.TestSupport;
using SheetsCorpus;
using Xunit;

namespace Raffica.Sheets.Tests.Support;

/// <summary>The files of the corpus as an app has them open, and edits that are the same in several workbooks with the same content.</summary>
internal static class CorpusBooks
{
    private static readonly string s_root = Path.Combine(TestData.Root, "testdata", "sheets-corpus");

    /// <summary>Opens a file of the corpus, read to its end. A text file becomes a workbook that was never saved.</summary>
    public delegate XlsxFile Open();

    /// <summary>Does something with each file, several at once. What goes wrong is a problem with the id of the file.</summary>
    public static void ForEach(string purpose, ConcurrentBag<string> problems, Action<string, Open, Random> work) =>
        Parallel.ForEach(CorpusManifest.Load(s_root).Files, entry =>
        {
            try
            {
                var content = CorpusCheck.Resolve(s_root, entry.Path)!;
                work(entry.Id, () => OpenFile(content), new Random(unchecked((int)Fnv1a($"{purpose} {entry.Id}"))));
            }
            catch (Exception ex)
            {
                problems.Add($"{entry.Id}: {ex.GetType().Name} {ex.Message} {ex.StackTrace}");
            }
        });

    /// <summary>
    /// Makes edits of cells of as many kinds, each once, in a workbook and its twins, with some steps back and forth and a calculation after most of them. Gives the kinds that
    /// were made.
    /// </summary>
    public static List<StepKind> Play(EditBook book, Random random, int count, params EditBook[] twins)
    {
        EditBook[] all = [book, .. twins];
        var steps = new EditSteps(book, random);
        StepKind[] kinds = [.. EditSteps.OfCells];
        random.Shuffle(kinds);
        var made = new List<StepKind>();
        foreach (var kind in kinds.Take(count))
        {
            for (var tries = 0; tries < 4 && steps.Next(kind) is { } step; tries++)
            {
                var outcomes = Array.ConvertAll(all, each => step.Make(each).Refusal);
                Assert.All(outcomes, refusal => Assert.Equal(outcomes[0], refusal));
                if (outcomes[0] == EditRefusal.None)
                {
                    made.Add(kind);
                    break;
                }
            }

            for (var back = random.Next(4) == 0 ? 1 + random.Next(3) : 0; back > 0 && book.Editor.CanUndo; back--)
            {
                Assert.All(all, each => EditBook.Done(each.Editor.Undo()));
            }

            if (random.Next(2) == 0 && book.Editor.CanRedo)
            {
                Assert.All(all, each => EditBook.Done(each.Editor.Redo()));
            }

            if (random.Next(3) > 0)
            {
                Assert.All(all, each => each.Run());
            }
        }

        Assert.All(all, each => each.Run());
        return made;
    }

    /// <summary>Neither an editor nor a calculator met a fault of its own.</summary>
    public static void AssertNoFailures(params EditBook[] books) =>
        Assert.All(books, each => Assert.Equal((0, 0), (each.Editor.Failures, each.Calculator.Failures)));

    private static XlsxFile OpenFile(string path)
    {
        if (CorpusEntry.IsCsv(path))
        {
            using var csv = CsvFile.Open(path);
            return XlsxFile.From(csv.ReadRest(TestContext.Current.CancellationToken).Workbook);
        }

        var file = XlsxFile.Open(File.ReadAllBytes(path).AsMemory());
        file.ReadAll(TestContext.Current.CancellationToken);
        return file;
    }

    private static uint Fnv1a(string text) => text.Aggregate(2166136261u, (hash, c) => unchecked((hash ^ c) * 16777619));
}
