using System.Globalization;
using System.IO.Compression;
using Raffica.Sheets.Editing;
using Raffica.Sheets.Engine.Calculation;
using Raffica.Sheets.Model;
using Raffica.Sheets.Tests.Engine.Support;
using Raffica.Sheets.Tests.Support;
using Raffica.Sheets.Xlsx;
using Xunit;

namespace Raffica.Sheets.Tests.Editing;

/// <summary>A workbook with its calculator and its editor, as an app has them.</summary>
internal sealed class EditBook
{
    public const int Bold = 1;
    public const int Red = 2;

    public EditBook(Workbook workbook, EditOptions? options = null, CultureInfo? culture = null)
        : this(workbook, CalculationOracle.NewCalculator(workbook, culture), options)
    {
    }

    public EditBook(CalculatedBook book, EditOptions? options = null)
        : this(book.Workbook, book.Calculator, options)
    {
    }

    private EditBook(Workbook workbook, Calculator calculator, EditOptions? options)
    {
        (Workbook, Calculator) = (workbook, calculator);
        Assert.True(calculator.Prepare(() => false));
        Editor = new WorkbookEditor(workbook, calculator, options ?? new EditOptions());
    }

    public Workbook Workbook { get; }

    public Calculator Calculator { get; }

    public WorkbookEditor Editor { get; }

    public Worksheet Sheet => Workbook.Sheets[0];

    public CellValue this[string cell] => Sheet.Cells.Get(At(cell).Row, At(cell).Col);

    public static CellRef At(string cell) => CalcBook.At(cell);

    public static CellRange Range(string text) => CellRange.TryParse(text, out var range) ? range : throw new ArgumentException("No range.", nameof(text));

    /// <summary>All cells of the columns or rows of a range.</summary>
    public static CellRange Columns(string range) => new(new CellRef(0, Range(range).First.Col), new CellRef(CellRef.MaxRows - 1, Range(range).Last.Col));

    public static CellRange Rows(string range) => new(new CellRef(Range(range).First.Row, 0), new CellRef(Range(range).Last.Row, CellRef.MaxColumns - 1));

    /// <summary>One row of values: null for an empty one.</summary>
    public static CellValue[,] Row(params object?[] values)
    {
        var row = new CellValue[1, values.Length];
        for (var i = 0; i < values.Length; i++)
        {
            row[0, i] = ValueOf(values[i]);
        }

        return row;
    }

    public EditOutcome Set(string cell, params object?[] values) => Editor.SetValues(Nth(0), At(cell), Row(values));

    public EditOutcome Formula(string cell, string text) => Editor.SetFormula(Nth(0), At(cell), text);

    public EditOutcome Clear(string range, ClearWhat what = ClearWhat.Contents) => Editor.Clear(Nth(0), Range(range), what);

    public EditOutcome Style(string range, int style) => Editor.SetStyle(Nth(0), Range(range), style);

    public int StyleOf(string cell) => Shown(Sheet, At(cell));

    public string? FormulaOf(string cell) => Sheet.FormulaText(At(cell));

    /// <summary>The style a cell is shown with, whether it is there or not.</summary>
    public static int Shown(Worksheet sheet, CellRef at) =>
        sheet.Cells.Contains(at.Row, at.Col) ? sheet.Cells.Style(at.Row, at.Col)
        : sheet.RowInfos.TryGetValue(at.Row, out var row) && row.Style is { } style ? style
        : sheet.Columns.FirstOrDefault(c => c.Min <= at.Col && at.Col <= c.Max)?.Style ?? 0;

    public void Run() => CalculationOracle.Run(Calculator);

    /// <summary>
    /// Lets the editor look for formulas that nothing refers to after every edit. They go in groups of 1,024, so each edit gets groups of its own here: one that is let go
    /// of too early is missed at once.
    /// </summary>
    public EditBook ReleaseAlways()
    {
        Editor.ReleaseFrom = 0;
        var tell = Editor.Tell;
        Editor.Tell = (sheet, range) =>
        {
            FillUp();
            tell(sheet, range);
        };
        FillUp();
        return this;

        void FillUp()
        {
            foreach (var formulas in Workbook.Sheets.Select(sheet => sheet.Formulas))
            {
                while ((formulas.Count & (FormulaTable.ChunkSize - 1)) != 0)
                {
                    formulas.Add(new CellFormula(FormulaKind.Normal, "1", default, null, []));
                }
            }
        }
    }

    /// <summary>What only a change of the list of the sheets is refused for (<see cref="SheetEditTests"/>).</summary>
    public static EditRefusal[] OfSheets { get; } =
    [
        EditRefusal.SheetName, EditRefusal.LastSheet, EditRefusal.StructureProtected, EditRefusal.SharedWorkbook, EditRefusal.SheetSpan, EditRefusal.CannotChangeSheet,
        EditRefusal.NameTaken,
    ];

    public static void Done(EditOutcome outcome) => Assert.Equal(EditRefusal.None, outcome.Refusal);

    /// <summary>What a refused edit must leave as it was, besides the content.</summary>
    public string Marks() => string.Join(
        " ",
        Workbook.Sheets.Select(s => $"{s.Revision}/{s.Cells.Revision}/{s.Cells.FormulaRevision}/{s.Cells.BlockCount}/{s.IsDirty}/{s.FormulasChanged}/{s.ResultsChanged}")
            .Append($"{Workbook.Revision}/{Workbook.ChangedCells}/{Workbook.ChangedInputs}/{Workbook.IsDirty}")
            .Append($"{Editor.CanUndo}/{Editor.CanRedo}/{Editor.HistoryBytes}/{Editor.HistorySteps}")
            .Append($"{Calculator.WaitingCells}/{Calculator.NotCurrentCells}/{Calculator.CachedValuesAreCurrent}/{Calculator.Evaluations}"));

    /// <summary>
    /// Keeps a saved workbook in the folder of the environment variable RAFFICA_EXCEL_CHECK_DIR, for a look with Excel: <c>pwsh tools/excel-open-check.ps1</c>. Does
    /// nothing without it. Excel refuses one with macros that has the name of another kind.
    /// </summary>
    public static void KeepForExcel(string name, byte[] saved)
    {
        if (Environment.GetEnvironmentVariable("RAFFICA_EXCEL_CHECK_DIR") is { Length: > 0 } folder)
        {
            using var types = new StreamReader(new ZipArchive(new MemoryStream(saved)).GetEntry("[Content_Types].xml")!.Open());
            var kind = types.ReadToEnd().Contains("macroEnabled", StringComparison.Ordinal) ? ".xlsm" : ".xlsx";
            File.WriteAllBytes(Path.Combine(folder, name.Replace(':', '-').Replace(' ', '-') + kind), saved);
        }
    }

    public static void AssertSame(Workbook expected, Workbook actual) => Assert.Empty(WorkbookComparer.Differences(expected, actual));

    /// <summary>
    /// As <see cref="AssertSame"/> after an edit that was refused, also for sheets that only say they are not loaded: what is in them must be as it was too, and the
    /// comparer says nothing of a sheet that is not loaded.
    /// </summary>
    public static void AssertUntouched(Workbook expected, Workbook actual)
    {
        Assert.Equal(expected.Sheets.Select(s => s.IsLoaded), actual.Sheets.Select(s => s.IsLoaded));
        var closed = expected.Sheets.Concat(actual.Sheets).Where(s => !s.IsLoaded).ToList();
        closed.ForEach(s => s.IsLoaded = true);
        AssertSame(expected, actual);
        closed.ForEach(s => s.IsLoaded = false);
    }

    /// <summary>
    /// A calculated workbook with something of everything that an edit of cells can meet: column A has numbers, B shared formulas, C1 spills down, D1:D3 is an older
    /// array formula, column F and row 7 have a style, G1:H2 are merged, and there are rules, validations and links on column A and I.
    /// </summary>
    public static EditBook Sample(EditOptions? options = null)
    {
        var book = new CalculatedBook("Sheet1", "Sheet2");
        var (workbook, sheet) = (book.Workbook, book.Workbook.Sheets[0]);
        for (var i = 0; i < 3; i++)
        {
            workbook.Styles.AddCellFormat(new CellFormat(0, i, 0, 0, 0, "<xf/>"));
        }

        for (var row = 1; row <= 8; row++)
        {
            book.Fill("A" + row, row);
        }

        var shared = sheet.Formulas.Add(new CellFormula(FormulaKind.Shared, "A1*2", At("B1"), Range("B1:B8"), []));
        for (var row = 0; row < 8; row++)
        {
            sheet.Cells.SetFormula(row, 1, shared);
            sheet.SetResult(new CellRef(row, 1), CellValue.Num((row + 1) * 2));
        }

        book.FillDynamic("C1:C4", "=SEQUENCE(A4)", 1, 2, 3, 4);
        book.FillArray("D1:D3", "=A1:A3*10", 10, 20, 30);
        book.Fill("E1", "=SUM(C1:C8)", 10).Fill("E2", "=SUBTOTAL(109,A1:A8)", 36).Fill("E3", "text").Fill("E4", true);
        sheet.Columns.Add(new ColumnInfo(5, 5, 12, true, false, Red, []));
        sheet.SetRow(6, new RowInfo(null, false, false, Bold, 0, false, []));
        book.Fill("G1", "merged").Fill("A20", "=Sheet2!A1", 5).Fill("A1", 5, null, 1);
        sheet.Merges.Add(Range("G1:H2"));
        sheet.ConditionalFormats.Add(new ConditionalFormat([Range("A1:A8")], [new ConditionalRule("expression", 1, 0, false, null, ["A1>$A$3"], [], null)]));
        sheet.Validations.Add(new DataValidation([Range("A1:A8")], "custom", null, "A1<100", null, []));
        sheet.Hyperlinks.Add(new Hyperlink(Range("A5"), "https://example.com/", null, null, null));
        sheet.Hyperlinks.Add(new Hyperlink(Range("I1:I3"), null, "Sheet2!A1", null, null));
        book.Open();
        book.Run();
        return new EditBook(book, options);
    }

    /// <summary>The workbook of the reader's tests, from its file.</summary>
    public static XlsxFile FullFile()
    {
        var file = XlsxFile.Open(FullWorkbook.Builder().Build());
        file.ReadAll();
        return file;
    }

    private static CellValue ValueOf(object? value) => value switch
    {
        null => default,
        CellValue raw => raw,
        string text => CellValue.Str(text),
        bool logical => CellValue.Bool(logical),
        _ => CellValue.Num(Convert.ToDouble(value, System.Globalization.CultureInfo.InvariantCulture)),
    };
}
