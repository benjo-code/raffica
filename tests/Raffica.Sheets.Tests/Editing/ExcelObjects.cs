using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using Raffica.Sheets.Model;
using Raffica.Sheets.Tests.Support;
using Raffica.TestSupport;
using Xunit;

namespace Raffica.Sheets.Tests.Editing;

/// <summary>
/// The workbooks and answers of <c>tools/excel-edit-probe.ps1</c> for objects on sheets: makes the file that Excel got, and brings what Excel and Sheets write in different
/// ways into one form.
/// </summary>
internal static partial class ExcelObjects
{
    private const string Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private const string Rel = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";

    // Says of a cell with cm="1" that its formula spills.
    private const string Metadata = $"<metadata xmlns=\"{Main}\" xmlns:xda=\"http://schemas.microsoft.com/office/spreadsheetml/2017/dynamicarray\"><metadataTypes count=\"1\"><metadataType name=\"XLDAPR\" minSupportedVersion=\"120000\" copy=\"1\" pasteAll=\"1\" pasteValues=\"1\" merge=\"1\" splitFirst=\"1\" rowColShift=\"1\" clearFormats=\"1\" clearComments=\"1\" assign=\"1\" coerce=\"1\" cellMeta=\"1\"/></metadataTypes><futureMetadata name=\"XLDAPR\" count=\"1\"><bk><extLst><ext uri=\"{{bdbb8cdc-fa1e-496e-a857-3c3f30c029c3}}\"><xda:dynamicArrayProperties fDynamic=\"1\" fCollapsed=\"0\"/></ext></extLst></bk></futureMetadata><cellMetadata count=\"1\"><bk><rc t=\"1\" v=\"0\"/></bk></cellMetadata></metadata>";

    private static readonly HashSet<string> s_kept = new(StringComparer.Ordinal)
    {
        "sheetViews", "cols", "sheetData", "protectedRanges", "scenarios", "autoFilter", "sortState", "mergeCells", "conditionalFormatting", "dataValidations", "hyperlinks",
        "rowBreaks", "colBreaks", "ignoredErrors",
    };

    // They say nothing of a place, or differ from one program to the next.
    private static readonly HashSet<string> s_leftOut = new(StringComparer.Ordinal)
    {
        "spans", "dyDescent", "uid", "customFormat", "count", "manualBreakCount", "tabSelected", "workbookViewId", "t", "bestFit", "id", "priority", "dxfId", "headerRowCount",
        "collapsed",
    };

    /// <summary>The lines of a file of testdata with the fields between their tabs.</summary>
    public static string[][] Read(string folder, string name) =>
        [.. File.ReadAllLines(Path.Combine(TestData.Root, "testdata", folder, name)).Where(line => line.Length > 0).Select(line => line.Split('\t'))];

    /// <summary>The workbook that the probe gives to Excel: a sheet for each object.</summary>
    public static byte[] Book(string[][] objects)
    {
        var builder = new XlsxBuilder();
        var names = new StringBuilder();
        for (var i = 0; i < objects.Length; i++)
        {
            var line = objects[i];
            var (name, before, rows, after, sheetNames, table) = (line[0], line[1], line[2], line[3], line[4], line[5]);
            foreach (var entry in sheetNames.Split(';', StringSplitOptions.RemoveEmptyEntries))
            {
                var parts = entry.Split('|');
                names.Append(CultureInfo.InvariantCulture, $"<definedName name=\"{parts[0]}\" localSheetId=\"{i}\" hidden=\"{parts[1]}\">{parts[2]}</definedName>");
            }

            builder.Sheet(rows, before, after + (table.Length > 0 ? "<tableParts count=\"1\"><tablePart r:id=\"rId1\"/></tableParts>" : string.Empty), name);
        }

        for (var i = 0; i < objects.Length; i++)
        {
            if (objects[i][5] is { Length: > 0 } table)
            {
                builder.Part($"xl/tables/table{i + 1}.xml", table, "application/vnd.openxmlformats-officedocument.spreadsheetml.table+xml", $"xl/worksheets/sheet{i + 1}.xml", Rel + "/table");
            }
        }

        if (Array.Exists(objects, line => line[2].Contains(" cm=\"1\"", StringComparison.Ordinal)))
        {
            builder.Part("xl/metadata.xml", Metadata, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheetMetadata+xml", "xl/workbook.xml", Rel + "/sheetMetadata");
        }

        var formats = string.Concat(Enumerable.Range(1, 4).Select(i => $"<numFmt numFmtId=\"{200 + i}\" formatCode=\"&quot;s{i}&quot;0\"/>"));
        var xfs = string.Concat(Enumerable.Range(1, 4).Select(i => $"<xf numFmtId=\"{200 + i}\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\" applyNumberFormat=\"1\"/>"));
        const string Plain = "<xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\"";
        return builder
            .Styles($"<styleSheet xmlns=\"{Main}\"><numFmts count=\"4\">{formats}</numFmts><fonts count=\"1\"><font><sz val=\"11\"/><name val=\"Calibri\"/></font></fonts><fills count=\"2\"><fill><patternFill patternType=\"none\"/></fill><fill><patternFill patternType=\"gray125\"/></fill></fills><borders count=\"1\"><border><left/><right/><top/><bottom/><diagonal/></border></borders><cellStyleXfs count=\"1\">{Plain}/></cellStyleXfs><cellXfs count=\"5\">{Plain} xfId=\"0\"/>{xfs}</cellXfs><cellStyles count=\"1\"><cellStyle name=\"Normal\" xfId=\"0\" builtinId=\"0\"/></cellStyles><dxfs count=\"1\"><dxf><font><color rgb=\"FF9C0006\"/></font></dxf></dxfs></styleSheet>")
            .Workbook(after: $"<definedNames>{names}</definedNames>")
            .Build();
    }

    public static Dictionary<string, string> Summaries(SavedPackage saved)
    {
        var (book, answers) = (saved.Load("xl/workbook.xml"), new Dictionary<string, string>(StringComparer.Ordinal));
        var sheets = book.GetElementsByTagName("sheet", Main);
        for (var i = 0; i < sheets.Count; i++)
        {
            var root = saved.Load($"xl/worksheets/sheet{i + 1}.xml").DocumentElement!;
            var items = root.ChildNodes.OfType<XmlElement>().Where(child => s_kept.Contains(child.LocalName)).Select(Summary).ToList();
            var table = $"xl/tables/table{i + 1}.xml";
            if (root.GetElementsByTagName("tablePart", Main).Count > 0)
            {
                items.Add(Summary(saved.Load(table).DocumentElement!));
            }

            items.AddRange(book.GetElementsByTagName("definedName", Main).OfType<XmlElement>().Where(name => name.GetAttribute("localSheetId") == i.ToString(CultureInfo.InvariantCulture))
                .Select(name => name.GetAttribute("name") + "=" + name.InnerText));
            answers.Add(((XmlElement)sheets[i]!).GetAttribute("name"), string.Join(' ', items));
        }

        return answers;
    }

    private static string Summary(XmlElement element)
    {
        var attributes = new List<string>();
        foreach (XmlAttribute attribute in element.Attributes)
        {
            var (name, value) = (attribute.LocalName, attribute.Value);
            if (attribute.Prefix == "xmlns" || attribute.Name == "xmlns" || (s_leftOut.Contains(name) && !(element.LocalName == "brk" && name == "id")))
            {
                continue;
            }

            if (name is "s" or "style")
            {
                if (value == "0")
                {
                    continue;
                }

                value = "s" + value;
            }

            if (name is "ht" or "width")
            {
                value = Math.Round(double.Parse(value, CultureInfo.InvariantCulture)).ToString(CultureInfo.InvariantCulture);
            }

            attributes.Add(name + "=" + value);
        }

        attributes.Sort(StringComparer.Ordinal);
        var children = element.ChildNodes.OfType<XmlNode>().Select(child => child is XmlElement inner ? Summary(inner) : child.Value).ToList();
        return element.LocalName + (attributes.Count > 0 ? $"({string.Join(',', attributes)})" : string.Empty) + (children.Count > 0 ? $"{{{string.Join(' ', children)}}}" : string.Empty);
    }

    /// <summary>
    /// A summary without what no one can see: an empty cell that looks as its row or column does (Excel stores one for each cell of a merge), a row that says nothing,
    /// and the order of names and of the ranges of a list. Excel keeps a text among the shared strings, Sheets in the cell.
    /// </summary>
    public static string AsShown(string summary)
    {
        var columns = new Dictionary<int, string>();
        foreach (Match column in ColumnPattern().Matches(summary))
        {
            var said = column.Groups[1].Value.Split(',').Select(pair => pair.Split('=')).ToDictionary(pair => pair[0], pair => pair[1]);
            for (var i = int.Parse(said["min"], CultureInfo.InvariantCulture); said.ContainsKey("style") && i <= int.Parse(said["max"], CultureInfo.InvariantCulture); i++)
            {
                columns[i] = said["style"];
            }
        }

        var row = string.Empty;
        summary = CellPattern().Replace(summary, match =>
        {
            if (match.Groups["row"].Success)
            {
                row = StylePattern().Match(match.Value).Groups[1].Value;
                return match.Value;
            }

            Assert.True(CellRef.TryParse(match.Groups["at"].Value, out var at));
            var look = row.Length > 0 ? row : columns.GetValueOrDefault(at.Col, string.Empty);
            return match.Groups["style"].Value == look ? string.Empty : match.Value;
        });
        summary = InlinePattern().Replace(summary.Replace("sheetViews{sheetView}", string.Empty, StringComparison.Ordinal), "v{$1}");
        summary = SaidPattern().Replace(summary, string.Empty);
        summary = ListPattern().Replace(summary, match => "sqref=" + Rectangles(match.Groups[1].Value));
        summary = OwnFormulas(summary);
        for (var last = string.Empty; last != summary;)
        {
            last = summary;
            summary = EmptyPattern().Replace(summary, string.Empty);
        }

        summary = SpacePattern().Replace(summary, " ");
        summary = summary.Replace("{ ", "{", StringComparison.Ordinal).Replace(" }", "}", StringComparison.Ordinal).Trim();
        return string.Join(' ', Items(summary).Select(item =>
            item.StartsWith("cols{", StringComparison.Ordinal) ? Columns(item)
            : item.StartsWith("dataValidations{", StringComparison.Ordinal) ? $"dataValidations{{{string.Join(' ', Items(item[16..^1]).Order(StringComparer.Ordinal))}}}"
            : item.StartsWith("mergeCells{", StringComparison.Ordinal) ? $"mergeCells{{{string.Join(' ', Items(item[11..^1]).Order(StringComparer.Ordinal))}}}"
            : item.StartsWith("hyperlinks{", StringComparison.Ordinal) ? Links(item)
            : item).Where(item => item.Length > 0).OrderBy(item => item.StartsWith("conditionalFormatting", StringComparison.Ordinal) || NamePattern().IsMatch(item) ? item : string.Empty, StringComparer.Ordinal));
    }

    /// <summary>The parts of a summary beside each other.</summary>
    private static List<string> Items(string text)
    {
        var (items, depth, from) = (new List<string>(), 0, 0);
        for (var i = 0; i < text.Length; i++)
        {
            depth += text[i] is '(' or '{' ? 1 : text[i] is ')' or '}' ? -1 : 0;
            if (depth == 0 && text[i] == ' ')
            {
                items.Add(text[from..i]);
                from = i + 1;
            }
        }

        items.Add(text[from..]);
        return items;
    }

    /// <summary>
    /// The columns, those beside each other with the same as one, and none that says nothing. The width of one without a width of its own is that of the program.
    /// </summary>
    private static string Columns(string cols)
    {
        var columns = new List<(int Min, int Max, string Has)>();
        foreach (Match column in ColumnPattern().Matches(cols))
        {
            var pairs = column.Groups[1].Value.Split(',');
            var has = string.Join(',', pairs.Where(pair => !pair.StartsWith('m') && (pairs.Contains("customWidth=1") || !pair.StartsWith("width", StringComparison.Ordinal))));
            var (min, max) = (Line("min="), Line("max="));
            if (columns.Count > 0 && columns[^1] is var last && last.Max == min - 1 && last.Has == has)
            {
                columns[^1] = last with { Max = max };
            }
            else
            {
                columns.Add((min, max, has));
            }

            int Line(string name) => int.Parse(pairs.Single(pair => pair.StartsWith(name, StringComparison.Ordinal))[4..], CultureInfo.InvariantCulture);
        }

        return string.Join(' ', columns.Where(column => column.Has.Length > 0).Select(column => $"col({column.Min}:{column.Max},{column.Has})"));
    }

    /// <summary>The links, those that lead to the same place as one.</summary>
    private static string Links(string links) => string.Join(' ', LinkPattern().Matches(links)
        .Select(link => link.Groups[1].Value.Split(',')).GroupBy(said => string.Join(',', said.Where(pair => !pair.StartsWith("ref=", StringComparison.Ordinal))))
        .Select(group => $"hyperlink({group.Key},ref={Rectangles(string.Join(' ', group.Select(said => said.Single(pair => pair.StartsWith("ref=", StringComparison.Ordinal))[4..])))})")
        .Order(StringComparer.Ordinal));

    /// <summary>The same cells as rectangles, always cut in the same way.</summary>
    public static string Rectangles(string list)
    {
        var ranges = list.Split(' ').Select(EditBook.Range).ToList();
        int[] rows = [.. ranges.SelectMany(range => new[] { range.First.Row, range.Last.Row + 1 }).Distinct().Order()];
        int[] columns = [.. ranges.SelectMany(range => new[] { range.First.Col, range.Last.Col + 1 }).Distinct().Order()];
        var cut = from row in rows.Zip(rows.Skip(1))
                  from col in columns.Zip(columns.Skip(1))
                  let first = new CellRef(row.First, col.First)
                  where ranges.Exists(range => range.Contains(first))
                  select new CellRange(first, new CellRef(row.Second - 1, col.Second - 1));
        var joined = new List<CellRange>();
        foreach (var piece in cut.OrderBy(piece => piece.First.Row).ThenBy(piece => piece.First.Col))
        {
            if (joined.Count > 0 && joined[^1] is var last && last.First.Row == piece.First.Row && last.Last.Col == piece.First.Col - 1)
            {
                joined[^1] = last with { Last = piece.Last };
            }
            else
            {
                joined.Add(piece);
            }
        }

        for (var i = joined.Count - 1; i >= 0; i--)
        {
            var piece = joined[i];
            var above = joined.FindIndex(range => range.First.Col == piece.First.Col && range.Last.Col == piece.Last.Col && range.Last.Row == piece.First.Row - 1);
            if (above >= 0)
            {
                joined[above] = joined[above] with { Last = piece.Last };
                joined.RemoveAt(i);
            }
        }

        return string.Join(' ', joined);
    }

    /// <summary>Gives each cell of a shared formula its own text: which cells share one is another matter.</summary>
    private static string OwnFormulas(string summary)
    {
        var shared = new Dictionary<string, (CellRef At, string Text)>();
        return SharedPattern().Replace(summary, match =>
        {
            Assert.True(CellRef.TryParse(match.Groups["at"].Value, out var at));
            if (match.Groups["text"].Success)
            {
                shared[match.Groups["group"].Value] = (at, match.Groups["text"].Value);
            }

            var (from, text) = shared[match.Groups["group"].Value];
            return $"{match.Groups["cell"].Value}{{f{{{FormulaShift.Shift(text, at.Row - from.Row, at.Col - from.Col)}}}";
        });
    }

    [GeneratedRegex(@"(?<cell>\bc\(r=(?<at>[A-Z]+[0-9]+)[^)]*\))\{f\((ref=[^,)]*,)?si=(?<group>[0-9]+)\)(\{(?<text>[^}]*)\})?")]
    private static partial Regex SharedPattern();

    [GeneratedRegex(@"\bcol\(([^)]*)\)")]
    private static partial Regex ColumnPattern();

    [GeneratedRegex(@"(?<row>\brow\([^)]*\))|\bc\(r=(?<at>[A-Z]+[0-9]+)(,s=(?<style>s[0-9]))?\)(?!\{)")]
    private static partial Regex CellPattern();

    [GeneratedRegex(@"\bs=(s[0-9])")]
    private static partial Regex StylePattern();

    [GeneratedRegex(@"is\{t\{([^{}]*)\}\}")]
    private static partial Regex InlinePattern();

    [GeneratedRegex(@"(Ignorable=[^,)]*,|\bcollapsed=1,|display=[^,)]*,|,show[A-Za-z]+=0|\bshow[A-Za-z]+=0,)")]
    private static partial Regex SaidPattern();

    [GeneratedRegex(@"\bhyperlink\(([^)]*)\)")]
    private static partial Regex LinkPattern();

    [GeneratedRegex(@"\bsqref=([^,)]*)")]
    private static partial Regex ListPattern();

    [GeneratedRegex(@"^[A-Za-z_.]+=")]
    private static partial Regex NamePattern();

    [GeneratedRegex(@"\{ *\}|\brow\(r=[0-9]+\)(?!\{)|\bsheetData(?!\{)")]
    private static partial Regex EmptyPattern();

    [GeneratedRegex(" {2,}")]
    private static partial Regex SpacePattern();
}
