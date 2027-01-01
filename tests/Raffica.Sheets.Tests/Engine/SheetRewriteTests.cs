using System.Text.RegularExpressions;
using Raffica.Sheets.Engine.Formulas;
using Raffica.Sheets.Model;
using Raffica.TestSupport;
using Xunit;

namespace Raffica.Sheets.Tests.Engine;

/// <summary>
/// What a renamed or deleted sheet makes of the references of a formula, compared with what Excel makes of them (testdata/sheets-manage, written by
/// tools/excel-edit-probe.ps1 -Sheets).
/// </summary>
public sealed partial class SheetRewriteTests
{
    private static readonly HashSet<string> s_none = [];
    private static readonly HashSet<string> s_tables = ["Table_D"];

    /// <summary>The formulas and names of the file that Excel was asked for: what was done to which sheet, the set of the formula, and the formula before and after.</summary>
    private static (string Kind, string Sheet, string To, string Set, string Before, string After)[] Answers { get; } =
    [
        .. File.ReadAllLines(Path.Combine(TestData.Root, "testdata", "sheets-manage", "excel.tsv"))
            .Select(line => line.Split('\t'))
            .Where(f => f[1] is "formula" or "name" && (f[0].StartsWith("rename/", StringComparison.Ordinal) || f[0].StartsWith("delete/", StringComparison.Ordinal)))
            .Select(f => (Case: f[0].Split('/'), Before: f[2], After: f[3]))
            .Select(f => (f.Case[0], f.Case[1], f.Case[2], f.Case[3].Split(' ')[0], f.Before, f.After)),
    ];

    private static string Renamed(string formula, string to, string from = "Data")
    {
        Assert.True(ReferenceRewrite.TryRenameSheet(formula, from, to, out var result), "The formula was refused.");
        return result;
    }

    private static string Removed(string formula, string name = "Data")
    {
        Assert.True(ReferenceRewrite.TryRemoveSheet(formula, name, s_tables, out var result), "The formula was refused.");
        return result;
    }

    /// <summary>The sheets in front of a reference over several sheets, as they are written: "A:B!" or "'A:C'!".</summary>
    [GeneratedRegex("'(?:[^':]|'')+:(?:[^']|'')+'!|[\\p{L}_][\\p{L}\\p{N}_]*:[\\p{L}_][\\p{L}\\p{N}_]*!", RegexOptions.CultureInvariant)]
    private static partial Regex Spans();

    private static string SpansOf(string formula) => string.Join(' ', Spans().Matches(formula).Select(match => match.Value));

    [Fact]
    public void RewritesAsExcelDid()
    {
        var problems = new List<string>();
        var known = new SortedDictionary<string, int>(StringComparer.Ordinal);
        foreach (var (kind, sheet, to, set, before, after) in Answers)
        {
            var isDone = kind == "rename"
                ? ReferenceRewrite.TryRenameSheet(before, sheet, to, out var result)
                : ReferenceRewrite.TryRemoveSheet(before, sheet, sheet == "Data" ? s_tables : s_none, out result);
            if (isDone && result == after)
            {
                continue;
            }

            // testdata/sheets-manage/README.md says more about each.
            var why = !isDone ? (result == before && SpansOf(before) != SpansOf(after) ? "refused: an end of a reference over several sheets" : null)
                : set == "local" && kind == "delete" && result == after.Replace("[0]!", "", StringComparison.Ordinal) ? "a name of the deleted sheet without [0]!"
                : to is "XFE1" or "\u00BD" or "\U0001F600" && result == after.Replace(to + "!", $"'{to}'!", StringComparison.Ordinal) ? "quotes Excel leaves out"
                : null;
            if (why is null)
            {
                problems.Add($"{kind} {sheet} {to}: {before} -> {(isDone ? result : "refused")}, Excel: {after}");
            }
            else
            {
                known[why] = known.GetValueOrDefault(why) + 1;
            }
        }

        Assert.True(problems.Count == 0, $"{problems.Count} of {Answers.Length}:\n{string.Join('\n', problems.Take(60))}");
        Assert.Equal(764, Answers.Length);
        Assert.Equal(
            ["5 a name of the deleted sheet without [0]!", "12 quotes Excel leaves out", "99 refused: an end of a reference over several sheets"],
            known.Select(k => $"{k.Value} {k.Key}"));
    }

    [Fact]
    public void AnEndOfAReferenceOverSheetsIsFound()
    {
        // Excel writes such a reference again exactly when one of its ends is renamed or deleted.
        var spans = Answers.Where(answer => SpansOf(answer.Before).Length > 0).ToArray();
        Assert.Contains(spans, answer => answer.Set == "span");
        Assert.All(spans, answer => Assert.Equal(SpansOf(answer.Before) != SpansOf(answer.After), ReferenceRewrite.IsEndOfSpan(answer.Before, answer.Sheet)));
        Assert.All(Answers.Except(spans), answer => Assert.False(ReferenceRewrite.IsEndOfSpan(answer.Before, answer.Sheet)));
    }

    [Theory]
    [InlineData("A:C!A1", "A", true)]
    [InlineData("A:C!A1", "c", true)]
    [InlineData("A:C!A1", "B", false)]
    [InlineData("SUM(1,'a:C'!$A:$A)", "A", true)]
    [InlineData("SUM('O''Brien:My Sheet'!A1)", "O'Brien", true)]
    [InlineData("SUM('O''Brien:My Sheet'!A1)", "my sheet", true)]
    [InlineData("SUM('O''Brien:My Sheet'!A1)", "Brien", false)]
    [InlineData("'\u00BD:C'!A1+\u00BD:C!A1", "\u00BD", true)]
    [InlineData("SUM(A!A1:'C'!B2)", "A", false)]
    [InlineData("SUM(A!A1:B2,C!A1)", "A", false)]
    [InlineData("SUM(A1:C!B2)", "C", false)]
    [InlineData("\"A:C!A1\"", "A", false)]
    [InlineData("[1]A:C!A1+'[1]A:C'!A1", "A", false)]
    [InlineData("[0]A:C!A1", "A", true)]
    [InlineData("'[0]A:C'!A1", "C", true)]
    [InlineData("SUM(A:C!A1", "A", true)]
    [InlineData("2024:Last!A1", "2024", true)]
    [InlineData("SUM(A:C!A1", "Data", false)]
    [InlineData("SUM(A:'C'!A1)", "a", true)] // Only the second has quotes: Excel was not asked what that is.
    [InlineData("SUM(A:'C'!A1)", "C", true)]
    [InlineData("SUM(A:'C'!A1)", "B", false)]
    [InlineData("'A':'C'!A1", "A", true)]
    [InlineData("SUM(Last!x:'C'!A1)", "C", false)]
    public void AnEndIsFoundHoweverItIsWritten(string formula, string name, bool isEnd) => Assert.Equal(isEnd, ReferenceRewrite.IsEndOfSpan(formula, name));

    [Theory]
    [InlineData("[1]data!A1")]
    [InlineData("'[1]data'!A1+[1]data!local_name")]
    [InlineData("SUM([1]data:Last!A1,'[1]A:data'!A1)")]
    [InlineData("SUM([1]!Table_D[h1])+[1]!Table_D")]
    [InlineData("'C:\\data\\[data.xlsx]data'!A1")]
    [InlineData("INDIRECT(\"data!A1\")")]
    [InlineData("HYPERLINK(\"#'Data'!A1\",\"it's Data!A1\")")]
    [InlineData("Last!A1+database!A1+'Data '!A1+'my Data'!A1")]
    [InlineData("Last!#REF!+#REF!+Last!local_name+[0]!local_name")]
    [InlineData("SUM(A:C!A1)+SUM('Last:My Sheet'!A1)")]
    [InlineData("A1+data+SUM(Table_D2[h1])+Table2[[#Data],[data!A1]]")]
    [InlineData("SUM( a1 , $b$2:c3 )")]
    public void OtherWorkbooksAndTextsAreLeft(string formula)
    {
        Assert.Same(formula, Renamed(formula, "New one"));
        Assert.Same(formula, Removed(formula));
    }

    /// <summary>Names that a formula holds only in quotes, or that are like something else. Each is read again and is the sheet itself.</summary>
    [Theory]
    [InlineData("My Sheet", "'My Sheet'!")]
    [InlineData("A1", "'A1'!")]
    [InlineData("R1C1", "'R1C1'!")]
    [InlineData("2024", "'2024'!")]
    [InlineData("O'Brien", "'O''Brien'!")]
    [InlineData("C", "'C'!")]
    [InlineData("true", "'true'!")]
    [InlineData("a!b", "'a!b'!")]
    [InlineData("'", "''''!")]
    [InlineData("\"", "'\"'!")]
    [InlineData("#REF!", "'#REF!'!")]
    [InlineData("a\u0001\nb", "'a\u0001\nb'!")]
    [InlineData("\U0001F600", "'\U0001F600'!")]
    [InlineData("\u20AC", "'\u20AC'!")]
    [InlineData("\u00DCber_1.x", "\u00DCber_1.x!")]
    public void ARenamedSheetIsQuotedWhenItHasToBe(string name, string prefix)
    {
        var workbook = new Workbook();
        workbook.AddSheet("Last");
        var sheet = workbook.AddSheet(name);
        workbook.Names.Add(new DefinedName("local_name", sheet.Id, prefix + "$A$1", false, []));

        var written = Renamed("SUM(Data!A1:B2,'data'!$C:$C,DATA!3:3)+Data!local_name+Last!A1+-Data!A1%", name);
        Assert.Equal($"SUM({prefix}A1:B2,{prefix}$C:$C,{prefix}3:3)+{prefix}local_name+Last!A1+-{prefix}A1%", written);
        var tree = new TreeCache(workbook).Of(Nth(0), default, written);
        Assert.Equal(NotSupported.None, tree.NotSupported);
        Assert.Equal([1, 1, 1, 1, 0, 1], tree.References.Select(reference => NumberOf(reference.Sheet)));
        Assert.Equal("SUM(Data!A1:B2,Data!$C:$C,Data!3:3)+Data!local_name+Last!A1+-Data!A1%", Renamed(written, "Data", from: name));
    }

    [Theory]
    [InlineData("data!a1+ 'Data'!$b2 :C3", "DATA!a1+ DATA!$b2 :C3")]
    [InlineData("DATA!A1+'DATA'!A1+Last!A1", "DATA!A1+'DATA'!A1+Last!A1")]
    [InlineData("SUM(Data!A1:Data!B2)", "SUM(DATA!A1:'DATA'!B2)")]
    [InlineData("Data!#REF!+Data!#REF!$A$1", "DATA!#REF!+DATA!#REF!$A$1")]
    public void OnlyTheSheetIsWrittenAgain(string formula, string expected) => Assert.Equal(expected, Renamed(formula, "DATA"));

    [Fact]
    public void ASheetBehindAColonIsAlwaysQuoted()
    {
        Assert.Equal("SUM(INDEX(Last!A:A,1):'Plain'!A1)", Renamed("SUM(INDEX(Last!A:A,1):'Data'!A1)", "Plain"));
        Assert.Equal("SUM(INDEX(Last!A:A,1):#REF!)", Removed("SUM(INDEX(Last!A:A,1):'Data'!A1)"));

        // A name of LET is no sheet, whatever it is called.
        Assert.Equal("_xlfn.LET(_xlpm.x,A1,SUM(_xlpm.x:'Plain'!B2))", Renamed("_xlfn.LET(_xlpm.x,A1,SUM(_xlpm.x:'Data'!B2))", "Plain"));
    }

    [Theory]
    [InlineData("SUM( Data!a1 , data!B:B )", "SUM( #REF! , #REF! )")]
    [InlineData("Data!#REF!$A$1:$B$2+'Data'!#REF!", "#REF!+#REF!")]
    [InlineData("Data!local_name+'Data'!Other.Name+local_name", "local_name+Other.Name+local_name")]
    [InlineData("table_d[h1]+ROWS(TABLE_D)+Table_E[h1]", "#REF!+ROWS(#REF!)+Table_E[h1]")]
    [InlineData("Data!Table_D", "#REF!")]
    [InlineData("Table_D[[#This Row],[a']b]]*[@h1]", "#REF!*[@h1]")]
    [InlineData("Data!$A:$B,Last!$1:$1", "#REF!,Last!$1:$1")]
    public void AReferenceToARemovedSheetIsGoneAsAWhole(string formula, string expected) => Assert.Equal(expected, Removed(formula));

    /// <summary>What cannot follow, or could mean something else afterwards.</summary>
    [Theory]
    [InlineData("SUM(Data:Last!A1)")]
    [InlineData("SUM('A:data'!A1)+Data!A1")]
    [InlineData("SUM(Data:'Last'!A1)")] // Two sheets, or a name and a cell.
    [InlineData("SUM(Last:'Data'!A1)")]
    [InlineData("SUM(data : 'Last'!A1)")]
    [InlineData("SUM(x:Data:'Last'!A1)")]
    [InlineData("SUM('Data':'Last'!A1)")]
    [InlineData("[0]Data!A1")]
    [InlineData("'[0]data'!A1")]
    [InlineData("SUM([0]A:Data!A1)")]
    [InlineData("SUM(Data!Table_D[h1])")]
    [InlineData("Data!my_lambda(1)")]
    [InlineData("SUM(Data!A1")]
    [InlineData("")]
    public void WhatCannotFollowIsRefused(string formula)
    {
        Assert.False(ReferenceRewrite.TryRenameSheet(formula, "Data", "New one", out var result));
        Assert.Same(formula, result);
        Assert.False(ReferenceRewrite.TryRemoveSheet(formula, "Data", s_tables, out result));
        Assert.Same(formula, result);
    }

    /// <summary>A sheet whose name is a cell, a number or a logical word may be the first of two when only the second has quotes.</summary>
    [Theory]
    [InlineData("SUM(Q1:'Q4'!A1)", "Q1")]
    [InlineData("SUM(q1 : 'Q4'!A1)", "Q1")]
    [InlineData("SUM(A1:Q1:'Q4'!A1)", "Q1")]
    [InlineData("SUM(Last!A1:Q1:'Q4'!A1)", "Q1")]
    [InlineData("SUM(A:C:'Last'!A1)", "C")]
    [InlineData("SUM(1:2024:'Last'!A1)", "2024")]
    [InlineData("SUM(2024:'Last'!A1)", "2024")]
    [InlineData("SUM(1.5:'Last'!A1)", "1.5")]
    [InlineData("SUM(1E5:'Last'!A1)", "1E5")]
    [InlineData("SUM(1a:'Last'!A1)", "1a")]
    [InlineData("SUM(TRUE:'Last'!A1)", "TRUE")]
    [InlineData("SUM(false:'Last'!A1)", "FALSE")]
    [InlineData("SUM(R1C1:'Last'!A1)", "R1C1")]
    [InlineData("SUM(\u00BD:'Last'!A1)", "\u00BD")]
    public void ACellLikeSheetInFrontOfAQuotedOneIsRefused(string formula, string name)
    {
        Assert.False(ReferenceRewrite.TryRenameSheet(formula, name, "New one", out var result));
        Assert.Same(formula, result);
        Assert.False(ReferenceRewrite.TryRenameSheet(formula, "Data", name, out _));
        Assert.False(ReferenceRewrite.TryRemoveSheet(formula, name, s_none, out result));
        Assert.Same(formula, result);
        Assert.True(ReferenceRewrite.IsEndOfSpan(formula, name));
    }

    /// <summary>A range from a cell stays one, also in a workbook with a sheet that is called like the cell.</summary>
    [Theory]
    [InlineData("A1:B2", "A1")]
    [InlineData("SUM(A1:B2,'A1:Last'!C3)", "B2")]
    [InlineData("A1:Data!B2", "A1")]
    [InlineData("Data!A1:'Data'!B2", "A1")]
    [InlineData("A1:'Data'!B2", "B2")]
    [InlineData("$A$1:'Data'!B2", "A1")]
    [InlineData("A1:INDEX('Data'!A:A,3)", "A1")]
    [InlineData("A1,'Data'!B2", "A1")]
    public void ARangeFromACellIsNoReferenceOverSheets(string formula, string name)
    {
        Assert.Same(formula, Renamed(formula, "New one", from: name));
        Assert.Same(formula, Removed(formula, name));
        Assert.False(ReferenceRewrite.IsEndOfSpan(formula, name));
    }

    [Theory]
    [InlineData("A1:Data!B2", "A1:'Plain'!B2", "A1:#REF!")]
    [InlineData("A1:'Data'!B2", "A1:'Plain'!B2", "A1:#REF!")]
    [InlineData("Data!A1:B2:'Data'!C3", "Plain!A1:B2:'Plain'!C3", "#REF!:#REF!")]
    public void TheSheetBehindACellFollows(string formula, string renamed, string removed)
    {
        Assert.Equal(renamed, Renamed(formula, "Plain"));
        Assert.Equal(removed, Removed(formula));
        Assert.False(ReferenceRewrite.IsEndOfSpan(formula, "Data"));
    }

    /// <summary>A reference to a sheet that the workbook does not have would read the renamed one from then on.</summary>
    [Theory]
    [InlineData("Plain!A1")]
    [InlineData("Data!A1+'PLAIN'!#REF!")]
    [InlineData("SUM(Plain:Last!A1)")]
    [InlineData("SUM(Plain:'Last'!A1)")]
    [InlineData("SUM(plain!Table1[h1])")]
    public void AFormulaThatNamesTheNewSheetAlreadyIsRefused(string formula)
    {
        Assert.False(ReferenceRewrite.TryRenameSheet(formula, "Data", "Plain", out var result));
        Assert.Same(formula, result);
    }

    [Theory]
    [InlineData("")]
    [InlineData("a[b")]
    [InlineData("a:b")]
    public void ANameThatNoFormulaCanHoldIsRefused(string name)
    {
        Assert.False(ReferenceRewrite.TryRenameSheet("1+Data!A1", "Data", name, out var result));
        Assert.Equal("1+Data!A1", result);
        Assert.Equal("1+Last!A1", Renamed("1+Last!A1", name));
    }

    // Excel takes such a name. A file cannot hold it in a formula, and a theory cannot hold it in its data.
    [Fact]
    public void ANameWithHalfACharacterIsRefused() => Assert.False(ReferenceRewrite.TryRenameSheet("Data!A1", "Data", "a\uD800b", out _));

    /// <summary>Excel takes more letters for the same than formulas do here. One that is written with such a letter reads the sheet in Excel and none in Sheets.</summary>
    [Fact]
    public void ANameThatIsTheSameOnlyForExcelIsRefused()
    {
        var (written, sheet) = Enumerable.Range(0x80, 0xD800 - 0x80).Select(c => ((char)c).ToString()).Select(c => (c, ExcelCase.ForSearch(c)))
            .First(pair => !string.Equals(pair.Item1, pair.Item2, StringComparison.OrdinalIgnoreCase));
        foreach (var formula in new[] { $"'{written}'!A1", $"SUM('{written}:Last'!A1)" })
        {
            Assert.False(ReferenceRewrite.TryRenameSheet(formula, sheet, "Plain", out _));
            Assert.False(ReferenceRewrite.TryRenameSheet(formula, "Data", sheet, out _));
            Assert.False(ReferenceRewrite.TryRemoveSheet(formula, sheet, s_none, out _));
        }

        Assert.True(ReferenceRewrite.IsEndOfSpan($"SUM('{written}:Last'!A1)", sheet));
        Assert.True(ReferenceRewrite.IsEndOfSpan($"SUM('{written}:Last'!A1", sheet));
        Assert.False(ReferenceRewrite.TryRemoveSheet($"SUM(T{written}[h1])", "Data", new HashSet<string> { "T" + sheet }, out _));
    }

    /// <summary>The micro sign and the Greek letter are one letter to formulas here and two to Excel, so a file can have a sheet of each.</summary>
    [Fact]
    public void ANameThatIsTheSameOnlyForSheetsIsRefused()
    {
        const string Written = "\u03BC";
        const string Sheet = "\u00B5";
        Assert.Equal(Written, Sheet, StringComparer.OrdinalIgnoreCase);
        Assert.NotEqual(ExcelCase.ForSearch(Written), ExcelCase.ForSearch(Sheet));
        foreach (var formula in new[] { $"'{Written}'!A1", $"{Sheet}!A1+{Written}!A1", $"SUM('{Written}:Last'!A1)" })
        {
            Assert.False(ReferenceRewrite.TryRenameSheet(formula, Sheet, "Plain", out var result));
            Assert.Same(formula, result);
            Assert.False(ReferenceRewrite.TryRemoveSheet(formula, Sheet, s_none, out result));
            Assert.Same(formula, result);
        }

        Assert.Equal("Plain!A1", Renamed($"{Sheet}!A1", "Plain", from: Sheet));
        Assert.True(ReferenceRewrite.IsEndOfSpan($"SUM('{Written}:Last'!A1)", Sheet));
        Assert.False(ReferenceRewrite.TryRemoveSheet($"SUM(T{Written}[h1])", "Data", new HashSet<string> { "T" + Sheet }, out _));
        Assert.False(ReferenceRewrite.TryRemoveSheet($"ROWS(T{Written})", "Data", new HashSet<string> { "T" + Sheet }, out _));
    }

    [Theory]
    [InlineData("SUM(Data!x:Last!A1)")] // "x:Last!A1" would be two sheets.
    [InlineData("SUM(Data!x:'Last'!A1)")]
    [InlineData("SUM(Data!x:Data!y)")] // "x:y" would be columns.
    [InlineData("Data!true")]
    [InlineData("SUM(Last!Table_D[h1])")]
    [InlineData("ROWS(Last!Table_D)")]
    [InlineData("SUM([0]!Table_D[h1])")]
    [InlineData("SUM([0]!Table_D)")]
    public void ARemovalThatCouldMeanSomethingElseIsRefused(string formula)
    {
        Assert.False(ReferenceRewrite.TryRemoveSheet(formula, "Data", s_tables, out var result));
        Assert.Same(formula, result);
    }

    [Fact]
    public void AFormulaThatWouldBeTooLongIsRefused()
    {
        var formula = string.Join('+', Enumerable.Repeat("Data!A1", 900));
        Assert.Equal(formula.Replace("Data", "Plain", StringComparison.Ordinal), Renamed(formula, "Plain"));
        Assert.False(ReferenceRewrite.TryRenameSheet(formula, "Data", "A longer name", out var result));
        Assert.Same(formula, result);
    }

    /// <summary>Every formula that names a sheet of its workbook follows there and back, and names a removed one no more.</summary>
    [Fact]
    public void EveryFormulaOfTheCorpusFollowsEachOfItsSheets()
    {
        const string There = "It's 1 new";
        var (renamed, refused) = (0, new List<string>());
        foreach (var (id, workbook) in CorpusFormulas.Load())
        {
            var texts = CorpusFormulas.CellsOf(workbook)
                .Where(cell => workbook.Sheets[cell.Sheet].Formulas[cell.Formula].Kind != FormulaKind.DataTable)
                .Select(cell => workbook.Sheets[cell.Sheet].Formulas.TextAt(cell.Formula, cell.At))
                .Concat(workbook.Names.Select(name => name.Formula))
                .Where(text => text.Contains('!', StringComparison.Ordinal))
                .Distinct(StringComparer.Ordinal)
                .ToArray();
            foreach (var sheet in workbook.Sheets.Select(sheet => sheet.Name))
            {
                foreach (var text in texts)
                {
                    var isRead = ReferenceRewrite.TryRenameSheet(text, sheet, There, out var there);
                    Assert.Equal(isRead, ReferenceRewrite.TryRemoveSheet(text, sheet, s_none, out var gone));
                    if (!isRead)
                    {
                        refused.Add($"{id}: {text}");
                        continue;
                    }

                    renamed += Lexer.Read(text).Exists(IsNamed) ? 1 : 0;
                    Assert.DoesNotContain(Lexer.Read(there), IsNamed);
                    Assert.DoesNotContain(Lexer.Read(gone), IsNamed);
                    Assert.Equal(text.Replace("'", "", StringComparison.Ordinal), Renamed(there, sheet, There).Replace("'", "", StringComparison.Ordinal), ignoreCase: true);
                }

                bool IsNamed(Token token) => string.Equals(token.Sheet, sheet, StringComparison.OrdinalIgnoreCase);
            }
        }

        Assert.InRange(renamed, 30, int.MaxValue);
        Assert.Equal([], refused);
    }
}
