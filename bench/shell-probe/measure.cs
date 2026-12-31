// Measurement script of the shell probe (bench/shell-probe/README.md, spec section 9).
//   dotnet run bench/shell-probe/measure.cs -- run --exe <probe> --mode empty|frame --case cold|warm|input|memory --out <csv> [--machine <name>] [--label <name>]
//   dotnet run bench/shell-probe/measure.cs -- run --target gallery --exe <RafficaGallery> --case cold|warm|input|memory --out <csv> [--machine <name>]
//   dotnet run bench/shell-probe/measure.cs -- run --target pdf --exe <RafficaPdf> --case cold|warm|thousand|second|scroll|memory --out <csv> [--machine <name>] [--testdata <folder>]
//   dotnet run bench/shell-probe/measure.cs -- run --target write --exe <RafficaWrite> --case cold|warm|thesis|second|scroll|memory|typing|typing-background|typing-pane|typing-sections-pane|typing-snapshot|typing-objects|typing-fields|typing-find|typing-review|typing-outline|typing-comments|typing-spell|format|structure|sections|objects|gesture|fields|find|review|comments|spell --out <csv> [--machine <name>] [--testdata <folder>]
//   dotnet run bench/shell-probe/measure.cs -- run --target write --exe <write-layout-bench> --case engine --out <csv> [--runs <n>] [--machine <name>] [--testdata <folder>]
//   dotnet run bench/shell-probe/measure.cs -- run --target sheets --exe <RafficaSheets> --case cold|warm|csv-1m|xlsx-1m|second|second-csv-1m|second-xlsx-1m|scroll-csv|scroll-xlsx|jump-csv|jump-xlsx|edit-1m|edit-50k|edit-early-1m|edit-early-50k|work-1m|work-50k|memory-csv|memory-xlsx --out <csv> [--machine <name>] [--testdata <folder of the large files>]
//   dotnet run bench/shell-probe/measure.cs -- size --publish-dir <dir> --fonts-dir <dir> --out <csv> [--target probe|gallery|pdf|write|sheets] [--mode frame] [--machine <name>] [--app <bundle dir>] [--dmg <file>]
//   dotnet run bench/shell-probe/measure.cs -- size --check <win-x64|linux-x64|osx-x64|osx-arm64> --publish-dir <dir> --fonts-dir <dir> [--target gallery|pdf|write|sheets] [--app <bundle dir> --dmg <file>: pdf on macOS]
//   dotnet run bench/shell-probe/measure.cs -- check --platform windows|linux|macos --in "<csv glob>" [--target gallery|pdf|write|sheets] [--summary <md>]
//   dotnet run bench/shell-probe/measure.cs -- budgets --in <csv>... --out <md>
//   dotnet run bench/shell-probe/measure.cs -- selftest
// CSV columns: machine,mode,case,run,value,unit. unit is ms or bytes. Rows of the case input carry the statistic
// (median, p99, max) in the column run; rows of the case size carry total, zip, fonts, native, app or dmg (the last two: the macOS bundle and disk image). The gallery
// (--target gallery) writes the mode gallery, the PDF app (--target pdf) the mode pdf; its cases are cold, warm, thousand, second, scroll
// (rows p99 and max per run in the column run) and memory. check --target pdf judges against the recorded limits (see CheckCommand).
// The Write app (--target write) writes the mode write; its cases are cold, warm, thesis, second, scroll, memory, typing (the app's --measure-typing: per case and view the
// median and the 95th percentile of the keystrokes, rows typing/<case>-<view>-median and -p95, and typing-first/<when>-<view>) typing-pane (the typing run with the formatting pane open: the same rows as typing,
// recorded as typing/pane-<case>-<view>-p95 so that the worst p95 of typing holds them), format (the app's --measure-format: bold on one word and the alignment of one paragraph at the places of the
// typing run, rows format/<kind>/<place>-<view>-median and -p95; the metric format is the worst p95), structure (the app's --measure-structure: three chapter moves, the heading numbering on and off and a numbered list toggle, rows structure/<case>-median and -p95, structure-refresh/<case>-ms; the metric structure is the worst median of the three move rows, a fixed 100 ms limit on every platform, the far-caret row recorded only), typing-sections-pane (the typing run with the Sections pane open, rows typing/sections-pane-<case>-<view>-p95: they count into typing), sections (the app's --measure-sections: Number pages from page 3, an appendix prefix, removing a section marker, the page setup of the whole document and of one section, a footer page number, rows sections/<case>-median and -p95, sections-full/<case>-median-ms and -max-ms (the full layout after the command), sections-refresh/<case>-ms; the metric sections is the worst median of the six rows and has NO limit yet: recorded, check says "not judged") and engine (the median of
// objects (the app's --measure-objects: a table inserted, a row added, two cells merged, borders set, a picture inserted, pasted, resized and moved, a footnote inserted and deleted, rows objects/<case>-median and -p95, objects-refresh/<case>-ms; the metric objects is the worst median of the ten, a fixed limit on every platform), gesture (--measure-gesture: pointer moves of six drag kinds, rows gesture/<kind>-median and -p95; the metric gesture is the worst p95, the fixed 16 ms) and typing-objects (typing in a paragraph that holds a picture and in a table cell, rows typing/objects-<case>-<view>-p95: they count into typing),
// fields (--measure-fields: the field commands and the field refresh, rows fields/<case>-median and -p95, fields-settle/<case>-..., fields-open/...; the metric fields is the worst median of the four commands and the metric settle the worst flush median of fields-settle, each a fixed limit on every platform),
// typing-fields (--measure-typing-fields: typing in a document with a table of contents while the field refresh runs at the pauses, rows typing/fields-<case>-<view>-p95: they count into typing; fields-refresh/... recorded),
// find (--measure-find: the first hit after the find text changed, Find next to a far page, Replace all of a word with hundreds of hits and a link inserted, rows find/<case>-median and -p95, find-split/..., find-turns/..., find-link-first/...; the metrics find-first, find-next, find-replace-all and find-link are the medians of the four cases, each a fixed limit on every platform),
// review (--measure-review: accept and reject the change at the caret, accept and reject all, the switch to Final and Next change on the thesis with 200 tracked changes, rows review/<case>-median and -p95, review-split/..., review-refresh/<case>-ms; the metric review is the worst median of the six rows, a fixed limit on every platform),
// typing-review (--measure-typing-review: typing with the revisions pane open on the same document, rows typing/review-<case>-<view>-p95: they count into typing),
// typing-outline (--measure-typing-outline: typing with the Outline pane open on the thesis, rows typing/outline-<case>-<view>-p95: they count into typing),
// comments (--measure-comments: add, reply, resolve, delete-thread and the first opening of the comments pane on the thesis with 300 comments, rows comments/<case>-median and -p95, comments-split/..., comments-refresh/<case>-ms; the metric comments is the worst median of the five rows, a fixed limit on every platform),
// typing-comments (--measure-typing-comments: typing outside and inside a comment range and a Right, Left, Shift+Right, Shift+Left sequence with the comments pane open, rows typing/comments-<case>-<view>-p95: they count into typing),
// spell (--measure-spell: the dictionary loads, the cold and warm first pass over the paragraphs in view, the full pass over the thesis, the time of a suggestion and the memory with the dictionary loaded, rows spell/<case>-median and -p95 and spell-memory/...-bytes; the metric spell is the median over the launches of the cold first pass, a fixed limit on every platform; the rest is recorded),
// typing-spell (--measure-typing-spell: typing in the middle of the body and in a table cell after the whole body is checked, with the marks drawn, rows typing/spell-<case>-<view>-p95: they count into typing),
// typing-find (--measure-typing-find: typing with the find bar open while the search recounts, rows typing/find-<case>-<view>-p95: they count into typing; find-typing-turns/... recorded) and engine (the median of
// write-layout-bench run, one row). check --target write judges only the metrics that have a limit (see s_writeBudgets).
// The Sheets app (--target sheets) writes the mode sheets. Its small files are those of testdata/sheets-corpus (run from the repository root), its large ones those of --testdata (default artifacts/sheets-corpus,
// made by sheets-corpus generate --large). The cases: cold and warm (the first cells of a small file), csv-1m and xlsx-1m (those of a file of 1,000,000 rows), second, second-csv-1m and second-xlsx-1m (a file handed
// to the running instance; also the rows <case>-cells/<run>, the time to the end of the painting that first showed its cells, recorded and never judged), scroll-csv and
// scroll-xlsx (--measure-scroll, rows <case>/p95, p99, max, gap-p99, gen2, gc-pause), jump-csv and jump-xlsx (--measure-jump, rows <case>/end, home, max, latency),
// edit-1m and edit-50k (--measure-edit on the two large workbooks: the first entry after the file was read and the median of 20 more, rows <case>/first and few with the wall time of the key, the worker up to the scenes with the edit, what the worker does behind them until it is idle, the
// build, the painting and the buttons that go on and off with an entry, those parts as first-key, first-worker, first-rest, ..., and first-gap and few-gap, the time from the key to the painted frame, which is recorded and never judged), edit-early-1m and edit-early-50k
// (--measure-edit-early, rows <case>/early and its parts: an entry typed as soon as the first page is there, recorded and never judged), work-1m (--measure-work, a recovery copy and a save, rows work-1m/copy and save) and work-50k
// (an entry with many dependents and a row inserted at the top of the rules, rows work-50k/many and insert), each with the time until the worker is idle, <name>-shown until the frame with the change,
// and <name>-gap and <name>-gap-median from an arrow key pressed meanwhile to its frame, recorded and never judged, and memory-csv and memory-xlsx. check --target sheets judges against s_sheetsBudgets (see CheckCommand).
//
// Exit codes: 0 ok, 1 a failed run, a value above its limit (or a failed selftest), 2 usage error (or no limits recorded for the binding
// platform of target pdf or sheets, or none of the judged metrics of target write: a table without limits never passes).

using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Text;

const string Usage =
    "usage: dotnet run bench/shell-probe/measure.cs -- run --exe <probe> --mode empty|frame --case cold|warm|input|memory --out <csv> [--machine <name>]\n" +
    "       dotnet run bench/shell-probe/measure.cs -- size --publish-dir <dir> --fonts-dir <dir> --out <csv> [--mode frame] [--machine <name>]\n" +
    "       dotnet run bench/shell-probe/measure.cs -- budgets --in <csv>... --out <md>\n" +
    "       dotnet run bench/shell-probe/measure.cs -- selftest";

if (args.Length == 0)
{
    Console.Error.WriteLine(Usage);
    return 2;
}

if (args[0] == "selftest")
{
    return SelfTest.Run();
}

var options = Options.Parse(args[1..], out var usageError);
if (options is null)
{
    return Fail($"{usageError}\n{Usage}");
}

return args[0] switch
{
    "run" => RunCommand.Execute(options),
    "size" => SizeCommand.Execute(options),
    "budgets" => BudgetsCommand.Execute(options),
    "check" => CheckCommand.Execute(options),
    _ => Fail(Usage),
};

static int Fail(string message)
{
    Console.Error.WriteLine(message);
    return 2;
}

/// <summary>Medians, the nearest-rank percentile and the budget rules of spec section 9.4.</summary>
static class Stats
{
    public const double Tolerance = 1.25;
    public const long MiB = 1024 * 1024;

    /// <summary>The median; the mean of the two middle values for an even count.</summary>
    public static double Median(IReadOnlyCollection<double> values)
    {
        if (values.Count == 0)
        {
            throw new ArgumentException("No values.", nameof(values));
        }

        var sorted = values.Order().ToArray();
        var middle = sorted.Length / 2;
        return sorted.Length % 2 == 1 ? sorted[middle] : (sorted[middle - 1] + sorted[middle]) / 2;
    }

    /// <summary>The nearest-rank 99th percentile: the value at rank ceil(0.99 × n).</summary>
    public static double NearestRankP99(IReadOnlyCollection<double> values)
    {
        var sorted = values.Order().ToArray();
        return sorted[(int)Math.Ceiling(0.99 * sorted.Length) - 1];
    }

    /// <summary>The budget of a time: the median rounded up to the next 10 ms.</summary>
    public static double BudgetMs(double median) => Math.Ceiling(median / 10) * 10;

    /// <summary>The budget of memory: the median rounded up to the next 5 MiB.</summary>
    public static long BudgetBytesMemory(double bytes) => (long)Math.Ceiling(bytes / (5 * MiB)) * 5 * MiB;

    /// <summary>The budget of a size: the median rounded up to the next MiB.</summary>
    public static long BudgetBytesSize(double bytes) => (long)Math.Ceiling(bytes / MiB) * MiB;

    /// <summary>The limit of a check: budget × 1.25 (as in the predecessor).</summary>
    public static double Limit(double budget) => budget * Tolerance;
}

/// <summary>CSV text with the invariant culture, and the lines the probe writes.</summary>
static class Lines
{
    public const string CsvHeader = "machine,mode,case,run,value,unit";

    /// <summary>One CSV row. Never culture dependent: a decimal comma would split the value.</summary>
    public static string Csv(string machine, string mode, string @case, string run, double value, string unit) =>
        string.Create(CultureInfo.InvariantCulture, $"{machine},{mode},{@case},{run},{value:0.##},{unit}");

    /// <summary>Reads <c>input median-ms=… p99-ms=… max-ms=…</c> (invariant culture).</summary>
    public static bool TryParseInput(string line, out double median, out double p99, out double max)
    {
        median = p99 = max = 0;
        var parts = line.Split(' ');
        return parts is ["input", var a, var b, var c]
            && TryValue(a, "median-ms=", out median)
            && TryValue(b, "p99-ms=", out p99)
            && TryValue(c, "max-ms=", out max);
    }

    /// <summary>Reads <c>memory-bytes &lt;n&gt;</c>.</summary>
    public static bool TryParseMemory(string line, out long bytes)
    {
        const string Prefix = "memory-bytes ";
        bytes = 0;
        return line.StartsWith(Prefix, StringComparison.Ordinal)
            && long.TryParse(line.AsSpan(Prefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out bytes);
    }

    /// <summary>Reads <c>scroll p99-ms=… max-ms=…</c> of the PDF app (invariant culture).</summary>
    public static bool TryParseScroll(string line, out double p99, out double max)
    {
        p99 = max = 0;
        var parts = line.Split(' ');
        return parts is ["scroll", var a, var b] && TryValue(a, "p99-ms=", out p99) && TryValue(b, "max-ms=", out max);
    }

    /// <summary>Reads <c>second-page ms=…</c> of the PDF app (invariant culture).</summary>
    public static bool TryParseSecond(string line, out double ms)
    {
        ms = 0;
        var parts = line.Split(' ');
        return parts is ["second-page", var a] && TryValue(a, "ms=", out ms);
    }

    /// <summary>Reads <c>second-cells ms=…</c> of the Sheets app (invariant culture).</summary>
    public static bool TryParseSecondCells(string line, out double ms)
    {
        ms = 0;
        var parts = line.Split(' ');
        return parts is ["second-cells", var a] && TryValue(a, "ms=", out ms);
    }

    /// <summary>Reads <c>grid-scroll p95-ms=… p99-ms=… max-ms=… gap-p99-ms=… gen2=… gc-pause-ms=…</c> of the Sheets app (invariant culture); the keys are the words without <c>-ms</c>.</summary>
    public static bool TryParseGridScroll(string line, out List<(string Key, double Value)> values) => TryParseGrid("grid-scroll", s_gridScrollWords, line, out values);

    /// <summary>Reads <c>grid-jump end-ms=… home-ms=… max-ms=… latency-ms=…</c> of the Sheets app, as <see cref="TryParseGridScroll"/>.</summary>
    public static bool TryParseGridJump(string line, out List<(string Key, double Value)> values) => TryParseGrid("grid-jump", s_gridJumpWords, line, out values);

    /// <summary>
    /// Reads <c>grid-edit case=… ms=… key-ms=… worker-ms=… rest-ms=… build-ms=… paint-ms=… buttons-ms=… gap-ms=…</c> of the Sheets app, as <see cref="TryParseGridScroll"/>. The keys have the name of the case: <c>first</c> is the whole,
    /// <c>first-key</c> and the others are its parts.
    /// </summary>
    public static bool TryParseGridEdit(string line, out List<(string Key, double Value)> values) => TryParseGridCase("grid-edit", ["first", "few", "early"], s_gridEditWords, line, out values);

    /// <summary>Reads <c>grid-work case=… ms=… shown-ms=… gap-ms=… gap-median-ms=…</c> of the Sheets app, as <see cref="TryParseGridEdit"/>.</summary>
    public static bool TryParseGridWork(string line, out List<(string Key, double Value)> values) => TryParseGridCase("grid-work", ["many", "insert", "copy", "save"], s_gridWorkWords, line, out values);

    private static bool TryParseGridCase(string kind, string[] cases, string[] words, string line, out List<(string Key, double Value)> values)
    {
        values = [];
        var parts = line.Split(' ');
        if (parts.Length < 2 || parts[0] != kind || cases.FirstOrDefault(c => parts[1] == "case=" + c) is not { } name
            || !TryParseGrid(kind, words, string.Join(' ', [kind, .. parts[2..]]), out var found))
        {
            return false;
        }

        values = [.. found.Select(f => (f.Key == "ms" ? name : $"{name}-{f.Key}", f.Value))];
        return true;
    }

    private static readonly string[] s_gridWorkWords = ["ms", "shown-ms", "gap-ms", "gap-median-ms"];

    private static readonly string[] s_gridEditWords = ["ms", "key-ms", "worker-ms", "rest-ms", "build-ms", "paint-ms", "buttons-ms", "gap-ms"];

    private static readonly string[] s_gridScrollWords = ["p95-ms", "p99-ms", "max-ms", "gap-p99-ms", "gen2", "gc-pause-ms"];

    private static readonly string[] s_gridJumpWords = ["end-ms", "home-ms", "max-ms", "latency-ms"];

    // Exactly these words in this order: a line that lost or gained one is not read at all.
    private static bool TryParseGrid(string kind, string[] words, string line, out List<(string Key, double Value)> values)
    {
        values = [];
        var parts = line.Split(' ');
        if (parts.Length != words.Length + 1 || parts[0] != kind)
        {
            return false;
        }

        for (var i = 0; i < words.Length; i++)
        {
            if (!TryValue(parts[i + 1], words[i] + "=", out var value))
            {
                return false;
            }

            values.Add((words[i].EndsWith("-ms", StringComparison.Ordinal) ? words[i][..^"-ms".Length] : words[i], value));
        }

        return true;
    }

    /// <summary>Reads <c>typing case=… view=… n=… median-ms=… p95-ms=… max-ms=…</c> of the Write app (invariant culture).</summary>
    public static bool TryParseTyping(string line, out string name, out string view, out double median, out double p95, out double max) =>
        TryParseRow("typing", line, out name, out view, out median, out p95, out max);

    /// <summary>Reads <c>format case=… view=… n=… median-ms=… p95-ms=… max-ms=…</c> of the Write app (the same words as a typing row, the case is <c>&lt;kind&gt;/&lt;place&gt;</c>; invariant culture).</summary>
    public static bool TryParseFormat(string line, out string name, out string view, out double median, out double p95, out double max) =>
        TryParseRow("format", line, out name, out view, out median, out p95, out max);

    /// <summary>Reads <c>structure case=… view=… n=… median-ms=… p95-ms=… max-ms=…</c> of the Write app (the case is a name of <c>WriteRun.StructureNames</c>; invariant culture).</summary>
    public static bool TryParseStructure(string line, out string name, out string view, out double median, out double p95, out double max) =>
        TryParseRow("structure", line, out name, out view, out median, out p95, out max);

    /// <summary>Reads <c>structure-refresh case=… view=… n=1 ms=…</c> of the Write app (the debounced refresh of the ribbon states after a case, in ms).</summary>
    public static bool TryParseStructureRefresh(string line, out string name, out double ms) => TryParseRefresh("structure-refresh", line, out name, out ms);

    /// <summary>Reads <c>sections case=… view=… n=… median-ms=… p95-ms=… max-ms=…</c> of the Write app (the case is a name of <c>WriteRun.SectionsNames</c>; invariant culture).</summary>
    public static bool TryParseSections(string line, out string name, out string view, out double median, out double p95, out double max) =>
        TryParseRow("sections", line, out name, out view, out median, out p95, out max);

    /// <summary>Reads <c>review case=… view=… n=… median-ms=… p95-ms=… max-ms=…</c> of the Write app (the case is a name of <c>WriteRun.ReviewNames</c>; invariant culture).</summary>
    public static bool TryParseReview(string line, out string name, out string view, out double median, out double p95, out double max) =>
        TryParseRow("review", line, out name, out view, out median, out p95, out max);

    /// <summary>Reads <c>comments case=… view=… n=… median-ms=… p95-ms=… max-ms=…</c> of the Write app (the case is a name of <c>WriteRun.CommentsNames</c>; invariant culture).</summary>
    public static bool TryParseComments(string line, out string name, out string view, out double median, out double p95, out double max) =>
        TryParseRow("comments", line, out name, out view, out median, out p95, out max);

    /// <summary>Reads <c>comments-refresh case=… view=… n=1 ms=…</c> of the Write app (the debounced reads after a case: the marks of the anchors, the pane and the ribbon states, in ms).</summary>
    public static bool TryParseCommentsRefresh(string line, out string name, out double ms) => TryParseRefresh("comments-refresh", line, out name, out ms);

    /// <summary>Reads <c>spell case=… view=… n=… median-ms=… p95-ms=… max-ms=…</c> of the Write app (the case is a name of <c>WriteRun.SpellNames</c> or one of the extra recorded ones; invariant culture).</summary>
    public static bool TryParseSpell(string line, out string name, out string view, out double median, out double p95, out double max) =>
        TryParseRow("spell", line, out name, out view, out median, out p95, out max);

    /// <summary>Reads <c>spell-memory before-bytes=… after-bytes=… workingset-after-bytes=…</c> of the Write app (the memory with the dictionary of the document loaded, with the German one loaded too, and the working set after; invariant culture).</summary>
    public static bool TryParseSpellMemory(string line, out double before, out double after, out double workingSet)
    {
        before = after = workingSet = 0;
        var parts = line.Split(' ');
        return parts is ["spell-memory", var a, var b, var c]
            && TryValue(a, "before-bytes=", out before)
            && TryValue(b, "after-bytes=", out after)
            && TryValue(c, "workingset-after-bytes=", out workingSet);
    }

    /// <summary>Reads <c>review-refresh case=… view=… n=1 ms=…</c> of the Write app (the debounced refresh of the ribbon states after a case, in ms).</summary>
    public static bool TryParseReviewRefresh(string line, out string name, out double ms) => TryParseRefresh("review-refresh", line, out name, out ms);

    /// <summary>Reads <c>objects case=… view=… n=… median-ms=… p95-ms=… max-ms=…</c> of the Write app (the case is a name of <c>WriteRun.ObjectsNames</c>; invariant culture).</summary>
    public static bool TryParseObjects(string line, out string name, out string view, out double median, out double p95, out double max) =>
        TryParseRow("objects", line, out name, out view, out median, out p95, out max);

    /// <summary>Reads <c>objects-refresh case=… view=… n=1 ms=…</c> of the Write app (the debounced refresh of the ribbon states after a case, in ms).</summary>
    public static bool TryParseObjectsRefresh(string line, out string name, out double ms) => TryParseRefresh("objects-refresh", line, out name, out ms);

    /// <summary>Reads <c>gesture case=… view=… n=… median-ms=… p95-ms=… max-ms=…</c> of the Write app (the case is a name of <c>WriteRun.GestureNames</c>; invariant culture).</summary>
    public static bool TryParseGesture(string line, out string name, out string view, out double median, out double p95, out double max) =>
        TryParseRow("gesture", line, out name, out view, out median, out p95, out max);

    /// <summary>Reads <c>sections-refresh case=… view=… n=1 ms=…</c> of the Write app (the debounced refresh after a case, in ms).</summary>
    public static bool TryParseSectionsRefresh(string line, out string name, out double ms) => TryParseRefresh("sections-refresh", line, out name, out ms);

    /// <summary>Reads <c>sections-full case=… view=… n=… median-ms=… max-ms=…</c> of the Write app (the time from a section command until the layout of the whole document is complete, in ms).</summary>
    public static bool TryParseSectionsFull(string line, out string name, out double median, out double max)
    {
        name = string.Empty;
        median = max = 0;
        var parts = line.Split(' ');
        if (parts is not ["sections-full", var a, _, _, var c, var d] || !a.StartsWith("case=", StringComparison.Ordinal))
        {
            return false;
        }

        name = a["case=".Length..];
        return name.Length > 0 && TryValue(c, "median-ms=", out median) && TryValue(d, "max-ms=", out max);
    }

    /// <summary>Reads <c>fields case=… view=… n=… median-ms=… p95-ms=… max-ms=…</c> of the Write app (the case is a name of <c>WriteRun.FieldsNames</c>; invariant culture).</summary>
    public static bool TryParseFields(string line, out string name, out string view, out double median, out double p95, out double max) =>
        TryParseRow("fields", line, out name, out view, out median, out p95, out max);

    /// <summary>Reads <c>find case=… view=… n=… median-ms=… p95-ms=… max-ms=…</c> of the Write app (the case is a name of <c>WriteRun.FindNames</c>; invariant culture).</summary>
    public static bool TryParseFind(string line, out string name, out string view, out double median, out double p95, out double max) =>
        TryParseRow("find", line, out name, out view, out median, out p95, out max);

    /// <summary>
    /// Reads a line of the fields and find runs that is a word followed by key=value words (<c>fields-open</c>, <c>fields-settle</c>, <c>fields-refresh</c>, <c>find-turns</c>, <c>find-link-first</c>): <c>case</c> (empty when the line has none) and <c>view</c> are names, every
    /// other word a number (invariant culture). False for another kind of line, a word without a value or a value that is no finite number.
    /// </summary>
    public static bool TryParseWords(string kind, string line, out string name, out string view, out Dictionary<string, double> values)
    {
        name = view = string.Empty;
        values = [];
        var parts = line.Split(' ');
        if (parts.Length < 2 || parts[0] != kind)
        {
            return false;
        }

        foreach (var part in parts.Skip(1))
        {
            var at = part.IndexOf('=', StringComparison.Ordinal);
            if (at <= 0)
            {
                return false;
            }

            var key = part[..at];
            var value = part[(at + 1)..];
            if (key == "case")
            {
                name = value;
            }
            else if (key == "view")
            {
                view = value;
            }
            else if (double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) && double.IsFinite(number))
            {
                values[key] = number;
            }
            else
            {
                return false;
            }
        }

        return values.Count > 0;
    }

    private static bool TryParseRefresh(string kind, string line, out string name, out double ms)
    {
        name = string.Empty;
        ms = 0;
        var parts = line.Split(' ');
        if (parts.Length < 5 || parts[0] != kind || !parts[1].StartsWith("case=", StringComparison.Ordinal))
        {
            return false;
        }

        name = parts[1]["case=".Length..];
        return name.Length > 0 && TryValue(parts[4], "ms=", out ms);
    }

    /// <summary>
    /// The recorded split of one typing row: every further key=value word of the line after the seven of the contract (handler-median-ms, frame-median-ms, frame-p95-ms, render-median-ms, render-p95-ms, draw-median-ms, draw-p95-ms),
    /// as (word without its trailing <c>=</c>, value). A word that is not one of them or has no number is skipped; a line without any gives an empty list.
    /// </summary>
    public static List<(string Key, double Value)> TypingSplit(string line)
    {
        var split = new List<(string, double)>();
        var parts = line.Split(' ');
        for (var i = 7; i < parts.Length; i++)
        {
            foreach (var key in s_splitKeys)
            {
                if (TryValue(parts[i], key + "=", out var value))
                {
                    split.Add((key, value));
                }
            }
        }

        return split;
    }

    private static readonly string[] s_phaseNames = ["lease", "operation", "selection", "layout", "changed", "selection-event", "v-current", "v-scrollbars", "v-blink", "v-caret", "v-invalidate", "v-publish", "v-notify", "v-ime", "tab-dirty", "rest"];

    private static readonly string[] s_splitKeys = ["handler-median-ms", "render-median-ms", "render-p95-ms", "draw-median-ms", "draw-p95-ms", "frame-median-ms", "frame-p95-ms", "alloc-median-kb", "alloc-p95-kb", "gc0", "gc1", "gc2", "gc-pause-ms", .. s_phaseNames.SelectMany(n => new[] { $"ph-{n}-median-ms", $"ph-{n}-p95-ms" })];

    private static bool TryParseRow(string kind, string line, out string name, out string view, out double median, out double p95, out double max)
    {
        name = view = string.Empty;
        median = p95 = max = 0;
        var parts = line.Split(' ');
        // The first seven words are the contract; further key=value words (handler-median-ms, frame-median-ms, frame-p95-ms: the record of where the time goes) are ignored.
        if (parts is not [var first, var a, var b, var n, var c, var d, var e, ..] || first != kind
            || !a.StartsWith("case=", StringComparison.Ordinal) || !b.StartsWith("view=", StringComparison.Ordinal) || !n.StartsWith("n=", StringComparison.Ordinal))
        {
            return false;
        }

        name = a["case=".Length..];
        view = b["view=".Length..];
        return name.Length > 0 && view.Length > 0 && TryValue(c, "median-ms=", out median) && TryValue(d, "p95-ms=", out p95) && TryValue(e, "max-ms=", out max);
    }

    /// <summary>Reads <c>typing-refresh case=… view=… n=1 ms=… ...</c> of the Write app (the pane run: the debounced refresh of the display after a job; the total in ms, invariant culture).</summary>
    public static bool TryParseTypingRefresh(string line, out string name, out string view, out double ms)
    {
        name = view = string.Empty;
        ms = 0;
        var parts = line.Split(' ');
        if (parts is not ["typing-refresh", var a, var b, _, var c, ..] || !a.StartsWith("case=", StringComparison.Ordinal) || !b.StartsWith("view=", StringComparison.Ordinal))
        {
            return false;
        }

        name = a["case=".Length..];
        view = b["view=".Length..];
        return name.Length > 0 && view.Length > 0 && TryValue(c, "ms=", out ms);
    }

    /// <summary>Reads <c>typing-background n=... incomplete=... median-ms=... ...</c> of the Write app: every key=value word as a number (invariant culture).</summary>
    public static bool TryParseTypingBackground(string line, out Dictionary<string, double> values)
    {
        values = [];
        var parts = line.Split(' ');
        if (parts.Length < 2 || parts[0] != "typing-background")
        {
            return false;
        }

        foreach (var part in parts.Skip(1))
        {
            var at = part.IndexOf('=', StringComparison.Ordinal);
            if (at <= 0 || !double.TryParse(part.AsSpan(at + 1), NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
            {
                return false;
            }

            values[part[..at]] = value;
        }

        string[] required = ["n", "incomplete", "median-ms", "p95-ms", "max-ms", "lease-median-ms", "lease-p95-ms", "lease-max-ms", "incomplete-median-ms", "incomplete-max-ms"];
        return required.All(values.ContainsKey);
    }

    /// <summary>Reads <c>snapshot n=... lease-median-ms=... lease-max-ms=... total-median-ms=... total-max-ms=...</c> of the Write app: every key=value word as a number (invariant culture).</summary>
    public static bool TryParseSnapshot(string line, out Dictionary<string, double> values)
    {
        values = [];
        var parts = line.Split(' ');
        if (parts.Length < 2 || parts[0] != "snapshot")
        {
            return false;
        }

        foreach (var part in parts.Skip(1))
        {
            var at = part.IndexOf('=', StringComparison.Ordinal);
            if (at <= 0 || !double.TryParse(part.AsSpan(at + 1), NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
            {
                return false;
            }

            values[part[..at]] = value;
        }

        string[] required = ["n", "lease-median-ms", "lease-max-ms", "total-median-ms", "total-max-ms"];
        return required.All(values.ContainsKey);
    }

    /// <summary>Reads <c>typing-first when=… view=… ms=…</c> of the Write app (invariant culture).</summary>
    public static bool TryParseTypingFirst(string line, out string when, out string view, out double ms)
    {
        when = view = string.Empty;
        ms = 0;
        var parts = line.Split(' ');
        if (parts is not ["typing-first", var a, var b, var c] || !a.StartsWith("when=", StringComparison.Ordinal) || !b.StartsWith("view=", StringComparison.Ordinal))
        {
            return false;
        }

        when = a["when=".Length..];
        view = b["view=".Length..];
        return when.Length > 0 && view.Length > 0 && TryValue(c, "ms=", out ms);
    }

    private static bool TryValue(string text, string prefix, out double value)
    {
        value = 0;
        return text.StartsWith(prefix, StringComparison.Ordinal)
            && double.TryParse(text.AsSpan(prefix.Length), NumberStyles.Float, CultureInfo.InvariantCulture, out value);
    }
}

/// <summary>Starts the probe once and reads its output.</summary>
static class Runner
{
    /// <summary>How long the script waits for a run; the probe ends itself after 30 s with exit code 3.</summary>
    public static TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(45);

    /// <summary>
    /// Runs the probe. Returns the whole stdout and the milliseconds from just before <see cref="Process.Start()"/> to
    /// the moment the line starting with <paramref name="timedLine"/> was read (null when there is none), or why the
    /// run failed.
    /// </summary>
    public static (string? Output, double? LineMs, string? Error) RunOnce(string exe, string[] arguments, string timedLine = "first-frame")
    {
        var info = new ProcessStartInfo(exe)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = new UTF8Encoding(false),
            StandardErrorEncoding = new UTF8Encoding(false),
        };
        foreach (var argument in arguments)
        {
            info.ArgumentList.Add(argument);
        }

        var start = Stopwatch.GetTimestamp();
        using var process = Process.Start(info);
        if (process is null)
        {
            return (null, null, $"{exe} could not be started");
        }

        // stdout is read line by line on a thread of its own, so the time is taken right when the line arrives.
        double? lineMs = null;
        var output = new StringBuilder();
        var reader = new Thread(() =>
        {
            while (process.StandardOutput.ReadLine() is { } line)
            {
                var now = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                lock (output)
                {
                    output.AppendLine(line);
                    if (lineMs is null && line.StartsWith(timedLine, StringComparison.Ordinal))
                    {
                        lineMs = now;
                    }
                }
            }
        })
        { IsBackground = true };
        reader.Start();
        var errorTask = process.StandardError.ReadToEndAsync();

        if (!process.WaitForExit(Timeout))
        {
            process.Kill(entireProcessTree: true);
            process.WaitForExit();
            return (null, null, $"time limit of {Timeout.TotalSeconds:0} s exceeded, process killed");
        }

        reader.Join(TimeSpan.FromSeconds(5));
        var error = errorTask.GetAwaiter().GetResult().Trim();
        string text;
        double? ms;
        lock (output)
        {
            text = output.ToString().Trim();
            ms = lineMs;
        }

        if (process.ExitCode != 0)
        {
            return (null, null, $"exit code {process.ExitCode}{(error.Length > 0 ? $", stderr: {error}" : string.Empty)}{(text.Length > 0 ? $", stdout: {text}" : string.Empty)}");
        }

        return ms is null
            ? (null, null, $"no line \"{timedLine}\" on stdout (stdout: '{text}', stderr: '{error}')")
            : (text, ms, null);
    }
}

/// <summary>The command line: <c>--name value</c> pairs, <c>--in</c> takes one or more values.</summary>
sealed class Options
{
    private readonly Dictionary<string, List<string>> _values = [];

    public string? Get(string name) => _values.TryGetValue(name, out var list) ? list[^1] : null;

    public IReadOnlyList<string> GetAll(string name) => _values.TryGetValue(name, out var list) ? list : [];

    public static Options? Parse(string[] args, out string error)
    {
        var options = new Options();
        for (var i = 0; i < args.Length; i++)
        {
            if (!args[i].StartsWith("--", StringComparison.Ordinal))
            {
                error = $"unexpected argument: {args[i]}";
                return null;
            }

            var name = args[i];
            var list = new List<string>();
            while (i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal))
            {
                list.Add(args[++i]);
                if (name != "--in")
                {
                    break;
                }
            }

            if (list.Count == 0)
            {
                error = $"{name} needs a value";
                return null;
            }

            options._values[name] = list;
        }

        error = string.Empty;
        return options;
    }

    public string? Require(params string[] names) => names.FirstOrDefault(n => Get(n) is null && GetAll(n).Count == 0);
}

/// <summary>The warning for a machine without a usable compositor rate (the predecessor's DwmFlush check).</summary>
static class FrameCadence
{
    /// <summary>A median DWM interval above this (below 25 Hz) makes the measured times invalid.</summary>
    public const double SlowIntervalMs = 40;

    private const int Samples = 5;

    public static readonly TimeSpan ProbeTimeout = TimeSpan.FromSeconds(2);

    /// <summary>Returns a warning when the composition is missing or too slow, otherwise null. Never throws.</summary>
    public static string? Measure()
    {
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        try
        {
            // On a pool thread, so that a DwmFlush that does not return cannot stall the script.
            var probe = Task.Run(Probe);
            if (!probe.Wait(ProbeTimeout))
            {
                return AssessFailure($"DwmFlush did not return within {ProbeTimeout.TotalSeconds:0} s");
            }

            var (hr, median) = probe.Result;
            return Assess(hr, median);
        }
        catch (Exception ex)
        {
            var inner = ex is AggregateException { InnerException: { } first } ? first : ex;
            return AssessFailure($"{inner.GetType().Name}: {inner.Message}");
        }
    }

    public static string AssessFailure(string reason) =>
        $"Warning: no desktop composition can be measured ({reason}). The probe then probably gets no or few frames, and the measurement is invalid.";

    /// <summary>A message for a GitHub Actions workflow command (escapes %, CR and LF).</summary>
    public static string ForAnnotation(string message) =>
        message.Replace("%", "%25", StringComparison.Ordinal).Replace("\r", "%0D", StringComparison.Ordinal).Replace("\n", "%0A", StringComparison.Ordinal);

    public static string? Assess(int hresult, double medianIntervalMs)
    {
        if (hresult != 0)
        {
            return string.Create(
                CultureInfo.InvariantCulture,
                $"Warning: no desktop composition (DwmFlush 0x{hresult:X8}), for example in a service session without a desktop. The probe then probably gets no frames, and the measurement is invalid.");
        }

        return medianIntervalMs > SlowIntervalMs
            ? string.Create(
                CultureInfo.InvariantCulture,
                $"Warning: the desktop composition shows a new image only every {medianIntervalMs:0} ms ({1000 / medianIntervalMs:0.0} Hz, 60 Hz expected). Every run contains up to two such waits; the times say nothing about the probe. The usual cause is a VM without a GPU, a display that is off or a remote session; a machine with a GPU and an active display measures validly.")
            : null;
    }

    private static (int HResult, double MedianMs) Probe()
    {
        var hr = DwmFlush();
        var intervals = new List<double>(Samples);
        var last = Stopwatch.GetTimestamp();
        for (var i = 0; i < Samples && hr == 0; i++)
        {
            hr = DwmFlush();
            var now = Stopwatch.GetTimestamp();
            intervals.Add(Stopwatch.GetElapsedTime(last, now).TotalMilliseconds);
            last = now;
        }

        return hr != 0 ? (hr, 0) : (0, Stats.Median(intervals));
    }

    [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
    private static extern int DwmFlush();
}

/// <summary><c>run</c>: the cases cold, warm, input and memory of one mode.</summary>
static class RunCommand
{
    private sealed record Case(string Name, int Runs, int Warmup, int PauseMs, string Switch);

    private static readonly Case[] Cases =
    [
        new("cold", 10, 0, 5000, "--measure-startup"),
        new("warm", 10, 3, 500, "--measure-startup"),
        new("input", 1, 0, 0, "--measure-input"),
        new("memory", 10, 0, 500, "--measure-memory"),
    ];

    /// <summary>The name of the case in the CSV: <c>--label</c> (for example cold-reboot) or the case itself.</summary>
    /// <summary>The number of measured runs: <c>--runs</c> (the cold run after a reboot is one) or the default of the case.</summary>
    public static int RunCount(Options o, int fallback) => int.TryParse(o.Get("--runs"), NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n > 0 ? n : fallback;

    /// <summary>The file next to a CSV that holds the warning about an invalid machine.</summary>
    public static string WarningPath(string csv) => csv + ".warning.txt";

    public static string Label(Options o) => o.Get("--label") ?? o.Get("--case")!;

    /// <summary>The arguments of one run. The gallery shows the frame view and gets a settings file of its own, so that a measurement never reads or writes the settings of the user; it has no <c>--mode</c>.</summary>
    public static string[] Arguments(string target, string? mode, string caseName, string settingsFile)
    {
        var caseSwitch = Cases.First(x => x.Name == caseName).Switch;
        return target == "gallery"
            ? ["--view", "frame", caseSwitch, "--settings-file", settingsFile]
            : ["--mode", mode!, caseSwitch];
    }

    /// <summary>The value of the CSV column <c>mode</c>: <c>gallery</c> for the gallery, else the probe's mode.</summary>
    public static string CsvMode(string target, string? mode) => target is "gallery" or "pdf" or "write" or "sheets" ? target : mode!;

    public static int Execute(Options o)
    {
        var target = o.Get("--target") ?? "probe";
        if (target is not ("probe" or "gallery" or "pdf" or "write" or "sheets"))
        {
            Console.Error.WriteLine("--target must be probe, gallery, pdf, write or sheets.");
            return 2;
        }

        if (target == "sheets")
        {
            return SheetsRun.Execute(o);
        }

        if (target == "pdf")
        {
            return PdfRun.Execute(o);
        }

        if (target == "write")
        {
            return WriteRun.Execute(o);
        }

        string[] required = target == "probe" ? ["--exe", "--mode", "--case", "--out"] : ["--exe", "--case", "--out"];
        if (o.Require(required) is { } missing)
        {
            Console.Error.WriteLine($"{missing} is required.");
            return 2;
        }

        if (target == "gallery" && o.Get("--mode") is not null)
        {
            Console.Error.WriteLine("--mode belongs to the probe; the gallery runs the frame view (--target gallery).");
            return 2;
        }

        var exe = Path.GetFullPath(o.Get("--exe")!);
        var mode = o.Get("--mode");
        var c = Cases.FirstOrDefault(x => x.Name == o.Get("--case"));
        if (c is null || (target == "probe" && mode is not ("empty" or "frame")) || !File.Exists(exe))
        {
            Console.Error.WriteLine(!File.Exists(exe) ? $"file not found: {exe}" : "--mode must be empty or frame (probe only) and --case cold, warm, input or memory.");
            return 2;
        }

        var machine = o.Get("--machine") ?? Environment.MachineName;
        var csvMode = CsvMode(target, mode);
        var name = $"{csvMode}/{c.Name}";
        Console.WriteLine($"{name}: {exe} {string.Join(' ', Arguments(target, mode, c.Name, "<settings file>"))}");
        if (c.Name == "cold")
        {
            Console.WriteLine("note: \"cold\" does not empty the file cache of the operating system; a real cold start is a manual measurement right after a reboot (cold-reboot).");
        }

        // Only a warning: the run itself stays as it is, whatever the machine. It is repeated next to the result.
        var warning = FrameCadence.Measure();
        if (warning is not null)
        {
            Warn(warning);
        }

        var rows = new List<string>();
        var values = new List<double>();
        string? failure = null;
        var runs = RunCount(o, c.Runs);
        for (var run = -c.Warmup + 1; run <= runs; run++)
        {
            // A fresh settings file per run (the gallery); it is never created by the script and removed afterwards.
            var settingsFile = Path.Combine(Path.GetTempPath(), $"raffica-measure-{Environment.ProcessId}-{Guid.NewGuid():N}.json");
            string? output;
            double? ms;
            string? error;
            try
            {
                (output, ms, error) = Runner.RunOnce(exe, Arguments(target, mode, c.Name, settingsFile), c.Name == "input" ? "input" : c.Name == "memory" ? "memory-bytes" : "first-frame");
            }
            finally
            {
                File.Delete(settingsFile);
            }

            if (error is not null)
            {
                failure = $"{name}: run {(run <= 0 ? "warm-up" : run.ToString(CultureInfo.InvariantCulture))} failed: {error}";
                break;
            }

            if (c.Name == "input")
            {
                var line = output!.Split('\n').Select(l => l.Trim()).First(l => l.StartsWith("input", StringComparison.Ordinal));
                if (!Lines.TryParseInput(line, out var median, out var p99, out var max))
                {
                    failure = $"{name}: unreadable line: {line}";
                    break;
                }

                foreach (var (stat, value) in new[] { ("median", median), ("p99", p99), ("max", max) })
                {
                    rows.Add(Lines.Csv(machine, csvMode, Label(o), stat, value, "ms"));
                    Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"  {stat}: {value:0.00} ms"));
                }

                values.Add(median);
                continue;
            }

            double value2;
            string unit;
            if (c.Name == "memory")
            {
                var line = output!.Split('\n').Select(l => l.Trim()).First(l => l.StartsWith("memory-bytes", StringComparison.Ordinal));
                if (!Lines.TryParseMemory(line, out var bytes))
                {
                    failure = $"{name}: unreadable line: {line}";
                    break;
                }

                (value2, unit) = (bytes, "bytes");
            }
            else
            {
                (value2, unit) = (ms!.Value, "ms");
            }

            var label = run <= 0 ? $"warm-up {run + c.Warmup}" : $"run {run}";
            Console.WriteLine(unit == "ms"
                ? string.Create(CultureInfo.InvariantCulture, $"  {label}: {value2:0.0} ms")
                : string.Create(CultureInfo.InvariantCulture, $"  {label}: {value2 / Stats.MiB:0.0} MiB"));
            if (run > 0)
            {
                values.Add(value2);
                rows.Add(Lines.Csv(machine, csvMode, Label(o), run.ToString(CultureInfo.InvariantCulture), value2, unit));
            }

            if (run < runs)
            {
                Thread.Sleep(c.PauseMs);
            }
        }

        WriteCsv(o.Get("--out")!, rows);
        if (warning is not null)
        {
            File.WriteAllText(WarningPath(Path.GetFullPath(o.Get("--out")!)), warning + Environment.NewLine, new UTF8Encoding(false));
        }

        if (failure is not null)
        {
            Repeat(warning);
            Console.Error.WriteLine($"FAILED: {failure}");
            return 1;
        }

        Console.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"{name}: median {Stats.Median(values):0.0}, min {values.Min():0.0}, max {values.Max():0.0} ({values.Count} {(c.Name == "input" ? "run, input in ms" : "runs")}{(c.Name == "memory" ? ", bytes" : string.Empty)})"));
        Repeat(warning);
        return 0;
    }

    /// <summary>The warning on the console and as a GitHub Actions annotation, so it also shows on the summary of the run.</summary>
    private static void Warn(string warning)
    {
        Console.WriteLine(warning);
        if (Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true")
        {
            Console.WriteLine($"::warning title=Shell probe measurement::{FrameCadence.ForAnnotation(warning)}");
        }
    }

    private static void Repeat(string? warning)
    {
        if (warning is not null)
        {
            Console.WriteLine($"Result with reservation: {warning}");
        }
    }

    public static void WriteCsv(string path, IReadOnlyList<string> rows)
    {
        var full = Path.GetFullPath(path);
        if (Path.GetDirectoryName(full) is { Length: > 0 } directory)
        {
            Directory.CreateDirectory(directory);
        }

        File.WriteAllText(full, Lines.CsvHeader + "\n" + string.Concat(rows.Select(r => r + "\n")), new UTF8Encoding(false));
        Console.WriteLine($"CSV: {full}");
    }
}

/// <summary>
/// <c>run --target pdf</c>: the cases of the PDF app (spec section 5). The app is started with its measurement switch, a file of
/// <c>testdata/pdfs</c> and a settings file in a fresh temporary folder per run (so a measurement never reads or writes the settings, the
/// recent files or the instance pipe of the user, and no run sees the recent file of the run before). The CSV mode is <c>pdf</c>.
/// </summary>
static class PdfRun
{
    /// <param name="Second">For a hand-over case, the file a second launch hands to the running instance; null for every other case.</param>
    public sealed record Case(string Name, int Runs, int Warmup, int PauseMs, string Switch, string File, string Line, string? Second = null);

    /// <summary>The file a second launch hands to the running instance in the case <c>second</c>.</summary>
    public const string SecondFile = "outline.pdf";

    public static readonly Case[] Cases =
    [
        new("cold", 10, 0, 5000, "--measure-startup", "hello_world.pdf", "first-page"),
        new("warm", 10, 3, 500, "--measure-startup", "hello_world.pdf", "first-page"),
        new("thousand", 10, 3, 500, "--measure-startup", "thousand-pages.pdf", "first-page"),
        new("second", 10, 1, 500, "--measure-second", "hello_world.pdf", "second-page", SecondFile),
        new("scroll", 5, 1, 500, "--measure-scroll", "thousand-pages.pdf", "scroll"),
        new("memory", 10, 0, 500, "--measure-memory", "thousand-pages.pdf", "memory-bytes"),
    ];

    /// <summary>The arguments of one run of the app: the switch, the settings file and the file to open.</summary>
    public static string[] Arguments(string caseName, string settingsFile, string testdata) => ArgumentsOf(Cases.First(x => x.Name == caseName), settingsFile, testdata);

    /// <summary>The arguments of one run of a case (of this target or of the Write target, which shares the run loop).</summary>
    public static string[] ArgumentsOf(Case c, string settingsFile, string testdata) => [c.Switch, "--settings-file", settingsFile, Path.Combine(testdata, c.File)];

    /// <summary>The arguments of the second launch of the case <c>second</c>: the same settings file (so it finds the running instance) and the second file.</summary>
    public static string[] SecondArguments(string settingsFile, string testdata, string secondFile = SecondFile) => ["--settings-file", settingsFile, Path.Combine(testdata, secondFile)];

    public static int Execute(Options o) => ExecuteFor(o, "pdf", "the PDF app", Cases, Path.Combine("testdata", "pdfs"));

    /// <summary>The names of the cases for a message: <c>a, b or c</c>.</summary>
    public static string CaseList(IReadOnlyList<Case> cases) => string.Join(", ", cases.Take(cases.Count - 1).Select(x => x.Name)) + " or " + cases[^1].Name;

    /// <summary>
    /// The run loop of an app target (<c>pdf</c>, <c>write</c> or <c>sheets</c>): warm-ups, runs, the rows of the CSV with <paramref name="target"/> as the mode.
    /// </summary>
    public static int ExecuteFor(Options o, string target, string appName, IReadOnlyList<Case> cases, string defaultTestdata)
    {
        if (o.Require("--exe", "--case", "--out") is { } missing)
        {
            Console.Error.WriteLine($"{missing} is required.");
            return 2;
        }

        if (o.Get("--mode") is not null)
        {
            Console.Error.WriteLine($"--mode belongs to the probe; {appName} has none.");
            return 2;
        }

        var exe = Path.GetFullPath(o.Get("--exe")!);
        var c = cases.FirstOrDefault(x => x.Name == o.Get("--case"));
        if (c is null || !File.Exists(exe))
        {
            Console.Error.WriteLine(!File.Exists(exe) ? $"file not found: {exe}" : $"--case must be {CaseList(cases)} (--target {target}).");
            return 2;
        }

        var testdata = Path.GetFullPath(o.Get("--testdata") ?? defaultTestdata);
        var files = c.Second is { } secondFile ? new[] { c.File, secondFile } : [c.File];
        if (files.FirstOrDefault(f => !File.Exists(Path.Combine(testdata, f))) is { } absent)
        {
            Console.Error.WriteLine($"file not found: {Path.Combine(testdata, absent)} (--testdata <folder> names the folder with the test files).");
            return 2;
        }

        var machine = o.Get("--machine") ?? Environment.MachineName;
        var name = $"{target}/{c.Name}";
        Console.WriteLine($"{name}: {exe} {string.Join(' ', ArgumentsOf(c, "<settings file>", testdata))}");
        if (c.Name == "cold")
        {
            Console.WriteLine("note: \"cold\" does not empty the file cache of the operating system; a real cold start is a manual measurement right after a reboot (cold-reboot).");
        }

        var warning = FrameCadence.Measure();
        if (warning is not null)
        {
            Console.WriteLine(warning);
            if (Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true")
            {
                Console.WriteLine($"::warning title={target} measurement::{FrameCadence.ForAnnotation(warning)}");
            }
        }

        var rows = new List<string>();
        var values = new List<double>();
        string? failure = null;
        var runs = RunCommand.RunCount(o, c.Runs);
        for (var run = -c.Warmup + 1; run <= runs; run++)
        {
            var folder = Path.Combine(Path.GetTempPath(), $"raffica-measure-{Environment.ProcessId}-{Guid.NewGuid():N}");
            Directory.CreateDirectory(folder);
            var settingsFile = Path.Combine(folder, "settings.json");
            (double? Value, double? Second, string? Error) result;
            List<(string Case, string Run, double Value)>? typing = null;
            try
            {
                result = WriteRun.IsRowsCase(c.Name)
                    ? RunTyping(exe, c, settingsFile, testdata, out typing)
                    : c.Name == WriteRun.TypingBackgroundCase
                        ? RunTypingBackground(exe, c, settingsFile, testdata, out typing)
                        : SheetsRun.IsGridCase(c)
                            ? SheetsRun.RunGrid(exe, c, settingsFile, testdata, out typing)
                            : RunOnce(exe, c, settingsFile, testdata);
            }
            finally
            {
                try
                {
                    Directory.Delete(folder, recursive: true);
                }
                catch (IOException)
                {
                    // A process that is still ending; the folder is in the temp folder anyway.
                }
            }

            if (result.Error is not null)
            {
                failure = $"{name}: run {(run <= 0 ? "warm-up" : run.ToString(CultureInfo.InvariantCulture))} failed: {result.Error}";
                break;
            }

            var label = run <= 0 ? $"warm-up {run + c.Warmup}" : $"run {run}";
            if (c.Name == WriteRun.TypingBackgroundCase)
            {
                // Value: the median of the keys (with the lease wait in them), Second: the 95th percentile. Recorded for the owner, not judged.
                Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"  {label}: median {result.Value:0.00} ms, p95 {result.Second:0.00} ms (no limit)"));
                if (run > 0)
                {
                    values.Add(result.Value!.Value);
                    rows.AddRange(typing!.Select(t => Lines.Csv(machine, target, t.Case, t.Run, t.Value, t.Run is "n" or "incomplete" ? "count" : "ms")));
                }
            }
            else if (WriteRun.IsRowsCase(c.Name))
            {
                // Value: the worst 95th percentile of the cases (the number check judges), Second: the worst median.
                Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"  {label}: worst p95 {result.Value:0.00} ms, worst median {result.Second:0.00} ms over {typing!.Count(t => t.Run.EndsWith("-p95", StringComparison.Ordinal))} cases"));
                if (run > 0)
                {
                    values.Add(result.Value!.Value);
                    rows.AddRange(typing!.Select(t => Lines.Csv(machine, target, t.Case, t.Run, t.Value, (t.Case == "snapshot" && !t.Run.EndsWith("ms", StringComparison.Ordinal)) || t.Run.EndsWith("passes", StringComparison.Ordinal) ? "count" : t.Case == "spell-memory" ? "bytes" : "ms")));
                }
            }
            else if (SheetsRun.IsGridCase(c))
            {
                Console.WriteLine($"  {label}: {string.Join(", ", typing!.Select(t => string.Create(CultureInfo.InvariantCulture, $"{t.Run} {t.Value:0.00}")))}");
                if (run > 0)
                {
                    values.Add(result.Value!.Value);
                    rows.AddRange(typing!.Select(t => Lines.Csv(machine, target, RunCommand.Label(o), t.Run, t.Value, t.Run == "gen2" ? "count" : "ms")));
                }
            }
            else if (c.Name == "scroll")
            {
                Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"  {label}: p99 {result.Value:0.00} ms, max {result.Second:0.00} ms"));
                if (run > 0)
                {
                    values.Add(result.Value!.Value);
                    rows.Add(Lines.Csv(machine, target, RunCommand.Label(o), "p99", result.Value!.Value, "ms"));
                    rows.Add(Lines.Csv(machine, target, RunCommand.Label(o), "max", result.Second!.Value, "ms"));
                }
            }
            else
            {
                var unit = c.Line == "memory-bytes" ? "bytes" : "ms";
                var v = result.Value!.Value;
                Console.WriteLine(result.Second is { } shown
                    ? string.Create(CultureInfo.InvariantCulture, $"  {label}: {v:0.0} ms, cells painted after {shown:0.0} ms (no limit)")
                    : unit == "ms"
                    ? string.Create(CultureInfo.InvariantCulture, $"  {label}: {v:0.0} ms")
                    : string.Create(CultureInfo.InvariantCulture, $"  {label}: {v / Stats.MiB:0.0} MiB"));
                if (run > 0)
                {
                    values.Add(v);
                    rows.Add(Lines.Csv(machine, target, RunCommand.Label(o), run.ToString(CultureInfo.InvariantCulture), v, unit));
                    if (result.Second is { } cells)
                    {
                        // A case of its own, so that it never gets into the median that is judged.
                        rows.Add(Lines.Csv(machine, target, RunCommand.Label(o) + "-cells", run.ToString(CultureInfo.InvariantCulture), cells, unit));
                    }
                }
            }

            if (run < runs)
            {
                Thread.Sleep(c.PauseMs);
            }
        }

        RunCommand.WriteCsv(o.Get("--out")!, rows);
        if (warning is not null)
        {
            File.WriteAllText(RunCommand.WarningPath(Path.GetFullPath(o.Get("--out")!)), warning + Environment.NewLine, new UTF8Encoding(false));
        }

        if (failure is not null)
        {
            Console.Error.WriteLine($"FAILED: {failure}");
            return 1;
        }

        Console.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"{name}: median {Stats.Median(values):0.0}, min {values.Min():0.0}, max {values.Max():0.0} ({values.Count} runs{(c.Line == "memory-bytes" ? ", bytes" : c.Line == "grid-scroll" ? ", p95 in ms" : c.Line == "grid-jump" ? ", worse of end and home in ms" : c.Line == "grid-edit" ? ", worst entry in ms" : c.Line == "grid-work" ? ", longest wait of a key in ms" : c.Name == "scroll" ? ", p99 in ms" : WriteRun.IsRowsCase(c.Name) ? ", worst p95 in ms" : c.Name == WriteRun.TypingBackgroundCase ? ", median in ms" : string.Empty)})"));
        if (warning is not null)
        {
            Console.WriteLine($"Result with reservation: {warning}");
        }

        return 0;
    }

    /// <summary>One launch of the case typing-background: one line; the rows <c>typing-background/&lt;field&gt;</c> hold every number of it. Value is its median, Second its 95th percentile.</summary>
    private static (double? Value, double? Second, string? Error) RunTypingBackground(string exe, Case c, string settingsFile, string testdata, out List<(string Case, string Run, double Value)>? rows)
    {
        rows = null;
        var saved = Runner.Timeout;
        Runner.Timeout = WriteRun.TypingTimeout;
        string? output;
        string? error;
        try
        {
            (output, _, error) = Runner.RunOnce(exe, ArgumentsOf(c, settingsFile, testdata), c.Line);
        }
        finally
        {
            Runner.Timeout = saved;
        }

        if (error is not null)
        {
            return (null, null, error);
        }

        var line = output!.Split((char)10).Select(l => l.Trim()).FirstOrDefault(l => l.StartsWith("typing-background ", StringComparison.Ordinal));
        if (line is null || !Lines.TryParseTypingBackground(line, out var values))
        {
            return (null, null, $"no readable typing-background line: {line}");
        }

        rows = [.. values.Select(v => (WriteRun.TypingBackgroundCase, v.Key, v.Value))];
        return (values["median-ms"], values["p95-ms"], null);
    }

    /// <summary>
    /// One launch of the typing case: the app types at every case in both views (minutes, so the run waits up to <see cref="WriteRun.TypingTimeout"/>) and the rows come from
    /// its output (<see cref="WriteRun.ParseTyping"/>). Value is the worst 95th percentile over the cases and views, Second the worst median.
    /// </summary>
    private static (double? Value, double? Second, string? Error) RunTyping(string exe, Case c, string settingsFile, string testdata, out List<(string Case, string Run, double Value)>? rows)
    {
        rows = null;
        var saved = Runner.Timeout;
        Runner.Timeout = WriteRun.TypingTimeout;
        string? output;
        string? error;
        try
        {
            (output, _, error) = Runner.RunOnce(exe, ArgumentsOf(c, settingsFile, testdata), c.Line);
        }
        finally
        {
            Runner.Timeout = saved;
        }

        if (error is not null)
        {
            return (null, null, error);
        }

        rows = c.Name == WriteRun.FormatCase ? WriteRun.ParseFormat(output!, out var parseError)
            : c.Name == WriteRun.StructureCase ? WriteRun.ParseStructure(output!, out parseError)
            : c.Name == WriteRun.SectionsCase ? WriteRun.ParseSections(output!, out parseError)
            : c.Name == WriteRun.ObjectsCase ? WriteRun.ParseObjects(output!, out parseError)
            : c.Name == WriteRun.GestureCase ? WriteRun.ParseGesture(output!, out parseError)
            : c.Name == WriteRun.TypingObjectsCase ? WriteRun.ParseTyping(output!, out parseError, "objects-", "typing", WriteRun.TypingObjectsPlaces)
            : c.Name == WriteRun.TypingSnapshotCase ? WriteRun.ParseTypingSnapshot(output!, out parseError)
            : c.Name == WriteRun.FieldsCase ? WriteRun.ParseFields(output!, out parseError)
            : c.Name == WriteRun.TypingFieldsCase ? WriteRun.ParseTypingFields(output!, out parseError)
            : c.Name == WriteRun.FindCase ? WriteRun.ParseFind(output!, out parseError)
            : c.Name == WriteRun.TypingFindCase ? WriteRun.ParseTypingFind(output!, out parseError)
            : c.Name == WriteRun.ReviewCase ? WriteRun.ParseReview(output!, out parseError)
            : c.Name == WriteRun.CommentsCase ? WriteRun.ParseComments(output!, out parseError)
            : c.Name == WriteRun.TypingCommentsCase ? WriteRun.ParseTyping(output!, out parseError, "comments-", "typing", WriteRun.TypingCommentsPlaces)
            : c.Name == WriteRun.TypingOutlineCase ? WriteRun.ParseTyping(output!, out parseError, "outline-", "typing", WriteRun.TypingOutlinePlaces)
            : c.Name == WriteRun.SpellCase ? WriteRun.ParseSpell(output!, out parseError)
            : c.Name == WriteRun.TypingSpellCase ? WriteRun.ParseTyping(output!, out parseError, "spell-", "typing", WriteRun.TypingSpellPlaces)
            : WriteRun.ParseTyping(output!, out parseError, c.Name == WriteRun.TypingPaneCase ? "pane-" : c.Name == WriteRun.TypingSectionsPaneCase ? "sections-pane-" : c.Name == WriteRun.TypingReviewCase ? "review-" : string.Empty);
        if (rows is null)
        {
            return (null, null, parseError);
        }

        return (rows.Where(r => r.Case != "snapshot" && r.Run.EndsWith("-p95", StringComparison.Ordinal)).Max(r => r.Value), rows.Where(r => r.Case != "snapshot" && r.Run.EndsWith("-median", StringComparison.Ordinal)).Max(r => r.Value), null);
    }

    /// <summary>One run: the value (ms for the time cases and the scroll p99, bytes for memory), the scroll maximum or the time to the cells of a second file (Sheets alone) and an error text.</summary>
    private static (double? Value, double? Second, string? Error) RunOnce(string exe, Case c, string settingsFile, string testdata)
    {
        if (c.Second is { } secondFile)
        {
            var (ms, cells, secondError) = RunSecond(exe, ArgumentsOf(c, settingsFile, testdata), SecondArguments(settingsFile, testdata, secondFile));
            return (ms, cells, secondError);
        }

        var (output, lineMs, error) = Runner.RunOnce(exe, ArgumentsOf(c, settingsFile, testdata), c.Line);
        if (error is not null)
        {
            return (null, null, error);
        }

        var line = output!.Split('\n').Select(l => l.Trim()).First(l => l.StartsWith(c.Line, StringComparison.Ordinal));
        switch (c.Line)
        {
            case "memory-bytes":
                return Lines.TryParseMemory(line, out var bytes) ? (bytes, null, null) : (null, null, $"unreadable line: {line}");
            case "scroll":
                return Lines.TryParseScroll(line, out var p99, out var max) ? (p99, max, null) : (null, null, $"unreadable line: {line}");
            default:
                return (lineMs, null, null);
        }
    }

    /// <summary>
    /// The case <c>second</c>: starts the app with the first file, waits for its <c>first-page</c>, starts a second launch with the second
    /// file (it hands the file over and ends), and reads the <c>second-page ms=…</c> line of the running instance, which times itself from
    /// the arrival of the hand-over. Cells is the time of <c>second-cells ms=…</c>, a line of the Sheets app alone.
    /// </summary>
    public static (double? Ms, double? Cells, string? Error) RunSecond(string exe, string[] primaryArguments, string[] secondArguments)
    {
        var timeout = Runner.Timeout;
        using var primary = Start(exe, primaryArguments);
        if (primary is null)
        {
            return (null, null, $"{exe} could not be started");
        }

        using var firstSeen = new ManualResetEventSlim();
        using var secondSeen = new ManualResetEventSlim();
        string? secondLine = null;
        string? cellsLine = null;
        var reader = new Thread(() =>
        {
            while (primary.StandardOutput.ReadLine() is { } line)
            {
                if (line.StartsWith("first-page", StringComparison.Ordinal))
                {
                    firstSeen.Set();
                }
                else if (line.StartsWith("second-page", StringComparison.Ordinal))
                {
                    secondLine = line.Trim();
                    secondSeen.Set();
                }
                else if (line.StartsWith("second-cells", StringComparison.Ordinal))
                {
                    cellsLine = line.Trim();
                }
            }
        })
        { IsBackground = true };
        reader.Start();
        var errorTask = primary.StandardError.ReadToEndAsync();
        try
        {
            if (!firstSeen.Wait(timeout))
            {
                return (null, null, $"no line \"first-page\" within {timeout.TotalSeconds:0} s");
            }

            // The pipe of the running instance opens right after the first sharp page; a moment of grace.
            Thread.Sleep(500);
            using var second = Start(exe, secondArguments);
            if (second is null)
            {
                return (null, null, "the second launch could not be started");
            }

            _ = second.StandardOutput.ReadToEndAsync();
            _ = second.StandardError.ReadToEndAsync();
            if (!second.WaitForExit(TimeSpan.FromSeconds(15)))
            {
                second.Kill(entireProcessTree: true);
                return (null, null, "the second launch did not end: it found no running instance to hand the file to");
            }

            if (!secondSeen.Wait(timeout))
            {
                return (null, null, $"no line \"second-page\" within {timeout.TotalSeconds:0} s");
            }

            if (!primary.WaitForExit(timeout))
            {
                return (null, null, "the running instance did not end after second-page");
            }

            reader.Join(TimeSpan.FromSeconds(5));
            if (primary.ExitCode != 0)
            {
                return (null, null, $"exit code {primary.ExitCode}, stderr: {errorTask.GetAwaiter().GetResult().Trim()}");
            }

            if (!Lines.TryParseSecond(secondLine!, out var ms))
            {
                return (null, null, $"unreadable line: {secondLine}");
            }

            return cellsLine is null ? (ms, null, null) : Lines.TryParseSecondCells(cellsLine, out var cells) ? (ms, cells, null) : (null, null, $"unreadable line: {cellsLine}");
        }
        finally
        {
            if (!primary.HasExited)
            {
                primary.Kill(entireProcessTree: true);
                primary.WaitForExit();
            }
        }
    }

    private static Process? Start(string exe, string[] arguments)
    {
        var info = new ProcessStartInfo(exe)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = new UTF8Encoding(false),
            StandardErrorEncoding = new UTF8Encoding(false),
        };
        foreach (var argument in arguments)
        {
            info.ArgumentList.Add(argument);
        }

        return Process.Start(info);
    }
}

/// <summary>
/// <c>run --target write</c>: the cases of the Write app (milestone 4.2). The app is started like the PDF app (the measurement switch, a file of
/// <c>testdata/write-corpus</c>, a settings file in a fresh temporary folder per run) and the run loop is the PDF's (<see cref="PdfRun.ExecuteFor"/>);
/// the CSV mode is <c>write</c>. The case <c>engine</c> runs <c>write-layout-bench run</c> (the headless engine benchmark, a Native AOT publish of
/// <c>bench/write-layout</c>) as <c>--exe</c> and records its median as the one row <c>write/engine</c>; it needs no settings file.
/// </summary>
static class WriteRun
{
    /// <summary>The file a second launch hands to the running instance in the case <c>second</c> (relative to the corpus root).</summary>
    public const string SecondFile = "poi-comment/poi-comment.docx";

    /// <summary>The corpus file of the cold and warm cases.</summary>
    public const string SmallFile = "poi-test-document/poi-test-document.docx";

    /// <summary>The corpus file of the thesis, scroll, memory and engine cases (the generated 311-page thesis).</summary>
    public const string ThesisFile = "thesis/thesis.docx";

    public const string EngineCase = "engine";

    /// <summary>The typing run of the app: one launch types at every case in both views and prints one row per case and view.</summary>
    public const string TypingCase = "typing";

    /// <summary>The typing run with the formatting pane open (<c>--measure-typing-pane</c>): the same rows, recorded as <c>typing/pane-&lt;case&gt;-&lt;view&gt;-p95</c>, so the worst p95 of the metric <c>typing</c> holds them.</summary>
    public const string TypingPaneCase = "typing-pane";

    /// <summary>The formatting run of the app (<c>--measure-format</c>): bold on one word and the alignment of one paragraph at the places of the typing run, in both views; judged as the metric <c>format</c> (worst p95).</summary>
    public const string FormatCase = "format";

    /// <summary>The formatting cases of the run, in the order of the app (<c>Measurement.Typing.cs</c>, <c>TypingPlaces.FormatNames</c>); a row case is <c>&lt;kind&gt;/&lt;place&gt;</c>.</summary>
    public static readonly string[] FormatKinds = ["format-word", "format-paragraph"];

    /// <summary>The structure run of the app (<c>--measure-structure</c>): three chapter moves, the heading numbering switched on and off and a numbered list toggle on the thesis (page view). Rows <c>structure/&lt;case&gt;-median</c> and <c>-p95</c>; the metric <c>structure</c> is the worst median of the three move rows (aim 100 ms from the command to the first visible page), judged against a fixed 100 ms.</summary>
    public const string StructureCase = "structure";

    /// <summary>The cases of the structure run, in the order of the app (<c>Measurement.Structure.cs</c>, <c>StructurePlaces.Names</c>).</summary>
    public static readonly string[] StructureNames = ["move-first-to-last", "move-middle", "move-last-to-first", "numbering-on", "numbering-off", "toggle-list", "move-last-to-first-far-caret"];

    /// <summary>The sections run of the app (<c>--measure-sections</c>): Number pages from page 3, an appendix prefix, the removal of a section marker, the page setup of the whole document and of one section and a footer page number on the thesis (page view). Rows <c>sections/&lt;case&gt;-median</c> and <c>-p95</c>; the metric <c>sections</c> is the worst median of the six rows, a fixed 600 ms limit on every platform (<see cref="CheckCommand.SectionsBudget"/>).</summary>
    public const string SectionsCase = "sections";

    /// <summary>The objects run of the app (<c>--measure-objects</c>): ten commands on tables, pictures and footnotes on the thesis (page view). Rows <c>objects/&lt;case&gt;-median</c> and <c>-p95</c>; the metric <c>objects</c> is the worst median of the ten rows against a fixed limit (<see cref="CheckCommand.ObjectsBudget"/>).</summary>
    public const string ObjectsCase = "objects";

    /// <summary>The cases of the objects run, in the order of the app (<c>Measurement.Objects.cs</c>, <c>ObjectPlaces.Names</c>; the bench has the same ten, <c>ObjectCases.Names</c>).</summary>
    public static readonly string[] ObjectsNames = ["table-insert", "table-add-row", "table-merge", "table-border-set", "picture-insert", "picture-paste", "picture-resize", "picture-float-move", "footnote-insert", "footnote-delete"];

    /// <summary>The gesture run of the app (<c>--measure-gesture</c>): the pointer moves of six drag kinds (a column border, the right edge of a table, a row, a cell range, the resize of a picture and the move of a floating picture). Rows <c>gesture/&lt;kind&gt;-median</c> and <c>-p95</c>; the metric <c>gesture</c> is the worst p95 of the six against 16 ms (<see cref="CheckCommand.GestureBudget"/>).</summary>
    public const string GestureCase = "gesture";

    /// <summary>The drag kinds of the gesture run, in the order of the app (<c>Measurement.Objects.cs</c>, <c>GesturePlaces.Names</c>).</summary>
    public static readonly string[] GestureNames = ["column-border", "table-edge", "row", "cell-range", "picture-resize", "picture-float-move"];

    /// <summary>The typing run at objects (<c>--measure-typing-objects</c>): typing at the end of a picture in a paragraph and in a table cell, in both views. The rows are recorded as <c>typing/objects-&lt;case&gt;-&lt;view&gt;-p95</c>, so the worst p95 of the metric <c>typing</c> holds them.</summary>
    public const string TypingObjectsCase = "typing-objects";

    /// <summary>The places of the typing run at objects (<c>Measurement.Objects.cs</c>, <c>PickTypingObjects</c>).</summary>
    public static readonly string[] TypingObjectsPlaces = ["picture-paragraph", "table-cell"];

    /// <summary>The typing run with the Sections pane open (<c>--measure-typing-sections-pane</c>): the same rows as typing, recorded as <c>typing/sections-pane-&lt;case&gt;-&lt;view&gt;-p95</c>, so the worst p95 of the metric <c>typing</c> holds them.</summary>
    public const string TypingSectionsPaneCase = "typing-sections-pane";

    /// <summary>The cases of the sections run, in the order of the app (<c>Measurement.Sections.cs</c>, <c>SectionPlaces.Names</c>; the bench has the same six, <c>SectionCases.Names</c>).</summary>
    public static readonly string[] SectionsNames = ["number-from-page-3", "appendix-prefix", "remove-marker", "page-setup-whole", "page-setup-section", "insert-page-number"];

    /// <summary>Typing while the layout of the rest of the document still runs (the wait for the edit lease is in the time): recorded, never judged.</summary>
    public const string TypingBackgroundCase = "typing-background";

    /// <summary>The typing run while recovery snapshots are written back to back (<c>--measure-typing-snapshot</c>): rows <c>typing-snapshot/&lt;case&gt;-&lt;view&gt;-median|p95</c> count into the judged metric <c>typing</c>; <c>snapshot/lease-ms</c> and <c>snapshot/total-ms</c> are recorded, never judged.</summary>
    public const string TypingSnapshotCase = "typing-snapshot";

    /// <summary>The fields run of the app (<c>--measure-fields</c>): the four field commands and the field refresh on the thesis with a table of contents of more than 100 entries added (page view). Rows <c>fields/&lt;case&gt;-median</c> and <c>-p95</c>; the metric <c>fields</c> is the worst median of the four command rows against a fixed limit (<see cref="CheckCommand.FieldsBudget"/>), the metric <c>settle</c> the worst <c>fields-settle/&lt;case&gt;-flush-median-ms</c> against another (<see cref="CheckCommand.SettleBudget"/>).</summary>
    public const string FieldsCase = "fields";

    /// <summary>The cases of the fields run, in the order of the app (<c>Measurement.Fields.cs</c>, <c>FieldPlaces.All</c>; the bench has the first seven, <c>FieldCases.Names</c>).</summary>
    public static readonly string[] FieldsNames = ["caption-insert", "xref-insert", "toc-insert", "bookmark-add", "refresh-heading-edit", "refresh-pages", "first-settle", "refresh-heading-edit-far-view"];

    /// <summary>The cases of the fields run that are commands (<c>FieldPlaces.Commands</c>): the judged ones.</summary>
    public static readonly string[] FieldsCommandNames = ["caption-insert", "xref-insert", "toc-insert", "bookmark-add"];

    /// <summary>The typing run with fields (<c>--measure-typing-fields</c>): typing in a document with a table of contents of more than 100 entries, the field refresh at a pause after every tenth key. The typing rows are recorded as <c>typing/fields-&lt;case&gt;-&lt;view&gt;-p95</c>, so the worst p95 of the metric <c>typing</c> holds them.</summary>
    public const string TypingFieldsCase = "typing-fields";

    /// <summary>The places of the typing run with fields (<c>Measurement.Fields.cs</c>, <c>FieldPlaces.TypingNames</c>).</summary>
    public static readonly string[] TypingFieldsPlaces = ["middle", "numbered-heading", "caption", "table-cell"];

    /// <summary>True for a case whose one launch prints rows of its own (typing and the other runs inside the document), as opposed to one value per run.</summary>
    public static bool IsRowsCase(string name) => name is TypingCase or TypingPaneCase or FormatCase or StructureCase or SectionsCase or ObjectsCase or GestureCase or TypingObjectsCase or TypingSectionsPaneCase or TypingSnapshotCase or FieldsCase or TypingFieldsCase or FindCase or TypingFindCase or ReviewCase or TypingReviewCase or TypingOutlineCase or CommentsCase or TypingCommentsCase or SpellCase or TypingSpellCase;

    /// <summary>The review run of the app (<c>--measure-review</c>): accept and reject the change at the caret, accept and reject all, the switch to Final and Next change on the thesis with 200 tracked changes (page view, markup shown). Rows <c>review/&lt;case&gt;-median</c> and <c>-p95</c>; the metric <c>review</c> is the worst median of the six rows against a fixed limit (<see cref="CheckCommand.ReviewBudget"/>).</summary>
    public const string ReviewCase = "review";

    /// <summary>The cases of the review run, in the order of the app (<c>Measurement.Review.cs</c>, <c>ReviewPlaces.Names</c>; the bench has the same six, <c>ReviewCases.Names</c>).</summary>
    public static readonly string[] ReviewNames = ["accept-one", "reject-one", "accept-all", "reject-all", "toggle-markup", "next-change"];

    /// <summary>The typing run with the revisions pane open (<c>--measure-typing-review</c>) on the same document: the same rows as typing, recorded as <c>typing/review-&lt;case&gt;-&lt;view&gt;-p95</c>, so the worst p95 of the metric <c>typing</c> holds them.</summary>
    public const string TypingReviewCase = "typing-review";

    /// <summary>The typing run with the Outline pane open (<c>--measure-typing-outline</c>, milestone 4.8) on the thesis: the same rows as typing, recorded as <c>typing/outline-&lt;case&gt;-&lt;view&gt;-p95</c>, so the worst p95 of the metric <c>typing</c> holds them.</summary>
    public const string TypingOutlineCase = "typing-outline";

    /// <summary>The places of the typing-outline run, in the order of the app (<c>Measurement.Outline.cs</c>, <c>TypingOutlinePlaces.Names</c>, the places of the typing run; <c>TypingOutlineTests</c> reads this list).</summary>
    public static readonly string[] TypingOutlinePlaces = ["middle", "page-break", "section-break", "chapter-end", "table-cell", "footnote", "header", "footer"];

    /// <summary>The comments run of the app (<c>--measure-comments</c>): a new comment, a reply, resolving and deleting a thread and the first opening of the comments pane on the thesis with 300 comments (page view). Rows <c>comments/&lt;case&gt;-median</c> and <c>-p95</c>; the metric <c>comments</c> is the worst median (<see cref="CheckCommand.WorstCommentsMedian"/>).</summary>
    public const string CommentsCase = "comments";

    /// <summary>The cases of the comments run, in the order of the app (<c>Measurement.Comments.cs</c>, <c>CommentPlaces.Names</c>; the bench starts with the same four, <c>CommentCases.Names</c>).</summary>
    public static readonly string[] CommentsNames = ["add", "reply", "resolve", "delete-thread", "open-pane"];

    /// <summary>The typing run with the comments pane open (<c>--measure-typing-comments</c>) on the same document: the same rows as typing, recorded as <c>typing/comments-&lt;case&gt;-&lt;view&gt;-p95</c>, so the worst p95 of the metric <c>typing</c> holds them.</summary>
    public const string TypingCommentsCase = "typing-comments";

    /// <summary>The places of the typing run with the comments pane (<c>Measurement.Comments.cs</c>, <c>TypingCommentPlaces.Names</c>).</summary>
    public static readonly string[] TypingCommentsPlaces = ["outside", "in-range", "caret-move"];

    /// <summary>The spell run of the app (<c>--measure-spell</c>): the loads of the German and the English dictionary, the first pass of the spell check over the paragraphs in view (the cold sample of the launch is the judged one), the full pass over the thesis and the time of a suggestion, on the thesis as it is (page view). Rows <c>spell/&lt;case&gt;-median</c> and <c>-p95</c> (the extra rows <c>first-pass-warm</c>, <c>suggest-english</c> and <c>suggest-german</c> too) and <c>spell-memory/before-bytes</c>, <c>after-bytes</c> and <c>workingset-after-bytes</c> (recorded, never judged: the owner decides a budget for "dictionary loaded"); the metric <c>spell</c> is the median over the launches of <c>first-pass-median</c> (<see cref="CheckCommand.SpellFirstPassMedian"/>).</summary>
    public const string SpellCase = "spell";

    /// <summary>The rows of the spell run every launch must print, in the order of the app (<c>Measurement.Spelling.cs</c>, <c>SpellPlaces.Names</c>).</summary>
    public static readonly string[] SpellNames = ["load-german", "load-english", "first-pass", "full-pass", "suggest"];

    /// <summary>The typing run with the spell check on (<c>--measure-typing-spell</c>) on the thesis: the same rows as typing, recorded as <c>typing/spell-&lt;case&gt;-&lt;view&gt;-p95</c>, so the worst p95 of the metric <c>typing</c> holds them.</summary>
    public const string TypingSpellCase = "typing-spell";

    /// <summary>The places of the typing run with the spell check (<c>Measurement.Spelling.cs</c>, <c>TypingSpellPlaces.Names</c>).</summary>
    public static readonly string[] TypingSpellPlaces = ["middle", "table-cell"];

    /// <summary>The find run of the app (<c>--measure-find</c>): search, replace and a link on the thesis (page view). Rows <c>find/&lt;case&gt;-median</c> and <c>-p95</c>; each case is a metric of its own against a fixed limit (<see cref="CheckCommand.FindMetrics"/>).</summary>
    public const string FindCase = "find";

    /// <summary>The cases of the find run, in the order of the app (<c>Measurement.Find.cs</c>, <c>FindPlaces.Names</c>; the bench has the same four, <c>FindCases.Names</c>).</summary>
    public static readonly string[] FindNames = ["first-hit", "next-far", "replace-all", "link-insert"];

    /// <summary>The typing run with the find bar (<c>--measure-typing-find</c>): typing at the places of <see cref="TypingCases"/> while the search of the open bar recounts. The typing rows are recorded as <c>typing/find-&lt;case&gt;-&lt;view&gt;-p95</c>, so the worst p95 of the metric <c>typing</c> holds them.</summary>
    public const string TypingFindCase = "typing-find";

    /// <summary>
    /// The rows of a find run from the output of the app: for every case of <see cref="FindNames"/> <c>find/&lt;case&gt;-median</c> and <c>-p95</c>, the recorded split of each (allocation and collections included) in the family
    /// <c>find-split</c>, the line of the case about the turns of the search as <c>find-turns/&lt;case&gt;-&lt;word&gt;</c> and the first link of the document as <c>find-link-first/&lt;word&gt;</c>. Every case with its turns line and
    /// the line of the first link must be there, or the run failed (<paramref name="error"/>).
    /// </summary>
    public static List<(string Case, string Run, double Value)>? ParseFind(string output, out string? error)
    {
        var rows = new List<(string, string, double)>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var turned = new HashSet<string>(StringComparer.Ordinal);
        var linked = false;
        foreach (var line in output.Split((char)10).Select(l => l.Trim()))
        {
            if (Lines.TryParseFind(line, out var name, out _, out var median, out var p95, out _))
            {
                rows.Add(("find", $"{name}-median", median));
                rows.Add(("find", $"{name}-p95", p95));
                seen.Add(name);
                foreach (var (key, value) in Lines.TypingSplit(line))
                {
                    rows.Add(("find-split", $"{name}-{key}", value));
                }
            }
            else if (Lines.TryParseWords("find-turns", line, out var turnsName, out _, out var turns) && Has(turns, "n", "median-ms", "max-ms"))
            {
                foreach (var (key, value) in turns)
                {
                    rows.Add(("find-turns", $"{turnsName}-{key}", value));
                }

                turned.Add(turnsName);
            }
            else if (Lines.TryParseWords("find-link-first", line, out _, out _, out var first) && Has(first, "ms", "handler-ms"))
            {
                foreach (var (key, value) in first)
                {
                    rows.Add(("find-link-first", key, value));
                }

                linked = true;
            }
        }

        var missing = FindNames.Where(n => !seen.Contains(n)).ToList();
        var silent = FindNames.Where(n => !turned.Contains(n)).ToList();
        error = missing.Count > 0 ? $"the find run printed no row for {string.Join(", ", missing)}"
            : silent.Count > 0 ? $"the find run printed no find-turns row for {string.Join(", ", silent)}"
            : !linked ? "the find run printed no find-link-first row"
            : null;
        return error is null ? rows : null;
    }

    /// <summary>
    /// The rows of a typing run with the find bar: the typing rows as <c>typing/find-&lt;case&gt;-&lt;view&gt;-median|p95</c> (every place of <see cref="TypingCases"/> in both views must be there) and, recorded and never
    /// judged, the turns of the search while each case ran as <c>find-typing-turns/&lt;case&gt;-&lt;view&gt;-&lt;word&gt;</c> (every one required, and each with a key that found the search at work: the run claims to type while it recounts).
    /// </summary>
    public static List<(string Case, string Run, double Value)>? ParseTypingFind(string output, out string? error)
    {
        var rows = ParseTyping(output, out error, "find-");
        if (rows is null)
        {
            return null;
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        var idle = new List<string>();
        foreach (var line in output.Split((char)10).Select(l => l.Trim()))
        {
            if (Lines.TryParseWords("find-turns", line, out var name, out var view, out var values) && Has(values, "n", "max-ms", "keys", "running"))
            {
                foreach (var (key, value) in values)
                {
                    rows.Add(("find-typing-turns", $"{name}-{view}-{key}", value));
                }

                seen.Add($"{name}-{view}");
                if (values["running"] < 1)
                {
                    idle.Add($"{name}-{view}");
                }
            }
        }

        var missing = TypingViews.SelectMany(v => TypingCases.Select(c => $"{c}-{v}")).Where(k => !seen.Contains(k)).ToList();
        error = missing.Count > 0 ? $"the typing-find run printed no find-turns row for {string.Join(", ", missing)}"
            : idle.Count > 0 ? $"the typing-find run typed no key while the search was at work for {string.Join(", ", idle)}"
            : null;
        return error is null ? rows : null;
    }

    /// <summary>
    /// The rows of a fields run from the output of the app: for every case of <see cref="FieldsNames"/> <c>fields/&lt;case&gt;-median</c> and <c>-p95</c> (the command, or for a refresh case the first refresh: the handler,
    /// the render pass and the page draws), the recorded split of each in the family <c>fields-split</c>, the line of the case about the refresh that completes the change as <c>fields-settle/&lt;case&gt;-flush-median-ms</c>,
    /// <c>-flush-max-ms</c>, <c>-full-median-ms</c>, <c>-full-max-ms</c> and <c>-passes</c>, and the first refresh of the file as it was opened as <c>fields-open/flush-ms</c>, <c>full-ms</c> and <c>passes</c>. Every case with
    /// its settle line and the line of the opened file must be there, or the run failed (<paramref name="error"/>). The metric <c>fields</c> is the worst median of the four command rows (<see cref="CheckCommand.WorstFieldsMedian"/>), the metric <c>settle</c> the worst flush median of the settle rows (<see cref="CheckCommand.WorstSettleFlushMedian"/>).
    /// </summary>
    public static List<(string Case, string Run, double Value)>? ParseFields(string output, out string? error)
    {
        var rows = new List<(string, string, double)>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var settled = new HashSet<string>(StringComparer.Ordinal);
        var opened = false;
        foreach (var line in output.Split((char)10).Select(l => l.Trim()))
        {
            if (Lines.TryParseFields(line, out var name, out _, out var median, out var p95, out _))
            {
                rows.Add(("fields", $"{name}-median", median));
                rows.Add(("fields", $"{name}-p95", p95));
                seen.Add(name);
                foreach (var (key, value) in Lines.TypingSplit(line))
                {
                    rows.Add(("fields-split", $"{name}-{key}", value));
                }
            }
            else if (Lines.TryParseWords("fields-settle", line, out var settleName, out _, out var settle) && Has(settle, "flush-median-ms", "flush-max-ms", "full-median-ms", "full-max-ms", "passes"))
            {
                foreach (var key in new[] { "flush-median-ms", "flush-max-ms", "full-median-ms", "full-max-ms", "passes" })
                {
                    rows.Add(("fields-settle", $"{settleName}-{key}", settle[key]));
                }

                settled.Add(settleName);
            }
            else if (Lines.TryParseWords("fields-open", line, out _, out _, out var open) && Has(open, "flush-ms", "full-ms", "passes"))
            {
                foreach (var key in new[] { "flush-ms", "full-ms", "passes" })
                {
                    rows.Add(("fields-open", key, open[key]));
                }

                opened = true;
            }
        }

        var missing = FieldsNames.Where(n => !seen.Contains(n)).ToList();
        var unsettled = FieldsNames.Where(n => !settled.Contains(n)).ToList();
        error = missing.Count > 0 ? $"the fields run printed no row for {string.Join(", ", missing)}"
            : unsettled.Count > 0 ? $"the fields run printed no settle row for {string.Join(", ", unsettled)}"
            : !opened ? "the fields run printed no fields-open row"
            : null;
        return error is null ? rows : null;
    }

    private static bool Has(Dictionary<string, double> values, params string[] keys) => keys.All(values.ContainsKey);

    /// <summary>
    /// The rows of a typing run with fields: the typing rows as <c>typing/fields-&lt;case&gt;-&lt;view&gt;-median|p95</c> (every place of <see cref="TypingFieldsPlaces"/> in both views must be there) and, recorded and
    /// never judged, the refresh at the pauses of every place and view as <c>fields-refresh/&lt;case&gt;-&lt;view&gt;-median-ms</c>, <c>-max-ms</c>, <c>-full-median-ms</c>, <c>-full-max-ms</c> and <c>-passes</c> (every one required).
    /// </summary>
    public static List<(string Case, string Run, double Value)>? ParseTypingFields(string output, out string? error)
    {
        var rows = ParseTyping(output, out error, "fields-", "typing", TypingFieldsPlaces);
        if (rows is null)
        {
            return null;
        }

        string[] keys = ["median-ms", "max-ms", "full-median-ms", "full-max-ms", "passes"];
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var line in output.Split((char)10).Select(l => l.Trim()))
        {
            if (Lines.TryParseWords("fields-refresh", line, out var name, out var view, out var values) && Has(values, keys))
            {
                foreach (var key in keys)
                {
                    rows.Add(("fields-refresh", $"{name}-{view}-{key}", values[key]));
                }

                seen.Add($"{name}-{view}");
            }
        }

        var missing = TypingViews.SelectMany(v => TypingFieldsPlaces.Select(c => $"{c}-{v}")).Where(k => !seen.Contains(k)).ToList();
        if (missing.Count > 0)
        {
            error = $"the typing-fields run printed no refresh row for {string.Join(", ", missing)}";
            return null;
        }

        return rows;
    }

    /// <summary>The cases of the typing run, in the order of the app (<c>Measurement.Typing.cs</c>, <c>TypingPlaces.Names</c>).</summary>
    public static readonly string[] TypingCases = ["middle", "page-break", "section-break", "chapter-end", "table-cell", "footnote", "header", "footer"];

    /// <summary>The views of the typing run.</summary>
    public static readonly string[] TypingViews = ["page", "writing"];

    /// <summary>How long a typing launch may take (the app's own watchdog is 240 s).</summary>
    public static readonly TimeSpan TypingTimeout = TimeSpan.FromMinutes(5);

    /// <summary>
    /// The rows of a typing run from the output of the app: for every case and view <c>typing/&lt;case&gt;-&lt;view&gt;-median</c> and <c>-p95</c>, and
    /// <c>typing-first/&lt;when&gt;-&lt;view&gt;</c> for the two first-edit lines (no limit). Every case of <see cref="TypingCases"/> in both views must be there, or the
    /// run failed (<paramref name="error"/>): a result with a case missing would pass for a better one. The worst p95 is the value <c>check</c> judges.
    /// </summary>
    public static List<(string Case, string Run, double Value)>? ParseTyping(string output, out string? error, string runPrefix = "", string family = "typing", IReadOnlyList<string>? expectedCases = null)
    {
        var firstPrefix = family == "typing" ? runPrefix : "snapshot-" + runPrefix;
        var rows = new List<(string, string, double)>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var line in output.Split((char)10).Select(l => l.Trim()))
        {
            if (Lines.TryParseTyping(line, out var name, out var view, out var median, out var p95, out _))
            {
                rows.Add((family, $"{runPrefix}{name}-{view}-median", median));
                rows.Add((family, $"{runPrefix}{name}-{view}-p95", p95));
                seen.Add($"{name}-{view}");
                // Recorded, never judged and not a typing row: its own family, where the time of this case went (handler, render pass, draws, frame), when the line has the words.
                foreach (var (key, value) in Lines.TypingSplit(line))
                {
                    rows.Add(("typing-split", $"{firstPrefix}{name}-{view}-{key}", value));
                }
            }
            else if (Lines.TryParseTypingFirst(line, out var when, out var firstView, out var ms))
            {
                rows.Add(("typing-first", $"{firstPrefix}{when}-{firstView}", ms));
            }
            else if (Lines.TryParseTypingRefresh(line, out var refreshName, out var refreshView, out var refreshMs))
            {
                // Recorded, never judged and not a typing row: its own family, the refresh of the display after a job of the pane run.
                rows.Add(("typing-refresh", $"{runPrefix}{refreshName}-{refreshView}-ms", refreshMs));
            }
        }

        var missing = TypingViews.SelectMany(v => (expectedCases ?? TypingCases).Select(c => $"{c}-{v}")).Where(k => !seen.Contains(k)).ToList();
        if (missing.Count > 0)
        {
            error = $"the typing run printed no row for {string.Join(", ", missing)}";
            return null;
        }

        error = null;
        return rows;
    }

    /// <summary>
    /// The rows of a typing-snapshot run: the typing rows as <c>typing-snapshot/&lt;case&gt;-&lt;view&gt;-median|p95</c> (every case in both views must be there) and the line
    /// <c>snapshot n=... lease-median-ms=... lease-max-ms=... total-median-ms=... total-max-ms=...</c> as <c>snapshot/lease-ms</c>, <c>lease-max-ms</c>, <c>total-ms</c>, <c>total-max-ms</c> and <c>count</c>
    /// (medians and maxima over the copies of the run). A run without that line (no copy was written) is refused. The snapshot rows are recorded and never judged.
    /// </summary>
    public static List<(string Case, string Run, double Value)>? ParseTypingSnapshot(string output, out string? error)
    {
        var rows = ParseTyping(output, out error, string.Empty, TypingSnapshotCase);
        if (rows is null)
        {
            return null;
        }

        var line = output.Split((char)10).Select(l => l.Trim()).FirstOrDefault(l => l.StartsWith("snapshot ", StringComparison.Ordinal));
        if (line is null || !Lines.TryParseSnapshot(line, out var values) || values["n"] < 1)
        {
            error = "the typing-snapshot run printed no readable snapshot line (no copy was written)";
            return null;
        }

        rows.Add(("snapshot", "lease-ms", values["lease-median-ms"]));
        rows.Add(("snapshot", "lease-max-ms", values["lease-max-ms"]));
        rows.Add(("snapshot", "total-ms", values["total-median-ms"]));
        rows.Add(("snapshot", "total-max-ms", values["total-max-ms"]));
        rows.Add(("snapshot", "count", values["n"]));

        // The record of how much a copy wrote again and what the collector did meanwhile (present in the line of the app, optional here).
        foreach (var key in new[] { "blocks", "blocks-written-median", "blocks-written-max", "whole-passes", "gc0", "gc1", "gc2", "gc-pause-ms" })
        {
            if (values.TryGetValue(key, out var extra))
            {
                rows.Add(("snapshot", key, extra));
            }
        }

        return rows;
    }

    /// <summary>
    /// The rows of a format run from the output of the app: for every kind, place and view <c>format/&lt;kind&gt;/&lt;place&gt;-&lt;view&gt;-median</c> and <c>-p95</c>. Every kind of <see cref="FormatKinds"/> at every place of
    /// <see cref="TypingCases"/> in both views must be there, or the run failed (<paramref name="error"/>). The worst p95 is the value <c>check</c> judges as the metric <c>format</c>.
    /// </summary>
    public static List<(string Case, string Run, double Value)>? ParseFormat(string output, out string? error)
    {
        var rows = new List<(string, string, double)>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var line in output.Split((char)10).Select(l => l.Trim()))
        {
            if (Lines.TryParseFormat(line, out var name, out var view, out var median, out var p95, out _))
            {
                rows.Add(("format", $"{name}-{view}-median", median));
                rows.Add(("format", $"{name}-{view}-p95", p95));
                seen.Add($"{name}-{view}");
                // Recorded, never judged and not a format row: its own family, where the time of this case went (the same words as the split of a typing row).
                foreach (var (key, value) in Lines.TypingSplit(line))
                {
                    rows.Add(("format-split", $"{name}-{view}-{key}", value));
                }
            }
        }

        var missing = TypingViews.SelectMany(v => FormatKinds.SelectMany(k => TypingCases.Select(c => $"{k}/{c}-{v}"))).Where(k => !seen.Contains(k)).ToList();
        if (missing.Count > 0)
        {
            error = $"the format run printed no row for {string.Join(", ", missing)}";
            return null;
        }

        error = null;
        return rows;
    }

    /// <summary>
    /// The rows of a structure run from the output of the app: for every case of <see cref="StructureNames"/> <c>structure/&lt;case&gt;-median</c> and <c>-p95</c> (the time from the command to the pages in view: the key
    /// handler, the render pass and the page draws), the recorded split of each in the family <c>structure-split</c> and the refresh of the ribbon states after the case as <c>structure-refresh/&lt;case&gt;-ms</c>. Every
    /// case must be there, or the run failed (<paramref name="error"/>). The metric <c>structure</c> is the worst median of the three move rows (<see cref="CheckCommand.WorstMoveMedian"/>).
    /// </summary>
    public static List<(string Case, string Run, double Value)>? ParseStructure(string output, out string? error)
    {
        var rows = new List<(string, string, double)>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var line in output.Split((char)10).Select(l => l.Trim()))
        {
            if (Lines.TryParseStructure(line, out var name, out _, out var median, out var p95, out _))
            {
                rows.Add(("structure", $"{name}-median", median));
                rows.Add(("structure", $"{name}-p95", p95));
                seen.Add(name);
                foreach (var (key, value) in Lines.TypingSplit(line))
                {
                    rows.Add(("structure-split", $"{name}-{key}", value));
                }
            }
            else if (Lines.TryParseStructureRefresh(line, out var refreshName, out var ms))
            {
                rows.Add(("structure-refresh", $"{refreshName}-ms", ms));
            }
        }

        var missing = StructureNames.Where(n => !seen.Contains(n)).ToList();
        if (missing.Count > 0)
        {
            error = $"the structure run printed no row for {string.Join(", ", missing)}";
            return null;
        }

        error = null;
        return rows;
    }

    /// <summary>
    /// The rows of a sections run from the output of the app: for every case of <see cref="SectionsNames"/> <c>sections/&lt;case&gt;-median</c> and <c>-p95</c> (the time from the command to the pages in view: the key
    /// handler, the render pass and the page draws), the recorded split of each in the family <c>sections-split</c>, the time until the whole layout is complete again as <c>sections-full/&lt;case&gt;-median-ms</c> and
    /// <c>-max-ms</c> and the refresh after the case as <c>sections-refresh/&lt;case&gt;-ms</c>. Every case must be there, or the run failed (<paramref name="error"/>). The metric <c>sections</c> is the worst median of the
    /// six rows (<see cref="CheckCommand.WorstSectionsMedian"/>).
    /// </summary>
    public static List<(string Case, string Run, double Value)>? ParseSections(string output, out string? error)
    {
        var rows = new List<(string, string, double)>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var line in output.Split((char)10).Select(l => l.Trim()))
        {
            if (Lines.TryParseSections(line, out var name, out _, out var median, out var p95, out _))
            {
                rows.Add(("sections", $"{name}-median", median));
                rows.Add(("sections", $"{name}-p95", p95));
                seen.Add(name);
                foreach (var (key, value) in Lines.TypingSplit(line))
                {
                    rows.Add(("sections-split", $"{name}-{key}", value));
                }
            }
            else if (Lines.TryParseSectionsFull(line, out var fullName, out var fullMedian, out var fullMax))
            {
                rows.Add(("sections-full", $"{fullName}-median-ms", fullMedian));
                rows.Add(("sections-full", $"{fullName}-max-ms", fullMax));
            }
            else if (Lines.TryParseSectionsRefresh(line, out var refreshName, out var ms))
            {
                rows.Add(("sections-refresh", $"{refreshName}-ms", ms));
            }
        }

        var missing = SectionsNames.Where(n => !seen.Contains(n)).ToList();
        if (missing.Count > 0)
        {
            error = $"the sections run printed no row for {string.Join(", ", missing)}";
            return null;
        }

        error = null;
        return rows;
    }

    /// <summary>
    /// The rows of an objects run from the output of the app: for every case of <see cref="ObjectsNames"/> <c>objects/&lt;case&gt;-median</c> and <c>-p95</c> (the time from the command to the pages in view: the key
    /// handler, the render pass and the page draws), the recorded split of each in the family <c>objects-split</c> and the refresh of the ribbon states after the case as <c>objects-refresh/&lt;case&gt;-ms</c>. Every
    /// case must be there, or the run failed (<paramref name="error"/>). The metric <c>objects</c> is the worst median of the ten rows (<see cref="CheckCommand.WorstObjectsMedian"/>).
    /// </summary>
    public static List<(string Case, string Run, double Value)>? ParseObjects(string output, out string? error)
    {
        var rows = new List<(string, string, double)>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var line in output.Split((char)10).Select(l => l.Trim()))
        {
            if (Lines.TryParseObjects(line, out var name, out _, out var median, out var p95, out _))
            {
                rows.Add(("objects", $"{name}-median", median));
                rows.Add(("objects", $"{name}-p95", p95));
                seen.Add(name);
                foreach (var (key, value) in Lines.TypingSplit(line))
                {
                    rows.Add(("objects-split", $"{name}-{key}", value));
                }
            }
            else if (Lines.TryParseObjectsRefresh(line, out var refreshName, out var ms))
            {
                rows.Add(("objects-refresh", $"{refreshName}-ms", ms));
            }
        }

        var missing = ObjectsNames.Where(n => !seen.Contains(n)).ToList();
        if (missing.Count > 0)
        {
            error = $"the objects run printed no row for {string.Join(", ", missing)}";
            return null;
        }

        error = null;
        return rows;
    }

    /// <summary>
    /// The rows of a gesture run from the output of the app: for every drag kind of <see cref="GestureNames"/> <c>gesture/&lt;kind&gt;-median</c> and <c>-p95</c> (one pointer move: the handler, the render pass of the
    /// overlay layer and any page draw) and the recorded split of each in the family <c>gesture-split</c>. Every kind must be there, or the run failed (<paramref name="error"/>). The metric <c>gesture</c> is the worst
    /// p95 of the six rows (<see cref="CheckCommand.WorstGestureP95"/>).
    /// </summary>
    public static List<(string Case, string Run, double Value)>? ParseGesture(string output, out string? error)
    {
        var rows = new List<(string, string, double)>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var line in output.Split((char)10).Select(l => l.Trim()))
        {
            if (Lines.TryParseGesture(line, out var name, out _, out var median, out var p95, out _))
            {
                rows.Add(("gesture", $"{name}-median", median));
                rows.Add(("gesture", $"{name}-p95", p95));
                seen.Add(name);
                foreach (var (key, value) in Lines.TypingSplit(line))
                {
                    rows.Add(("gesture-split", $"{name}-{key}", value));
                }
            }
        }

        var missing = GestureNames.Where(n => !seen.Contains(n)).ToList();
        if (missing.Count > 0)
        {
            error = $"the gesture run printed no row for {string.Join(", ", missing)}";
            return null;
        }

        error = null;
        return rows;
    }

    /// <summary>
    /// The rows of a review run from the output of the app: for every case of <see cref="ReviewNames"/> <c>review/&lt;case&gt;-median</c> and <c>-p95</c> (the time from the command to the pages in view: the key
    /// handler, the render pass and the page draws), the recorded split of each in the family <c>review-split</c> and the refresh of the ribbon states after the case as <c>review-refresh/&lt;case&gt;-ms</c>. Every
    /// case must be there, or the run failed (<paramref name="error"/>). The metric <c>review</c> is the worst median of the six rows (<see cref="CheckCommand.WorstReviewMedian"/>).
    /// </summary>
    public static List<(string Case, string Run, double Value)>? ParseReview(string output, out string? error)
    {
        var rows = new List<(string, string, double)>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var line in output.Split((char)10).Select(l => l.Trim()))
        {
            if (Lines.TryParseReview(line, out var name, out _, out var median, out var p95, out _))
            {
                rows.Add(("review", $"{name}-median", median));
                rows.Add(("review", $"{name}-p95", p95));
                seen.Add(name);
                foreach (var (key, value) in Lines.TypingSplit(line))
                {
                    rows.Add(("review-split", $"{name}-{key}", value));
                }
            }
            else if (Lines.TryParseReviewRefresh(line, out var refreshName, out var ms))
            {
                rows.Add(("review-refresh", $"{refreshName}-ms", ms));
            }
        }

        var missing = ReviewNames.Where(n => !seen.Contains(n)).ToList();
        if (missing.Count > 0)
        {
            error = $"the review run printed no row for {string.Join(", ", missing)}";
            return null;
        }

        error = null;
        return rows;
    }

    /// <summary>
    /// The rows of a comments run from the output of the app: for every case of <see cref="CommentsNames"/> <c>comments/&lt;case&gt;-median</c> and <c>-p95</c> (the time from the command to the pages in view: the handler,
    /// the render pass and the draws), the recorded split of each in the family <c>comments-split</c> and the reads after the case as <c>comments-refresh/&lt;case&gt;-ms</c>. Every case must be there, or the run failed
    /// (<paramref name="error"/>). The metric <c>comments</c> is the worst median of the five rows (<see cref="CheckCommand.WorstCommentsMedian"/>).
    /// </summary>
    public static List<(string Case, string Run, double Value)>? ParseComments(string output, out string? error)
    {
        var rows = new List<(string, string, double)>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var line in output.Split((char)10).Select(l => l.Trim()))
        {
            if (Lines.TryParseComments(line, out var name, out _, out var median, out var p95, out _))
            {
                rows.Add(("comments", $"{name}-median", median));
                rows.Add(("comments", $"{name}-p95", p95));
                seen.Add(name);
                foreach (var (key, value) in Lines.TypingSplit(line))
                {
                    rows.Add(("comments-split", $"{name}-{key}", value));
                }
            }
            else if (Lines.TryParseCommentsRefresh(line, out var refreshName, out var ms))
            {
                rows.Add(("comments-refresh", $"{refreshName}-ms", ms));
            }
        }

        var missing = CommentsNames.Where(n => !seen.Contains(n)).ToList();
        if (missing.Count > 0)
        {
            error = $"the comments run printed no row for {string.Join(", ", missing)}";
            return null;
        }

        error = null;
        return rows;
    }

    /// <summary>
    /// The rows of a spell run from the output of the app: for every row <c>spell/&lt;case&gt;-median</c> and <c>-p95</c> (the first pass, the warm first pass, the full pass, the dictionary loads and the suggestions, in ms) and the memory line
    /// as <c>spell-memory/before-bytes</c>, <c>after-bytes</c> and <c>workingset-after-bytes</c>. Every row of <see cref="SpellNames"/> and the memory line must be there, or the run failed (<paramref name="error"/>).
    /// The metric <c>spell</c> is the median over the launches of <c>first-pass-median</c> (<see cref="CheckCommand.SpellFirstPassMedian"/>).
    /// </summary>
    public static List<(string Case, string Run, double Value)>? ParseSpell(string output, out string? error)
    {
        var rows = new List<(string, string, double)>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var memory = false;
        foreach (var line in output.Split((char)10).Select(l => l.Trim()))
        {
            if (Lines.TryParseSpell(line, out var name, out _, out var median, out var p95, out _))
            {
                rows.Add(("spell", $"{name}-median", median));
                rows.Add(("spell", $"{name}-p95", p95));
                seen.Add(name);
            }
            else if (Lines.TryParseSpellMemory(line, out var before, out var after, out var workingSet))
            {
                rows.Add(("spell-memory", "before-bytes", before));
                rows.Add(("spell-memory", "after-bytes", after));
                rows.Add(("spell-memory", "workingset-after-bytes", workingSet));
                memory = true;
            }
        }

        var missing = SpellNames.Where(n => !seen.Contains(n)).ToList();
        if (missing.Count > 0 || !memory)
        {
            error = missing.Count > 0 ? $"the spell run printed no row for {string.Join(", ", missing)}" : "the spell run printed no memory line";
            return null;
        }

        error = null;
        return rows;
    }

    public static readonly PdfRun.Case[] Cases =
    [
        new("cold", 10, 0, 5000, "--measure-startup", SmallFile, "first-page"),
        new("warm", 10, 3, 500, "--measure-startup", SmallFile, "first-page"),
        new("thesis", 10, 3, 500, "--measure-startup", ThesisFile, "first-page"),
        new("second", 10, 1, 500, "--measure-second", SmallFile, "second-page", SecondFile),
        new("scroll", 5, 1, 500, "--measure-scroll", ThesisFile, "scroll"),
        new("memory", 10, 0, 500, "--measure-memory", ThesisFile, "memory-bytes"),
        new(TypingCase, 3, 0, 500, "--measure-typing", ThesisFile, "first-page"),
        new(TypingBackgroundCase, 5, 0, 500, "--measure-typing-background", ThesisFile, "first-page"),
        new(TypingPaneCase, 3, 0, 500, "--measure-typing-pane", ThesisFile, "first-page"),
        new(TypingSectionsPaneCase, 3, 0, 500, "--measure-typing-sections-pane", ThesisFile, "first-page"),
        new(TypingSnapshotCase, 3, 0, 500, "--measure-typing-snapshot", ThesisFile, "first-page"),
        new(FormatCase, 3, 0, 500, "--measure-format", ThesisFile, "first-page"),
        new(StructureCase, 3, 0, 500, "--measure-structure", ThesisFile, "first-page"),
        new(SectionsCase, 3, 0, 500, "--measure-sections", ThesisFile, "first-page"),
        new(ObjectsCase, 3, 0, 500, "--measure-objects", ThesisFile, "first-page"),
        new(GestureCase, 3, 0, 500, "--measure-gesture", ThesisFile, "first-page"),
        new(TypingObjectsCase, 3, 0, 500, "--measure-typing-objects", ThesisFile, "first-page"),
        new(FieldsCase, 3, 0, 500, "--measure-fields", ThesisFile, "first-page"),
        new(TypingFieldsCase, 3, 0, 500, "--measure-typing-fields", ThesisFile, "first-page"),
        new(FindCase, 3, 0, 500, "--measure-find", ThesisFile, "first-page"),
        new(TypingFindCase, 3, 0, 500, "--measure-typing-find", ThesisFile, "first-page"),
        new(ReviewCase, 3, 0, 500, "--measure-review", ThesisFile, "first-page"),
        new(TypingReviewCase, 3, 0, 500, "--measure-typing-review", ThesisFile, "first-page"),
        new(TypingOutlineCase, 3, 0, 500, "--measure-typing-outline", ThesisFile, "first-page"),
        new(CommentsCase, 3, 0, 500, "--measure-comments", ThesisFile, "first-page"),
        new(TypingCommentsCase, 3, 0, 500, "--measure-typing-comments", ThesisFile, "first-page"),
        new(SpellCase, 3, 0, 500, "--measure-spell", ThesisFile, "first-page"),
        new(TypingSpellCase, 3, 0, 500, "--measure-typing-spell", ThesisFile, "first-page"),
        new(EngineCase, 10, 2, 0, string.Empty, ThesisFile, "median first page:"),
    ];

    /// <summary>The arguments of one run of the app for a case (not for <c>engine</c>).</summary>
    public static string[] Arguments(string caseName, string settingsFile, string testdata) => PdfRun.ArgumentsOf(Cases.First(x => x.Name == caseName), settingsFile, testdata);

    /// <summary>The arguments of the second launch of the case <c>second</c>.</summary>
    public static string[] SecondArguments(string settingsFile, string testdata) => PdfRun.SecondArguments(settingsFile, testdata, SecondFile);

    /// <summary>The arguments of the engine benchmark: cold child processes of its first-page command on the thesis.</summary>
    public static string[] EngineArguments(string testdata, int runs) =>
        ["run", "--file", Path.Combine(testdata, ThesisFile), "--runs", runs.ToString(CultureInfo.InvariantCulture), "--warmup", Cases.First(x => x.Name == EngineCase).Warmup.ToString(CultureInfo.InvariantCulture)];

    /// <summary>Reads <c>median first page: &lt;ms&gt; ms over &lt;n&gt; cold runs</c> of the benchmark (invariant culture).</summary>
    public static bool TryParseEngineMedian(string text, out double ms)
    {
        const string Prefix = "median first page:";
        ms = 0;
        var line = text.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.StartsWith(Prefix, StringComparison.Ordinal));
        if (line is null)
        {
            return false;
        }

        var parts = line[Prefix.Length..].Trim().Split(' ');
        return parts.Length > 1 && double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out ms) && double.IsFinite(ms);
    }

    public static int Execute(Options o) =>
        o.Get("--case") == EngineCase
            ? ExecuteEngine(o)
            : PdfRun.ExecuteFor(o, "write", "the Write app", Cases, Path.Combine("testdata", "write-corpus"));

    private static int ExecuteEngine(Options o)
    {
        if (o.Require("--exe", "--out") is { } missing)
        {
            Console.Error.WriteLine($"{missing} is required.");
            return 2;
        }

        if (o.Get("--mode") is not null)
        {
            Console.Error.WriteLine("--mode belongs to the probe; the engine benchmark has none.");
            return 2;
        }

        var exe = Path.GetFullPath(o.Get("--exe")!);
        var testdata = Path.GetFullPath(o.Get("--testdata") ?? Path.Combine("testdata", "write-corpus"));
        if (!File.Exists(exe))
        {
            Console.Error.WriteLine($"file not found: {exe} (--exe names the published write-layout-bench for the case engine).");
            return 2;
        }

        if (!File.Exists(Path.Combine(testdata, ThesisFile)))
        {
            Console.Error.WriteLine($"file not found: {Path.Combine(testdata, ThesisFile)} (--testdata <folder> names the folder with the test files).");
            return 2;
        }

        var machine = o.Get("--machine") ?? Environment.MachineName;
        var runs = RunCommand.RunCount(o, 10);
        var arguments = EngineArguments(testdata, runs);
        Console.WriteLine($"write/engine: {exe} {string.Join(' ', arguments)}");
        var info = new ProcessStartInfo(exe)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = new UTF8Encoding(false),
            StandardErrorEncoding = new UTF8Encoding(false),
        };
        foreach (var argument in arguments)
        {
            info.ArgumentList.Add(argument);
        }

        using var process = Process.Start(info);
        if (process is null)
        {
            Console.Error.WriteLine($"FAILED: write/engine: {exe} could not be started");
            return 1;
        }

        var errorTask = process.StandardError.ReadToEndAsync();
        var outputTask = process.StandardOutput.ReadToEndAsync();
        if (!process.WaitForExit(TimeSpan.FromMinutes(5)))
        {
            process.Kill(entireProcessTree: true);
            process.WaitForExit();
            Console.Error.WriteLine("FAILED: write/engine: the benchmark did not end within 5 minutes, process killed");
            return 1;
        }

        var text = outputTask.GetAwaiter().GetResult();
        var error = errorTask.GetAwaiter().GetResult().Trim();
        Console.Write(text);
        if (process.ExitCode != 0)
        {
            Console.Error.WriteLine($"FAILED: write/engine: exit code {process.ExitCode}{(error.Length > 0 ? $", stderr: {error}" : string.Empty)}");
            return 1;
        }

        if (!TryParseEngineMedian(text, out var median))
        {
            Console.Error.WriteLine("FAILED: write/engine: the benchmark printed no median line");
            return 1;
        }

        RunCommand.WriteCsv(o.Get("--out")!, [Lines.Csv(machine, "write", RunCommand.Label(o), "1", median, "ms")]);
        Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"write/engine: median {median:0.0} ({runs} runs, the median of the benchmark)"));
        return 0;
    }
}

/// <summary>
/// <c>run --target sheets</c>: the cases of the Sheets app (milestone 5.2.3). The app is started like the other apps (the measurement switch, a file, a settings file in a fresh temporary folder per run) and the run
/// loop is the PDF's (<see cref="PdfRun.ExecuteFor"/>); the CSV mode is <c>sheets</c>. There are two folders of files: the small ones are always those of <c>testdata/sheets-corpus</c>, the files of 1,000,000 rows
/// are those of <c>--testdata</c> (by default the output of <c>sheets-corpus generate --large</c> in <c>artifacts/sheets-corpus</c>).
/// </summary>
static class SheetsRun
{
    /// <summary>The workbook of the cold and warm cases, and the one that is shown when a file is handed over.</summary>
    public const string SmallFile = "excel-formulas/excel-formulas.xlsx";

    /// <summary>The file that is handed over in the case <c>second</c>.</summary>
    public const string SecondFile = "generated-values/generated-values.xlsx";

    public const string CsvLargeFile = "firewall-1m.csv";

    public const string XlsxLargeFile = "formulas-1m.xlsx";

    /// <summary>The workbook with 50,000 rules and ten formulas for each of them.</summary>
    public const string FormulasLargeFile = "formulas-50k.xlsx";

    public static readonly PdfRun.Case[] Cases =
    [
        new("cold", 10, 0, 5000, "--measure-startup", SmallFile, "first-page"),
        new("warm", 10, 3, 500, "--measure-startup", SmallFile, "first-page"),
        new("csv-1m", 10, 2, 500, "--measure-startup", CsvLargeFile, "first-page"),
        new("xlsx-1m", 10, 2, 500, "--measure-startup", XlsxLargeFile, "first-page"),
        new("second", 10, 1, 500, "--measure-second", SmallFile, "second-page", SecondFile),
        new("second-csv-1m", 10, 2, 500, "--measure-second", SmallFile, "second-page", CsvLargeFile),
        new("second-xlsx-1m", 10, 2, 500, "--measure-second", SmallFile, "second-page", XlsxLargeFile),
        new("scroll-csv", 5, 1, 500, "--measure-scroll", CsvLargeFile, "grid-scroll"),
        new("scroll-xlsx", 5, 1, 500, "--measure-scroll", XlsxLargeFile, "grid-scroll"),
        new("jump-csv", 5, 1, 500, "--measure-jump", CsvLargeFile, "grid-jump"),
        new("jump-xlsx", 5, 1, 500, "--measure-jump", XlsxLargeFile, "grid-jump"),
        new("edit-1m", 10, 1, 500, "--measure-edit", XlsxLargeFile, "grid-edit"),
        new("edit-50k", 10, 1, 500, "--measure-edit", FormulasLargeFile, "grid-edit"),
        new("edit-early-1m", 5, 1, 500, "--measure-edit-early", XlsxLargeFile, "grid-edit"),
        new("edit-early-50k", 5, 1, 500, "--measure-edit-early", FormulasLargeFile, "grid-edit"),
        new("work-1m", 3, 1, 500, "--measure-work", XlsxLargeFile, "grid-work"),
        new("work-50k", 3, 1, 500, "--measure-work", FormulasLargeFile, "grid-work"),
        new("memory-csv", 10, 0, 500, "--measure-memory", CsvLargeFile, "memory-bytes"),
        new("memory-xlsx", 10, 0, 500, "--measure-memory", XlsxLargeFile, "memory-bytes"),
    ];

    /// <summary>The cases with the full paths of their files: a large file in <paramref name="large"/>, a small one in the corpus. The run loop joins a path to its test folder, which leaves a full path as it is.</summary>
    public static PdfRun.Case[] Resolve(string large)
    {
        string PathOf(string file) => Path.GetFullPath(Path.Combine(file is CsvLargeFile or XlsxLargeFile or FormulasLargeFile ? large : Path.Combine("testdata", "sheets-corpus"), file));
        return [.. Cases.Select(c => c with { File = PathOf(c.File), Second = c.Second is null ? null : PathOf(c.Second) })];
    }

    /// <summary>The arguments of one run of the app: the switch, the settings file and the file to open.</summary>
    public static string[] Arguments(string caseName, string settingsFile, string large) => PdfRun.ArgumentsOf(Resolve(large).First(x => x.Name == caseName), settingsFile, large);

    /// <summary>
    /// How long one launch may take: above the watchdog of the app (30 s for the first page, 150 s for a run that reads a large file to its end or waits for a second one), so that the app says itself why a run
    /// did not end.
    /// </summary>
    public static TimeSpan TimeoutOf(string? caseName) =>
        TimeSpan.FromSeconds(Cases.FirstOrDefault(c => c.Name == caseName) is { Switch: not "--measure-startup" } ? 165 : 45);

    public static int Execute(Options o)
    {
        var large = o.Get("--testdata") ?? Path.Combine("artifacts", "sheets-corpus");
        var saved = Runner.Timeout;
        Runner.Timeout = TimeoutOf(o.Get("--case"));
        try
        {
            return PdfRun.ExecuteFor(o, "sheets", "the Sheets app", Resolve(large), large);
        }
        finally
        {
            Runner.Timeout = saved;
        }
    }

    /// <summary>True for a case whose one launch prints lines of the grid with several figures.</summary>
    public static bool IsGridCase(PdfRun.Case c) => c.Line is "grid-scroll" or "grid-jump" or "grid-edit" or "grid-work";

    /// <summary>
    /// One launch of a scroll, a jump, an edit or a work case; the rows are the figures of its lines. Value is what the summary of the case shows: the 95th percentile of the scroll costs, the worse of the medians of the jumps
    /// to the end and back, the worst of the entries, or the longest time a key had to wait.
    /// </summary>
    public static (double? Value, double? Second, string? Error) RunGrid(string exe, PdfRun.Case c, string settingsFile, string testdata, out List<(string Case, string Run, double Value)>? rows)
    {
        rows = null;
        var (output, _, error) = Runner.RunOnce(exe, PdfRun.ArgumentsOf(c, settingsFile, testdata), c.Line);
        if (error is not null)
        {
            return (null, null, error);
        }

        // An edit or work run says each of its cases on a line of its own, and half a run is none.
        string[] judged = c.Line switch { "grid-scroll" => ["p95"], "grid-jump" => ["end", "home"], "grid-work" => c.Name == "work-50k" ? ["many-gap", "insert-gap"] : ["copy-gap", "save-gap"], _ => c.Switch == "--measure-edit" ? ["first", "few"] : ["early"] };
        var figures = new List<(string Key, double Value)>();
        foreach (var line in output!.Split('\n').Select(l => l.Trim()).Where(l => l.StartsWith(c.Line, StringComparison.Ordinal)))
        {
            List<(string Key, double Value)> values;
            if (!(c.Line switch
            {
                "grid-scroll" => Lines.TryParseGridScroll(line, out values),
                "grid-jump" => Lines.TryParseGridJump(line, out values),
                "grid-work" => Lines.TryParseGridWork(line, out values),
                _ => Lines.TryParseGridEdit(line, out values),
            }))
            {
                return (null, null, $"unreadable line: {line}");
            }

            figures.AddRange(values);
        }

        if (judged.FirstOrDefault(key => figures.Count(f => f.Key == key) != 1) is { } wrong)
        {
            return (null, null, $"not one {c.Line} figure '{wrong}' in the output");
        }

        rows = [.. figures.Select(f => (c.Name, f.Key, f.Value))];
        return (figures.Where(f => judged.Contains(f.Key)).Max(f => f.Value), null, null);
    }
}

/// <summary><c>size</c>: the published folder, the zip, the share of fonts and of native libraries.</summary>
static class SizeCommand
{
    public static int Execute(Options o)
    {
        var check = o.Get("--check");
        string[] required = check is null ? ["--publish-dir", "--fonts-dir", "--out"] : ["--publish-dir", "--fonts-dir"];
        if (o.Require(required) is { } missing)
        {
            Console.Error.WriteLine($"{missing} is required.");
            return 2;
        }

        var target = o.Get("--target") ?? (check is null ? "probe" : "gallery");
        if (target is not ("probe" or "gallery" or "pdf" or "write" or "sheets"))
        {
            Console.Error.WriteLine("--target must be probe, gallery, pdf, write or sheets.");
            return 2;
        }

        var platform = check is null ? null : CheckCommand.PlatformOfRid(check);
        if (check is not null && platform is null)
        {
            Console.Error.WriteLine("--check needs a runtime identifier: win-x64, linux-x64, osx-x64 or osx-arm64.");
            return 2;
        }

        var publish = Path.GetFullPath(o.Get("--publish-dir")!);
        var fonts = Path.GetFullPath(o.Get("--fonts-dir")!);
        if (!Directory.Exists(publish) || !Directory.Exists(fonts))
        {
            Console.Error.WriteLine("--publish-dir and --fonts-dir must be existing folders.");
            return 2;
        }

        var mainExe = target == "gallery" ? "RafficaGallery" : target == "pdf" ? "RafficaPdf" : target == "write" ? "RafficaWrite" : target == "sheets" ? "RafficaSheets" : "ShellProbe";
        if (check is not null && !File.Exists(Path.Combine(publish, mainExe + ".exe")) && !File.Exists(Path.Combine(publish, mainExe)))
        {
            // A failed publish leaves an empty folder; zero bytes would pass every limit.
            Console.Error.WriteLine($"--publish-dir has no {mainExe} executable ({mainExe}.exe or {mainExe}); nothing to check.");
            return 2;
        }

        // The macOS bundle and disk image (targets pdf and write; with --check only on a macOS runtime identifier): bytes of every file of the bundle, bytes of the file.
        var appDir = o.Get("--app") is { } a ? Path.GetFullPath(a) : null;
        var dmgFile = o.Get("--dmg") is { } d ? Path.GetFullPath(d) : null;
        if ((appDir is not null || dmgFile is not null) && (target is not ("pdf" or "write") || (platform is not null && platform != "macos")))
        {
            Console.Error.WriteLine("--app and --dmg belong to --target pdf or write (and, with --check, to osx-x64 or osx-arm64).");
            return 2;
        }

        if ((appDir is not null && !Directory.Exists(appDir)) || (dmgFile is not null && !File.Exists(dmgFile)))
        {
            Console.Error.WriteLine("--app must be an existing folder (the .app bundle) and --dmg an existing file.");
            return 2;
        }

        // "app" counts the bytes of every file in the bundle, symbols included, so it deliberately differs from "total", which skips
        // .pdb/.dbg/.dSYM. Symbolic links (files and folders) are not followed and not counted, so a link never adds the size of its target.
        var appBytes = appDir is null ? (long?)null : AppBundleBytes(appDir);
        var dmgBytes = dmgFile is null ? (long?)null : new FileInfo(dmgFile).Length;

        var (total, zip, fontBytes, native) = Measure(publish, fonts, mainExe);

        if (platform is not null)
        {
            // The CI check: the size and zip limits of the check command, exit 1 above them, no CSV. The bundle and the image are judged only when given.
            var measured = new Dictionary<string, double?> { ["size"] = total / (double)Stats.MiB, ["zip"] = zip / (double)Stats.MiB };
            List<string> keys = ["size", "zip"];
            if (appBytes is { } ab)
            {
                measured["app"] = ab / (double)Stats.MiB;
                keys.Add("app");
            }

            if (dmgBytes is { } db)
            {
                measured["dmg"] = db / (double)Stats.MiB;
                keys.Add("dmg");
            }

            var pdf = target == "pdf";
            var write = target == "write";
            var sheets = target == "sheets";
            var results = write ? CheckCommand.JudgeWrite(platform, measured, [.. keys])
                : sheets ? CheckCommand.JudgeSheets(platform, measured, [.. keys])
                : pdf ? CheckCommand.JudgePdf(platform, measured, [.. keys])
                : CheckCommand.Judge(platform, measured, [.. keys]);
            Console.WriteLine($"Published {target} ({check}):");
            Console.Write(CheckCommand.Render(results));
            if (pdf && CheckCommand.PdfHasNoLimits(platform))
            {
                // The sizes are printed above for the owner; a check without a limit never passes.
                Console.Error.WriteLine(CheckCommand.NoPdfLimits);
                return 2;
            }

            if (write && CheckCommand.WriteHasNoLimits(platform, [.. keys]))
            {
                Console.Error.WriteLine(CheckCommand.NoWriteLimits);
                return 2;
            }

            // The fixed limits of the grid are no size limit: without one for these two, the check must not pass.
            if (sheets && CheckCommand.SheetsHasNoLimits(platform, [.. keys]))
            {
                Console.Error.WriteLine(CheckCommand.NoSheetsLimits);
                return 2;
            }

            Console.WriteLine(CheckCommand.ExitCode(results) == 1 ? "size check: FAILED (above the limit)" : "size check: ok");
            return CheckCommand.ExitCode(results);
        }

        var machine = o.Get("--machine") ?? Environment.MachineName;
        var mode = o.Get("--mode") ?? (target is "gallery" or "pdf" or "write" or "sheets" ? target : "frame");

        List<(string, long)> sizes = [("total", total), ("zip", zip), ("fonts", fontBytes), ("native", native)];
        if (appBytes is { } appRow)
        {
            sizes.Add(("app", appRow));
        }

        if (dmgBytes is { } dmgRow)
        {
            sizes.Add(("dmg", dmgRow));
        }

        var rows = sizes
            .Select(r => Lines.Csv(machine, mode, "size", r.Item1, r.Item2, "bytes"))
            .ToList();
        foreach (var row in rows)
        {
            Console.WriteLine(row);
        }

        RunCommand.WriteCsv(o.Get("--out")!, rows);
        return 0;
    }

    /// <summary>The bytes of every file under the bundle folder; symbolic links are skipped (not followed, not counted); hidden files count.</summary>
    public static long AppBundleBytes(string bundle) =>
        Directory.EnumerateFiles(bundle, "*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint })
            .Sum(f => new FileInfo(f).Length);

    /// <summary>
    /// The sizes in bytes. Debug symbols (<c>*.pdb</c>, <c>*.dbg</c>, <c>*.dSYM</c> bundles) are not shipped and count nowhere; the native
    /// libraries are every other file but the main executable; the zip uses <see cref="CompressionLevel.Optimal"/>.
    /// </summary>
    public static (long Total, long Zip, long Fonts, long Native) Measure(string publishDir, string fontsDir, string mainExe = "ShellProbe")
    {
        var files = Directory.EnumerateFiles(publishDir, "*", SearchOption.AllDirectories)
            .Where(f => !IsSymbols(f))
            .Select(f => new FileInfo(f))
            .ToList();
        var native = files.Where(f => Path.GetFileNameWithoutExtension(f.Name) != mainExe).Sum(f => f.Length);
        var fonts = Directory.EnumerateFiles(fontsDir, "*.ttf").Sum(f => new FileInfo(f).Length);

        var zipPath = Path.Combine(Path.GetTempPath(), $"shell-probe-size-{Environment.ProcessId}.zip");
        long zip;
        try
        {
            using (var archive = ZipFile.Open(zipPath, ZipArchiveMode.Create))
            {
                foreach (var file in files)
                {
                    archive.CreateEntryFromFile(file.FullName, Path.GetRelativePath(publishDir, file.FullName), CompressionLevel.Optimal);
                }
            }

            zip = new FileInfo(zipPath).Length;
        }
        finally
        {
            File.Delete(zipPath);
        }

        return (files.Sum(f => f.Length), zip, fonts, native);
    }

    private static bool IsSymbols(string path) =>
        Path.GetExtension(path).ToLowerInvariant() is ".pdb" or ".dbg"
        || path.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Any(part => part.EndsWith(".dSYM", StringComparison.Ordinal));
}

/// <summary><c>budgets</c>: the medians, budgets and limits per machine and case as Markdown.</summary>
static class BudgetsCommand
{
    public sealed record Row(string Machine, string Mode, string Case, string Run, double Value, string Unit);

    public static int Execute(Options o)
    {
        if (o.Require("--in", "--out") is { } missing)
        {
            Console.Error.WriteLine($"{missing} is required.");
            return 2;
        }

        var rows = new List<Row>();
        var warnings = new List<string>();
        foreach (var path in o.GetAll("--in").SelectMany(Expand))
        {
            if (File.Exists(RunCommand.WarningPath(path)))
            {
                warnings.Add($"{Path.GetFileName(path)}: {File.ReadAllText(RunCommand.WarningPath(path)).Trim()}");
            }

            foreach (var line in File.ReadLines(path).Skip(1).Where(l => l.Length > 0))
            {
                var p = line.Split(',');
                if (p.Length != 6 || !double.TryParse(p[4], NumberStyles.Float, CultureInfo.InvariantCulture, out var value) || !double.IsFinite(value))
                {
                    Console.Error.WriteLine($"unreadable CSV row in {path}: {line}");
                    return 1;
                }

                rows.Add(new Row(p[0], p[1], p[2], p[3], value, p[5]));
            }
        }

        if (rows.Count == 0)
        {
            Console.Error.WriteLine("no CSV rows found.");
            return 1;
        }

        File.WriteAllText(Path.GetFullPath(o.Get("--out")!), Render(rows, warnings), new UTF8Encoding(false));
        Console.WriteLine($"Markdown: {Path.GetFullPath(o.Get("--out")!)}");
        return 0;
    }

    /// <summary>The Markdown of all machines. Budgets and limits come from the frame mode only.</summary>
    public static string Render(IReadOnlyList<Row> rows, IReadOnlyList<string>? warnings = null)
    {
        // Label, case, run filter (null = the numbered runs), unit divisor, kind of budget.
        (string Label, string Case, string? Run, string Kind)[] metrics =
        [
            ("cold (ms)", "cold", null, "ms"),
            ("warm (ms)", "warm", null, "ms"),
            ("input median (ms)", "input", "median", "ms"),
            ("input p99 (ms)", "input", "p99", "none-ms"),
            ("input max (ms)", "input", "max", "none-ms"),
            ("memory (MiB)", "memory", null, "memory"),
            ("size total (MiB)", "size", "total", "size"),
            ("size zip (MiB)", "size", "zip", "size"),
            ("size fonts (MiB)", "size", "fonts", "none-bytes"),
            ("size native (MiB)", "size", "native", "none-bytes"),
            ("cold after reboot (ms)", "cold-reboot", null, "none-ms"),
        ];

        var text = new StringBuilder("# Shell probe: medians, budgets and limits\n\n");
        text.AppendLine("The budget is the median of the frame mode rounded up (ms to 10, memory to 5 MiB, size to 1 MiB); the limit is the budget × 1.25. Empty is the baseline; frame minus empty is the cost of the frame.");
        if (warnings is { Count: > 0 })
        {
            text.AppendLine().AppendLine("> **Invalid measurement:** these runs reported a machine without a usable compositor rate. Do not derive budgets from them.");
            foreach (var w in warnings)
            {
                text.AppendLine($"> - {w}");
            }
        }

        foreach (var machine in rows.Select(r => r.Machine).Distinct().Order(StringComparer.Ordinal))
        {
            text.AppendLine().AppendLine($"## {machine}").AppendLine();
            text.AppendLine("| Case | Empty | Frame | Frame cost | Budget | Limit |").AppendLine("|---|---|---|---|---|---|");
            foreach (var (label, @case, run, kind) in metrics)
            {
                double? Median(string mode)
                {
                    var values = rows
                        .Where(r => r.Machine == machine && r.Mode == mode && r.Case == @case && (run is null ? double.TryParse(r.Run, NumberStyles.Integer, CultureInfo.InvariantCulture, out _) : r.Run == run))
                        .Select(r => kind.EndsWith("bytes", StringComparison.Ordinal) || kind is "memory" or "size" ? r.Value / Stats.MiB : r.Value)
                        .ToList();
                    return values.Count == 0 ? null : Stats.Median(values);
                }

                var empty = Median("empty");
                var frame = Median("frame");
                if (empty is null && frame is null)
                {
                    continue;
                }

                string? budget = null;
                string? limit = null;
                if (frame is { } f && !kind.StartsWith("none", StringComparison.Ordinal))
                {
                    var b = kind switch
                    {
                        "memory" => Stats.BudgetBytesMemory(f * Stats.MiB) / (double)Stats.MiB,
                        "size" => Stats.BudgetBytesSize(f * Stats.MiB) / (double)Stats.MiB,
                        _ => Stats.BudgetMs(f),
                    };
                    (budget, limit) = (N(b), N(Stats.Limit(b)));
                }

                var cost = empty is { } e && frame is { } g ? N(g - e) : "–";
                text.AppendLine($"| {label} | {(empty is { } e2 ? N(e2) : "–")} | {(frame is { } f2 ? N(f2) : "–")} | {cost} | {budget ?? "–"} | {limit ?? "–"} |");
            }
        }

        return text.ToString();
    }

    private static string N(double value) => value.ToString("0.0#", CultureInfo.InvariantCulture);

    public static IEnumerable<string> Expand(string pattern)
    {
        if (!pattern.Contains('*', StringComparison.Ordinal))
        {
            return [pattern];
        }

        var directory = Path.GetDirectoryName(Path.GetFullPath(pattern))!;
        var file = Path.GetFileName(pattern);
        var parts = directory.Split(Path.DirectorySeparatorChar);
        // A wildcard in a folder name (artifacts/measure/*/*.csv): expand the folders first.
        var starIndex = Array.FindIndex(parts, p => p.Contains('*', StringComparison.Ordinal));
        if (starIndex < 0)
        {
            return Directory.EnumerateFiles(directory, file).Order(StringComparer.Ordinal);
        }

        var root = string.Join(Path.DirectorySeparatorChar, parts[..starIndex]) + Path.DirectorySeparatorChar;
        var rest = string.Join(Path.DirectorySeparatorChar, parts[(starIndex + 1)..]);
        return Directory.EnumerateDirectories(root, parts[starIndex])
            .Select(d => Path.Combine(d, rest, file))
            .SelectMany(p => p.Contains('*', StringComparison.Ordinal) ? Directory.EnumerateFiles(Path.GetDirectoryName(p)!, file) : File.Exists(p) ? [p] : [])
            .Order(StringComparer.Ordinal);
    }
}

/// <summary><c>check</c>: the medians of the gallery CSVs against the limits of the speed targets, and the limit table itself.</summary>
static class CheckCommand
{
    public sealed record Result(string Key, string Label, double? Measured, double? Budget, double? Limit, string Verdict);

    // The metrics in the order of the table: key and label with unit (ms or MiB).
    private static readonly (string Key, string Label)[] s_metrics =
    [
        ("cold", "cold (ms)"),
        ("warm", "warm (ms)"),
        ("input", "input median (ms)"),
        ("memory", "memory (MiB)"),
        ("size", "size (MiB)"),
        ("zip", "zip (MiB)"),
    ];

    // THE limit table, the only place with these numbers. The source is the entry "Speed targets of the frame (M1)" in
    // Docs/DECISIONS.md: these are its budgets (the limit is budget x 1.25, see Stats.Limit). Budgets are never loosened
    // here to make a check pass; a change is a new decisions entry. macOS has no budgets (indicative only).
    private static readonly Dictionary<string, Dictionary<string, double>> s_budgets = new()
    {
        ["windows"] = new() { ["cold"] = 430, ["warm"] = 420, ["input"] = 10, ["memory"] = 125, ["size"] = 39, ["zip"] = 16 },
        ["linux"] = new() { ["cold"] = 200, ["warm"] = 210, ["input"] = 20, ["memory"] = 125, ["size"] = 35, ["zip"] = 16 },
        ["macos"] = [],
    };

    // The metrics of the PDF app (target pdf), in the order of the table.
    private static readonly (string Key, string Label)[] s_pdfMetrics =
    [
        ("cold", "cold (ms)"),
        ("warm", "warm (ms)"),
        ("thousand", "1000 pages (ms)"),
        ("second", "second file (ms)"),
        ("scroll", "scroll p99 (ms)"),
        ("memory", "memory (MiB)"),
        ("size", "size (MiB)"),
        ("zip", "zip (MiB)"),
        ("app", "app bundle (MiB)"),
        ("dmg", "disk image (MiB)"),
    ];

    // THE limit table of the PDF app (target pdf), the only place for these numbers. The source is the entry "Raffica PDF speed budgets
    // (M2.1)" in Docs/DECISIONS.md: these are its budgets, the medians of the owner's runs of 2026-11-04 (commit db90246, CSVs in
    // Docs/measurements/pdf-viewer-2026-11-04/), except the Windows ones, which the entry "Raffica PDF: software rendering is the Windows
    // default (M2.1 follow-up)" re-derived from the software rendering medians (rendering/software), rounded up as in M1 (time to 10 ms,
    // memory to 5 MiB, size to 1 MiB); the limit is
    // budget x 1.25 once (Stats.Limit). "scroll" is the median of the p99 of the frame gaps. "zip" has a budget like the gallery's
    // (the size check judges size and zip together; a metric without a budget would be "unrecorded" and fail). Size and zip are the ones of the entry
    // "Raffica PDF: published size budgets after the OCR payload (M2.5)" (the owner chose to count the OCR library and its language data). Never loosen a number
    // here to make a check pass; a change is a new decisions entry. macOS is not exempt (only the gallery is indicative there): its entry holds the
    // four size metrics of the entry "Raffica PDF on macOS: published sizes and the hosted record (M3.3)": the medians of three CI runs of the
    // larger architecture (osx-x64), rounded up to 1 MiB as in M2.5, and they bind both architectures through the one entry. Its time and memory
    // budgets (cold, warm, thousand, second, scroll, memory) bind only the owner's Intel Mac (measure.yml, platform macos): the medians of the run of
    // 2026-11-11 on Avalonia's own rendering path (rendering=default, run 43089378750, CSVs in Docs/measurements/pdf-viewer-2026-11-11-macos/default),
    // rounded up as in M1 (time to 10 ms, memory to 5 MiB), per the entry "Raffica on macOS: the Intel budgets and the rendering default (M3.3)";
    // the software variant measured worse on memory, the second file and scrolling, so the macOS default stays Avalonia's own path.
    // The metrics "app" (bundle bytes) and "dmg" (file bytes) exist for macOS only and are judged only when given (size --app, --dmg, or rows size/app and size/dmg).
    private static readonly Dictionary<string, Dictionary<string, double>> s_pdfBudgets = new()
    {
        ["windows"] = new() { ["cold"] = 200, ["warm"] = 210, ["thousand"] = 200, ["second"] = 20, ["scroll"] = 20, ["memory"] = 40, ["size"] = 66, ["zip"] = 29 },
        ["linux"] = new() { ["cold"] = 230, ["warm"] = 230, ["thousand"] = 220, ["second"] = 40, ["scroll"] = 40, ["memory"] = 155, ["size"] = 65, ["zip"] = 30 },
        ["macos"] = new() { ["cold"] = 780, ["warm"] = 720, ["thousand"] = 740, ["second"] = 60, ["scroll"] = 30, ["memory"] = 115, ["size"] = 69, ["zip"] = 32, ["app"] = 76, ["dmg"] = 38 },
    };

    /// <summary>The message of a check of the PDF app against an empty limit table.</summary>
    public const string NoPdfLimits = "no limits recorded for target pdf";

    // The metrics of the Write app (target write), in the order of the table. "engine" is the median of write-layout-bench run (the headless
    // first page of the thesis); the other time and memory metrics are the app's (the case thesis is the thesis to the first page).
    private static readonly (string Key, string Label)[] s_writeMetrics =
    [
        ("cold", "cold (ms)"),
        ("warm", "warm (ms)"),
        ("thesis", "thesis first page (ms)"),
        ("second", "second file (ms)"),
        ("scroll", "scroll p99 (ms)"),
        ("memory", "memory (MiB)"),
        ("size", "size (MiB)"),
        ("zip", "zip (MiB)"),
        ("app", "app bundle (MiB)"),
        ("dmg", "disk image (MiB)"),
        ("engine", "engine first page (ms)"),
        ("typing", "typing, worst p95 (ms)"),
        ("format", "format, worst p95 (ms)"),
        ("structure", "structure, worst chapter move median (ms)"),
        ("sections", "sections, worst command median (ms)"),
        ("objects", "objects, worst command median (ms)"),
        ("gesture", "gesture, worst move p95 (ms)"),
        ("fields", "fields, worst command median (ms)"),
        ("settle", "settle after a field change, worst UI time (ms)"),
        ("find-first", "find, first hit after the text changed, median (ms)"),
        ("find-next", "find next to a far page, median (ms)"),
        ("find-replace-all", "replace all of a frequent word, median (ms)"),
        ("find-link", "link inserted, median (ms)"),
        ("review", "review, worst command median (ms)"),
        ("comments", "comments, worst command median (ms)"),
        ("spell", "spell, cold first pass over the view (ms)"),
    ];

    // THE limit table of the Write app (target write), the only place for these numbers. The app rows (cold, warm, thesis, second, scroll, memory,
    // size, zip) are the medians of the owner's runs on the three machines (Docs/DECISIONS.md, "Raffica Write: speed budgets (M4.2)"; time to
    // 10 ms, memory to 5 MiB, size to 1 MiB, limit = budget x 1.25, the PDF rule): measure.yml, target write, 2026-11-21, the median over the runs of
    // the median of each run (Windows PC: run 44866254218; Linux laptop: runs 44864145294 and 44866256721; Intel Mac: runs 44843636813, 44852598340
    // and 44864148204). Two entries are FIXED limits, not measured ones: the engine first page of the thesis on the Linux laptop, 100 ms = budget 80 x
    // 1.25 (spec "Raffica Write", section 5, and the layout decision "Raffica Write: the layout engine (M4)"), entered for linux only, and typing and
    // format at 16 ms on every platform. A miss is a finding for the owner, never a loosened number; a change is a new decisions entry.
    // "app" (bundle bytes) and "dmg" (file bytes) exist for macOS only, one entry for both architectures: the sizes of the larger one (osx-x64) on the
    // hosted runner, CI run 47990477025, rounded up to 1 MiB (Docs/DECISIONS.md, "Raffica Write on macOS: bundle and image sizes (M4.9)").
    private static readonly Dictionary<string, Dictionary<string, double>> s_writeBudgets = new()
    {
        ["windows"] = new() { ["cold"] = 270, ["warm"] = 270, ["thesis"] = 280, ["second"] = 20, ["scroll"] = 20, ["memory"] = 115, ["size"] = 73, ["zip"] = 28, ["typing"] = TypingBudget, ["format"] = FormatBudget, ["structure"] = StructureBudget, ["sections"] = SectionsBudget, ["objects"] = ObjectsBudget, ["gesture"] = GestureBudget, ["fields"] = FieldsBudget, ["settle"] = SettleBudget, ["find-first"] = FindFirstBudget, ["find-next"] = FindNextBudget, ["find-replace-all"] = FindReplaceAllBudget, ["find-link"] = FindLinkBudget, ["review"] = ReviewBudget, ["comments"] = CommentsBudget, ["spell"] = SpellBudget },
        ["linux"] = new() { ["cold"] = 280, ["warm"] = 270, ["thesis"] = 300, ["second"] = 50, ["scroll"] = 20, ["memory"] = 210, ["size"] = 67, ["zip"] = 29, ["engine"] = 80, ["typing"] = TypingBudget, ["format"] = FormatBudget, ["structure"] = StructureBudget, ["sections"] = SectionsBudget, ["objects"] = ObjectsBudget, ["gesture"] = GestureBudget, ["fields"] = FieldsBudget, ["settle"] = SettleBudget, ["find-first"] = FindFirstBudget, ["find-next"] = FindNextBudget, ["find-replace-all"] = FindReplaceAllBudget, ["find-link"] = FindLinkBudget, ["review"] = ReviewBudget, ["comments"] = CommentsBudget, ["spell"] = SpellBudget },
        ["macos"] = new() { ["cold"] = 730, ["warm"] = 800, ["thesis"] = 800, ["second"] = 80, ["scroll"] = 20, ["memory"] = 155, ["size"] = 69, ["zip"] = 30, ["app"] = 83, ["dmg"] = 38, ["typing"] = TypingBudget, ["format"] = FormatBudget, ["structure"] = StructureBudget, ["sections"] = SectionsBudget, ["objects"] = ObjectsBudget, ["gesture"] = GestureBudget, ["fields"] = FieldsBudget, ["settle"] = SettleBudget, ["find-first"] = FindFirstBudget, ["find-next"] = FindNextBudget, ["find-replace-all"] = FindReplaceAllBudget, ["find-link"] = FindLinkBudget, ["review"] = ReviewBudget, ["comments"] = CommentsBudget, ["spell"] = SpellBudget },
    };

    /// <summary>
    /// The budget of <c>typing</c> in the table: the limit is a FIXED 16 ms (budget 12.8 x 1.25, exactly 16.0 in double), the spec criterion of milestone 4.3a ("typing at most 16 ms per keystroke,
    /// median and 95th percentile of every measured case", Docs/superpowers/specs/2026-11-15-raffica-write-editing-engine-design.md, section 5), not a measured number: it is entered for every platform
    /// (the Windows PC binds first, the Linux laptop and the Intel Mac as in 4.2). Never loosened to make a run pass.
    /// What the judged time is: the CPU work a key causes in the app (the key handler, the render pass on the UI thread and the page draws on the render thread, see Measurement.Typing.cs of
    /// the Write app), NOT the latency to the display. The latency from the key to the frame (frame-median-ms, frame-p95-ms in the app's rows) holds the idle wait for the next vsync (up to one
    /// frame period, 16.7 ms at 60 Hz) and can never meet 16 ms, so it is recorded and not judged.
    /// </summary>
    public const double TypingBudget = 12.8;

    /// <summary>
    /// The budget of <c>format</c> in the table: a FIXED 16 ms (12.8 x 1.25), the spec criterion of milestone 4.3.2 ("a formatting edit on a selection of a word or a paragraph at most 16 ms",
    /// Docs/superpowers/specs/2026-11-16-raffica-write-formatting-design.md, section 5), judged exactly as <see cref="TypingBudget"/>: CPU cost of the key handler, the render pass and the page draws, the frame latency
    /// recorded and not judged. The style update and select-all are recorded and never judged. Never loosened to make a run pass.
    /// </summary>
    public const double FormatBudget = 12.8;

    /// <summary>
    /// The budget of <c>structure</c> in the table: a FIXED 100 ms (budget 80 x 1.25), the aim of milestone 4.4a for a chapter move ("from the command to the first visible page", Docs/DECISIONS.md, "Raffica Write: the structure limit (M4.4a)"),
    /// entered for every platform. The judged value is the worst median of the three move rows, the CPU cost of the key handler, the render pass and the page draws (the typing definition); the frame latency
    /// (<c>structure-split</c> frame-median-ms) is recorded and not judged, and so are the numbering and list rows and the far-caret move. The limit is the aim and not the median of the runs times 1.25 because the
    /// medians are 2 to 8 ms (a limit of 5 to 10 ms would fail on the 30 percent a laptop varies between days) and the regression it must catch, a move that lays out the whole document, costs 500 ms and more.
    /// Never loosened to make a run pass.
    /// </summary>
    public const double StructureBudget = 80;

    /// <summary>
    /// The budget of <c>sections</c> in the table: a FIXED 600 ms (budget 480 x 1.25), entered for every platform. It is a REGRESSION GUARD and not the aim: the aim of milestone 4.4b for a section command on the thesis is 100 ms,
    /// and today four commands miss it by 2 to 4.5 times because <c>DocumentLayout.Resection</c> starts a fresh engine and lays out from page 1 (Docs/DECISIONS.md, "Raffica Write: the sections limit (M4.4b)"). The judged value is the
    /// worst median of the six section commands (CPU cost: key handler, render pass, page draws); the worst median per machine on 2026-11-24 was 330 ms (Linux laptop, mains), about 415 ms (Windows PC) and 456 ms (Intel Mac), so
    /// 456 x 1.25 = 570 is rounded up to 600. The limit falls to the 100 ms aim, in a new entry, with the incremental resection. The frame latency, the full layout (<c>sections-full</c>) and the refresh are recorded and never judged.
    /// A miss is a finding, never a loosened number.
    /// </summary>
    public const double SectionsBudget = 480;

    /// <summary>
    /// The budget of <c>objects</c> in the table: a FIXED limit, entered for every platform, the first measurement times 1.25 as the milestone 4.5a plan says (the worst median of the ten commands of
    /// <c>--measure-objects</c> on the Windows PC, three launches, the CPU cost of the command: handler plus render pass plus page draws; the frame latency, the split and the refresh are recorded and never judged;
    /// Docs/DECISIONS.md, "Raffica Write: the objects limit (M4.5a)"). A regression guard and not an aim. Never loosened to make a run pass; a change is a new decisions entry.
    /// </summary>
    public const double ObjectsBudget = 10;

    /// <summary>
    /// The budget of <c>gesture</c> in the table: a FIXED 16 ms (budget 12.8 x 1.25) per pointer move, the plan criterion of milestone 4.5a ("a drag costs at most 16 ms per move at the 95th percentile"), the worst
    /// p95 of the six drag kinds of <c>--measure-gesture</c>, judged as <see cref="TypingBudget"/> is: CPU cost of the move handler, the render pass of the overlay layer and any page draw of the frame; the frame latency
    /// is recorded and not judged. Never loosened to make a run pass.
    /// </summary>
    public const double GestureBudget = 12.8;

    /// <summary>
    /// The budget of <c>fields</c> in the table: a FIXED limit, entered for every platform, the first measurement times 1.25 as the milestone 4.5b plan says (the worst median of the four commands of
    /// <c>--measure-fields</c>, the CPU cost of the command: handler plus render pass plus page draws; the frame latency, the split, the refresh cases and the settle rows are not part of it; the settle has its own metric, <see cref="SettleBudget"/>). The first measurement
    /// on the Windows PC on 2026-11-27 (three launches) had a worst median of 52.79 ms (a table of contents of the levels 1 to 3 inserted), rounded up to a 60 ms budget (the M4.2 rule for time budgets); the limit is 75 ms
    /// (Docs/DECISIONS.md, "Raffica Write: the fields limit (M4.5b)"). A regression guard and not an aim. Never loosened to make a run pass; a change is a new decisions entry.
    /// </summary>
    public const double FieldsBudget = 60;

    /// <summary>
    /// The budget of <c>settle</c> in the table: a FIXED limit of 250 ms (budget 200 x 1.25), entered for every platform, on the UI time of the refresh passes that complete a field change (the owner's call of 2026-11-29,
    /// Docs/DECISIONS.md, "Raffica Write: the settle limit (M4.5b)"; the first measurement, 188.3 ms on the Windows PC, rounded up to the budget). The judged value is the worst <c>fields-settle/&lt;case&gt;-flush-median-ms</c> of <c>--measure-fields</c>; the worst per machine before the limit was
    /// 167 ms (Linux laptop), 188 ms (Windows PC) and 212 ms (Intel Mac), each after a table of contents insert. The time until the layout is complete again is recorded and never judged. A regression guard and not the
    /// 100 ms aim, which no machine meets. Never loosened to make a run pass; a change is a new decisions entry.
    /// </summary>
    public const double SettleBudget = 200;

    /// <summary>
    /// The budgets of the four find metrics in the table: FIXED limits, entered for every platform, the first measurement times 1.25 as the design of milestone 4.5c says (the median of each case of <c>--measure-find</c> on
    /// the Windows PC, three launches, rounded up to the next 10 ms; Docs/DECISIONS.md, "Raffica Write: the find limit (M4.5c)"). <c>find-first</c> and <c>find-next</c> are the measured work from the call to the frame with the marked
    /// hit: handler, turns of the search, render passes of the page view and its overlay, page draws (not layout passes, the find bar's own re-layout and rendering or other dispatcher work); <c>find-replace-all</c> and <c>find-link</c> are the CPU cost of the command (handler, render pass, page draws). Regression guards and not an aim.
    /// Never loosened to make a run pass; a change is a new decisions entry.
    /// </summary>
    public const double FindFirstBudget = 10;

    /// <summary>The budget of <c>find-next</c>, see <see cref="FindFirstBudget"/>.</summary>
    public const double FindNextBudget = 10;

    /// <summary>The budget of <c>find-replace-all</c>, see <see cref="FindFirstBudget"/>.</summary>
    public const double FindReplaceAllBudget = 270;

    /// <summary>The budget of <c>find-link</c>, see <see cref="FindFirstBudget"/>.</summary>
    public const double FindLinkBudget = 10;

    /// <summary>
    /// The budget of <c>review</c> in the table: a FIXED limit, entered for every platform, the first measurement times 1.25 as the milestone 4.6a plan says (the worst median of the six commands of
    /// <c>--measure-review</c> on the Windows PC, three launches, the CPU cost of the command: handler plus render pass plus page draws; the frame latency, the split and the refresh are recorded and never judged;
    /// Docs/DECISIONS.md, "Raffica Write: the review limit (M4.6a)"). The first measurement on the Windows PC was a worst median of 236.48 ms (the switch to Final), rounded up to the budget of 240 ms, so the limit is 300 ms; the 100 ms aim is missed there. A regression guard and not the aim. Never loosened to make a run pass; a change is a new decisions entry.
    /// </summary>
    public const double ReviewBudget = 240;

    /// <summary>
    /// The budget of <c>comments</c> in the table: a FIXED limit, entered for every platform, the first measurement times 1.25 as the milestone 4.6b plan says (the worst median of the five cases of
    /// <c>--measure-comments</c> on the Windows PC, three launches, the CPU cost of the command: handler plus render pass plus page draws; the frame latency, the split and the refresh are recorded and never judged;
    /// Docs/DECISIONS.md, "Raffica Write: the comments limit (M4.6b)"). The first measurement on the Windows PC was a worst median of 10.95 ms (the reply, after the fix that makes a comment-state change a change of the session), rounded up to the next 10 ms (the M4.2 rule for time budgets) as the budget of 20 ms, so the limit is 25 ms; the aim (100 ms for the commands, 150 ms for the opening of the pane) is met with a wide margin, so the limit is a regression guard that sits well under it. Never loosened to make a run pass; a change is a new decisions entry.
    /// </summary>
    public const double CommentsBudget = 20;

    /// <summary>
    /// The budget of <c>spell</c> in the table: a FIXED limit, entered for every platform, the first measurement times 1.25 as the milestone 4.6c plan says (the median over three launches of the cold first pass of the spell check over the paragraphs in view,
    /// from the making of the runner to the moment every paragraph in view has its entry, the dictionary of the document loading inside it, on the Windows PC; the warm pass, the full pass, the loads, the suggestions and the memory are recorded and never judged;
    /// Docs/DECISIONS.md, "Raffica Write: the spelling limit and the size after the dictionaries (M4.6c)"). The first measurement was 79.84 ms (87.88, 79.84 and 64.73 ms), rounded up to the next 10 ms (the M4.2 rule for time budgets) as the budget of 80 ms, so the limit is 100 ms, which is the aim: the aim is met, with a margin of 20 ms over the median. Never loosened to make a run pass; a change is a new decisions entry.
    /// </summary>
    public const double SpellBudget = 80;

    /// <summary>The metrics of the find run and the case each one is the median of.</summary>
    public static readonly (string Key, string Case)[] FindMetrics = [("find-first", "first-hit"), ("find-next", "next-far"), ("find-replace-all", "replace-all"), ("find-link", "link-insert")];

    /// <summary>The value of one find metric: the median over the launches of <c>find/&lt;case&gt;-median</c>. null without such a row.</summary>
    public static double? FindMedian(IReadOnlyList<BudgetsCommand.Row> rows, string name) => MedianOf(rows, "write", "find", name + "-median");

    /// <summary>The message of a check of the Write app when none of the metrics it judges has a limit.</summary>
    public const string NoWriteLimits = "no limits recorded for target write";

    /// <summary>Selftest only: replaces the production table of the Write app; null restores it. Never set outside the selftest.</summary>
    public static Dictionary<string, Dictionary<string, double>>? WriteTableForTests { get; set; }

    /// <summary>The limit table of the Write app in force.</summary>
    public static Dictionary<string, Dictionary<string, double>> WriteTable => WriteTableForTests ?? s_writeBudgets;

    /// <summary>
    /// True when none of the metrics named in <paramref name="only"/> (all when empty) has a limit on the platform, so a check of the Write app
    /// cannot pass. See <see cref="JudgeWrite"/> for what a metric without a limit does next to one that has a limit.
    /// </summary>
    public static bool WriteHasNoLimits(string platform, params string[] only) =>
        !s_writeMetrics.Any(m => (only.Length == 0 || only.Contains(m.Key)) && LimitOf(WriteTable, platform, m.Key) is not null);

    // The metrics of the Sheets app (target sheets), in the order of the table. "csv-1m", "xlsx-1m", "second-csv", "second-xlsx" and the memory are those of the files of 1,000,000 rows.
    private static readonly (string Key, string Label)[] s_sheetsMetrics =
    [
        ("cold", "cold (ms)"),
        ("warm", "warm (ms)"),
        ("csv-1m", "CSV of 1,000,000 rows, first cells (ms)"),
        ("xlsx-1m", "XLSX of 1,000,000 rows, first cells (ms)"),
        ("second", "second file (ms)"),
        ("second-csv", "second file, CSV of 1,000,000 rows (ms)"),
        ("second-xlsx", "second file, XLSX of 1,000,000 rows (ms)"),
        ("scroll-p95", "scroll p95, worse file (ms)"),
        ("scroll-p99", "scroll p99, worse file (ms)"),
        ("jump", "jump, worst of end and home (ms)"),
        ("edit", "entry into a cell, worst file and case (ms)"),
        ("memory-csv", "memory, CSV of 1,000,000 rows (MiB)"),
        ("memory-xlsx", "memory, XLSX of 1,000,000 rows (MiB)"),
        ("size", "size (MiB)"),
        ("zip", "zip (MiB)"),
    ];

    /// <summary>
    /// The budgets of the fixed limits of the Sheets app (limit = budget x 1.25), from the criteria of milestone 5.2: the first cells of a handed-over file of 1,000,000 rows in 100 ms (80), a frame of the scroll run
    /// in 16 ms at the 95th percentile (12.8) and in 25 ms at the 99th (20), and a jump to the last cell or back in 50 ms (40); and from milestone 5.3: an entry into a cell that few formulas read in 16 ms (12.8). They stand for Linux, the machine the milestone names. Never loosened to make a run
    /// pass; a change is a new decisions entry.
    /// </summary>
    public const double SheetsSecondLargeBudget = 80;

    /// <summary>See <see cref="SheetsSecondLargeBudget"/>.</summary>
    public const double SheetsScrollP95Budget = 12.8;

    /// <summary>See <see cref="SheetsSecondLargeBudget"/>.</summary>
    public const double SheetsScrollP99Budget = 20;

    /// <summary>See <see cref="SheetsSecondLargeBudget"/>.</summary>
    public const double SheetsJumpBudget = 40;

    /// <summary>See <see cref="SheetsSecondLargeBudget"/>.</summary>
    public const double SheetsEditBudget = 12.8;

    // THE limit table of the Sheets app (target sheets), the only place for these numbers (Docs/DECISIONS.md, "Raffica Sheets: speed and memory budgets (M5.2c)"). The app rows (cold, warm, csv-1m, xlsx-1m, second,
    // memory, size, zip) are the medians of one run on each machine, all of commit 00ee38b2 (CSVs in Docs/measurements/sheets-app-2026-12-26/): the Linux laptop on mains (measure.yml run 52016211147), the Intel Mac
    // (run 52016215016) and the Windows PC, measured by hand. They are rounded up by the PDF rule (time to 10 ms, memory to 5 MiB, size to 1 MiB) and the limit is budget x 1.25. Memory is private bytes on Windows and
    // the working set elsewhere. The time and memory rows of macos bind the Intel Mac only; its size and zip, those of osx-x64, bind osx-arm64 too. The six fixed limits stand for Linux only. A miss is a finding for
    // the owner, never a loosened number; a change is a new decisions entry.
    private static readonly Dictionary<string, Dictionary<string, double>> s_sheetsBudgets = new()
    {
        ["windows"] = new() { ["cold"] = 240, ["warm"] = 240, ["csv-1m"] = 310, ["xlsx-1m"] = 280, ["second"] = 40, ["memory-csv"] = 265, ["memory-xlsx"] = 460, ["size"] = 54, ["zip"] = 23 },
        ["linux"] = new()
        {
            ["cold"] = 290, ["warm"] = 280, ["csv-1m"] = 320, ["xlsx-1m"] = 290, ["second"] = 30, ["memory-csv"] = 375, ["memory-xlsx"] = 565, ["size"] = 52, ["zip"] = 23,
            ["second-csv"] = SheetsSecondLargeBudget, ["second-xlsx"] = SheetsSecondLargeBudget, ["scroll-p95"] = SheetsScrollP95Budget, ["scroll-p99"] = SheetsScrollP99Budget, ["jump"] = SheetsJumpBudget, ["edit"] = SheetsEditBudget,
        },
        ["macos"] = new() { ["cold"] = 770, ["warm"] = 770, ["csv-1m"] = 880, ["xlsx-1m"] = 820, ["second"] = 60, ["memory-csv"] = 340, ["memory-xlsx"] = 530, ["size"] = 53, ["zip"] = 24 },
    };

    /// <summary>The message of a check of the Sheets app when none of the metrics it judges has a limit.</summary>
    public const string NoSheetsLimits = "no limits recorded for target sheets";

    /// <summary>Selftest only: replaces the production table of the Sheets app; null restores it. Never set outside the selftest.</summary>
    public static Dictionary<string, Dictionary<string, double>>? SheetsTableForTests { get; set; }

    /// <summary>The limit table of the Sheets app in force.</summary>
    public static Dictionary<string, Dictionary<string, double>> SheetsTable => SheetsTableForTests ?? s_sheetsBudgets;

    /// <summary>True when none of the metrics named in <paramref name="only"/> (all when empty) has a limit on the platform, so a check of the Sheets app cannot pass.</summary>
    public static bool SheetsHasNoLimits(string platform, params string[] only) =>
        !s_sheetsMetrics.Any(m => (only.Length == 0 || only.Contains(m.Key)) && LimitOf(SheetsTable, platform, m.Key) is not null);

    /// <summary>
    /// The verdicts of the Sheets app against <see cref="SheetsTable"/>, by the rule of <see cref="JudgeWrite"/>: once a platform has one app limit (any metric but the fixed ones), every app metric without a limit is
    /// <c>unrecorded</c> and fails the check; before that the app metrics are <c>not judged</c>. A fixed limit that a platform does not have is always <c>not judged</c> there.
    /// </summary>
    public static List<Result> JudgeSheets(string platform, IReadOnlyDictionary<string, double?> measured, params string[] only)
    {
        var hasAppRow = s_sheetsMetrics.Any(m => !IsFixed(m.Key) && LimitOf(SheetsTable, platform, m.Key) is not null);
        return [.. Judge(SheetsTable, s_sheetsMetrics, platform, measured, only, indicativeOnMac: false)
            .Select(r => r.Verdict == "unrecorded" && (IsFixed(r.Key) || !hasAppRow) ? r with { Verdict = "not judged" } : r)];

        static bool IsFixed(string key) => key is "second-csv" or "second-xlsx" or "scroll-p95" or "scroll-p99" or "jump" or "edit";
    }

    /// <summary>
    /// The medians of the rows of the Sheets app (mode <c>sheets</c>), then their verdicts. A scroll figure is the worse of the two files, the jump the worst of the medians of end and home of both, the edit the worst of the medians of first and few of both workbooks; a figure with one
    /// of its parts missing is missing, so that half a run never passes.
    /// </summary>
    public static List<Result> EvaluateSheets(string platform, IReadOnlyList<BudgetsCommand.Row> rows)
    {
        double? Median(string @case, string? run = null) => MedianOf(rows, "sheets", @case, run);
        static double? Worst(params double?[] parts) => parts.All(p => p is not null) ? parts.Max() : null;

        var measured = new Dictionary<string, double?>
        {
            ["cold"] = Median("cold"),
            ["warm"] = Median("warm"),
            ["csv-1m"] = Median("csv-1m"),
            ["xlsx-1m"] = Median("xlsx-1m"),
            ["second"] = Median("second"),
            ["second-csv"] = Median("second-csv-1m"),
            ["second-xlsx"] = Median("second-xlsx-1m"),
            ["scroll-p95"] = Worst(Median("scroll-csv", "p95"), Median("scroll-xlsx", "p95")),
            ["scroll-p99"] = Worst(Median("scroll-csv", "p99"), Median("scroll-xlsx", "p99")),
            ["jump"] = Worst(Median("jump-csv", "end"), Median("jump-csv", "home"), Median("jump-xlsx", "end"), Median("jump-xlsx", "home")),
            ["edit"] = Worst(Median("edit-1m", "first"), Median("edit-1m", "few"), Median("edit-50k", "first"), Median("edit-50k", "few")),
            ["memory-csv"] = Median("memory-csv"),
            ["memory-xlsx"] = Median("memory-xlsx"),
            ["size"] = Median("size", "total"),
            ["zip"] = Median("size", "zip"),
        };
        return JudgeSheets(platform, measured);
    }

    /// <summary>Selftest only: replaces the production table of the PDF app; null restores it. Never set outside the selftest.</summary>
    public static Dictionary<string, Dictionary<string, double>>? PdfTableForTests { get; set; }

    /// <summary>The limit table of the PDF app in force.</summary>
    public static Dictionary<string, Dictionary<string, double>> PdfTable => PdfTableForTests ?? s_pdfBudgets;

    /// <summary>True when a platform of the PDF app (macOS included) has no limit at all, so a check cannot pass.</summary>
    public static bool PdfHasNoLimits(string platform) =>
        !PdfTable.TryGetValue(platform, out var table) || table.Count == 0;

    /// <summary>The limit (budget x 1.25) of a metric on a platform; null where there is none (macOS).</summary>
    public static double? LimitOf(string platform, string key) => LimitOf(s_budgets, platform, key);

    /// <summary>The limit of a metric in the given table; null where there is none.</summary>
    public static double? LimitOf(Dictionary<string, Dictionary<string, double>> budgets, string platform, string key) =>
        budgets.TryGetValue(platform, out var table) && table.TryGetValue(key, out var budget) ? Stats.Limit(budget) : null;

    /// <summary>The platform of a runtime identifier (<c>win-x64</c>, <c>linux-x64</c>, <c>osx-*</c>); null if unknown.</summary>
    public static string? PlatformOfRid(string rid) =>
        rid.StartsWith("win-", StringComparison.Ordinal) ? "windows"
        : rid.StartsWith("linux-", StringComparison.Ordinal) ? "linux"
        : rid.StartsWith("osx-", StringComparison.Ordinal) ? "macos"
        : null;

    /// <summary>
    /// Verdicts for the measured values (<paramref name="only"/> restricts the metrics): <c>ok</c> (at or below the limit), <c>over</c>,
    /// <c>missing</c> (a required value is not there) or <c>indicative</c> (the gallery on macOS has no limits).
    /// </summary>
    public static List<Result> Judge(string platform, IReadOnlyDictionary<string, double?> measured, params string[] only) =>
        Judge(s_budgets, s_metrics, platform, measured, only, indicativeOnMac: true);

    /// <summary>
    /// The verdicts of the PDF app against <see cref="PdfTable"/>; a platform without a limit for a metric (macOS included) is <c>unrecorded</c>.
    /// <c>app</c> and <c>dmg</c> exist for macOS only and are judged only when named in <paramref name="only"/>.
    /// </summary>
    public static List<Result> JudgePdf(string platform, IReadOnlyDictionary<string, double?> measured, params string[] only) =>
        Judge(PdfTable, [.. s_pdfMetrics.Where(m => m.Key is not ("app" or "dmg") || (platform == "macos" && only.Contains(m.Key)))], platform, measured, only, indicativeOnMac: false);

    /// <summary>
    /// The verdicts of the Write app against <see cref="WriteTable"/>. The rule: as soon as a platform has at least ONE app row (any metric but
    /// <c>engine</c>), every app metric without a limit is <c>unrecorded</c> and fails the check (exit 1), as for the PDF target, so a half-filled table
    /// never goes green. While the platform has no app row at all (the state before the owner's runs are recorded) the app metrics are <c>not judged</c>
    /// and never fail; <c>engine</c> without a limit on a platform is always <c>not judged</c> (its fixed limit exists for linux only). When none of the
    /// requested metrics has a limit the caller exits 2 (<see cref="WriteHasNoLimits"/>).
    /// </summary>
    public static List<Result> JudgeWrite(string platform, IReadOnlyDictionary<string, double?> measured, params string[] only)
    {
        // "engine", "typing", "format", "structure", "sections", "objects", "gesture", "fields", "settle" and the four find metrics are fixed limits (the engine for Linux, the others for every platform), not the owner's 4.2 budgets: none makes a platform one with an app row.
        // "sections" is a fixed regression guard of 600 ms since 2026-11-24 ("Raffica Write: the sections limit (M4.4b)"); a table without it (the selftest's) leaves it "not judged" and never "unrecorded".
        var hasAppRow = s_writeMetrics.Any(m => !IsFixed(m.Key) && LimitOf(WriteTable, platform, m.Key) is not null);
        // "app" and "dmg" exist for macOS only and are judged only when named, as for the PDF app.
        return [.. Judge(WriteTable, [.. s_writeMetrics.Where(x => x.Key is not ("app" or "dmg") || (platform == "macos" && only.Contains(x.Key)))], platform, measured, only, indicativeOnMac: false)
            .Select(r => r.Verdict == "unrecorded" && (IsFixed(r.Key) || !hasAppRow) ? r with { Verdict = "not judged" } : r)];

        static bool IsFixed(string key) => key is "engine" or "typing" or "format" or "structure" or "sections" or "objects" or "gesture" or "fields" or "settle" or "review" or "comments" or "spell" || FindMetrics.Any(m => m.Key == key);
    }

    private static List<Result> Judge(Dictionary<string, Dictionary<string, double>> budgets, (string Key, string Label)[] metrics, string platform, IReadOnlyDictionary<string, double?> measured, string[] only, bool indicativeOnMac)
    {
        var results = new List<Result>();
        foreach (var (key, label) in metrics.Where(m => only.Length == 0 || only.Contains(m.Key)))
        {
            var value = measured.GetValueOrDefault(key);
            var limit = LimitOf(budgets, platform, key);
            double? budget = limit / Stats.Tolerance;

            // A binding platform whose limit is not recorded must not pass silently; only the gallery on macOS is indicative.
            var verdict = limit is null ? (indicativeOnMac && platform == "macos" ? "indicative" : "unrecorded") : value is null ? "missing" : value > limit ? "over" : "ok";
            results.Add(new Result(key, label, value, budget, limit, verdict));
        }

        return results;
    }

    /// <summary>The medians of the gallery rows (mode <c>gallery</c>), then their verdicts.</summary>
    public static List<Result> Evaluate(string platform, IReadOnlyList<BudgetsCommand.Row> rows)
    {
        double? Median(string @case, string? run) => MedianOf(rows, "gallery", @case, run);

        var measured = new Dictionary<string, double?>
        {
            ["cold"] = Median("cold", null),
            ["warm"] = Median("warm", null),
            ["input"] = Median("input", "median"),
            ["memory"] = Median("memory", null),
            ["size"] = Median("size", "total"),
            ["zip"] = Median("size", "zip"),
        };
        return Judge(platform, measured);
    }

    /// <summary>The medians of the rows of the PDF app (mode <c>pdf</c>; scroll: the p99 of each run), then their verdicts.</summary>
    public static List<Result> EvaluatePdf(string platform, IReadOnlyList<BudgetsCommand.Row> rows)
    {
        double? Median(string @case, string? run) => MedianOf(rows, "pdf", @case, run);

        var measured = new Dictionary<string, double?>
        {
            ["cold"] = Median("cold", null),
            ["warm"] = Median("warm", null),
            ["thousand"] = Median("thousand", null),
            ["second"] = Median("second", null),
            ["scroll"] = Median("scroll", "p99"),
            ["memory"] = Median("memory", null),
            ["size"] = Median("size", "total"),
            ["zip"] = Median("size", "zip"),
        };

        // The bundle and the image are judged only when the rows are there (the CSV of a size run with --app and --dmg).
        List<string> only = [.. s_pdfMetrics.Select(m => m.Key).Where(k => k is not ("app" or "dmg"))];
        foreach (var key in new[] { "app", "dmg" })
        {
            if (Median("size", key) is { } bytes)
            {
                measured[key] = bytes;
                only.Add(key);
            }
        }

        return JudgePdf(platform, measured, [.. only]);
    }

    /// <summary>The medians of the rows of the Write app (mode <c>write</c>; scroll: the p99 of each run; engine: the benchmark's median), then their verdicts.</summary>
    public static List<Result> EvaluateWrite(string platform, IReadOnlyList<BudgetsCommand.Row> rows)
    {
        double? Median(string @case, string? run) => MedianOf(rows, "write", @case, run);

        var measured = new Dictionary<string, double?>
        {
            ["cold"] = Median("cold", null),
            ["warm"] = Median("warm", null),
            ["thesis"] = Median("thesis", null),
            ["second"] = Median("second", null),
            ["scroll"] = Median("scroll", "p99"),
            ["memory"] = Median("memory", null),
            ["size"] = Median("size", "total"),
            ["zip"] = Median("size", "zip"),
            ["engine"] = Median("engine", null),
            ["typing"] = WorstTypingP95(rows),
            ["format"] = WorstFormatP95(rows),
            ["structure"] = WorstMoveMedian(rows),
            ["sections"] = WorstSectionsMedian(rows),
            ["objects"] = WorstObjectsMedian(rows),
            ["gesture"] = WorstGestureP95(rows),
            ["fields"] = WorstFieldsMedian(rows),
            ["settle"] = WorstSettleFlushMedian(rows),
            ["review"] = WorstReviewMedian(rows),
            ["comments"] = WorstCommentsMedian(rows),
            ["spell"] = SpellFirstPassMedian(rows),
        };
        foreach (var (key, name) in FindMetrics)
        {
            measured[key] = FindMedian(rows, name);
        }

        // As for the PDF app, the bundle and the image are judged only when their rows are there.
        List<string> only = [.. s_writeMetrics.Select(m => m.Key).Where(k => k is not ("app" or "dmg"))];
        foreach (var key in new[] { "app", "dmg" })
        {
            if (Median("size", key) is { } bytes)
            {
                measured[key] = bytes;
                only.Add(key);
            }
        }

        return JudgeWrite(platform, measured, [.. only]);
    }

    /// <summary>
    /// The value of the metric <c>typing</c>: the worst case. Every row <c>typing/&lt;case&gt;-&lt;view&gt;-p95</c> is the 95th percentile of one case in one view (the rows of several launches
    /// are reduced to their median per case first), and the metric is the largest of them. The 95th percentile of a case is never below its median, so a limit on this value holds the median
    /// and the 95th percentile of EVERY case (the spec criterion) with one number; the median rows are in the CSV for the record. null without any such row.
    /// </summary>
    public static double? WorstTypingP95(IReadOnlyList<BudgetsCommand.Row> rows)
    {
        var perCase = rows
            .Where(r => r.Mode == "write" && r.Case is "typing" or "typing-snapshot" && r.Run.EndsWith("-p95", StringComparison.Ordinal))
            .GroupBy(r => r.Case + "/" + r.Run, StringComparer.Ordinal)
            .Select(g => Stats.Median([.. g.Select(r => r.Value)]))
            .ToList();
        return perCase.Count == 0 ? null : perCase.Max();
    }

    /// <summary>
    /// The value of the metric <c>format</c>: the worst case of the format run, reduced as <see cref="WorstTypingP95"/> is (rows <c>format/&lt;kind&gt;/&lt;place&gt;-&lt;view&gt;-p95</c>, the median over the launches per
    /// row, then the largest). null without any such row.
    /// </summary>
    public static double? WorstFormatP95(IReadOnlyList<BudgetsCommand.Row> rows)
    {
        var perCase = rows
            .Where(r => r.Mode == "write" && r.Case == "format" && r.Run.EndsWith("-p95", StringComparison.Ordinal))
            .GroupBy(r => r.Run, StringComparer.Ordinal)
            .Select(g => Stats.Median([.. g.Select(r => r.Value)]))
            .ToList();
        return perCase.Count == 0 ? null : perCase.Max();
    }

    /// <summary>
    /// The value of the metric <c>structure</c>: the worst median of the three chapter-move rows (<c>structure/move-*-median</c>, the median over the launches per row, then the largest). The value is CPU cost (the key handler plus the render pass plus the page draws, the typing definition, frame latency not included); the limit is the aim of 100 ms
    /// (<see cref="StructureBudget"/>); the frame latency that the rows also record as <c>structure-split</c> frame-median-ms is not judged, and the far-caret row is never part of the metric. null without such a row.
    /// </summary>
    public static double? WorstMoveMedian(IReadOnlyList<BudgetsCommand.Row> rows)
    {
        var perCase = rows
            .Where(r => r.Mode == "write" && r.Case == "structure" && r.Run.StartsWith("move-", StringComparison.Ordinal) && !r.Run.Contains("far-caret", StringComparison.Ordinal) && r.Run.EndsWith("-median", StringComparison.Ordinal))
            .GroupBy(r => r.Run, StringComparer.Ordinal)
            .Select(g => Stats.Median([.. g.Select(r => r.Value)]))
            .ToList();
        return perCase.Count == 0 ? null : perCase.Max();
    }

    /// <summary>
    /// The value of the metric <c>sections</c>: the worst median of the six section commands (<c>sections/&lt;case&gt;-median</c>, the median over the launches per row, then the largest). The value is CPU cost (the key handler plus the
    /// render pass plus the page draws, the typing definition; the frame latency and the full layout are not included). The limit is a fixed 600 ms (<see cref="SectionsBudget"/>, a regression guard; the aim is 100 ms).
    /// null without such a row.
    /// </summary>
    public static double? WorstSectionsMedian(IReadOnlyList<BudgetsCommand.Row> rows)
    {
        var perCase = rows
            .Where(r => r.Mode == "write" && r.Case == "sections" && r.Run.EndsWith("-median", StringComparison.Ordinal))
            .GroupBy(r => r.Run, StringComparer.Ordinal)
            .Select(g => Stats.Median([.. g.Select(r => r.Value)]))
            .ToList();
        return perCase.Count == 0 ? null : perCase.Max();
    }

    /// <summary>
    /// The value of the metric <c>review</c>: the worst median of the six Review commands (<c>review/&lt;case&gt;-median</c>, the median over the launches per row, then the largest). The value is CPU cost (the key
    /// handler plus the render pass plus the page draws, the typing definition; the frame latency is not included). The limit is fixed (<see cref="ReviewBudget"/>). null without such a row.
    /// </summary>
    public static double? WorstReviewMedian(IReadOnlyList<BudgetsCommand.Row> rows)
    {
        var perCase = rows
            .Where(r => r.Mode == "write" && r.Case == "review" && r.Run.EndsWith("-median", StringComparison.Ordinal))
            .GroupBy(r => r.Run, StringComparer.Ordinal)
            .Select(g => Stats.Median([.. g.Select(r => r.Value)]))
            .ToList();
        return perCase.Count == 0 ? null : perCase.Max();
    }

    /// <summary>
    /// The value of the metric <c>comments</c>: the worst median of the five comment cases (<c>comments/&lt;case&gt;-median</c>, the median over the launches per row, then the largest). The value is CPU cost (the key
    /// handler plus the render pass plus the page draws, the typing definition; the frame latency is not included). The limit is fixed (<see cref="CommentsBudget"/>). null without such a row.
    /// </summary>
    public static double? WorstCommentsMedian(IReadOnlyList<BudgetsCommand.Row> rows)
    {
        var perCase = rows
            .Where(r => r.Mode == "write" && r.Case == "comments" && r.Run.EndsWith("-median", StringComparison.Ordinal))
            .GroupBy(r => r.Run, StringComparer.Ordinal)
            .Select(g => Stats.Median([.. g.Select(r => r.Value)]))
            .ToList();
        return perCase.Count == 0 ? null : perCase.Max();
    }

    /// <summary>
    /// The value of the metric <c>spell</c>: the median over the launches of <c>spell/first-pass-median</c>, the cold first pass of a launch (the time from the making of the runner to the moment the paragraphs in view are checked, the
    /// dictionary of the document loading inside it). The limit is fixed (<see cref="SpellBudget"/>). null without such a row.
    /// </summary>
    public static double? SpellFirstPassMedian(IReadOnlyList<BudgetsCommand.Row> rows)
    {
        var values = rows.Where(r => r.Mode == "write" && r.Case == "spell" && r.Run == "first-pass-median").Select(r => r.Value).ToList();
        return values.Count == 0 ? null : Stats.Median(values);
    }

    /// <summary>
    /// The value of the metric <c>objects</c>: the worst median of the ten commands (<c>objects/&lt;case&gt;-median</c>, the median over the launches per row, then the largest). The value is CPU cost (the key
    /// handler plus the render pass plus the page draws, the typing definition; the frame latency is not included). The limit is fixed (<see cref="ObjectsBudget"/>). null without such a row.
    /// </summary>
    public static double? WorstObjectsMedian(IReadOnlyList<BudgetsCommand.Row> rows)
    {
        var perCase = rows
            .Where(r => r.Mode == "write" && r.Case == "objects" && r.Run.EndsWith("-median", StringComparison.Ordinal))
            .GroupBy(r => r.Run, StringComparer.Ordinal)
            .Select(g => Stats.Median([.. g.Select(r => r.Value)]))
            .ToList();
        return perCase.Count == 0 ? null : perCase.Max();
    }

    /// <summary>
    /// The value of the metric <c>fields</c>: the worst median of the four field commands (<c>fields/&lt;command&gt;-median</c> of <see cref="WriteRun.FieldsCommandNames"/>, the median over the launches per row, then the
    /// largest). The value is CPU cost (the key handler plus the render pass plus the page draws, the typing definition; the frame latency is not included). The refresh cases of the same run are never part of it. null
    /// without such a row.
    /// </summary>
    public static double? WorstFieldsMedian(IReadOnlyList<BudgetsCommand.Row> rows)
    {
        var perCase = rows
            .Where(r => r.Mode == "write" && r.Case == "fields" && WriteRun.FieldsCommandNames.Any(c => r.Run == c + "-median"))
            .GroupBy(r => r.Run, StringComparer.Ordinal)
            .Select(g => Stats.Median([.. g.Select(r => r.Value)]))
            .ToList();
        return perCase.Count == 0 ? null : perCase.Max();
    }

    /// <summary>
    /// The value of the metric <c>settle</c>: the worst UI time of the refresh passes that complete a field change (<c>fields-settle/&lt;case&gt;-flush-median-ms</c> of the fields run, the median over the launches per
    /// row, then the largest over all cases). The time until the layout is complete and the maxima are never part of it. null without such a row.
    /// </summary>
    public static double? WorstSettleFlushMedian(IReadOnlyList<BudgetsCommand.Row> rows)
    {
        var perCase = rows
            .Where(r => r.Mode == "write" && r.Case == "fields-settle" && WriteRun.FieldsNames.Any(c => r.Run == c + "-flush-median-ms"))
            .GroupBy(r => r.Run, StringComparer.Ordinal)
            .Select(g => Stats.Median([.. g.Select(r => r.Value)]))
            .ToList();
        return perCase.Count == 0 ? null : perCase.Max();
    }

    /// <summary>
    /// The value of the metric <c>gesture</c>: the worst 95th percentile of the six drag kinds (<c>gesture/&lt;kind&gt;-p95</c>, the median over the launches per row, then the largest). The 95th percentile of a
    /// kind is never below its median, so the limit holds both. null without such a row.
    /// </summary>
    public static double? WorstGestureP95(IReadOnlyList<BudgetsCommand.Row> rows)
    {
        var perCase = rows
            .Where(r => r.Mode == "write" && r.Case == "gesture" && r.Run.EndsWith("-p95", StringComparison.Ordinal))
            .GroupBy(r => r.Run, StringComparer.Ordinal)
            .Select(g => Stats.Median([.. g.Select(r => r.Value)]))
            .ToList();
        return perCase.Count == 0 ? null : perCase.Max();
    }

    private static double? MedianOf(IReadOnlyList<BudgetsCommand.Row> rows, string mode, string @case, string? run)
    {
        var values = rows
            .Where(r => r.Mode == mode && r.Case == @case && (run is null ? double.TryParse(r.Run, NumberStyles.Integer, CultureInfo.InvariantCulture, out _) : r.Run == run))
            .Select(r => r.Unit == "bytes" ? r.Value / Stats.MiB : r.Value)
            .ToList();
        return values.Count == 0 ? null : Stats.Median(values);
    }

    /// <summary>1 when any value is over its limit, a required value is missing or a limit is not recorded, else 0.</summary>
    public static int ExitCode(IReadOnlyList<Result> results) => results.Any(r => r.Verdict is "over" or "missing" or "unrecorded") ? 1 : 0;

    /// <summary>The Markdown table: case, measured, budget, limit, verdict.</summary>
    public static string Render(IReadOnlyList<Result> results)
    {
        static string N(double? v) => v is { } x ? x.ToString("0.0#", CultureInfo.InvariantCulture) : "–";
        var text = new StringBuilder("| Case | Measured | Budget | Limit | Verdict |\n|---|---|---|---|---|\n");
        foreach (var r in results)
        {
            text.Append(CultureInfo.InvariantCulture, $"| {r.Label} | {N(r.Measured)} | {N(r.Budget)} | {N(r.Limit)} | {r.Verdict} |\n");
        }

        return text.ToString();
    }

    public static int Execute(Options o)
    {
        if (o.Require("--platform", "--in") is { } missing)
        {
            Console.Error.WriteLine($"{missing} is required.");
            return 2;
        }

        var platform = o.Get("--platform")!;
        if (!s_budgets.ContainsKey(platform))
        {
            Console.Error.WriteLine("--platform must be windows, linux or macos.");
            return 2;
        }

        var target = o.Get("--target") ?? "gallery";
        if (target is not ("gallery" or "pdf" or "write" or "sheets"))
        {
            Console.Error.WriteLine("--target must be gallery, pdf, write or sheets.");
            return 2;
        }

        var rows = new List<BudgetsCommand.Row>();
        var warnings = new List<string>();
        var problems = new List<string>();
        foreach (var pattern in o.GetAll("--in"))
        {
            List<string> paths;
            try
            {
                paths = BudgetsCommand.Expand(pattern).ToList();
            }
            catch (DirectoryNotFoundException)
            {
                paths = [];
            }

            if (paths.Count == 0 || paths.Any(p => !File.Exists(p)))
            {
                problems.Add($"no CSV found for \"{pattern}\"");
            }

            foreach (var path in paths.Where(File.Exists))
            {
                if (File.Exists(RunCommand.WarningPath(path)))
                {
                    warnings.Add($"{Path.GetFileName(path)}: {File.ReadAllText(RunCommand.WarningPath(path)).Trim()}");
                }

                foreach (var line in File.ReadLines(path).Skip(1).Where(l => l.Length > 0))
                {
                    var p = line.Split(',');
                    if (p.Length != 6 || !double.TryParse(p[4], NumberStyles.Float, CultureInfo.InvariantCulture, out var value) || !double.IsFinite(value))
                    {
                        problems.Add($"unreadable CSV row in {path}: {line}");
                        continue;
                    }

                    rows.Add(new BudgetsCommand.Row(p[0], p[1], p[2], p[3], value, p[5]));
                }
            }
        }

        var pdf = target == "pdf";
        var write = target == "write";
        var sheets = target == "sheets";
        var results = sheets ? EvaluateSheets(platform, rows) : write ? EvaluateWrite(platform, rows) : pdf ? EvaluatePdf(platform, rows) : Evaluate(platform, rows);
        var text = new StringBuilder(sheets ? $"## Sheets app measurement ({platform})\n\n" : write ? $"## Write app measurement ({platform})\n\n" : pdf ? $"## PDF app measurement ({platform})\n\n" : $"## Frame measurement ({platform})\n\n");
        if (platform == "macos" && !pdf && !write && !sheets)
        {
            text.AppendLine("macOS has no limits; the values are indicative only.").AppendLine();
        }

        var noLimits = (pdf && PdfHasNoLimits(platform)) || (write && WriteHasNoLimits(platform)) || (sheets && SheetsHasNoLimits(platform));
        if (noLimits)
        {
            text.AppendLine(sheets
                ? $"> **{NoSheetsLimits}:** the medians below are the input for the budgets of milestone 5.2.3; they are not checked against anything yet."
                : write
                ? $"> **{NoWriteLimits}:** the medians below are the input for the budgets of milestone 4.2; they are not checked against anything yet."
                : $"> **{NoPdfLimits}:** the medians below are the input for the budgets of milestone 2.1; they are not checked against anything yet.").AppendLine();
        }
        else if (write && results.Any(r => r.Verdict == "not judged"))
        {
            text.AppendLine("> A metric marked \"not judged\" has no recorded limit (the engine limit exists for Linux only; the app limits of every platform are recorded since 2026-11-21, the typing and format limits of 16 ms, the structure limit of 100 ms and the sections limit of 600 ms are fixed and no app limits in this sense); it does not fail the check. Once a platform has one app limit, every app metric without a limit is \"unrecorded\" and fails it.").AppendLine();
        }

        else if (sheets && results.Any(r => r.Verdict == "not judged"))
        {
            text.AppendLine("> A metric marked \"not judged\" has no recorded limit (the fixed limits of the large-file hand-over, the scroll frames, the jump and the entry into a cell exist for Linux only); it does not fail the check. Once a platform has one app limit, every app metric without a limit is \"unrecorded\" and fails it.").AppendLine();
        }

        text.Append(Render(results));
        foreach (var w in warnings)
        {
            text.AppendLine().AppendLine($"> **Invalid measurement:** {w}");
        }

        foreach (var problem in problems)
        {
            text.AppendLine().AppendLine($"> **Problem:** {problem}");
        }

        Console.Write(text.ToString());
        if (o.Get("--summary") is { } summary)
        {
            File.AppendAllText(Path.GetFullPath(summary), text.ToString(), new UTF8Encoding(false));
        }

        if (noLimits)
        {
            // Nothing to check against: never a pass. The medians above are still printed and written to the summary.
            Console.Error.WriteLine(sheets ? NoSheetsLimits : write ? NoWriteLimits : NoPdfLimits);
            return 2;
        }

        // A missing or unreadable CSV fails the check on every platform that has limits.
        var failed = ExitCode(results) == 1 || ((platform != "macos" || pdf || write || sheets) && problems.Count > 0);
        Console.WriteLine(failed ? "check: FAILED (a value is over its limit, a limit is not recorded or a CSV is missing)" : "check: ok");
        return failed ? 1 : 0;
    }
}

static class SelfTest
{
    private static int s_checks;
    private static int s_failures;

    public static int Run()
    {
        Expect("median odd", Stats.Median([5, 1, 3]), 3);
        Expect("median even", Stats.Median([4, 1, 3, 2]), 2.5);
        Expect("p99 of 1..100", Stats.NearestRankP99(Enumerable.Range(1, 100).Select(i => (double)i).ToArray()), 99);
        Expect("budget ms rounds up to 10", Stats.BudgetMs(201.3), 210);
        Expect("budget ms exact", Stats.BudgetMs(200.0), 200);
        Expect("budget memory", Stats.BudgetBytesMemory(52.1 * Stats.MiB), 55 * Stats.MiB);
        Expect("budget size", Stats.BudgetBytesSize(30.2 * Stats.MiB), 31 * Stats.MiB);
        Expect("limit", Stats.Limit(210), 262.5);

        var saved = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
            Expect("csv under de-DE", Lines.Csv("pc", "frame", "warm", "1", 201.3, "ms"), "pc,frame,warm,1,201.3,ms");
        }
        finally
        {
            CultureInfo.CurrentCulture = saved;
        }

        Expect("parse input line", Lines.TryParseInput("input median-ms=12.50 p99-ms=30.25 max-ms=41.00", out var med, out var p99, out var max) ? string.Create(CultureInfo.InvariantCulture, $"{med}|{p99}|{max}") : "-", "12.5|30.25|41");
        Expect("parse input line without values", Lines.TryParseInput("input median-ms=x", out _, out _, out _), false);
        Expect("parse other line as input", Lines.TryParseInput("first-frame", out _, out _, out _), false);
        Expect("parse memory line", Lines.TryParseMemory("memory-bytes 77565952", out var bytes) ? bytes : -1, 77565952);
        Expect("parse memory line without value", Lines.TryParseMemory("memory-bytes ", out _), false);

        var hang = FakeProbe.Create("hang");
        Runner.Timeout = TimeSpan.FromSeconds(2);
        var watch = Stopwatch.StartNew();
        var (output, lineMs, error) = Runner.RunOnce(hang, []);
        Expect("a probe that never prints first-frame fails the run", output is null && lineMs is null && error is not null, true);
        Expect("it is killed after the timeout", watch.Elapsed < TimeSpan.FromSeconds(20), true);

        var csvPath = Path.Combine(Path.GetTempPath(), "shell-probe-selftest", "hang.csv");
        var exit = RunCommand.Execute(Options.Parse(["--exe", hang, "--mode", "frame", "--case", "warm", "--out", csvPath, "--machine", "selftest"], out _)!);
        Expect("the run command exits with 1 for a failed run", exit, 1);
        Runner.Timeout = TimeSpan.FromSeconds(45);

        Expect("label defaults to the case", RunCommand.Label(Options.Parse(["--case", "cold"], out _)!), "cold");
        Expect("label overrides the case name in the CSV", RunCommand.Label(Options.Parse(["--case", "cold", "--label", "cold-reboot"], out _)!), "cold-reboot");

        Expect("runs default", RunCommand.RunCount(Options.Parse(["--case", "cold"], out _)!, 10), 10);
        Expect("--runs 1 for the cold run after a reboot", RunCommand.RunCount(Options.Parse(["--runs", "1"], out _)!, 10), 1);
        Expect("warning sidecar sits next to the csv", RunCommand.WarningPath("out/cold.csv"), "out/cold.csv.warning.txt");
        Expect("budgets carry the warning of an invalid machine", BudgetsCommand.Render([new("pc", "frame", "cold", "1", 200, "ms")], ["cold-frame.csv: Warning: slow"]).Contains("cold-frame.csv: Warning: slow", StringComparison.Ordinal), true);

        var sizeFolder = Path.Combine(Path.GetTempPath(), "shell-probe-selftest", "size");
        var fontFolder = sizeFolder + "-fonts";
        Directory.CreateDirectory(sizeFolder);
        Directory.CreateDirectory(fontFolder);
        File.WriteAllBytes(Path.Combine(sizeFolder, "ShellProbe.exe"), new byte[100]);
        File.WriteAllBytes(Path.Combine(sizeFolder, "ShellProbe.pdb"), new byte[50]);
        File.WriteAllBytes(Path.Combine(sizeFolder, "lib.dll"), new byte[30]);
        File.WriteAllBytes(Path.Combine(sizeFolder, "lib.pdb"), new byte[20]);
        Directory.CreateDirectory(Path.Combine(sizeFolder, "ShellProbe.dSYM", "Contents"));
        File.WriteAllBytes(Path.Combine(sizeFolder, "ShellProbe.dSYM", "Contents", "dwarf"), new byte[40]);
        File.WriteAllBytes(Path.Combine(fontFolder, "a.ttf"), new byte[7]);
        var (total, _, fontBytes, native) = SizeCommand.Measure(sizeFolder, fontFolder);
        Expect("size: debug symbols are not shipped", total, 130);
        Expect("size: native is everything but the main executable", native, 30);
        Expect("size: fonts", fontBytes, 7);

        var rows = new List<BudgetsCommand.Row>
        {
            new("pc", "empty", "cold", "1", 170, "ms"), new("pc", "empty", "cold", "2", 190, "ms"),
            new("pc", "frame", "cold", "1", 201.3, "ms"),
            new("pc", "empty", "memory", "1", 40 * Stats.MiB, "bytes"), new("pc", "frame", "memory", "1", 52.1 * Stats.MiB, "bytes"),
            new("pc", "frame", "size", "total", 30.2 * Stats.MiB, "bytes"),
            new("pc", "frame", "input", "median", 18.5, "ms"), new("pc", "frame", "input", "p99", 30, "ms"),
            new("mac", "frame", "warm", "1", 400, "ms"),
        };
        var markdown = BudgetsCommand.Render(rows);
        Expect("budgets: time row", markdown.Contains("| cold (ms) | 180.0 | 201.3 | 21.3 | 210.0 | 262.5 |", StringComparison.Ordinal), true);
        Expect("budgets: memory row", markdown.Contains("| memory (MiB) | 40.0 | 52.1 | 12.1 | 55.0 | 68.75 |", StringComparison.Ordinal), true);
        Expect("budgets: size row", markdown.Contains("| size total (MiB) | – | 30.2 | – | 31.0 | 38.75 |", StringComparison.Ordinal), true);
        Expect("budgets: input row", markdown.Contains("| input median (ms) | – | 18.5 | – | 20.0 | 25.0 |", StringComparison.Ordinal), true);
        Expect("budgets: one section per machine", markdown.Contains("## pc", StringComparison.Ordinal) && markdown.Contains("## mac", StringComparison.Ordinal), true);
        Expect("budgets: no frame value, no budget", markdown.Contains("| cold (ms) | – | – | – | – | – |", StringComparison.Ordinal), false);

        GalleryRunTests();
        CheckTests();
        SizeCheckTests();
        PdfTests();
        EveryCommandAcceptsThePdfTarget();
        WriteTests();
        EveryCommandAcceptsTheWriteTarget();
        SheetsTests();

        Console.WriteLine($"selftest: {s_checks - s_failures}/{s_checks} checks passed");
        return s_failures == 0 ? 0 : 1;
    }

    private static readonly string[] s_checkKeys = ["cold", "warm", "input", "memory", "size", "zip"];
    private const double MiBd = 1024 * 1024;

    /// <summary>The arguments of a gallery run and the CSV mode: no <c>--mode</c>, the frame view, the case switch and a settings file.</summary>
    private static void GalleryRunTests()
    {
        var args = RunCommand.Arguments("gallery", null, "warm", "s.json");
        Expect("gallery run: arguments", string.Join(' ', args), "--view frame --measure-startup --settings-file s.json");
        Expect("gallery run: input case switch", RunCommand.Arguments("gallery", null, "input", "s.json")[2], "--measure-input");
        Expect("gallery run: no --mode", args.Contains("--mode"), false);
        Expect("probe run: arguments stay", string.Join(' ', RunCommand.Arguments("probe", "frame", "memory", "unused")), "--mode frame --measure-memory");
        Expect("gallery run: CSV mode is gallery", RunCommand.CsvMode("gallery", null), "gallery");
        Expect("probe run: CSV mode is the mode", RunCommand.CsvMode("probe", "empty"), "empty");

        var fake = FakeProbe.Create("hang");
        var exit = RunCommand.Execute(Options.Parse(["--exe", fake, "--target", "gallery", "--mode", "frame", "--case", "warm", "--out", Path.Combine(Path.GetTempPath(), "shell-probe-selftest", "g.csv")], out _)!);
        Expect("gallery run: --mode is a usage error", exit, 2);
        exit = RunCommand.Execute(Options.Parse(["--exe", fake, "--target", "other", "--case", "warm", "--out", "x.csv"], out _)!);
        Expect("run: unknown target is a usage error", exit, 2);
    }

    /// <summary>Gallery rows with every metric at <c>limit + delta</c> of the platform; <paramref name="only"/> restricts the delta to one metric.</summary>
    private static List<BudgetsCommand.Row> GalleryRows(string platform, string? only = null, double delta = 0, string mode = "gallery")
    {
        double At(string key, double fallbackLimit)
        {
            var limit = CheckCommand.LimitOf(platform, key) ?? fallbackLimit;
            return limit + (only is null || only == key ? delta : 0);
        }

        // Three runs around the median: the outliers must not matter, the median is the value.
        var cold = At("cold", 1000);
        return
        [
            new("pc", mode, "cold", "1", 99999, "ms"), new("pc", mode, "cold", "2", cold, "ms"), new("pc", mode, "cold", "3", 1, "ms"),
            new("pc", mode, "warm", "1", At("warm", 1000), "ms"),
            new("pc", mode, "input", "median", At("input", 100), "ms"), new("pc", mode, "input", "p99", 999, "ms"), new("pc", mode, "input", "max", 999, "ms"),
            new("pc", mode, "memory", "1", At("memory", 1000) * MiBd, "bytes"),
            new("pc", mode, "size", "total", At("size", 1000) * MiBd, "bytes"),
            new("pc", mode, "size", "zip", At("zip", 1000) * MiBd, "bytes"),
        ];
    }

    private static int ExitOf(string platform, List<BudgetsCommand.Row> rows) => CheckCommand.ExitCode(CheckCommand.Evaluate(platform, rows));

    private static void CheckTests()
    {
        Expect("limit table windows cold", CheckCommand.LimitOf("windows", "cold"), 537.5);
        Expect("limit table windows warm", CheckCommand.LimitOf("windows", "warm"), 525);
        Expect("limit table windows input", CheckCommand.LimitOf("windows", "input"), 12.5);
        Expect("limit table windows memory", CheckCommand.LimitOf("windows", "memory"), 156.25);
        Expect("limit table windows size", CheckCommand.LimitOf("windows", "size"), 48.75);
        Expect("limit table windows zip", CheckCommand.LimitOf("windows", "zip"), 20);
        Expect("limit table linux cold", CheckCommand.LimitOf("linux", "cold"), 250);
        Expect("limit table linux warm", CheckCommand.LimitOf("linux", "warm"), 262.5);
        Expect("limit table linux input", CheckCommand.LimitOf("linux", "input"), 25);
        Expect("limit table linux memory", CheckCommand.LimitOf("linux", "memory"), 156.25);
        Expect("limit table linux size", CheckCommand.LimitOf("linux", "size"), 43.75);
        Expect("limit table linux zip", CheckCommand.LimitOf("linux", "zip"), 20);
        Expect("limit table macos has no limit", CheckCommand.LimitOf("macos", "cold"), null);

        foreach (var platform in new[] { "windows", "linux" })
        {
            Expect($"check {platform}: every value exactly at its limit passes", ExitOf(platform, GalleryRows(platform)), 0);
            Expect($"check {platform}: verdicts at the limit are ok", CheckCommand.Evaluate(platform, GalleryRows(platform)).All(r => r.Verdict == "ok"), true);
            foreach (var key in s_checkKeys)
            {
                // 0.1 above (ms, MiB): a single value above its limit fails the whole check.
                var results = CheckCommand.Evaluate(platform, GalleryRows(platform, key, 0.1));
                Expect($"check {platform}: {key} 0.1 above its limit fails", ExitOf(platform, GalleryRows(platform, key, 0.1)), 1);
                Expect($"check {platform}: only {key} is over", string.Join(',', results.Where(r => r.Verdict == "over").Select(r => r.Key)), key);
                Expect($"check {platform}: {key} 0.1 below its limit passes", ExitOf(platform, GalleryRows(platform, key, -0.1)), 0);
            }
        }

        Expect("check: probe-mode rows do not count as gallery rows", ExitOf("windows", GalleryRows("windows", mode: "frame")), 1);
        var results2 = CheckCommand.Evaluate("windows", GalleryRows("windows", mode: "frame"));
        Expect("check: no gallery rows gives the verdict missing", results2.All(r => r.Verdict == "missing"), true);
        Expect("check: a missing metric fails", ExitOf("linux", GalleryRows("linux").Where(r => r.Case != "memory").ToList()), 1);
        Expect("check: macOS is indicative, whatever the values", CheckCommand.Evaluate("macos", GalleryRows("macos", delta: 5000)).All(r => r.Verdict == "indicative"), true);
        Expect("check: macOS exits 0 with huge values", ExitOf("macos", GalleryRows("macos", delta: 5000)), 0);
        Expect("check: macOS exits 0 without rows", ExitOf("macos", []), 0);

        // The command with files: a glob, the summary, a missing CSV.
        var folder = Path.Combine(Path.GetTempPath(), "shell-probe-selftest", "check");
        if (Directory.Exists(folder))
        {
            Directory.Delete(folder, recursive: true);
        }

        Directory.CreateDirectory(folder);
        var summary = Path.Combine(folder, "summary.md");
        var csv = Path.Combine(folder, "all.csv");
        File.WriteAllText(csv, Lines.CsvHeader + "\n" + string.Concat(GalleryRows("windows").Select(r => Lines.Csv(r.Machine, r.Mode, r.Case, r.Run, r.Value, r.Unit) + "\n")));
        var exit = CheckCommand.Execute(Options.Parse(["--platform", "windows", "--in", Path.Combine(folder, "*.csv"), "--summary", summary], out _)!);
        Expect("check command: CSVs at the limit exit 0", exit, 0);
        var text = File.Exists(summary) ? File.ReadAllText(summary) : string.Empty;
        Expect("check command: summary has the table", text.Contains("| cold (ms) | 537.5 | 430.0 | 537.5 | ok |", StringComparison.Ordinal), true);

        File.WriteAllText(csv, Lines.CsvHeader + "\n" + string.Concat(GalleryRows("windows", "cold", 0.1).Select(r => Lines.Csv(r.Machine, r.Mode, r.Case, r.Run, r.Value, r.Unit) + "\n")));
        Expect("check command: a value 0.1 above exits 1", CheckCommand.Execute(Options.Parse(["--platform", "windows", "--in", csv], out _)!), 1);
        foreach (var bad in new[] { "NaN", "Infinity", "-Infinity" })
        {
            // A value that is not a finite number is an unreadable row (NaN compares as "not over" and would pass silently).
            File.WriteAllText(csv, Lines.CsvHeader + "\n" + string.Concat(GalleryRows("windows").Select(r => Lines.Csv(r.Machine, r.Mode, r.Case, r.Run, r.Value, r.Unit) + "\n")) + $"pc,gallery,warm,9,{bad},ms\n");
            Expect($"check command: a {bad} row exits 1", CheckCommand.Execute(Options.Parse(["--platform", "windows", "--in", csv], out _)!), 1);
        }

        File.WriteAllText(csv, Lines.CsvHeader + "\n" + string.Concat(GalleryRows("windows").Select(r => Lines.Csv(r.Machine, r.Mode, r.Case, r.Run, r.Value, r.Unit) + "\n")));
        Expect("check command: a missing CSV exits 1", CheckCommand.Execute(Options.Parse(["--platform", "windows", "--in", Path.Combine(folder, "nope", "*.csv")], out _)!), 1);
        Expect("check command: a missing file exits 1", CheckCommand.Execute(Options.Parse(["--platform", "windows", "--in", Path.Combine(folder, "nope.csv")], out _)!), 1);
        Expect("check command: unknown platform is a usage error", CheckCommand.Execute(Options.Parse(["--platform", "amiga", "--in", csv], out _)!), 2);
        Expect("check command: --platform is required", CheckCommand.Execute(Options.Parse(["--in", csv], out _)!), 2);
    }

    private static readonly string[] s_pdfKeys = ["cold", "warm", "thousand", "second", "scroll", "memory", "size", "zip"];

    // TEST-ONLY numbers to exercise the verdict logic; they are budgets of nothing. The recorded budgets are s_pdfBudgets in CheckCommand.
    private static Dictionary<string, Dictionary<string, double>> PdfTestTable() => new()
    {
        ["windows"] = new() { ["cold"] = 100, ["warm"] = 80, ["thousand"] = 200, ["second"] = 40, ["scroll"] = 30, ["memory"] = 120, ["size"] = 40, ["zip"] = 16 },
        ["linux"] = new() { ["cold"] = 120, ["warm"] = 90, ["thousand"] = 240, ["second"] = 50, ["scroll"] = 35, ["memory"] = 110, ["size"] = 36, ["zip"] = 16 },
        ["macos"] = new() { ["cold"] = 150, ["warm"] = 100, ["thousand"] = 250, ["second"] = 60, ["scroll"] = 40, ["memory"] = 130, ["size"] = 45, ["zip"] = 18, ["app"] = 20, ["dmg"] = 10 },
    };

    /// <summary>Rows of the PDF app with every metric at <c>limit + delta</c> of the platform in the test table; <paramref name="only"/> restricts the delta to one metric, <paramref name="without"/> leaves a metric out.</summary>
    private static List<BudgetsCommand.Row> PdfRows(string platform, string? only = null, double delta = 0, string? without = null)
    {
        double At(string key) => (CheckCommand.LimitOf(CheckCommand.PdfTable, platform, key) ?? 1000) + (only is null || only == key ? delta : 0);

        List<BudgetsCommand.Row> rows =
        [
            new("pc", "pdf", "cold", "1", 99999, "ms"), new("pc", "pdf", "cold", "2", At("cold"), "ms"), new("pc", "pdf", "cold", "3", 1, "ms"),
            new("pc", "pdf", "warm", "1", At("warm"), "ms"),
            new("pc", "pdf", "thousand", "1", At("thousand"), "ms"),
            new("pc", "pdf", "second", "1", At("second"), "ms"),
            new("pc", "pdf", "scroll", "p99", At("scroll"), "ms"), new("pc", "pdf", "scroll", "max", 999, "ms"),
            new("pc", "pdf", "memory", "1", At("memory") * MiBd, "bytes"),
            new("pc", "pdf", "size", "total", At("size") * MiBd, "bytes"),
            new("pc", "pdf", "size", "zip", At("zip") * MiBd, "bytes"),
        ];
        return without is null ? rows : [.. rows.Where(r => without == "size" ? !(r.Case == "size" && r.Run == "total") : without == "zip" ? !(r.Case == "size" && r.Run == "zip") : r.Case != without)];
    }

    private static string PdfCsv(string path, List<BudgetsCommand.Row> rows)
    {
        File.WriteAllText(path, Lines.CsvHeader + "\n" + string.Concat(rows.Select(r => Lines.Csv(r.Machine, r.Mode, r.Case, r.Run, r.Value, r.Unit) + "\n")));
        return path;
    }

    /// <summary>The target pdf: the arguments of a run, the CSV mode, the recorded production table, the empty-table behaviour (exit 2) and the verdicts with a test-only table.</summary>
    private static void PdfTests()
    {
        var td = Path.Combine("some", "testdata");
        Expect("pdf run: arguments", string.Join(' ', PdfRun.Arguments("warm", "s.json", td)), $"--measure-startup --settings-file s.json {Path.Combine(td, "hello_world.pdf")}");
        Expect("pdf run: cold uses the same file as warm", PdfRun.Arguments("cold", "s.json", td)[3], PdfRun.Arguments("warm", "s.json", td)[3]);
        Expect("pdf run: thousand opens the 1000-page file", PdfRun.Arguments("thousand", "s.json", td)[3], Path.Combine(td, "thousand-pages.pdf"));
        Expect("pdf run: scroll switch", PdfRun.Arguments("scroll", "s.json", td)[0], "--measure-scroll");
        Expect("pdf run: memory switch", PdfRun.Arguments("memory", "s.json", td)[0], "--measure-memory");
        Expect("pdf run: second switch", PdfRun.Arguments("second", "s.json", td)[0], "--measure-second");
        Expect("pdf run: the second launch shares the settings file", string.Join(' ', PdfRun.SecondArguments("s.json", td)), $"--settings-file s.json {Path.Combine(td, PdfRun.SecondFile)}");
        Expect("pdf run: every run has a settings file of its own", PdfRun.Cases.All(c => PdfRun.Arguments(c.Name, "s.json", td).Contains("--settings-file")), true);
        Expect("pdf run: the cases", string.Join(',', PdfRun.Cases.Select(c => c.Name)), "cold,warm,thousand,second,scroll,memory");
        Expect("pdf run: CSV mode is pdf", RunCommand.CsvMode("pdf", null), "pdf");
        Expect("parse scroll line", Lines.TryParseScroll("scroll p99-ms=33.25 max-ms=50.00", out var p99, out var max) ? string.Create(CultureInfo.InvariantCulture, $"{p99}|{max}") : "-", "33.25|50");
        Expect("parse scroll line without values", Lines.TryParseScroll("scroll p99-ms=x max-ms=1", out _, out _), false);
        Expect("parse second line", Lines.TryParseSecond("second-page ms=12.34", out var ms) ? ms : -1, 12.34);
        Expect("parse first-page as second line", Lines.TryParseSecond("first-page", out _), false);

        var fake = FakeProbe.Create("hang");
        var csvPath = Path.Combine(Path.GetTempPath(), "shell-probe-selftest", "p.csv");
        Expect("pdf run: --mode is a usage error", RunCommand.Execute(Options.Parse(["--target", "pdf", "--exe", fake, "--mode", "frame", "--case", "warm", "--out", csvPath], out _)!), 2);
        Expect("pdf run: an unknown case is a usage error", RunCommand.Execute(Options.Parse(["--target", "pdf", "--exe", fake, "--case", "input", "--out", csvPath], out _)!), 2);
        Expect("pdf run: a missing test folder is a usage error", RunCommand.Execute(Options.Parse(["--target", "pdf", "--exe", fake, "--case", "warm", "--testdata", Path.Combine(Path.GetTempPath(), "shell-probe-selftest", "nope"), "--out", csvPath], out _)!), 2);

        // The production table holds the budgets recorded from the owner's runs of 2026-11-04 (DECISIONS.md, "Raffica PDF speed budgets (M2.1)"), except size and zip, which "Raffica PDF: published size budgets after the OCR payload (M2.5)" replaced: pinned value by value.
        (string Platform, string Key, double Budget)[] recorded =
        [
            ("windows", "cold", 200), ("windows", "warm", 210), ("windows", "thousand", 200), ("windows", "second", 20), ("windows", "scroll", 20), ("windows", "memory", 40), ("windows", "size", 66), ("windows", "zip", 29),
            ("linux", "cold", 230), ("linux", "warm", 230), ("linux", "thousand", 220), ("linux", "second", 40), ("linux", "scroll", 40), ("linux", "memory", 155), ("linux", "size", 65), ("linux", "zip", 30),
            ("macos", "cold", 780), ("macos", "warm", 720), ("macos", "thousand", 740), ("macos", "second", 60), ("macos", "scroll", 30), ("macos", "memory", 115),
            ("macos", "size", 69), ("macos", "zip", 32), ("macos", "app", 76), ("macos", "dmg", 38),
        ];
        foreach (var (platform, key, budget) in recorded)
        {
            Expect($"pdf limits: {platform} {key} is budget {budget} x 1.25", CheckCommand.LimitOf(CheckCommand.PdfTable, platform, key), budget * 1.25);
        }

        Expect("pdf limits: windows has limits", CheckCommand.PdfHasNoLimits("windows"), false);
        Expect("pdf limits: linux has limits", CheckCommand.PdfHasNoLimits("linux"), false);
        Expect("pdf limits: every binding metric is recorded", CheckCommand.PdfTable["windows"].Count == s_pdfKeys.Length && CheckCommand.PdfTable["linux"].Count == s_pdfKeys.Length, true);
        Expect("pdf limits: macOS has limits", CheckCommand.PdfHasNoLimits("macos"), false);
        Expect("pdf limits: macOS holds the six time and memory metrics and the four size metrics", string.Join(',', CheckCommand.PdfTable["macos"].Keys.Order()), "app,cold,dmg,memory,scroll,second,size,thousand,warm,zip");
        foreach (var key in new[] { "cold", "warm", "thousand", "second", "scroll", "memory" })
        {
            Expect($"pdf limits: macOS {key} judges a value inside the limit ok", CheckCommand.JudgePdf("macos", new Dictionary<string, double?> { [key] = 1 }, key)[0].Verdict, "ok");
            Expect($"pdf limits: macOS {key} judges a value above the limit over", CheckCommand.JudgePdf("macos", new Dictionary<string, double?> { [key] = 100000 }, key)[0].Verdict, "over");
        }

        // The committed first measurements (CSVs of the owner's runs) are inside the recorded limits: the same files `check` is run on.
        RecordedMeasurementsTests();

        var folder = Path.Combine(Path.GetTempPath(), "shell-probe-selftest", "pdfcheck");
        if (Directory.Exists(folder))
        {
            Directory.Delete(folder, recursive: true);
        }

        Directory.CreateDirectory(folder);
        var csv = Path.Combine(folder, "pdf.csv");
        var summary = Path.Combine(folder, "summary.md");

        // A table without limits (test-only, the mechanism stays) must not pass any numbers, not even values of zero.
        CheckCommand.PdfTableForTests = new() { ["windows"] = [], ["linux"] = [], ["macos"] = [] };
        PdfCsv(csv, PdfRows("windows"));
        foreach (var platform in new[] { "windows", "linux" })
        {
            Expect($"check pdf {platform}: an empty table exits 2", CheckCommand.Execute(Options.Parse(["--target", "pdf", "--platform", platform, "--in", csv, "--summary", summary], out _)!), 2);
        }

        var text = File.Exists(summary) ? File.ReadAllText(summary) : string.Empty;
        Expect("check pdf: the summary names the missing limits", text.Contains(CheckCommand.NoPdfLimits, StringComparison.Ordinal), true);
        Expect("check pdf: the summary still has the medians", text.Contains("| 1000 pages (ms) |", StringComparison.Ordinal), true);
        Expect("check pdf macos: an empty table exits 2", CheckCommand.Execute(Options.Parse(["--target", "pdf", "--platform", "macos", "--in", csv], out _)!), 2);
        Expect("check gallery macos: still indicative with an empty table", CheckCommand.Execute(Options.Parse(["--platform", "macos", "--in", csv], out _)!), 0);
        Expect("check: an unknown target is a usage error", CheckCommand.Execute(Options.Parse(["--target", "amiga", "--platform", "windows", "--in", csv], out _)!), 2);
        CheckCommand.PdfTableForTests = null;

        // With a TEST-ONLY table the verdicts are the ones of the gallery: at the limit ok, above it over, missing fails, macOS indicative.
        CheckCommand.PdfTableForTests = PdfTestTable();
        try
        {
            Expect("pdf limits (test table): windows cold", CheckCommand.LimitOf(CheckCommand.PdfTable, "windows", "cold"), 125);
            foreach (var platform in new[] { "windows", "linux", "macos" })
            {
                Expect($"check pdf {platform}: every value exactly at its limit passes", CheckCommand.ExitCode(CheckCommand.EvaluatePdf(platform, PdfRows(platform))), 0);
                Expect($"check pdf {platform}: verdicts at the limit are ok", CheckCommand.EvaluatePdf(platform, PdfRows(platform)).All(r => r.Verdict == "ok"), true);
                foreach (var key in s_pdfKeys)
                {
                    var over = CheckCommand.EvaluatePdf(platform, PdfRows(platform, key, 0.1));
                    Expect($"check pdf {platform}: {key} 0.1 above its limit fails", CheckCommand.ExitCode(over), 1);
                    Expect($"check pdf {platform}: only {key} is over", string.Join(',', over.Where(r => r.Verdict == "over").Select(r => r.Key)), key);
                    Expect($"check pdf {platform}: {key} 0.1 below its limit passes", CheckCommand.ExitCode(CheckCommand.EvaluatePdf(platform, PdfRows(platform, key, -0.1))), 0);

                    var gone = CheckCommand.EvaluatePdf(platform, PdfRows(platform, without: key));
                    Expect($"check pdf {platform}: a missing {key} fails", string.Join(',', gone.Where(r => r.Verdict == "missing").Select(r => r.Key)), key);
                    Expect($"check pdf {platform}: a missing {key} exits 1", CheckCommand.ExitCode(gone), 1);
                }
            }

            Expect("check pdf: the scroll metric is the p99 of the rows, not the maximum", CheckCommand.EvaluatePdf("windows", PdfRows("windows")).First(r => r.Key == "scroll").Measured, 37.5);
            Expect("check pdf macos: huge values are over, not indicative", CheckCommand.EvaluatePdf("macos", PdfRows("macos", delta: 500)).All(r => r.Verdict == "over"), true);
            Expect("check pdf macos: exit 1 with huge values", CheckCommand.ExitCode(CheckCommand.EvaluatePdf("macos", PdfRows("macos", delta: 500))), 1);
            Expect("check pdf windows: no app and dmg metric", CheckCommand.EvaluatePdf("windows", PdfRows("windows")).Any(r => r.Key is "app" or "dmg"), false);
            Expect("check pdf macos: app and dmg are judged only with rows", CheckCommand.EvaluatePdf("macos", PdfRows("macos")).Any(r => r.Key is "app" or "dmg"), false);
            var withBundle = PdfRows("macos");
            withBundle.Add(new("pc", "pdf", "size", "app", 25 * MiBd, "bytes"));
            withBundle.Add(new("pc", "pdf", "size", "dmg", 12.5 * MiBd + 1, "bytes"));
            var bundleVerdicts = CheckCommand.EvaluatePdf("macos", withBundle);
            Expect("check pdf macos: the app row at its limit is ok", bundleVerdicts.First(r => r.Key == "app").Verdict, "ok");
            Expect("check pdf macos: the dmg row one byte above is over", bundleVerdicts.First(r => r.Key == "dmg").Verdict, "over");
            Expect("check pdf macos: the size rows keep their verdicts next to app and dmg", bundleVerdicts.Count(r => r.Verdict == "ok"), s_pdfKeys.Length + 1);

            PdfCsv(csv, PdfRows("windows"));
            Expect("check command pdf: CSVs at the limit exit 0", CheckCommand.Execute(Options.Parse(["--target", "pdf", "--platform", "windows", "--in", csv], out _)!), 0);
            PdfCsv(csv, PdfRows("windows", "warm", 0.1));
            Expect("check command pdf: a value 0.1 above exits 1", CheckCommand.Execute(Options.Parse(["--target", "pdf", "--platform", "windows", "--in", csv], out _)!), 1);
            PdfCsv(csv, PdfRows("windows"));
            Expect("check command pdf: rows of the PDF app do not count for the gallery", CheckCommand.Execute(Options.Parse(["--target", "gallery", "--platform", "windows", "--in", csv], out _)!), 1);

            // A binding platform with a table that lacks a metric is "unrecorded", never a silent pass.
            CheckCommand.PdfTableForTests = new() { ["windows"] = new() { ["cold"] = 100 }, ["linux"] = [], ["macos"] = [] };
            var partial = CheckCommand.EvaluatePdf("windows", PdfRows("windows"));
            Expect("check pdf: a metric without a recorded limit is unrecorded", partial.Count(r => r.Verdict == "unrecorded"), s_pdfKeys.Length - 1);
            Expect("check pdf: unrecorded fails", CheckCommand.ExitCode(partial), 1);

            CheckCommand.PdfTableForTests = PdfTestTable();
            PdfSizeCheckTests();
        }
        finally
        {
            CheckCommand.PdfTableForTests = null;
        }

        Expect("pdf limits: the test table is gone again", CheckCommand.LimitOf(CheckCommand.PdfTable, "windows", "cold"), 250);
    }

    /// <summary>
    /// The committed CSVs of the PDF measurements (<c>Docs/measurements/pdf-viewer-2026-11-04</c>, found from the working folder upwards) pass the
    /// recorded limits on both binding platforms: Linux with <c>linux</c> (first run), Windows with <c>rendering/software</c> (the run of the
    /// software rendering path, which is the app's default; the first run in <c>windows</c> was measured on Avalonia's default path and is history), through the same <c>check</c> command and through the evaluation: a regression of the table
    /// or of the files is a failed selftest.
    /// </summary>
    private static void RecordedMeasurementsTests()
    {
        var folder = MeasurementsFolder();
        Expect("pdf measurements: the committed CSVs are found (run the selftest from the repository)", folder is not null, true);
        if (folder is null)
        {
            return;
        }

        foreach (var (platform, subfolder) in new[]
        {
            ("windows", Path.Combine("pdf-viewer-2026-11-04", "rendering", "software")),
            ("linux", Path.Combine("pdf-viewer-2026-11-04", "linux")),
            ("macos", Path.Combine("pdf-viewer-2026-11-11-macos", "default")),
        })
        {
            var pattern = Path.Combine(folder, subfolder, "*.csv");
            Expect($"pdf measurements {platform}: check exits 0 on the committed CSVs", CheckCommand.Execute(Options.Parse(["--target", "pdf", "--platform", platform, "--in", pattern], out _)!), 0);

            var results = CheckCommand.EvaluatePdf(platform, CommittedRows(pattern));
            Expect($"pdf measurements {platform}: every metric is judged ok", results.All(r => r.Verdict == "ok") && results.Count == s_pdfKeys.Length, true);

            // The budget is the median rounded up, so no median is above its budget.
            Expect($"pdf measurements {platform}: no median is above its budget", results.All(r => r.Measured <= r.Budget), true);
        }
    }

    /// <summary>The folder <c>Docs/measurements</c>, found from the working folder upwards; null outside the repository.</summary>
    private static string? MeasurementsFolder()
    {
        for (var dir = new DirectoryInfo(Directory.GetCurrentDirectory()); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "Docs", "measurements");
            if (Directory.Exists(Path.Combine(candidate, "pdf-viewer-2026-11-04")))
            {
                return candidate;
            }
        }

        return null;
    }

    private static List<BudgetsCommand.Row> CommittedRows(string pattern) =>
    [
        .. BudgetsCommand.Expand(pattern).SelectMany(path => File.ReadLines(path).Skip(1).Where(l => l.Length > 0)).Select(line => line.Split(','))
            .Select(p => new BudgetsCommand.Row(p[0], p[1], p[2], p[3], double.Parse(p[4], CultureInfo.InvariantCulture), p[5])),
    ];

    private static readonly string[] s_writeKeys = ["cold", "warm", "thesis", "second", "scroll", "memory", "size", "zip", "engine", "typing", "format", "structure", "sections", "objects", "gesture", "fields", "settle", "find-first", "find-next", "find-replace-all", "find-link", "review", "comments", "spell"];

    // TEST-ONLY numbers to exercise the verdict logic; they are budgets of nothing. The recorded table is s_writeBudgets in CheckCommand.
    private static Dictionary<string, Dictionary<string, double>> WriteTestTable() => new()
    {
        ["windows"] = new() { ["cold"] = 100, ["warm"] = 80, ["thesis"] = 120, ["second"] = 40, ["scroll"] = 30, ["memory"] = 120, ["size"] = 40, ["zip"] = 16, ["engine"] = 70, ["typing"] = CheckCommand.TypingBudget, ["format"] = CheckCommand.FormatBudget, ["structure"] = CheckCommand.StructureBudget, ["sections"] = CheckCommand.SectionsBudget, ["objects"] = CheckCommand.ObjectsBudget, ["gesture"] = CheckCommand.GestureBudget, ["fields"] = CheckCommand.FieldsBudget, ["settle"] = CheckCommand.SettleBudget, ["find-first"] = CheckCommand.FindFirstBudget, ["find-next"] = CheckCommand.FindNextBudget, ["find-replace-all"] = CheckCommand.FindReplaceAllBudget, ["find-link"] = CheckCommand.FindLinkBudget, ["review"] = CheckCommand.ReviewBudget, ["comments"] = CheckCommand.CommentsBudget, ["spell"] = CheckCommand.SpellBudget },
        ["linux"] = new() { ["cold"] = 120, ["warm"] = 90, ["thesis"] = 140, ["second"] = 50, ["scroll"] = 35, ["memory"] = 110, ["size"] = 36, ["zip"] = 16, ["engine"] = 80, ["typing"] = CheckCommand.TypingBudget, ["format"] = CheckCommand.FormatBudget, ["structure"] = CheckCommand.StructureBudget, ["sections"] = CheckCommand.SectionsBudget, ["objects"] = CheckCommand.ObjectsBudget, ["gesture"] = CheckCommand.GestureBudget, ["fields"] = CheckCommand.FieldsBudget, ["settle"] = CheckCommand.SettleBudget, ["find-first"] = CheckCommand.FindFirstBudget, ["find-next"] = CheckCommand.FindNextBudget, ["find-replace-all"] = CheckCommand.FindReplaceAllBudget, ["find-link"] = CheckCommand.FindLinkBudget, ["review"] = CheckCommand.ReviewBudget, ["comments"] = CheckCommand.CommentsBudget, ["spell"] = CheckCommand.SpellBudget },
        ["macos"] = new() { ["cold"] = 150, ["warm"] = 100, ["thesis"] = 160, ["second"] = 60, ["scroll"] = 40, ["memory"] = 130, ["size"] = 45, ["zip"] = 18, ["app"] = 20, ["dmg"] = 10, ["engine"] = 90, ["typing"] = CheckCommand.TypingBudget, ["format"] = CheckCommand.FormatBudget, ["structure"] = CheckCommand.StructureBudget, ["sections"] = CheckCommand.SectionsBudget, ["objects"] = CheckCommand.ObjectsBudget, ["gesture"] = CheckCommand.GestureBudget, ["fields"] = CheckCommand.FieldsBudget, ["settle"] = CheckCommand.SettleBudget, ["find-first"] = CheckCommand.FindFirstBudget, ["find-next"] = CheckCommand.FindNextBudget, ["find-replace-all"] = CheckCommand.FindReplaceAllBudget, ["find-link"] = CheckCommand.FindLinkBudget, ["review"] = CheckCommand.ReviewBudget, ["comments"] = CheckCommand.CommentsBudget, ["spell"] = CheckCommand.SpellBudget },
    };

    /// <summary>Rows of the Write app with every metric at <c>limit + delta</c> of the platform in the table in force; <paramref name="only"/> restricts the delta to one metric, <paramref name="without"/> leaves a metric out.</summary>
    private static List<BudgetsCommand.Row> WriteRows(string platform, string? only = null, double delta = 0, string? without = null)
    {
        double At(string key) => (CheckCommand.LimitOf(CheckCommand.WriteTable, platform, key) ?? 1000) + (only is null || only == key ? delta : 0);

        List<BudgetsCommand.Row> rows =
        [
            new("pc", "write", "cold", "1", 99999, "ms"), new("pc", "write", "cold", "2", At("cold"), "ms"), new("pc", "write", "cold", "3", 1, "ms"),
            new("pc", "write", "warm", "1", At("warm"), "ms"),
            new("pc", "write", "thesis", "1", At("thesis"), "ms"),
            new("pc", "write", "second", "1", At("second"), "ms"),
            new("pc", "write", "scroll", "p99", At("scroll"), "ms"), new("pc", "write", "scroll", "max", 999, "ms"),
            new("pc", "write", "memory", "1", At("memory") * MiBd, "bytes"),
            new("pc", "write", "size", "total", At("size") * MiBd, "bytes"),
            new("pc", "write", "size", "zip", At("zip") * MiBd, "bytes"),
            new("pc", "write", "engine", "1", At("engine"), "ms"),

            // The typing rows of two launches: the case "header-writing" is the worst (its median over the launches is At("typing")), the others are well below; the medians are never judged.
            new("pc", "write", "typing", "header-writing-p95", At("typing") + 5, "ms"), new("pc", "write", "typing", "header-writing-p95", At("typing") - 5, "ms"), new("pc", "write", "typing", "header-writing-p95", At("typing"), "ms"),
            new("pc", "write", "typing", "middle-page-p95", 1, "ms"), new("pc", "write", "typing", "middle-page-median", 99, "ms"),
            new("pc", "write", "typing-first", "after-open-page", 99, "ms"),

            // The format rows (same reduction): the case "format-word/header-writing" is the worst, the median rows are never judged.
            new("pc", "write", "format", "format-word/header-writing-p95", At("format") + 5, "ms"), new("pc", "write", "format", "format-word/header-writing-p95", At("format") - 5, "ms"), new("pc", "write", "format", "format-word/header-writing-p95", At("format"), "ms"),
            new("pc", "write", "format", "format-paragraph/middle-page-p95", 1, "ms"), new("pc", "write", "format", "format-paragraph/middle-page-median", 99, "ms"),

            // The structure rows: the worst move row's median over the launches is At("structure"); the far-caret move, the numbering rows and the p95 rows are never judged.
            new("pc", "write", "structure", "move-first-to-last-median", At("structure"), "ms"), new("pc", "write", "structure", "move-first-to-last-median", At("structure") + 5, "ms"), new("pc", "write", "structure", "move-first-to-last-median", At("structure") - 5, "ms"),
            new("pc", "write", "structure", "move-middle-median", 1, "ms"), new("pc", "write", "structure", "move-last-to-first-far-caret-median", 999, "ms"), new("pc", "write", "structure", "numbering-on-median", 999, "ms"), new("pc", "write", "structure", "move-first-to-last-p95", 999, "ms"),

            // The sections rows (same reduction): the worst command row's median over the launches is At("sections"); the p95 rows and the other families (sections-full, -split, -refresh) are never judged.
            new("pc", "write", "sections", "appendix-prefix-median", At("sections"), "ms"), new("pc", "write", "sections", "appendix-prefix-median", At("sections") + 5, "ms"), new("pc", "write", "sections", "appendix-prefix-median", At("sections") - 5, "ms"),
            new("pc", "write", "sections", "remove-marker-median", 1, "ms"), new("pc", "write", "sections", "appendix-prefix-p95", 9999, "ms"), new("pc", "write", "sections-full", "appendix-prefix-median-ms", 9999, "ms"),

            // The objects rows (same reduction as sections): the worst command row's median over the launches is At("objects"); the p95 rows and the other families (objects-split, -refresh) are never judged.
            new("pc", "write", "objects", "picture-paste-median", At("objects"), "ms"), new("pc", "write", "objects", "picture-paste-median", At("objects") + 5, "ms"), new("pc", "write", "objects", "picture-paste-median", At("objects") - 5, "ms"),
            new("pc", "write", "objects", "table-insert-median", 1, "ms"), new("pc", "write", "objects", "picture-paste-p95", 9999, "ms"), new("pc", "write", "objects-refresh", "picture-paste-ms", 9999, "ms"),

            // The gesture rows (same reduction as typing): the kind "row" is the worst, its p95 over the launches is At("gesture"); the medians and the other families are never judged.
            new("pc", "write", "gesture", "row-p95", At("gesture") + 5, "ms"), new("pc", "write", "gesture", "row-p95", At("gesture") - 5, "ms"), new("pc", "write", "gesture", "row-p95", At("gesture"), "ms"),
            new("pc", "write", "gesture", "cell-range-p95", 1, "ms"), new("pc", "write", "gesture", "cell-range-median", 99, "ms"), new("pc", "write", "gesture-split", "row-frame-median-ms", 99, "ms"),

            // The fields rows (same reduction as objects): the worst command row's median over the launches is At("fields"); the refresh cases, the p95 rows and the other families are never judged.
            new("pc", "write", "fields", "toc-insert-median", At("fields"), "ms"), new("pc", "write", "fields", "toc-insert-median", At("fields") + 5, "ms"), new("pc", "write", "fields", "toc-insert-median", At("fields") - 5, "ms"),
            new("pc", "write", "fields", "bookmark-add-median", 1, "ms"), new("pc", "write", "fields", "first-settle-median", 9999, "ms"), new("pc", "write", "fields", "refresh-pages-median", 9999, "ms"), new("pc", "write", "fields", "toc-insert-p95", 9999, "ms"), new("pc", "write", "fields-settle", "toc-insert-full-median-ms", 9999, "ms"),

            // The settle rows (same reduction): the worst case's UI time of the refresh passes, its median over the launches is At("settle"); the maximum and the time until the layout is complete are never judged.
            new("pc", "write", "fields-settle", "toc-insert-flush-median-ms", At("settle"), "ms"), new("pc", "write", "fields-settle", "toc-insert-flush-median-ms", At("settle") + 5, "ms"), new("pc", "write", "fields-settle", "toc-insert-flush-median-ms", At("settle") - 5, "ms"),
            new("pc", "write", "fields-settle", "first-settle-flush-median-ms", 1, "ms"), new("pc", "write", "fields-settle", "toc-insert-flush-max-ms", 9999, "ms"),

            // The find rows: each case's median over the launches is At of its metric; the p95 rows and the other families (find-split, find-turns, find-link-first) are never judged.
            .. CheckCommand.FindMetrics.SelectMany(m => new BudgetsCommand.Row[] { new("pc", "write", "find", m.Case + "-median", At(m.Key), "ms"), new("pc", "write", "find", m.Case + "-median", At(m.Key) + 5, "ms"), new("pc", "write", "find", m.Case + "-median", At(m.Key) - 5, "ms"), new("pc", "write", "find", m.Case + "-p95", 9999, "ms") }),
            new("pc", "write", "find-turns", "first-hit-max-ms", 9999, "ms"), new("pc", "write", "find-link-first", "ms", 9999, "ms"),

            // The review rows (same reduction as sections): the worst command row's median over the launches is At("review"); the p95 rows and the other families (review-split, review-refresh) are never judged.
            new("pc", "write", "review", "toggle-markup-median", At("review"), "ms"), new("pc", "write", "review", "toggle-markup-median", At("review") + 5, "ms"), new("pc", "write", "review", "toggle-markup-median", At("review") - 5, "ms"),
            new("pc", "write", "review", "accept-one-median", 1, "ms"), new("pc", "write", "review", "toggle-markup-p95", 9999, "ms"), new("pc", "write", "review-split", "toggle-markup-render-median-ms", 9999, "ms"), new("pc", "write", "review-refresh", "accept-one-ms", 9999, "ms"),

            // The comments rows (same reduction as review): the worst command row's median over the launches is At("comments"); the p95 rows and the other families (comments-split, comments-refresh) are never judged.
            new("pc", "write", "comments", "open-pane-median", At("comments"), "ms"), new("pc", "write", "comments", "open-pane-median", At("comments") + 5, "ms"), new("pc", "write", "comments", "open-pane-median", At("comments") - 5, "ms"),
            new("pc", "write", "comments", "add-median", 1, "ms"), new("pc", "write", "comments", "open-pane-p95", 9999, "ms"), new("pc", "write", "comments-split", "open-pane-render-median-ms", 9999, "ms"), new("pc", "write", "comments-refresh", "add-ms", 9999, "ms"),

            // The spell rows: the cold first pass over the launches is At("spell") (its median); the warm pass, the full pass, the p95 rows and the memory rows are never judged.
            new("pc", "write", "spell", "first-pass-median", At("spell"), "ms"), new("pc", "write", "spell", "first-pass-median", At("spell") + 5, "ms"), new("pc", "write", "spell", "first-pass-median", At("spell") - 5, "ms"),
            new("pc", "write", "spell", "first-pass-warm-median", 1, "ms"), new("pc", "write", "spell", "full-pass-median", 9999, "ms"), new("pc", "write", "spell", "first-pass-p95", 9999, "ms"), new("pc", "write", "spell-memory", "after-bytes", 9999 * MiBd, "bytes"),
        ];
        var findCase = CheckCommand.FindMetrics.FirstOrDefault(m => m.Key == without).Case;
        return without is null ? rows : [.. rows.Where(r => findCase is not null ? !(r.Case == "find" && r.Run == findCase + "-median") : without == "settle" ? !(r.Case == "fields-settle" && r.Run.EndsWith("-flush-median-ms", StringComparison.Ordinal)) : without == "size" ?!(r.Case == "size" && r.Run == "total") : without == "zip" ? !(r.Case == "size" && r.Run == "zip") : r.Case != without)];
    }

    /// <summary>A stand-in for write-layout-bench: prints the lines of its <c>run</c> command, ignoring its arguments.</summary>
    private static string FakeEngine(string folder, string name, string median)
    {
        Directory.CreateDirectory(folder);
        if (OperatingSystem.IsWindows())
        {
            var path = Path.Combine(folder, name + ".cmd");
            File.WriteAllText(path, $"@echo off\r\necho run 1: 80.0 ms\r\necho median first page: {median} ms over 3 cold runs\r\n");
            return path;
        }

        var script = Path.Combine(folder, name + ".sh");
        File.WriteAllText(script, $"#!/bin/sh\necho 'run 1: 80.0 ms'\necho 'median first page: {median} ms over 3 cold runs'\n");
        File.SetUnixFileMode(script, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return script;
    }

    /// <summary>The target write: the arguments of a run, the engine case, the CSV mode, the recorded table (only the fixed engine limit), the exit 2 without limits and the verdicts with a test-only table.</summary>
    private static void WriteTests()
    {
        var td = Path.Combine("some", "testdata");
        Expect("write run: arguments", string.Join(' ', WriteRun.Arguments("warm", "s.json", td)), $"--measure-startup --settings-file s.json {Path.Combine(td, "poi-test-document/poi-test-document.docx")}");
        Expect("write run: cold uses the same file as warm", WriteRun.Arguments("cold", "s.json", td)[3], WriteRun.Arguments("warm", "s.json", td)[3]);
        Expect("write run: thesis opens the thesis", WriteRun.Arguments("thesis", "s.json", td)[3], Path.Combine(td, "thesis/thesis.docx"));
        Expect("write run: scroll opens the thesis with its switch", string.Join(' ', WriteRun.Arguments("scroll", "s.json", td)), $"--measure-scroll --settings-file s.json {Path.Combine(td, "thesis/thesis.docx")}");
        Expect("write run: memory opens the thesis with its switch", string.Join(' ', WriteRun.Arguments("memory", "s.json", td)), $"--measure-memory --settings-file s.json {Path.Combine(td, "thesis/thesis.docx")}");
        Expect("write run: second switch and first file", string.Join(' ', WriteRun.Arguments("second", "s.json", td)), $"--measure-second --settings-file s.json {Path.Combine(td, "poi-test-document/poi-test-document.docx")}");
        Expect("write run: the second launch shares the settings file and opens poi-comment", string.Join(' ', WriteRun.SecondArguments("s.json", td)), $"--settings-file s.json {Path.Combine(td, "poi-comment/poi-comment.docx")}");
        Expect("write run: typing opens the thesis with its switch", string.Join(' ', WriteRun.Arguments("typing", "s.json", td)), $"--measure-typing --settings-file s.json {Path.Combine(td, "thesis/thesis.docx")}");
        Expect("write run: every app run has a settings file of its own", WriteRun.Cases.Where(c => c.Name != "engine").All(c => WriteRun.Arguments(c.Name, "s.json", td).Contains("--settings-file")), true);
        Expect("write run: the cases", string.Join(',', WriteRun.Cases.Select(c => c.Name)), "cold,warm,thesis,second,scroll,memory,typing,typing-background,typing-pane,typing-sections-pane,typing-snapshot,format,structure,sections,objects,gesture,typing-objects,fields,typing-fields,find,typing-find,review,typing-review,typing-outline,comments,typing-comments,spell,typing-spell,engine");
        Expect("write run: the engine runs the benchmark on the thesis", string.Join(' ', WriteRun.EngineArguments(td, 7)), $"run --file {Path.Combine(td, "thesis/thesis.docx")} --runs 7 --warmup 2");
        Expect("write run: CSV mode is write", RunCommand.CsvMode("write", null), "write");
        Expect("write run: the case list in the message", PdfRun.CaseList(WriteRun.Cases), "cold, warm, thesis, second, scroll, memory, typing, typing-background, typing-pane, typing-sections-pane, typing-snapshot, format, structure, sections, objects, gesture, typing-objects, fields, typing-fields, find, typing-find, review, typing-review, typing-outline, comments, typing-comments, spell, typing-spell or engine");
        Expect("pdf run: the case list in the message is the old text", PdfRun.CaseList(PdfRun.Cases), "cold, warm, thousand, second, scroll or memory");

        TypingTests();
        Expect("write run: typing-background opens the thesis with its switch", string.Join(' ', WriteRun.Arguments("typing-background", "s.json", td)), $"--measure-typing-background --settings-file s.json {Path.Combine(td, "thesis/thesis.docx")}");

        var saved = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
            Expect("write engine: the median line parses under de-DE", WriteRun.TryParseEngineMedian("run 1: 80.0 ms\nmedian first page: 84.7 ms over 10 cold runs\n", out var median) ? median : -1, 84.7);
        }
        finally
        {
            CultureInfo.CurrentCulture = saved;
        }

        Expect("write engine: no median line", WriteRun.TryParseEngineMedian("run 1: 80.0 ms\n", out _), false);
        Expect("write engine: an unreadable median", WriteRun.TryParseEngineMedian("median first page: x ms over 3 cold runs", out _), false);

        var fake = FakeProbe.Create("hang");
        var folder = Path.Combine(Path.GetTempPath(), "shell-probe-selftest", "writerun");
        if (Directory.Exists(folder))
        {
            Directory.Delete(folder, recursive: true);
        }

        Directory.CreateDirectory(folder);
        var csvPath = Path.Combine(folder, "w.csv");
        var nope = Path.Combine(folder, "nope");
        Expect("write run: --mode is a usage error", RunCommand.Execute(Options.Parse(["--target", "write", "--exe", fake, "--mode", "frame", "--case", "warm", "--out", csvPath], out _)!), 2);
        Expect("write run: an unknown case is a usage error", RunCommand.Execute(Options.Parse(["--target", "write", "--exe", fake, "--case", "thousand", "--out", csvPath], out _)!), 2);
        Expect("write run: a missing test folder is a usage error", RunCommand.Execute(Options.Parse(["--target", "write", "--exe", fake, "--case", "warm", "--testdata", nope, "--out", csvPath], out _)!), 2);
        Expect("write run: the second case needs both files", RunCommand.Execute(Options.Parse(["--target", "write", "--exe", fake, "--case", "second", "--testdata", nope, "--out", csvPath], out _)!), 2);
        Expect("write run: the engine without its executable is a usage error", RunCommand.Execute(Options.Parse(["--target", "write", "--exe", Path.Combine(folder, "gone.exe"), "--case", "engine", "--out", csvPath], out _)!), 2);
        Expect("write run: the engine without the thesis is a usage error", RunCommand.Execute(Options.Parse(["--target", "write", "--exe", fake, "--case", "engine", "--testdata", nope, "--out", csvPath], out _)!), 2);

        // The engine case end to end with a stand-in benchmark: one row write/engine with the median of the benchmark.
        var testdata = Path.Combine(folder, "corpus");
        Directory.CreateDirectory(Path.Combine(testdata, "thesis"));
        File.WriteAllBytes(Path.Combine(testdata, "thesis", "thesis.docx"), new byte[4]);
        var engine = FakeEngine(folder, "engine", "82.5");
        Expect("write run: the engine case with a stand-in benchmark exits 0", RunCommand.Execute(Options.Parse(["--target", "write", "--exe", engine, "--case", "engine", "--testdata", testdata, "--machine", "pc", "--out", csvPath], out _)!), 0);
        Expect("write run: the engine CSV is one row with the median", File.Exists(csvPath) ? string.Join('|', File.ReadAllLines(csvPath)) : "-", $"{Lines.CsvHeader}|pc,write,engine,1,82.5,ms");
        var broken = FakeEngine(folder, "engine-broken", "x");
        Expect("write run: an unreadable benchmark median fails the run", RunCommand.Execute(Options.Parse(["--target", "write", "--exe", broken, "--case", "engine", "--testdata", testdata, "--out", csvPath], out _)!), 1);

        // The production table: the app rows of the owner's runs of 2026-11-21, the fixed engine limit of the Linux laptop (100 ms = budget 80 x 1.25) and the fixed typing and format limits.
        Expect("write limits: linux engine is budget 80 x 1.25 = 100 ms", CheckCommand.LimitOf(CheckCommand.WriteTable, "linux", "engine"), 100.0);
        Expect("write limits: linux holds the app rows, the engine, typing, format, structure, sections, objects, gesture, fields, settle and the four find metrics and review", string.Join(',', CheckCommand.WriteTable["linux"].Keys), "cold,warm,thesis,second,scroll,memory,size,zip,engine,typing,format,structure,sections,objects,gesture,fields,settle,find-first,find-next,find-replace-all,find-link,review,comments,spell");
        Expect("write limits: windows and macos hold the same without the engine", string.Join('|', CheckCommand.WriteTable["windows"].Keys.Concat(CheckCommand.WriteTable["macos"].Keys.Where(k => k is not ("app" or "dmg")))), string.Join('|', Enumerable.Repeat("cold|warm|thesis|second|scroll|memory|size|zip|typing|format|structure|sections|objects|gesture|fields|settle|find-first|find-next|find-replace-all|find-link|review|comments|spell", 2)));
Expect("write limits: the app rows are the medians of 2026-11-21 rounded up, limit = budget x 1.25", string.Join(' ', new[] { "windows", "linux", "macos" }.Select(p => string.Join(',', new[] { "cold", "warm", "thesis", "second", "scroll", "memory", "size", "zip" }.Select(k => CheckCommand.LimitOf(CheckCommand.WriteTable, p, k)?.ToString(CultureInfo.InvariantCulture))))), "337.5,337.5,350,25,25,143.75,91.25,35 350,337.5,375,62.5,25,262.5,83.75,36.25 912.5,1000,1000,100,25,193.75,86.25,37.5");
        Expect("write limits: the macOS bundle and image budgets are 83 and 38 MiB (limits 103.75 and 47.5)", string.Join(',', new[] { "app", "dmg" }.Select(k => CheckCommand.LimitOf(CheckCommand.WriteTable, "macos", k)?.ToString(CultureInfo.InvariantCulture) ?? "(none)")), "103.75,47.5");
        Expect("write limits: only macOS has a bundle and an image limit", new[] { "windows", "linux" }.All(p => CheckCommand.LimitOf(CheckCommand.WriteTable, p, "app") is null && CheckCommand.LimitOf(CheckCommand.WriteTable, p, "dmg") is null), true);
        Expect("write limits: typing is a fixed 16 ms on every platform (budget 12.8 x 1.25)", new[] { "windows", "linux", "macos" }.Select(p => CheckCommand.LimitOf(CheckCommand.WriteTable, p, "typing")).All(l => l == 16.0), true);
        Expect("write limits: the typing budget constant", CheckCommand.TypingBudget, 12.8);
        Expect("TheFormatCaseIsJudgedAgainst16Ms: format is a fixed 16 ms on every platform (budget 12.8 x 1.25)", new[] { "windows", "linux", "macos" }.Select(p => CheckCommand.LimitOf(CheckCommand.WriteTable, p, "format")).All(l => l == 16.0), true);
        Expect("TheFormatCaseIsJudgedAgainst16Ms: the format budget constant", CheckCommand.FormatBudget, 12.8);
        Expect("write limits: windows has every app limit and no engine limit", CheckCommand.WriteHasNoLimits("windows", "engine"), true);
        Expect("write limits: macos has every app limit and no engine limit", CheckCommand.WriteHasNoLimits("macos", "engine"), true);
        Expect("write limits: every platform has a limit for every app metric", new[] { "windows", "linux", "macos" }.Any(p => new[] { "cold", "warm", "thesis", "second", "scroll", "memory", "size", "zip" }.Any(k => CheckCommand.WriteHasNoLimits(p, k))), false);
        Expect("write limits: every platform has the typing limit", new[] { "windows", "linux", "macos" }.Any(p => CheckCommand.WriteHasNoLimits(p)), false);
        Expect("write limits: linux has the engine limit", CheckCommand.WriteHasNoLimits("linux", "engine"), false);
        Expect("write limits: linux has a size and a zip limit", CheckCommand.WriteHasNoLimits("linux", "size", "zip"), false);
        Expect("write limits: the engine limit is not an app limit on windows", CheckCommand.LimitOf(CheckCommand.WriteTable, "windows", "engine"), (double?)null);

        // check --target write against the production table: windows and macos judge every app row, typing and format (the engine has no limit there and is not judged), linux the engine as well.
        var csv = Path.Combine(folder, "w-in.csv");
        var summary = Path.Combine(folder, "summary.md");
        foreach (var platform in new[] { "windows", "macos" })
        {
            PdfCsv(csv, WriteRows(platform));
            Expect($"check write {platform} (recorded): the typing row at its limit exits 0", CheckCommand.Execute(Options.Parse(["--target", "write", "--platform", platform, "--in", csv], out _)!), 0);
            Expect($"check write {platform} (recorded): every row but the engine is judged", string.Join(',', CheckCommand.EvaluateWrite(platform, WriteRows(platform)).Where(r => r.Verdict == "ok").Select(r => r.Key)), "cold,warm,thesis,second,scroll,memory,size,zip,typing,format,structure,sections,objects,gesture,fields,settle,find-first,find-next,find-replace-all,find-link,review,comments,spell");
            PdfCsv(csv, WriteRows(platform, "typing", 0.1));
            Expect($"check write {platform} (recorded): a typing row 0.1 ms above 16 exits 1", CheckCommand.Execute(Options.Parse(["--target", "write", "--platform", platform, "--in", csv], out _)!), 1);
            PdfCsv(csv, WriteRows(platform, without: "typing"));
            Expect($"check write {platform} (recorded): no typing row exits 1", CheckCommand.Execute(Options.Parse(["--target", "write", "--platform", platform, "--in", csv], out _)!), 1);
        }

        Expect("check write: a typing row above 16 ms is FAIL (over)", CheckCommand.EvaluateWrite("windows", WriteRows("windows", "typing", 0.1)).First(r => r.Key == "typing").Verdict, "over");
        Expect("check write: a typing row at 16 ms is ok", CheckCommand.EvaluateWrite("windows", WriteRows("windows")).First(r => r.Key == "typing").Verdict, "ok");
        Expect("check write: the typing metric is the worst case, the median of its launches", CheckCommand.EvaluateWrite("windows", WriteRows("windows")).First(r => r.Key == "typing").Measured, 16.0);
        Expect("TheFormatCaseIsJudgedAgainst16Ms: a format row above 16 ms is FAIL (over)", CheckCommand.EvaluateWrite("windows", WriteRows("windows", "format", 0.1)).First(r => r.Key == "format").Verdict, "over");
        Expect("TheFormatCaseIsJudgedAgainst16Ms: a format row at 16 ms is ok and the worst case of the launches' medians", CheckCommand.EvaluateWrite("windows", WriteRows("windows")).First(r => r.Key == "format").Measured, 16.0);
        Expect("TheFormatCaseIsJudgedAgainst16Ms: no format row is missing, not a pass", CheckCommand.EvaluateWrite("windows", WriteRows("windows", without: "format")).First(r => r.Key == "format").Verdict, "missing");
        Expect("TheFormatCaseIsJudgedAgainst16Ms: a typing row does not count as a format row", CheckCommand.WorstFormatP95([new("pc", "write", "typing", "a-page-p95", 3, "ms"), new("pc", "write", "format", "format-word/a-page-median", 99, "ms")]), (double?)null);
        Expect("TheFormatCaseIsJudgedAgainst16Ms: the typing rows with the pane open are typing rows (judged as typing)", CheckCommand.WorstTypingP95([new("pc", "write", "typing", "middle-page-p95", 3, "ms"), new("pc", "write", "typing", "pane-middle-page-p95", 9, "ms")]), 9.0);
        Expect("check write: the median rows and the first-edit rows are never judged", CheckCommand.WorstTypingP95([new("pc", "write", "typing", "middle-page-median", 99, "ms"), new("pc", "write", "typing-first", "after-open-page", 99, "ms")]), (double?)null);
        Expect("check write: the worst p95 of two cases", CheckCommand.WorstTypingP95([new("pc", "write", "typing", "a-page-p95", 3, "ms"), new("pc", "write", "typing", "b-page-p95", 7, "ms")]), 7.0);
        PdfCsv(csv, WriteRows("linux"));
        Expect("check write linux (recorded): the engine row at 100 ms exits 0", CheckCommand.Execute(Options.Parse(["--target", "write", "--platform", "linux", "--in", csv], out _)!), 0);
        PdfCsv(csv, WriteRows("linux", "engine", 0.1));
        Expect("check write linux (recorded): the engine row 0.1 ms above 100 exits 1", CheckCommand.Execute(Options.Parse(["--target", "write", "--platform", "linux", "--in", csv], out _)!), 1);
        PdfCsv(csv, WriteRows("linux", without: "engine"));
        Expect("check write linux (recorded): a missing engine row exits 1", CheckCommand.Execute(Options.Parse(["--target", "write", "--platform", "linux", "--in", csv], out _)!), 1);
        Expect("check write linux (recorded): every metric is judged", CheckCommand.EvaluateWrite("linux", WriteRows("linux")).Count(r => r.Verdict == "not judged"), 0);

        // An empty table never passes, on any platform.
        CheckCommand.WriteTableForTests = new() { ["windows"] = [], ["linux"] = [], ["macos"] = [] };
        PdfCsv(csv, WriteRows("windows"));
        foreach (var platform in new[] { "windows", "linux", "macos" })
        {
            Expect($"check write {platform}: an empty table exits 2", CheckCommand.Execute(Options.Parse(["--target", "write", "--platform", platform, "--in", csv, "--summary", summary], out _)!), 2);
        }

        var text = File.Exists(summary) ? File.ReadAllText(summary) : string.Empty;
        Expect("check write: the summary names the missing limits", text.Contains(CheckCommand.NoWriteLimits, StringComparison.Ordinal), true);
        Expect("check write: the summary still has the medians", text.Contains("| thesis first page (ms) |", StringComparison.Ordinal), true);

        // The verdict logic with the test table.
        CheckCommand.WriteTableForTests = WriteTestTable();
        try
        {
            Expect("write limits (test table): windows cold", CheckCommand.LimitOf(CheckCommand.WriteTable, "windows", "cold"), 125.0);
            foreach (var platform in new[] { "windows", "linux", "macos" })
            {
                Expect($"check write {platform}: every value exactly at its limit passes", CheckCommand.ExitCode(CheckCommand.EvaluateWrite(platform, WriteRows(platform))), 0);
                Expect($"check write {platform}: verdicts at the limit are ok", CheckCommand.EvaluateWrite(platform, WriteRows(platform)).All(r => r.Verdict == "ok"), true);
                foreach (var key in s_writeKeys)
                {
                    var over = CheckCommand.EvaluateWrite(platform, WriteRows(platform, key, 0.1));
                    Expect($"check write {platform}: {key} 0.1 above its limit fails", CheckCommand.ExitCode(over), 1);
                    Expect($"check write {platform}: only {key} is over", string.Join(',', over.Where(r => r.Verdict == "over").Select(r => r.Key)), key);
                    Expect($"check write {platform}: {key} 0.1 below its limit passes", CheckCommand.ExitCode(CheckCommand.EvaluateWrite(platform, WriteRows(platform, key, -0.1))), 0);
                    var gone = CheckCommand.EvaluateWrite(platform, WriteRows(platform, without: key));
                    Expect($"check write {platform}: a missing {key} fails", string.Join(',', gone.Where(r => r.Verdict == "missing").Select(r => r.Key)), key);
                }
            }

            Expect("check write: the scroll metric is the p99 of the rows, not the maximum", CheckCommand.EvaluateWrite("windows", WriteRows("windows")).First(r => r.Key == "scroll").Measured, 37.5);
            PdfCsv(csv, WriteRows("windows"));
            Expect("check command write: CSVs at the limit exit 0", CheckCommand.Execute(Options.Parse(["--target", "write", "--platform", "windows", "--in", csv], out _)!), 0);
            PdfCsv(csv, WriteRows("windows", "warm", 0.1));
            Expect("check command write: a value 0.1 above exits 1", CheckCommand.Execute(Options.Parse(["--target", "write", "--platform", "windows", "--in", csv], out _)!), 1);
            PdfCsv(csv, WriteRows("windows"));
            Expect("check command write: rows of the Write app do not count for the PDF app", CheckCommand.Execute(Options.Parse(["--target", "pdf", "--platform", "windows", "--in", csv], out _)!), 1);

            // A half-filled table never passes: one app row set, the other app rows unrecorded (exit 1); engine without a limit stays not judged.
            CheckCommand.WriteTableForTests = new() { ["windows"] = new() { ["cold"] = 100 }, ["linux"] = [], ["macos"] = [] };
            var partial = CheckCommand.EvaluateWrite("windows", WriteRows("windows"));
            Expect("check write: with one app row set, the other app metrics are unrecorded", string.Join(',', partial.Where(r => r.Verdict == "unrecorded").Select(r => r.Key)), "warm,thesis,second,scroll,memory,size,zip");
            CheckCommand.WriteTableForTests = new() { ["windows"] = new() { ["typing"] = CheckCommand.TypingBudget }, ["linux"] = [], ["macos"] = [] };
            Expect("check write: a typing limit alone is no app row, the app metrics are not judged (every other metric, sections included: it is a fixed limit and no app row)", CheckCommand.EvaluateWrite("windows", WriteRows("windows")).Count(r => r.Verdict == "not judged"), s_writeKeys.Length - 1);
            CheckCommand.WriteTableForTests = new() { ["windows"] = new() { ["format"] = CheckCommand.FormatBudget }, ["linux"] = [], ["macos"] = [] };
            Expect("TheFormatCaseIsJudgedAgainst16Ms: a format limit alone is no app row, the app metrics are not judged", CheckCommand.EvaluateWrite("windows", WriteRows("windows")).Count(r => r.Verdict == "not judged"), s_writeKeys.Length - 1);
            Expect("TheFormatCaseIsJudgedAgainst16Ms: a format limit alone judges the format row", CheckCommand.EvaluateWrite("windows", WriteRows("windows")).First(r => r.Key == "format").Verdict, "ok");
            Expect("TheFormatCaseIsJudgedAgainst16Ms: a format limit alone, a format row above it is over", CheckCommand.EvaluateWrite("windows", WriteRows("windows", "format", 0.1)).First(r => r.Key == "format").Verdict, "over");
            CheckCommand.WriteTableForTests = new() { ["windows"] = new() { ["cold"] = 100 }, ["linux"] = [], ["macos"] = [] };
            Expect("check write: engine and typing without a limit stay not judged next to an app row", string.Join(',', partial.Where(r => r.Verdict == "not judged").Select(r => r.Key)), "engine,typing,format,structure,sections,objects,gesture,fields,settle,find-first,find-next,find-replace-all,find-link,review,comments,spell");
            Expect("check write: a half-filled table exits 1", CheckCommand.ExitCode(partial), 1);
            PdfCsv(csv, WriteRows("windows"));
            Expect("check command write: a half-filled table exits 1", CheckCommand.Execute(Options.Parse(["--target", "write", "--platform", "windows", "--in", csv], out _)!), 1);
            Expect("check write: the judged metric is ok at its limit", CheckCommand.EvaluateWrite("windows", WriteRows("windows")).First(r => r.Key == "cold").Verdict, "ok");
            Expect("check write: the judged metric still can fail", CheckCommand.EvaluateWrite("windows", WriteRows("windows", "cold", 0.1)).First(r => r.Key == "cold").Verdict, "over");

            // No app row on the platform and an engine limit (the recorded state of linux): the engine is judged, the app metrics are not judged, exit 0 at the limit.
            CheckCommand.WriteTableForTests = new() { ["windows"] = [], ["linux"] = new() { ["engine"] = 80 }, ["macos"] = [] };
            var engineOnly = CheckCommand.EvaluateWrite("linux", WriteRows("linux"));
            Expect("check write: engine only, the engine is judged ok", engineOnly.First(r => r.Key == "engine").Verdict, "ok");
            Expect("check write: engine only, the app metrics are not judged", engineOnly.Count(r => r.Verdict == "not judged"), s_writeKeys.Length - 1);
            Expect("check write: engine only, exit 0 at the limit", CheckCommand.ExitCode(engineOnly), 0);
            Expect("check write: engine only, exit 1 above the limit", CheckCommand.ExitCode(CheckCommand.EvaluateWrite("linux", WriteRows("linux", "engine", 0.1))), 1);

            // All app rows: as before (the test table has every metric).
            CheckCommand.WriteTableForTests = WriteTestTable();
            Expect("check write: all rows set, no metric is unrecorded or not judged", CheckCommand.EvaluateWrite("linux", WriteRows("linux")).Count(r => r.Verdict is "unrecorded" or "not judged"), 0);

            CheckCommand.WriteTableForTests = WriteTestTable();
            WriteSizeCheckTests();
        }
        finally
        {
            CheckCommand.WriteTableForTests = null;
        }

        Expect("write limits: the test table is gone again", CheckCommand.LimitOf(CheckCommand.WriteTable, "linux", "engine"), 100.0);
        Directory.Delete(folder, recursive: true);
    }

    /// <summary>The typing case: the lines of the app parse (also under de-DE), a run with a case missing is refused, the rows carry the median and the 95th percentile.</summary>
    private static void TypingTests()
    {
        Expect("parse typing line", Lines.TryParseTyping("typing case=page-break view=writing n=100 median-ms=1.25 p95-ms=3.50 max-ms=9.00", out var name, out var view, out var median, out var p95, out var max) ? string.Create(CultureInfo.InvariantCulture, $"{name}|{view}|{median}|{p95}|{max}") : "-", "page-break|writing|1.25|3.5|9");
        Expect("parse typing line with the extra record fields", Lines.TryParseTyping("typing case=header view=page n=100 median-ms=1.25 p95-ms=3.50 max-ms=9.00 handler-median-ms=0.50 frame-median-ms=17.00 frame-p95-ms=18.00", out _, out _, out var m2, out var p2, out _) ? string.Create(CultureInfo.InvariantCulture, $"{m2}|{p2}") : "-", "1.25|3.5");
        Expect("parse typing line without a value", Lines.TryParseTyping("typing case=a view=page n=1 median-ms=x p95-ms=1 max-ms=1", out _, out _, out _, out _, out _), false);
        Expect("parse typing line of another kind", Lines.TryParseTyping("typing-first when=after-open view=page ms=3.00", out _, out _, out _, out _, out _), false);
        Expect("parse typing-first line", Lines.TryParseTypingFirst("typing-first when=after-switch view=writing ms=12.50", out var when, out var firstView, out var ms) ? string.Create(CultureInfo.InvariantCulture, $"{when}|{firstView}|{ms}") : "-", "after-switch|writing|12.5");
        Expect("parse typing-first line without a value", Lines.TryParseTypingFirst("typing-first when=after-open view=page ms=", out _, out _, out _), false);

        var background = "typing-background n=50 incomplete=7 median-ms=2.50 p95-ms=9.00 max-ms=12.00 lease-median-ms=0.75 lease-p95-ms=4.00 lease-max-ms=5.00 incomplete-median-ms=6.50 incomplete-max-ms=12.00";
        Expect("parse typing-background line", Lines.TryParseTypingBackground(background, out var bg) ? string.Create(CultureInfo.InvariantCulture, $"{bg["n"]}|{bg["incomplete"]}|{bg["median-ms"]}|{bg["lease-p95-ms"]}|{bg["incomplete-max-ms"]}") : "-", "50|7|2.5|4|12");
        Expect("parse typing-background line without a field", Lines.TryParseTypingBackground("typing-background n=50 incomplete=7 median-ms=2.50", out _), false);
        Expect("parse typing-background line with a bad value", Lines.TryParseTypingBackground(background.Replace("p95-ms=9.00", "p95-ms=x", StringComparison.Ordinal), out _), false);
        Expect("parse typing-background: a typing row is not one", Lines.TryParseTypingBackground("typing case=a view=page n=1 median-ms=1 p95-ms=1 max-ms=1", out _), false);

        var output = new StringBuilder("first-page\n");
        output.Append("typing-first when=after-open view=page ms=9.00\ntyping-first when=after-switch view=writing ms=20.00\n");
        foreach (var v in WriteRun.TypingViews)
        {
            foreach (var c in WriteRun.TypingCases)
            {
                output.Append(CultureInfo.InvariantCulture, $"typing case={c} view={v} n=100 median-ms=1.00 p95-ms=2.00 max-ms=3.00\n");
            }
        }

        var rows = WriteRun.ParseTyping(output.ToString(), out var error);
        Expect("typing rows: a full run parses", error, (string?)null);
        Expect("typing rows: 16 cases x (median, p95) and 2 first-edit rows", rows?.Count, 34);
        Expect("typing rows: the row names", string.Join('|', rows!.Take(4).Select(r => $"{r.Case}/{r.Run}")), "typing-first/after-open-page|typing-first/after-switch-writing|typing/middle-page-median|typing/middle-page-p95");

        var without = string.Join('\n', output.ToString().Split('\n').Where(l => !l.StartsWith("typing case=footnote view=writing", StringComparison.Ordinal)));
        Expect("typing rows: a run with a case missing is refused", WriteRun.ParseTyping(without, out var missing), null);
        Expect("typing rows: the refusal names the case and view", missing, "the typing run printed no row for footnote-writing");
        Expect("typing rows: no output is refused", WriteRun.ParseTyping("first-page\n", out _), null);

        // The run with the pane open: the same lines, the rows carry the prefix pane- (so the worst p95 of typing holds them).
        var pane = WriteRun.ParseTyping(output.ToString(), out _, "pane-");
        Expect("typing-pane rows: the row names", string.Join('|', pane!.Skip(2).Take(2).Select(r => $"{r.Case}/{r.Run}")), "typing/pane-middle-page-median|typing/pane-middle-page-p95");
        var paneOutput = output.ToString() + "typing-refresh case=middle view=page n=1 ms=3.25 window-ms=1.00 pane-ms=2.25"+"\n";
        var paneWithRefresh = WriteRun.ParseTyping(paneOutput, out _, "pane-");
        Expect("typing-pane rows: the refresh row is its own family, recorded", string.Join('|', paneWithRefresh!.Where(r => r.Case == "typing-refresh").Select(r => string.Create(CultureInfo.InvariantCulture, $"{r.Case}/{r.Run}/{r.Value}"))), "typing-refresh/pane-middle-page-ms/3.25");
        Expect("typing-pane rows: first-edit rows carry the prefix", string.Join('|', pane!.Where(r => r.Case == "typing-first").Select(r => r.Run)), "pane-after-open-page|pane-after-switch-writing");
        Expect("typing-pane rows: a refresh row is no typing row and the judged typing metric ignores it", CheckCommand.WorstTypingP95([new("pc", "write", "typing-refresh", "pane-middle-page-ms", 99, "ms")]), (double?)null);
        Expect("parse typing line: a refresh line is not one", Lines.TryParseTyping("typing-refresh case=a view=page n=1 ms=1 window-ms=1 pane-ms=0", out _, out _, out _, out _, out _), false);
        var splitLine = "typing case=middle view=page n=3 median-ms=8.00 p95-ms=25.00 max-ms=26.00 handler-median-ms=0.50 frame-median-ms=17.00 frame-p95-ms=33.00 render-median-ms=1.25 render-p95-ms=2.50 draw-median-ms=6.25 draw-p95-ms=22.50";
        var splitRows = WriteRun.ParseTyping(string.Join((char)10, WriteRun.TypingCases.SelectMany(c => WriteRun.TypingViews.Select(v => splitLine.Replace("case=middle", $"case={c}").Replace("view=page", $"view={v}")))), out _, "pane-");
        Expect("typing split: the words of a line become recorded rows of their own family", string.Join('|', splitRows!.Where(r => r.Case == "typing-split" && r.Run.StartsWith("pane-middle-page-", StringComparison.Ordinal)).Select(r => string.Create(CultureInfo.InvariantCulture, $"{r.Run}={r.Value}"))), "pane-middle-page-handler-median-ms=0.5|pane-middle-page-frame-median-ms=17|pane-middle-page-frame-p95-ms=33|pane-middle-page-render-median-ms=1.25|pane-middle-page-render-p95-ms=2.5|pane-middle-page-draw-median-ms=6.25|pane-middle-page-draw-p95-ms=22.5");
        Expect("typing split: it is no typing row and the judged typing metric ignores it", CheckCommand.WorstTypingP95([new("pc", "write", "typing-split", "pane-middle-page-draw-p95-ms", 99, "ms")]), (double?)null);
        Expect("typing split: the phase words of the handler are recorded", string.Join('|', Lines.TypingSplit(splitLine + " ph-lease-median-ms=0.10 ph-lease-p95-ms=0.20 ph-layout-median-ms=4.50 ph-layout-p95-ms=9.00 ph-rest-median-ms=1.00 ph-rest-p95-ms=2.00 ph-other-median-ms=7").Skip(7).Select(r => string.Create(CultureInfo.InvariantCulture, $"{r.Key}={r.Value}"))), "ph-lease-median-ms=0.1|ph-lease-p95-ms=0.2|ph-layout-median-ms=4.5|ph-layout-p95-ms=9|ph-rest-median-ms=1|ph-rest-p95-ms=2");
        Expect("typing split: the allocation and collection words of the handler are recorded", string.Join('|', Lines.TypingSplit(splitLine + " alloc-median-kb=1.50 alloc-p95-kb=9.00 gc0=4 gc1=2 gc2=1 gc-pause-ms=0.25").Skip(7).Select(r => string.Create(CultureInfo.InvariantCulture, $"{r.Key}={r.Value}"))), "alloc-median-kb=1.5|alloc-p95-kb=9|gc0=4|gc1=2|gc2=1|gc-pause-ms=0.25");
        Expect("typing split: a line without the words gives none",Lines.TypingSplit("typing case=a view=page n=1 median-ms=1 p95-ms=1 max-ms=1").Count, 0);
        // The typing run during snapshots: the same typing rows under their own case (judged as typing), the snapshot line as recorded rows.
        var snapshotOutput = output.ToString() + "snapshot n=12 lease-median-ms=4.50 lease-max-ms=9.25 total-median-ms=80.00 total-max-ms=120.50\n";
        var snap = WriteRun.ParseTypingSnapshot(snapshotOutput, out var snapError);
        Expect("typing-snapshot rows: parse", snapError, (string?)null);
        Expect("typing-snapshot rows: the row names", string.Join('|', snap!.Skip(2).Take(2).Select(r => $"{r.Case}/{r.Run}")), "typing-snapshot/middle-page-median|typing-snapshot/middle-page-p95");
        Expect("typing-snapshot rows: first-edit rows are their own", string.Join('|', snap!.Where(r => r.Case == "typing-first").Select(r => r.Run)), "snapshot-after-open-page|snapshot-after-switch-writing");
        Expect("typing-snapshot rows: the lease and total rows", string.Join('|', snap!.Where(r => r.Case == "snapshot").Select(r => string.Create(CultureInfo.InvariantCulture, $"{r.Run}={r.Value}"))), "lease-ms=4.5|lease-max-ms=9.25|total-ms=80|total-max-ms=120.5|count=12");
        var extras = WriteRun.ParseTypingSnapshot(output.ToString() + "snapshot n=12 lease-median-ms=1 lease-max-ms=2 total-median-ms=3 total-max-ms=4 blocks=10 blocks-written-median=1 blocks-written-max=10 whole-passes=1 gc0=5 gc1=2 gc2=1 gc-pause-ms=7\n", out _);
        Expect("typing-snapshot rows: the optional record fields are rows", string.Join('|', extras!.Where(r => r.Case == "snapshot").Skip(5).Select(r => $"{r.Run}={r.Value}")), "blocks=10|blocks-written-median=1|blocks-written-max=10|whole-passes=1|gc0=5|gc1=2|gc2=1|gc-pause-ms=7");
        Expect("typing-snapshot rows: a run without a snapshot line is refused", WriteRun.ParseTypingSnapshot(output.ToString(), out var noSnap), null);
        Expect("typing-snapshot rows: the refusal says why", noSnap, "the typing-snapshot run printed no readable snapshot line (no copy was written)");
        Expect("typing-snapshot rows: a run with no copy (n=0) is refused", WriteRun.ParseTypingSnapshot(output.ToString() + "snapshot n=0 lease-median-ms=0 lease-max-ms=0 total-median-ms=0 total-max-ms=0\n", out _), null);
        Expect("typing-snapshot: the arguments", string.Join(' ', WriteRun.Arguments("typing-snapshot", "s.json", "t")), $"--measure-typing-snapshot --settings-file s.json {Path.Combine("t", "thesis/thesis.docx")}");
        Expect("TypingSnapshotRowsCountIntoTheTypingMetric: the worst p95 holds the snapshot rows", CheckCommand.WorstTypingP95([new("pc", "write", "typing", "a-page-p95", 3, "ms"), new("pc", "write", "typing-snapshot", "a-page-p95", 12, "ms")]), 12.0);
        Expect("TypingSnapshotRowsCountIntoTheTypingMetric: a typing row and a snapshot row of one case are two cases", CheckCommand.WorstTypingP95([new("pc", "write", "typing", "a-page-p95", 20, "ms"), new("pc", "write", "typing-snapshot", "a-page-p95", 3, "ms")]), 20.0);
        Expect("TypingSnapshotRowsCountIntoTheTypingMetric: a snapshot row above 16 ms fails the typing check", CheckCommand.EvaluateWrite("windows", [.. WriteRows("windows"), new("pc", "write", "typing-snapshot", "a-page-p95", 16.1, "ms")]).First(r => r.Key == "typing").Verdict, "over");
        Expect("TypingSnapshotRowsCountIntoTheTypingMetric: the snapshot median rows are not judged", CheckCommand.WorstTypingP95([new("pc", "write", "typing-snapshot", "a-page-median", 99, "ms")]), (double?)null);
        Expect("LeaseRowsAreNeverJudged: lease and total rows do not move the typing metric", CheckCommand.WorstTypingP95([new("pc", "write", "typing", "a-page-p95", 3, "ms"), new("pc", "write", "snapshot", "lease-ms", 99, "ms"), new("pc", "write", "snapshot", "total-ms", 999, "ms")]), 3.0);
        Expect("LeaseRowsAreNeverJudged: huge lease and total rows leave every verdict as it was", string.Join(',', CheckCommand.EvaluateWrite("windows", [.. WriteRows("windows"), new("pc", "write", "snapshot", "lease-ms", 9999, "ms"), new("pc", "write", "snapshot", "total-ms", 9999, "ms")]).Select(r => r.Verdict)), string.Join(',', CheckCommand.EvaluateWrite("windows", WriteRows("windows")).Select(r => r.Verdict)));
        Expect("typing-pane: the arguments", string.Join(' ', WriteRun.Arguments("typing-pane", "s.json", "t")), $"--measure-typing-pane --settings-file s.json {Path.Combine("t", "thesis/thesis.docx")}");

        // The format run: one line per kind, place and view, every one required.
        Expect("parse format line", Lines.TryParseFormat("format case=format-word/middle view=writing n=100 median-ms=1.25 p95-ms=3.50 max-ms=9.00 handler-median-ms=0.50 frame-median-ms=17.00 frame-p95-ms=18.00", out var fname, out var fview, out var fmedian, out var fp95, out _) ? string.Create(CultureInfo.InvariantCulture, $"{fname}|{fview}|{fmedian}|{fp95}") : "-", "format-word/middle|writing|1.25|3.5");
        var formatSplitLine = "format case=format-word/middle view=page n=100 median-ms=1.25 p95-ms=3.50 max-ms=9.00 handler-median-ms=0.50 frame-median-ms=17.00 frame-p95-ms=18.00 render-median-ms=0.10 render-p95-ms=0.20 draw-median-ms=0.30 draw-p95-ms=0.40 ph-layout-median-ms=2.50 ph-layout-p95-ms=5.00";
        var formatSplitRows = WriteRun.ParseFormat(string.Join((char)10, WriteRun.FormatKinds.SelectMany(k => WriteRun.TypingCases.SelectMany(pl => WriteRun.TypingViews.Select(v => formatSplitLine.Replace("format-word/middle", $"{k}/{pl}").Replace("view=page", $"view={v}"))))), out _);
        Expect("format split: the words of a line become recorded rows of their own family", string.Join('|', formatSplitRows!.Where(r => r.Case == "format-split" && r.Run.StartsWith("format-word/middle-page-ph-", StringComparison.Ordinal)).Select(r => string.Create(CultureInfo.InvariantCulture, $"{r.Run}={r.Value}"))), "format-word/middle-page-ph-layout-median-ms=2.5|format-word/middle-page-ph-layout-p95-ms=5");
        Expect("format split: it is no format row and the judged format metric ignores it", CheckCommand.WorstFormatP95([new("pc", "write", "format-split", "format-word/middle-page-draw-p95-ms", 99, "ms")]), (double?)null);
        Expect("parse format line: a typing row is not one", Lines.TryParseFormat("typing case=a view=page n=1 median-ms=1 p95-ms=1 max-ms=1", out _, out _, out _, out _, out _), false);
        Expect("parse typing line: a format row is not one", Lines.TryParseTyping("format case=a view=page n=1 median-ms=1 p95-ms=1 max-ms=1", out _, out _, out _, out _, out _), false);
        var formatOutput = new StringBuilder("first-page\n");
        foreach (var v in WriteRun.TypingViews)
        {
            foreach (var k in WriteRun.FormatKinds)
            {
                foreach (var c in WriteRun.TypingCases)
                {
                    formatOutput.Append(CultureInfo.InvariantCulture, $"format case={k}/{c} view={v} n=100 median-ms=1.00 p95-ms=2.00 max-ms=3.00\n");
                }
            }
        }

        var formatRows = WriteRun.ParseFormat(formatOutput.ToString(), out var formatError);
        Expect("format rows: a full run parses", formatError, (string?)null);
        Expect("format rows: 32 cases x (median, p95)", formatRows?.Count, 64);
        Expect("format rows: the row names", string.Join('|', formatRows!.Take(2).Select(r => $"{r.Case}/{r.Run}")), "format/format-word/middle-page-median|format/format-word/middle-page-p95");
        var withoutFormat = string.Join('\n', formatOutput.ToString().Split('\n').Where(l => !l.StartsWith("format case=format-paragraph/footer view=writing", StringComparison.Ordinal)));
        Expect("format rows: a run with a case missing is refused", WriteRun.ParseFormat(withoutFormat, out var formatMissing), null);
        Expect("format rows: the refusal names the case and view", formatMissing, "the format run printed no row for format-paragraph/footer-writing");
        Expect("format rows: no output is refused", WriteRun.ParseFormat("first-page\n", out _), null);
        Expect("format: the arguments", string.Join(' ', WriteRun.Arguments("format", "s.json", "t")), $"--measure-format --settings-file s.json {Path.Combine("t", "thesis/thesis.docx")}");

        // The structure run: one line per case, every one required; the moves feed the judged metric structure.
        var structureLine = "structure case=move-first-to-last view=page n=20 median-ms=40.00 p95-ms=60.00 max-ms=70.00 handler-median-ms=30.00 frame-median-ms=50.00 frame-p95-ms=70.00 render-median-ms=2.00 render-p95-ms=3.00 draw-median-ms=5.00 draw-p95-ms=6.00";
        var structureOutput = new StringBuilder("first-page\n");
        foreach (var n in WriteRun.StructureNames)
        {
            structureOutput.Append(CultureInfo.InvariantCulture, $"{structureLine.Replace("move-first-to-last", n)}\nstructure-refresh case={n} view=page n=1 ms=3.25\n");
        }

        var structureRows = WriteRun.ParseStructure(structureOutput.ToString(), out var structureError);
        Expect("structure rows: a full run parses", structureError, (string?)null);
        Expect("structure rows: the row names", string.Join('|', structureRows!.Take(2).Select(r => $"{r.Case}/{r.Run}")), "structure/move-first-to-last-median|structure/move-first-to-last-p95");
        Expect("structure rows: the split and the refresh are families of their own", string.Join('|', structureRows!.Where(r => r.Run.StartsWith("toggle-list-", StringComparison.Ordinal) && r.Case != "structure").Select(r => r.Case).Distinct()), "structure-split|structure-refresh");
        Expect("structure rows: no structure row is a format or typing row", CheckCommand.WorstFormatP95([.. structureRows!.Select(r => new BudgetsCommand.Row("pc", "write", r.Case, r.Run, r.Value, "ms"))]) is null && CheckCommand.WorstTypingP95([.. structureRows!.Select(r => new BudgetsCommand.Row("pc", "write", r.Case, r.Run, r.Value, "ms"))]) is null, true);
        Expect("structure rows: a run with a case missing is refused", WriteRun.ParseStructure(string.Join('\n', structureOutput.ToString().Split('\n').Where(l => !l.Contains("toggle-list", StringComparison.Ordinal))), out var structureMissing), null);
        Expect("structure rows: the refusal names the case", structureMissing, "the structure run printed no row for toggle-list");
        Expect("structure: the arguments", string.Join(' ', WriteRun.Arguments("structure", "s.json", "t")), $"--measure-structure --settings-file s.json {Path.Combine("t", "thesis/thesis.docx")}");
        var moveRows = structureRows!.Select(r => new BudgetsCommand.Row("pc", "write", r.Case, r.Run, r.Value, "ms")).ToList();
        Expect("structure: the worst move median", CheckCommand.WorstMoveMedian(moveRows), 40.0);
        Expect("structure: the seven cases in the order of the app (StructurePlaces.All; the bench has the first six)", string.Join(',', WriteRun.StructureNames), "move-first-to-last,move-middle,move-last-to-first,numbering-on,numbering-off,toggle-list,move-last-to-first-far-caret");
        Expect("structure: the far-caret move is recorded and never the worst move", CheckCommand.WorstMoveMedian([.. moveRows, new("pc", "write", "structure", "move-last-to-first-far-caret-median", 999, "ms")]), 40.0);
        Expect("structure: the numbering and list rows are not move rows", CheckCommand.WorstMoveMedian([new("pc", "write", "structure", "numbering-on-median", 99, "ms"), new("pc", "write", "structure", "toggle-list-median", 99, "ms")]), (double?)null);
        Expect("TheStructureCaseIsJudgedAgainst100Ms: the limit is a fixed 100 ms on every platform (budget 80 x 1.25)", new[] { "windows", "linux", "macos" }.Select(p => CheckCommand.LimitOf(CheckCommand.WriteTable, p, "structure")).All(l => l == 100.0), true);
        Expect("TheStructureCaseIsJudgedAgainst100Ms: the structure budget constant", CheckCommand.StructureBudget, 80.0);
        Expect("TheStructureCaseIsJudgedAgainst100Ms: a worst move median above 100 ms is over", CheckCommand.EvaluateWrite("windows", WriteRows("windows", "structure", 0.1)).First(r => r.Key == "structure").Verdict, "over");
        Expect("TheStructureCaseIsJudgedAgainst100Ms: a worst move median at 100 ms is ok, the far-caret, numbering and p95 rows do not count", CheckCommand.EvaluateWrite("windows", WriteRows("windows")).First(r => r.Key == "structure") is { Verdict: "ok", Measured: 100.0 }, true);
        Expect("TheStructureCaseIsJudgedAgainst100Ms: no structure row is missing, not a pass", CheckCommand.EvaluateWrite("windows", WriteRows("windows", without: "structure")).First(r => r.Key == "structure").Verdict, "missing");

        // The sections run (milestone 4.4b): one line per case, every one required; the metric sections is the worst median of the six, judged against a fixed 600 ms.
        var sectionsLine = "sections case=number-from-page-3 view=page n=20 median-ms=12.00 p95-ms=20.00 max-ms=25.00 handler-median-ms=8.00 frame-median-ms=30.00 frame-p95-ms=40.00 render-median-ms=2.00 render-p95-ms=3.00 draw-median-ms=2.00 draw-p95-ms=3.00";
        var sectionsOutput = new StringBuilder("first-page\n");
        foreach (var n in WriteRun.SectionsNames)
        {
            sectionsOutput.Append(CultureInfo.InvariantCulture, $"{sectionsLine.Replace("number-from-page-3", n)}\nsections-full case={n} view=page n=20 median-ms=410.50 max-ms=500.00\nsections-refresh case={n} view=page n=1 ms=3.25\n");
        }

        var sectionsRows = WriteRun.ParseSections(sectionsOutput.ToString(), out var sectionsError);
        Expect("sections rows: a full run parses", sectionsError, (string?)null);
        Expect("sections rows: the row names", string.Join('|', sectionsRows!.Take(2).Select(r => $"{r.Case}/{r.Run}")), "sections/number-from-page-3-median|sections/number-from-page-3-p95");
        Expect("sections rows: the split, the full layout and the refresh are families of their own", string.Join('|', sectionsRows!.Where(r => r.Run.StartsWith("insert-page-number-", StringComparison.Ordinal) && r.Case != "sections").Select(r => r.Case).Distinct()), "sections-split|sections-full|sections-refresh");
        Expect("sections rows: the full layout rows", string.Join('|', sectionsRows!.Where(r => r.Case == "sections-full" && r.Run.StartsWith("remove-marker-", StringComparison.Ordinal)).Select(r => string.Create(CultureInfo.InvariantCulture, $"{r.Run}={r.Value}"))), "remove-marker-median-ms=410.5|remove-marker-max-ms=500");
        Expect("sections rows: a run with a case missing is refused", WriteRun.ParseSections(string.Join('\n', sectionsOutput.ToString().Split('\n').Where(l => !l.Contains("remove-marker", StringComparison.Ordinal))), out var sectionsMissing), null);
        Expect("sections rows: the refusal names the case", sectionsMissing, "the sections run printed no row for remove-marker");
        Expect("sections rows: no sections row is a typing, format or structure row", CheckCommand.WorstTypingP95([.. sectionsRows!.Select(r => new BudgetsCommand.Row("pc", "write", r.Case, r.Run, r.Value, "ms"))]) is null && CheckCommand.WorstFormatP95([.. sectionsRows!.Select(r => new BudgetsCommand.Row("pc", "write", r.Case, r.Run, r.Value, "ms"))]) is null && CheckCommand.WorstMoveMedian([.. sectionsRows!.Select(r => new BudgetsCommand.Row("pc", "write", r.Case, r.Run, r.Value, "ms"))]) is null, true);
        Expect("sections: the arguments", string.Join(' ', WriteRun.Arguments("sections", "s.json", "t")), $"--measure-sections --settings-file s.json {Path.Combine("t", "thesis/thesis.docx")}");
        Expect("sections: the six cases in the order of the app (SectionPlaces.Names; the bench has the same six)", string.Join(',', WriteRun.SectionsNames), "number-from-page-3,appendix-prefix,remove-marker,page-setup-whole,page-setup-section,insert-page-number");
        var sectionsMetricRows = sectionsRows!.Select(r => new BudgetsCommand.Row("pc", "write", r.Case, r.Run, r.Value, "ms")).ToList();
        Expect("sections: the worst median of the six rows", CheckCommand.WorstSectionsMedian([.. sectionsMetricRows, new("pc", "write", "sections", "page-setup-whole-extra-median", 77, "ms"), new("pc", "write", "sections", "page-setup-whole-p95", 999, "ms")]), 77.0);
        Expect("sections: the median over the launches per row, then the largest", CheckCommand.WorstSectionsMedian([new("pc", "write", "sections", "a-median", 1, "ms"), new("pc", "write", "sections", "a-median", 9, "ms"), new("pc", "write", "sections", "a-median", 5, "ms"), new("pc", "write", "sections", "b-median", 4, "ms")]), 5.0);
        Expect("sections: no row, no value", CheckCommand.WorstSectionsMedian([new("pc", "write", "structure", "move-first-to-last-median", 999, "ms")]), (double?)null);
        Expect("TheSectionsCaseIsJudgedAgainst600Ms: the limit is a fixed 600 ms on every platform (budget 480 x 1.25)", new[] { "windows", "linux", "macos" }.Select(p => CheckCommand.LimitOf(CheckCommand.WriteTable, p, "sections")).All(l => l == 600.0), true);
        Expect("TheSectionsCaseIsJudgedAgainst600Ms: the sections budget constant", CheckCommand.SectionsBudget, 480.0);
        Expect("TheSectionsCaseIsJudgedAgainst600Ms: with its rows the metric is judged ok on every platform (its own 12 ms rows)", new[] { "windows", "linux", "macos" }.All(p => CheckCommand.EvaluateWrite(p, [.. WriteRows(p, without: "sections"), .. sectionsMetricRows]).First(r => r.Key == "sections") is { Verdict: "ok", Measured: 12.0 }), true);
        Expect("TheSectionsCaseIsJudgedAgainst600Ms: a worst median above 600 ms is over and fails the check", CheckCommand.EvaluateWrite("windows", WriteRows("windows", "sections", 0.1)).First(r => r.Key == "sections").Verdict, "over");
        Expect("TheSectionsCaseIsJudgedAgainst600Ms: a worst median at 600 ms is ok, the p95, full-layout and other rows do not count", CheckCommand.EvaluateWrite("windows", WriteRows("windows")).First(r => r.Key == "sections") is { Verdict: "ok", Measured: 600.0 }, true);
        Expect("TheSectionsCaseIsJudgedAgainst600Ms: a huge median fails the check (exit 1)", CheckCommand.ExitCode(CheckCommand.EvaluateWrite("windows", WriteRows("windows", "sections", 9999))), 1);
        Expect("TheSectionsCaseIsJudgedAgainst600Ms: no sections row is missing, not a pass", CheckCommand.EvaluateWrite("windows", WriteRows("windows", without: "sections")).First(r => r.Key == "sections").Verdict, "missing");
        Expect("sections: the other metrics are judged as before next to it", CheckCommand.EvaluateWrite("windows", [.. WriteRows("windows", "structure", 0.1), .. sectionsMetricRows]).First(r => r.Key == "structure").Verdict, "over");
        // The objects run (milestone 4.5a): one line per case, every one required; the metric objects is the worst median of the ten, judged against a fixed limit (budget 10 x 1.25).
        var objectsLine = "objects case=table-insert view=page n=20 median-ms=4.00 p95-ms=9.00 max-ms=12.00 handler-median-ms=3.00 frame-median-ms=20.00 frame-p95-ms=30.00 render-median-ms=1.00 render-p95-ms=2.00 draw-median-ms=0.50 draw-p95-ms=1.00";
        var objectsOutput = new StringBuilder("first-page\n");
        foreach (var n in WriteRun.ObjectsNames)
        {
            objectsOutput.Append(CultureInfo.InvariantCulture, $"{objectsLine.Replace("table-insert", n)}\nobjects-refresh case={n} view=page n=1 ms=2.50\n");
        }

        var objectsRows = WriteRun.ParseObjects(objectsOutput.ToString(), out var objectsError);
        Expect("objects rows: a full run parses", objectsError, (string?)null);
        Expect("objects rows: the row names", string.Join('|', objectsRows!.Take(2).Select(r => $"{r.Case}/{r.Run}")), "objects/table-insert-median|objects/table-insert-p95");
        Expect("objects rows: the split and the refresh are families of their own", string.Join('|', objectsRows!.Where(r => r.Run.StartsWith("footnote-delete-", StringComparison.Ordinal) && r.Case != "objects").Select(r => r.Case).Distinct()), "objects-split|objects-refresh");
        Expect("objects rows: a run with a case missing is refused", WriteRun.ParseObjects(string.Join('\n', objectsOutput.ToString().Split('\n').Where(l => !l.Contains("picture-paste", StringComparison.Ordinal))), out var objectsMissing), null);
        Expect("objects rows: the refusal names the case", objectsMissing, "the objects run printed no row for picture-paste");
        Expect("objects: the arguments", string.Join(' ', WriteRun.Arguments("objects", "s.json", "t")), $"--measure-objects --settings-file s.json {Path.Combine("t", "thesis/thesis.docx")}");
        Expect("objects: the ten cases in the order of the app (ObjectPlaces.Names; the bench has the same ten)", string.Join(',', WriteRun.ObjectsNames), "table-insert,table-add-row,table-merge,table-border-set,picture-insert,picture-paste,picture-resize,picture-float-move,footnote-insert,footnote-delete");
        var objectsMetricRows = objectsRows!.Select(r => new BudgetsCommand.Row("pc", "write", r.Case, r.Run, r.Value, "ms")).ToList();
        Expect("objects: the worst median of the ten rows", CheckCommand.WorstObjectsMedian([.. objectsMetricRows, new("pc", "write", "objects", "picture-paste-median", 7, "ms")]), 5.5);
        Expect("objects: the median over the launches per row, then the largest", CheckCommand.WorstObjectsMedian([new("pc", "write", "objects", "a-median", 1, "ms"), new("pc", "write", "objects", "a-median", 9, "ms"), new("pc", "write", "objects", "a-median", 2, "ms"), new("pc", "write", "objects", "b-median", 3, "ms")]), 3.0);
        Expect("objects: no row, no value", CheckCommand.WorstObjectsMedian([new("pc", "write", "sections", "appendix-prefix-median", 999, "ms")]), (double?)null);
        Expect("TheObjectsCaseIsJudgedAgainst12AndAHalfMs: the limit is a fixed 12.5 ms on every platform (budget 10 x 1.25, the first measurement 8.24 ms rounded up to 10)", new[] { "windows", "linux", "macos" }.Select(p => CheckCommand.LimitOf(CheckCommand.WriteTable, p, "objects")).All(l => l == 12.5), true);
        Expect("TheObjectsCaseIsJudgedAgainst12AndAHalfMs: the objects budget constant", CheckCommand.ObjectsBudget, 10.0);
        Expect("TheObjectsCaseIsJudgedAgainst12AndAHalfMs: a worst median above the limit is over and fails the check", CheckCommand.EvaluateWrite("windows", WriteRows("windows", "objects", 0.1)).First(r => r.Key == "objects").Verdict, "over");
        Expect("TheObjectsCaseIsJudgedAgainst12AndAHalfMs: a worst median at the limit is ok, the p95 and other rows do not count", CheckCommand.EvaluateWrite("windows", WriteRows("windows")).First(r => r.Key == "objects").Verdict, "ok");
        Expect("TheObjectsCaseIsJudgedAgainst12AndAHalfMs: no objects row is missing, not a pass", CheckCommand.EvaluateWrite("windows", WriteRows("windows", without: "objects")).First(r => r.Key == "objects").Verdict, "missing");

        // The gesture run: one line per drag kind, every one required; the metric gesture is the worst p95 of the six against the fixed 16 ms (budget 12.8 x 1.25).
        var gestureLine = "gesture case=column-border view=page n=100 median-ms=0.30 p95-ms=0.60 max-ms=2.00 handler-median-ms=0.10 frame-median-ms=16.00 frame-p95-ms=17.00 render-median-ms=0.05 render-p95-ms=0.10 draw-median-ms=0.10 draw-p95-ms=0.30";
        var gestureOutput = new StringBuilder("first-page\n");
        foreach (var n in WriteRun.GestureNames)
        {
            gestureOutput.Append(CultureInfo.InvariantCulture, $"{gestureLine.Replace("column-border", n)}\n");
        }

        var gestureRows = WriteRun.ParseGesture(gestureOutput.ToString(), out var gestureError);
        Expect("gesture rows: a full run parses", gestureError, (string?)null);
        Expect("gesture rows: the row names", string.Join('|', gestureRows!.Take(2).Select(r => $"{r.Case}/{r.Run}")), "gesture/column-border-median|gesture/column-border-p95");
        Expect("gesture rows: a run with a kind missing is refused", WriteRun.ParseGesture(string.Join('\n', gestureOutput.ToString().Split('\n').Where(l => !l.Contains("table-edge", StringComparison.Ordinal))), out var gestureMissing), null);
        Expect("gesture rows: the refusal names the kind", gestureMissing, "the gesture run printed no row for table-edge");
        Expect("gesture: the arguments", string.Join(' ', WriteRun.Arguments("gesture", "s.json", "t")), $"--measure-gesture --settings-file s.json {Path.Combine("t", "thesis/thesis.docx")}");
        Expect("gesture: the six kinds in the order of the app (GesturePlaces.Names)", string.Join(',', WriteRun.GestureNames), "column-border,table-edge,row,cell-range,picture-resize,picture-float-move");
        Expect("gesture: the worst p95 of the six rows", CheckCommand.WorstGestureP95([.. gestureRows!.Select(r => new BudgetsCommand.Row("pc", "write", r.Case, r.Run, r.Value, "ms")), new("pc", "write", "gesture", "row-p95", 7, "ms")]), 3.8);
        Expect("gesture: a median row is never the metric", CheckCommand.WorstGestureP95([new("pc", "write", "gesture", "row-median", 99, "ms"), new("pc", "write", "gesture", "row-p95", 3, "ms")]), 3.0);
        Expect("gesture: no row, no value", CheckCommand.WorstGestureP95([new("pc", "write", "typing", "middle-page-p95", 99, "ms")]), (double?)null);
        Expect("TheGestureCaseIsJudgedAgainst16Ms: the limit is a fixed 16 ms on every platform (budget 12.8 x 1.25)", new[] { "windows", "linux", "macos" }.Select(p => CheckCommand.LimitOf(CheckCommand.WriteTable, p, "gesture")).All(l => l is { } v && Math.Abs(v - 16.0) < 1e-9), true);
        Expect("TheGestureCaseIsJudgedAgainst16Ms: the gesture budget constant", CheckCommand.GestureBudget, 12.8);
        Expect("TheGestureCaseIsJudgedAgainst16Ms: a worst p95 above 16 ms is over and fails the check", CheckCommand.EvaluateWrite("windows", WriteRows("windows", "gesture", 0.1)).First(r => r.Key == "gesture").Verdict, "over");
        Expect("TheGestureCaseIsJudgedAgainst16Ms: a worst p95 at the limit is ok", CheckCommand.EvaluateWrite("windows", WriteRows("windows")).First(r => r.Key == "gesture").Verdict, "ok");
        Expect("TheGestureCaseIsJudgedAgainst16Ms: no gesture row is missing, not a pass", CheckCommand.EvaluateWrite("windows", WriteRows("windows", without: "gesture")).First(r => r.Key == "gesture").Verdict, "missing");
        Expect("typing-objects: the arguments", string.Join(' ', WriteRun.Arguments("typing-objects", "s.json", "t")), $"--measure-typing-objects --settings-file s.json {Path.Combine("t", "thesis/thesis.docx")}");
        var typingObjectsRows = WriteRun.ParseTyping(string.Join((char)10, WriteRun.TypingObjectsPlaces.SelectMany(c => WriteRun.TypingViews.Select(v => $"typing case={c} view={v} n=3 median-ms=1.00 p95-ms=2.00 max-ms=3.00"))) + (char)10, out var typingObjectsError, "objects-", "typing", WriteRun.TypingObjectsPlaces);
        Expect("typing-objects: the four rows parse with their own two places", typingObjectsError, (string?)null);
        Expect("typing-objects: the rows carry the prefix and count into the judged typing metric", string.Join('|', typingObjectsRows!.Take(2).Select(r => $"{r.Case}/{r.Run}")), "typing/objects-picture-paragraph-page-median|typing/objects-picture-paragraph-page-p95");
        Expect("typing-objects: the worst typing p95 holds them", CheckCommand.WorstTypingP95([.. typingObjectsRows!.Select(r => new BudgetsCommand.Row("pc", "write", r.Case, r.Run, r.Case == "typing" && r.Run == "objects-table-cell-writing-p95" ? 9 : r.Value, "ms"))]), 9.0);
        Expect("typing-objects: a run with a place missing is refused", WriteRun.ParseTyping("typing case=picture-paragraph view=page n=3 median-ms=1.00 p95-ms=2.00 max-ms=3.00\n", out _, "objects-", "typing", WriteRun.TypingObjectsPlaces), null);
        Expect("typing-sections-pane: the arguments", string.Join(' ', WriteRun.Arguments("typing-sections-pane", "s.json", "t")), $"--measure-typing-sections-pane --settings-file s.json {Path.Combine("t", "thesis/thesis.docx")}");
        var sectionsPaneRows = WriteRun.ParseTyping(string.Join((char)10, WriteRun.TypingCases.SelectMany(c => WriteRun.TypingViews.Select(v => "typing case=middle view=page n=3 median-ms=1.00 p95-ms=2.00 max-ms=3.00".Replace("case=middle", $"case={c}").Replace("view=page", $"view={v}")))), out _, "sections-pane-");
        Expect("typing-sections-pane: the rows carry the prefix and count into the judged typing metric", string.Join('|', sectionsPaneRows!.Take(2).Select(r => $"{r.Case}/{r.Run}")), "typing/sections-pane-middle-page-median|typing/sections-pane-middle-page-p95");
        Expect("typing-sections-pane: the worst typing p95 holds them", CheckCommand.WorstTypingP95([.. sectionsPaneRows!.Select(r => new BudgetsCommand.Row("pc", "write", r.Case, r.Run, r.Case == "typing" && r.Run.StartsWith("sections-pane-footer-writing-p95", StringComparison.Ordinal) ? 9 : r.Value, "ms"))]), 9.0);
        FieldsTests();
        FindTests();
        ReviewTests();
        CommentsTests();
        SpellTests();
    }

    // The review run (milestone 4.6a): one line per case, every one required; the metric review is the worst median of the six, judged against a fixed limit (budget 240 x 1.25 = 300 ms). The typing run with the revisions pane open counts into typing.
    private static void ReviewTests()
    {
        var line = "review case=accept-one view=page n=12 median-ms=12.00 p95-ms=20.00 max-ms=25.00 handler-median-ms=8.00 frame-median-ms=30.00 frame-p95-ms=40.00 render-median-ms=2.00 render-p95-ms=3.00 draw-median-ms=2.00 draw-p95-ms=3.00";
        var output = new StringBuilder("first-page\n");
        foreach (var n in WriteRun.ReviewNames)
        {
            output.Append(CultureInfo.InvariantCulture, $"{line.Replace("accept-one", n)}\nreview-refresh case={n} view=page n=1 ms=3.25\n");
        }

        var rows = WriteRun.ParseReview(output.ToString(), out var error);
        Expect("review rows: a full run parses", error, (string?)null);
        Expect("review rows: the row names", string.Join('|', rows!.Take(2).Select(r => $"{r.Case}/{r.Run}")), "review/accept-one-median|review/accept-one-p95");
        Expect("review rows: the split and the refresh are families of their own", string.Join('|', rows!.Where(r => r.Run.StartsWith("next-change-", StringComparison.Ordinal) && r.Case != "review").Select(r => r.Case).Distinct()), "review-split|review-refresh");
        Expect("review rows: a run with a case missing is refused", WriteRun.ParseReview(string.Join('\n', output.ToString().Split('\n').Where(l => !l.Contains("toggle-markup", StringComparison.Ordinal))), out var missing), null);
        Expect("review rows: the refusal names the case", missing, "the review run printed no row for toggle-markup");
        var metricRows = rows!.Select(r => new BudgetsCommand.Row("pc", "write", r.Case, r.Run, r.Value, "ms")).ToList();
        Expect("review rows: no review row is a typing, format, structure or sections row", CheckCommand.WorstTypingP95(metricRows) is null && CheckCommand.WorstFormatP95(metricRows) is null && CheckCommand.WorstMoveMedian(metricRows) is null && CheckCommand.WorstSectionsMedian(metricRows) is null, true);
        Expect("review: the arguments", string.Join(' ', WriteRun.Arguments("review", "s.json", "t")), $"--measure-review --settings-file s.json {Path.Combine("t", "thesis/thesis.docx")}");
        Expect("review: the six cases in the order of the app (ReviewPlaces.Names; the bench has the same six)", string.Join(',', WriteRun.ReviewNames), "accept-one,reject-one,accept-all,reject-all,toggle-markup,next-change");
        Expect("review: the worst median of the six rows", CheckCommand.WorstReviewMedian([.. metricRows, new("pc", "write", "review", "reject-all-extra-median", 77, "ms"), new("pc", "write", "review", "reject-all-p95", 999, "ms")]), 77.0);
        Expect("review: the median over the launches per row, then the largest", CheckCommand.WorstReviewMedian([new("pc", "write", "review", "a-median", 1, "ms"), new("pc", "write", "review", "a-median", 9, "ms"), new("pc", "write", "review", "a-median", 5, "ms"), new("pc", "write", "review", "b-median", 4, "ms")]), 5.0);
        Expect("review: no row, no value", CheckCommand.WorstReviewMedian([new("pc", "write", "structure", "move-first-to-last-median", 999, "ms")]), (double?)null);
        Expect("TheReviewCaseIsJudgedAgainst300Ms: the limit is a fixed 300 ms on every platform (budget 240 x 1.25; worst median 236.48 ms on the Windows PC)", new[] { "windows", "linux", "macos" }.Select(p => CheckCommand.LimitOf(CheckCommand.WriteTable, p, "review")).All(l => l == 300.0), true);
        Expect("TheReviewCaseIsJudgedAgainst300Ms: the review budget constant", CheckCommand.ReviewBudget, 240.0);
        Expect("TheReviewCaseIsJudgedAgainst300Ms: with its rows the metric is judged ok on every platform (its own 12 ms rows)", new[] { "windows", "linux", "macos" }.All(p => CheckCommand.EvaluateWrite(p, [.. WriteRows(p, without: "review"), .. metricRows]).First(r => r.Key == "review") is { Verdict: "ok", Measured: 12.0 }), true);
        Expect("TheReviewCaseIsJudgedAgainst300Ms: a worst median above 300 ms is over and fails the check", CheckCommand.EvaluateWrite("windows", WriteRows("windows", "review", 0.1)).First(r => r.Key == "review").Verdict, "over");
        Expect("TheReviewCaseIsJudgedAgainst300Ms: a worst median at 300 ms is ok, the p95, split and refresh rows do not count", CheckCommand.EvaluateWrite("windows", WriteRows("windows")).First(r => r.Key == "review") is { Verdict: "ok", Measured: 300.0 }, true);
        Expect("TheReviewCaseIsJudgedAgainst300Ms: a huge median fails the check (exit 1)", CheckCommand.ExitCode(CheckCommand.EvaluateWrite("windows", WriteRows("windows", "review", 9999))), 1);
        Expect("TheReviewCaseIsJudgedAgainst300Ms: no review row is missing, not a pass", CheckCommand.EvaluateWrite("windows", WriteRows("windows", without: "review")).First(r => r.Key == "review").Verdict, "missing");
        Expect("review: the other metrics are judged as before next to it", CheckCommand.EvaluateWrite("windows", [.. WriteRows("windows", "structure", 0.1), .. metricRows]).First(r => r.Key == "structure").Verdict, "over");
        Expect("review and typing-review are rows cases", WriteRun.IsRowsCase("review") && WriteRun.IsRowsCase("typing-review"), true);

        Expect("typing-review: the arguments", string.Join(' ', WriteRun.Arguments("typing-review", "s.json", "t")), $"--measure-typing-review --settings-file s.json {Path.Combine("t", "thesis/thesis.docx")}");
        var typingRows = WriteRun.ParseTyping(string.Join((char)10, WriteRun.TypingCases.SelectMany(c => WriteRun.TypingViews.Select(v => $"typing case={c} view={v} n=3 median-ms=1.00 p95-ms=2.00 max-ms=3.00"))), out var typingError, "review-");
        Expect("typing-review: a full run parses", typingError, (string?)null);
        Expect("typing-review: the rows carry the prefix and count into the judged typing metric", string.Join('|', typingRows!.Take(2).Select(r => $"{r.Case}/{r.Run}")), "typing/review-middle-page-median|typing/review-middle-page-p95");
        Expect("typing-review: the worst typing p95 holds them", CheckCommand.WorstTypingP95([.. typingRows!.Select(r => new BudgetsCommand.Row("pc", "write", r.Case, r.Run, r.Case == "typing" && r.Run.StartsWith("review-footer-writing-p95", StringComparison.Ordinal) ? 9 : r.Value, "ms"))]), 9.0);

        // The typing run with the Outline pane open (milestone 4.8): the places of the typing run, the prefix outline-, the judged typing metric.
        Expect("typing-outline is a rows case", WriteRun.IsRowsCase("typing-outline"), true);
        Expect("typing-outline: the arguments", string.Join(' ', WriteRun.Arguments("typing-outline", "s.json", "t")), $"--measure-typing-outline --settings-file s.json {Path.Combine("t", "thesis/thesis.docx")}");
        Expect("typing-outline: the places are the places of the typing run (TypingOutlinePlaces.Names in the app, TypingOutlineTests reads this list)", string.Join(',', WriteRun.TypingOutlinePlaces), string.Join(',', WriteRun.TypingCases));
        var outlineRows = WriteRun.ParseTyping(string.Join((char)10, WriteRun.TypingOutlinePlaces.SelectMany(c => WriteRun.TypingViews.Select(v => $"typing case={c} view={v} n=3 median-ms=1.00 p95-ms=2.00 max-ms=3.00"))), out var outlineError, "outline-", "typing", WriteRun.TypingOutlinePlaces);
        Expect("typing-outline: a full run parses", outlineError, (string?)null);
        Expect("typing-outline: the rows carry the prefix and count into the judged typing metric", string.Join('|', outlineRows!.Take(2).Select(r => $"{r.Case}/{r.Run}")), "typing/outline-middle-page-median|typing/outline-middle-page-p95");
        Expect("typing-outline: a run with a place missing is refused", WriteRun.ParseTyping("typing case=middle view=page n=3 median-ms=1.00 p95-ms=2.00 max-ms=3.00\n", out _, "outline-", "typing", WriteRun.TypingOutlinePlaces), null);
        Expect("typing-outline: the worst typing p95 holds them", CheckCommand.WorstTypingP95([.. outlineRows!.Select(r => new BudgetsCommand.Row("pc", "write", r.Case, r.Run, r.Case == "typing" && r.Run.StartsWith("outline-footer-writing-p95", StringComparison.Ordinal) ? 9 : r.Value, "ms"))]), 9.0);
        Expect("typing-outline: an outline row is a typing row, so the p95 it carries is the worst one the judged metric sees", CheckCommand.WorstTypingP95([new("pc", "write", "typing", "outline-middle-page-p95", 17.5, "ms")]), 17.5);
    }

    // The comments run (milestone 4.6b): one line per case, every one required; the metric comments is the worst median of the five, judged against a fixed limit (budget 20 x 1.25 = 25 ms). The typing run with the comments pane open counts into typing.
    private static void CommentsTests()
    {
        var line = "comments case=add view=page n=12 median-ms=12.00 p95-ms=20.00 max-ms=25.00 handler-median-ms=8.00 frame-median-ms=30.00 frame-p95-ms=40.00 render-median-ms=2.00 render-p95-ms=3.00 draw-median-ms=2.00 draw-p95-ms=3.00";
        var output = new StringBuilder("first-page\n");
        foreach (var n in WriteRun.CommentsNames)
        {
            output.Append(CultureInfo.InvariantCulture, $"{line.Replace("add", n)}\ncomments-refresh case={n} view=page n=1 ms=3.25\n");
        }

        var rows = WriteRun.ParseComments(output.ToString(), out var error);
        Expect("comments rows: a full run parses", error, (string?)null);
        Expect("comments rows: the row names", string.Join('|', rows!.Take(2).Select(r => $"{r.Case}/{r.Run}")), "comments/add-median|comments/add-p95");
        Expect("comments rows: the split and the refresh are families of their own", string.Join('|', rows!.Where(r => r.Run.StartsWith("open-pane-", StringComparison.Ordinal) && r.Case != "comments").Select(r => r.Case).Distinct()), "comments-split|comments-refresh");
        Expect("comments rows: a run with a case missing is refused", WriteRun.ParseComments(string.Join('\n', output.ToString().Split('\n').Where(l => !l.Contains("open-pane", StringComparison.Ordinal))), out var missing), null);
        Expect("comments rows: the refusal names the case", missing, "the comments run printed no row for open-pane");
        var metricRows = rows!.Select(r => new BudgetsCommand.Row("pc", "write", r.Case, r.Run, r.Value, "ms")).ToList();
        Expect("comments rows: no comments row is a typing, format, structure, sections or review row", CheckCommand.WorstTypingP95(metricRows) is null && CheckCommand.WorstFormatP95(metricRows) is null && CheckCommand.WorstMoveMedian(metricRows) is null && CheckCommand.WorstSectionsMedian(metricRows) is null && CheckCommand.WorstReviewMedian(metricRows) is null, true);
        Expect("comments: the arguments", string.Join(' ', WriteRun.Arguments("comments", "s.json", "t")), $"--measure-comments --settings-file s.json {Path.Combine("t", "thesis/thesis.docx")}");
        Expect("comments: the five cases in the order of the app (CommentPlaces.Names; the bench starts with the same four)", string.Join(',', WriteRun.CommentsNames), "add,reply,resolve,delete-thread,open-pane");
        Expect("comments: the worst median of the five rows", CheckCommand.WorstCommentsMedian([.. metricRows, new("pc", "write", "comments", "reply-extra-median", 7, "ms"), new("pc", "write", "comments", "reply-p95", 999, "ms")]), 12.0);
        Expect("comments: the median over the launches per row, then the largest", CheckCommand.WorstCommentsMedian([new("pc", "write", "comments", "a-median", 1, "ms"), new("pc", "write", "comments", "a-median", 9, "ms"), new("pc", "write", "comments", "a-median", 5, "ms"), new("pc", "write", "comments", "b-median", 4, "ms")]), 5.0);
        Expect("comments: no row, no value", CheckCommand.WorstCommentsMedian([new("pc", "write", "review", "accept-one-median", 999, "ms")]), (double?)null);
        Expect("TheCommentsCaseIsJudgedAgainst25Ms: the limit is a fixed 25 ms on every platform (budget 20 x 1.25; worst median 10.95 ms on the Windows PC)", new[] { "windows", "linux", "macos" }.Select(p => CheckCommand.LimitOf(CheckCommand.WriteTable, p, "comments")).All(l => l == 25.0), true);
        Expect("TheCommentsCaseIsJudgedAgainst25Ms: the comments budget constant", CheckCommand.CommentsBudget, 20.0);
        Expect("TheCommentsCaseIsJudgedAgainst25Ms: with its rows the metric is judged ok on every platform (its own 12 ms rows)", new[] { "windows", "linux", "macos" }.All(p => CheckCommand.EvaluateWrite(p, [.. WriteRows(p, without: "comments"), .. metricRows]).First(r => r.Key == "comments") is { Verdict: "ok", Measured: 12.0 }), true);
        Expect("TheCommentsCaseIsJudgedAgainst25Ms: a worst median above 25 ms is over and fails the check", CheckCommand.EvaluateWrite("windows", WriteRows("windows", "comments", 0.1)).First(r => r.Key == "comments").Verdict, "over");
        Expect("TheCommentsCaseIsJudgedAgainst25Ms: a worst median at 25 ms is ok, the p95, split and refresh rows do not count", CheckCommand.EvaluateWrite("windows", WriteRows("windows")).First(r => r.Key == "comments") is { Verdict: "ok", Measured: 25.0 }, true);
        Expect("TheCommentsCaseIsJudgedAgainst25Ms: a huge median fails the check (exit 1)", CheckCommand.ExitCode(CheckCommand.EvaluateWrite("windows", WriteRows("windows", "comments", 9999))), 1);
        Expect("TheCommentsCaseIsJudgedAgainst25Ms: no comments row is missing, not a pass", CheckCommand.EvaluateWrite("windows", WriteRows("windows", without: "comments")).First(r => r.Key == "comments").Verdict, "missing");
        Expect("comments: the other metrics are judged as before next to it", CheckCommand.EvaluateWrite("windows", [.. WriteRows("windows", "structure", 0.1), .. metricRows]).First(r => r.Key == "structure").Verdict, "over");
        Expect("comments and typing-comments are rows cases", WriteRun.IsRowsCase("comments") && WriteRun.IsRowsCase("typing-comments"), true);

        Expect("typing-comments: the arguments", string.Join(' ', WriteRun.Arguments("typing-comments", "s.json", "t")), $"--measure-typing-comments --settings-file s.json {Path.Combine("t", "thesis/thesis.docx")}");
        Expect("typing-comments: the places in the order of the app (TypingCommentPlaces.Names)", string.Join(',', WriteRun.TypingCommentsPlaces), "outside,in-range,caret-move");
        var typingRows = WriteRun.ParseTyping(string.Join((char)10, WriteRun.TypingCommentsPlaces.SelectMany(c => WriteRun.TypingViews.Select(v => $"typing case={c} view={v} n=3 median-ms=1.00 p95-ms=2.00 max-ms=3.00"))), out var typingError, "comments-", "typing", WriteRun.TypingCommentsPlaces);
        Expect("typing-comments: a full run parses", typingError, (string?)null);
        Expect("typing-comments: the rows carry the prefix and count into the judged typing metric", string.Join('|', typingRows!.Take(2).Select(r => $"{r.Case}/{r.Run}")), "typing/comments-outside-page-median|typing/comments-outside-page-p95");
        Expect("typing-comments: a run with a place missing is refused", WriteRun.ParseTyping("typing case=outside view=page n=3 median-ms=1.00 p95-ms=2.00 max-ms=3.00\n", out _, "comments-", "typing", WriteRun.TypingCommentsPlaces), null);
        Expect("typing-comments: the worst typing p95 holds them", CheckCommand.WorstTypingP95([.. typingRows!.Select(r => new BudgetsCommand.Row("pc", "write", r.Case, r.Run, r.Case == "typing" && r.Run.StartsWith("comments-caret-move-writing-p95", StringComparison.Ordinal) ? 9 : r.Value, "ms"))]), 9.0);
    }

    // The spell run (milestone 4.6c): one line per row, every one required, and the memory line; the metric spell is the median over the launches of the cold first pass, judged against a fixed limit. The typing run with the spell check on counts into typing.
    private static void SpellTests()
    {
        var line = "spell case=first-pass view=page n=1 median-ms=12.00 p95-ms=12.00 max-ms=12.00";
        var output = new StringBuilder();
        foreach (var n in WriteRun.SpellNames)
        {
            output.Append(CultureInfo.InvariantCulture, $"{line.Replace("first-pass", n)}\n");
        }

        output.Append("spell-memory before-bytes=100000000 after-bytes=120000000 workingset-after-bytes=130000000\n");
        var rows = WriteRun.ParseSpell(output.ToString(), out var error);
        Expect("spell rows: a full run parses", error, (string?)null);
        Expect("spell rows: the row names", string.Join('|', rows!.Take(2).Select(r => $"{r.Case}/{r.Run}")), "spell/load-german-median|spell/load-german-p95");
        Expect("spell rows: the memory rows are a family of their own", string.Join('|', rows!.Where(r => r.Case == "spell-memory").Select(r => r.Run)), "before-bytes|after-bytes|workingset-after-bytes");
        Expect("spell rows: a run with a row missing is refused", WriteRun.ParseSpell(string.Join('\n', output.ToString().Split('\n').Where(l => !l.Contains("full-pass", StringComparison.Ordinal))), out var missing), null);
        Expect("spell rows: the refusal names the row", missing, "the spell run printed no row for full-pass");
        Expect("spell rows: a run without the memory line is refused", WriteRun.ParseSpell(string.Join('\n', output.ToString().Split('\n').Where(l => !l.StartsWith("spell-memory", StringComparison.Ordinal))), out var noMemory), null);
        Expect("spell rows: the refusal names the memory", noMemory, "the spell run printed no memory line");
        Expect("spell rows: the extra rows parse too", WriteRun.ParseSpell(output + "spell case=first-pass-warm view=page n=5 median-ms=3.00 p95-ms=4.00 max-ms=5.00\n", out _)!.Any(r => r.Run == "first-pass-warm-median"), true);
        Expect("spell: the arguments", string.Join(' ', WriteRun.Arguments("spell", "s.json", "t")), $"--measure-spell --settings-file s.json {Path.Combine("t", "thesis/thesis.docx")}");
        Expect("spell: the rows in the order of the app (SpellPlaces.Names)", string.Join(',', WriteRun.SpellNames), "load-german,load-english,first-pass,full-pass,suggest");
        var metricRows = new List<BudgetsCommand.Row> { new("pc", "write", "spell", "first-pass-median", 7, "ms"), new("pc", "write", "spell", "first-pass-median", 9, "ms"), new("pc", "write", "spell", "first-pass-median", 30, "ms"), new("pc", "write", "spell", "first-pass-warm-median", 999, "ms"), new("pc", "write", "spell", "full-pass-median", 999, "ms") };
        Expect("spell: the median over the launches of the cold first pass", CheckCommand.SpellFirstPassMedian(metricRows), 9.0);
        Expect("spell: no row, no value", CheckCommand.SpellFirstPassMedian([new("pc", "write", "comments", "add-median", 999, "ms")]), (double?)null);
        Expect("spell: the limit is a fixed number on every platform", new[] { "windows", "linux", "macos" }.Select(p => CheckCommand.LimitOf(CheckCommand.WriteTable, p, "spell")).All(l => l == CheckCommand.SpellBudget * 1.25), true);
        Expect("spell: with its rows the metric is judged ok on every platform", new[] { "windows", "linux", "macos" }.All(p => CheckCommand.EvaluateWrite(p, [.. WriteRows(p, without: "spell"), .. metricRows]).First(r => r.Key == "spell") is { Verdict: "ok", Measured: 9.0 }), true);
        Expect("spell: a first pass above the limit is over and fails the check", CheckCommand.EvaluateWrite("windows", WriteRows("windows", "spell", 0.1)).First(r => r.Key == "spell").Verdict, "over");
        Expect("spell: a first pass at the limit is ok, the warm, full pass and memory rows do not count", CheckCommand.EvaluateWrite("windows", WriteRows("windows")).First(r => r.Key == "spell") is { Verdict: "ok" } at && at.Measured == CheckCommand.SpellBudget * 1.25, true);
        Expect("spell: a huge first pass fails the check (exit 1)", CheckCommand.ExitCode(CheckCommand.EvaluateWrite("windows", WriteRows("windows", "spell", 9999))), 1);
        Expect("spell: no spell row is missing, not a pass", CheckCommand.EvaluateWrite("windows", WriteRows("windows", without: "spell")).First(r => r.Key == "spell").Verdict, "missing");
        Expect("spell and typing-spell are rows cases", WriteRun.IsRowsCase("spell") && WriteRun.IsRowsCase("typing-spell"), true);
        Expect("typing-spell: the arguments", string.Join(' ', WriteRun.Arguments("typing-spell", "s.json", "t")), $"--measure-typing-spell --settings-file s.json {Path.Combine("t", "thesis/thesis.docx")}");
        Expect("typing-spell: the places in the order of the app (TypingSpellPlaces.Names)", string.Join(',', WriteRun.TypingSpellPlaces), "middle,table-cell");
        var typingRows = WriteRun.ParseTyping(string.Join((char)10, WriteRun.TypingSpellPlaces.SelectMany(c => WriteRun.TypingViews.Select(v => $"typing case={c} view={v} n=3 median-ms=1.00 p95-ms=2.00 max-ms=3.00"))), out var typingError, "spell-", "typing", WriteRun.TypingSpellPlaces);
        Expect("typing-spell: a full run parses", typingError, (string?)null);
        Expect("typing-spell: the rows carry the prefix and count into the judged typing metric", string.Join('|', typingRows!.Take(2).Select(r => $"{r.Case}/{r.Run}")), "typing/spell-middle-page-median|typing/spell-middle-page-p95");
        Expect("typing-spell: a run with a place missing is refused", WriteRun.ParseTyping("typing case=middle view=page n=3 median-ms=1.00 p95-ms=2.00 max-ms=3.00\n", out _, "spell-", "typing", WriteRun.TypingSpellPlaces), null);
        Expect("typing-spell: the worst typing p95 holds them", CheckCommand.WorstTypingP95([.. typingRows!.Select(r => new BudgetsCommand.Row("pc", "write", r.Case, r.Run, r.Case == "typing" && r.Run.StartsWith("spell-table-cell-writing-p95", StringComparison.Ordinal) ? 9 : r.Value, "ms"))]), 9.0);
    }

    // The find run (milestone 4.5c): one line and one turns line per case and the line of the first link, every one required; each of the four cases is a metric of its own. The typing run with the find bar counts into typing.
    private static void FindTests()
    {
        var line = "find case=first-hit view=page n=12 median-ms=4.00 p95-ms=9.00 max-ms=12.00 handler-median-ms=3.00 frame-median-ms=20.00 frame-p95-ms=30.00 render-median-ms=1.00 render-p95-ms=2.00 draw-median-ms=0.50 draw-p95-ms=1.00 alloc-median-kb=70.00 gc0=2";
        const string Turns = "view=page n=24 median-ms=2.00 max-ms=9.50 step-max-ms=9.50 resolve-max-ms=1.00 marks-max-ms=0.50 over8=1 alloc-kb=900 gc0=1 gc1=0 gc2=0 gc-pause-ms=3.25 sum-median-ms=2.50 keys=0 running=0";
        var output = new StringBuilder("first-page\nfind-link-first view=page n=1 ms=250.25 handler-ms=240.00\n");
        foreach (var n in WriteRun.FindNames)
        {
            output.Append(CultureInfo.InvariantCulture, $"{line.Replace("first-hit", n)}\nfind-turns case={n} {Turns}\n");
        }

        var rows = WriteRun.ParseFind(output.ToString(), out var error);
        Expect("find rows: a full run parses", error, (string?)null);
        Expect("find rows: the row names", string.Join('|', rows!.Where(r => r.Case == "find").Take(2).Select(r => $"{r.Case}/{r.Run}")), "find/first-hit-median|find/first-hit-p95");
        Expect("find rows: the allocation of a case is recorded in the split", rows!.Single(r => r.Case == "find-split" && r.Run == "replace-all-alloc-median-kb").Value, 70.0);
        Expect("find rows: the longest turn of a case is recorded", rows!.Single(r => r.Case == "find-turns" && r.Run == "replace-all-max-ms").Value, 9.5);
        Expect("find rows: the first link is a family of its own", string.Join('|', rows!.Where(r => r.Case == "find-link-first").Select(r => $"{r.Run}={r.Value.ToString(CultureInfo.InvariantCulture)}")), "n=1|ms=250.25|handler-ms=240");
        Expect("find rows: a run with a case missing is refused", WriteRun.ParseFind(string.Join('\n', output.ToString().Split('\n').Where(l => !l.StartsWith("find case=next-far ", StringComparison.Ordinal))), out var missing), null);
        Expect("find rows: the refusal names the case", missing, "the find run printed no row for next-far");
        Expect("find rows: a run without the turns of a case is refused", WriteRun.ParseFind(string.Join('\n', output.ToString().Split('\n').Where(l => !l.StartsWith("find-turns case=link-insert ", StringComparison.Ordinal))), out var noTurns), null);
        Expect("find rows: the refusal names the turns", noTurns, "the find run printed no find-turns row for link-insert");
        Expect("find rows: a run without the first link is refused", WriteRun.ParseFind(output.ToString().Replace("find-link-first ", "find-other "), out var noLink), null);
        Expect("find rows: the refusal names the first link", noLink, "the find run printed no find-link-first row");
        Expect("find: the arguments", string.Join(' ', WriteRun.Arguments("find", "s.json", "t")), $"--measure-find --settings-file s.json {Path.Combine("t", "thesis/thesis.docx")}");
        Expect("find: the four cases in the order of the app (FindPlaces.Names; the bench has the same four)", string.Join(',', WriteRun.FindNames), "first-hit,next-far,replace-all,link-insert");
        Expect("TheFindCasesAreJudgedAgainstTheirFirstMeasurement: fixed limits on every platform, budget x 1.25 of 10, 10, 270 and 10 ms (medians 5.79, 2.12, 265.96 and 1.88 ms)", string.Join(' ', new[] { "windows", "linux", "macos" }.Select(p => string.Join(',', new[] { "find-first", "find-next", "find-replace-all", "find-link" }.Select(k => CheckCommand.LimitOf(CheckCommand.WriteTable, p, k)?.ToString(CultureInfo.InvariantCulture))))), "12.5,12.5,337.5,12.5 12.5,12.5,337.5,12.5 12.5,12.5,337.5,12.5");
        Expect("find: one metric per case",string.Join(',', CheckCommand.FindMetrics.Select(m => $"{m.Key}={m.Case}")), "find-first=first-hit,find-next=next-far,find-replace-all=replace-all,find-link=link-insert");
        Expect("find: the median over the launches of the case's median rows, never another row", CheckCommand.FindMedian([new("pc", "write", "find", "next-far-median", 3, "ms"), new("pc", "write", "find", "next-far-median", 9, "ms"), new("pc", "write", "find", "next-far-median", 5, "ms"), new("pc", "write", "find", "next-far-p95", 999, "ms"), new("pc", "write", "find", "first-hit-median", 999, "ms"), new("pc", "write", "find-turns", "next-far-max-ms", 999, "ms")], "next-far"), 5.0);
        Expect("find: no row of the case, no value", CheckCommand.FindMedian([new("pc", "write", "find-link-first", "ms", 999, "ms")], "link-insert"), (double?)null);
        foreach (var (key, _) in CheckCommand.FindMetrics)
        {
            Expect($"find: {key} above its limit is over and fails the check", CheckCommand.EvaluateWrite("windows", WriteRows("windows", key, 0.1)).First(r => r.Key == key).Verdict, "over");
            Expect($"find: {key} at its limit is ok", CheckCommand.EvaluateWrite("windows", WriteRows("windows")).First(r => r.Key == key).Verdict, "ok");
            Expect($"find: {key} without a row is missing, not a pass", CheckCommand.EvaluateWrite("windows", WriteRows("windows", without: key)).First(r => r.Key == key).Verdict, "missing");
        }

        // The typing run with the find bar: every place in both views, each with the turns of the search while it ran; its typing rows count into typing.
        var typing = new StringBuilder("first-page\n");
        foreach (var v in WriteRun.TypingViews)
        {
            foreach (var p in WriteRun.TypingCases)
            {
                typing.Append(CultureInfo.InvariantCulture, $"typing case={p} view={v} n=60 median-ms=1.00 p95-ms=2.00 max-ms=3.00\nfind-turns case={p} view={v} n=200 median-ms=2.00 max-ms=6.00 step-max-ms=6.00 resolve-max-ms=1.00 marks-max-ms=0.50 over8=0 alloc-kb=900 gc0=1 gc1=0 gc2=0 gc-pause-ms=3.25 sum-median-ms=0.00 keys=60 running=45\n");
            }
        }

        var typingRows = WriteRun.ParseTypingFind(typing.ToString(), out var typingError);
        Expect("typing-find: a full run parses", typingError, (string?)null);
        Expect("typing-find: the rows carry the prefix and count into the judged typing metric", string.Join('|', typingRows!.Take(2).Select(r => $"{r.Case}/{r.Run}")), "typing/find-middle-page-median|typing/find-middle-page-p95");
        Expect("typing-find: the turns are a family of their own", typingRows!.Single(r => r.Case == "find-typing-turns" && r.Run == "header-writing-running").Value, 45.0);
        Expect("typing-find: the worst typing p95 holds them", CheckCommand.WorstTypingP95([.. typingRows!.Select(r => new BudgetsCommand.Row("pc", "write", r.Case, r.Run, r.Case == "typing" && r.Run == "find-footer-writing-p95" ? 9 : r.Value, "ms"))]), 9.0);
        Expect("typing-find: a run with a place missing is refused", WriteRun.ParseTypingFind(string.Join('\n', typing.ToString().Split('\n').Where(l => !l.StartsWith("typing case=footer view=writing ", StringComparison.Ordinal))), out _), null);
        Expect("typing-find: a run without the turns of a place is refused", WriteRun.ParseTypingFind(string.Join('\n', typing.ToString().Split('\n').Where(l => !l.StartsWith("find-turns case=footer view=writing ", StringComparison.Ordinal))), out var noFindTurns), null);
        Expect("typing-find: the refusal names the turns", noFindTurns, "the typing-find run printed no find-turns row for footer-writing");
        Expect("typing-find: a run where no key found the search at work is refused", WriteRun.ParseTypingFind(typing.ToString().Replace("running=45", "running=0"), out var idle), null);
        Expect("typing-find: the refusal says so", idle?.StartsWith("the typing-find run typed no key while the search was at work", StringComparison.Ordinal), true);
        Expect("typing-find: the arguments", string.Join(' ', WriteRun.Arguments("typing-find", "s.json", "t")), $"--measure-typing-find --settings-file s.json {Path.Combine("t", "thesis/thesis.docx")}");
        Expect("find and typing-find are rows cases", WriteRun.IsRowsCase("find") && WriteRun.IsRowsCase("typing-find"), true);
    }

    // The fields run (milestone 4.5b): the first refresh of the file as opened, one line and one settle line per case, every one required; the metric fields is the worst median of the four commands, the metric settle the worst flush median.
    private static void FieldsTests()
    {
        var line = "fields case=caption-insert view=page n=8 median-ms=4.00 p95-ms=9.00 max-ms=12.00 handler-median-ms=3.00 frame-median-ms=20.00 frame-p95-ms=30.00 render-median-ms=1.00 render-p95-ms=2.00 draw-median-ms=0.50 draw-p95-ms=1.00";
        var output = new StringBuilder("first-page\nfields-open view=page n=1 flush-ms=80.50 full-ms=600.00 passes=2\n");
        foreach (var n in WriteRun.FieldsNames)
        {
            output.Append(CultureInfo.InvariantCulture, $"{line.Replace("caption-insert", n)}\nfields-settle case={n} view=page n=8 flush-median-ms=7.00 flush-max-ms=9.00 full-median-ms=40.00 full-max-ms=60.00 passes=2\n");
        }

        var rows = WriteRun.ParseFields(output.ToString(), out var error);
        Expect("fields rows: a full run parses", error, (string?)null);
        Expect("fields rows: the row names", string.Join('|', rows!.Where(r => r.Case == "fields").Take(2).Select(r => $"{r.Case}/{r.Run}")), "fields/caption-insert-median|fields/caption-insert-p95");
        Expect("fields rows: the first refresh of the opened file is a family of its own", string.Join('|', rows!.Where(r => r.Case == "fields-open").Select(r => $"{r.Run}={r.Value.ToString(CultureInfo.InvariantCulture)}")), "flush-ms=80.5|full-ms=600|passes=2");
        Expect("fields rows: the settle of a case is recorded", rows!.Single(r => r.Case == "fields-settle" && r.Run == "refresh-pages-flush-median-ms").Value, 7.0);
        Expect("fields rows: a run with a case missing is refused", WriteRun.ParseFields(string.Join('\n', output.ToString().Split('\n').Where(l => !l.Contains("case=refresh-pages ", StringComparison.Ordinal))), out var missing), null);
        Expect("fields rows: the refusal names the case", missing, "the fields run printed no row for refresh-pages");
        Expect("fields rows: a run without the settle of a case is refused", WriteRun.ParseFields(string.Join('\n', output.ToString().Split('\n').Where(l => !l.StartsWith("fields-settle case=first-settle ", StringComparison.Ordinal))), out var noSettle), null);
        Expect("fields rows: the refusal names the settle", noSettle, "the fields run printed no settle row for first-settle");
        Expect("fields rows: a run without the row of the opened file is refused", WriteRun.ParseFields(output.ToString().Replace("fields-open ", "fields-other "), out var noOpen), null);
        Expect("fields rows: the refusal names the opened file", noOpen, "the fields run printed no fields-open row");
        Expect("fields: the arguments", string.Join(' ', WriteRun.Arguments("fields", "s.json", "t")), $"--measure-fields --settings-file s.json {Path.Combine("t", "thesis/thesis.docx")}");
        Expect("fields: the eight cases in the order of the app (FieldPlaces.All; the bench has the first seven)", string.Join(',', WriteRun.FieldsNames), "caption-insert,xref-insert,toc-insert,bookmark-add,refresh-heading-edit,refresh-pages,first-settle,refresh-heading-edit-far-view");
        Expect("fields: the four commands that are judged (FieldPlaces.Commands)", string.Join(',', WriteRun.FieldsCommandNames), "caption-insert,xref-insert,toc-insert,bookmark-add");
        Expect("fields: the worst median of the command rows, never a refresh row", CheckCommand.WorstFieldsMedian([new("pc", "write", "fields", "caption-insert-median", 3, "ms"), new("pc", "write", "fields", "toc-insert-median", 1, "ms"), new("pc", "write", "fields", "toc-insert-median", 9, "ms"), new("pc", "write", "fields", "toc-insert-median", 5, "ms"), new("pc", "write", "fields", "first-settle-median", 999, "ms"), new("pc", "write", "fields", "refresh-heading-edit-far-view-median", 999, "ms")]), 5.0);
        Expect("fields: no command row, no value", CheckCommand.WorstFieldsMedian([new("pc", "write", "fields", "first-settle-median", 999, "ms")]), (double?)null);
        Expect("TheFieldsCaseIsJudgedAgainst75Ms: the limit is a fixed 75 ms on every platform (budget 60 x 1.25, the first measurement 52.79 ms rounded up to 60)", new[] { "windows", "linux", "macos" }.All(p => CheckCommand.LimitOf(CheckCommand.WriteTable, p, "fields") == 75.0), true);
        Expect("TheFieldsCaseIsJudgedAgainst75Ms: the fields budget constant", CheckCommand.FieldsBudget, 60.0);
        Expect("fields: a worst median above the limit is over and fails the check", CheckCommand.EvaluateWrite("windows", WriteRows("windows", "fields", 0.1)).First(r => r.Key == "fields").Verdict, "over");
        Expect("fields: a worst median at the limit is ok, the refresh and other rows do not count", CheckCommand.EvaluateWrite("windows", WriteRows("windows")).First(r => r.Key == "fields").Verdict, "ok");
        Expect("fields: no row is missing, not a pass", CheckCommand.EvaluateWrite("windows", WriteRows("windows", without: "fields")).First(r => r.Key == "fields").Verdict, "missing");

        // The settle after a field change: its UI time is judged since 2026-11-29, over every case; the time until the layout is complete and the maxima are recorded.
        Expect("settle: the worst flush median over the cases, never a full, maximum, command or refresh row", CheckCommand.WorstSettleFlushMedian([new("pc", "write", "fields-settle", "toc-insert-flush-median-ms", 30, "ms"), new("pc", "write", "fields-settle", "toc-insert-flush-median-ms", 90, "ms"), new("pc", "write", "fields-settle", "toc-insert-flush-median-ms", 50, "ms"), new("pc", "write", "fields-settle", "refresh-heading-edit-far-view-flush-median-ms", 60, "ms"), new("pc", "write", "fields-settle", "toc-insert-full-median-ms", 999, "ms"), new("pc", "write", "fields-settle", "toc-insert-flush-max-ms", 999, "ms"), new("pc", "write", "fields", "toc-insert-median", 999, "ms"), new("pc", "write", "fields-refresh", "caption-page-median-ms", 999, "ms")]), 60.0);
        Expect("settle: no flush row, no value", CheckCommand.WorstSettleFlushMedian([new("pc", "write", "fields-settle", "toc-insert-full-median-ms", 999, "ms")]), (double?)null);
        Expect("TheSettleIsJudgedAgainst250Ms: the limit is a fixed 250 ms on every platform (budget 200 x 1.25)", new[] { "windows", "linux", "macos" }.All(p => CheckCommand.LimitOf(CheckCommand.WriteTable, p, "settle") == 250.0), true);
        Expect("TheSettleIsJudgedAgainst250Ms: the settle budget constant", CheckCommand.SettleBudget, 200.0);
        Expect("settle: a worst flush median above the limit is over and fails the check", CheckCommand.EvaluateWrite("windows", WriteRows("windows", "settle", 0.1)).First(r => r.Key == "settle").Verdict, "over");
        Expect("settle: a worst flush median at the limit is ok, the other settle rows do not count", CheckCommand.EvaluateWrite("windows", WriteRows("windows")).First(r => r.Key == "settle").Verdict, "ok");
        Expect("settle: no row is missing, not a pass", CheckCommand.EvaluateWrite("windows", WriteRows("windows", without: "settle")).First(r => r.Key == "settle").Verdict, "missing");

        // The typing run with fields: four places in both views, each with the refresh of its pauses; its typing rows count into typing.
        var typing = new StringBuilder("first-page\nfields-open view=page n=1 flush-ms=80.50 full-ms=600.00 passes=2\n");
        foreach (var v in WriteRun.TypingViews)
        {
            foreach (var p in WriteRun.TypingFieldsPlaces)
            {
                typing.Append(CultureInfo.InvariantCulture, $"typing case={p} view={v} n=100 median-ms=1.00 p95-ms=2.00 max-ms=3.00\nfields-refresh case={p} view={v} n=10 median-ms=6.00 max-ms=9.00 full-median-ms=30.00 full-max-ms=50.00 passes=1\n");
            }
        }

        var typingRows = WriteRun.ParseTypingFields(typing.ToString(), out var typingError);
        Expect("typing-fields: a full run parses", typingError, (string?)null);
        Expect("typing-fields: the rows carry the prefix and count into the judged typing metric", string.Join('|', typingRows!.Take(2).Select(r => $"{r.Case}/{r.Run}")), "typing/fields-middle-page-median|typing/fields-middle-page-p95");
        Expect("typing-fields: the refresh rows are a family of their own", typingRows!.Single(r => r.Case == "fields-refresh" && r.Run == "numbered-heading-page-median-ms").Value, 6.0);
        Expect("typing-fields: the worst typing p95 holds them", CheckCommand.WorstTypingP95([.. typingRows!.Select(r => new BudgetsCommand.Row("pc", "write", r.Case, r.Run, r.Case == "typing" && r.Run == "fields-caption-writing-p95" ? 9 : r.Value, "ms"))]), 9.0);
        Expect("typing-fields: a run with a place missing is refused", WriteRun.ParseTypingFields(string.Join('\n', typing.ToString().Split('\n').Where(l => !l.StartsWith("typing case=caption view=writing ", StringComparison.Ordinal))), out _), null);
        Expect("typing-fields: a run without the refresh of a place is refused", WriteRun.ParseTypingFields(string.Join('\n', typing.ToString().Split('\n').Where(l => !l.StartsWith("fields-refresh case=caption view=writing ", StringComparison.Ordinal))), out var noRefresh), null);
        Expect("typing-fields: the refusal names the refresh", noRefresh, "the typing-fields run printed no refresh row for caption-writing");
        Expect("typing-fields: the arguments", string.Join(' ', WriteRun.Arguments("typing-fields", "s.json", "t")), $"--measure-typing-fields --settings-file s.json {Path.Combine("t", "thesis/thesis.docx")}");
        Expect("typing-fields: the four places in the order of the app (FieldPlaces.TypingNames)", string.Join(',', WriteRun.TypingFieldsPlaces), "middle,numbered-heading,caption,table-cell");
    }

    private static void WriteSizeCheckTests()
    {
        var root = Path.Combine(Path.GetTempPath(), "shell-probe-selftest", "writesize");
        var fonts = root + "-fonts";
        Directory.CreateDirectory(fonts);
        File.WriteAllBytes(Path.Combine(fonts, "a.ttf"), new byte[7]);

        int Check(string rid, long bytes, params string[] more)
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }

            Directory.CreateDirectory(root);
            File.WriteAllBytes(Path.Combine(root, "RafficaWrite.exe"), new byte[bytes]);
            return SizeCommand.Execute(Options.Parse(["--publish-dir", root, "--fonts-dir", fonts, "--target", "write", "--check", rid, .. more], out _)!);
        }

        const long Win = 50 * 1024 * 1024; // 40 MiB x 1.25 (test table)
        Expect("size --check write (test table): exactly at the limit passes", Check("win-x64", Win), 0);
        Expect("size --check write (test table): one byte above fails", Check("win-x64", Win + 1), 1);
        const long Mac = 56 * 1024 * 1024 + 256 * 1024; // 45 MiB x 1.25 (test table)
        Expect("size --check write (test table): macOS exactly at the limit passes", Check("osx-x64", Mac), 0);
        Expect("size --check write (test table): macOS one byte above fails", Check("osx-x64", Mac + 1), 1);
        Expect("size --check write (test table): the same size passes on arm64 and x64", Check("osx-arm64", Mac), 0);
        // The bundle and the image of Write (milestone 4.9): judged on macOS when given, at the limit and one byte above (test table).
        var bundle = root + "-bundle";
        var image = root + ".dmg";
        int CheckBundle(string rid, long app, long dmg)
        {
            Directory.CreateDirectory(bundle);
            using (var file = File.Create(Path.Combine(bundle, "RafficaWrite")))
            {
                file.SetLength(app);
            }

            using (var file = File.Create(image))
            {
                file.SetLength(dmg);
            }

            return Check(rid, 10, "--app", bundle, "--dmg", image);
        }

        const long BundleLimit = 25 * 1024 * 1024; // 20 MiB x 1.25 (test table)
        const long ImageLimit = 12 * 1024 * 1024 + 512 * 1024; // 10 MiB x 1.25 (test table)
        Expect("size --check write --app --dmg: both exactly at their limits pass", CheckBundle("osx-arm64", BundleLimit, ImageLimit), 0);
        Expect("size --check write --app --dmg: the app one byte above fails", CheckBundle("osx-arm64", BundleLimit + 1, ImageLimit), 1);
        Expect("size --check write --app --dmg: the dmg one byte above fails", CheckBundle("osx-x64", BundleLimit, ImageLimit + 1), 1);
        Expect("size --check write: the bundle options are macOS only", CheckBundle("win-x64", 10, 10), 2);
        var csv = root + ".csv";
        Expect("size write --app --dmg: the recording form exits 0", SizeCommand.Execute(Options.Parse(["--target", "write", "--publish-dir", root, "--fonts-dir", fonts, "--app", bundle, "--dmg", image, "--out", csv], out _)!), 0);
        Expect("size write --app --dmg: both rows are recorded", File.ReadAllText(csv).Contains(",write,size,app,", StringComparison.Ordinal) && File.ReadAllText(csv).Contains(",write,size,dmg,", StringComparison.Ordinal), true);

        CheckCommand.WriteTableForTests = new() { ["windows"] = [], ["linux"] = [], ["macos"] = [] };
        Expect("size --check write: an empty table exits 2", Check("win-x64", 10), 2);
        Expect("size --check write: an empty table exits 2 on Linux", Check("linux-x64", 10), 2);
        Expect("size --check write: an empty table exits 2 on macOS", Check("osx-x64", 10), 2);

        // The recorded table has a size and a zip limit on every platform (the runs of 2026-11-21): a small publish passes, one above the largest limit fails.
        // Half filled: size set, zip not: the zip is unrecorded and fails (exit 1), a platform with no app row still exits 2.
        CheckCommand.WriteTableForTests = new() { ["windows"] = new() { ["size"] = 40 }, ["linux"] = [], ["macos"] = [] };
        Expect("size --check write: size set and zip unset fails", Check("win-x64", 10), 1);
        Expect("size --check write: a platform with no app row still exits 2", Check("linux-x64", 10), 2);
        CheckCommand.WriteTableForTests = null;
        Expect("size --check write (recorded): a small publish passes on Linux", Check("linux-x64", 10), 0);
        Expect("size --check write (recorded): a small publish passes on Windows", Check("win-x64", 10), 0);
        Expect("size --check write (recorded): a small publish passes on macOS", Check("osx-x64", 10), 0);
        Expect("size --check write (recorded): 84 MiB is above the Linux limit of 83.75 MiB", Check("linux-x64", 84L * 1024 * 1024), 1);
        Expect("size --check write (recorded): 84 MiB is below the Windows limit of 91.25 MiB", Check("win-x64", 84L * 1024 * 1024), 0);
        CheckCommand.WriteTableForTests = WriteTestTable();
        Directory.Delete(root, recursive: true);
    }

    /// <summary>
    /// The CI step "Size of the published Write app" calls <c>size --target write ... --out</c>. Every subcommand that takes <c>--target</c> must accept
    /// <c>write</c> in its argument check and refuse an unknown target with a message that names it.
    /// </summary>
    private static void EveryCommandAcceptsTheWriteTarget()
    {
        var root = Path.Combine(Path.GetTempPath(), "shell-probe-selftest", "writetarget");
        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }

        var publish = Path.Combine(root, "publish");
        var fonts = Path.Combine(root, "fonts");
        Directory.CreateDirectory(publish);
        Directory.CreateDirectory(fonts);
        File.WriteAllBytes(Path.Combine(publish, "RafficaWrite.exe"), new byte[10]);
        File.WriteAllBytes(Path.Combine(fonts, "a.ttf"), new byte[7]);
        var csv = Path.Combine(root, "in.csv");
        PdfCsv(csv, WriteRows("windows"));
        var fake = FakeProbe.Create("hang");

        // The size CSV of the CI step (no --check, with --out): exit 0 and rows of the mode write.
        var sizeCsv = Path.Combine(root, "size.csv");
        Expect("size --target write --out: exit 0", SizeCommand.Execute(Options.Parse(["--target", "write", "--publish-dir", publish, "--fonts-dir", fonts, "--out", sizeCsv], out _)!), 0);
        var sizeRows = File.Exists(sizeCsv) ? File.ReadAllLines(sizeCsv) : [];
        Expect("size --target write --out: the rows have the mode write", sizeRows.Length > 1 && sizeRows.Skip(1).All(r => r.Contains(",write,size,", StringComparison.Ordinal)), true);
        Expect("size --target write: a publish folder without RafficaWrite is refused with --check", SizeCommand.Execute(Options.Parse(["--target", "write", "--check", "win-x64", "--publish-dir", fonts, "--fonts-dir", fonts], out _)!), 2);

        var commands = new (string Name, Func<string, int> Run)[]
        {
            ("run", t => RunCommand.Execute(Options.Parse(["--target", t, "--exe", fake, "--case", "nonexistent", "--out", Path.Combine(root, "run.csv")], out _)!)),
            ("size", t => SizeCommand.Execute(Options.Parse(["--target", t, "--publish-dir", publish, "--fonts-dir", fonts, "--out", Path.Combine(root, "s.csv")], out _)!)),
            ("size --check", t => SizeCommand.Execute(Options.Parse(["--target", t, "--check", "win-x64", "--publish-dir", publish, "--fonts-dir", fonts], out _)!)),
            ("check", t => CheckCommand.Execute(Options.Parse(["--target", t, "--platform", "windows", "--in", csv], out _)!)),
        };
        foreach (var (name, run) in commands)
        {
            var (_, writeMessage) = Capture(() => run("write"));
            Expect($"{name} --target write: the target is accepted", writeMessage.Contains("--target must be", StringComparison.Ordinal), false);
            var (_, badMessage) = Capture(() => run("amiga"));
            Expect($"{name} --target amiga: refused with a message naming write", badMessage.Contains("--target must be", StringComparison.Ordinal) && badMessage.Contains("write", StringComparison.Ordinal), true);
        }

        Directory.Delete(root, recursive: true);
    }

    /// <summary>
    /// The CI step "Size of the published PDF app" calls <c>size --target pdf ... --out</c>, a path that only the gallery had a test for.
    /// Every subcommand that takes <c>--target</c> must accept <c>pdf</c> in its argument check and refuse an unknown target with the
    /// message that names the allowed ones; this pins all of them (run, size with and without --check, check).
    /// </summary>
    private static void EveryCommandAcceptsThePdfTarget()
    {
        var root = Path.Combine(Path.GetTempPath(), "shell-probe-selftest", "pdftarget");
        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }

        var publish = Path.Combine(root, "publish");
        var fonts = Path.Combine(root, "fonts");
        Directory.CreateDirectory(publish);
        Directory.CreateDirectory(fonts);
        File.WriteAllBytes(Path.Combine(publish, "RafficaPdf.exe"), new byte[10]);
        File.WriteAllBytes(Path.Combine(fonts, "a.ttf"), new byte[7]);
        var csv = Path.Combine(root, "in.csv");
        PdfCsv(csv, PdfRows("windows"));
        var fake = FakeProbe.Create("hang");

        // The size CSV of the CI step (no --check, with --out): exit 0 and rows of the mode pdf.
        var sizeCsv = Path.Combine(root, "size.csv");
        Expect("size --target pdf --out: exit 0", SizeCommand.Execute(Options.Parse(["--target", "pdf", "--publish-dir", publish, "--fonts-dir", fonts, "--out", sizeCsv], out _)!), 0);
        var sizeRows = File.Exists(sizeCsv) ? File.ReadAllLines(sizeCsv) : [];
        Expect("size --target pdf --out: the rows have the mode pdf", sizeRows.Length > 1 && sizeRows.Skip(1).All(r => r.Contains(",pdf,size,", StringComparison.Ordinal)), true);

        var commands = new (string Name, Func<string, int> Run)[]
        {
            ("run", t => RunCommand.Execute(Options.Parse(["--target", t, "--exe", fake, "--case", "nonexistent", "--out", Path.Combine(root, "run.csv")], out _)!)),
            ("size", t => SizeCommand.Execute(Options.Parse(["--target", t, "--publish-dir", publish, "--fonts-dir", fonts, "--out", Path.Combine(root, "s.csv")], out _)!)),
            ("size --check", t => SizeCommand.Execute(Options.Parse(["--target", t, "--check", "win-x64", "--publish-dir", publish, "--fonts-dir", fonts], out _)!)),
            ("check", t => CheckCommand.Execute(Options.Parse(["--target", t, "--platform", "windows", "--in", csv], out _)!)),
        };
        foreach (var (name, run) in commands)
        {
            var (_, pdfMessage) = Capture(() => run("pdf"));
            Expect($"{name} --target pdf: the target is accepted", pdfMessage.Contains("--target must be", StringComparison.Ordinal), false);
            var (_, badMessage) = Capture(() => run("amiga"));
            Expect($"{name} --target amiga: refused with a message naming pdf", badMessage.Contains("--target must be", StringComparison.Ordinal) && badMessage.Contains("pdf", StringComparison.Ordinal), true);
        }

        Directory.Delete(root, recursive: true);
    }

    // The exit code and what the command wrote to the error stream.
    private static (int Exit, string Error) Capture(Func<int> run)
    {
        var saved = Console.Error;
        var writer = new StringWriter();
        Console.SetError(writer);
        try
        {
            var exit = run();
            return (exit, writer.ToString());
        }
        finally
        {
            Console.SetError(saved);
        }
    }

    private static void PdfSizeCheckTests()
    {
        var root = Path.Combine(Path.GetTempPath(), "shell-probe-selftest", "pdfsize");
        var fonts = root + "-fonts";
        Directory.CreateDirectory(fonts);
        File.WriteAllBytes(Path.Combine(fonts, "a.ttf"), new byte[7]);

        int Check(string rid, long bytes)
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }

            Directory.CreateDirectory(root);
            File.WriteAllBytes(Path.Combine(root, "RafficaPdf.exe"), new byte[bytes]);
            return SizeCommand.Execute(Options.Parse(["--publish-dir", root, "--fonts-dir", fonts, "--target", "pdf", "--check", rid], out _)!);
        }

        const long Win = 50 * 1024 * 1024; // 40 MiB x 1.25 (test table)
        Expect("size --check pdf (test table): exactly at the limit passes", Check("win-x64", Win), 0);
        Expect("size --check pdf (test table): one byte above fails", Check("win-x64", Win + 1), 1);
        const long Mac = 56 * 1024 * 1024 + 256 * 1024; // 45 MiB x 1.25 (test table)
        Expect("size --check pdf (test table): macOS exactly at the limit passes", Check("osx-x64", Mac), 0);
        Expect("size --check pdf (test table): macOS one byte above fails", Check("osx-x64", Mac + 1), 1);
        Expect("size --check pdf (test table): the same size passes on arm64 and x64", Check("osx-arm64", Mac), 0);
        MacBundleTests(root, fonts);
        CheckCommand.PdfTableForTests = new() { ["windows"] = [], ["linux"] = [], ["macos"] = [] };
        Expect("size --check pdf: an empty table exits 2", Check("win-x64", 10), 2);
        Expect("size --check pdf: an empty table exits 2 on Linux", Check("linux-x64", 10), 2);
        Expect("size --check pdf: an empty table exits 2 on macOS", Check("osx-x64", 10), 2);

        // The recorded table: 66 MiB x 1.25 = 82.5 MiB on Windows, 65 MiB x 1.25 = 81.25 MiB on Linux (the zip of the stand-in file is far below 36.25 MiB).
        CheckCommand.PdfTableForTests = null;
        Expect("size --check pdf (recorded): windows exactly at 82.5 MiB passes", Check("win-x64", 82 * 1024 * 1024 + 512 * 1024), 0);
        Expect("size --check pdf (recorded): windows one byte above 82.5 MiB fails", Check("win-x64", 82 * 1024 * 1024 + 512 * 1024 + 1), 1);
        Expect("size --check pdf (recorded): linux exactly at 81.25 MiB passes", Check("linux-x64", 81 * 1024 * 1024 + 256 * 1024), 0);
        Expect("size --check pdf (recorded): linux one byte above 81.25 MiB fails", Check("linux-x64", 81 * 1024 * 1024 + 256 * 1024 + 1), 1);
        Expect("size --check pdf (recorded): macOS exactly at 69 MiB x 1.25 passes", Check("osx-x64", 86 * 1024 * 1024 + 256 * 1024), 0);
        Expect("size --check pdf (recorded): macOS one byte above 69 MiB x 1.25 fails", Check("osx-x64", 86 * 1024 * 1024 + 256 * 1024 + 1), 1);
        Expect("size --check pdf (recorded): the same limit binds arm64", Check("osx-arm64", 86 * 1024 * 1024 + 256 * 1024 + 1), 1);
        Expect("size --check pdf (recorded): macOS asks for no time or memory metric, so a tiny publish passes", Check("osx-x64", 10), 0);
        CheckCommand.PdfTableForTests = PdfTestTable();
        Directory.Delete(root, recursive: true);
    }

    /// <summary>The metrics <c>app</c> (bundle bytes) and <c>dmg</c> (file bytes) of <c>size</c>, with the TEST-ONLY macOS limits app 25 MiB and dmg 12.5 MiB.</summary>
    private static void MacBundleTests(string root, string fonts)
    {
        var bundle = root + "-app";
        var dmg = root + ".dmg";

        int Check(string rid, long appBytes, long? dmgBytes, string target = "pdf")
        {
            foreach (var dir in new[] { root, bundle })
            {
                if (Directory.Exists(dir))
                {
                    Directory.Delete(dir, recursive: true);
                }

                Directory.CreateDirectory(dir);
            }

            // Both executables are there, so only the --app rule (not the missing-executable check) can answer 2 for the gallery.
            File.WriteAllBytes(Path.Combine(root, "RafficaPdf.exe"), new byte[10]);
            File.WriteAllBytes(Path.Combine(root, "RafficaGallery.exe"), new byte[10]);
            Directory.CreateDirectory(Path.Combine(bundle, "Contents", "MacOS"));
            File.WriteAllBytes(Path.Combine(bundle, "Contents", "MacOS", "RafficaPdf"), new byte[appBytes - 4]);
            File.WriteAllBytes(Path.Combine(bundle, "Contents", "Info.plist"), new byte[4]);
            List<string> args = ["--publish-dir", root, "--fonts-dir", fonts, "--target", target, "--check", rid, "--app", bundle];
            if (dmgBytes is { } d)
            {
                File.WriteAllBytes(dmg, new byte[d]);
                args.AddRange(["--dmg", dmg]);
            }

            return SizeCommand.Execute(Options.Parse([.. args], out _)!);
        }

        const long App = 25 * 1024 * 1024;
        const long Dmg = 12 * 1024 * 1024 + 512 * 1024;
        Expect("size --check --app --dmg: both exactly at their limits pass", Check("osx-arm64", App, Dmg), 0);
        Expect("size --check --app --dmg: the app one byte above fails", Check("osx-arm64", App + 1, Dmg), 1);
        Expect("size --check --app --dmg: the dmg one byte above fails", Check("osx-x64", App, Dmg + 1), 1);
        Expect("size --check --app: a missing --dmg skips only that row", Check("osx-x64", App, null), 0);
        Expect("size --check --app: the app is still judged without --dmg", Check("osx-x64", App + 1, null), 1);
        Expect("size --check --app on Windows is a usage error", Check("win-x64", App, null), 2);
        Expect("size --check --app for the gallery is a usage error", Check("osx-x64", App, null, "gallery"), 2);
        Expect("size --check --app for the gallery: the gallery alone would pass", SizeCommand.Execute(Options.Parse(["--publish-dir", root, "--fonts-dir", fonts, "--target", "gallery", "--check", "osx-x64"], out _)!), 0);

        // A metric without a limit in a non-empty macOS table is unrecorded (exit 1), never indicative.
        CheckCommand.PdfTableForTests = new() { ["windows"] = [], ["linux"] = [], ["macos"] = new() { ["cold"] = 100 } };
        Expect("size --check --app: a macOS metric without a limit is unrecorded and exits 1", Check("osx-x64", App, null), 1);
        Expect("check pdf macos: a metric without a limit is unrecorded, not indicative", CheckCommand.JudgePdf("macos", new Dictionary<string, double?> { ["app"] = 1 }, "app")[0].Verdict, "unrecorded");

        // The recorded macOS table: app 76 MiB x 1.25 = 95 MiB and dmg 38 MiB x 1.25 = 47.5 MiB.
        CheckCommand.PdfTableForTests = null;
        const long RecApp = 95 * 1024 * 1024;
        const long RecDmg = 47 * 1024 * 1024 + 512 * 1024;
        Expect("size --check --app --dmg (recorded): both exactly at their limits pass", Check("osx-x64", RecApp, RecDmg), 0);
        Expect("size --check --app --dmg (recorded): the app one byte above fails", Check("osx-x64", RecApp + 1, RecDmg), 1);
        Expect("size --check --app --dmg (recorded): the dmg one byte above fails", Check("osx-arm64", RecApp, RecDmg + 1), 1);
        CheckCommand.PdfTableForTests = PdfTestTable();
        // Setup by side effect: Check rebuilds the stand-in bundle on disk each time, and the "--out" rows test below reads whatever the last call
        // left there and expects an app of exactly App bytes. The recorded-table calls above left RecApp, so one call restores it.
        Check("osx-x64", App, null);

        // Symbolic links are not counted (creating one may need privileges on Windows: then the check is skipped).
        var linkRoot = root + "-links";
        if (Directory.Exists(linkRoot))
        {
            Directory.Delete(linkRoot, recursive: true);
        }

        Directory.CreateDirectory(linkRoot);
        File.WriteAllBytes(Path.Combine(linkRoot, "real"), new byte[100]);
        try
        {
            File.CreateSymbolicLink(Path.Combine(linkRoot, "link"), Path.Combine(linkRoot, "real"));
            Expect("app bundle bytes: a symbolic link is not counted at its target's size", SizeCommand.AppBundleBytes(linkRoot), 100);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            Console.WriteLine($"skipped: symbolic link check ({e.GetType().Name}: no privilege to create a link here)");
        }

        Directory.Delete(linkRoot, recursive: true);

        // Without --check: the bytes as rows of the size CSV.
        var csv = root + "-bundle.csv";
        File.WriteAllBytes(dmg, new byte[1000]);
        var exit = SizeCommand.Execute(Options.Parse(["--target", "pdf", "--publish-dir", root, "--fonts-dir", fonts, "--app", bundle, "--dmg", dmg, "--out", csv], out _)!);
        var lines = File.Exists(csv) ? File.ReadAllLines(csv) : [];
        Expect("size --app --dmg --out: exit 0", exit, 0);
        Expect("size --app --dmg --out: the app row is the bundle bytes", lines.Any(l => l.EndsWith(",pdf,size,app," + App + ",bytes", StringComparison.Ordinal)), true);
        Expect("size --app --dmg --out: the dmg row is the file bytes", lines.Any(l => l.EndsWith(",pdf,size,dmg,1000,bytes", StringComparison.Ordinal)), true);
        Expect("size --dmg: a missing file is a usage error", SizeCommand.Execute(Options.Parse(["--target", "pdf", "--publish-dir", root, "--fonts-dir", fonts, "--dmg", dmg + ".nope", "--out", csv], out _)!), 2);
        Directory.Delete(bundle, recursive: true);
        File.Delete(dmg);
    }

    private static void SizeCheckTests()
    {
        var root = Path.Combine(Path.GetTempPath(), "shell-probe-selftest", "sizecheck");
        var fonts = root + "-fonts";
        Directory.CreateDirectory(fonts);
        File.WriteAllBytes(Path.Combine(fonts, "a.ttf"), new byte[7]);

        int Check(string rid, long bytes, bool random = false)
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }

            Directory.CreateDirectory(root);
            var data = new byte[bytes];
            if (random)
            {
                new Random(1).NextBytes(data);
            }

            File.WriteAllBytes(Path.Combine(root, "RafficaGallery.exe"), data);
            return SizeCommand.Execute(Options.Parse(["--publish-dir", root, "--fonts-dir", fonts, "--target", "gallery", "--check", rid], out _)!);
        }

        const long Win = 51118080; // 48.75 MiB
        const long Lin = 45875200; // 43.75 MiB
        Expect("size --check windows: exactly 48.75 MiB passes", Check("win-x64", Win), 0);
        Expect("size --check windows: one byte above fails", Check("win-x64", Win + 1), 1);
        Expect("size --check windows: the CSV is not written", Directory.EnumerateFiles(root, "*.csv").Any() || File.Exists(Path.Combine(root, "size.csv")), false);
        Expect("size --check linux: exactly 43.75 MiB passes", Check("linux-x64", Lin), 0);
        Expect("size --check linux: one byte above fails", Check("linux-x64", Lin + 1), 1);
        Expect("size --check: the same size passes on windows and fails on linux", Check("win-x64", Lin + 1), 0);
        Expect("size --check: a zip above 20 MiB fails (incompressible 21 MiB)", Check("win-x64", 21 * 1024 * 1024, random: true), 1);
        Expect("size --check: a zip at 19 MiB passes", Check("win-x64", 19 * 1024 * 1024, random: true), 0);
        Expect("size --check macOS is indicative and exits 0", Check("osx-x64", Win * 2), 0);
        Expect("size --check: unknown rid is a usage error", Check("amiga-m68k", 10), 2);

        // An empty folder (a publish that failed) must not pass: the main executable has to be there.
        Directory.CreateDirectory(root);
        foreach (var file in Directory.EnumerateFiles(root))
        {
            File.Delete(file);
        }

        Expect("size --check: an empty publish folder is a usage error", SizeCommand.Execute(Options.Parse(["--publish-dir", root, "--fonts-dir", fonts, "--target", "gallery", "--check", "win-x64"], out _)!), 2);
        File.WriteAllBytes(Path.Combine(root, "lib.dll"), new byte[10]);
        Expect("size --check: a folder without the main executable is a usage error", SizeCommand.Execute(Options.Parse(["--publish-dir", root, "--fonts-dir", fonts, "--target", "gallery", "--check", "win-x64"], out _)!), 2);
        File.WriteAllBytes(Path.Combine(root, "RafficaGallery"), new byte[10]);
        Expect("size --check: the executable of Linux and macOS has no extension", SizeCommand.Execute(Options.Parse(["--publish-dir", root, "--fonts-dir", fonts, "--target", "gallery", "--check", "linux-x64"], out _)!), 0);
        Directory.Delete(root, recursive: true);
    }

    // TEST-ONLY numbers to exercise the verdict logic; they are budgets of nothing. The recorded table is s_sheetsBudgets in CheckCommand.
    private static Dictionary<string, Dictionary<string, double>> SheetsTestTable()
    {
        static Dictionary<string, double> Row() => new()
        {
            ["cold"] = 100, ["warm"] = 80, ["csv-1m"] = 120, ["xlsx-1m"] = 160, ["second"] = 40,
            ["second-csv"] = CheckCommand.SheetsSecondLargeBudget, ["second-xlsx"] = CheckCommand.SheetsSecondLargeBudget,
            ["scroll-p95"] = CheckCommand.SheetsScrollP95Budget, ["scroll-p99"] = CheckCommand.SheetsScrollP99Budget, ["jump"] = CheckCommand.SheetsJumpBudget, ["edit"] = CheckCommand.SheetsEditBudget,
            ["memory-csv"] = 200, ["memory-xlsx"] = 240, ["size"] = 40, ["zip"] = 16,
        };

        return new() { ["windows"] = Row(), ["linux"] = Row(), ["macos"] = Row() };
    }

    /// <summary>
    /// Rows of the Sheets app with every metric at <c>limit + delta</c> of the platform in the table in force; <paramref name="only"/> restricts the delta to one metric, <paramref name="without"/> leaves a metric out. A
    /// metric that is the worse of two files or values has the judged value on one side only, so a check that looks at the other side alone passes nothing.
    /// </summary>
    private static List<BudgetsCommand.Row> SheetsRows(string platform, string? only = null, double delta = 0, string? without = null)
    {
        double At(string key) => (CheckCommand.LimitOf(CheckCommand.SheetsTable, platform, key) ?? 1000) + (only is null || only == key ? delta : 0);
        static BudgetsCommand.Row Row(string @case, string run, double value, string unit = "ms") => new("pc", "sheets", @case, run, value, unit);

        (string Key, BudgetsCommand.Row Row)[] rows =
        [
            ("cold", Row("cold", "1", At("cold"))),
            ("warm", Row("warm", "1", At("warm"))),
            ("csv-1m", Row("csv-1m", "1", At("csv-1m"))),
            ("xlsx-1m", Row("xlsx-1m", "1", At("xlsx-1m"))),
            ("second", Row("second", "1", At("second"))),
            ("second-csv", Row("second-csv-1m", "1", At("second-csv"))),
            ("second-xlsx", Row("second-xlsx-1m", "1", At("second-xlsx"))),
            ("scroll-p95", Row("scroll-csv", "p95", At("scroll-p95"))),
            ("scroll-p95", Row("scroll-xlsx", "p95", 1)),
            ("scroll-p99", Row("scroll-csv", "p99", 1)),
            ("scroll-p99", Row("scroll-xlsx", "p99", At("scroll-p99"))),
            ("jump", Row("jump-csv", "end", 1)),
            ("jump", Row("jump-csv", "home", 1)),
            ("jump", Row("jump-xlsx", "end", 1)),
            ("jump", Row("jump-xlsx", "home", At("jump"))),
            ("edit", Row("edit-1m", "first", 1)),
            ("edit", Row("edit-1m", "few", 1)),
            ("edit", Row("edit-50k", "first", 1)),
            ("edit", Row("edit-50k", "few", At("edit"))),
            ("memory-csv", Row("memory-csv", "1", At("memory-csv") * MiBd, "bytes")),
            ("memory-xlsx", Row("memory-xlsx", "1", At("memory-xlsx") * MiBd, "bytes")),
            ("size", Row("size", "total", At("size") * MiBd, "bytes")),
            ("zip", Row("size", "zip", At("zip") * MiBd, "bytes")),
        ];

        return [.. rows.Where(r => r.Key != without).Select(r => r.Row)];
    }

    /// <summary>A stand-in for the Sheets app: a script that writes the lines and ends.</summary>
    private static string FakeApp(string folder, string name, params string[] lines)
    {
        Directory.CreateDirectory(folder);
        if (OperatingSystem.IsWindows())
        {
            var path = Path.Combine(folder, name + ".cmd");
            File.WriteAllText(path, "@echo off\r\n" + string.Concat(lines.Select(l => $"echo {l}\r\n")));
            return path;
        }

        var script = Path.Combine(folder, name + ".sh");
        File.WriteAllText(script, "#!/bin/sh\n" + string.Concat(lines.Select(l => $"echo '{l}'\n")));
        File.SetUnixFileMode(script, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return script;
    }

    /// <summary>A stand-in for the hand-over: the launch with <c>--measure-second</c> writes <c>first-page</c> and after a wait these lines, the second launch ends at once.</summary>
    private static string FakeHandover(string folder, string name, params string[] lines)
    {
        Directory.CreateDirectory(folder);
        if (OperatingSystem.IsWindows())
        {
            var path = Path.Combine(folder, name + ".cmd");
            File.WriteAllText(path, "@echo off\r\nif not \"%1\"==\"--measure-second\" exit /b 0\r\necho first-page\r\nping -n 3 127.0.0.1 >nul\r\n" + string.Concat(lines.Select(l => $"echo {l}\r\n")));
            return path;
        }

        var script = Path.Combine(folder, name + ".sh");
        File.WriteAllText(script, "#!/bin/sh\n[ \"$1\" = \"--measure-second\" ] || exit 0\necho first-page\nsleep 2\n" + string.Concat(lines.Select(l => $"echo '{l}'\n")));
        File.SetUnixFileMode(script, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return script;
    }

    /// <summary>The target sheets (milestone 5.2.3): the lines of the grid runs, the cases, the run loop with stand-in apps, the metrics, the verdicts and the commands.</summary>
    private static void SheetsTests()
    {
        SheetsLineAndCaseTests();
        SheetsRunTests();
        SheetsVerdictTests();
        SheetsCommandTests();
        SheetsMeasurementsTests();
    }

    private static void SheetsLineAndCaseTests()
    {
        static string Words(IReadOnlyList<(string Key, double Value)> values) => string.Join('|', values.Select(v => string.Create(CultureInfo.InvariantCulture, $"{v.Key}={v.Value}")));

        Expect("parse second-cells line", Lines.TryParseSecondCells("second-cells ms=78.10", out var cells) ? cells : -1, 78.1);
        Expect("parse second-page line as second-cells", Lines.TryParseSecondCells("second-page ms=78.10", out _), false);
        Expect("parse second-cells line as second-page", Lines.TryParseSecond("second-cells ms=78.10", out _), false);
        Expect("parse grid-scroll line", Lines.TryParseGridScroll("grid-scroll p95-ms=7.82 p99-ms=14.21 max-ms=40.00 gap-p99-ms=17.10 gen2=1 gc-pause-ms=3.50", out var scroll) ? Words(scroll) : "-", "p95=7.82|p99=14.21|max=40|gap-p99=17.1|gen2=1|gc-pause=3.5");
        Expect("parse grid-scroll line without a word", Lines.TryParseGridScroll("grid-scroll p95-ms=7.82 p99-ms=14.21 max-ms=40.00 gap-p99-ms=17.10 gen2=1", out _), false);
        Expect("parse grid-scroll line with a bad number", Lines.TryParseGridScroll("grid-scroll p95-ms=x p99-ms=14.21 max-ms=40.00 gap-p99-ms=17.10 gen2=1 gc-pause-ms=3.50", out _), false);
        Expect("parse the scroll line of another app as grid-scroll", Lines.TryParseGridScroll("scroll p99-ms=1.00 max-ms=2.00", out _), false);
        Expect("parse grid-jump line", Lines.TryParseGridJump("grid-jump end-ms=5.50 home-ms=4.25 max-ms=12.00 latency-ms=18.00", out var jump) ? Words(jump) : "-", "end=5.5|home=4.25|max=12|latency=18");
        Expect("parse grid-jump line without a word", Lines.TryParseGridJump("grid-jump end-ms=5.50 home-ms=4.25 max-ms=12.00", out _), false);
        Expect("parse grid-scroll line as grid-jump", Lines.TryParseGridJump("grid-scroll p95-ms=7.82 p99-ms=14.21 max-ms=40.00 gap-p99-ms=17.10 gen2=1 gc-pause-ms=3.50", out _), false);
        const string EditLine = "grid-edit case=first ms=13.00 key-ms=0.50 worker-ms=8.25 rest-ms=2.50 build-ms=0.50 paint-ms=1.00 buttons-ms=0.25 gap-ms=35.75";
        Expect("parse grid-edit line", Lines.TryParseGridEdit(EditLine, out var edit) ? Words(edit) : "-", "first=13|first-key=0.5|first-worker=8.25|first-rest=2.5|first-build=0.5|first-paint=1|first-buttons=0.25|first-gap=35.75");
        Expect("parse grid-edit line of the entry before the file is read", Lines.TryParseGridEdit(EditLine.Replace("first", "early", StringComparison.Ordinal), out edit) ? edit[0].Key : "-", "early");
        Expect("parse grid-edit line of an unknown case", Lines.TryParseGridEdit(EditLine.Replace("first", "last", StringComparison.Ordinal), out _), false);
        Expect("parse grid-edit line without its case", Lines.TryParseGridEdit(EditLine.Replace(" case=first", string.Empty, StringComparison.Ordinal), out _), false);
        Expect("parse grid-edit line without what follows the edit", Lines.TryParseGridEdit(EditLine.Replace(" rest-ms=2.50", string.Empty, StringComparison.Ordinal), out _), false);
        Expect("parse grid-edit line without the buttons", Lines.TryParseGridEdit(EditLine.Replace(" buttons-ms=0.25", string.Empty, StringComparison.Ordinal), out _), false);
        const string WorkLine = "grid-work case=insert ms=9500.50 shown-ms=4100.25 gap-ms=21.75 gap-median-ms=8.50";
        Expect("parse grid-work line", Lines.TryParseGridWork(WorkLine, out var work) ? Words(work) : "-", "insert=9500.5|insert-shown=4100.25|insert-gap=21.75|insert-gap-median=8.5");
        Expect("parse grid-work line of an unknown case", Lines.TryParseGridWork(WorkLine.Replace("insert", "first", StringComparison.Ordinal), out _), false);
        Expect("parse grid-work line without the keys", Lines.TryParseGridWork(WorkLine.Replace(" gap-ms=21.75", string.Empty, StringComparison.Ordinal), out _), false);
        Expect("parse grid-work line as grid-edit", Lines.TryParseGridEdit(WorkLine, out _), false);
        Expect("parse grid-edit line without a part", Lines.TryParseGridEdit(EditLine.Replace(" worker-ms=8.25", string.Empty, StringComparison.Ordinal), out _), false);

        Expect("sheets run: the cases", string.Join(',', SheetsRun.Cases.Select(c => c.Name)), "cold,warm,csv-1m,xlsx-1m,second,second-csv-1m,second-xlsx-1m,scroll-csv,scroll-xlsx,jump-csv,jump-xlsx,edit-1m,edit-50k,edit-early-1m,edit-early-50k,work-1m,work-50k,memory-csv,memory-xlsx");
        Expect("sheets run: runs/warm-ups/pause of the cases", string.Join(' ', SheetsRun.Cases.Select(c => $"{c.Runs}/{c.Warmup}/{c.PauseMs}")), "10/0/5000 10/3/500 10/2/500 10/2/500 10/1/500 10/2/500 10/2/500 5/1/500 5/1/500 5/1/500 5/1/500 10/1/500 10/1/500 5/1/500 5/1/500 3/1/500 3/1/500 10/0/500 10/0/500");
        Expect("sheets run: switch and line of the cases", string.Join(' ', SheetsRun.Cases.Select(c => $"{c.Switch["--measure-".Length..]}:{c.Line}")),
            "startup:first-page startup:first-page startup:first-page startup:first-page second:second-page second:second-page second:second-page scroll:grid-scroll scroll:grid-scroll jump:grid-jump jump:grid-jump edit:grid-edit edit:grid-edit edit-early:grid-edit edit-early:grid-edit work:grid-work work:grid-work memory:memory-bytes memory:memory-bytes");
        Expect("sheets run: the files the cases open", string.Join(',', SheetsRun.Cases.Select(c => Path.GetFileName(c.File))),
            "excel-formulas.xlsx,excel-formulas.xlsx,firewall-1m.csv,formulas-1m.xlsx,excel-formulas.xlsx,excel-formulas.xlsx,excel-formulas.xlsx,firewall-1m.csv,formulas-1m.xlsx,firewall-1m.csv,formulas-1m.xlsx,formulas-1m.xlsx,formulas-50k.xlsx,formulas-1m.xlsx,formulas-50k.xlsx,formulas-1m.xlsx,formulas-50k.xlsx,firewall-1m.csv,formulas-1m.xlsx");
        Expect("sheets run: the cases with a second file are the hand-over cases", string.Join(',', SheetsRun.Cases.Where(c => c.Second is not null).Select(c => $"{c.Name}:{Path.GetFileName(c.Second)}")),
            "second:generated-values.xlsx,second-csv-1m:firewall-1m.csv,second-xlsx-1m:formulas-1m.xlsx");
        Expect("pdf and write: the second case is the hand-over case", string.Join(',', PdfRun.Cases.Concat(WriteRun.Cases).Where(c => c.Second is not null).Select(c => $"{c.Name}:{c.Second}")),
            $"second:{PdfRun.SecondFile},second:{WriteRun.SecondFile}");

        var small = Path.GetFullPath(Path.Combine("testdata", "sheets-corpus", "excel-formulas/excel-formulas.xlsx"));
        var handed = Path.GetFullPath(Path.Combine("testdata", "sheets-corpus", "generated-values/generated-values.xlsx"));
        var csv = Path.GetFullPath(Path.Combine("big", "firewall-1m.csv"));
        Expect("sheets run: a small file is the one of the corpus", string.Join(' ', SheetsRun.Arguments("warm", "s.json", "big")), $"--measure-startup --settings-file s.json {small}");
        Expect("sheets run: a large file is the one of --testdata", string.Join(' ', SheetsRun.Arguments("csv-1m", "s.json", "big")), $"--measure-startup --settings-file s.json {csv}");
        Expect("sheets run: the workbook of 50,000 rules is one of --testdata too", string.Join(' ', SheetsRun.Arguments("edit-50k", "s.json", "big")), $"--measure-edit --settings-file s.json {Path.GetFullPath(Path.Combine("big", "formulas-50k.xlsx"))}");
        Expect("sheets run: --measure-second carries no file value", string.Join(' ', SheetsRun.Arguments("second-csv-1m", "s.json", "big")), $"--measure-second --settings-file s.json {small}");
        var cases = SheetsRun.Resolve("big");
        Expect("sheets run: the second launch hands the large file over", string.Join(' ', PdfRun.SecondArguments("s.json", string.Empty, cases.Single(c => c.Name == "second-csv-1m").Second!)), $"--settings-file s.json {csv}");
        Expect("sheets run: the second launch of second hands the small second file over", cases.Single(c => c.Name == "second").Second, handed);
        Expect("sheets run: every run has a settings file of its own", SheetsRun.Cases.All(c => SheetsRun.Arguments(c.Name, "s.json", "big").Contains("--settings-file")), true);

        // Above the watchdog of the app (30 s for the first page, 150 s for the rest), so that the app says itself why a run did not end.
        Expect("sheets run: the time limit of a startup case", SheetsRun.TimeoutOf("warm"), TimeSpan.FromSeconds(45));
        Expect("sheets run: the time limit of a jump case", SheetsRun.TimeoutOf("jump-csv"), TimeSpan.FromSeconds(165));
        Expect("sheets run: the time limit of an edit case", SheetsRun.TimeoutOf("edit-1m"), TimeSpan.FromSeconds(165));
        Expect("sheets run: the time limit of a hand-over case", SheetsRun.TimeoutOf("second"), TimeSpan.FromSeconds(165));
    }

    private static void SheetsRunTests()
    {
        var folder = Path.Combine(Path.GetTempPath(), "shell-probe-selftest", "sheetsrun");
        if (Directory.Exists(folder))
        {
            Directory.Delete(folder, recursive: true);
        }

        var large = Path.Combine(folder, "large");
        Directory.CreateDirectory(large);
        File.WriteAllBytes(Path.Combine(large, "firewall-1m.csv"), new byte[4]);
        File.WriteAllBytes(Path.Combine(large, "formulas-1m.xlsx"), new byte[4]);
        File.WriteAllBytes(Path.Combine(large, "formulas-50k.xlsx"), new byte[4]);
        var output = Path.Combine(folder, "s.csv");

        int Run(string exe, string @case, string testdata) => RunCommand.Execute(Options.Parse(["--target", "sheets", "--exe", exe, "--case", @case, "--testdata", testdata, "--runs", "1", "--machine", "pc", "--out", output], out _)!);
        string Csv() => File.Exists(output) ? string.Join('|', File.ReadAllLines(output).Skip(1)) : "-";

        var scroll = FakeApp(folder, "scroll", "first-page", "grid-scroll p95-ms=7.82 p99-ms=14.21 max-ms=40.00 gap-p99-ms=17.10 gen2=1 gc-pause-ms=3.50");
        Expect("sheets run: a scroll case exits 0", Run(scroll, "scroll-csv", large), 0);
        Expect("sheets run: a scroll case writes one row per key, without -ms", Csv(),
            "pc,sheets,scroll-csv,p95,7.82,ms|pc,sheets,scroll-csv,p99,14.21,ms|pc,sheets,scroll-csv,max,40,ms|pc,sheets,scroll-csv,gap-p99,17.1,ms|pc,sheets,scroll-csv,gen2,1,count|pc,sheets,scroll-csv,gc-pause,3.5,ms");
        var jump = FakeApp(folder, "jump", "first-page", "grid-jump end-ms=5.50 home-ms=4.25 max-ms=12.00 latency-ms=18.00");
        Expect("sheets run: a jump case exits 0", Run(jump, "jump-xlsx", large), 0);
        Expect("sheets run: a jump case writes one row per key", Csv(), "pc,sheets,jump-xlsx,end,5.5,ms|pc,sheets,jump-xlsx,home,4.25,ms|pc,sheets,jump-xlsx,max,12,ms|pc,sheets,jump-xlsx,latency,18,ms");
        const string First = "grid-edit case=first ms=13.00 key-ms=0.50 worker-ms=8.25 rest-ms=2.50 build-ms=0.50 paint-ms=1.00 buttons-ms=0.25 gap-ms=35.75";
        const string Few = "grid-edit case=few ms=4.00 key-ms=0.25 worker-ms=0.75 rest-ms=0.50 build-ms=0.75 paint-ms=1.25 buttons-ms=0.50 gap-ms=20.50";
        var edit = FakeApp(folder, "edit", "first-page", First, Few);
        Expect("sheets run: an edit case exits 0", Run(edit, "edit-50k", large), 0);
        Expect("sheets run: an edit case writes the rows of both lines", Csv(),
            "pc,sheets,edit-50k,first,13,ms|pc,sheets,edit-50k,first-key,0.5,ms|pc,sheets,edit-50k,first-worker,8.25,ms|pc,sheets,edit-50k,first-rest,2.5,ms|pc,sheets,edit-50k,first-build,0.5,ms|pc,sheets,edit-50k,first-paint,1,ms|pc,sheets,edit-50k,first-buttons,0.25,ms|pc,sheets,edit-50k,first-gap,35.75,ms|"
            + "pc,sheets,edit-50k,few,4,ms|pc,sheets,edit-50k,few-key,0.25,ms|pc,sheets,edit-50k,few-worker,0.75,ms|pc,sheets,edit-50k,few-rest,0.5,ms|pc,sheets,edit-50k,few-build,0.75,ms|pc,sheets,edit-50k,few-paint,1.25,ms|pc,sheets,edit-50k,few-buttons,0.5,ms|pc,sheets,edit-50k,few-gap,20.5,ms");
        var half = FakeApp(folder, "half", "first-page", First);
        var (halfExit, halfMessage) = Capture(() => Run(half, "edit-1m", large));
        Expect("sheets run: an edit run without one of its lines fails", halfExit == 1 && halfMessage.Contains("'few'", StringComparison.Ordinal), true);
        Expect("sheets run: the early case takes no other line", Run(edit, "edit-early-1m", large), 1);
        var early = FakeApp(folder, "early", "first-page", First.Replace("first", "early", StringComparison.Ordinal));
        Expect("sheets run: an early case writes its rows", Run(early, "edit-early-1m", large) == 0 ? Csv().Split('|')[0] : "-", "pc,sheets,edit-early-1m,early,13,ms");
        const string Copy = "grid-work case=copy ms=1500.50 shown-ms=0.00 gap-ms=21.75 gap-median-ms=8.50";
        var work = FakeApp(folder, "work", "first-page", Copy, Copy.Replace("copy", "save", StringComparison.Ordinal));
        Expect("sheets run: a work case writes the rows of both lines", Run(work, "work-1m", large) == 0 ? Csv() : "-",
            "pc,sheets,work-1m,copy,1500.5,ms|pc,sheets,work-1m,copy-shown,0,ms|pc,sheets,work-1m,copy-gap,21.75,ms|pc,sheets,work-1m,copy-gap-median,8.5,ms|"
            + "pc,sheets,work-1m,save,1500.5,ms|pc,sheets,work-1m,save-shown,0,ms|pc,sheets,work-1m,save-gap,21.75,ms|pc,sheets,work-1m,save-gap-median,8.5,ms");
        Expect("sheets run: the work case of the rules takes no line of a save", Run(work, "work-50k", large), 1);
        var memory = FakeApp(folder, "memory", "first-page", "memory-bytes 314572800");
        Expect("sheets run: a memory case exits 0", Run(memory, "memory-csv", large), 0);
        Expect("sheets run: a memory row is in bytes", Csv(), "pc,sheets,memory-csv,1,314572800,bytes");
        var broken = FakeApp(folder, "broken", "first-page", "grid-jump end-ms=x");
        var (brokenExit, brokenMessage) = Capture(() => Run(broken, "jump-csv", large));
        Expect("sheets run: an unreadable grid line fails the run", brokenExit == 1 && brokenMessage.Contains("unreadable line", StringComparison.Ordinal), true);
        var handover = FakeHandover(folder, "handover", "second-page ms=12.50", "second-cells ms=9.25");
        Expect("sheets run: a hand-over case exits 0", Run(handover, "second", large), 0);
        Expect("sheets run: a hand-over case records the second page and the time to its cells", Csv(), "pc,sheets,second,1,12.5,ms|pc,sheets,second-cells,1,9.25,ms");
        Expect("sheets run: the row of the cells has the name of its case", Run(handover, "second-csv-1m", large) == 0 ? Csv() : "-", "pc,sheets,second-csv-1m,1,12.5,ms|pc,sheets,second-csv-1m-cells,1,9.25,ms");
        var noCells = FakeHandover(folder, "nocells", "second-page ms=12.50");
        Expect("sheets run: an app without the line of the cells has the row of the page alone", Run(noCells, "second", large) == 0 ? Csv() : "-", "pc,sheets,second,1,12.5,ms");
        var badCells = FakeHandover(folder, "badcells", "second-page ms=12.50", "second-cells ms=x");
        var (cellsExit, cellsMessage) = Capture(() => Run(badCells, "second", large));
        Expect("sheets run: an unreadable line of the cells fails the run", cellsExit == 1 && cellsMessage.Contains("unreadable line: second-cells", StringComparison.Ordinal), true);

        var pages = Path.Combine(folder, "pages");
        Directory.CreateDirectory(pages);
        foreach (var file in PdfRun.Cases.Where(c => c.Name == "second").SelectMany(c => new[] { c.File, c.Second! }))
        {
            File.WriteAllBytes(Path.Combine(pages, file), new byte[4]);
        }

        Expect("pdf run: the hand-over case has one row as before", RunCommand.Execute(Options.Parse(["--target", "pdf", "--exe", noCells, "--case", "second", "--testdata", pages, "--runs", "1", "--machine", "pc", "--out", output], out _)!) == 0 ? Csv() : "-", "pc,pdf,second,1,12.5,ms");
        Expect("sheets run: a missing large file is a usage error", Run(memory, "memory-csv", Path.Combine(folder, "nope")), 2);
        Expect("sheets run: a hand-over case needs the large file", Run(handover, "second-xlsx-1m", Path.Combine(folder, "nope")), 2);
        Expect("sheets run: an unknown case is a usage error", Run(memory, "memory", large), 2);
        Directory.Delete(folder, recursive: true);
    }

    private static void SheetsVerdictTests()
    {
        static string Recorded(string platform) => string.Join(',', CheckCommand.SheetsTable[platform].Select(e => string.Create(CultureInfo.InvariantCulture, $"{e.Key}={e.Value}")));
        Expect("sheets table: Linux has the app budgets and the fixed limits", Recorded("linux"),
            "cold=290,warm=280,csv-1m=320,xlsx-1m=290,second=30,memory-csv=375,memory-xlsx=565,size=52,zip=23,second-csv=80,second-xlsx=80,scroll-p95=12.8,scroll-p99=20,jump=40,edit=12.8");
        Expect("sheets table: Windows has the app budgets", Recorded("windows"), "cold=240,warm=240,csv-1m=310,xlsx-1m=280,second=40,memory-csv=265,memory-xlsx=460,size=54,zip=23");
        Expect("sheets table: macOS has the app budgets", Recorded("macos"), "cold=770,warm=770,csv-1m=880,xlsx-1m=820,second=60,memory-csv=340,memory-xlsx=530,size=53,zip=24");
        Expect("sheets table: the fixed limits are 100, 16, 25, 50 and 16 ms", string.Join(' ', new[] { "second-csv", "second-xlsx", "scroll-p95", "scroll-p99", "jump", "edit" }.Select(k => string.Create(CultureInfo.InvariantCulture, $"{CheckCommand.LimitOf(CheckCommand.SheetsTable, "linux", k)}"))), "100 100 16 25 50 16");

        static double? Measured(List<CheckCommand.Result> results, string key) => results.Single(r => r.Key == key).Measured;
        static BudgetsCommand.Row Row(string @case, string run, double value, string unit = "ms") => new("pc", "sheets", @case, run, value, unit);
        var hand = CheckCommand.EvaluateSheets("linux",
        [
            Row("jump-csv", "end", 10), Row("jump-csv", "end", 20), Row("jump-csv", "end", 30), Row("jump-csv", "home", 5), Row("jump-xlsx", "end", 8),
            Row("jump-xlsx", "home", 90), Row("jump-xlsx", "home", 33), Row("jump-xlsx", "home", 1), Row("jump-csv", "max", 999), Row("jump-csv", "latency", 999),
            Row("scroll-csv", "p95", 7), Row("scroll-csv", "p95", 9), Row("scroll-csv", "p95", 8), Row("scroll-xlsx", "p95", 6), Row("scroll-csv", "p99", 999),
            Row("edit-1m", "first", 7), Row("edit-1m", "first", 40), Row("edit-1m", "first", 9), Row("edit-1m", "few", 5), Row("edit-50k", "first", 8), Row("edit-50k", "few", 8.5),
            Row("edit-1m", "first-gap", 999), Row("edit-early-1m", "early", 999),
            Row("memory-xlsx", "1", 300 * MiBd, "bytes"), Row("memory-xlsx", "2", 400 * MiBd, "bytes"), Row("memory-xlsx", "3", 350 * MiBd, "bytes"),
        ]);
        Expect("sheets check: jump is the worst of the medians of end and home of both files", Measured(hand, "jump"), 33.0);
        Expect("sheets check: scroll p95 is the worse of the two medians", Measured(hand, "scroll-p95"), 8.0);
        Expect("sheets check: edit is the worst of the medians of first and few of both workbooks", Measured(hand, "edit"), 9.0);
        Expect("sheets check: memory is the median in MiB", Measured(hand, "memory-xlsx"), 350.0);
        Expect("sheets check: the time to the cells of a second file is no part of the judged time",
            Measured(CheckCommand.EvaluateSheets("linux", [Row("second-csv-1m", "1", 90), Row("second-csv-1m-cells", "1", 999)]), "second-csv"), 90.0);
        Expect("sheets check: a scroll figure needs both files", Measured(CheckCommand.EvaluateSheets("linux", [Row("scroll-csv", "p95", 7)]), "scroll-p95"), null);

        CheckCommand.SheetsTableForTests = SheetsTestTable();
        foreach (var platform in new[] { "windows", "linux", "macos" })
        {
            var exact = CheckCommand.EvaluateSheets(platform, SheetsRows(platform));
            Expect($"check sheets {platform}: exactly at the limits is ok", string.Join(',', exact.Select(r => r.Verdict).Distinct()), "ok");
            Expect($"check sheets {platform}: every metric is judged", string.Join(',', exact.Select(r => r.Key)), string.Join(',', s_sheetsKeys));
        }

        foreach (var key in s_sheetsKeys)
        {
            var over = CheckCommand.EvaluateSheets("linux", SheetsRows("linux", key, 0.5));
            Expect($"check sheets: {key} above its limit is over, and only it", string.Join(',', over.Where(r => r.Verdict != "ok").Select(r => $"{r.Key}:{r.Verdict}")), $"{key}:over");
            Expect($"check sheets: {key} over fails the check", CheckCommand.ExitCode(over), 1);
            var missing = CheckCommand.EvaluateSheets("linux", SheetsRows("linux", without: key));
            Expect($"check sheets: {key} without rows is missing, and only it", string.Join(',', missing.Where(r => r.Verdict != "ok").Select(r => $"{r.Key}:{r.Verdict}")), $"{key}:missing");
            Expect($"check sheets: {key} missing fails the check", CheckCommand.ExitCode(missing), 1);
        }

        Expect("check sheets: a jump without the home of one file is missing", CheckCommand.EvaluateSheets("linux", [.. SheetsRows("linux").Where(r => !(r.Case == "jump-xlsx" && r.Run == "home"))]).Single(r => r.Key == "jump").Verdict, "missing");

        foreach (var (file, name) in new[] { ("edit-1m", "first"), ("edit-1m", "few"), ("edit-50k", "first"), ("edit-50k", "few") })
        {
            Expect($"check sheets: an edit without {file}/{name} is missing", CheckCommand.EvaluateSheets("linux", [.. SheetsRows("linux").Where(r => (r.Case, r.Run) != (file, name))]).Single(r => r.Key == "edit").Verdict, "missing");
        }

        // One app budget on a platform: every app metric without one is unrecorded; a fixed limit that the platform does not have is never that.
        CheckCommand.SheetsTableForTests = new() { ["windows"] = new() { ["cold"] = 100 }, ["linux"] = [], ["macos"] = [] };
        var partial = CheckCommand.EvaluateSheets("windows", SheetsRows("windows"));
        Expect("check sheets: with one app budget, the other app metrics are unrecorded", string.Join(',', partial.Where(r => r.Verdict == "unrecorded").Select(r => r.Key)), "warm,csv-1m,xlsx-1m,second,memory-csv,memory-xlsx,size,zip");
        Expect("check sheets: a fixed limit a platform does not have is not judged", string.Join(',', partial.Where(r => r.Verdict == "not judged").Select(r => r.Key)), "second-csv,second-xlsx,scroll-p95,scroll-p99,jump,edit");
        Expect("check sheets: unrecorded fails", CheckCommand.ExitCode(partial), 1);
        CheckCommand.SheetsTableForTests = null;

        // The fixed limits alone, as before the first budgets: they are judged and the app metrics are not, and they are no size limit.
        CheckCommand.SheetsTableForTests = FixedSheetsLimitsOnly();
        var fixedOnly = CheckCommand.EvaluateSheets("linux", SheetsRows("linux"));
        Expect("check sheets (fixed only): the app metrics are not judged", string.Join(',', fixedOnly.Where(r => r.Verdict == "not judged").Select(r => r.Key)), string.Join(',', s_sheetsAppKeys));
        Expect("check sheets (fixed only): the fixed limits are judged", string.Join(',', fixedOnly.Where(r => r.Verdict == "ok").Select(r => r.Key)), string.Join(',', s_sheetsFixedKeys));
        Expect("check sheets (fixed only): it passes at the limits", CheckCommand.ExitCode(fixedOnly), 0);
        Expect("check sheets (fixed only): there is no size limit", CheckCommand.SheetsHasNoLimits("linux", "size", "zip"), true);
        Expect("check sheets (fixed only): the other platforms have no limits", CheckCommand.SheetsHasNoLimits("windows") && CheckCommand.SheetsHasNoLimits("macos"), true);
        CheckCommand.SheetsTableForTests = null;

        foreach (var platform in new[] { "windows", "linux", "macos" })
        {
            var recorded = CheckCommand.EvaluateSheets(platform, SheetsRows(platform));
            Expect($"check sheets {platform} (recorded): what is judged", string.Join(',', recorded.Where(r => r.Verdict == "ok").Select(r => r.Key)), string.Join(',', platform == "linux" ? s_sheetsKeys : s_sheetsAppKeys));
            Expect($"check sheets {platform} (recorded): only the fixed limits of Linux are not judged elsewhere", string.Join(',', recorded.Where(r => r.Verdict != "ok").Select(r => $"{r.Key}:{r.Verdict}")),
                platform == "linux" ? "" : string.Join(',', s_sheetsFixedKeys.Select(k => k + ":not judged")));
            Expect($"check sheets {platform} (recorded): it passes at the limits", CheckCommand.ExitCode(recorded), 0);
            Expect($"check sheets {platform} (recorded): there is a size limit", CheckCommand.SheetsHasNoLimits(platform, "size", "zip"), false);
            foreach (var key in s_sheetsAppKeys)
            {
                Expect($"check sheets {platform} (recorded): {key} above its limit fails", CheckCommand.ExitCode(CheckCommand.EvaluateSheets(platform, SheetsRows(platform, key, 0.5))), 1);
            }
        }
    }

    private static Dictionary<string, Dictionary<string, double>> FixedSheetsLimitsOnly() => new()
    {
        ["windows"] = [],
        ["linux"] = new()
        {
            ["second-csv"] = CheckCommand.SheetsSecondLargeBudget, ["second-xlsx"] = CheckCommand.SheetsSecondLargeBudget,
            ["scroll-p95"] = CheckCommand.SheetsScrollP95Budget, ["scroll-p99"] = CheckCommand.SheetsScrollP99Budget, ["jump"] = CheckCommand.SheetsJumpBudget, ["edit"] = CheckCommand.SheetsEditBudget,
        },
        ["macos"] = [],
    };

    /// <summary>
    /// The committed CSVs of the Sheets app (<c>Docs/measurements/sheets-app-2026-12-26</c>) pass the recorded limits, and every app budget is the median of its platform rounded up, so neither the table nor the files
    /// can change alone. They are from before the edit run, whose limit therefore finds nothing in those of Linux: that is the only thing that is missing there. Those of the Windows PC with the edits
    /// (<c>sheets-app-2026-12-31</c>) pass the same limits, which were not taken from them. The machine column holds the platform and no host name, which can hold the name of a person.
    /// </summary>
    private static void SheetsMeasurementsTests()
    {
        var folder = MeasurementsFolder();
        Expect("sheets measurements: the committed CSVs are found (run the selftest from the repository)", folder is not null, true);
        if (folder is null)
        {
            return;
        }

        string Pattern(string platform) => Path.Combine(folder, "sheets-app-2026-12-26", platform, "*.csv");
        foreach (var platform in new[] { "windows", "linux", "macos", "macos-hosted" })
        {
            Expect($"sheets measurements {platform}: the machine column is the platform", string.Join(',', CommittedRows(Pattern(platform)).Select(r => r.Machine).Distinct()), platform);
        }

        foreach (var platform in new[] { "windows", "linux", "macos" })
        {
            var isLinux = platform == "linux";
            var findings = CheckCommand.EvaluateSheets(platform, CommittedRows(Pattern(platform))).Where(r => r.Verdict is not ("ok" or "not judged")).Select(r => $"{r.Key}:{r.Verdict}");
            Expect($"sheets measurements {platform}: the committed CSVs are within every limit they have rows for", string.Join(',', findings), isLinux ? "edit:missing" : string.Empty);
            Expect($"sheets measurements {platform}: check exits {(isLinux ? "1 without the edit rows" : "0")} on the committed CSVs",
                CheckCommand.Execute(Options.Parse(["--target", "sheets", "--platform", platform, "--in", Pattern(platform)], out _)!), isLinux ? 1 : 0);
            foreach (var result in CheckCommand.EvaluateSheets(platform, CommittedRows(Pattern(platform))).Where(r => s_sheetsAppKeys.Contains(r.Key)))
            {
                var median = result.Measured ?? double.NaN;
                var roundedUp = result.Key.StartsWith("memory", StringComparison.Ordinal) ? Stats.BudgetBytesMemory(median * MiBd) / MiBd
                    : result.Key is "size" or "zip" ? Stats.BudgetBytesSize(median * MiBd) / MiBd
                    : Stats.BudgetMs(median);
                Expect($"sheets measurements {platform}: the budget of {result.Key} is the median rounded up", result.Budget, roundedUp);
            }
        }

        var edited = Path.Combine(folder, "sheets-app-2026-12-31", "windows", "*.csv");
        var rows = CommittedRows(edited);
        Expect("sheets measurements with the edits: the machine column is the platform", string.Join(',', rows.Select(r => r.Machine).Distinct()), "windows");
        Expect("sheets measurements with the edits: every case is there", string.Join(',', SheetsRun.Cases.Select(c => c.Name).Where(name => !rows.Any(r => r.Case == name))), "");
        Expect("sheets measurements with the edits: check exits 0", CheckCommand.Execute(Options.Parse(["--target", "sheets", "--platform", "windows", "--in", edited], out _)!), 0);

        // The limit of an edit binds on the Linux laptop alone, but its figure is there.
        var edit = CheckCommand.EvaluateSheets("linux", rows).Single(r => r.Key == "edit");
        Expect("sheets measurements with the edits: an edit is within the limit of Linux", edit.Verdict, "ok");
    }

    private static void SheetsCommandTests()
    {
        var root = Path.Combine(Path.GetTempPath(), "shell-probe-selftest", "sheetstarget");
        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }

        var publish = Path.Combine(root, "publish");
        var fonts = Path.Combine(root, "fonts");
        Directory.CreateDirectory(publish);
        Directory.CreateDirectory(fonts);
        File.WriteAllBytes(Path.Combine(fonts, "a.ttf"), new byte[7]);
        var csv = Path.Combine(root, "in.csv");

        int CheckRows(string platform, List<BudgetsCommand.Row> rows)
        {
            PdfCsv(csv, rows);
            return CheckCommand.Execute(Options.Parse(["--target", "sheets", "--platform", platform, "--in", csv], out _)!);
        }

        var saved = Console.Out;
        var written = new StringWriter();
        CheckCommand.SheetsTableForTests = FixedSheetsLimitsOnly();
        Console.SetOut(written);
        int windows;
        string windowsError;
        try
        {
            (windows, windowsError) = Capture(() => CheckRows("windows", SheetsRows("windows")));
        }
        finally
        {
            Console.SetOut(saved);
            CheckCommand.SheetsTableForTests = null;
        }

        Expect("check sheets command: a platform without any limit exits 2", windows, 2);
        Expect("check sheets command: it says that no limits are recorded", windowsError.Contains("no limits recorded for target sheets", StringComparison.Ordinal), true);
        Expect("check sheets command: it still prints the medians", written.ToString().Contains("## Sheets app measurement (windows)", StringComparison.Ordinal) && written.ToString().Contains("| jump, worst of end and home (ms) | 1000.0 |", StringComparison.Ordinal), true);
        Expect("check sheets command: Linux passes at the recorded limits", CheckRows("linux", SheetsRows("linux")), 0);
        Expect("check sheets command: Windows passes at the recorded limits", CheckRows("windows", SheetsRows("windows")), 0);
        Expect("check sheets command: Windows without a memory row exits 1", CheckRows("windows", SheetsRows("windows", without: "memory-csv")), 1);
        Expect("check sheets command: a jump above its limit exits 1", CheckRows("linux", SheetsRows("linux", "jump", 1)), 1);
        CheckCommand.SheetsTableForTests = new() { ["windows"] = [], ["linux"] = [], ["macos"] = [] };
        Expect("check sheets command: an empty table exits 2", CheckRows("linux", SheetsRows("linux")), 2);
        CheckCommand.SheetsTableForTests = null;

        int Size(string rid, long bytes)
        {
            File.WriteAllBytes(Path.Combine(publish, "RafficaSheets.exe"), new byte[bytes]);
            return SizeCommand.Execute(Options.Parse(["--target", "sheets", "--check", rid, "--publish-dir", publish, "--fonts-dir", fonts], out _)!);
        }

        // The fixed limits of Linux are no size limit: a size check without one must not pass.
        CheckCommand.SheetsTableForTests = FixedSheetsLimitsOnly();
        Expect("size --check sheets (fixed only): no size limit exits 2 on Linux", Size("linux-x64", 10), 2);
        Expect("size --check sheets (fixed only): no size limit exits 2 on Windows", Size("win-x64", 10), 2);
        CheckCommand.SheetsTableForTests = SheetsTestTable();
        const long Limit = 50 * 1024 * 1024; // 40 MiB x 1.25 (test table)
        Expect("size --check sheets (test table): exactly at the limit passes", Size("win-x64", Limit), 0);
        Expect("size --check sheets (test table): one byte above fails", Size("win-x64", Limit + 1), 1);
        CheckCommand.SheetsTableForTests = null;

        // The recorded sizes: 54, 52 and 53 MiB x 1.25 (the zip of the stand-in file is far below its limit).
        foreach (var (rid, budget) in new[] { ("win-x64", 54L), ("linux-x64", 52L), ("osx-x64", 53L), ("osx-arm64", 53L) })
        {
            var limit = budget * 1024 * 1024 * 5 / 4;
            Expect($"size --check sheets {rid} (recorded): exactly at the limit passes", Size(rid, limit), 0);
            Expect($"size --check sheets {rid} (recorded): one byte above fails", Size(rid, limit + 1), 1);
        }

        var sizeCsv = Path.Combine(root, "size.csv");
        Expect("size --target sheets --out: exit 0", SizeCommand.Execute(Options.Parse(["--target", "sheets", "--publish-dir", publish, "--fonts-dir", fonts, "--out", sizeCsv], out _)!), 0);
        var sizeRows = File.Exists(sizeCsv) ? File.ReadAllLines(sizeCsv) : [];
        Expect("size --target sheets --out: the rows have the mode sheets", sizeRows.Length > 1 && sizeRows.Skip(1).All(r => r.Contains(",sheets,size,", StringComparison.Ordinal)), true);
        Expect("size --target sheets: a publish folder without RafficaSheets is refused with --check", SizeCommand.Execute(Options.Parse(["--target", "sheets", "--check", "win-x64", "--publish-dir", fonts, "--fonts-dir", fonts], out _)!), 2);
        Expect("size --target sheets: the bundle options are not for it", SizeCommand.Execute(Options.Parse(["--target", "sheets", "--publish-dir", publish, "--fonts-dir", fonts, "--app", publish, "--out", sizeCsv], out _)!), 2);

        var fake = FakeProbe.Create("hang");
        PdfCsv(csv, SheetsRows("windows"));
        var commands = new (string Name, Func<string, int> Run)[]
        {
            ("run", t => RunCommand.Execute(Options.Parse(["--target", t, "--exe", fake, "--case", "nonexistent", "--out", Path.Combine(root, "run.csv")], out _)!)),
            ("size", t => SizeCommand.Execute(Options.Parse(["--target", t, "--publish-dir", publish, "--fonts-dir", fonts, "--out", Path.Combine(root, "s.csv")], out _)!)),
            ("size --check", t => SizeCommand.Execute(Options.Parse(["--target", t, "--check", "win-x64", "--publish-dir", publish, "--fonts-dir", fonts], out _)!)),
            ("check", t => CheckCommand.Execute(Options.Parse(["--target", t, "--platform", "windows", "--in", csv], out _)!)),
        };
        foreach (var (name, run) in commands)
        {
            var (_, message) = Capture(() => run("sheets"));
            Expect($"{name} --target sheets: the target is accepted", message.Contains("--target must be", StringComparison.Ordinal), false);
            var (_, badMessage) = Capture(() => run("amiga"));
            Expect($"{name} --target amiga: refused with a message naming sheets", badMessage.Contains("--target must be", StringComparison.Ordinal) && badMessage.Contains("sheets", StringComparison.Ordinal), true);
        }

        Directory.Delete(root, recursive: true);
    }

    private static readonly string[] s_sheetsKeys = ["cold", "warm", "csv-1m", "xlsx-1m", "second", "second-csv", "second-xlsx", "scroll-p95", "scroll-p99", "jump", "edit", "memory-csv", "memory-xlsx", "size", "zip"];

    private static readonly string[] s_sheetsFixedKeys = ["second-csv", "second-xlsx", "scroll-p95", "scroll-p99", "jump", "edit"];

    private static readonly string[] s_sheetsAppKeys = [.. s_sheetsKeys.Except(s_sheetsFixedKeys)];

    private static void Expect<T>(string name, T actual, T expected)
    {
        s_checks++;
        if (!EqualityComparer<T>.Default.Equals(actual, expected))
        {
            s_failures++;
            Console.Error.WriteLine(string.Create(CultureInfo.InvariantCulture, $"FAIL {name}: expected {expected}, got {actual}"));
        }
    }
}

/// <summary>A stand-in for the probe: a script that sleeps.</summary>
static class FakeProbe
{
    public static string Create(string name)
    {
        var folder = Path.Combine(Path.GetTempPath(), "shell-probe-selftest");
        Directory.CreateDirectory(folder);
        if (OperatingSystem.IsWindows())
        {
            var path = Path.Combine(folder, name + ".cmd");
            File.WriteAllText(path, "@echo off\r\nping -n 60 127.0.0.1 >nul\r\n");
            return path;
        }

        var script = Path.Combine(folder, name + ".sh");
        File.WriteAllText(script, "#!/bin/sh\nsleep 60\n");
        File.SetUnixFileMode(script, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return script;
    }
}
