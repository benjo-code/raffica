using System.Diagnostics;
using Raffica.Core.Saving;
using Raffica.Sheets.Csv;
using Raffica.Sheets.Model;
using Raffica.Sheets.Xlsx;

namespace SheetsCorpus;

/// <summary>
/// The round trip of every corpus file. A workbook is opened and saved as it is, which must change no entry, and then saved with every sheet, the styles and the
/// workbook part written from the model: exactly these entries may differ, every other one must have the content and the place it had (<see cref="EntryProof"/>), and
/// the written file must hold the same workbook. A CSV file is opened, and every cell must print back as the file has it.
/// </summary>
internal static class CorpusRun
{
    public const string Header = "id,opens,saves,unloadedIdentical,rewriteEqual,ms";

    /// <summary>The verdict on one file.</summary>
    /// <param name="Problem">What went wrong first: a fixed sentence with at most a part name, a sheet index and a cell; null when nothing did.</param>
    internal sealed record Row(bool Opens, bool Saves, bool UnloadedIdentical, bool RewriteEqual, long Milliseconds, string? Problem)
    {
        public bool Passed => Problem is null;
    }

    /// <summary>The round trip of every file of the manifest, in its order.</summary>
    /// <param name="root">The corpus.</param>
    /// <param name="manifest">Its manifest.</param>
    /// <param name="keep">A folder that gets both saved forms of every workbook (<see cref="RoundTrip"/>), or null.</param>
    public static IEnumerable<(CorpusEntry Entry, Row Row)> Evaluate(string root, CorpusManifest manifest, string? keep = null)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        var temporary = Directory.CreateTempSubdirectory("sheets-corpus-");
        try
        {
            foreach (var entry in manifest.Files)
            {
                var path = CorpusCheck.Resolve(root, entry.Path);
                yield return (entry, path is null || !File.Exists(path) ? new Row(false, false, false, false, 0, "the file is missing") : RoundTrip(path, temporary.FullName, keep));
            }
        }
        finally
        {
            temporary.Delete(recursive: true);
        }
    }

    /// <param name="path">The file.</param>
    /// <param name="temporary">A folder the saved files are written to and removed from.</param>
    /// <param name="keep">A folder that gets the workbook saved as it is (<c>plain/</c>) and written from the model (<c>rewritten/</c>) under its own name, or null.</param>
    public static Row RoundTrip(string path, string temporary, string? keep = null)
    {
        var watch = Stopwatch.StartNew();
        var trip = new Trip(path, Path.Combine(temporary, "saved" + Path.GetExtension(path)), keep);
        string? problem;
        try
        {
            problem = CorpusEntry.IsCsv(path) ? trip.Csv() : trip.Workbook();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            problem = Describe(ex);
        }
        finally
        {
            File.Delete(trip.Saved);
        }

        return new Row(trip.Opens, trip.Saves, trip.UnloadedIdentical, trip.RewriteEqual, watch.ElapsedMilliseconds, problem);
    }

    /// <summary>An exception without anything a file or a path could have put into it: the messages of the libraries are fixed sentences, those of others are not.</summary>
    public static string Describe(Exception ex) => ex switch
    {
        XlsxFormatException or XlsxLimitException or XlsxSaveException or CsvFormatException => $"{ex.GetType().Name}: {ex.Message}",
        SaveFailureException failure => $"{nameof(SaveFailureException)}: {failure.Reason}",
        _ => ex.GetType().Name,
    };

    private sealed class Trip(string path, string saved, string? keep)
    {
        public string Saved { get; } = saved;

        public bool Opens { get; private set; }

        public bool Saves { get; private set; }

        public bool UnloadedIdentical { get; private set; }

        public bool RewriteEqual { get; private set; }

        public string? Csv()
        {
            using var file = CsvFile.Open(path);
            file.ReadFirstScreen();
            var import = file.ReadRest();
            Opens = true;
            if (CsvProof.Check(path, import) is { } problem)
            {
                return problem;
            }

            // There is nothing to save yet and nothing that is not loaded.
            Saves = UnloadedIdentical = RewriteEqual = true;
            return null;
        }

        public string? Workbook()
        {
            using var original = XlsxFile.Open(path);
            original.ReadAll();
            Opens = true;
            using (var file = XlsxFile.Open(path))
            {
                var report = file.SaveAsync(Saved).GetAwaiter().GetResult();
                Keep("plain");
                if (EntryProof.Find(path, Saved, report, rewritesAll: false) is { } changed)
                {
                    return "a save without a change: " + changed;
                }
            }

            Saves = true;
            using (var file = XlsxFile.Open(path))
            {
                var report = file.SaveAsync(Saved, new XlsxSaveOptions(RewriteAll: true)).GetAwaiter().GetResult();
                Keep("rewritten");
                if (EntryProof.Find(path, Saved, report, rewritesAll: true) is { } changed)
                {
                    return "a full save: " + changed;
                }
            }

            UnloadedIdentical = true;
            using var rewritten = XlsxFile.Open(Saved);
            rewritten.ReadAll();
            if (WorkbookComparer.Differences(original.Workbook, rewritten.Workbook, 1) is [var difference, ..])
            {
                return "a full save lost something at " + difference;
            }

            RewriteEqual = true;
            return null;
        }

        private void Keep(string form)
        {
            if (keep is not null)
            {
                var folder = Directory.CreateDirectory(Path.Combine(keep, form)).FullName;
                File.Copy(Saved, Path.Combine(folder, Path.GetFileName(path)), overwrite: true);
            }
        }
    }
}
