using System.Xml;
using Raffica.Core.Saving;
using Raffica.Sheets.Model;
using Raffica.Sheets.Xlsx.Reading;
using Raffica.Sheets.Xlsx.Writing;

namespace Raffica.Sheets.Xlsx;

/// <summary>
/// An open XLSX or XLSM file. <see cref="Open(string, XlsxLimits?)"/> reads the workbook, its names and its styles; the cells of a sheet are read when they are asked
/// for, the first rows alone if need be. A failed read is an <see cref="XlsxFormatException"/>, an <see cref="XlsxLimitException"/> or, where the file itself
/// cannot be read, an <see cref="IOException"/>; it leaves the sheet not loaded and fails again when it is tried again. One thread at a time uses the file and its workbook.
/// </summary>
public sealed partial class XlsxFile : IDisposable
{
    // What the sheets and shared strings are read from. A save over the file does not change it, see Take.
    private PackageIndex _package;
    private readonly SharedStrings _strings;

    // One for each sheet of the workbook, null for a sheet that is no worksheet.
    private readonly List<SheetReader?> _sheets = [];
    private string? _fullPath;

    // The file as it is now, which a save starts from.
    private SaveSource _source;
    private StyleCounts _knownStyles;

    // Which sheets are selected in that file, where the view in the model may say something else: it was read from the first file or changed for another one.
    private readonly Dictionary<int, bool> _selection = [];
    private bool _isDisposed;

    private XlsxFile(string? path, FileStamp? stamp, FileImage image, PackageIndex package, XlsxLimits limits)
    {
        Path = path;
        _fullPath = path is null ? null : System.IO.Path.GetFullPath(path);
        Stamp = stamp;
        _package = package;
        _source = new SaveSource(image, package, limits);

        // One name table for all parts, so that a name is the same instance in each of them.
        var names = new NameTable();
        var totals = new ReadTotals(limits);
        using (var reader = package.CreateReader(package.Workbook, names))
        {
            foreach (var part in package.Sheets)
            {
                var sheet = Workbook.AddSheet(part.Name);
                sheet.IsLoaded = false;
                sheet.Visibility = part.Visibility;
                sheet.Kind = part.RelationshipType switch
                {
                    Names.WorksheetType => SheetKind.Cells,
                    Names.ChartsheetType => SheetKind.Chart,
                    _ => SheetKind.Other,
                };
            }

            Workbook.FillActiveSheet(package.ActiveTab);
            WorkbookReader.Read(reader, Workbook, package.Workbook.OriginalString, totals);
        }

        if (package.Styles is { } styles)
        {
            using var reader = package.CreateReader(styles, names);
            StylesReader.Read(reader, Workbook.Styles, styles.OriginalString, limits, totals);
        }

        if (package.Theme is { } theme)
        {
            Workbook.Theme = ThemeReader.Read(package, theme, names);
        }

        _strings = new SharedStrings(package, Workbook.Strings, limits);
        for (var i = 0; i < package.Sheets.Count; i++)
        {
            var sheet = Workbook.Sheets[i];
            _sheets.Add(sheet.Kind == SheetKind.Cells ? new SheetReader(package, names, package.Sheets[i].Part, Workbook, sheet, _strings, limits, totals) : null);
        }

        _knownStyles = StyleCounts.Of(Workbook.Styles);
        Workbook.MarkClean();
    }

    public Workbook Workbook { get; } = new();

    /// <summary>Where the opened file is, null for one that was opened from memory. Only a save over another hard link of the file changes it.</summary>
    public string? Path { get; private set; }

    /// <summary>Whether everything was read: every worksheet and every shared string. A chart sheet has no cells to read and does not count.</summary>
    public bool IsComplete => _strings.IsComplete && !_sheets.Where((reader, i) => reader is not null && !Workbook.Sheets[i].IsLoaded).Any();

    /// <summary>The stamp of the file, taken before it was read or when it was saved.</summary>
    internal FileStamp? Stamp { get; private set; }

    /// <summary>
    /// Opens a file, which is read into memory; another program may have it open. An <see cref="IOException"/> or <see cref="UnauthorizedAccessException"/> goes to the
    /// caller. A large file is read to its end behind the call: when that fails, or another program changes the file meanwhile, whatever needs the rest is an
    /// <see cref="IOException"/> too, and a save a <see cref="SaveFailureException"/>.
    /// </summary>
    public static XlsxFile Open(string path, XlsxLimits? limits = null) => Open(path, limits, null);

    /// <summary>For tests: as the other one, see <see cref="FileImage.Read"/>.</summary>
    internal static XlsxFile Open(string path, XlsxLimits? limits, Action<int>? beforePiece)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        var stamp = StampOf(path);
        return Open(path, stamp, FileImage.Read(path, beforePiece), limits ?? XlsxLimits.Default);
    }

    /// <summary>Opens a file held in memory, which must not change while the file is open.</summary>
    public static XlsxFile Open(ReadOnlyMemory<byte> file, XlsxLimits? limits = null) => Open(null, null, new FileImage(file), limits ?? XlsxLimits.Default);

    /// <summary>
    /// Reads the rows of a sheet with an index below <paramref name="stopRow"/> that were not read yet, and the shared strings they use.
    /// When no row is left the sheet is read to its end and loaded. A cancelled read goes on where it was with the next call.
    /// </summary>
    public void ReadRows(Worksheet sheet, int stopRow, CancellationToken token = default) => ReaderOf(sheet)?.ReadTo(stopRow, token);

    /// <summary>Reads the rest of a sheet. A cancelled read goes on where it was with the next call.</summary>
    public void ReadSheet(Worksheet sheet, CancellationToken token = default) => ReaderOf(sheet)?.ReadTo(int.MaxValue, token);

    /// <summary>Reads the rest of every sheet and of the shared strings.</summary>
    public void ReadAll(CancellationToken token = default)
    {
        ObjectDisposedException.ThrowIf(_isDisposed, this);
        foreach (var sheet in Workbook.Sheets)
        {
            ReadSheet(sheet, token);
        }

        _strings.ReadAll(token);
    }

    public void Dispose()
    {
        if (_isDisposed)
        {
            return;
        }

        _isDisposed = true;
        foreach (var sheet in _sheets)
        {
            sheet?.Dispose();
        }

        _strings.Dispose();
        _package.Dispose();
        _source.Package.Dispose();
    }

    /// <summary>The table parts of a sheet as far as it was read, in the order of the file.</summary>
    internal IReadOnlyList<TablePart> TablePartsOf(Worksheet sheet) => ReaderOf(sheet)?.TableParts ?? [];

    /// <summary>Lets go of everything that was read of a sheet, which is then an empty one that is not loaded and cannot be read again.</summary>
    internal void Forget(int sheet)
    {
        _sheets[sheet]?.Dispose();
        _sheets[sheet] = null;
        Workbook.ForgetSheet(sheet);
    }

    private static XlsxFile Open(string? path, FileStamp? stamp, FileImage file, XlsxLimits limits)
    {
        var package = PackageIndex.Open(file, limits);
        try
        {
            return new XlsxFile(path, stamp, file, package, limits);
        }
        catch
        {
            package.Dispose();
            throw;
        }
    }

    // Of the file itself: a link has a length and a time of its own.
    private static FileStamp? StampOf(string path) => FileStamp.Of(AtomicFile.ResolveLink(System.IO.Path.GetFullPath(path)));

    private SheetReader? ReaderOf(Worksheet sheet)
    {
        ArgumentNullException.ThrowIfNull(sheet);
        ObjectDisposedException.ThrowIf(_isDisposed, this);
        return sheet.Index < _sheets.Count && ReferenceEquals(Workbook.Sheets[sheet.Index], sheet)
            ? _sheets[sheet.Index]
            : throw new ArgumentException("The sheet does not belong to this file.", nameof(sheet));
    }
}
