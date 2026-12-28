using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using Raffica.Sheets.Editing;
using Raffica.Sheets.Model;
using Raffica.Sheets.Tests.Support;
using Raffica.Sheets.Xlsx;
using Raffica.TestSupport;
using Xunit;

namespace Raffica.Sheets.Tests.Editing;

/// <summary>
/// Every shift of testdata/sheets-structure on every object there, saved and held against what Excel made of the same file. What Excel's file and ours write in another
/// way is brought together first, and each place where Sheets does something else than Excel is named here.
/// </summary>
public sealed partial class ExcelStructureTests
{
    private const string Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private const string Rel = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";

    private static readonly string s_folder = Path.Combine(TestData.Root, "testdata", "sheets-structure");
    private static readonly string[][] s_objects = Read("objects.tsv");
    private static readonly ILookup<string, string[]> s_answers = Read("excel.tsv").ToLookup(line => line[0] + " " + line[1]);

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

    /// <summary>Where Sheets does something else, on purpose: the objects, the shifts (none for all), and what Sheets does.</summary>
    private static readonly (string[] Objects, string[] Shifts, string Answer)[] s_others =
    [
        // Excel asks the user and then takes the merged cells apart. Sheets changes nothing.
        (["mergeblock", "mergerow", "mergecol", "mergetwo", "bottommerge"], [], "refused SplitsMerge"),

        // Excel shows every row of a filtered sheet first, or takes the filter away.
        (["filter"], [], "refused CannotMove"),

        // Excel moves the cells of a part of the rows of a table past its edge, so that the columns do not belong together any more.
        (["table", "tabletotals"], ["DeleteCellsLeft D6:D7"], "refused SplitsTable"),

        // Excel wants whole rows or columns here. Every cell of the table can follow.
        (["table", "tabletotals"], ["DeleteCellsLeft B4:C10", "InsertCellsDown B6:F7", "InsertCellsDown C5:E5"], "sheetData"),

        // Excel scrolls its window past a first column that is hidden.
        (["formats"], ["DeleteColumns A1:C1"], "col(1:1,hidden=1) col(2:2,style=s4)"),

        // Excel leaves a whole column its rule also in cells that come from other columns, but only when all the columns of the rule are among the deleted ones.
        (["rulescolumn", "validationcolumn"], ["DeleteCellsLeft C5:E9", "DeleteCellsLeft D6:D7"], "D1048576"),

        // Excel fills the new cells of a column before its formula has followed the shift. Sheets gives them the formula that the others have then.
        (["table"], ["InsertRows A6:A7"], "table!$C$8+1"),
        (["table"], ["DeleteRows A6:A7"], "table!#REF!+1"),

        // Sheets does not calculate references to the columns of a table yet and keeps the old result. The save says so to the next program.
        (["tabletotals"], ["DeleteRows A6:A7"], "SUBTOTAL(109,Table_2[h3])} v{216}"),
    ];

    public static TheoryData<string, string> Shifts() => [.. Read("shifts.tsv").Select(line => (line[0], line[1]))];

    [Theory]
    [MemberData(nameof(Shifts))]
    public async Task AShiftGivesWhatExcelMakesOfIt(string kind, string area)
    {
        using var file = XlsxFile.Open(Book());
        file.ReadAll(TestContext.Current.CancellationToken);
        var book = new EditBook(file.Workbook);
        var refusals = new Dictionary<string, EditRefusal>(StringComparer.Ordinal);
        foreach (var sheet in file.Workbook.Sheets.Where(_ => kind != "None"))
        {
            var shift = Enum.Parse<ShiftKind>(kind);
            var outcome = kind.StartsWith("Insert", StringComparison.Ordinal) ? book.Editor.Insert(sheet.Index, EditBook.Range(area), shift) : book.Editor.Delete(sheet.Index, EditBook.Range(area), shift);
            refusals.Add(sheet.Name, outcome.Refusal);
        }

        book.Run();
        var saved = await SavedPackage.SaveAsync(file, new XlsxSaveOptions { RewriteAll = true });
        EditBook.KeepForExcel($"structure-{kind}-{area}", saved.Bytes);
        var (ours, problems) = (Summaries(saved), new List<string>());
        foreach (var answer in s_answers[kind + " " + area])
        {
            var (name, expected) = (answer[2], answer[3]);
            if (expected == "same")
            {
                expected = s_answers["None A1"].Single(line => line[2] == name)[3];
            }

            var refusal = refusals.GetValueOrDefault(name);
            expected = AsShown(expected);
            var actual = refusal is EditRefusal.None ? AsShown(ours[name]) : "refused " + refusal;
            var isOther = Array.Exists(s_others, other => other.Objects.Contains(name) && (other.Shifts.Length == 0 || other.Shifts.Contains(kind + " " + area)) && actual.Contains(other.Answer, StringComparison.Ordinal));
            if ((expected == "refused" ? refusal == EditRefusal.None : actual != expected) && !isOther)
            {
                problems.Add($"{name}\n  Excel  {expected}\n  Sheets {actual}");
            }
        }

        Assert.True(problems.Count == 0, string.Join('\n', problems));
    }

    /// <summary>
    /// A summary without what no one can see: an empty cell that looks as its row or column does (Excel stores one for each cell of a merge), a row that says nothing,
    /// and the order of the ranges of a list. Excel keeps a text among the shared strings, Sheets in the cell.
    /// </summary>
    private static string AsShown(string summary)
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
            : item).Where(item => item.Length > 0).OrderBy(item => item.StartsWith("conditionalFormatting", StringComparison.Ordinal) ? item : string.Empty, StringComparer.Ordinal));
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

    /// <summary>The same cells as rectangles, always cut in the same way.</summary>
    private static string Rectangles(string list)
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

    [GeneratedRegex(@"\bsqref=([^,)]*)")]
    private static partial Regex ListPattern();

    [GeneratedRegex(@"\{ *\}|\brow\(r=[0-9]+\)(?!\{)|\bsheetData(?!\{)")]
    private static partial Regex EmptyPattern();

    [GeneratedRegex(" {2,}")]
    private static partial Regex SpacePattern();

    private static string[][] Read(string name) =>
        [.. File.ReadAllLines(Path.Combine(s_folder, name)).Where(line => line.Length > 0).Select(line => line.Split('\t'))];

    /// <summary>The workbook that the probe gives to Excel: a sheet for each object.</summary>
    private static byte[] Book()
    {
        var builder = new XlsxBuilder();
        var names = new StringBuilder();
        for (var i = 0; i < s_objects.Length; i++)
        {
            var line = s_objects[i];
            var (name, before, rows, after, sheetNames, table) = (line[0], line[1], line[2], line[3], line[4], line[5]);
            foreach (var entry in sheetNames.Split(';', StringSplitOptions.RemoveEmptyEntries))
            {
                var parts = entry.Split('|');
                names.Append(CultureInfo.InvariantCulture, $"<definedName name=\"{parts[0]}\" localSheetId=\"{i}\" hidden=\"{parts[1]}\">{parts[2]}</definedName>");
            }

            builder.Sheet(rows, before, after + (table.Length > 0 ? "<tableParts count=\"1\"><tablePart r:id=\"rId1\"/></tableParts>" : string.Empty), name);
        }

        for (var i = 0; i < s_objects.Length; i++)
        {
            if (s_objects[i][5] is { Length: > 0 } table)
            {
                builder.Part($"xl/tables/table{i + 1}.xml", table, "application/vnd.openxmlformats-officedocument.spreadsheetml.table+xml", $"xl/worksheets/sheet{i + 1}.xml", Rel + "/table");
            }
        }

        var formats = string.Concat(Enumerable.Range(1, 4).Select(i => $"<numFmt numFmtId=\"{200 + i}\" formatCode=\"&quot;s{i}&quot;0\"/>"));
        var xfs = string.Concat(Enumerable.Range(1, 4).Select(i => $"<xf numFmtId=\"{200 + i}\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\" applyNumberFormat=\"1\"/>"));
        const string Plain = "<xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\"";
        return builder
            .Styles($"<styleSheet xmlns=\"{Main}\"><numFmts count=\"4\">{formats}</numFmts><fonts count=\"1\"><font><sz val=\"11\"/><name val=\"Calibri\"/></font></fonts><fills count=\"2\"><fill><patternFill patternType=\"none\"/></fill><fill><patternFill patternType=\"gray125\"/></fill></fills><borders count=\"1\"><border><left/><right/><top/><bottom/><diagonal/></border></borders><cellStyleXfs count=\"1\">{Plain}/></cellStyleXfs><cellXfs count=\"5\">{Plain} xfId=\"0\"/>{xfs}</cellXfs><cellStyles count=\"1\"><cellStyle name=\"Normal\" xfId=\"0\" builtinId=\"0\"/></cellStyles><dxfs count=\"1\"><dxf><font><color rgb=\"FF9C0006\"/></font></dxf></dxfs></styleSheet>")
            .Workbook(after: $"<definedNames>{names}</definedNames>")
            .Build();
    }

    private static Dictionary<string, string> Summaries(SavedPackage saved)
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
}
