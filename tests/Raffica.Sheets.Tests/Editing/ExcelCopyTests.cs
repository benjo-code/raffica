using System.Globalization;
using System.Text.RegularExpressions;
using Raffica.Sheets.Editing;
using Raffica.Sheets.Model;
using Raffica.Sheets.Tests.Support;
using Raffica.Sheets.Xlsx;
using Xunit;

namespace Raffica.Sheets.Tests.Editing;

/// <summary>
/// Every copy, fill and move of testdata/sheets-copies on every object there, saved and held against what Excel made of the same file. Each place where Sheets does
/// something else than Excel is named here. The results of formulas have tests of their own.
/// </summary>
public sealed partial class ExcelCopyTests
{
    private const string Folder = "sheets-copies";

    private static readonly string[][] s_objects = ExcelObjects.Read(Folder, "objects.tsv");
    private static readonly ILookup<string, string[]> s_answers = ExcelObjects.Read(Folder, "excel.tsv").ToLookup(line => string.Join(' ', line[..4]));

    /// <summary>Where Sheets does something else, on purpose: the objects, the edits (a kind for all of it, none for all), and what Sheets does.</summary>
    private static readonly (string[] Objects, string[] Edits, string Answer)[] s_others =
    [
        // Excel makes a second table with a name of its own, makes a table larger when cells are pasted beside it, and changes its columns with its heads.
        (["table", "to_table"], ["Copy", "Fill C5:E9>C5:J9"], "refused CannotMove"),
        (["tablebody", "to_tablebody"], ["Copy C:E>J:L"], "refused CannotMove"),
        (["table", "tablebody", "tabletarget", "tablecovered"], [], "refused TableHeader"),
        (["tablebody"], ["Copy C5:E9>D7", "Fill C5:E9>C5:E21", "Fill C5:E9>C5:J9"], "table(displayName=T_2,name=T_2,ref=C4:E12,"),
        (["tabletarget"], ["Copy C5:E9>J12:L21", "Copy C5:E9>J12:O16", "Transposed C5:E9>J12", "Values C5:E9>J12:O16"], "table(displayName=T_3,name=T_3,ref=J11:L18,"),

        // Excel goes on with the columns of a table when a formula is filled to the side.
        (["structured"], ["Fill C5:E9>A5:E9", "Fill C5:E9>C5:J9", "Fill C:C>C:G"], "refused CannotMove"),

        // What the engine does not calculate has no value to be pasted.
        (["structured", "transposes"], ["Values"], "refused NotCalculated"),

        // The value of a circle depends on where the calculation begins.
        (["formulas"], ["Values"], "c(r=L16){v{1}}"),

        // Relative whole rows become a part of a column in Excel.
        (["formulas", "to_formulas", "transposes", "to_transposes"], ["Transposed"], "refused CannotMove"),

        // Excel writes the space between two ranges as the function SINGLE when both are gone, and loses a reference of a shared formula that is filled up.
        (["transposes"], ["Fill C5:E9>A5:E9", "Fill C5:E9>C1:E9"], "{#REF! #REF!}"),
        (["shared"], ["Fill C5:E9>C1:E9"], "c(r=C2){f{A1+$A$4}}"),

        // Cells that a formula spills into are written over by Excel, which makes it #SPILL!.
        (["spill", "spillside"], ["FillDown", "Fill C5:E5>C5:E7", "Fill 5:5>5:8", "Copy C5:E9>D7"], "refused PartOfArray"),

        // Excel refuses to copy an array formula to a place that overlaps its own.
        (["array"], ["Copy C5:E9>D7"], "c(r=D7){f(ref=D7:D11){ROW(B3:B7)}"),
        (["arrayout"], ["Copy C5:E9>D7"], "c(r=D7){f(ref=D7:D11){ROW(B3:B10)}"),
        (["arraysingle"], ["Copy C5:E9>D7"], "c(r=D7){f(ref=D7){SUM(B3:B7*2)}"),

        // Excel takes a merged range apart that whole columns or their formats cut, or leaves it. What is filled down or to the right does nothing there without a word.
        (["mergetargetout"], ["Copy C:E>J:L", "Formats C:E>J:L"], "refused SplitsMerge"),
        (["merges", "mergeblock", "mergeout"], ["FillDown", "FillRight"], "refused SplitsMerge"),
        (["mergerows"], ["FillRight"], "refused SplitsMerge"),
        (["mergeout"], ["Fill C5:E5>C5:E7"], "refused SplitsMerge"),

        // Excel refuses a script that names a part of a merged range as the target. A user cannot choose one: with a paste it stands for the whole range, as here.
        (["mergetargetout"], ["Copy C5:E9>J12"], "c(r=I12){v{1}}"),
        (["mergetarget", "mergetargetout", "mergerows"], ["Copy D6:D7>J12"], "sheetData{row(r=5){c(r=C5){v{1}}}}"),

        // Excel copies one cell of a merged range with all of the range, so the copies cover each other; several copies of a cut one get its whole width.
        (["merges", "mergeout", "mergeblock", "mergerows"], ["Copy C5>J12:L16"], "c(r=J12"),
        (["mergeout"], ["Copy C5:E9>J12:O16"], "mergeCell(ref=J12:L12)"),
        (["mergeout"], ["Copy C5:E9>D7"], "mergeCell(ref=D7:F7)"),
        (["mergeout", "to_mergeout"], ["Copy C:E>J:L"], "c(r=J5){v{1}}"),

        // The merged range is in the target too, where Excel takes it apart before it reads it.
        (["merges"], ["Copy C5:E9>D7"], "mergeCell(ref=F10:F11)"),

        // Values go into merged cells that are the same as those they come from. Excel says no.
        (["mergerows"], ["Values C5:E9>J12"], "mergeCell(ref=J12:L12)"),

        // Excel makes a second range with a name of its own.
        (["protected", "to_protected"], ["Copy 5:9>20:24", "Copy C:E>J:L", "Copy C5:E9>J12", "Transposed C5:E9>J12"], "refused CannotMove"),

        // Excel leaves a rule in cells that are written over when all of them have another rule, which the copied cells have too, and the rule of a column in overlapping cells.
        (["ruletwo"], ["FillDown C5:E9>C5:E9", "FillRight C5:E9>C5:E9", "Fill C5:E5>C5:E7"], "}}}(C5:E9)"),
        (["ruletwo"], ["FillDown C6:E6>C6:E6"], "(D7)"),
        (["ruletwo"], ["Copy C5:E9>D7"], "(D6 E8:E9)"),
        (["rulecolumn"], ["Copy C5:E9>D7"], "(D1:D6 E7:E11 D12:D1048576)"),

        // Up and to the left Excel fills cells from the nearest one on, but rules, validations and links from the first one on.
        (["rulepart", "validationpart"], ["Fill C5:E9>A5:E9"], "A5:A6 C5:D6)"),
        (["rulepart", "validationpart"], ["Fill C5:E9>C1:E9"], "(C1:D1"),
        (["linkpart"], ["Fill C5:E9>C1:E9"], "ref=C1:D1 B4:D6)"),
        (["rulecolumn", "validationcolumn"], ["Fill C5:E9>A5:E9"], "A5:A9)"),
        (["ruletwo"], ["Fill C5:E9>A5:E9"], "(A6:A7 D6:D7)"),
        (["ruletwo"], ["Fill C5:E9>C1:E9"], "(D1:D2 D6:D7)"),
        (["rulemixed"], ["Fill C5:E9>A5:E9"], "(A6 D6)"),
        (["rulemixed"], ["Fill C5:E9>C1:E9"], "(D1 D6)"),
        (["validationlist"], ["Fill C5:E9>A5:E9"], "(B5:C9"),
        (["validationmixed"], ["Fill C5:E9>A5:E9"], "A6 "),
        (["validationmixed"], ["Fill C5:E9>C1:E9"], "(D1 "),
        (["linkcells"], ["Fill C5:E9>A5:E9"], "ref=B9 E9)"),
        (["linkcells"], ["Fill C5:E9>C1:E9"], "ref=E4 E9)"),

        // Excel gives the last cells that are filled the wrong link, and takes links away where cells are filled down or to the right.
        (["linkcells"], ["Fill C5:E9>C5:E21"], "ref=D6 D11 D16 D21)"),
        (["linkcells"], ["Fill C5:E9>C5:J9"], "ref=D6 G6 J6)"),
        (["links"], ["FillDown", "FillRight", "Fill C5:E5>C5:E7"], "ref=C5:E9)"),
        (["linkpart"], ["FillRight C5:C6>C5:C6"], "ref=B4:D6)"),

        // Two links are on one cell in Excel afterwards, or the wrong one is when source and target overlap.
        (["linkcells"], ["Copy C5:E9>D7"], "hyperlink(location=cells!A1,ref=F11)"),
        (["linkcells"], ["Copy C5:E9>J12", "Copy C5:E9>J12:L21", "Copy C5:E9>J12:N14", "Copy C5:E9>J12:O16", "Transposed C5:E9>J12"], "hyperlink(location=cells!A3,ref=L13:M13 K14:M"),

        // What belongs to a sheet cannot be given to another one yet, nor a rule that then reads another sheet. Excel makes a table larger when cells are moved beside it.
        (["table", "to_table", "filterblock", "to_filterblock", "protected", "to_protected", "scenarios", "to_scenarios", "validationlist", "to_validationlist"],
            ["Move C5:E9>J12", "Move C:E>J:L", "Move 5:9>20:24"], "refused CannotMove"),
        (["tablebody", "to_tablebody"], ["Move C:E>J:L"], "refused CannotMove"),
        (["tablebody"], ["Move C5:E9>E5"], "table(displayName=T_2,name=T_2,ref=C4:E12,"),

        // Excel takes a merged range apart that is moved onto in part, and loses the moved ones when the cells overlap their old place.
        (["mergetarget", "mergetargetout", "mergerows"], ["Move"], "refused SplitsMerge"),
        (["merges"], ["Move C5:E9>E5"], "mergeCell(ref=E5:F6) mergeCell(ref=G8:G9)"),
        (["merges"], ["Move C5:E9>C7"], "mergeCell(ref=C7:D8) mergeCell(ref=E10:E11)"),
        (["mergeblock"], ["Move C5:E9>E5"], "mergeCell(ref=E5:G9)"),
        (["mergeblock"], ["Move C5:E9>C7"], "mergeCell(ref=C7:E11)"),
        (["mergerows"], ["Move C5:E9>E5"], "mergeCell(ref=E5:G5)"),

        // Excel moves nothing without a word there, and forgets the last result of the formula here.
        (["spillside"], ["Move D6:D7>J12"], "refused PartOfArray"),
        (["spill"], ["Move C5>K13"], "c(r=K17){v{4}}"),

        // The range of a filter and its name say the same. Excel cuts the name only.
        (["filter"], ["Move C:E>J:L", "Move 5:9>20:24"], "autoFilter(ref=C5:G12) _xlnm._FilterDatabase=filter!$C$5:$G$12"),

        // Excel gives a link that is cut all cells between its parts, and leaves two links on a cell.
        (["linkpart"], ["Move C:E>J:L"], "ref=B4:B6 J4:K6)"),
        (["linkpart"], ["Move 5:9>20:24"], "ref=B4:D4 B20:D21)"),
        (["linkcells"], ["Move C5:E9>J12"], "hyperlink(location=cells!A3,ref=L13:M13 K14:M15 K16 M16 K17:M20)"),

        // As when they are filled: Excel writes the space between two ranges as a function.
        (["to_transposes"], ["Move"], "{transposes!A1:A2 transposes!A2:B2}"),
    ];

    public static TheoryData<string, string, string, string> Edits() => [.. ExcelObjects.Read(Folder, "edits.tsv").Select(line => (line[0], line[1], line[2], line[3]))];

    [Theory]
    [MemberData(nameof(Edits))]
    public async Task AnEditGivesWhatExcelMakesOfIt(string kind, string cells, string other, string target)
    {
        using var file = XlsxFile.Open(ExcelObjects.Book([.. s_objects, .. s_objects.Select(line => new[] { "to_" + line[0], "", "", "", "", "" })]));
        file.ReadAll(TestContext.Current.CancellationToken);
        var book = new EditBook(file.Workbook);
        var refusals = new Dictionary<string, EditRefusal>(StringComparer.Ordinal);

        // Excel does not take the results of the file for right.
        book.Calculator.MarkAll();
        book.Run();
        for (var i = 0; i < s_objects.Length && kind != "None"; i++)
        {
            var refusal = Make(book.Editor, kind, i, Cells(cells), i + (int.Parse(other, CultureInfo.InvariantCulture) * s_objects.Length), Cells(target)).Refusal;
            refusals.Add(s_objects[i][0], refusal);
            refusals.Add("to_" + s_objects[i][0], refusal);
        }

        book.Run();
        Assert.Equal(0, book.Editor.Failures);
        var saved = await SavedPackage.SaveAsync(file, new XlsxSaveOptions { RewriteAll = true });
        EditBook.KeepForExcel($"copies-{kind}-{cells}-{other}-{target}", saved.Bytes);
        var (ours, problems) = (ExcelObjects.Summaries(saved), new List<string>());
        foreach (var answer in s_answers[string.Join(' ', kind, cells, other, target)])
        {
            var (name, expected) = (answer[4], answer[5]);
            if (expected == "same")
            {
                // The sheets that cells come to are empty before.
                expected = s_answers["None A1 0 A1"].SingleOrDefault(line => line[4] == name)?[5] ?? "an empty sheet";
            }

            var refusal = refusals.GetValueOrDefault(name);
            expected = AsShown(expected);
            var actual = refusal is EditRefusal.None or EditRefusal.Nothing ? AsShown(ours[name]) : "refused " + refusal;
            var isOther = Array.Exists(s_others, each => each.Objects.Contains(name) && (each.Edits.Length == 0 || each.Edits.Contains(kind + ' ' + cells + '>' + target) || each.Edits.Contains(kind))
                && actual.Contains(each.Answer, StringComparison.Ordinal));
            if ((expected == "refused" ? refusal == EditRefusal.None : actual != expected) && !isOther)
            {
                problems.Add($"{name}\n  Excel  {expected}\n  Sheets {actual}");
            }
        }

        Assert.True(problems.Count == 0, string.Join('\n', problems));
    }

    private static EditOutcome Make(WorkbookEditor editor, string kind, int sheet, CellRange cells, int toSheet, CellRange target) => kind switch
    {
        "Move" => editor.Move(Nth(sheet), cells, Nth(toSheet), target.First),
        "Copy" => editor.Copy(Nth(sheet), cells, Nth(toSheet), target, PasteWhat.All),
        "FillDown" => editor.FillDown(Nth(sheet), cells),
        "FillRight" => editor.FillRight(Nth(sheet), cells),
        "Fill" => editor.Fill(Nth(sheet), cells, target, CultureInfo.GetCultureInfo("de-DE")),
        _ => editor.Copy(Nth(sheet), cells, Nth(toSheet), target, Enum.Parse<PasteWhat>(kind)),
    };

    /// <summary>A range, also of whole columns ("C:E") or rows ("5:9").</summary>
    private static CellRange Cells(string text)
    {
        var parts = text.Split(':');
        return parts.Length == 1 || !(parts[0].All(char.IsLetter) || parts[0].All(char.IsDigit)) ? EditBook.Range(text)
            : char.IsLetter(parts[0][0]) ? EditBook.Columns(parts[0] + "1:" + parts[1] + "1") : EditBook.Rows("A" + parts[0] + ":A" + parts[1]);
    }

    /// <summary>
    /// A summary in one form for what Excel and Sheets write in different ways and mean the same: the results of formulas are left out, the corners of a range are put in
    /// order, and rules that say the same of their cells are one. A colour scale compares its cells with each other, so which of them it has together counts.
    /// </summary>
    private static string AsShown(string summary)
    {
        summary = PassingPattern().Replace(TableStylePattern().Replace(ResultPattern().Replace(summary, "$1"), string.Empty), string.Empty);
        summary = CornersPattern().Replace(summary, match =>
        {
            var (columns, rows) = (InOrder("a", "c"), InOrder("b", "d"));
            return $"{columns[0]}{rows[0]}:{columns[1]}{rows[1]}";

            string[] InOrder(string first, string second) =>
                [.. new[] { match.Groups[first].Value, match.Groups[second].Value }.OrderBy(line => line.TrimStart('$').Length).ThenBy(line => line.TrimStart('$'), StringComparer.Ordinal)];
        });
        var rules = new List<(string Says, string Ranges)>();
        summary = RulesPattern().Replace(summary, match =>
        {
            rules.AddRange(RulePattern().Matches(match.Groups["rules"].Value).Select(rule => ("conditionalFormatting {" + Seen(rule.Value, match.Groups["at"].Value) + "}", match.Groups["at"].Value)));
            return string.Empty;
        });
        summary = ValidationPattern().Replace(summary, match =>
        {
            rules.Add((Seen(match.Value.Replace("sqref=" + match.Groups["at"].Value, string.Empty, StringComparison.Ordinal), match.Groups["at"].Value), match.Groups["at"].Value));
            return string.Empty;
        });
        var isWhole = rules.ToLookup(rule => rule.Says.Contains("colorScale", StringComparison.Ordinal));
        var shown = isWhole[true].Concat(isWhole[false].GroupBy(rule => rule.Says).Select(group => (group.Key, string.Join(' ', group.Select(rule => rule.Ranges)))))
            .Select(rule => $"{rule.Item1}({ExcelObjects.Rectangles(rule.Item2)})");
        return ExcelObjects.AsShown(summary) + string.Concat(shown.Order(StringComparer.Ordinal).Select(rule => ' ' + rule));
    }

    /// <summary>A rule with formulas as they are far inside the sheet, wherever its first cell is.</summary>
    private static string Seen(string rule, string ranges)
    {
        var cells = ranges.Split(' ').Select(EditBook.Range).ToList();
        var (row, col) = (cells.Min(range => range.First.Row), cells.Min(range => range.First.Col));
        return RuleFormulaPattern().Replace(rule, match => match.Groups[1].Value + "{" + FormulaShift.Shift(match.Groups[2].Value, 5_000 - row, 500 - col) + "}");
    }

    // The value behind a formula.
    [GeneratedRegex(@"(\bf(?:\([^)]*\))?(?:\{[^{}]*\})?) v\{[^{}]*\}")]
    private static partial Regex ResultPattern();

    // Which cells are selected, and that a formula is to be calculated again when the file is opened.
    [GeneratedRegex(@"\bsheetViews\{sheetView(?:\([^)]*\))?\{selection\([^)]*\)\}\} ?|\(a?ca=1\)|\ba?ca=1,|,a?ca=1\b|,vm=[0-9]+")]
    private static partial Regex PassingPattern();

    [GeneratedRegex(@" ?tableStyleInfo\([^)]*\)")]
    private static partial Regex TableStylePattern();

    [GeneratedRegex(@"(?<![A-Za-z0-9_.])(?<a>\$?[A-Z]{1,3})(?<b>\$?[0-9]+):(?<c>\$?[A-Z]{1,3})(?<d>\$?[0-9]+)(?![A-Za-z0-9_(])")]
    private static partial Regex CornersPattern();

    [GeneratedRegex(@"\bconditionalFormatting\(sqref=(?<at>[^)]*)\)\{(?<rules>(?:[^{}]|\{(?:[^{}]|\{(?:[^{}]|\{[^{}]*\})*\})*\})*)\}")]
    private static partial Regex RulesPattern();

    [GeneratedRegex(@"\bcfRule\([^)]*\)(?:\{(?:[^{}]|\{(?:[^{}]|\{[^{}]*\})*\})*\})?")]
    private static partial Regex RulePattern();

    [GeneratedRegex(@"\bdataValidation\((?:[^,)]*,)*sqref=(?<at>[^,)]*)[^)]*\)(?:\{(?:[^{}]|\{[^{}]*\})*\})?")]
    private static partial Regex ValidationPattern();

    [GeneratedRegex(@"\b(formula[12]?)\{([^{}]*)\}")]
    private static partial Regex RuleFormulaPattern();
}
