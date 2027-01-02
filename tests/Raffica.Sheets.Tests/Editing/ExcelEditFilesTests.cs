using System.Globalization;
using Raffica.Sheets.Editing;
using Raffica.Sheets.Engine.Calculation;
using Raffica.Sheets.Engine.Formulas;
using Raffica.Sheets.Model;
using Raffica.Sheets.Tests.Support;
using Raffica.Sheets.Xlsx;
using Xunit;

namespace Raffica.Sheets.Tests.Editing;

/// <summary>
/// Edits of made-up workbooks, for a comparison with what Excel makes of the same edits. With the environment variable RAFFICA_EXCEL_CHECK_DIR the test writes each
/// workbook as it is before the edits and beside it, as a list, the edits with the order of the sheets and all formulas, values and merged ranges after each of them;
/// <c>pwsh tools/excel-edit-probe.ps1 -Compare -Files &lt;folder&gt;</c> then does the edits in Excel and compares. Docs/sheets-excel-check.md, "Editing (5.3b)" and "Managing sheets (5.3.4)".
/// </summary>
public sealed class ExcelEditFilesTests
{
    private const int Edits = 30;

    // Those of Excel's own names in the script.
    private static readonly string[] s_direct =
    [
        "Enter", "Enter", "Enter", "Enter", "Clear", "InsertRows", "InsertColumns", "InsertCellsDown", "InsertCellsRight", "DeleteRows", "DeleteColumns", "DeleteCellsUp",
        "DeleteCellsLeft", "HideRows", "ShowRows", "HideColumns", "FillDown", "FillRight", "Fill", "Copy", "Copy", "Move", "Move", "MoveToOther", "RenameHeader",
    ];

    // Excel does these through the clipboard only, which belongs to the user, so they have workbooks of their own.
    private static readonly string[] s_clipboard = ["Values", "Formulas", "Transposed", "PasteText"];

    // Workbooks of their own too, so that the others stay those of before.
    private static readonly string[] s_sheets = ["AddSheet", "RenameSheet", "DeleteSheet", "MoveSheet"];

    private static readonly string[] s_typed = ["12", "-3", "0.5", "abc", "Item 9", "TRUE", "7"];

    // Excel reads what is pasted in the language of the system: a German one takes "0.5" for no number and "TRUE" for a text.
    private static readonly string[] s_pasted = ["12", "-3", "abc", "Item 9", "7"];

    // Some of these need quotes in a formula, among them one that looks like a cell.
    private static readonly string[] s_names = ["New ", "It's ", "Q", "", "Straße ", "Plan_", "a.b"];

    [Fact]
    public void TheSameEditsForExcel()
    {
        var folder = Environment.GetEnvironmentVariable("RAFFICA_EXCEL_CHECK_DIR");

        // The files are for the Excel of this machine, which writes a number into a text in the language of the system: 0.5&"" is "0,5" in a German one.
        var culture = folder is { Length: > 0 } ? CultureInfo.CurrentCulture : CultureInfo.InvariantCulture;
        var made = new List<string>();
        var refused = new List<string>();
        for (var number = 1; number <= 36; number++)
        {
            var (isClipboard, isSheets) = (number is > 18 and <= 24, number > 24);
            using var file = XlsxFile.Open(Workbook(new Random(number), isSheets).AsMemory());
            file.ReadAll(TestContext.Current.CancellationToken);
            var book = new EditBook(file.Workbook, culture: culture);
            book.Calculator.MarkAll();
            book.Run();
            var name = $"edit-{number:00}{(isClipboard ? "-clipboard" : isSheets ? "-sheets" : string.Empty)}";
            Save(file, folder, name);

            var random = new Random(1000 + number);
            var lines = new List<string>();
            Write(book, lines);
            for (var done = 0; done < Edits;)
            {
                var kind = One(random, isClipboard && random.Next(2) == 0 ? s_clipboard : isSheets && random.Next(2) == 0 ? s_sheets : s_direct);
                if ((s_sheets.Contains(kind) ? NextOfSheets(book, kind, random) : Next(book, kind, random, isSheets)) is not { } edit)
                {
                    continue;
                }

                var outcome = edit.Make(book.Editor);
                if (!outcome.IsDone)
                {
                    refused.Add(kind + " " + outcome.Refusal);
                    continue;
                }

                book.Run();
                made.Add(kind);
                lines.Add(edit.Line);
                Write(book, lines);
                done++;
            }

            Assert.Equal(0, book.Editor.Failures);
            if (folder is { Length: > 0 })
            {
                File.WriteAllText(Path.Combine(folder, name + ".tsv"), string.Concat(lines.Select(line => line + "\n")));
                Save(file, folder, name + "-after");
            }
        }

        TestContext.Current.TestOutputHelper?.WriteLine("made: " + string.Join(", ", made.CountBy(each => each).OrderBy(each => each.Key, StringComparer.Ordinal).Select(each => $"{each.Key} {each.Value}")));
        TestContext.Current.TestOutputHelper?.WriteLine("refused: " + string.Join(", ", refused.CountBy(each => each).OrderBy(each => each.Key, StringComparer.Ordinal).Select(each => $"{each.Key} {each.Value}")));

        // What Sheets refuses is not in the lists. It is little, and testdata/sheets-copies and testdata/sheets-structure say what Excel does there.
        Assert.True(refused.Count < made.Count / 5, "Most edits were refused.");
        Assert.All(s_direct.Concat(s_clipboard).Concat(s_sheets).Distinct(), kind => Assert.True(made.Count(each => each == kind) >= 5, kind + " was hardly made."));
    }

    private static void Save(XlsxFile file, string? folder, string name)
    {
        if (folder is { Length: > 0 })
        {
            // No calculation has changed anything but values, which Excel calculates anew.
            file.SaveAsync(Path.Combine(folder, name + ".xlsx"), new XlsxSaveOptions(CachedValues: CachedValues.NotCurrent)).GetAwaiter().GetResult();
        }
    }

    /// <summary>
    /// The sheets in their order: "order, sheets", with "/" between them, "*" before the active one and hidden ones in parentheses.
    /// Then every cell that has a value or a formula: "cell, sheet, row, column, kind, value, formula", all from 1. The kind is "?" for a formula that Sheets does not calculate
    /// and for one that reads a circle, itself or through others: Excel leaves such a cell with the value it had before, even when it calculates everything anew.
    /// Then the merged ranges, and "end".
    /// </summary>
    private static void Write(EditBook book, List<string> lines)
    {
        lines.Add("order\t" + string.Join('/', book.Workbook.Sheets.Select(sheet =>
            (sheet.Id == book.Workbook.ActiveSheet ? "*" : string.Empty) + (sheet.Visibility == SheetVisibility.Visible ? sheet.Name : $"({sheet.Name})"))));
        var unknown = ReadersOfCircles(book);
        foreach (var sheet in book.Workbook.Sheets)
        {
            foreach (var at in sheet.Cells.CellsInRowOrder())
            {
                var (value, formula) = (sheet.Cells.Get(at.Row, at.Col), sheet.FormulaText(at));
                if (value.Kind == CellKind.Empty && formula is null)
                {
                    continue;
                }

                var (kind, text) = value.Kind switch
                {
                    _ when book.Calculator.StateOf(sheet.Id, at) != CellState.Current || unknown.Contains((sheet.Id, at)) => ("?", string.Empty),
                    CellKind.Number => ("n", value.Number.ToString("R", CultureInfo.InvariantCulture)),
                    CellKind.Text => ("t", value.Text!),
                    CellKind.Bool => ("b", value.Number != 0 ? "TRUE" : "FALSE"),
                    CellKind.Error => ("e", ErrorText(value.Error)),
                    _ => ("x", string.Empty),
                };
                Assert.DoesNotContain('\t', text);
                lines.Add(string.Create(CultureInfo.InvariantCulture, $"cell\t{sheet.Index + 1}\t{at.Row + 1}\t{at.Col + 1}\t{kind}\t{text}\t{formula}"));
            }

            lines.AddRange(sheet.Merges.Select(merge => string.Create(CultureInfo.InvariantCulture, $"merge\t{sheet.Index + 1}\t{merge}")));
        }

        lines.Add("end");
    }

    private static HashSet<(SheetId Sheet, CellRef At)> ReadersOfCircles(EditBook book)
    {
        var (graph, trees) = (new FormulaGraph(), new TreeCache(book.Workbook));
        var circles = new Stack<(SheetId Sheet, CellRef At)>();
        foreach (var sheet in book.Workbook.Sheets)
        {
            foreach (var at in sheet.FormulaCells(new CellRange(default, new CellRef(CellRef.MaxRows - 1, CellRef.MaxColumns - 1))))
            {
                graph.Add(new FormulaCells(sheet.Id, at.Col, at.Row, at.Row), trees.OfFormula(sheet.Id, sheet.Cells.Formula(at.Row, at.Col)));
                if (book.Calculator.StateOf(sheet.Id, at) == CellState.Cycle)
                {
                    circles.Push((sheet.Id, at));
                }
            }
        }

        var readers = new HashSet<(SheetId Sheet, CellRef At)>();
        while (circles.TryPop(out var cell))
        {
            var found = new List<FormulaCells>();
            graph.Dependents(cell.Sheet, new CellRange(cell.At, cell.At), found);
            foreach (var run in found)
            {
                for (var row = run.FirstRow; row <= run.LastRow; row++)
                {
                    if (readers.Add((run.Sheet, new CellRef(row, run.Col))))
                    {
                        circles.Push((run.Sheet, new CellRef(row, run.Col)));
                    }
                }
            }
        }

        return readers;
    }

    /// <summary>
    /// An edit with its line: "edit, kind, sheet, cells, other sheet, target, text"; null when there is nothing to show again, or when a part of merged cells would get a
    /// content, which nobody can select in Excel. There are no filters, no formulas that fill several cells and no edits beside the table: testdata/sheets-copies and
    /// testdata/sheets-structure ask Excel about these.
    /// </summary>
    /// <param name="book">The workbook.</param>
    /// <param name="kind">What is done.</param>
    /// <param name="random">What chooses.</param>
    /// <param name="isSheets">Whether the sheets change too. Then every visible sheet without a table gets edits, else the first two.</param>
    private static (string Line, Func<WorkbookEditor, EditOutcome> Make)? Next(EditBook book, string kind, Random random, bool isSheets)
    {
        var sheets = book.Workbook.Sheets;
        int[] edited = isSheets ? [.. sheets.Where(each => each.Tables.Count == 0 && each.Visibility == SheetVisibility.Visible).Select(each => each.Index)] : [0, 1];
        if (edited.Length < 2)
        {
            return null;
        }

        var sheet = isSheets ? One(random, edited) : random.Next(4) == 0 ? 1 : 0;
        var (area, to) = (Area(random), new CellRef(random.Next(22), random.Next(12)));
        var line = new CellRange(area.First, new CellRef(area.First.Row + random.Next(2), area.First.Col + random.Next(2)));
        if (kind is "Enter" or "Clear"
            && book.Workbook.Sheets[sheet].Merges.Any(merge => merge.Overlaps(area) && !(area.Contains(merge.First) && (kind == "Enter" ? merge.First == area.First : area.Contains(merge.Last)))))
        {
            return null;
        }

        if (kind == "ShowRows")
        {
            var hidden = book.Workbook.Sheets[sheet].RowInfos.Where(row => row.Value.Hidden).Select(row => row.Key).Order().ToList();
            if (hidden.Count == 0)
            {
                return null;
            }

            line = line with { First = line.First with { Row = hidden[0] }, Last = line.Last with { Row = hidden[0] + 1 } };
        }

        switch (kind)
        {
            case "Enter":
                var typed = random.Next(2) == 0 ? One(random, s_typed) : "=" + Formula(random, Prefix(sheets[Another(Enumerable.Range(0, sheets.Count))]), Prefix(sheets.FirstOrDefault(each => each.Tables.Count > 0) ?? sheets[sheet]));
                return (Line(area.First.ToString(), 0, string.Empty, typed), editor => editor.Enter(Id(sheet), area.First, typed, CultureInfo.InvariantCulture));
            case "RenameHeader":
                var (header, name) = (new CellRef(0, random.Next(3)), "Column " + random.Next(100).ToString(CultureInfo.InvariantCulture));
                sheet = sheets.ToList().FindIndex(each => each.Tables.Count > 0);
                return sheet < 0 ? null : (Line(header.ToString(), 0, string.Empty, name), editor => editor.Enter(Id(sheet), header, name, CultureInfo.InvariantCulture));
            case "Clear":
                return (Line($"{area}", 0, string.Empty, string.Empty), editor => editor.Clear(Id(sheet), area, ClearWhat.Contents));
            case "HideRows" or "ShowRows":
                return (Line($"{line}", 0, string.Empty, string.Empty), editor => editor.SetHidden(Id(sheet), line.First.Row, line.Rows, rows: true, kind == "HideRows"));
            case "HideColumns":
                return (Line($"{line}", 0, string.Empty, string.Empty), editor => editor.SetHidden(Id(sheet), line.First.Col, line.Columns, rows: false, hidden: true));
            case "FillDown":
                return (Line($"{area}", 0, string.Empty, string.Empty), editor => editor.FillDown(Id(sheet), area));
            case "FillRight":
                return (Line($"{area}", 0, string.Empty, string.Empty), editor => editor.FillRight(Id(sheet), area));
            case "Fill":
                var target = random.Next(2) == 0 ? line with { Last = line.Last with { Row = line.Last.Row + 3 } } : line with { Last = line.Last with { Col = line.Last.Col + 3 } };
                return (Line($"{line}", sheet, $"{target}", string.Empty), editor => editor.Fill(Id(sheet), line, target, CultureInfo.InvariantCulture));
            case "Move" or "MoveToOther":
                var other = kind == "Move" ? sheet : Another(edited);
                return (Line($"{area}", other, to.ToString(), string.Empty), editor => editor.Move(Id(sheet), area, Id(other), to));
            case "Copy" or "Values" or "Formulas" or "Transposed":
                var (onto, what) = (One(random, edited), kind == "Copy" ? PasteWhat.All : Enum.Parse<PasteWhat>(kind));

                // Its automation wants the whole of merged cells for the first of them.
                var place = book.Workbook.Sheets[onto].Merges.Where(merge => merge.Contains(to)).Select(merge => merge.ToString()).FirstOrDefault(to.ToString());
                return (Line($"{area}", onto, place, string.Empty), editor => editor.Copy(Id(sheet), area, Id(onto), new CellRange(to, to), what));
            case "PasteText":
                var text = string.Join("|", Enumerable.Range(0, 2).Select(_ => string.Join(";", Enumerable.Range(0, 2).Select(_ => One(random, s_pasted)))));
                return (Line(to.ToString(), 0, string.Empty, text), editor => editor.PasteText(Id(sheet), to, text.Replace('|', '\n').Replace(';', '\t'), CultureInfo.InvariantCulture));
            default:
                var shift = Enum.Parse<ShiftKind>(kind);
                return (Line($"{line}", 0, string.Empty, string.Empty), editor => kind.StartsWith("Insert", StringComparison.Ordinal) ? editor.Insert(Id(sheet), line, shift) : editor.Delete(Id(sheet), line, shift));
        }

        SheetId Id(int at) => sheets[at].Id;

        int Another(IEnumerable<int> of) => isSheets ? One(random, [.. of.Where(each => each != sheet)]) : 1 - sheet;

        string Line(string cells, int other, string target, string text) => string.Create(CultureInfo.InvariantCulture, $"edit\t{kind}\t{sheet + 1}\t{cells}\t{other + 1}\t{target}\t{text}");
    }

    /// <summary>A change of the sheets with its line, whose first number is the place of the sheet, for a new one the place it gets. "Other sheet" is the place a moved one goes to.</summary>
    private static (string Line, Func<WorkbookEditor, EditOutcome> Make)? NextOfSheets(EditBook book, string kind, Random random)
    {
        var (count, number) = (book.Workbook.Sheets.Count, random.Next(1_000));
        var (sheet, to, name) = (random.Next(count), random.Next(count), string.Create(CultureInfo.InvariantCulture, $"{One(random, s_names)}{number}"));
        switch (kind)
        {
            case "AddSheet":
                sheet = random.Next(count + 1);
                return (Line(0, name), editor => editor.AddSheet(sheet, name));
            case "RenameSheet":
                return (Line(0, name), editor => editor.RenameSheet(Id(sheet), name));
            case "DeleteSheet":
                // Some have to be left for the other edits.
                return count < 5 ? null : (Line(0, string.Empty), editor => editor.DeleteSheet(Id(sheet)));
            default:
                return (Line(to + 1, string.Empty), editor => editor.MoveSheet(Id(sheet), to));
        }

        SheetId Id(int at) => book.Workbook.Sheets[at].Id;

        string Line(int other, string text) => string.Create(CultureInfo.InvariantCulture, $"edit\t{kind}\t{sheet + 1}\t\t{other}\t\t{text}");
    }

    private static string Prefix(Worksheet sheet) => SheetPrefix.Of(sheet.Name) ?? throw new InvalidOperationException("No formula can name the sheet.");

    private static string ErrorText(CellError error) => error switch
    {
        CellError.Null => "#NULL!",
        CellError.Div0 => "#DIV/0!",
        CellError.Value => "#VALUE!",
        CellError.Ref => "#REF!",
        CellError.Name => "#NAME?",
        CellError.Num => "#NUM!",
        CellError.NA => "#N/A",
        _ => throw new ArgumentOutOfRangeException(nameof(error)),
    };

    private static T One<T>(Random random, T[] of) => of[random.Next(of.Length)];

    private static CellRange Area(Random random)
    {
        var first = new CellRef(random.Next(20), random.Next(10));
        return new CellRange(first, new CellRef(first.Row + random.Next(4), first.Col + random.Next(3)));
    }

    // Written as Excel writes them, so that the texts can be compared.
    private static string Formula(Random random, string other, string list)
    {
        var (a, b, area) = (new CellRef(random.Next(20), random.Next(10)), new CellRef(random.Next(20), random.Next(6)), Area(random));
        return random.Next(12) switch
        {
            0 => $"{a}+{b}",
            1 => $"SUM({area.First}:{area.Last})",
            2 => $"SUM({other}{area.First}:{area.Last})-{other}{b}",
            3 => $"IF({a}>{b},{a},\"x\")",
            4 => $"SUBTOTAL(109,{area.First}:{area.Last})",
            5 => $"Rate*{b}",
            6 => $"SUM(Block)+${"ABCDEF"[b.Col]}{b.Row + 1}",
            7 => $"COUNTIF({area.First}:{area.Last},\">2\")",
            8 => $"{"ABCDEF"[a.Col % 6]}${a.Row + 1}&\"-\"&{b}",
            9 => $"IFERROR({a}/{b},0)",
            10 => $"MAX({list}$B$2:$B$6)+COUNTA({area.First}:{area.Last})",
            _ => $"SUM(${"ABC"[b.Col % 3]}$2:{"DEF"[b.Col % 3]}{12 + (b.Row % 5)})",
        };
    }

    /// <summary>Two sheets with numbers, texts, formulas and merged cells that read each other, a third with a table, and two names. With a hidden one before the third, for changes of the sheets.</summary>
    private static byte[] Workbook(Random random, bool withHidden)
    {
        const string Table = $"<table xmlns=\"{XlsxBuilder.Main}\" id=\"1\" name=\"Sales\" displayName=\"Sales\" ref=\"A1:C6\" totalsRowShown=\"0\"><autoFilter ref=\"A1:C6\"/><tableColumns count=\"3\"><tableColumn id=\"1\" name=\"Name\"/><tableColumn id=\"2\" name=\"Amount\"/><tableColumn id=\"3\" name=\"Tax\"/></tableColumns></table>";
        var list = Row(0, ["Name", "Amount", "Tax", null, null]) + string.Concat(Enumerable.Range(1, 5).Select(row => Row(row, ["Item " + row, 10 * row, row / 4.0, null, row == 1 ? "=SUM(Sales[Amount])" : null])));
        var book = new XlsxBuilder()
            .Sheet(Cells(0), after: "<mergeCells count=\"2\"><mergeCell ref=\"K2:L3\"/><mergeCell ref=\"H15:H17\"/></mergeCells>", name: "Data")
            .Sheet(Cells(1), after: "<mergeCells count=\"1\"><mergeCell ref=\"I4:J4\"/></mergeCells>", name: "Other");
        if (withHidden)
        {
            book.Sheet(Row(0, [5, 2.5, "note", null, "=SUM(Data!$A$1:$B$5)"]) + Row(1, [-4, "=Other!B3", 7, null, "=SUM(Block)-Rate"]), name: "Notes", state: "hidden");
        }

        return book
            .Sheet(list, after: "<tableParts count=\"1\"><tablePart r:id=\"rId1\"/></tableParts>", name: "List")
            .Workbook(after: "<definedNames><definedName name=\"Block\">Data!$A$1:$C$10</definedName><definedName name=\"Rate\">Data!$B$2</definedName></definedNames>")
            .Part("xl/tables/table1.xml", Table, "application/vnd.openxmlformats-officedocument.spreadsheetml.table+xml", withHidden ? "xl/worksheets/sheet4.xml" : "xl/worksheets/sheet3.xml", XlsxBuilder.Rel + "/table")
            .Styles($"<styleSheet xmlns=\"{XlsxBuilder.Main}\"><fonts count=\"1\"><font><sz val=\"11\"/><name val=\"Calibri\"/></font></fonts><fills count=\"2\"><fill><patternFill patternType=\"none\"/></fill><fill><patternFill patternType=\"gray125\"/></fill></fills><borders count=\"1\"><border><left/><right/><top/><bottom/><diagonal/></border></borders><cellStyleXfs count=\"1\"><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\"/></cellStyleXfs><cellXfs count=\"1\"><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\"/></cellXfs></styleSheet>")
            .Build();

        // Numbers and texts in A to F, formulas in G to J, and something in the merged cells.
        string Cells(int sheet) => string.Concat(Enumerable.Range(0, 18).Select(row => Row(row, [.. Enumerable.Range(0, 11).Select(col => Cell(sheet, row, col))])));

        object? Cell(int sheet, int row, int col) => (sheet, row, col) switch
        {
            (0, 1, 10) or (1, 3, 8) or (0, 14, 7) => "merged",
            (_, _, 10) or (1, 3, 9) or (0, 15 or 16, 7) => null,
            (_, _, < 6) => random.Next(8) switch { 0 => null, 1 => "text " + random.Next(9), 2 => random.Next(-50, 50) / 4.0, _ => (double)random.Next(-3, 13) },
            _ => random.Next(3) == 0 ? null : "=" + Formula(random, sheet == 0 ? "Other!" : "Data!", "List!"),
        };

        static string Row(int row, object?[] cells) => string.Create(CultureInfo.InvariantCulture, $"<row r=\"{row + 1}\">{string.Concat(cells.Select((cell, col) => (cell, new CellRef(row, col)) switch
        {
            (null, _) => string.Empty,
            (string text, var at) when text.StartsWith('=') => $"<c r=\"{at}\"><f>{System.Security.SecurityElement.Escape(text[1..])}</f></c>",
            (string text, var at) => $"<c r=\"{at}\" t=\"inlineStr\"><is><t>{text}</t></is></c>",
            var (number, at) => string.Create(CultureInfo.InvariantCulture, $"<c r=\"{at}\"><v>{number}</v></c>"),
        }))}</row>");
    }
}
