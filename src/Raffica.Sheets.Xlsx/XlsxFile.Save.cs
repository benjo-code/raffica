using System.Xml;
using Raffica.Core.Saving;
using Raffica.Sheets.Model;
using Raffica.Sheets.Xlsx.Writing;

namespace Raffica.Sheets.Xlsx;

/// <summary>What the caller of a save knows of the results the formulas have. A save never leaves a result that may be old as a current one.</summary>
public enum CachedValues
{
    /// <summary>
    /// Nobody calculated, so the results are those of the file. Whoever opens it calculates when something changed that a formula can read: a cell, a result, a name, a
    /// merged range, a table, or whether a row is hidden.
    /// </summary>
    NotCalculated,

    /// <summary>The caller calculated, or began to, and some results are not what they should be. Whoever opens the file calculates when anything at all changed.</summary>
    NotCurrent,

    /// <summary>
    /// Every formula has the result that belongs to the workbook as it is, and no program needs to calculate when it opens the file. It does all the same when an error
    /// such as #SPILL! had to be written as #VALUE!.
    /// </summary>
    Current,
}

/// <summary>How a workbook is saved.</summary>
/// <param name="OverwriteChangedOriginal">Whether the opened file is replaced although another program changed it since it was opened.</param>
/// <param name="CachedValues">What the caller knows of the results. An untouched workbook is saved unchanged whatever this says.</param>
/// <param name="RewriteAll">Whether every sheet, the styles and the workbook part are written from the model, changed or not. Reads the whole file first.</param>
public sealed record XlsxSaveOptions(bool OverwriteChangedOriginal = false, CachedValues CachedValues = CachedValues.NotCalculated, bool RewriteAll = false);

/// <summary>What a save did.</summary>
/// <param name="Rewritten">The entries of the package that were written anew or added, in the order of the package. Every other one has the content it had.</param>
/// <param name="Removed">The entries that were left out.</param>
/// <param name="FullCalcOnLoad">Whether the file asks the program that opens it to calculate everything.</param>
public sealed record XlsxSaveReport(IReadOnlyList<string> Rewritten, IReadOnlyList<string> Removed, bool FullCalcOnLoad);

public sealed partial class XlsxFile
{
    /// <summary>For tests: called with the path of the checked temporary file right before it takes the place of the target.</summary>
    internal Action<string>? BeforeReplace { get; set; }

    /// <summary>For tests: wraps the stream an entry is written to.</summary>
    internal Func<string, Stream, Stream>? WrapPartWrite { get; set; }

    /// <summary>For tests: called with the path of the temporary file when it is written and not yet checked.</summary>
    internal Action<string>? AfterPackageWritten { get; set; }

    /// <summary>For tests: called before each piece of the written file is read back, see <see cref="FileImage.Read"/>.</summary>
    internal Action<int>? BeforeReadBack { get; set; }

    /// <summary>
    /// For the corpus tool: keeps the calculation chain although a formula is gone, which gives a file that Excel does not accept. It shows that the check with Excel
    /// finds such a file.
    /// </summary>
    internal bool KeepCalcChain { get; set; }

    /// <summary>
    /// Saves the workbook. Only the parts that changed are written from the model, everything else is copied from the opened file as it is. The file is written next to
    /// the target and then takes its place, so the target is the old file or the new one and never a part of it.
    /// A save over the opened file, by whatever name, makes it the file that is open; after a save to another place the workbook is still changed against the opened one.
    /// The first save of a new workbook makes its target the opened file, wherever it is.
    /// Another file than the opened one is replaced only when it is empty or a zip package, see <see cref="XlsxSaveProblem.TargetIsNoWorkbook"/>.
    /// Before that the written file is compared with the opened one and with the workbook, see <see cref="XlsxSaveException"/>.
    /// The file and its workbook must not be used until the task is done.
    /// </summary>
    /// <exception cref="SaveFailureException">
    /// The file could not be written, the opened one could not be read, or (<see cref="SaveFailureReason.OriginalChanged"/>) the opened file was changed or removed by another program and
    /// <see cref="XlsxSaveOptions.OverwriteChangedOriginal"/> is not set. The target is as it was.
    /// </exception>
    /// <exception cref="NotSupportedException">A sheet or table was added.</exception>
    /// <exception cref="XlsxSaveException">
    /// The workbook holds something Excel refuses a file for, the written file failed its check, or another file that is no workbook package would be replaced. The
    /// target is as it was.
    /// </exception>
    /// <exception cref="InvalidOperationException">The workbook holds only a part of its source (<see cref="Workbook.IsTruncated"/>), or was not read to its end yet.</exception>
    /// <exception cref="XlsxLimitException">A text or formula is longer than a cell can hold.</exception>
    public Task<XlsxSaveReport> SaveAsync(string path, XlsxSaveOptions? options = null, CancellationToken token = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        ObjectDisposedException.ThrowIf(_isDisposed, this);
        if (Workbook.IsTruncated)
        {
            throw new InvalidOperationException("A workbook that holds only a part of its source cannot be saved.");
        }

        // The package behind it has an empty sheet for one that is not loaded.
        if (_isConverted && Workbook.Sheets.Any(s => !s.IsLoaded))
        {
            throw new InvalidOperationException("A workbook that was not read to its end cannot be saved.");
        }

        var target = System.IO.Path.GetFullPath(path);
        return Task.Run(() => Save(target, options ?? new XlsxSaveOptions(), token), token);
    }

    private XlsxSaveReport Save(string target, XlsxSaveOptions options, CancellationToken token)
    {
        var resolved = AtomicFile.ResolveLink(target);

        // The file can have other names (a linked folder, a \\?\ or 8.3 form, a hard link). One the system cannot judge counts as the opened file: a needless question
        // costs less than the changes of another program.
        var isSame = _fullPath is null ? false : PathRules.AreEqual(AtomicFile.ResolveLink(_fullPath), resolved) ? true : FileIdentity.AreSameFile(_fullPath, resolved);
        var isOrigin = isSame != false;
        CheckOriginal();
        var calc = Workbook.Calc;
        var temporary = AtomicFile.NewTemporaryPath(target);
        SaveSource? next = null;
        options = options with { RewriteAll = options.RewriteAll || _isConverted };
        try
        {
            CheckTarget();
            if (options.RewriteAll)
            {
                ReadAll(token);
            }

            var metadata = AtomicFile.TargetMetadata.Read(resolved);
            var plan = new SavePlan(_source, Workbook, TablePartsOf, _knownStyles, _selection, _moving, _shifted, options, KeepCalcChain, token);

            // From here on every entry is in the form of the file, whatever becomes of the save.
            _knownStyles = StyleCounts.Of(Workbook.Styles);
            var report = WritePackage(temporary, plan, metadata, token);
            AfterPackageWritten?.Invoke(temporary);
            next = Reopen(temporary);
            SaveGuard.Check(plan, _source, next, Workbook, token);
            AtomicFile.FlushToDisk(temporary);
            metadata.ApplyTo(temporary);
            var stamp = FileStamp.Of(temporary);
            token.ThrowIfCancellationRequested();
            BeforeReplace?.Invoke(temporary);
            token.ThrowIfCancellationRequested();

            // Again: writing and checking a large workbook takes long enough for another program to save the file.
            CheckOriginal();
            CheckTarget();
            AtomicFile.MoveIntoPlace(temporary, resolved);
            metadata.AfterReplace(resolved);
            if (_isNew)
            {
                Take(next, stamp, plan);
                next = null;
                (Path, _fullPath, _isNew, _isConverted) = (target, target, false, false);
            }
            else if (isOrigin)
            {
                Take(next, stamp, plan);
                next = null;
                if (!PathRules.AreEqual(AtomicFile.ResolveLink(_fullPath!), resolved) && FileIdentity.AreSameFile(_fullPath!, resolved) == false)
                {
                    // Another hard link: only this name has the new file, the one it was opened by still has the old one.
                    (Path, _fullPath) = (target, target);
                }
            }

            return report;
        }
        catch (Exception ex)
        {
            Workbook.FillCalc(calc);
            if (ex is IOException or UnauthorizedAccessException)
            {
                throw AtomicFile.FailureOf(ex, "The file could not be written.");
            }

            throw;
        }
        finally
        {
            next?.Package.Dispose();
            DeleteQuietly(temporary);
        }

        void CheckTarget()
        {
            // One the system cannot judge is looked at too: the opened file is a package anyway.
            if (isSame != true && NewWorkbook.IsOtherFile(resolved))
            {
                throw new XlsxSaveException(XlsxSaveProblem.TargetIsNoWorkbook);
            }
        }

        void CheckOriginal()
        {
            if (isOrigin && !options.OverwriteChangedOriginal && (FileStamp.Of(resolved) is not { } now || now != Stamp))
            {
                throw new SaveFailureException(SaveFailureReason.OriginalChanged, "The file was changed or removed since it was opened.");
            }
        }
    }

    private XlsxSaveReport WritePackage(string temporary, SavePlan plan, AtomicFile.TargetMetadata metadata, CancellationToken token)
    {
        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.ReadWrite, Share = FileShare.None };
        if (metadata.UnixMode is { } mode && !OperatingSystem.IsWindows())
        {
            // Created with the permissions of the replaced file, so a private file is never readable by others, not even briefly.
            options.UnixCreateMode = mode;
        }

        using var stream = new FileStream(temporary, options);
        try
        {
            PackageWriter.Write(_source.Bytes, stream, plan.Replace, plan.Remove, WrapPartWrite, token);
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException or ArgumentException)
        {
            // Data of the opened file that does not inflate, or something in the model that is no XML. The exception has no inner one, whose message could hold content.
            throw new SaveFailureException(SaveFailureReason.WriteFailed, "The workbook could not be written.");
        }

        stream.Position = 0;
        using var zip = new System.IO.Compression.ZipArchive(stream, System.IO.Compression.ZipArchiveMode.Read);
        return new XlsxSaveReport([.. zip.Entries.Select(e => e.FullName).Where(plan.Replace.ContainsKey)], [.. plan.Remove], plan.FullCalcOnLoad);
    }

    private SaveSource Reopen(string temporary)
    {
        try
        {
            var image = FileImage.Read(temporary, BeforeReadBack);
            return new SaveSource(image, PackageIndex.Open(image, _source.Limits), _source.Limits);
        }
        catch (Exception ex) when (ex is XlsxFormatException or XlsxLimitException)
        {
            throw new XlsxSaveException(XlsxSaveProblem.PartsChanged, string.Empty);
        }
    }

    /// <summary>
    /// Makes the file just written the opened one. What was not read yet still comes from the package the file was opened with: a save changes no sheet that is not read
    /// and never the shared strings.
    /// </summary>
    private void Take(SaveSource next, FileStamp? stamp, SavePlan plan)
    {
        if (!ReferenceEquals(_source.Package, _package))
        {
            _source.Package.Dispose();
        }

        if (IsComplete)
        {
            _package.Dispose();
            _package = next.Package;
        }

        foreach (var (sheet, isSelected) in plan.Selection)
        {
            _selection[sheet] = isSelected;
        }

        _source = next;
        _shifted = plan.Shifted;
        Stamp = stamp;
        Workbook.MarkClean();
    }

    private static void DeleteQuietly(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Nothing more can be done; the target is right either way.
        }
    }
}
