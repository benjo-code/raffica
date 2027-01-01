using System.Globalization;
using System.Text.RegularExpressions;
using Raffica.Sheets.Model;
using Raffica.TestSupport;
using Xunit;

namespace Raffica.Sheets.Tests.Model;

/// <summary>The names a sheet can have, and the list of sheets as an edit changes it and takes it back. The names are those Excel was asked for (testdata/sheets-manage).</summary>
public sealed partial class SheetListModelTests
{
    // What Excel was asked in: the sheet that gets the name is the first one.
    private static readonly string[] s_asked = ["Data", "Last", "\u00DCber", "Stra\u00DFe"];

    /// <summary>The names of the set "names": the one that was asked for, and whether Excel refused it.</summary>
    private static (string Name, bool IsRefused)[] Answers { get; } =
    [
        .. File.ReadAllLines(Path.Combine(TestData.Root, "testdata", "sheets-manage", "excel.tsv"))
            .Select(line => line.Split('\t'))
            .Where(line => line[0].StartsWith("rename/", StringComparison.Ordinal) && line[0].EndsWith("/names", StringComparison.Ordinal) && line[1] == "refused")
            .Select(line => (Unit().Replace(line[2], match => ((char)int.Parse(match.Groups[1].Value, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture)).ToString()), line[3] == "refused")),
    ];

    [GeneratedRegex("<U\\+([0-9A-F]{4})>", RegexOptions.CultureInvariant)]
    private static partial Regex Unit();

    /// <summary>A workbook with these sheets, a hidden one in parentheses and a chart sheet in braces; the one with an asterisk is active.</summary>
    private static Workbook Book(params string[] sheets)
    {
        var workbook = new Workbook();
        foreach (var each in sheets)
        {
            var sheet = workbook.AddSheet(each.Trim('*', '(', ')', '{', '}'));
            sheet.Visibility = each.Contains('(', StringComparison.Ordinal) ? SheetVisibility.Hidden : SheetVisibility.Visible;
            if (each.Contains('{', StringComparison.Ordinal))
            {
                (sheet.Kind, sheet.IsLoaded) = (SheetKind.Chart, false);
            }

            if (each.StartsWith('*'))
            {
                workbook.ActiveSheet = sheet.Id;
            }
        }

        workbook.MarkClean();
        return workbook;
    }

    private static SheetId IdOf(Workbook workbook, string name) => workbook.Sheets.Single(sheet => sheet.Name == name).Id;

    /// <summary>The order as the file with Excel's answers has it. Checks that every sheet knows its place and is found by its id.</summary>
    private static string OrderOf(Workbook workbook)
    {
        for (var i = 0; i < workbook.Sheets.Count; i++)
        {
            Assert.Equal(i, workbook.Sheets[i].Index);
            Assert.Same(workbook.Sheets[i], workbook.Sheet(workbook.Sheets[i].Id));
        }

        return string.Join('/', workbook.Sheets.Select(sheet => (sheet.Id == workbook.ActiveSheet ? "*" : string.Empty)
            + (sheet.Kind == SheetKind.Chart ? $"{{{sheet.Name}}}" : sheet.Visibility == SheetVisibility.Visible ? sheet.Name : $"({sheet.Name})")));
    }

    [Theory]
    [InlineData("", SheetNameProblem.Empty)]
    [InlineData("xxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxx", SheetNameProblem.TooLong)]
    [InlineData("a:b", SheetNameProblem.Character)]
    [InlineData("a\\b", SheetNameProblem.Character)]
    [InlineData("a/b", SheetNameProblem.Character)]
    [InlineData("a?b", SheetNameProblem.Character)]
    [InlineData("a*b", SheetNameProblem.Character)]
    [InlineData("a[b", SheetNameProblem.Character)]
    [InlineData("a]b", SheetNameProblem.Character)]
    [InlineData("'a", SheetNameProblem.Apostrophe)]
    [InlineData("a'", SheetNameProblem.Apostrophe)]
    [InlineData("'", SheetNameProblem.Apostrophe)]
    [InlineData("LAST", SheetNameProblem.Taken)]
    [InlineData("\u00FCBER", SheetNameProblem.Taken)]
    public void NamesExcelRefusesHaveAProblem(string name, SheetNameProblem problem)
    {
        var workbook = Book(s_asked);

        Assert.Equal(problem, SheetNameRules.Check(name, workbook, IdOf(workbook, "Data")));
        Assert.Equal(problem, SheetNameRules.Check(name, workbook, null));
    }

    [Fact]
    public void EveryNameExcelWasAskedForAndRefusedHasAProblem()
    {
        var workbook = Book(s_asked);
        var refused = Answers.Where(answer => answer.IsRefused).ToList();

        Assert.True(refused.Count >= 15, $"{refused.Count} names");
        Assert.All(refused, answer => Assert.NotEqual(SheetNameProblem.None, SheetNameRules.Check(answer.Name, workbook, IdOf(workbook, "Data"))));
    }

    [Fact]
    public void NamesExcelTakesHaveNone()
    {
        var workbook = Book(s_asked);
        var taken = Answers.Where(answer => !answer.IsRefused).Select(answer => answer.Name).ToList();

        Assert.All(["History", "Verlauf", " ", new string('x', 31), "STRASSE", "a\u0001b", "a\uFFFFb", "a\uD800b", "\uFF2Cast"], name => Assert.Contains(name, taken));
        Assert.All(taken, name => Assert.Equal(SheetNameProblem.None, SheetNameRules.Check(name, workbook, IdOf(workbook, "Data"))));
    }

    [Fact]
    public void ASheetMayChangeTheCaseOfItsName()
    {
        var workbook = Book(s_asked);

        Assert.Equal(SheetNameProblem.None, SheetNameRules.Check("DATA", workbook, IdOf(workbook, "Data")));
        Assert.Equal(SheetNameProblem.Taken, SheetNameRules.Check("DATA", workbook, null));
    }

    // U+03D0 is a beta (U+0392) to the lookup of a formula and another letter to Excel; U+1E9E and U+00DF are the other way round. Either way a reference could mean both sheets.
    [Theory]
    [InlineData("\u03D0", "\u0392")]
    [InlineData("\u1E9E", "\u00DF")]
    public void ANameThatAFormulaOrExcelCouldTakeForAnotherIsTaken(string name, string other) =>
        Assert.Equal(SheetNameProblem.Taken, SheetNameRules.Check(name, Book(other), null));

    [Fact]
    public void InsertRemoveAndMoveKeepIndexAndOrder()
    {
        var workbook = Book("A", "*B", "(H)", "C");

        var added = workbook.InsertSheet(1, "New");
        Assert.Equal("A/New/*B/(H)/C", OrderOf(workbook));
        Assert.True(added is { IsLoaded: true, Kind: SheetKind.Cells, Visibility: SheetVisibility.Visible });

        workbook.InsertSheet(5, "End");
        Assert.Equal("A/New/*B/(H)/C/End", OrderOf(workbook));

        workbook.MoveSheet(IdOf(workbook, "B"), 5);
        Assert.Equal("A/New/(H)/C/End/*B", OrderOf(workbook));

        workbook.MoveSheet(IdOf(workbook, "End"), 0);
        Assert.Equal("End/A/New/(H)/C/*B", OrderOf(workbook));

        workbook.RemoveSheet(added.Id);
        Assert.Equal("End/A/(H)/C/*B", OrderOf(workbook));
        Assert.False(workbook.TrySheet(added.Id, out _));

        workbook.Insert(3, added);
        Assert.Equal("End/A/(H)/New/C/*B", OrderOf(workbook));
        Assert.Same(added, workbook.Sheets[3]);
    }

    // Excel's answers of the set "order".
    [Theory]
    [InlineData("A/*B/(H)/C", "B", "A/(H)/*C")]
    [InlineData("A/(H)/*B", "B", "*A/(H)")]
    [InlineData("(H)/*B/(I)/C", "B", "(H)/(I)/*C")]
    [InlineData("A/*B/{K}", "B", "A/*{K}")]
    [InlineData("A/B/*C", "C", "A/*B")]
    [InlineData("A/*B/C", "A", "*B/C")]
    [InlineData("(H)/*A", "H", "*A")]
    public void TheNextVisibleSheetIsActiveAfterTheActiveOneIsRemoved(string before, string removed, string after)
    {
        var workbook = Book(before.Split('/'));

        workbook.RemoveSheet(IdOf(workbook, removed));

        Assert.Equal(after, OrderOf(workbook));
    }

    [Fact]
    public void TheActiveSheetIsOneOfTheWorkbookAlsoWithoutAVisibleOne()
    {
        var workbook = Book("(H)", "*A", "(I)");

        workbook.RemoveSheet(IdOf(workbook, "A"));
        Assert.Equal("(H)/*(I)", OrderOf(workbook));
        workbook.RemoveSheet(IdOf(workbook, "I"));
        Assert.Equal("*(H)", OrderOf(workbook));
        workbook.RemoveSheet(IdOf(workbook, "H"));
        Assert.Equal(SheetId.None, workbook.ActiveSheet);
        workbook.InsertSheet(0, "New");
        Assert.Equal("*New", OrderOf(workbook));
    }

    [Fact]
    public void ARemovedSheetTakesItsOwnNamesWithIt()
    {
        var workbook = Book("A", "B");
        var (a, b) = (workbook.Sheets[0].Id, workbook.Sheets[1].Id);
        DefinedName[] names = [new("one", a, "A!$A$1", false, []), new("two", b, "A!$A$1", false, []), new("three", null, "A!$A$1", false, [])];
        Array.ForEach(names, workbook.Names.Add);

        workbook.RemoveSheet(a);

        Assert.Equal(names[1..], workbook.Names);
    }

    [Fact]
    public void AListChangeIsAChangeThatFormulasCanRead()
    {
        var workbook = Book("A", "B");
        var removed = workbook.Sheets[1];
        Action[] changes =
        [
            () => workbook.InsertSheet(0, "New"),
            () => workbook.RenameSheet(workbook.Sheets[0].Id, "Other"),
            () => workbook.MoveSheet(workbook.Sheets[0].Id, 1),
            () => workbook.RemoveSheet(removed.Id),
            () => workbook.Insert(0, removed),
        ];

        foreach (var change in changes)
        {
            workbook.MarkClean();
            change();
            Assert.True(workbook.IsDirty && workbook.ChangedInputs);
            Assert.DoesNotContain(workbook.Sheets, sheet => sheet.IsDirty);
        }
    }

    [Fact]
    public void WhatIsThereAlreadyIsNoListChange()
    {
        var workbook = Book("A", "B");

        workbook.RenameSheet(workbook.Sheets[0].Id, "A");
        workbook.MoveSheet(workbook.Sheets[1].Id, 1);

        Assert.False(workbook.IsDirty || workbook.ChangedInputs);
    }

    [Fact]
    public void OnlyARemovedSheetOfTheSameWorkbookIsPutBack()
    {
        var (workbook, other) = (Book("A", "B"), Book("A", "B"));
        var (foreign, removed) = (other.Sheets[1], workbook.Sheets[1]);
        other.RemoveSheet(foreign.Id);
        workbook.RemoveSheet(removed.Id);

        Assert.Throws<ArgumentException>(() => workbook.Insert(0, foreign));
        Assert.Throws<ArgumentException>(() => workbook.Insert(0, workbook.Sheets[0]));
        Assert.Throws<ArgumentOutOfRangeException>(() => workbook.Insert(2, removed));
        Assert.Throws<ArgumentOutOfRangeException>(() => workbook.InsertSheet(-1, "New"));
        Assert.Throws<ArgumentOutOfRangeException>(() => workbook.MoveSheet(workbook.Sheets[0].Id, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => workbook.RemoveSheet(removed.Id));

        Assert.Equal("*A", OrderOf(workbook));
    }

    [Fact]
    public void AStateTakesEveryListOperationBack()
    {
        var workbook = Book("A", "*B", "(H)", "C");
        workbook.Names.Add(new DefinedName("local", IdOf(workbook, "B"), "1", false, []));
        workbook.Names.Add(new DefinedName("global", null, "2", false, []));
        workbook.MarkClean();
        var (sheets, names, removed) = (workbook.Sheets.ToList(), workbook.Names.ToList(), workbook.Sheet(workbook.ActiveSheet));

        var state = DoAllFour(workbook);
        Assert.Equal("*C/New/Renamed/(H)", OrderOf(workbook));
        Assert.Single(workbook.Names);
        Assert.False(state.IsEmpty);

        // What takes it back is an edit too, which a redo takes back.
        var revision = workbook.Revision;
        workbook.MarkClean();
        var again = workbook.Capture();
        state.Restore();
        again.Shrink();

        Assert.Equal("A/*B/(H)/C", OrderOf(workbook));
        Assert.Equal(sheets, workbook.Sheets);
        Assert.Equal(names, workbook.Names);
        Assert.Same(removed, workbook.Sheet(removed.Id));
        Assert.True(workbook.Revision > revision && workbook.ChangedInputs);

        again.Restore();
        Assert.Equal("*C/New/Renamed/(H)", OrderOf(workbook));
        Assert.Single(workbook.Names);
        Assert.False(workbook.TrySheet(removed.Id, out _));
    }

    [Fact]
    public void AStateThatIsRevertedLeavesNoTrace()
    {
        var workbook = Book("A", "*B", "(H)", "C");
        workbook.Names.Add(new DefinedName("local", IdOf(workbook, "B"), "1", false, []));
        workbook.MarkClean();
        var (sheets, names, revision) = (workbook.Sheets.ToList(), workbook.Names.ToList(), workbook.Revision);

        DoAllFour(workbook).Revert();

        Assert.Equal("A/*B/(H)/C", OrderOf(workbook));
        Assert.Equal(sheets, workbook.Sheets);
        Assert.Equal(names, workbook.Names);
        Assert.Equal(revision, workbook.Revision);
        Assert.False(workbook.IsDirty || workbook.ChangedInputs);
    }

    [Fact]
    public void AStateKeepsNothingOfAListThatIsTheSameAfterwards()
    {
        var workbook = Book("A", "*B");
        var state = workbook.Capture();
        workbook.MoveSheet(IdOf(workbook, "A"), 1);
        workbook.MoveSheet(IdOf(workbook, "A"), 0);
        state.Shrink();

        Assert.True(state.IsEmpty);
        Assert.Equal(0, state.Bytes);
    }

    // The sheet is memory that was in use before the edit.
    [Fact]
    public void ARemovedSheetDoesNotCountAsMemoryOfTheState()
    {
        var workbook = Book("A", "B");
        for (var row = 0; row < 10_000; row++)
        {
            workbook.Sheets[0].Cells.Set(row, 0, CellValue.Num(row));
        }

        var state = workbook.Capture();
        workbook.RemoveSheet(workbook.Sheets[0].Id);
        state.Shrink();

        Assert.InRange(state.Bytes, 1, 1024);
    }

    // The user went to another sheet after the edit.
    [Fact]
    public void TakingBackAnEditThatDidNotChangeTheActiveSheetLeavesIt()
    {
        var workbook = Book("*A", "B", "C");
        var state = workbook.Capture();
        workbook.RenameSheet(IdOf(workbook, "A"), "New");
        state.Shrink();
        workbook.ActiveSheet = IdOf(workbook, "C");

        state.Restore();

        Assert.Equal("A/B/*C", OrderOf(workbook));
    }

    [Fact]
    public void TakingBackASheetThatIsActiveNowShowsTheNextOne()
    {
        var workbook = Book("*A", "B", "C");
        var state = workbook.Capture();
        var added = workbook.InsertSheet(1, "New");
        state.Shrink();
        workbook.ActiveSheet = added.Id;

        state.Restore();

        Assert.Equal("A/*B/C", OrderOf(workbook));
    }

    [Fact]
    public void AFrozenWorkbookHasTheListAsItWas()
    {
        var workbook = Book("A", "*B", "C");
        workbook.RemoveSheet(IdOf(workbook, "A"));
        workbook.MoveSheet(IdOf(workbook, "C"), 0);
        var frozen = workbook.Freeze();

        workbook.RenameSheet(IdOf(workbook, "B"), "Other");
        workbook.RemoveSheet(IdOf(workbook, "C"));

        Assert.Equal("C/*B", OrderOf(frozen));
        Assert.Equal(frozen.LastId, workbook.LastId);
    }

    // An undo is a change like any other, also of a workbook that was saved after the edit.
    [Fact]
    public void TakingBackOnlyANameOrOnlyAPlaceIsAChange()
    {
        Action<Workbook>[] edits =
        [
            workbook => workbook.RenameSheet(IdOf(workbook, "B"), "New"),
            workbook => workbook.MoveSheet(IdOf(workbook, "B"), 2),
        ];
        foreach (var edit in edits)
        {
            var workbook = Book("*A", "B", "C");
            var state = workbook.Capture();
            edit(workbook);
            state.Shrink();
            workbook.MarkClean();

            state.Restore();

            Assert.Equal("*A/B/C", OrderOf(workbook));
            Assert.True(workbook.IsDirty && workbook.ChangedInputs);
        }
    }

    [Fact]
    public void ARemovedSheetIsTheSameObjectThroughUndoAndRedo()
    {
        var workbook = Book("*A", "B", "C");
        var removed = workbook.Sheets[1];
        var undo = workbook.Capture();
        workbook.RemoveSheet(removed.Id);
        undo.Shrink();
        for (var i = 0; i < 3; i++)
        {
            Assert.Equal(-1, removed.Index);
            var redo = workbook.Capture();
            undo.Restore();
            redo.Shrink();
            Assert.Same(removed, workbook.Sheets[1]);
            Assert.Equal("*A/B/C", OrderOf(workbook));

            undo = workbook.Capture();
            redo.Restore();
            undo.Shrink();
            Assert.Equal("*A/C", OrderOf(workbook));
            Assert.Contains(removed, undo.HeldSheets);
        }
    }

    private static WorkbookState DoAllFour(Workbook workbook)
    {
        var state = workbook.Capture();
        workbook.InsertSheet(0, "New");
        workbook.RenameSheet(IdOf(workbook, "A"), "Renamed");
        workbook.RemoveSheet(IdOf(workbook, "B"));
        workbook.MoveSheet(IdOf(workbook, "C"), 0);
        state.Shrink();
        return state;
    }
}
