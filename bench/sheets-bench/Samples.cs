using System.Diagnostics;
using System.Globalization;
using Raffica.Sheets.Csv;
using Raffica.Sheets.Model;
using Raffica.Sheets.Xlsx;

namespace SheetsBench;

/// <summary>What one process measures. Every line is <c>name=value</c> pairs; times in milliseconds, working sets in MiB.</summary>
internal static class Samples
{
    /// <summary>The header and the first 100 rows.</summary>
    private const int ScreenRows = 101;

    private const int ViewportValues = 5_000;
    private const int Viewports = 200;

    /// <summary>What an app needs for its first screen. The parent takes the time from the start of this process to the line.</summary>
    public static int FirstScreen(string file, TextWriter output)
    {
        int rows;
        if (IsCsv(file))
        {
            using var csv = CsvFile.Open(file);
            rows = csv.ReadFirstScreen().Workbook.Sheets[0].Cells.RowCount;
        }
        else
        {
            using var book = XlsxFile.Open(file);
            var sheet = book.Workbook.Sheets[book.Workbook.ActiveSheet];
            book.ReadRows(sheet, ScreenRows);
            rows = sheet.Cells.RowCount;
        }

        Say(output, $"rows={rows}");
        return rows > 0 ? 0 : 1;
    }

    public static int Whole(string file, TextWriter output)
    {
        var watch = Stopwatch.StartNew();
        if (IsCsv(file))
        {
            using var csv = CsvFile.Open(file);
            var import = csv.ReadRest();
            Say(output, $"read={watch.Elapsed.TotalMilliseconds:0.000}");
            Say(output, $"read-memory={WorkingSet():0.0}");
            GC.KeepAlive(import);
            return 0;
        }

        using var book = XlsxFile.Open(file);
        book.ReadAll();
        Say(output, $"read={watch.Elapsed.TotalMilliseconds:0.000}");
        Say(output, $"read-cpu={CpuTime():0.000}");
        Say(output, $"read-memory={WorkingSet():0.0}");

        var sheet = book.Workbook.Sheets[book.Workbook.ActiveSheet];
        Say(output, $"viewport={ReadViewports(sheet.Cells):0.0000}");

        var target = Path.Combine(Path.GetTempPath(), "sheets-bench-" + Guid.NewGuid().ToString("N") + ".xlsx");
        try
        {
            Say(output, $"save-unchanged={Save(book, target):0.000}");
            sheet.SetValue(FirstInput(sheet.Cells), CellValue.Num(4242));
            Say(output, $"save-one-cell={Save(book, target):0.000}");
            Say(output, $"save-memory={WorkingSet():0.0}");
        }
        finally
        {
            File.Delete(target);
        }

        return 0;
    }

    public static int Raw(string file, TextWriter output)
    {
        var watch = Stopwatch.StartNew();
        var nodes = RawPass.Read(file);
        Say(output, $"raw={watch.Elapsed.TotalMilliseconds:0.000}");
        Say(output, $"raw-cpu={CpuTime():0.000}");
        return nodes > 0 ? 0 : 1;
    }

    /// <summary>The 95th percentile of reading 5,000 values of a fresh snapshot with the strings of their texts, at places all over the sheet that were not looked at before.</summary>
    internal static double ReadViewports(CellStore cells)
    {
        var cols = Math.Min(cells.ColumnCount, 50);
        var rows = Math.Min(cells.RowCount, (ViewportValues + cols - 1) / cols);
        var values = new CellValue[rows * cols];
        var times = new double[Viewports];
        var characters = 0L;
        for (var i = 0; i < times.Length; i++)
        {
            var top = (int)((cells.RowCount - rows) * (long)i / times.Length);
            var start = Stopwatch.GetTimestamp();
            cells.Snapshot().Read(top, 0, rows, cols, values);

            // A value read from a cell makes its string only when it is asked for, as a view does.
            foreach (ref readonly var value in values.AsSpan())
            {
                characters += value.Text?.Length ?? 0;
            }

            times[i] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        }

        GC.KeepAlive(characters);
        return Percentile(times, 95);
    }

    /// <summary>The time that so many of a hundred samples do not pass.</summary>
    internal static double Percentile(double[] times, int percent)
    {
        double[] sorted = [.. times.Order()];
        return sorted[(sorted.Length * percent / 100) - 1];
    }

    private static double Save(XlsxFile book, string target)
    {
        var watch = Stopwatch.StartNew();
        book.SaveAsync(target).GetAwaiter().GetResult();
        return watch.Elapsed.TotalMilliseconds;
    }

    /// <summary>A number in the middle of the sheet that is no result.</summary>
    internal static CellRef FirstInput(CellStore cells)
    {
        for (var row = cells.RowCount / 2; row < cells.RowCount; row++)
        {
            for (var col = 0; col < cells.ColumnCount; col++)
            {
                if (cells.Get(row, col).Kind == CellKind.Number && cells.Formula(row, col) < 0)
                {
                    return new CellRef(row, col);
                }
            }
        }

        throw new InvalidOperationException("The sheet has no number to change.");
    }

    /// <summary>The processor time of all threads of this process: the reader inflates and reads the shared strings on others, the raw pass uses one.</summary>
    private static double CpuTime() => Environment.CpuUsage.TotalTime.TotalMilliseconds;

    internal static double WorkingSet()
    {
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
        using var process = Process.GetCurrentProcess();
        return process.WorkingSet64 / (1024.0 * 1024);
    }

    internal static bool IsCsv(string file) => file.EndsWith(".csv", StringComparison.OrdinalIgnoreCase);

    internal static void Say(TextWriter output, FormattableString line)
    {
        output.WriteLine(line.ToString(CultureInfo.InvariantCulture));
        output.Flush();
    }
}
