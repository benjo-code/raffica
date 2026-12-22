using System.Diagnostics;
using System.Globalization;
using System.Text;
using Engine.Common;
using ReadBench.Xlsx;

namespace ReadBench.Probe;

/// <summary>
/// <c>sheets-read lo-check</c>: what LibreOffice (<c>soffice --headless --convert-to csv</c>, a fresh profile for every conversion) shows
/// for the Excel probe files, and whether its values for <c>formulas.xlsx</c> equal Excel's own copy. Prints counts and the values of the
/// probe files (made by the spike); never a cell of another file. Parameters of the comparison: all sheets exported
/// (<c>csv:Text - txt - csv (StarCalc):44,34,76,1,,0,false,false,false,false,false,-1</c>, one file per sheet), the <c>Calc</c> sheet, columns A to K
/// (the volatile column L is left out), rows 2 to 3,000, numbers equal within a relative 1e-9 after a decimal comma is read as a point (LibreOffice
/// writes the system's decimal mark), text equal, logicals as TRUE/FALSE. Exit 0 when run and 0 cells differ, 1 when cells differ or a conversion failed.
/// </summary>
static class LoCheck
{
    const string AllSheets = "csv:Text - txt - csv (StarCalc):44,34,76,1,,0,false,false,false,false,false,-1";
    const int FirstRow = 1, LastRow = 2999, Columns = 11, CalcSheet = 2;

    // probe file -> the cached values it holds in B1:B3 (null: none)
    static readonly (string File, string[]? Cache)[] Probes =
    [
        (ProbeCheck.FullCalc, ["999", "999", "stale"]),
        (ProbeCheck.NoValue, null),
        (ProbeCheck.Stale, ["999", "999", "stale"]),
        (ProbeCheck.StaleNoCalcPr, ["999", "999", "stale"]),
        (ProbeCheck.StaleAsExcel, ["999", "999", "stale"]),
        (ProbeCheck.StaleAppXml, ["999", "999", "stale"]),
        (ProbeCheck.StaleZeroCache, ["0", "0", "0"]),
        (ProbeCheck.StaleGeneratorShape, ["0", "0", "0"]),
    ];

    public static int Run(string? soffice, string data, string probes, string work)
    {
        soffice = Locate(soffice);
        if (soffice is null) { Console.Error.WriteLine("soffice not found: pass --soffice <path> or set SOFFICE"); return 2; }
        Directory.CreateDirectory(work);
        Console.WriteLine($"soffice: {Path.GetFileName(soffice)}");
        int failed = 0;

        Console.WriteLine("probe files (column B, rows 1 to 3; the results are 6 / 9 / yes):");
        foreach (var (file, cache) in Probes)
        {
            string path = Path.Combine(probes, file);
            var rows = Convert(soffice, path, "csv", work, file);
            if (rows is null) { failed++; Console.WriteLine($"  {file}: conversion failed"); continue; }
            var b = Enumerable.Range(0, 3).Select(i => rows.Count > i && rows[i].Count > 1 ? rows[i][1] : "(missing)").ToArray();
            string[] expected = ["6", "9", "yes"];
            var verdict = b.Select((v, i) => v == expected[i] ? "calculated" : cache is not null && v == cache[i] ? "cache" : "other");
            Console.WriteLine($"  {file}: {string.Join(" / ", b)}  per cell: {string.Join(",", verdict)}  (cached: {(cache is null ? "none" : string.Join("/", cache))})");
        }

        string formulas = Path.Combine(data, "formulas.xlsx");
        string excelCopy = Path.Combine(data, "excel", "formulas.xlsx");
        if (!File.Exists(formulas) || !File.Exists(excelCopy)) { Console.WriteLine($"value comparison NOT RUN: needs {formulas} and Excel's copy {excelCopy}"); return failed > 0 ? 1 : 0; }
        var calc = ConvertSheet(soffice, formulas, work, "formulas-Calc");
        if (calc is null) { Console.WriteLine("value comparison: conversion failed"); return 1; }
        using var reader = SpanXlsxReader.Open(excelCopy);
        reader.LoadAll();
        var book = reader.Book;
        long compared = 0, differ = 0, numbers = 0, texts = 0;
        for (int r = FirstRow; r <= LastRow; r++)
            for (int c = 0; c < Columns; c++)
            {
                var v = book.Cell(CalcSheet, r, c).Value;
                string lo = r < calc.Count && c < calc[r].Count ? calc[r][c] : "";
                compared++;
                bool same;
                switch (v.Kind)
                {
                    case CellKind.Number:
                        numbers++;
                        same = double.TryParse(lo.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double d) && Math.Abs(d - v.Number) <= 1e-9 * Math.Max(1, Math.Abs(v.Number));
                        break;
                    case CellKind.Empty: same = lo.Length == 0; break;
                    default: texts++; same = lo == v.ToString(); break;
                }
                if (!same) differ++;
            }
        Console.WriteLine($"formulas.xlsx, Calc sheet, A to K, rows 2 to {LastRow + 1}: {compared:N0} cells compared ({numbers:N0} numbers, {texts:N0} texts and logicals), {differ:N0} differ from Excel's copy");
        return failed > 0 || differ > 0 ? 1 : 0;
    }

    static string? Locate(string? given)
    {
        if (given is not null) return File.Exists(given) ? given : null;
        var env = Environment.GetEnvironmentVariable("SOFFICE");
        if (!string.IsNullOrEmpty(env) && File.Exists(env)) return env;
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            foreach (var name in new[] { "soffice", "soffice.exe" })
                if (File.Exists(Path.Combine(dir, name))) return Path.Combine(dir, name);
        foreach (var p in new[] { "/Applications/LibreOffice.app/Contents/MacOS/soffice", @"C:\Program Files\LibreOffice\program\soffice.exe",
                     Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "LibreOffice-admin", "program", "soffice.exe") })
            if (File.Exists(p)) return p;
        return null;
    }

    static List<List<string>>? ConvertSheet(string soffice, string file, string work, string produced)
    {
        var rows = Convert(soffice, file, AllSheets, work, produced);
        return rows;
    }

    /// <summary>One conversion with a fresh profile and output folder; returns the rows of the produced CSV (the file <c>&lt;stem&gt;.csv</c> or, for the all-sheets filter, <c>&lt;stem&gt;-Calc.csv</c>).</summary>
    static List<List<string>>? Convert(string soffice, string file, string target, string work, string label)
    {
        string run = Path.Combine(Path.GetFullPath(work), Guid.NewGuid().ToString("N"));
        string profile = Path.Combine(run, "profile"), outDir = Path.Combine(run, "out");
        Directory.CreateDirectory(profile); Directory.CreateDirectory(outDir);
        try
        {
            var psi = new ProcessStartInfo(soffice) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
            psi.ArgumentList.Add("-env:UserInstallation=file:///" + profile.Replace('\\', '/').TrimStart('/'));
            psi.ArgumentList.Add("--headless");
            psi.ArgumentList.Add("--convert-to"); psi.ArgumentList.Add(target);
            psi.ArgumentList.Add("--outdir"); psi.ArgumentList.Add(outDir);
            psi.ArgumentList.Add(Path.GetFullPath(file));
            using var p = Process.Start(psi)!;
            var o = p.StandardOutput.ReadToEndAsync(); var e = p.StandardError.ReadToEndAsync();
            if (!p.WaitForExit(300_000))
            {
                Console.Error.WriteLine($"soffice (process {p.Id}) for {label} ran longer than 300 s; stopping that process and its children");
                p.Kill(entireProcessTree: true);   // a process this tool started
                return null;
            }
            if (p.ExitCode != 0) { Console.Error.WriteLine($"soffice exit code {p.ExitCode} for {label}: {e.Result.Trim()[..Math.Min(200, e.Result.Trim().Length)]}"); return null; }
            string stem = Path.GetFileNameWithoutExtension(file);
            string produced = Path.Combine(outDir, target == "csv" ? stem + ".csv" : stem + "-Calc.csv");
            return File.Exists(produced) ? ParseCsv(File.ReadAllText(produced, new UTF8Encoding(false))) : null;
        }
        finally { try { Directory.Delete(run, true); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
    }

    /// <summary>RFC 4180: quoted fields with doubled quotes and line breaks inside.</summary>
    static List<List<string>> ParseCsv(string text)
    {
        var rows = new List<List<string>>();
        var row = new List<string>();
        var sb = new StringBuilder();
        bool quoted = false, any = false;
        for (int i = 0; i < text.Length; i++)
        {
            char ch = text[i];
            if (quoted)
            {
                if (ch == '"') { if (i + 1 < text.Length && text[i + 1] == '"') { sb.Append('"'); i++; } else quoted = false; }
                else sb.Append(ch);
            }
            else if (ch == '"') { quoted = true; any = true; }
            else if (ch == ',') { row.Add(sb.ToString()); sb.Clear(); any = true; }
            else if (ch == '\n' || ch == '\r')
            {
                if (ch == '\r' && i + 1 < text.Length && text[i + 1] == '\n') i++;
                row.Add(sb.ToString()); sb.Clear(); rows.Add(row); row = []; any = false;
            }
            else { sb.Append(ch); any = true; }
        }
        if (any || sb.Length > 0 || row.Count > 0) { row.Add(sb.ToString()); rows.Add(row); }
        return rows;
    }
}
