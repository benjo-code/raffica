using System.IO.Compression;
using Raffica.Core.Saving;
using Raffica.Sheets.Editing;
using Raffica.Sheets.Model;
using Raffica.Sheets.Tests.Editing;
using Raffica.Sheets.Tests.Support;
using Raffica.Sheets.Xlsx;
using Xunit;

namespace Raffica.Sheets.Tests.Xlsx;

/// <summary>A drive that fails, and a file that another program cuts off or writes over, while a large file is read: never a broken workbook, never two states mixed.</summary>
public sealed class FileReadFailureTests : IDisposable
{
    // Of the sheet in the middle of the file, which opening it does not need.
    private const int Inside = 2;

    private readonly TempFolder _folder = new();
    private readonly string _path;
    private readonly byte[] _bytes;
    private readonly int _last;

    public FileReadFailureTests()
    {
        var noise = new byte[4 * FileImage.PieceBytes];
        new Random(1).NextBytes(noise);
        _bytes = new XlsxBuilder()
            .SharedStrings("text")
            .Sheet("<row r=\"1\"><c r=\"A1\" t=\"s\"><v>0</v></c></row>")
            .Sheet($"<!--{Convert.ToBase64String(noise)}--><row r=\"1\"><c r=\"A1\"><v>7</v></c></row>")
            .Build();
        _last = (_bytes.Length - 1) / FileImage.PieceBytes;
        _path = Path.Combine(_folder.Path, "large.xlsx");
        File.WriteAllBytes(_path, _bytes);

        // A file system with coarse times gives a change right after this the same time.
        File.SetLastWriteTimeUtc(_path, DateTime.UtcNow.AddHours(-1));
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private string Target => Path.Combine(_folder.Path, "target.xlsx");

    public void Dispose() => _folder.Dispose();

    private static Action<int> FailAt(int piece, Func<Exception> failure) => i =>
    {
        if (i == piece)
        {
            throw failure();
        }
    };

    private static IOException Gone() => new("The network name is no longer available.");

    [Fact]
    public void AFailedReadIsAnIoErrorWhereverItHappens()
    {
        Assert.True(_last > Inside);
        Func<Exception>[] failures = [Gone, () => new EndOfStreamException(), () => new UnauthorizedAccessException()];
        foreach (var failure in failures)
        {
            for (var piece = 0; piece <= _last; piece++)
            {
                Assert.ThrowsAny<IOException>(() =>
                {
                    using var file = XlsxFile.Open(_path, null, FailAt(piece, failure));
                    file.ReadAll(Token);
                });
            }

            // The directory at the end.
            Assert.ThrowsAny<IOException>(() => XlsxFile.Open(_path, null, FailAt(_last, failure)));
        }

        // Nobody has it open now.
        using var alone = new FileStream(_path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
    }

    [Fact]
    public void AFailedReadOfTheListOfPartsOrOfTheHeadOfAPartIsAnIoErrorToo()
    {
        // Each group has a piece of its own: the parts Open reads, the sheet, and the directory.
        using var stream = new MemoryStream();
        using (var from = new ZipArchive(new MemoryStream(new XlsxBuilder().Sheet("<row r=\"1\"><c r=\"A1\"><v>7</v></c></row>").Build())))
        using (var to = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            Noise(to, "a.bin");
            foreach (var entry in from.Entries.OrderBy(e => e.FullName == "xl/worksheets/sheet1.xml"))
            {
                if (entry.FullName == "xl/worksheets/sheet1.xml")
                {
                    Noise(to, "b.bin");
                }

                using var source = entry.Open();
                using var target = to.CreateEntry(entry.FullName).Open();
                source.CopyTo(target);
            }

            Noise(to, "c.bin");
        }

        File.WriteAllBytes(_path, stream.ToArray());
        var (ofOpen, ofRead) = (0, 0);
        for (var piece = 0; piece <= (stream.Length - 1) / FileImage.PieceBytes; piece++)
        {
            XlsxFile? file = null;
            var error = Record.Exception(() => file = XlsxFile.Open(_path, null, FailAt(piece, Gone)));
            Assert.True(error is null or IOException, error?.ToString());
            ofOpen += error is null ? 0 : 1;
            using (file)
            {
                error = Record.Exception(() => file?.ReadAll(Token));
                Assert.True(error is null or IOException, error?.ToString());
                ofRead += error is null ? 0 : 1;
            }
        }

        // The start and the end of the file and the first group; then the sheet.
        Assert.Equal((3, 1), (ofOpen, ofRead));

        static void Noise(ZipArchive zip, string name)
        {
            var noise = new byte[9 * FileImage.PieceBytes / 4];
            new Random(name[0]).NextBytes(noise);
            using var entry = zip.CreateEntry(name).Open();
            entry.Write(noise);
        }
    }

    [Fact]
    public void ASheetBehindAFailedReadIsAnIoErrorEachTimeAndTheOthersAreRead()
    {
        using var file = XlsxFile.Open(_path, null, FailAt(Inside, Gone));
        Assert.ThrowsAny<IOException>(() => file.ReadSheet(file.Workbook.Sheets[1], Token));
        Assert.ThrowsAny<IOException>(() => file.ReadSheet(file.Workbook.Sheets[1], Token));
        file.ReadSheet(file.Workbook.Sheets[0], Token);
        Assert.Equal("text", file.Workbook.Sheets[0].Cells.Get(0, 0).Text);
    }

    // Nobody can say what is in a file that cannot be read, and it cannot be saved either, but nothing in it is known to be in the way. An edit that moves nothing goes on.
    [Fact]
    public void AnUnreadableFileIsNoObstacle()
    {
        var noise = new byte[4 * FileImage.PieceBytes];
        new Random(1).NextBytes(noise);
        File.WriteAllBytes(_path, new XlsxBuilder().Sheet("<row r=\"1\"><c r=\"A1\"><v>7</v></c></row>").Part("xl/media/image1.png", Convert.ToBase64String(noise), "image/png", "xl/worksheets/sheet1.xml", XlsxBuilder.Rel + "/image").Build());
        using var file = XlsxFile.Open(_path, null, FailAt(Inside, Gone));
        file.ReadAll(Token);
        var book = new EditBook(file.Workbook);

        var marks = book.Marks();
        foreach (var outcome in (EditOutcome[])
            [
                book.Editor.Insert(Nth(0), EditBook.Range("A1"), ShiftKind.InsertRows),
                book.Editor.Move(Nth(0), EditBook.Range("A1"), Nth(0), EditBook.At("B2")),
                book.Editor.RenameSheet(Nth(0), "New"),
            ])
        {
            Assert.Equal((EditRefusal.FileNotReadable, MoveObstacle.None, 0), (outcome.Refusal, outcome.Obstacle, outcome.Changed.Count));
        }

        Assert.Equal((marks, 0), (book.Marks(), book.Editor.Failures));
        Assert.Empty(file.Workbook.Changes);
        EditBook.Done(book.Set("A1", 8));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ASaveOfAFileThatCannotBeReadIsAFailureOfTheSave(bool rewriteAll)
    {
        using var file = XlsxFile.Open(_path, null, FailAt(Inside, Gone));
        var error = await Assert.ThrowsAsync<SaveFailureException>(() => file.SaveAsync(Target, new XlsxSaveOptions(RewriteAll: rewriteAll), Token));
        Assert.Equal(SaveFailureReason.WriteFailed, error.Reason);
        Assert.Equal([_path], Directory.GetFiles(_folder.Path));
    }

    [Fact]
    public async Task AWrittenFileThatCannotBeReadBackIsAFailureOfTheSave()
    {
        using var file = XlsxFile.Open(_path);
        for (var piece = 0; piece <= _last; piece++)
        {
            file.BeforeReadBack = FailAt(piece, Gone);
            var error = await Assert.ThrowsAsync<SaveFailureException>(() => file.SaveAsync(Target, null, Token));
            Assert.Equal(SaveFailureReason.WriteFailed, error.Reason);
            Assert.Equal([_path], Directory.GetFiles(_folder.Path));
        }

        file.BeforeReadBack = null;
        await file.SaveAsync(Target, null, Token);
        using var saved = XlsxFile.Open(Target);
        saved.ReadAll(Token);
        Assert.Equal(CellValue.Num(7), saved.Workbook.Sheets[1].Cells.Get(0, 0));
    }

    [Fact]
    public void AFileCutOffWhileItIsReadIsAnIoError() => AssertChangeIsSeen(file => file.SetLength(FileImage.PieceBytes));

    [Fact]
    public void AFileWrittenOverWhileItIsReadIsAnIoError() => AssertChangeIsSeen(file =>
    {
        file.Position = FileImage.PieceBytes;
        file.Write(new byte[2 * FileImage.PieceBytes]);
    });

    // The change comes after the package was opened from the last piece and before the first ones are read. The other program still has the file open.
    private void AssertChangeIsSeen(Action<FileStream> change)
    {
        using var isChanged = new ManualResetEventSlim();
        using var image = FileImage.Read(_path, i =>
        {
            if (i < _last)
            {
                isChanged.Wait();
            }
        });
        image.Need(image.Length - 10, 10);
        using (var other = new FileStream(_path, FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete))
        {
            try
            {
                change(other);
                other.Flush();
            }
            finally
            {
                // Whatever happened: disposing the image waits for the thread that reads.
                isChanged.Set();
            }

            Assert.ThrowsAny<IOException>(() => image.All());
        }

        Assert.True(image.Partial[^10..].SequenceEqual(_bytes.AsSpan()[^10..]));
    }
}
