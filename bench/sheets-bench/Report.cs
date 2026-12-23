using System.Globalization;
using System.Runtime.InteropServices;

namespace SheetsBench;

/// <summary>A figure of a run: its samples, and the limit its median is judged by; null for one that is only recorded.</summary>
internal sealed record Figure(string Metric, string File, string Unit, double? Limit, IReadOnlyList<double> Samples)
{
    public double Median
    {
        get
        {
            var sorted = Samples.Order().ToArray();
            var middle = sorted.Length / 2;
            return sorted.Length % 2 == 1 ? sorted[middle] : (sorted[middle - 1] + sorted[middle]) / 2;
        }
    }

    public bool IsMissed => Limit is { } limit && !(Median <= limit);
}

/// <summary>The figures as text: a CSV that grows with every run, and the verdict.</summary>
internal static class Report
{
    public const string Header = "date,machine,os,metric,file,median,min,max,runs,unit,limit,commit";

    public static void Append(string path, IReadOnlyList<Figure> figures, string machine, string commit)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var isNew = !File.Exists(path) || new FileInfo(path).Length == 0;
        using var writer = new StreamWriter(path, append: true) { NewLine = "\n" };
        if (isNew)
        {
            writer.WriteLine(Header);
        }

        var date = DateTime.UtcNow.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        foreach (var figure in figures)
        {
            writer.WriteLine(string.Join(',', date, Cell(machine), Cell(RuntimeInformation.OSDescription), figure.Metric, figure.File, Number(figure.Median), Number(figure.Samples.Min()),
                Number(figure.Samples.Max()), figure.Samples.Count.ToString(CultureInfo.InvariantCulture), figure.Unit, figure.Limit is { } limit ? Number(limit) : string.Empty, Cell(commit)));
        }
    }

    /// <summary>Prints every figure with its verdict. False when one is over its limit.</summary>
    public static bool Judge(IReadOnlyList<Figure> figures, TextWriter output)
    {
        foreach (var figure in figures)
        {
            var verdict = figure.Limit is { } limit ? $"  limit {Number(limit)}: {(figure.IsMissed ? "MISSED" : "ok")}" : "  recorded";
            output.WriteLine($"{figure.Metric,-22} {figure.File,-18} median {Number(figure.Median),10} {figure.Unit} (min {Number(figure.Samples.Min())}, max {Number(figure.Samples.Max())}){verdict}");
        }

        return !figures.Any(figure => figure.IsMissed);
    }

    private static string Cell(string text) => text.Replace(',', ' ').Trim();

    private static string Number(double value) => value.ToString("0.000", CultureInfo.InvariantCulture);
}
