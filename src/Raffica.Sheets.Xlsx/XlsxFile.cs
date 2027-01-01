using System.Xml;
using Raffica.Core.Saving;
using Raffica.Sheets.Model;
using Raffica.Sheets.Xlsx.Reading;
using Raffica.Sheets.Xlsx.Writing;

namespace Raffica.Sheets.Xlsx;

/// <summary>What a package says it is, whatever the name of its file. A save never changes it, and Excel opens each only under the extension that belongs to it.</summary>
public enum PackageKind
{
    /// <summary>A workbook without macros, .xlsx.</summary>
    Workbook,

    /// <summary>One with macros, .xlsm.</summary>
    MacroWorkbook,

    /// <summary>A template without macros, .xltx.</summary>
    Template,

    /// <summary>One with macros, .xltm.</summary>
    MacroTemplate,

    /// <summary>An add-in, .xlam.</summary>
    AddIn,

    /// <summary>Something that no program calls a workbook, so no extension is known to fit.</summary>
    Other,
}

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

    // One for each sheet that the file had when it was opened, null for a sheet that is no worksheet. A removed sheet keeps its reader, for when it comes back.
    private readonly Dictionary<SheetId, SheetReader?> _sheets = [];
    private string? _fullPath;

    // The files that were open before a save under another name. Nothing is written over one of them without a question.
    private readonly List<string> _formerPaths = [];

    // The file as it is now, which a save starts from.
    private SaveSource _source;
    private StyleCounts _knownStyles;

    // Which sheets are selected in that file, where the view in the model may say something else: it was read from the first file or changed for another one.
    private readonly Dictionary<SheetId, bool> _selection = [];

    // What saves over that file have moved with its cells.
    private ShiftedParts _shifted = ShiftedParts.None;
    private readonly MovingParts _moving = new();

    // A save brings the workbook into the form of the file on another thread.
    private int _runningSaves;
    private bool _isDisposed;

    // Made and not saved yet, so the package a save starts from is none the user has. The first save makes its target the file that is open.
    private bool _isNew;

    // The workbook was there before that package, which has nothing of its sheets and styles.
    private bool _isConverted;

    private XlsxFile(string? path, FileStamp? stamp, FileImage image, PackageIndex package, XlsxLimits limits)
    {
        Path = path;
        _fullPath = path is null ? null : System.IO.Path.GetFullPath(path);
        Stamp = stamp;
        _package = package;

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

            _source = new SaveSource(image, package, limits, IdsOf(Workbook));
            Workbook.FillActiveSheet(_source.ActiveSheet);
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
            _sheets.Add(sheet.Id, sheet.Kind == SheetKind.Cells ? new SheetReader(package, names, package.Sheets[i], Workbook, sheet, _strings, limits, totals) : null);
        }

        _knownStyles = StyleCounts.Of(Workbook.Styles);
        Workbook.HasFile = true;
        Workbook.IsShared = package.Relationships(package.Workbook).Values.Any(relationship => FixedParts.KindOf(relationship) == "revisionHeaders");
        Workbook.ObstacleTo = ObstacleTo;
        Workbook.ObstacleToSheetChange = ObstacleToSheetChange;
        Workbook.MarkClean();
    }

    // Leaves the workbook as changed or unchanged as it was: nothing a user would see differs.
    private XlsxFile(Workbook workbook, FileImage image, PackageIndex package, XlsxLimits limits)
    {
        (_isNew, _isConverted) = (true, true);
        Workbook = workbook;
        _package = package;
        _source = new SaveSource(image, package, limits, IdsOf(workbook));
        using (var reader = package.CreateReader(package.Workbook, new NameTable()))
        {
            WorkbookReader.Read(reader, workbook, package.Workbook.OriginalString, new ReadTotals(limits));
        }

        foreach (var sheet in workbook.Sheets)
        {
            NewWorkbook.FillSheet(sheet, _source.Find(sheet.Id)!.Part.OriginalString, limits);
            _sheets.Add(sheet.Id, null);
        }

        _strings = new SharedStrings(package, workbook.Strings, limits);
        workbook.HasFile = true;
        workbook.ObstacleTo = ObstacleTo;
        workbook.ObstacleToSheetChange = ObstacleToSheetChange;
    }

    public Workbook Workbook { get; } = new();

    /// <summary>
    /// Where the opened file is, null for one that was opened from memory and for a new one before its first save. After that only a save over another hard link of the
    /// file changes it, and one with <see cref="SaveBinding.Target"/>.
    /// </summary>
    public string? Path { get; private set; }

    public PackageKind Kind => _package.Kind;

    /// <summary>Whether everything was read: every worksheet and every shared string. A chart sheet has no cells to read and does not count.</summary>
    public bool IsComplete => _strings.IsComplete && !Workbook.Sheets.Any(sheet => !sheet.IsLoaded && _sheets.GetValueOrDefault(sheet.Id) is not null);

    /// <summary>For tests: how many of the parts that go with cells were read for that.</summary>
    internal int MovingPartsRead => _moving.Reads;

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
    /// A new workbook with one empty sheet, its page A4 or <paramref name="letter"/>. It has no file until its first save, whose target is the opened file from then on.
    /// </summary>
    /// <exception cref="ArgumentException">Excel does not take the name.</exception>
    public static XlsxFile New(string sheetName, bool letter = false)
    {
        ArgumentNullException.ThrowIfNull(sheetName);
        var file = Open(NewWorkbook.Blank(sheetName, letter));
        file._isNew = true;
        file.ReadAll();
        return file;
    }

    /// <summary>
    /// Makes a file of a workbook that was read from something else, a text file mostly, so that it can be saved. The workbook itself becomes the one of the file and is
    /// used on; its cells, styles and results stay as they are. It cannot be saved before all of its sheets are loaded. The target of its first save is the opened file
    /// from then on; that cannot be the text file it came from, which no save replaces (<see cref="XlsxSaveProblem.TargetIsNoWorkbook"/>).
    /// </summary>
    /// <exception cref="ArgumentException">
    /// The workbook belongs to a file already, has no visible sheet or one that holds no cells, or Excel does not take the name of a sheet. The workbook is as it was.
    /// </exception>
    public static XlsxFile From(Workbook workbook)
    {
        ArgumentNullException.ThrowIfNull(workbook);
        var image = new FileImage(NewWorkbook.For(workbook));
        var package = PackageIndex.Open(image, XlsxLimits.Default);
        try
        {
            return new XlsxFile(workbook, image, package, XlsxLimits.Default);
        }
        catch
        {
            package.Dispose();
            throw;
        }
    }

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
        (Workbook.ObstacleTo, Workbook.ObstacleToSheetChange) = (null, null);
        foreach (var sheet in _sheets.Values)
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
    internal void Forget(SheetId sheet)
    {
        _sheets[sheet]?.Dispose();
        _sheets[sheet] = null;
        Workbook.ForgetSheet(sheet);
    }

    private MoveObstacle ObstacleTo(RecordedShift shift) => _moving.ObstacleTo(_source, Workbook, _shifted, shift);

    private MoveObstacle ObstacleToSheetChange(RecordedChange change)
    {
        var (sheet, from, to) = change switch
        {
            RecordedRename rename => (rename.Sheet, rename.From, rename.To),
            RecordedRemoval removal => (removal.Sheet, removal.Name, null),
            _ => throw new ArgumentException("No change of a sheet.", nameof(change)),
        };
        if (Workbook.Sheets.Any(each => HasUnreadFormulas(each) && !(to is null && each.Id == sheet)))
        {
            return MoveObstacle.Other;
        }

        return _source.Package.FixedParts.OnSheetChange(_source.Find(sheet), from, to) is var obstacle and not MoveObstacle.None
            ? obstacle : _moving.ObstacleTo(_source, Workbook, _shifted, change);
    }

    // The cells of a macro sheet have formulas, and nobody knows what a sheet of another kind has. A dialog has controls, which are parts of their own, and no cells.
    private bool HasUnreadFormulas(Worksheet sheet) => sheet.Kind == SheetKind.Other && _source.Describe(sheet.Id)?.RelationshipType != Names.DialogsheetType;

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

    // The sheets of a file that has those of the workbook in their order.
    private static IReadOnlyList<SheetId> IdsOf(Workbook workbook) => [.. workbook.Sheets.Select(sheet => sheet.Id)];

    // Of the file itself: a link has a length and a time of its own.
    private static FileStamp? StampOf(string path) => FileStamp.Of(AtomicFile.ResolveLink(System.IO.Path.GetFullPath(path)));

    private SheetReader? ReaderOf(Worksheet sheet)
    {
        ArgumentNullException.ThrowIfNull(sheet);
        ObjectDisposedException.ThrowIf(_isDisposed, this);
        return Workbook.TrySheet(sheet.Id, out var own) && ReferenceEquals(own, sheet)
            ? _sheets.GetValueOrDefault(sheet.Id)
            : throw new ArgumentException("The sheet does not belong to this file.", nameof(sheet));
    }
}
