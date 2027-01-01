using System.IO.Compression;
using Raffica.Core.Saving;
using Raffica.Sheets.Model;
using Raffica.Sheets.Xlsx.Reading;
using Raffica.Sheets.Xlsx.Writing;

namespace Raffica.Sheets.Xlsx;

/// <summary>
/// A workbook as it was at one moment, with what is needed to write it into a file: nothing in it is changed by what becomes of the workbook and its file afterwards.
/// </summary>
internal sealed class FrozenWorkbook
{
    private int _isWritten;

    /// <summary>The workbook. Writing it brings it into the form of the file.</summary>
    public required Workbook Workbook { get; init; }

    /// <summary>The bytes of the file that was open. They never change, a save makes another image.</summary>
    public required FileImage Image { get; init; }

    public required XlsxLimits Limits { get; init; }

    /// <summary>The sheets of that file, in its order.</summary>
    public required IReadOnlyList<SheetId> Sheets { get; init; }

    /// <summary>The sheets that are not in that file any more.</summary>
    public required FormerParts Former { get; init; }

    /// <summary>What is left of the texts that only removed sheets had.</summary>
    public required FormerTexts Texts { get; init; }

    public required SheetNumbers Numbers { get; init; }

    /// <summary>Knows the parts that go with the cells.</summary>
    public required MovingParts Moving { get; init; }

    /// <summary>The table parts of each sheet.</summary>
    public required IReadOnlyDictionary<SheetId, IReadOnlyList<TablePart>> TableParts { get; init; }

    public required StyleCounts KnownStyles { get; init; }

    public required Dictionary<SheetId, bool> Selection { get; init; }

    public required ShiftedParts Shifted { get; init; }

    /// <summary>Whether the file has nothing of the workbook, so that all of it is written.</summary>
    public required bool IsConverted { get; init; }

    public required bool KeepCalcChain { get; init; }

    /// <summary>For tests: wraps the stream an entry is written to.</summary>
    public Func<string, Stream, Stream>? WrapPartWrite { get; set; }

    /// <summary>Makes sure that only one copy is written from this.</summary>
    /// <exception cref="InvalidOperationException">One was.</exception>
    public void Use()
    {
        if (Interlocked.Exchange(ref _isWritten, 1) != 0)
        {
            throw new InvalidOperationException("A frozen workbook is written once.");
        }
    }
}

public sealed partial class XlsxFile
{
    /// <summary>
    /// The workbook as it is now, for <see cref="WriteCopyAsync"/>. Costs little (<see cref="Workbook.Freeze"/>); the workbook can be edited, saved and closed at once.
    /// Not while a save runs, which changes the workbook on another thread.
    /// </summary>
    /// <exception cref="InvalidOperationException">A save runs, or the workbook cannot be saved, see <see cref="SaveAsync"/>.</exception>
    internal FrozenWorkbook Freeze()
    {
        CheckCanSave();
        if (Volatile.Read(ref _runningSaves) != 0)
        {
            throw new InvalidOperationException("A workbook is not frozen while it is saved.");
        }

        return new FrozenWorkbook
        {
            Workbook = Workbook.Freeze(),
            Image = _source.Image,
            Limits = _source.Limits,
            Sheets = _source.Sheets,
            Former = _source.Former,
            Texts = _source.Texts,
            Numbers = _source.Numbers,
            Moving = _moving.ForCopy(),

            // The reader of a sheet that is not read to its end still adds to its list. Nothing is written of such a sheet.
            TableParts = Workbook.Sheets.ToDictionary(sheet => sheet.Id, sheet => sheet.IsLoaded ? [.. TablePartsOf(sheet)] : (IReadOnlyList<TablePart>)[]),
            KnownStyles = _knownStyles,
            Selection = new Dictionary<SheetId, bool>(_selection),
            Shifted = _shifted,
            IsConverted = _isConverted,
            KeepCalcChain = KeepCalcChain,
        };
    }

    /// <summary>
    /// Writes a frozen workbook into a file, on any thread. It is a copy: the workbook it was made of does not know of it, is changed as before and has the file it had.
    /// The file is written next to the target and then takes its place, so the target is the old one or the new one; it may be the very file that is open. Whoever opens
    /// the copy calculates. It is compressed for speed, and checked for its entries and for whole and well-formed parts; it is not read back as a workbook, as a save is.
    /// </summary>
    /// <param name="frozen">The workbook, which is used up.</param>
    /// <param name="path">The target. A file that is there is replaced, whatever it is.</param>
    /// <param name="token">Gives the copy up. The target is as it was then.</param>
    /// <returns>The length of the file.</returns>
    /// <exception cref="SaveFailureException">
    /// The file could not be written, or the opened one could not be read, or a sheet was removed and the shared strings or the cells of another sheet are not understood, so
    /// that nobody can tell which texts went with it.
    /// </exception>
    /// <exception cref="XlsxSaveException">The workbook holds something Excel refuses a file for, or the written file failed its check.</exception>
    /// <exception cref="NotSupportedException">A table was added.</exception>
    /// <exception cref="InvalidOperationException">A copy was written from the frozen workbook before.</exception>
    /// <exception cref="XlsxLimitException">A text or formula is longer than a cell can hold.</exception>
    internal static Task<long> WriteCopyAsync(FrozenWorkbook frozen, string path, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(frozen);
        ArgumentException.ThrowIfNullOrEmpty(path);
        var target = System.IO.Path.GetFullPath(path);
        return Task.Run(
            () =>
            {
                frozen.Use();
                return WriteCopy(frozen, target, token);
            },
            token);
    }

    private static long WriteCopy(FrozenWorkbook frozen, string target, CancellationToken token)
    {
        var temporary = AtomicFile.NewTemporaryPath(target);
        try
        {
            var resolved = AtomicFile.ResolveLink(target);
            var metadata = AtomicFile.TargetMetadata.Read(resolved);

            // An index of its own: that of the opened file belongs to the thread of the workbook.
            var image = new FileImage(BytesOf(frozen.Image));
            using var package = PackageIndex.Open(image, frozen.Limits);
            var source = new SaveSource(image, package, frozen.Limits, frozen.Sheets) { Former = frozen.Former, Texts = frozen.Texts, Numbers = frozen.Numbers };
            var options = new XlsxSaveOptions(CachedValues: CachedValues.NotCurrent, RewriteAll: frozen.IsConverted);
            var plan = new SavePlan(source, frozen.Workbook, sheet => frozen.TableParts[sheet.Id], frozen.KnownStyles, frozen.Selection, frozen.Moving, frozen.Shifted, options, frozen.KeepCalcChain, token);
            long length;

            // A new copy is for the user alone: it lies where nobody was asked about it.
            using (var stream = CreateTemporary(temporary, metadata.UnixMode ?? (UnixFileMode.UserRead | UnixFileMode.UserWrite)))
            {
                WriteEntries(source, stream, plan, CompressionLevel.Fastest, frozen.WrapPartWrite, token);
                SaveGuard.CheckCopy(plan, source, stream, token);
                length = stream.Length;
            }

            AtomicFile.FlushToDisk(temporary);
            metadata.ApplyTo(temporary);
            token.ThrowIfCancellationRequested();
            AtomicFile.MoveIntoPlace(temporary, resolved);
            metadata.AfterReplace(resolved);
            return length;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw AtomicFile.FailureOf(ex, "The copy could not be written.");
        }
        finally
        {
            DeleteQuietly(temporary);
        }
    }

    private static ReadOnlyMemory<byte> BytesOf(FileImage image)
    {
        try
        {
            return image.All();
        }
        catch (ObjectDisposedException)
        {
            throw new SaveFailureException(SaveFailureReason.WriteFailed, "The file was closed before it was read to its end.");
        }
    }
}
