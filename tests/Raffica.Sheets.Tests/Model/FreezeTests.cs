using System.Collections;
using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.CompilerServices;
using Raffica.Sheets.Model;
using Raffica.Sheets.Tests.Editing;
using Raffica.Sheets.Tests.Support;
using Xunit;
using static Raffica.Sheets.Tests.Editing.EditBook;

namespace Raffica.Sheets.Tests.Model;

/// <summary>A frozen workbook is what the workbook was, whatever becomes of that one, and nothing that is done to it reaches the other.</summary>
[Collection(WallClockGroup.Name)]
public sealed class FreezeTests
{
    [Fact]
    public void AFrozenWorkbookIsTheSameToASave()
    {
        var book = Edited();
        var workbook = book.Workbook;
        workbook.HasFile = true;
        workbook.Sheets[1].FixedParts = MoveObstacle.PivotTable;
        workbook.Sheets[1].HasLostFormulas = true;

        var frozen = workbook.Freeze();

        AssertSame(workbook, frozen);
        Assert.Equal(Marks(workbook), Marks(frozen));
        Assert.Equal(workbook.Changes, frozen.Changes);
        Assert.True(workbook.IsDirty && workbook.ChangedCells && workbook.ChangedInputs && workbook.Changes.Count == 1);
        Assert.Null(frozen.ObstacleTo);

        static string Marks(Workbook each) => string.Join(
            " ",
            each.Sheets.Select(s => $"{s.Index}/{s.Revision}/{s.IsDirty}/{s.FormulasChanged}/{s.ResultsChanged}/{s.HasLostFormulas}/{s.FixedParts}/{s.IsLoaded}/{s.Kind}/{s.Visibility}/{s.Cells.Revision}/{s.Cells.FormulaRevision}/{s.Cells.RowCount}/{s.Cells.ColumnCount}/{s.Cells.BlockCount}/{s.Formulas.Count}/{string.Join(',', s.Formulas.Ranged)}")
                .Append($"{each.Revision}/{each.IsDirty}/{each.ChangedCells}/{each.ChangedInputs}/{each.HasFile}/{each.IsTruncated}/{each.Places}/{each.CompatibilityVersion}/{each.Date1904}/{each.ActiveSheet}/{each.Calc}/{each.Styles.Revision}/{each.Styles.IsDirty}/{each.Styles.Mark()}"));
    }

    // Both ways round, one after the other: the first change of either side copies what both still have.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void WhatIsDoneToOneDoesNotReachTheOther(bool isOriginalChanged)
    {
        var (book, twin) = (Edited(), Edited());
        var frozen = book.Workbook.Freeze();
        var (changed, kept) = isOriginalChanged ? (book.Workbook, frozen) : (frozen, book.Workbook);
        for (var round = 0; round < 2; round++)
        {
            ChangeEverything(changed, round);
            AssertSame(twin.Workbook, kept);
            Assert.Equal(twin.Workbook.Styles.Mark(), kept.Styles.Mark());
            Assert.Equal(twin.Workbook.Changes.Count, kept.Changes.Count);
            Assert.Equal(twin.Workbook.Names, kept.Names);
        }

        ChangeEverything(kept, 5);
        ChangeEverything(twin.Workbook, 5);
        AssertSame(twin.Workbook, kept);
    }

    [Fact]
    public void AFrozenWorkbookStaysAsItWasUnderEditsOfEveryKind()
    {
        var (problems, frozen) = (new ConcurrentBag<string>(), 0);
        var made = new ConcurrentBag<StepKind>();
        CorpusBooks.ForEach("freeze", problems, (label, open, random) =>
        {
            using var file = open();
            using var twinFile = open();
            var (book, twin) = (new EditBook(file.Workbook), new EditBook(twinFile.Workbook));
            CorpusBooks.Play(book, random, count: 8, twin);
            CorpusBooks.AssertNoFailures(book, twin);

            // One from the opened file, one from the edited one with steps to undo below it, and one more in the middle.
            var first = book.Workbook.Freeze();
            made.Add(StepKind.Values);
            foreach (var kind in CorpusBooks.Play(book, random, count: int.MaxValue))
            {
                made.Add(kind);
            }

            SavedBook.AssertSame(twin.Workbook, first, label);
            while (book.Editor.CanUndo)
            {
                Done(book.Editor.Undo());
            }

            book.Run();
            SavedBook.AssertSame(twin.Workbook, first, label + ", all undone");
            CorpusBooks.AssertNoFailures(book, twin);
            Interlocked.Increment(ref frozen);
        });

        Assert.True(problems.IsEmpty, string.Join(Environment.NewLine, problems.Take(5)));
        TestContext.Current.TestOutputHelper?.WriteLine($"{frozen} workbooks, {made.Count} edits");
        Assert.True(frozen > 30 && made.Distinct().Count() > 25 && made.Count > 500, $"{frozen} workbooks, {made.Count} edits of {made.Distinct().Count()} kinds: too little was done.");
    }

    // What both can reach is either never changed or copied by whoever changes it. A new part of the model that a frozen workbook shares has to be named here, with the way
    // it is kept from the other side.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NothingThatChangesIsShared(bool isFullFile)
    {
        using var file = isFullFile ? FullFile() : null;
        var workbook = file?.Workbook ?? Edited().Workbook;
        var frozen = workbook.Freeze();

        var ofFrozen = new ObjectGraph();
        ofFrozen.Walk(frozen, "frozen");
        var ofOriginal = new ObjectGraph();
        ofOriginal.Walk(workbook, "original");

        var shared = ofFrozen.Paths.Where(each => ofOriginal.Paths.ContainsKey(each.Key)).ToList();
        var wrong = shared.Where(each => ObjectGraph.CanChange(each.Key, ofFrozen)).Select(each => $"{each.Key.GetType()} at {each.Value}").Distinct().ToList();
        Assert.True(wrong.Count == 0, string.Join(Environment.NewLine, wrong));

        // The cells are shared, or it would not be cheap.
        Assert.Contains(shared, each => each.Key is CellBlock);
        Assert.Contains(shared, each => each.Key is FormulaEntry[]);
        Assert.DoesNotContain(ofFrozen.Paths, each => ReferenceEquals(each.Key, workbook));
    }

    // The texts have one writer. A frozen workbook is another thread's.
    [Fact]
    public void AFrozenWorkbookTakesNoNewText()
    {
        var workbook = Sample().Workbook;
        var (frozen, count) = (workbook.Freeze(), workbook.Strings.Count);

        Assert.Throws<InvalidOperationException>(() => frozen.Sheets[0].SetValue(At("A1"), CellValue.Str("something new")));

        Assert.Equal(count, workbook.Strings.Count);
        AssertSame(workbook, frozen);
        frozen.Sheets[0].SetValue(At("A1"), CellValue.Num(5));
    }

    [Fact]
    public void ASheetThatIsNotReadYetIsFrozenWithoutWhatWasRead()
    {
        var workbook = new Workbook();
        workbook.AddSheet("One");
        var sheet = workbook.AddSheet("Two");
        (sheet.IsLoaded, sheet.Visibility) = (false, SheetVisibility.Hidden);
        sheet.Cells.Set(0, 0, CellValue.Num(1));
        sheet.FillRow(1, new RowInfo(20, false, true, null, 0, false, []));

        var frozen = workbook.Freeze().Sheets[1];

        Assert.Equal(("Two", 1, false, SheetVisibility.Hidden, SheetKind.Cells, 0, 0), (frozen.Name, frozen.Index, frozen.IsLoaded, frozen.Visibility, frozen.Kind, frozen.Cells.RowCount, frozen.RowInfos.Count));
        sheet.Cells.Set(5, 0, CellValue.Num(2));
        Assert.Equal((6, 0), (sheet.Cells.RowCount, frozen.Cells.RowCount));
    }

    // A block that Release empties is one that no revision tells of.
    [Fact]
    public void FreezingAfterBlocksWereLetGoKeepsThemApart()
    {
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("Sheet1");
        for (var row = 0; row < 3 * CellBlock.Rows; row += CellBlock.Rows)
        {
            sheet.Cells.Set(row, 0, CellValue.Num(row));
        }

        sheet.Cells.Set(CellBlock.Rows, 0, default);
        sheet.Cells.Snapshot();
        sheet.Cells.ReleaseEmptyBlocks(Range("A1:A5000"));

        var frozen = workbook.Freeze().Sheets[0];
        sheet.Cells.Set(CellBlock.Rows + 5, 0, CellValue.Num(7));

        Assert.False(frozen.Cells.Contains(CellBlock.Rows + 5, 0));
        Assert.Equal((3, 2), (sheet.Cells.BlockCount, frozen.Cells.BlockCount));
    }

    [Fact]
    public void ASnapshotOfFormulasSurvivesUndoAndNewIds()
    {
        var book = Sample();
        var formulas = book.Sheet.Formulas;
        Done(book.Formula("K1", "A1+1"));
        var (id, count) = (book.Sheet.Cells.Formula(0, 10), formulas.Count);
        var shared = book.Sheet.Cells.Formula(3, 1);
        var snapshot = formulas.Snapshot();
        Assert.Same(snapshot, formulas.Snapshot());

        // The entries of an edit that is taken back go to the next one.
        var text = "A2+" + new string('1', 20);
        book.Editor.Options = book.Editor.Options with { MaxBytes = 0 };
        Assert.Equal(Raffica.Sheets.Editing.EditRefusal.DoesNotFitHistory, book.Formula("K2", text).Refusal);
        book.Editor.Options = new();
        Assert.Equal(count, formulas.Count);
        Done(book.Formula("K2", text));
        var later = formulas.Snapshot();
        Done(book.Editor.Undo());
        Done(book.Editor.Undo());
        Done(book.Editor.Insert(Nth(0), Range("A1:A1"), ShiftKind.InsertRows));
        Done(book.Formula("K9", "A3"));

        Assert.Equal((count, "A1+1", null), (snapshot.Count, snapshot.TextAt(id, At("K1")), snapshot.TextAt(count, At("K2"))));
        Assert.Equal(text, later.TextAt(count, At("K2")));
        Assert.Equal(("A4*2", null), (snapshot.TextAt(shared, At("B4")), snapshot.TextAt(-1, default)));
    }

    // The table itself: each way to write an entry in its place.
    [Fact]
    public void EveryWriteToAFormulaLeavesASnapshotOfItAlone()
    {
        var formulas = new Workbook().AddSheet("Sheet1").Formulas;
        for (var i = 0; i < 1_500; i++)
        {
            formulas.Add(FormulaKind.Normal, "A" + (i + 1), new CellRef(i, 1), null, []);
        }

        var array = formulas.Add(FormulaKind.Array, "C1:C2", At("D1"), Range("D1:D2"), []);
        var (snapshot, table) = (formulas.Snapshot(), formulas.Freeze());
        formulas.SetAnchor(3, At("Z9"));
        formulas.SetRange(array, Range("D1:D5"));
        formulas.TrimTo(1_400);
        for (var i = 0; i < 200; i++)
        {
            formulas.Add(FormulaKind.Array, "other", At("E1"), Range("E1:E2"), []);
        }

        formulas.DropPlain();

        Assert.Equal((1_501, "A4", "A1450", "C1:C2"), (snapshot.Count, snapshot.TextAt(3, default), snapshot.TextAt(1_449, default), snapshot.TextAt(array, default)));
        Assert.Equal((1_501, new CellRef(3, 1), Range("D1:D2")), (table.Count, table[3].Anchor, table[array].Range));
        Assert.Equal([array], table.Ranged);
        Assert.Equal(string.Empty, formulas.TextAt(3, default) ?? string.Empty);

        // And the other way: the frozen one is written, the first one keeps what it has.
        var before = formulas[1_450];
        table.TrimTo(1_401);
        table.Add(FormulaKind.Normal, "mine", default, null, []);
        Assert.Equal((before, "mine"), (formulas[1_450], table.TextAt(1_401, default)));
        Assert.Null(snapshot.TextAt(5_000, default));
    }

    /// <summary>A workbook with something of everything, steps to undo, and rows that were inserted.</summary>
    private static EditBook Edited()
    {
        var book = Sample();
        book.Workbook.Names.Add(new DefinedName("One", null, "Sheet1!$A$1", false, []));
        book.Sheet.Extras[At("A2")] = new CellExtra(null, null, true, null, null, null);
        Done(book.Set("K1", "text", 2));
        Done(book.Editor.Insert(Nth(0), Range("A12:A13"), ShiftKind.InsertRows));
        book.Sheet.Unknown.Elements.Add(new UnknownElement("pageMargins", "<pageMargins/>"));
        Done(book.Formula("L4", "A1+1"));
        book.Run();
        return book;
    }

    // Everything that can be written without a new text, through the members that a save and an edit use.
    private static void ChangeEverything(Workbook workbook, int round)
    {
        var sheet = workbook.Sheets[0];
        var style = workbook.Styles.AddCellFormat(new CellFormat(0, round, 0, 0, 0, $"<xf n=\"{round}\"/>"));
        workbook.Styles.AddFont($"<font n=\"{round}\"/>");
        workbook.Styles.AddFill($"<fill n=\"{round}\"/>");
        workbook.Styles.AddBorder($"<border n=\"{round}\"/>");
        workbook.Styles.AddDifferential($"<dxf n=\"{round}\"/>");
        workbook.Styles.AddNumberFormat($"0.0\"{round}\"");
        workbook.Styles.RefillCellFormat(0, new CellFormat(0, round, 0, 0, 0, $"<xf m=\"{round}\"/>"));
        workbook.Styles.Unknown.Elements.Add(new UnknownElement("colors", $"<colors n=\"{round}\"/>"));
        workbook.Names.Add(new DefinedName($"Name{round}", null, "1", false, []));
        workbook.Unknown.RootAttributes.Add(new RawAttr(string.Empty, "n" + round, string.Empty, string.Empty));
        workbook.Calc = workbook.Calc with { FullCalcOnLoad = !workbook.Calc.FullCalcOnLoad };
        workbook.ActiveSheet = workbook.Sheets[1 - workbook.Sheet(workbook.ActiveSheet).Index].Id;
        workbook.AddChange(new RecordedShift(new Shift(Nth(0), ShiftKind.InsertRows, Range("A1:A1")), (text, _) => text, new object()));
        for (var row = 0; row < 12; row++)
        {
            sheet.SetValue(new CellRef(row, 0), CellValue.Num(100 + round + row));
            sheet.SetStyle(new CellRef(row, 4), style);
        }

        sheet.SetFormula(At("L4"), $"A1+{round + 7}");
        sheet.SetResult(At("L4"), CellValue.Num(round));
        sheet.SetFormula(new CellRef(round + 30, 2), "B1");
        sheet.SetRow(6, new RowInfo(10 + round, true, true, null, 0, false, []));
        sheet.SetRow(100 + round, new RowInfo(10, false, true, null, 0, false, []));
        sheet.Extras[At("A2")] = new CellExtra(null, null, false, null, null, $"<x n=\"{round}\"/>");
        sheet.Extras[new CellRef(50 + round, 0)] = new CellExtra(null, null, true, null, null, null);
        sheet.Columns.Clear();
        sheet.Merges.Add(new CellRange(new CellRef(200 + (2 * round), 0), new CellRef(201 + (2 * round), 0)));
        sheet.ConditionalFormats.RemoveAt(0);
        sheet.ConditionalFormats.Add(new ConditionalFormat([Range("A1:A2")], []));
        sheet.Validations.Clear();
        sheet.Hyperlinks.RemoveAt(0);
        sheet.Hyperlinks.Add(new Hyperlink(Range("A5"), $"https://example.com/{round}", null, null, null));
        sheet.Unknown.Elements.Clear();
        sheet.View = sheet.View with { ZoomPercent = 50 + round };
        sheet.TidyCells();
        sheet.Cells.Fill(300 + round, 0, CellKind.Number, round, 0, 0, -1);
    }

    /// <summary>Everything that can be reached from an object through its fields, and one way to it.</summary>
    private sealed class ObjectGraph
    {
        private readonly HashSet<object> _onlyRead = new(ReferenceEqualityComparer.Instance);

        public Dictionary<object, string> Paths { get; } = new(ReferenceEqualityComparer.Instance);

        // Shared on purpose: one writer that only appends, blocks and columns with the generation of their owner, chunks and dictionaries that are copied before a write.
        private static bool IsCopiedByWriters(object each) =>
            each is StringPool or CellBlock or CellColumn or FormulaEntry[] or SortedDictionary<int, RowInfo> or Dictionary<CellRef, CellExtra>;

        /// <summary>Whether an object that both sides reach could be changed by one of them.</summary>
        public static bool CanChange(object each, ObjectGraph graph)
        {
            var type = each.GetType();
            return !IsCopiedByWriters(each) && each is not (string or Delegate or Type) && type != typeof(object)

                // An array or list that is known as an IReadOnlyList only: nobody writes it.
                && !graph._onlyRead.Contains(each)
                && !type.IsDefined(typeof(CompilerGeneratedAttribute))
                && (each is Array { Length: > 0 } || FieldsOf(type).Any(field => !field.IsInitOnly));
        }

        public void Walk(object root, string path)
        {
            var open = new Stack<(object Each, string Path)>([(root, path)]);
            while (open.TryPop(out var next))
            {
                var (each, at) = next;
                if (each is Type or Pointer || each.GetType().IsPrimitive || !Paths.TryAdd(each, at) || each is string or StringPool or CellBlock)
                {
                    continue;
                }

                if (each is Delegate { Target: { } target })
                {
                    open.Push((target, at + ".target"));
                    continue;
                }

                // Of what is copied as a whole only the content counts.
                IEnumerable? items = each switch
                {
                    CellColumn column => column.Blocks,
                    SortedDictionary<int, RowInfo> rows => rows.Values,
                    Dictionary<CellRef, CellExtra> extras => extras.Values,
                    Array array => array.GetType().GetElementType()!.IsPrimitive ? Array.Empty<object>() : array,
                    _ => null,
                };
                if (items is not null)
                {
                    foreach (var item in items)
                    {
                        Add(item, at + "[]");
                    }

                    continue;
                }

                foreach (var field in FieldsOf(each.GetType()))
                {
                    var value = field.GetValue(each);
                    if (value is not null && field.FieldType is { IsGenericType: true } type
                        && (type.GetGenericTypeDefinition() == typeof(IReadOnlyList<>) || type.GetGenericTypeDefinition() == typeof(IReadOnlyDictionary<,>)))
                    {
                        _onlyRead.Add(value);
                        foreach (var item in (IEnumerable)value)
                        {
                            Add(item, $"{at}.{field.Name}[]");
                        }

                        // What is in it is walked; the container is noted for itself.
                        Paths.TryAdd(value, $"{at}.{field.Name}");
                        continue;
                    }

                    Add(value, $"{at}.{field.Name}");
                }
            }

            void Add(object? value, string at)
            {
                if (value is not null)
                {
                    open.Push((value, at));
                }
            }
        }

        private static IEnumerable<FieldInfo> FieldsOf(Type type)
        {
            for (var each = type; each is not null && each != typeof(object); each = each.BaseType)
            {
                foreach (var field in each.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                {
                    yield return field;
                }
            }
        }
    }
}
