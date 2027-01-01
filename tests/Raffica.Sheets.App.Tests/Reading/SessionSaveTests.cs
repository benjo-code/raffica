using Raffica.Core.Saving;
using Raffica.Sheets.Csv;
using Raffica.Sheets.Documents;
using Raffica.Sheets.Editing;
using Raffica.Sheets.Model;
using Raffica.Sheets.Reading;
using Raffica.Sheets.Tests.Support;
using Raffica.Sheets.Xlsx;
using Xunit;

namespace Raffica.SheetsApp.Tests.Reading;

/// <summary>What the worker saves, and in which order. All files are in a folder of the test.</summary>
public sealed class SessionSaveTests : SessionFixture
{
    private const string ByHand = "<calcPr calcMode=\"manual\"/>";

    // A save is held right before the new file takes its place.
    private readonly ManualResetEventSlim _written = new();
    private readonly ManualResetEventSlim _goOn = new();

    private static async Task<SaveReply> SavedAsync(Task<SaveReply> save) => await save.WaitAsync(Patience, Token);

    private static string Sheet(string formula, double result) => "<row r=\"1\"><c r=\"A1\"><v>1</v></c>" + Formula("B1", formula, result) + "</row>";

    private static (double? A1, double? B1, bool Flag) Read(string path)
    {
        using var file = XlsxFile.Open(path);
        file.ReadAll(Token);
        var cells = file.Workbook.Sheets[0].Cells;
        return (cells.Get(0, 0).Number, cells.Get(0, 1).Number, file.Workbook.Calc.FullCalcOnLoad);
    }

    private string NewPath(string extension = ".xlsx") => Path.Combine(Path.GetDirectoryName(Write([]))!, Guid.NewGuid().ToString("N") + extension);

    private Func<string, XlsxFile> Held() => path =>
    {
        var file = XlsxFile.Open(path);
        file.BeforeReplace = _ =>
        {
            _written.Set();
            Assert.True(_goOn.Wait(Patience, Token));
        };
        return file;
    };

    [Fact]
    public async Task ASaveIsBehindTheEditsBeforeItAndSavesTheirState()
    {
        var path = Workbook(Numbers(3));
        var session = await OpenAsync(path, openWorkbook: Held());
        await UntilIdleAsync(session);
        var before = session.EditAsync(Nth(0), Type(0, "A1", 10));
        var save = session.SaveAsync(path, isSaveAs: false, overwriteChanged: false);
        var after = session.EditAsync(Nth(0), Type(0, "A1", 20));
        Assert.True(await Task.Run(() => _written.Wait(Patience, Token), Token));

        // What was typed meanwhile interrupts nothing, and waits.
        Assert.False(after.IsCompleted);
        _goOn.Set();
        var reply = await SavedAsync(save);
        Assert.Equal((null, (await DoneAsync(before)).State), (reply.Failure, reply.State));
        Assert.Equal(reply.State, session.Status.SavedState);
        await DoneAsync(after);
        Assert.True(session.Status.IsDirty);
        Assert.Equal(10, Read(path).A1);
        Assert.Equal(CellValue.Num(20), ValueOf(session, 0, "A1"));

        // Back to what the file has, and past it.
        await DoneAsync(session.EditAsync(editor => editor.Undo()));
        Assert.False(session.Status.IsDirty);
        await DoneAsync(session.EditAsync(editor => editor.Undo()));
        Assert.True(session.Status.IsDirty);
        await DoneAsync(session.EditAsync(editor => editor.Redo()));
        Assert.False(session.Status.IsDirty);
    }

    [Fact]
    public async Task AFailedSaveLosesNothing()
    {
        var path = Workbook(Numbers(3));
        var content = await File.ReadAllBytesAsync(path, Token);
        var isBroken = true;
        var session = await OpenAsync(path, openWorkbook: p =>
        {
            var file = XlsxFile.Open(p);
            file.BeforeReplace = _ =>
            {
                if (isBroken)
                {
                    throw new IOException("a broken disk");
                }
            };
            return file;
        });
        await UntilIdleAsync(session);
        await DoneAsync(session.EditAsync(Nth(0), Type(0, "A1", 10)));
        var save = session.SaveAsync(path, isSaveAs: false, overwriteChanged: false);
        var (second, third) = (session.EditAsync(Nth(0), Type(0, "A2", 20)), session.EditAsync(Nth(0), Type(0, "A2", 30)));
        Assert.Equal(SaveProblem.WriteFailed, (await SavedAsync(save)).Failure?.Problem);
        await DoneAsync(second);
        await DoneAsync(third);
        Assert.Equal(content, await File.ReadAllBytesAsync(path, Token));
        Assert.Equal((CellValue.Num(10), CellValue.Num(30), true), (ValueOf(session, 0, "A1"), ValueOf(session, 0, "A2"), session.Status.IsDirty));
        await DoneAsync(session.EditAsync(editor => editor.Undo()));
        Assert.Equal(CellValue.Num(20), ValueOf(session, 0, "A2"));

        isBroken = false;
        Assert.Null((await SavedAsync(session.SaveAsync(path, isSaveAs: false, overwriteChanged: false))).Failure);
        Assert.False(session.Status.IsDirty);
        Assert.Equal(10, Read(path).A1);
    }

    [Fact]
    public async Task ACurrentWorkbookIsSavedWithoutTheFlag()
    {
        // The file asks for a calculation, which it gets when it is opened.
        var path = Write(new XlsxBuilder().Workbook(after: "<calcPr fullCalcOnLoad=\"1\"/>").Sheet(Sheet("A1+1", 5)).Build());
        var session = await ReadAsync(path);
        await DoneAsync(session.EditAsync(Nth(0), Type(0, "A1", 10)));
        var reply = await SavedAsync(session.SaveAsync(path, isSaveAs: false, overwriteChanged: false));
        Assert.Equal((null, 0), (reply.Failure, reply.NotCurrent));
        Assert.Equal((10, 11, false), Read(path));
    }

    [Fact]
    public async Task AWorkbookWithAStaleCellIsSavedWithTheFlag()
    {
        var path = Workbook(Sheet("WEBSERVICE(A1)", 5));
        var session = await ReadAsync(path);
        await DoneAsync(session.EditAsync(Nth(0), Type(0, "A1", 10)));
        var reply = await SavedAsync(session.SaveAsync(path, isSaveAs: false, overwriteChanged: false));
        Assert.Equal((null, 1), (reply.Failure, reply.NotCurrent));
        Assert.Equal((10, 5, true), Read(path));
    }

    [Theory]
    [InlineData("<calcPr calcMode=\"manual\"/>", 11, false)]
    [InlineData("<calcPr calcMode=\"manual\" calcOnSave=\"0\"/>", 2, true)]
    public async Task AWorkbookThatIsCalculatedByHandIsCalculatedForASave(string settings, double result, bool hasFlag)
    {
        var path = Write(new XlsxBuilder().Workbook(after: settings).Sheet(Sheet("A1+1", 2)).Build());
        var session = await ReadAsync(path);
        await DoneAsync(session.EditAsync(Nth(0), Type(0, "A1", 10)));
        await UntilIdleAsync(session);
        Assert.Equal(CalcPhase.WaitsForUser, session.Status.Calculation.Phase);
        Assert.Null((await SavedAsync(session.SaveAsync(path, isSaveAs: false, overwriteChanged: false))).Failure);
        Assert.Equal((10, result, hasFlag), Read(path));
        Assert.Equal(CellValue.Num(result), ValueOf(session, 0, "B1"));
        Assert.True(session.Status.Calculation.IsManual);
    }

    [Theory]
    [InlineData("")]
    [InlineData(ByHand)]
    public async Task ASaveCalculatesForAMomentOnly(string settings)
    {
        var path = Write(new XlsxBuilder().Workbook(after: settings).Sheet(Rows(5_000, i => Formula($"B{i}", $"$A$1*{i}", i))).Build());
        var session = await ReadAsync(path);

        // Each look at the clock is a second. The save is there before the calculation can go on behind the edit.
        Tick = 1_000;
        var edit = session.EditAsync(Nth(0), Type(0, "A1", 10));
        var reply = await SavedAsync(session.SaveAsync(path, isSaveAs: false, overwriteChanged: false));
        await DoneAsync(edit);
        Assert.Equal((null, 0), (reply.Failure, reply.NotCurrent));
        Assert.True(Read(path).Flag);

        // The calculation goes on, or waits again for the user.
        Tick = 0;
        await UntilIdleAsync(session);
        Assert.Equal(settings.Length == 0 ? CalcPhase.Idle : CalcPhase.WaitsForUser, session.Status.Calculation.Phase);
        Assert.Equal(CellValue.Num(settings.Length == 0 ? 50_000 : 5_000), ValueOf(session, 0, "B5000"));
    }

    [Fact]
    public async Task AnUntouchedWorkbookIsCopiedAsItIs()
    {
        var path = Write(new XlsxBuilder().Sheet(Sheet("WEBSERVICE(A1)", 5)).Build());
        var session = await ReadAsync(path);
        var target = NewPath();
        Assert.Null((await SavedAsync(session.SaveAsync(target, isSaveAs: true, overwriteChanged: false))).Failure);
        Assert.Equal((1, 5, false), Read(target));
    }

    [Fact]
    public async Task ATextFileBecomesAWorkbookWithItsFirstSave()
    {
        var path = Text("id;name\n1;a\n2;b\n");
        var content = await File.ReadAllBytesAsync(path, Token);
        var session = await ReadAsync(path);
        await DoneAsync(session.EditAsync(Nth(0), TypeFormula(0, "C2", "A2+A3")));

        // Not over itself, whatever anybody says; the user has a choice after that.
        Assert.Equal(SaveProblem.TargetIsNoWorkbook, (await SavedAsync(session.SaveAsync(path, isSaveAs: true, overwriteChanged: true))).Failure?.Problem);
        Assert.NotNull(session.Csv);
        var target = NewPath();
        var save = session.SaveAsync(target, isSaveAs: true, overwriteChanged: false);
        var retype = session.SetColumnTypeAsync(0, ColumnType.Text);
        Assert.Null((await SavedAsync(save)).Failure);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => retype.WaitAsync(Patience, Token));
        Assert.Null(session.Csv);
        Assert.False(session.Status.IsDirty);
        Assert.Equal(content, await File.ReadAllBytesAsync(path, Token));
        using (var saved = XlsxFile.Open(target))
        {
            saved.ReadAll(Token);
            Assert.Equal(3, saved.Workbook.Sheets[0].Cells.Get(1, 2).Number);
        }

        // From now on it is the file that is open.
        await DoneAsync(session.EditAsync(Nth(0), Type(0, "A2", 5)));
        Assert.Null((await SavedAsync(session.SaveAsync(target, isSaveAs: false, overwriteChanged: false))).Failure);
    }

    [Fact]
    public async Task ATypeCanBeChangedBehindASaveOfATextFileThatFailed()
    {
        var path = Text("id;name\n1;a\n2;b\n");
        var session = await ReadAsync(path);
        Assert.NotNull((await SavedAsync(session.SaveAsync(path, isSaveAs: true, overwriteChanged: true))).Failure);
        await session.SetColumnTypeAsync(0, ColumnType.Text).WaitAsync(Patience, Token);
        var target = NewPath();
        Assert.Null((await SavedAsync(session.SaveAsync(target, isSaveAs: true, overwriteChanged: false))).Failure);
        using var saved = XlsxFile.Open(target);
        saved.ReadAll(Token);
        Assert.Equal(CellKind.Text, saved.Workbook.Sheets[0].Cells.Get(1, 0).Kind);
    }

    [Fact]
    public async Task ASaveWaitsForTheWholeFile()
    {
        Rest.Reset();
        var path = Workbook(Numbers(300), Sheet("Sheet1!A1+1", 2));
        var session = await OpenAsync(path);
        var save = session.SaveAsync(path, isSaveAs: false, overwriteChanged: false);
        await Task.Delay(50, Token);
        Assert.False(save.IsCompleted);
        Rest.Set();
        Assert.Null((await SavedAsync(save)).Failure);
    }

    [Fact]
    public async Task ASheetThatCannotBeReadStaysAsItIs()
    {
        var path = Workbook(Numbers(3), Numbers(3) + "<bad");
        var session = await ReadAsync(path);
        Assert.NotNull(session.FailureOf(Nth(1)));
        await DoneAsync(session.EditAsync(Nth(0), Type(0, "A1", 10)));
        Assert.Null((await SavedAsync(session.SaveAsync(path, isSaveAs: false, overwriteChanged: false))).Failure);
        using var saved = XlsxFile.Open(path);
        saved.ReadSheet(saved.Workbook.Sheets[0], Token);
        Assert.Equal(10, saved.Workbook.Sheets[0].Cells.Get(0, 0).Number);
        Assert.Throws<XlsxFormatException>(() => saved.ReadSheet(saved.Workbook.Sheets[1], Token));
    }

    [Fact]
    public async Task APartOfAFileIsNotSaved()
    {
        var session = await OpenAsync(Text("id;name\n1;a\n2;b\n3;c\n"), new CsvOptions(MaxRows: 3));
        var target = NewPath();
        Assert.Equal(SaveProblem.NotRead, (await SavedAsync(session.SaveAsync(target, isSaveAs: true, overwriteChanged: false))).Failure?.Problem);
        Assert.False(File.Exists(target));
    }

    [Fact]
    public async Task TwoSavesAreMadeOneAfterTheOther()
    {
        var path = Workbook(Numbers(3));
        var session = await ReadAsync(path);
        var first = session.SaveAsync(path, isSaveAs: false, overwriteChanged: false);
        var edit = session.EditAsync(Nth(0), Type(0, "A1", 10));
        var second = session.SaveAsync(path, isSaveAs: false, overwriteChanged: false);
        Assert.Equal((null, 0L), ((await SavedAsync(first)).Failure, (await SavedAsync(first)).State));
        Assert.Equal((null, (await DoneAsync(edit)).State), ((await SavedAsync(second)).Failure, (await SavedAsync(second)).State));
        Assert.Equal(10, Read(path).A1);
    }

    [Fact]
    public async Task NoFileIsReplacedThatNobodyWasAskedAbout()
    {
        var path = Workbook(Numbers(3));
        var other = Workbook(Numbers(1));
        var content = await File.ReadAllBytesAsync(other, Token);
        var session = await ReadAsync(path);
        Assert.Equal(SaveProblem.TargetExists, (await SavedAsync(session.SaveAsync(other, isSaveAs: true, overwriteChanged: false))).Failure?.Problem);
        Assert.Equal(content, await File.ReadAllBytesAsync(other, Token));

        // The file of another program is asked about too, and replaced when the user says so.
        await File.WriteAllBytesAsync(path, content, Token);
        Assert.Equal(SaveProblem.OriginalChanged, (await SavedAsync(session.SaveAsync(path, isSaveAs: false, overwriteChanged: false))).Failure?.Problem);
        Assert.Null((await SavedAsync(session.SaveAsync(path, isSaveAs: false, overwriteChanged: true))).Failure);
        Assert.Null((await SavedAsync(session.SaveAsync(other, isSaveAs: true, overwriteChanged: true))).Failure);
        using var saved = XlsxFile.Open(other);
        saved.ReadAll(Token);
        Assert.Equal(3, saved.Workbook.Sheets[0].Cells.RowCount);
    }

    // The save takes a while, and another program can use the name meanwhile.
    [Fact]
    public async Task AFileThatAppearsDuringASaveAsStaysAsItIs()
    {
        var target = NewPath();
        var content = await File.ReadAllBytesAsync(Workbook(Numbers(2)), Token);
        var isThere = false;
        var session = await OpenAsync(Workbook(Numbers(3)), openWorkbook: p =>
        {
            var file = XlsxFile.Open(p);
            file.BeforeReplace = _ =>
            {
                if (!isThere)
                {
                    isThere = true;
                    File.WriteAllBytes(target, content);
                }
            };
            return file;
        });
        await UntilIdleAsync(session);
        await DoneAsync(session.EditAsync(Nth(0), Type(0, "A1", 10)));
        Assert.Equal(SaveProblem.TargetExists, (await SavedAsync(session.SaveAsync(target, isSaveAs: true, overwriteChanged: false))).Failure?.Problem);
        Assert.Equal(content, await File.ReadAllBytesAsync(target, Token));
        Assert.True(session.Status.IsDirty);

        // The user agrees.
        Assert.Null((await SavedAsync(session.SaveAsync(target, isSaveAs: true, overwriteChanged: true))).Failure);
        Assert.Equal((10, false), (Read(target).A1, session.Status.IsDirty));
    }

    [Fact]
    public async Task ANewWorkbookIsCleanAndGetsItsFileWithTheFirstSave()
    {
        var session = Keep(await WorkbookSession.NewAsync("Sheet1", letter: false, System.Globalization.CultureInfo.InvariantCulture, new DateOnly(2026, 6, 15), default, Seams()).WaitAsync(Patience, Token));
        await UntilIdleAsync(session);
        Assert.False(session.Status.IsDirty);
        await DoneAsync(session.EditAsync(Nth(0), Type(0, "A1", 10)));
        var target = NewPath();
        Assert.Null((await SavedAsync(session.SaveAsync(target, isSaveAs: true, overwriteChanged: false))).Failure);
        Assert.Equal(10, Read(target).A1);
        await DoneAsync(session.EditAsync(Nth(0), Type(0, "A1", 20)));
        Assert.Null((await SavedAsync(session.SaveAsync(target, isSaveAs: false, overwriteChanged: false))).Failure);
        Assert.Equal(20, Read(target).A1);
    }

    [Fact]
    public async Task TheEndOfTheSessionCancelsASave()
    {
        var path = Workbook(Numbers(3));
        var session = await ReadAsync(path);
        session.Dispose();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => session.SaveAsync(path, isSaveAs: false, overwriteChanged: false).WaitAsync(Patience, Token));
    }

    [Fact]
    public void EveryExceptionOfASaveHasAProblemOfItsOwn()
    {
        Assert.Equal(
            [
                SaveProblem.NotWritable, SaveProblem.DiskFull, SaveProblem.WriteFailed, SaveProblem.CheckFailed, SaveProblem.OriginalChanged, SaveProblem.Other, SaveProblem.Other, SaveProblem.Other,
                SaveProblem.Other, SaveProblem.TargetExists, SaveProblem.Other,
            ],
            Enum.GetValues<SaveFailureReason>().Select(reason => SaveProblems.Of(new SaveFailureException(reason, "x")).Problem));
        Assert.Equal(
            [
                new SaveFailure(SaveProblem.TableHeader, Nth(1), At("B2")), new SaveFailure(SaveProblem.CheckFailed), new SaveFailure(SaveProblem.CheckFailed), new SaveFailure(SaveProblem.CheckFailed),
                new SaveFailure(SaveProblem.TargetIsNoWorkbook),
            ],
            Enum.GetValues<XlsxSaveProblem>().Select(problem => SaveProblems.Of(problem == XlsxSaveProblem.TableHeader
                ? new XlsxSaveException(problem, Nth(1), At("B2")) : new XlsxSaveException(problem, "x"))));
        Assert.Equal((SaveProblem.TooLarge, SaveProblem.Other), (SaveProblems.Of(new XlsxLimitException(XlsxLimitKind.CellText, "x")).Problem, SaveProblems.Of(new InvalidOperationException("x")).Problem));
    }
}
