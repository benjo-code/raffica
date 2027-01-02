using System.Globalization;
using Raffica.Sheets.Editing;
using Raffica.Sheets.Editing.Entry;
using Raffica.Sheets.Engine.Formats;
using Raffica.Sheets.Engine.Formulas;
using Raffica.Sheets.Model;
using Raffica.Sheets.Tests.Support;
using Raffica.Sheets.Xlsx;
using Raffica.TestSupport;
using Xunit;
using static Raffica.Sheets.Tests.Editing.EditBook;

namespace Raffica.Sheets.Tests.Editing;

/// <summary>What becomes of a typed text, compared with what Excel makes of it (testdata/sheets-entry, written by tools/excel-edit-probe.ps1).</summary>
public sealed class EntryTests
{
    /// <summary>English forms that German Excel takes for a text. Sheets shows these words in every language, so they are what is typed.</summary>
    private static readonly Dictionary<string, CellValue> s_englishWords = new(StringComparer.Ordinal)
    {
        ["TRUE"] = CellValue.Bool(true),
        ["FALSE"] = CellValue.Bool(false),
        ["#N/A"] = CellValue.Err(CellError.NA),
        ["#VALUE!"] = CellValue.Err(CellError.Value),
        ["#REF!"] = CellValue.Err(CellError.Ref),
        ["#NUM!"] = CellValue.Err(CellError.Num),
    };

    private static readonly CultureInfo s_german = GermanWindows();
    private static readonly CultureInfo s_american = AmericanWindows();

    private static string[] Lines(string name) => File.ReadAllLines(Path.Combine(TestData.Root, "testdata", "sheets-entry", name));

    /// <summary>The settings of the Excel that answered, written out because the language data of .NET differs between the systems.</summary>
    private static CultureInfo GermanWindows()
    {
        var culture = (CultureInfo)CultureInfo.GetCultureInfo("de-DE").Clone();
        (culture.NumberFormat.NumberDecimalSeparator, culture.NumberFormat.NumberGroupSeparator, culture.NumberFormat.CurrencySymbol) = (",", ".", "€");
        (culture.DateTimeFormat.DateSeparator, culture.DateTimeFormat.TimeSeparator, culture.DateTimeFormat.ShortDatePattern) = (".", ":", "dd.MM.yyyy");
        culture.DateTimeFormat.LongTimePattern = "HH:mm:ss";
        return culture;
    }

    private static CultureInfo AmericanWindows()
    {
        var culture = (CultureInfo)CultureInfo.GetCultureInfo("en-US").Clone();
        (culture.DateTimeFormat.ShortDatePattern, culture.DateTimeFormat.LongTimePattern) = ("M/d/yyyy", "h:mm:ss tt");
        return culture;
    }

    private static TypedEntry Parse(string typed, string code = "General", CultureInfo? culture = null, bool date1904 = false) =>
        EntryParser.Parse(typed, culture ?? s_german, NumberFormat.Parse(code), date1904);

    private static EditOutcome Enter(EditBook book, string cell, string typed) => book.Editor.Enter(Nth(0), At(cell), typed, s_german);

    private static EditOutcome Convert(EditBook book, string cell, string typed) => book.Editor.EnterNumber(Nth(0), At(cell), typed, s_german);

    private static string? CodeOf(EditBook book, string cell)
    {
        var id = book.Workbook.Styles.CellFormats[book.StyleOf(cell)].NumberFormatId;
        return book.Workbook.Styles.NumberFormats.GetValueOrDefault(id) ?? BuiltInFormats.CodeOf(id, s_german);
    }

    private static string StylesOf(EditBook book) =>
        $"{book.Workbook.Styles.Revision}/{book.Workbook.Styles.CellFormats.Count}/{string.Join(";", book.Workbook.Styles.NumberFormats)}";

    [Fact]
    public void ExcelWasAskedForEveryCase() =>
        Assert.Equal(Lines("inputs.tsv"), Lines("excel.tsv").Select(line => string.Join('\t', line.Split('\t')[..3])));

    [Fact]
    public void EveryProbedEntryIsExcelsOrKeptAsText()
    {
        var problems = new List<string>();
        var lines = Lines("excel.tsv");
        var (numbers, kept) = (0, 0);
        foreach (var line in lines)
        {
            var fields = line.Split('\t');
            var (typed, code, date1904, kind, excel) = (fields[0], fields[1], fields[2] == "1", fields[3], fields[4]);
            var entry = Parse(typed, code, date1904: date1904);
            var isKept = entry.Formula is null && entry.Value.Text == typed && entry.KeptAsText;
            kept += isKept ? 1 : 0;
            var isRight = kind switch
            {
                "number" when entry.Value.Kind == CellKind.Number => entry.Value.Number == double.Parse(excel, CultureInfo.InvariantCulture),
                "number" => isKept,
                "bool" => isKept || entry.Value == CellValue.Bool(excel == "TRUE"),
                "error" => isKept || new FormatContext(false, s_german) is var context && NumberFormat.General.Format(entry.Value, context).Text == excel,

                // A formula is typed with English names and commas in Sheets, so that some of Excel's German ones cannot be read.
                "formula" or "refused" => entry.Formula is not null || entry.Problem != FormulaProblem.None,
                "text" => s_englishWords.TryGetValue(typed, out var word) && code == "General" ? entry.Value == word : entry.Formula is null && entry.Value == CellValue.Str(excel),
                _ => false,
            };
            isRight &= kind != "refused" || (entry.Problem != FormulaProblem.None && entry.Formula is null);
            if (!isRight)
            {
                problems.Add($"{line} is {entry}");
            }

            // What became a number is shown as it was typed, in the format the cell has then, or is so in the formula bar.
            if (entry.Value.Kind == CellKind.Number)
            {
                numbers++;
                if (!typed.Contains(':', StringComparison.Ordinal) && typed.Split('E')[0].TrimStart('-', '0', ',').Count(char.IsAsciiDigit) > 15)
                {
                    problems.Add($"{typed} has more digits than Excel keeps");
                }

                var format = NumberFormat.Parse(entry.NumberFormatCode ?? code);
                var form = new FormatContext(date1904, s_german);
                if (format.Format(entry.Value, form).Text.Trim(' ') != typed && (entry.NumberFormatCode is not null || format.EditText(entry.Value.Number, form) != typed))
                {
                    problems.Add($"{typed} is shown as something else");
                }

                if (entry.NumberFormatCode is not null && code != "General")
                {
                    problems.Add($"{typed} changes the format {code}");
                }
            }
        }

        Assert.True(problems.Count == 0, $"{problems.Count} of {lines.Length} entries:\n" + string.Join('\n', problems));
        Assert.True(lines.Length >= 618);
        Assert.True(numbers >= 170, $"Only {numbers} entries became numbers.");
        Assert.True(kept >= 150, $"Only {kept} entries are kept with a note.");
    }

    /// <summary>What Excel leaves a text and is no number for anybody has no note, or the note would be there for every second word.</summary>
    [Theory]
    [InlineData("abc")]
    [InlineData("192.168.1.1")]
    [InlineData("443-445")]
    [InlineData("80/443")]
    [InlineData("13-14")]
    [InlineData("5 kg")]
    [InlineData("+A1")]
    [InlineData("-A1")]
    [InlineData("@user name")]
    [InlineData(" =1+1")]
    [InlineData("=")]
    [InlineData("Montag")]
    [InlineData("")]
    public void AnOrdinaryTextHasNoNote(string typed)
    {
        var entry = Parse(typed);
        Assert.Equal((typed.Length == 0 ? default : CellValue.Str(typed), null, null, false), (entry.Value, entry.Formula, entry.NumberFormatCode, entry.KeptAsText));
    }

    [Theory]
    [InlineData("0443")]
    [InlineData("1-2")]
    [InlineData("3.4.10")]
    [InlineData("1.10")]
    [InlineData("1234567890123456")]
    [InlineData("4000123412341230")]
    [InlineData("1234567890123450")]
    [InlineData("1000000000000000")]
    [InlineData("-1000000000000000")]
    [InlineData("1.234.567.890.123.450")]
    [InlineData("1.000.000.000.000.000,00")]
    [InlineData("1000000000000000%")]
    [InlineData("1000000000000000 €")]
    [InlineData("1,000000000000000E+05")]
    [InlineData("1E5")]
    [InlineData("1,50")]
    [InlineData("+5")]
    [InlineData(" 5")]
    [InlineData("1:2")]
    [InlineData("16:9")]
    [InlineData("24.12.26")]
    [InlineData("WAHR")]
    [InlineData("#NV")]
    [InlineData("true")]
    [InlineData("24. Dezember 2026")]
    public void WhatWouldPrintBackOtherwiseIsKeptAsText(string typed) =>
        Assert.Equal(new TypedEntry(CellValue.Str(typed), null, null, true), Parse(typed));

    /// <summary>An id of 16 digits is one also when the last ones are 0, whatever the format of the cell is.</summary>
    [Fact]
    public void FifteenDigitsAreANumberAndSixteenAreNone()
    {
        Assert.Equal(new TypedEntry(CellValue.Num(123456789012345), null, null, false), Parse("123456789012345"));
        Assert.Equal(new TypedEntry(CellValue.Num(100000000000000), null, "#,##0", false), Parse("100.000.000.000.000"));
        Assert.Equal(new TypedEntry(CellValue.Num(0.000123456789012345), null, null, false), Parse("0,000123456789012345"));
        Assert.Equal(new TypedEntry(CellValue.Str("1234567890123450"), null, null, true), Parse("1234567890123450", "0"));
        Assert.Equal(new TypedEntry(CellValue.Str("1.234.567.890.123.450"), null, null, true), Parse("1.234.567.890.123.450", "#,##0"));
        Assert.Equal("dd.mm.yyyy hh:mm:ss.000", Parse("24.12.2026 09:05:07,123").NumberFormatCode);
    }

    [Theory]
    [InlineData("5%", 0.05, "0%")]
    [InlineData("1,1%", 0.011, "0.0%")]
    [InlineData("0,57%", 0.0057, "0.00%")]
    [InlineData("12,50%", 0.125, "0.00%")]
    [InlineData("5 %", 0.05, "0\\ %")]
    [InlineData("1.234%", 12.34, "#,##0%")]
    [InlineData("1.234", 1234, "#,##0")]
    [InlineData("1.234,50", 1234.5, "#,##0.00")]
    [InlineData("5 €", 5, "#,##0\\ \"€\";[Red]\\-#,##0\\ \"€\"")]
    [InlineData("1.234,50 €", 1234.5, "#,##0.00\\ \"€\";[Red]\\-#,##0.00\\ \"€\"")]
    [InlineData("5€", 5, "0\"€\"")]
    [InlineData("1E+05", 100000, "0E+00")]
    [InlineData("24.12.2026", 46380, "dd.mm.yyyy")]
    [InlineData("1.2.2026", 46054, "d.m.yyyy")]
    [InlineData("2026-12-24", 46380, "yyyy-mm-dd")]
    [InlineData("12:30", 0.52083333333333337, "h:mm")]
    [InlineData("9:05", 0.37847222222222221, "h:mm")]
    [InlineData("09:05", 0.37847222222222221, "hh:mm")]
    [InlineData("25:30", 1.0625, "[h]:mm")]
    [InlineData("24.12.2026 09:05", 46380.378472222219, "dd.mm.yyyy hh:mm")]
    [InlineData("24.1.2026", 46046, "dd.m.yyyy")]
    [InlineData("00:30", 0.020833333333333332, "hh:mm")]
    [InlineData("12:30:45,5", 0.52135995370370369, "h:mm:ss.0")]
    [InlineData("12:30,5", 0.0086863425925925927, "mm:ss.0")]
    [InlineData("1:30 PM", 0.5625, "h:mm AM/PM")]
    [InlineData("1 PM", 0.54166666666666663, "h AM/PM")]
    [InlineData("0 1/2", 0.5, "0 ?/?")]
    [InlineData("1 1/2", 1.5, "# ?/?")]
    [InlineData("1 5/16", 1.3125, "# ?/??")]
    public void AGeneralCellGetsTheFormatOfTheTypedForm(string typed, double value, string code) =>
        Assert.Equal(new TypedEntry(CellValue.Num(value), null, code, false), Parse(typed));

    /// <summary>Inferred: the Excel that was asked has German settings. The forms are the same with the other separators and the other order of a date.</summary>
    [Theory]
    [InlineData("1,234.5", 1234.5, "#,##0.0")]
    [InlineData("0.5", 0.5, null)]
    [InlineData("12.5%", 0.125, "0.0%")]
    [InlineData("$5", 5, "\"$\"#,##0_);[Red]\\(\"$\"#,##0\\)")]
    [InlineData("$1,234.50", 1234.5, "\"$\"#,##0.00_);[Red]\\(\"$\"#,##0.00\\)")]
    [InlineData("-$5", -5, "\"$\"0")]
    [InlineData("12/24/2026", 46380, "m/d/yyyy")]
    [InlineData("02/01/2026", 46054, "mm/dd/yyyy")]
    [InlineData("2026-12-24", 46380, "yyyy-mm-dd")]
    [InlineData("1:30 PM", 0.5625, "h:mm AM/PM")]
    [InlineData("12/24/2026 13:30", 46380.5625, "m/d/yyyy h:mm")]
    public void AmericanFormsAreReadInTheirWay(string typed, double value, string? code) =>
        Assert.Equal(new TypedEntry(CellValue.Num(value), null, code, false), Parse(typed, culture: s_american));

    [Theory]
    [InlineData("1.50")]
    [InlineData("0443")]
    [InlineData("1-2")]
    [InlineData("3/4/10")]
    [InlineData("24/12/2026")]
    [InlineData("1.234,50", false)]
    [InlineData("WAHR", false)]
    public void AmericanTextsAreKept(string typed, bool hasNote = true) =>
        Assert.Equal(new TypedEntry(CellValue.Str(typed), null, null, hasNote), Parse(typed, culture: s_american));

    /// <summary>Inferred, as no such Excel was asked. The patterns are written out, because the language data of .NET differs between the systems.</summary>
    [Theory]
    [InlineData("ja-JP", "yyyy/MM/dd", "2026/12/24", "yyyy/mm/dd")]
    [InlineData("ja-JP", "yyyy/MM/dd", "2026/02/01", "yyyy/mm/dd")]
    [InlineData("ja-JP", "yyyy/MM/dd", "2026/2/1", "yyyy/m/d")]
    [InlineData("zh-CN", "yyyy/M/d", "2026/12/24", "yyyy/m/d")]
    [InlineData("zh-CN", "yyyy/M/d", "2026/02/01", "yyyy/mm/dd")]
    [InlineData("zh-CN", "yyyy/M/d", "2026-02-01", "yyyy-mm-dd")]
    [InlineData("en-ZA", "yyyy/MM/dd", "2026/12/24", "yyyy/mm/dd")]
    [InlineData("en-ZA", "yyyy/MM/dd", "2026/12/24 9:05", "yyyy/mm/dd h:mm")]
    [InlineData("en-ZA", "yyyy/MM/dd", "2026-12-24", "yyyy-mm-dd")]
    [InlineData("sv-SE", "yyyy-MM-dd", "2026-12-24", "yyyy-mm-dd")]
    public void ADateThatBeginsWithTheYearIsReadInTheFormOfItsCulture(string name, string pattern, string typed, string code)
    {
        var culture = (CultureInfo)CultureInfo.GetCultureInfo(name).Clone();
        (culture.DateTimeFormat.ShortDatePattern, culture.DateTimeFormat.DateSeparator) = (pattern, pattern[4..5]);
        var entry = Parse(typed, culture: culture);
        Assert.Equal((CellKind.Number, code, false), (entry.Value.Kind, entry.NumberFormatCode, entry.KeptAsText));
        Assert.Equal(typed.Contains("12", StringComparison.Ordinal) ? 46380 : 46054, Math.Floor(entry.Value.Number));
        Assert.Equal(typed, NumberFormat.Parse(code).Format(entry.Value, new FormatContext(false, culture)).Text);
    }

    [Theory]
    [InlineData("'0443", "0443")]
    [InlineData("'=1+1", "=1+1")]
    [InlineData("'", "")]
    [InlineData("''", "'")]
    [InlineData("'24.12.2026", "24.12.2026")]
    public void AnApostropheMeansText(string typed, string text)
    {
        Assert.Equal(new TypedEntry(CellValue.Str(text), null, null, false), Parse(typed));
        Assert.Equal(new TypedEntry(CellValue.Str(text), null, null, false), Parse(typed, "@"));
    }

    [Theory]
    [InlineData("5")]
    [InlineData("=1+1")]
    [InlineData("TRUE")]
    [InlineData("24.12.2026")]
    public void ACellForTextsTakesEverythingAsText(string typed) =>
        Assert.Equal(new TypedEntry(CellValue.Str(typed), null, null, false), Parse(typed, "@"));

    /// <summary>A code that Sheets cannot show is no General one: what is typed must not take it away.</summary>
    [Fact]
    public void OnlyAGeneralCellGetsAFormat()
    {
        Assert.Equal(new TypedEntry(CellValue.Str("5%"), null, null, true), Parse("5%", "0.00"));
        Assert.Equal(new TypedEntry(CellValue.Str("5%"), null, null, true), Parse("5%", "General\" m\""));
        Assert.Equal(new TypedEntry(CellValue.Str("5%"), null, null, true), Parse("5%", new string('0', 300)));
        Assert.Equal(new TypedEntry(CellValue.Num(0.05), null, "0%", false), Parse("5%", "general"));
    }

    [Theory]
    [InlineData("=1+")]
    [InlineData("==1")]
    [InlineData("=(1")]
    [InlineData("=1)")]
    [InlineData("=SUMME(1;2)")]
    [InlineData("=1,5")]
    [InlineData("=\"HALF\"")]
    [InlineData("=HALF")]
    [InlineData("=LAMBDA(x,x+1)(1)")]
    [InlineData("=LAMBDA(x,x+1)")]
    [InlineData("=LET(f,LAMBDA(x,x),f(1))")]
    [InlineData("=LET(days,LAMBDA(x,x),days(1))")]
    [InlineData("=MAP(A1:A3,_xlfn.lambda(x,x))")]
    [InlineData("=LET(f,1,F(1))")]
    public void AFormulaThatDoesNotParseIsRefused(string typed)
    {
        // Half of a character that has two, which an attribute cannot hold.
        typed = typed.Replace("HALF", "\uD800", StringComparison.Ordinal);
        var book = Sample();
        var (marks, styles) = (book.Marks(), StylesOf(book));

        var entry = Parse(typed);
        Assert.Equal((FormulaProblem.Syntax, null), (entry.Problem, entry.Formula));
        Assert.Equal(EditRefusal.BadFormula, Enter(book, "A1", typed).Refusal);

        Assert.Equal((marks, styles), (book.Marks(), StylesOf(book)));
        AssertSame(Sample().Workbook, book.Workbook);
    }

    /// <summary>Whatever is typed, in any language: it is shown as it was typed, or is the text that was typed. A wrong date can only come from a form nobody thought of.</summary>
    [Theory]
    [InlineData("de-DE")]
    [InlineData("en-US")]
    [InlineData("fr-CH")]
    [InlineData("ja-JP")]
    [InlineData("ar-SA")]
    [InlineData("cs-CZ")]
    [InlineData("")]
    public void RandomEntriesAreShownAsTheyWereTyped(string name)
    {
        string[] parts = ["0", "1", "2", "9", "12", "24", "30", "2026", "1900", "00", ".", ",", ":", "/", "-", " ", "%", "E+", "E", "€", "$", "AM", " PM", "'", "(", ")", "+", "Mai", "\u00A0", "\uD800", "\0", "\n"];
        string[] codes = ["General", "0.00", "0%", "yyyy-mm-dd", "hh:mm", "# ?/?", "#,##0.00\\ \"€\"", "@", "\"x"];
        var culture = CultureInfo.GetCultureInfo(name);
        var random = new Random(4242);
        var numbers = 0;
        for (var i = 0; i < 20_000; i++)
        {
            var typed = string.Concat(Enumerable.Range(0, random.Next(1, 8)).Select(_ => parts[random.Next(parts.Length)]));
            var code = codes[random.Next(codes.Length)];
            var date1904 = random.Next(2) == 0;
            var entry = Parse(typed, code, culture, date1904);
            if (entry.Value.Kind == CellKind.Text)
            {
                Assert.Equal(typed[0] == '\'' ? typed[1..] : typed, entry.Value.Text);
                continue;
            }

            numbers++;
            var format = NumberFormat.Parse(entry.NumberFormatCode ?? code);
            var form = new FormatContext(date1904, culture);
            Assert.True(entry.NumberFormatCode is null || code == "General");
            Assert.Contains(typed, new[] { format.Format(entry.Value, form).Text.Trim(' '), format.EditText(entry.Value.Number, form) });
        }

        Assert.True(numbers >= 500, $"Only {numbers} entries became numbers.");
    }

    [Fact]
    public void AFormulaIsEnteredInItsFileForm()
    {
        var book = Sample();
        Done(Enter(book, "J1", "=sum(a1:a3)"));
        Done(Enter(book, "J2", "=xlookup(1,A1:A3,A1:A3)"));
        Done(Enter(book, "J3", "= 1+1"));
        book.Run();
        Assert.Equal(("SUM(A1:A3)", "_xlfn.XLOOKUP(1,A1:A3,A1:A3)", " 1+1"), (book.FormulaOf("J1"), book.FormulaOf("J2"), book.FormulaOf("J3")));
        Assert.Equal((6, 2), (book["J1"].Number, book["J3"].Number));
    }

    /// <summary>A newer function without its prefix is #NAME? in Excel (probed), also one that Sheets does not calculate.</summary>
    [Fact]
    public void ANewerFunctionThatSheetsDoesNotCalculateHasItsPrefix()
    {
        var book = Sample();
        Done(Enter(book, "J1", "=stdev.s(A1:A3)+median(A1:A3)"));
        Assert.Equal("_xlfn.STDEV.S(A1:A3)+MEDIAN(A1:A3)", book.FormulaOf("J1"));
    }

    /// <summary>Excel makes #REF! of "Table1[@one]" in a file and does not open one that names a link it has not (probed).</summary>
    [Theory]
    [InlineData("=SUM(Table1[one])", true)]
    [InlineData("=SUM(table1[ONE])", true)]
    [InlineData("=SUM(Table1[])", true)]
    [InlineData("=SUM(Table1[#All])", true)]
    [InlineData("=SUM(Table1[[#Headers],[one]:[two]])", true)]
    [InlineData("=Table1[[#This Row],[one]]*2", true)]
    [InlineData("=Table1[@one]*2", false)]
    [InlineData("=Table1[@]", false)]
    [InlineData("=[@one]*2", false)]
    [InlineData("=[one]", false)]
    [InlineData("=SUM(Table1[three])", false)]
    [InlineData("=SUM(Table1[[one],[three]])", false)]
    [InlineData("=SUM(Table1[#Nothing])", false)]
    [InlineData("=SUM(Table2[one])", false)]
    [InlineData("=Sheet1!Table1[one]", false)]
    [InlineData("=[1]Sheet1!A1", false)]
    [InlineData("=[Book.xlsx]Sheet1!A1", false)]
    [InlineData("='C:\\[Book.xlsx]Sheet 1'!A1", false)]
    [InlineData("=[0]!foo", true)]
    [InlineData("=SUM(Nope:Other!A1)", false)]
    public void AReferenceThatAFileCannotHoldAsTypedIsRefused(string typed, bool isTaken)
    {
        using var file = FullFile();
        var book = new EditBook(file.Workbook);
        var marks = book.Marks();
        var outcome = Enter(book, "P1", typed);
        Assert.Equal(isTaken ? EditRefusal.None : EditRefusal.BadFormula, outcome.Refusal);
        Assert.Equal(isTaken, marks != book.Marks());
    }

    [Theory]
    [InlineData("=[1]Sheet1!A1", true)]
    [InlineData("='[2]Sheet 1'!A1", true)]
    [InlineData("=[3]Sheet1!A1", false)]
    public void AReferenceToAnotherWorkbookNeedsItsLink(string typed, bool isTaken)
    {
        var book = Sample();
        book.Workbook.Unknown.Elements.Add(new UnknownElement(
            "externalReferences",
            "<externalReferences xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" xmlns:r=\"r\"><externalReference r:id=\"a\"/><externalReference r:id=\"b\"/></externalReferences>"));
        Assert.Equal(isTaken ? EditRefusal.None : EditRefusal.BadFormula, Enter(book, "P1", typed).Refusal);
    }

    [Fact]
    public void AValueAndItsFormatAreOneStep()
    {
        var book = Sample();
        var outcome = Enter(book, "J1", "12,50%");
        Assert.Equal((EditRefusal.None, false, 1), (outcome.Refusal, outcome.KeptAsText, book.Editor.HistorySteps));
        Assert.Equal((CellValue.Num(0.125), "0.00%"), (book["J1"], CodeOf(book, "J1")));

        Done(book.Editor.Undo());
        Assert.Equal((default, 0), (book["J1"], book.StyleOf("J1")));
        Assert.False(book.Sheet.Cells.Contains(0, 9));

        Done(book.Editor.Redo());
        Assert.Equal((CellValue.Num(0.125), "0.00%"), (book["J1"], CodeOf(book, "J1")));
    }

    [Fact]
    public void AnEntryKeepsTheRestOfTheStyle()
    {
        var book = Sample();
        Done(Enter(book, "F1", "24.12.2026"));
        Done(Enter(book, "A7", "5%"));
        var formats = book.Workbook.Styles.CellFormats;
        Assert.Equal((formats[Red].FontId, "dd.mm.yyyy"), (formats[book.StyleOf("F1")].FontId, CodeOf(book, "F1")));
        Assert.NotEqual(Red, book.StyleOf("F1"));
        Assert.Equal((CellValue.Num(0.05), "0%"), (book["A7"], CodeOf(book, "A7")));

        // The cell takes a number in that format, and what has no form there stays a text.
        Done(Enter(book, "F1", "25.12.2026"));
        Assert.Equal(CellValue.Num(46381), book["F1"]);
        Assert.True(Enter(book, "F1", "5%").KeptAsText);
        Assert.Equal((CellValue.Str("5%"), "dd.mm.yyyy"), (book["F1"], CodeOf(book, "F1")));
    }

    /// <summary>The mark says that a text was typed behind an apostrophe. With a number it says nothing.</summary>
    [Fact]
    public void ANumberTakesTheMarkOfAQuotedTextAway()
    {
        var book = Sample();
        var quoted = book.Workbook.Styles.AddCellFormat(new CellFormat(0, 0, 0, 0, 0, "<xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\" quotePrefix=\"1\"/>"));
        Done(book.Style("J1:J5", quoted));
        Done(Enter(book, "J1", "5"));
        Done(Enter(book, "J2", "5%"));
        Done(Enter(book, "J3", "TRUE"));
        Done(Enter(book, "J4", "0443"));

        string XmlOf(string cell) => book.Workbook.Styles.CellFormats[book.StyleOf(cell)].Xml;
        Assert.DoesNotContain("quotePrefix", XmlOf("J1") + XmlOf("J2") + XmlOf("J3"), StringComparison.Ordinal);
        Assert.Equal(("General", "0%"), (CodeOf(book, "J1"), CodeOf(book, "J2")));
        Assert.Equal((quoted, quoted), (book.StyleOf("J4"), book.StyleOf("J5")));
        Assert.DoesNotContain("applyNumberFormat", XmlOf("J1"), StringComparison.Ordinal);

        // One step, and the mark is there again.
        for (var i = 0; i < 4; i++)
        {
            Done(book.Editor.Undo());
        }

        Assert.Equal((quoted, CellKind.Empty), (book.StyleOf("J1"), book["J1"].Kind));

        // Without room for another format the number goes in with the mark.
        while (book.Workbook.Styles.CellFormats.Count < XlsxLimits.Default.MaxCellFormats)
        {
            book.Workbook.Styles.AddCellFormat(new CellFormat(0, 0, 0, 0, 0, "<xf fontId=\"0\" quotePrefix=\"1\" applyFont=\"1\"/>"));
        }

        Done(book.Style("J5", book.Workbook.Styles.CellFormats.Count - 1));
        Done(Enter(book, "J5", "5"));
        Assert.Equal((5, book.Workbook.Styles.CellFormats.Count - 1), (book["J5"].Number, book.StyleOf("J5")));
    }

    [Fact]
    public void EqualEntriesShareOneFormat()
    {
        var book = Sample();
        Done(Enter(book, "J1", "5%"));
        var styles = StylesOf(book);
        Done(Enter(book, "J2", "6%"));
        Assert.Equal((styles, book.StyleOf("J1")), (StylesOf(book), book.StyleOf("J2")));
        Assert.Empty(book.Workbook.Styles.NumberFormats);
    }

    /// <summary>Excel shows the built-in formats of a day and a time in the form of its language, so that German Excel had 09:05 for 9:05 (probed).</summary>
    [Theory]
    [InlineData("9:05", "h:mm")]
    [InlineData("9:05:07", "h:mm:ss")]
    [InlineData("24.12.2026", "dd.mm.yyyy")]
    [InlineData("5 €", "#,##0\\ \"€\";[Red]\\-#,##0\\ \"€\"")]
    public void AFormThatDependsOnALanguageHasItsOwnCode(string typed, string code)
    {
        var book = Sample();
        Done(Enter(book, "J1", typed));
        Assert.Equal(code, Assert.Single(book.Workbook.Styles.NumberFormats).Value);
        Assert.Equal(code, CodeOf(book, "J1"));
    }

    [Fact]
    public void TheNoteComesWithTheOutcome()
    {
        var book = Sample();
        var outcome = Enter(book, "J1", "0443");
        Assert.Equal((EditRefusal.None, true), (outcome.Refusal, outcome.KeptAsText));
        Assert.Equal(CellValue.Str("0443"), book["J1"]);
        var again = Enter(book, "J1", "0443");
        Assert.Equal((EditRefusal.Nothing, false), (again.Refusal, again.KeptAsText));
        Assert.False(Enter(book, "J2", "'0443").KeptAsText);
        Assert.False(Enter(book, "J3", "abc").KeptAsText);
    }

    [Fact]
    public void AnEmptyEntryEmptiesTheCell()
    {
        var book = Sample();
        Done(Enter(book, "A1", ""));
        Assert.Equal((CellKind.Empty, null), (book["A1"].Kind, book.FormulaOf("A1")));
        Assert.Equal(EditRefusal.Nothing, Enter(book, "J1", "").Refusal);
    }

    [Theory]
    [InlineData("D2", "5%", EditRefusal.PartOfArray)]
    [InlineData("H2", "5%", EditRefusal.Nothing)]
    public void ARefusedEntryLeavesNoFormatBehind(string cell, string typed, EditRefusal refusal)
    {
        var book = Sample();
        var (marks, styles) = (book.Marks(), StylesOf(book));
        Assert.Equal(refusal, Enter(book, cell, typed).Refusal);
        Assert.Equal((marks, styles), (book.Marks(), StylesOf(book)));
    }

    /// <summary>The history refuses an edit only after it was made, so the formats are there by then.</summary>
    [Fact]
    public void AnEntryThatDoesNotFitTheHistoryLeavesNoFormatBehind()
    {
        var book = Sample(new EditOptions(MaxBytes: 1));
        var (marks, styles) = (book.Marks(), StylesOf(book));
        Assert.Equal(EditRefusal.DoesNotFitHistory, Enter(book, "J1", "12,345 €").Refusal);
        Assert.Equal((marks, styles), (book.Marks(), StylesOf(book)));
        AssertSame(Sample().Workbook, book.Workbook);
    }

    // What a user gets who was told that the text was kept, and wants the number.
    [Theory]
    [InlineData("1,50", 1.5)]
    [InlineData("0443", 443)]
    [InlineData("-007", -7)]
    [InlineData("0,10", 0.1)]
    [InlineData("01%", 0.01)]
    [InlineData("1 2/4", 1.5)]
    [InlineData("1000000000000000", 1e15)]
    public void ConvertGivesTheNumberThatWasTyped(string typed, double number)
    {
        var book = Sample();
        Assert.True(Enter(book, "J1", typed).KeptAsText);
        var steps = book.Editor.HistorySteps;

        var outcome = Convert(book, "J1", typed);

        Assert.Equal((EditRefusal.None, false), (outcome.Refusal, outcome.KeptAsText));
        Assert.Equal((CellValue.Num(number), "General", steps + 1), (book["J1"], CodeOf(book, "J1"), book.Editor.HistorySteps));
        Done(book.Editor.Undo());
        Assert.Equal(CellValue.Str(typed), book["J1"]);
    }

    // A date is no number that somebody typed, and one with more digits than Excel keeps would become another one.
    [Theory]
    [InlineData("3.4.10")]
    [InlineData("24.12.26")]
    [InlineData("24.12.2026")]
    [InlineData("2/4")]
    [InlineData("1:2")]
    [InlineData("1.5")]
    [InlineData("1234567890123456")]
    [InlineData("0,12345678901234567")]
    [InlineData("WAHR")]
    [InlineData("TRUE")]
    [InlineData("#N/A")]
    [InlineData("abc")]
    [InlineData("'0443")]
    [InlineData("=1+1")]
    [InlineData("")]
    public void WhatIsNoNumberIsNotConverted(string typed)
    {
        var book = Sample();
        Done(book.Set("J1", "before"));
        var marks = book.Marks();

        Assert.Equal(EditRefusal.Nothing, Convert(book, "J1", typed).Refusal);
        Assert.Equal((marks, CellValue.Str("before")), (book.Marks(), book["J1"]));
    }

    [Fact]
    public void ConvertReadsTheNumberInTheLanguageItWasTypedIn()
    {
        var book = Sample();
        Done(book.Editor.EnterNumber(Nth(0), At("J1"), "1.50", s_american));
        Assert.Equal(CellValue.Num(1.5), book["J1"]);
    }

    // The format of the cell stays, but not the mark that says its text was typed behind an apostrophe. A cell for texts takes no number.
    [Fact]
    public void ConvertKeepsTheFormatOfTheCell()
    {
        var book = Sample();
        var styles = book.Workbook.Styles;
        var day = styles.AddCellFormat(new CellFormat(14, 1, 0, 0, 0, "<xf numFmtId=\"14\" fontId=\"1\" fillId=\"0\" borderId=\"0\" xfId=\"0\" quotePrefix=\"1\"/>"));
        var text = styles.AddCellFormat(new CellFormat(49, 0, 0, 0, 0, "<xf numFmtId=\"49\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\"/>"));
        Done(book.Style("J1", day));
        Done(book.Style("J2", text));

        Done(Convert(book, "J1", "0443"));
        Assert.Equal(EditRefusal.Nothing, Convert(book, "J2", "0443").Refusal);

        var now = styles.CellFormats[book.StyleOf("J1")];
        Assert.Equal((CellValue.Num(443), 14, 1), (book["J1"], now.NumberFormatId, now.FontId));
        Assert.DoesNotContain("quotePrefix", now.Xml, StringComparison.Ordinal);
        Assert.Equal((default, text), (book["J2"], book.StyleOf("J2")));
    }

    [Fact]
    public void ConvertIsRefusedWhereAnEntryIs()
    {
        var book = Sample();
        book.Workbook.AddSheet("Unread").IsLoaded = false;
        Assert.Equal(EditRefusal.SheetNotLoaded, book.Editor.EnterNumber(book.Workbook.Sheets[^1].Id, At("A1"), "0443", s_german).Refusal);
        Assert.Throws<ArgumentNullException>(() => book.Editor.EnterNumber(Nth(0), At("A1"), null!, s_german));
        Assert.Throws<ArgumentNullException>(() => book.Editor.EnterNumber(Nth(0), At("A1"), "1", null!));
    }

    [Fact]
    public void AFullTableOfFormatsRefusesANewOne()
    {
        var book = Sample();
        while (book.Workbook.Styles.CellFormats.Count < XlsxLimits.Default.MaxCellFormats)
        {
            book.Workbook.Styles.AddCellFormat(new CellFormat(0, 0, 0, 0, 0, "<xf/>"));
        }

        var (marks, styles) = (book.Marks(), StylesOf(book));
        Assert.Equal(EditRefusal.TooLarge, Enter(book, "J1", "5%").Refusal);
        Assert.Equal((marks, styles), (book.Marks(), StylesOf(book)));
        Done(Enter(book, "J1", "5"));
    }

    [Fact]
    public void TheLimitsOfExcelHold()
    {
        var book = Sample();
        Done(Enter(book, "J1", new string('a', 32_767)));
        Done(Enter(book, "J1", "'" + new string('0', 32_767)));
        Assert.Equal(EditRefusal.TooLarge, Enter(book, "J1", new string('0', 32_768)).Refusal);
        Done(Enter(book, "J2", "=" + new string('+', 8_190) + "1"));
        Assert.Equal(EditRefusal.TooLarge, Enter(book, "J2", "=" + new string('+', 8_191) + "1").Refusal);
    }

    [Fact]
    public void ACalculatorKnowsOfAnEntry()
    {
        var book = Sample();
        Done(Enter(book, "A8", "1.000"));
        book.Run();
        Assert.Equal(1028, book["E2"].Number);
        Assert.Equal(0, book.Editor.Failures);
    }

    [Fact]
    public async Task EntriesSurviveASave()
    {
        string[] entries = ["5%", "12,50 €", "24.12.2026", "9:05", "1 1/2", "1E+05", "0443", "'=1+1", "TRUE", "#N/A", "1.234,5", "=SUM(A1:A2)", "24.12.2026 09:05", "5"];
        using var folder = new TempFolder();
        using var file = FullFile();
        var book = new EditBook(file.Workbook);
        for (var row = 0; row < entries.Length; row++)
        {
            Done(book.Editor.Enter(Nth(0), new CellRef(40 + row, 3), entries[row], s_german));
        }

        var path = Path.Combine(folder.Path, "entries.xlsx");
        await file.SaveAsync(path, new XlsxSaveOptions(CachedValues: CachedValues.NotCurrent), TestContext.Current.CancellationToken);
        using var saved = XlsxFile.Open(path);
        saved.ReadAll(TestContext.Current.CancellationToken);
        AssertSame(file.Workbook, saved.Workbook);

        // The same format after a save is still the same one.
        var count = file.Workbook.Styles.CellFormats.Count;
        Done(book.Editor.Enter(Nth(0), new CellRef(60, 3), "6%", s_german));
        Assert.Equal(count, file.Workbook.Styles.CellFormats.Count);
        Assert.All(file.Workbook.Styles.CellFormats.Skip(3), format => Assert.Contains("applyNumberFormat=\"1\"", format.Xml, StringComparison.Ordinal));
    }

    [Fact]
    public void AWorkbookWithoutFormatsKeepsItsDefaultOne()
    {
        var book = new EditBook(new Workbook());
        book.Workbook.AddSheet("Sheet1");
        Done(Enter(book, "A1", "5%"));
        Assert.Equal((2, 1, "0%"), (book.Workbook.Styles.CellFormats.Count, book.StyleOf("A1"), CodeOf(book, "A1")));
        Assert.Equal(0, book.Workbook.Styles.CellFormats[0].NumberFormatId);
    }
}
