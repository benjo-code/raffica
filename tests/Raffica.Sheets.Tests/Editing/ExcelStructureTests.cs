using Raffica.Sheets.Editing;
using Raffica.Sheets.Model;
using Raffica.Sheets.Tests.Support;
using Raffica.Sheets.Xlsx;
using Xunit;

namespace Raffica.Sheets.Tests.Editing;

/// <summary>
/// Every shift of testdata/sheets-structure on every object there, saved and held against what Excel made of the same file. What Excel's file and ours write in another
/// way is brought together first, and each place where Sheets does something else than Excel is named here.
/// </summary>
public sealed class ExcelStructureTests
{
    private const string Folder = "sheets-structure";

    private static readonly string[][] s_objects = ExcelObjects.Read(Folder, "objects.tsv");
    private static readonly ILookup<string, string[]> s_answers = ExcelObjects.Read(Folder, "excel.tsv").ToLookup(line => line[0] + " " + line[1]);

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

    public static TheoryData<string, string> Shifts() => [.. ExcelObjects.Read(Folder, "shifts.tsv").Select(line => (line[0], line[1]))];

    [Theory]
    [MemberData(nameof(Shifts))]
    public async Task AShiftGivesWhatExcelMakesOfIt(string kind, string area)
    {
        using var file = XlsxFile.Open(ExcelObjects.Book(s_objects));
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
        var (ours, problems) = (ExcelObjects.Summaries(saved), new List<string>());
        foreach (var answer in s_answers[kind + " " + area])
        {
            var (name, expected) = (answer[2], answer[3]);
            if (expected == "same")
            {
                expected = s_answers["None A1"].Single(line => line[2] == name)[3];
            }

            var refusal = refusals.GetValueOrDefault(name);
            expected = ExcelObjects.AsShown(expected);
            var actual = refusal is EditRefusal.None ? ExcelObjects.AsShown(ours[name]) : "refused " + refusal;
            var isOther = Array.Exists(s_others, other => other.Objects.Contains(name) && (other.Shifts.Length == 0 || other.Shifts.Contains(kind + " " + area)) && actual.Contains(other.Answer, StringComparison.Ordinal));
            if ((expected == "refused" ? refusal == EditRefusal.None : actual != expected) && !isOther)
            {
                problems.Add($"{name}\n  Excel  {expected}\n  Sheets {actual}");
            }
        }

        Assert.True(problems.Count == 0, string.Join('\n', problems));
    }
}
