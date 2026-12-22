<#
.SYNOPSIS
  What Excel does to the values of the firewall CSVs on import, cell by cell against the generator's text (Windows only, needs Excel).

.DESCRIPTION
  For each 50k variant two ways in are tried, each in a fresh hidden Excel:
    open      Workbooks.Open(file), what a double click does (the separator, the decimal mark and the encoding come from the system
              settings and the file; this PC is German, so a comma file is not split at all)
    explicit  Workbooks.Open(file, Format) with the separator named: Format 2 (comma, US number rules) for the comma file, Format 4
              (semicolon, the system's number rules) for the two German files, as a user who picks the separator gets it
  Every cell is compared with the generator's exact text (firewall-50k.values.tsv, with the decimal comma and the Windows-1252
  replacement applied the way the variant's file has them). A cell is "changed" when Excel did not keep it as the same text: it
  stored a number or a date for it, made a formula of it, turned a character into another, or dropped it. A number is kept when its
  shortest round-trip text equals the source text. Cells of the awkward kinds of the generator's Kinds table (spec 4.1) are counted
  per kind.

  Outputs (in -Out): excel-csv-import.csv (counts, columns `date,machine,os,engine,metric,median,min,max,unit,commit`, unit `cells`;
  the metric is `<mode>/<file>/<name>`, name = changed-<kind>, changed-none, changed-total, total-<kind>, formula-cells, used-rows,
  used-columns), excel-csv-changes.csv (the cells of the `open` mode) and excel-csv-changes-explicit.csv (the `explicit` mode), both
  `file,row,col,kind,source,excel_value,excel_text,number_format` with at most -PerKind rows per kind (row and col 0-based, row 0 is
  the header; `source`, `excel_value` and `excel_text` escape tab, line feed and backslash as \t, \n and \\ like the TSV).
  When Excel did not split the file into columns (fewer than 16 used columns), the cells are not compared and only used-rows and
  used-columns are written.

.PARAMETER Data
  The generator's folder (default artifacts/spikes/sheets).
.PARAMETER Out
  Where the three files go (default spikes/sheets/excel/results).
.PARAMETER PerKind
  Rows per kind in the change lists (default 200, the length of the manifest's lists).
.PARAMETER Machine
  Machine label of the rows. -Commit: commit of the rows (default `git rev-parse --short HEAD`).

.EXAMPLE
  pwsh spikes/sheets/excel/excel-csv-import.ps1
#>
param(
    [string]$Data = (Join-Path $PSScriptRoot '..\..\..\artifacts\spikes\sheets'),
    [string]$Out = (Join-Path $PSScriptRoot 'results'),
    [int]$PerKind = 200,
    [string]$Machine = 'Windows Intel Core i5-9500T',
    [string]$Commit = ''
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'excel-common.ps1')

Add-Type -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

public static class CsvOracle
{
    const string Ip = @"(?:\d{1,3}(?:\.\d{1,3}){3})";
    static readonly Regex s_ipv4 = new Regex("^" + Ip + "$");
    static readonly Regex s_ipv6 = new Regex("^[0-9a-f]{1,4}(?::[0-9a-f]{0,4}){2,7}$");
    static readonly Regex s_subnet = new Regex("^" + Ip + @"/\d{1,2}$");
    static readonly Regex s_range = new Regex("^" + Ip + "-" + Ip + "$");
    static readonly Regex s_portRange = new Regex(@"^\d+-\d+$");
    static readonly Regex s_leadingZero = new Regex(@"^0\d+$");
    static readonly Regex s_version = new Regex(@"^(?:\d+\.\d*[1-9]0+|\d+\.\d+\.\d+)$");
    static readonly Regex s_longId = new Regex(@"^\d{16,}$");
    static readonly Regex s_iso = new Regex(@"^\d{4}-\d{2}-\d{2}$");
    static readonly Regex s_german = new Regex(@"^\d{2}\.\d{2}\.\d{4}$");

    public static readonly string[] AllKinds =
    {
        "ipv4", "ipv6", "subnet", "addressRange", "any", "list", "portRange", "leadingZeroPort", "versionLike", "longId",
        "leadingEquals", "leadingPlus", "leadingMinus", "leadingAt", "comma", "quote", "semicolon", "umlaut", "emoji",
        "multilineComment", "isoDate", "germanDate", "emptyCell", "trailingEmptyColumn",
    };

    // The same decision as the generator's Kinds.Of (spikes/sheets/testdata/Common.cs), from the column and the text of the source cell.
    public static List<string> KindsOf(int col, string t)
    {
        var r = new List<string>();
        if (col == 16) { if (t.Length == 0) r.Add("trailingEmptyColumn"); return r; }
        if (t.Length == 0) { r.Add("emptyCell"); return r; }
        if (col == 5 || col == 7)
        {
            if (t == "any") r.Add("any");
            else if (t.Contains(", ") && t.Split(new[] { ", " }, StringSplitOptions.None).Length >= 2) r.Add("list");
            else if (s_ipv4.IsMatch(t)) r.Add("ipv4");
            else if (s_subnet.IsMatch(t)) r.Add("subnet");
            else if (s_range.IsMatch(t)) r.Add("addressRange");
            else if (s_ipv6.IsMatch(t)) r.Add("ipv6");
        }
        if ((col == 8 || col == 9 || col == 10) && t == "any") r.Add("any");
        if (col == 9)
        {
            if (s_portRange.IsMatch(t)) r.Add("portRange");
            if (s_leadingZero.IsMatch(t)) r.Add("leadingZeroPort");
        }
        if (col == 0 && s_longId.IsMatch(t)) r.Add("longId");
        if (col == 1)
        {
            if (t.Contains(",")) r.Add("comma");
            if (t.Contains("\"")) r.Add("quote");
            if (t.Contains(";")) r.Add("semicolon");
            if (t.IndexOfAny(new[] { 'ä', 'ö', 'ü', 'Ä', 'Ö', 'Ü', 'ß' }) >= 0) r.Add("umlaut");
            if (t.Any(char.IsSurrogate)) r.Add("emoji");
        }
        if (col == 15)
        {
            if (s_version.IsMatch(t)) r.Add("versionLike");
            if (t[0] == '=') r.Add("leadingEquals");
            if (t[0] == '+') r.Add("leadingPlus");
            if (t[0] == '-') r.Add("leadingMinus");
            if (t[0] == '@') r.Add("leadingAt");
            if (t.Contains("\n")) r.Add("multilineComment");
        }
        if (col == 13 || col == 14)
        {
            if (s_iso.IsMatch(t)) r.Add("isoDate");
            if (s_german.IsMatch(t)) r.Add("germanDate");
        }
        return r;
    }

    static string Unescape(string s)
    {
        if (s.IndexOf('\\') < 0) return s;
        var sb = new StringBuilder(s.Length);
        for (int i = 0; i < s.Length; i++)
        {
            if (s[i] == '\\' && i + 1 < s.Length)
            {
                char n = s[++i];
                sb.Append(n == 't' ? '\t' : n == 'n' ? '\n' : n);
            }
            else sb.Append(s[i]);
        }
        return sb.ToString();
    }

    public static string Escape(string t) { return t.Replace("\\", "\\\\").Replace("\t", "\\t").Replace("\n", "\\n"); }

    static string Map1252(string text)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var strict = Encoding.GetEncoding(1252, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);
        var sb = new StringBuilder();
        foreach (var rune in text.EnumerateRunes())
        {
            var s = rune.ToString();
            try { strict.GetBytes(s); sb.Append(s); } catch (EncoderFallbackException) { sb.Append('?'); }
        }
        return sb.ToString();
    }

    /// <summary>The text of every cell of the 50k export as the variant's file holds it (17 cells a record, the header first).</summary>
    public static string[][] Load(string tsvPath, bool decimalComma, bool map1252)
    {
        var rows = new List<string[]>();
        foreach (var line in File.ReadLines(tsvPath, new UTF8Encoding(false)))
        {
            var cells = line.Split('\t').Select(Unescape).ToArray();
            if (cells.Length != 17) throw new InvalidDataException("A record of the values file has " + cells.Length + " cells.");
            if (decimalComma)
            {
                var t = cells[12];
                if (t.Length > 0 && t.All(ch => ch >= '0' && ch <= '9' || ch == '.')) cells[12] = t.Replace('.', ',');
            }
            if (map1252) for (int c = 0; c < cells.Length; c++) cells[c] = Map1252(cells[c]);
            rows.Add(cells);
        }
        return rows.ToArray();
    }

    /// <summary>The shortest text that reads back as this number, with the file's decimal mark.</summary>
    public static string Canonical(double d, char mark)
    {
        if (d == Math.Floor(d) && Math.Abs(d) < 1e15) return ((long)d).ToString(CultureInfo.InvariantCulture);
        return d.ToString("R", CultureInfo.InvariantCulture).Replace('.', mark);
    }

    public static string ValueText(object v)
    {
        if (v == null) return "";
        if (v is double) return ((double)v).ToString("R", CultureInfo.InvariantCulture);
        if (v is bool) return (bool)v ? "TRUE" : "FALSE";
        if (v is int) return "#ERROR(" + (int)v + ")";
        return Convert.ToString(v, CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// The cells Excel did not keep as the same text: [row, col] 0-based. values is Range.Value2 of A1 on (1-based); expected is Load.
    /// A string is kept when it is equal; a number when Canonical equals the source; an empty cell when the source is empty.
    /// </summary>
    public static List<int[]> Changed(object[,] values, string[][] expected, char mark)
    {
        var result = new List<int[]>();
        int vr = values.GetLength(0), vc = values.GetLength(1);
        for (int r = 0; r < expected.Length; r++)
            for (int c = 0; c < 17; c++)
            {
                string exp = expected[r][c];
                object v = r < vr && c < vc ? values[r + 1, c + 1] : null;
                bool same;
                if (v == null) same = exp.Length == 0;
                else if (v is string) same = (string)v == exp;
                else if (v is double) same = Canonical((double)v, mark) == exp;
                else same = false;
                if (!same) result.Add(new[] { r, c });
            }
        return result;
    }

    /// <summary>Counts every kind over the source cells (cells of kind "none" are not counted).</summary>
    public static Dictionary<string, int> TotalPerKind(string[][] expected)
    {
        var d = AllKinds.ToDictionary(k => k, k => 0);
        for (int r = 0; r < expected.Length; r++)
            for (int c = 0; c < 17; c++)
                foreach (var k in KindsOf(c, expected[r][c])) d[k]++;
        return d;
    }
}
'@

$Data = (Resolve-Path -LiteralPath $Data).Path
New-Item -ItemType Directory -Path $Out -Force | Out-Null
$Out = (Resolve-Path -LiteralPath $Out).Path
$tsv = Join-Path $Data 'firewall-50k.values.tsv'
$date = (Get-Date).ToString('yyyy-MM-dd')
$os = Get-OsLabel
$commitText = Get-ShortCommit $Commit
$inv = [Globalization.CultureInfo]::InvariantCulture

$variants = @(
    @{ File = 'firewall-50k.csv'; Format = 2; Decimal = '.'; Comma = $false; Map1252 = $false },
    @{ File = 'firewall-50k-de-1252.csv'; Format = 4; Decimal = ','; Comma = $true; Map1252 = $true },
    @{ File = 'firewall-50k-de-utf8bom.csv'; Format = 4; Decimal = ','; Comma = $true; Map1252 = $false }
)

function Quote-Csv([string]$s) { if ($s -match '[",\r\n]') { '"' + $s.Replace('"', '""') + '"' } else { $s } }

function Read-Cell {
    # value, text and number format of one cell (0-based row and column); #### from a narrow column is fixed by fitting the column once
    param($Sheet, [int]$Row, [int]$Col, [hashtable]$Fitted)
    $cell = $Sheet.Cells.Item($Row + 1, $Col + 1)
    $text = [string]$cell.Text
    if ($text.Length -gt 1 -and $text.Trim('#').Length -eq 0 -and -not $Fitted.ContainsKey($Col)) {
        [void]$Sheet.Columns.Item($Col + 1).AutoFit()
        $Fitted[$Col] = $true
        $text = [string]$cell.Text
    }
    [pscustomobject]@{ Value = [CsvOracle]::ValueText($cell.Value2); Text = $text; Format = [string]$cell.NumberFormat }
}

function Invoke-Import {
    param($App, $Variant, [string]$Mode, $Expected)
    $path = Join-Path $Data $Variant.File
    if ($Mode -eq 'open') { $wb = $App.Workbooks.Open($path, 0, $true) }
    else { $wb = Open-CsvExplicit $App $path $Variant.Format }
    $ws = $wb.Worksheets.Item(1)
    $used = $ws.UsedRange
    $rows = [int]$used.Rows.Count
    $cols = [int]$used.Columns.Count
    $result = @{ Rows = $rows; Cols = $cols; Changed = $null; Details = @(); Formulas = 0 }
    if ($cols -ge 16) {
        $values = $ws.Range($ws.Cells.Item(1, 1), $ws.Cells.Item($rows, $cols)).Value2
        $changed = [CsvOracle]::Changed($values, $Expected, [char]$Variant.Decimal)
        $values = $null
        $result.Changed = $changed
        try { $result.Formulas = [int]$used.SpecialCells(-4123).Count } catch { $result.Formulas = 0 }   # xlCellTypeFormulas
        $kindSeen = @{}
        $fitted = @{}
        foreach ($rc in $changed) {
            $kinds = [CsvOracle]::KindsOf($rc[1], $Expected[$rc[0]][$rc[1]])
            $kind = if ($kinds.Count -eq 0) { 'none' } else { $kinds -join '+' }
            if (-not $kindSeen.ContainsKey($kind)) { $kindSeen[$kind] = 0 }
            if ($kindSeen[$kind] -ge $PerKind) { continue }
            $kindSeen[$kind]++
            $cell = Read-Cell $ws $rc[0] $rc[1] $fitted
            $result.Details += [pscustomobject]@{ Row = $rc[0]; Col = $rc[1]; Kind = $kind; Source = $Expected[$rc[0]][$rc[1]]; Cell = $cell }
        }
    }
    $used = $null; $ws = $null
    $wb.Close($false)
    $result
}

$countRows = @($script:ResultHeader)
$changeLines = @{ open = @('file,row,col,kind,source,excel_value,excel_text,number_format'); explicit = @('file,row,col,kind,source,excel_value,excel_text,number_format') }
$sw = [Diagnostics.Stopwatch]::StartNew()

foreach ($variant in $variants) {
    $expected = [CsvOracle]::Load($tsv, $variant.Comma, $variant.Map1252)
    $totals = [CsvOracle]::TotalPerKind($expected)
    foreach ($mode in 'open', 'explicit') {
        $instance = Start-ExcelInstance
        try { $r = Invoke-Import $instance.App $variant $mode $expected }
        finally { Stop-ExcelInstance $instance }
        $prefix = '{0}/{1}' -f $mode, $variant.File
        $add = { param($name, $n) $script:countRows += Format-ResultRow $date $Machine $os ("$prefix/$name") $n $n $n 'cells' $commitText }
        & $add 'used-rows' $r.Rows
        & $add 'used-columns' $r.Cols
        if ($null -eq $r.Changed) {
            '{0}: Excel used {1} columns, not compared ({2:0} s)' -f $prefix, $r.Cols, $sw.Elapsed.TotalSeconds
            continue
        }
        $perKindCount = @{}
        $none = 0
        foreach ($rc in $r.Changed) {
            $kinds = [CsvOracle]::KindsOf($rc[1], $expected[$rc[0]][$rc[1]])
            if ($kinds.Count -eq 0) { $none++ }
            foreach ($k in $kinds) { $perKindCount[$k] = 1 + [int]$perKindCount[$k] }
        }
        & $add 'changed-total' $r.Changed.Count
        & $add 'changed-none' $none
        foreach ($k in [CsvOracle]::AllKinds) {
            & $add "changed-$k" ([int]$perKindCount[$k])
            & $add "total-$k" $totals[$k]
        }
        & $add 'formula-cells' $r.Formulas
        foreach ($d in $r.Details) {
            $changeLines[$mode] += ('{0},{1},{2},{3},{4},{5},{6},{7}' -f (Quote-Csv $variant.File), $d.Row, $d.Col, (Quote-Csv $d.Kind),
                (Quote-Csv ([CsvOracle]::Escape($d.Source))), (Quote-Csv ([CsvOracle]::Escape($d.Cell.Value))),
                (Quote-Csv ([CsvOracle]::Escape($d.Cell.Text))), (Quote-Csv $d.Cell.Format))
        }
        '{0}: {1} cells changed of {2} ({3:0} s)' -f $prefix, $r.Changed.Count, ($expected.Length * 17), $sw.Elapsed.TotalSeconds
    }
}

Write-LfFile -Path (Join-Path $Out 'excel-csv-import.csv') -Lines $countRows
Write-LfFile -Path (Join-Path $Out 'excel-csv-changes.csv') -Lines $changeLines['open']
Write-LfFile -Path (Join-Path $Out 'excel-csv-changes-explicit.csv') -Lines $changeLines['explicit']
