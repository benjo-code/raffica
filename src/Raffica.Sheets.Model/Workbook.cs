using System.Diagnostics.CodeAnalysis;

namespace Raffica.Sheets.Model;

/// <summary>A workbook: its sheets and what they share. One thread at a time uses it; other threads read cells through a <see cref="CellSnapshot"/>.</summary>
public sealed partial class Workbook : IChangeOwner
{
    /// <summary>The <see cref="CompatibilityVersion"/> that Excel gives a new workbook (16.0, seen 2026-12-23).</summary>
    internal const int NewCompatibilityVersion = 2;

    private readonly List<Worksheet> _sheets = [];

    // By the value of their ids, null for one that is not there.
    private readonly List<Worksheet?> _byId = [null];

    private SheetId _activeSheet;
    private CalcSettings _calc = new(false, false, []);
    private long _cleanRevision;
    private readonly List<RecordedChange> _changes = [];
    private readonly Stack<long> _formerPlaces = [];

    // The sheets that are in the file as it was read or saved last.
    private readonly HashSet<SheetId> _inFile = [];
    private long _lastPlaces;
    private Guid? _id;

    public Workbook()
        : this(new StringPool(), new StyleTable())
    {
    }

    private Workbook(StringPool strings, StyleTable styles)
    {
        (Strings, Styles) = (strings, styles);
        Names = new TrackedList<DefinedName>(new InputOwner(this, this));
        Unknown = new UnknownContent(this);
    }

    public StringPool Strings { get; }

    public StyleTable Styles { get; }

    public IReadOnlyList<Worksheet> Sheets => _sheets;

    public TrackedList<DefinedName> Names { get; }

    /// <summary>The sheet that is shown, <see cref="SheetId.None"/> only without any sheet.</summary>
    public SheetId ActiveSheet
    {
        get => _activeSheet;
        set
        {
            _ = Sheet(value);
            if (_activeSheet != value)
            {
                _activeSheet = value;
                Revision++;
            }
        }
    }

    /// <summary>Whether day 0 of the dates is in 1904 and not in 1900. Belongs to the file: a change would move every date.</summary>
    public bool Date1904 { get; internal set; }

    /// <summary>
    /// The compatibility version the file sets, 0 without one. From 2 on Excel counts a character outside the Basic Multilingual Plane as one in the functions
    /// that count characters. Belongs to the file.
    /// </summary>
    public int CompatibilityVersion { get; internal set; }

    /// <summary>The colours and fonts of the theme, null without a theme part that can be read. Belongs to the file.</summary>
    public WorkbookTheme? Theme { get; internal set; }

    public CalcSettings Calc
    {
        get => _calc;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            if (_calc != value)
            {
                _calc = value;
                Revision++;
            }
        }
    }

    /// <summary>Whether a file is made or was read that a save starts from. Whatever changes then has to count as a change, or the save leaves it out.</summary>
    internal bool HasFile { get; set; }

    /// <summary>What the model does not understand of the workbook part.</summary>
    public UnknownContent Unknown { get; }

    /// <summary>Whether the source had more rows than a sheet holds. Such a workbook is not saved.</summary>
    public bool IsTruncated { get; internal set; }

    /// <summary>Rises with every change of the workbook itself: names, calculation, active sheet, list of sheets. A sheet and the styles have their own.</summary>
    public long Revision { get; private set; }

    /// <summary>Whether the workbook itself was changed since it was read or saved. A change of a sheet or of the styles is not one, see <see cref="Worksheet.IsDirty"/> and <see cref="StyleTable.IsDirty"/>.</summary>
    public bool IsDirty => Revision != _cleanRevision;

    /// <summary>Whether <see cref="Worksheet.SetValue"/> or <see cref="Worksheet.SetFormula"/> changed a cell since the workbook was read or saved.</summary>
    public bool ChangedCells { get; internal set; }

    /// <summary>
    /// Whether something else that a formula can read changed since the workbook was read or saved: a name, a merged range (a result does not spill over one), a table,
    /// whether a row is hidden, or the list of sheets.
    /// </summary>
    public bool ChangedInputs { get; internal set; }

    /// <summary>
    /// The shifts of cells, new names of sheets and removed sheets since the workbook was read or saved, in their order. What the model does not hold (pictures, charts,
    /// notes) has to follow them in a save. A new sheet and another order of the sheets are nothing to it.
    /// </summary>
    internal IReadOnlyList<RecordedChange> Changes => _changes;

    /// <summary>
    /// Says what in the file that the model does not hold cannot follow one more shift, so that the workbook could not be saved after it; <see cref="MoveObstacle.None"/> when
    /// everything can. Changes nothing. An <see cref="IOException"/> says that the file cannot be read. Null without a file that is open. An edit has to ask before it moves
    /// cells. An undo has not: it goes back to a state that was asked for before, and so does a redo.
    /// </summary>
    internal Func<RecordedShift, MoveObstacle>? ObstacleTo { get; set; }

    /// <summary>
    /// Says what in the file that the model does not hold cannot follow when a sheet gets another name or is deleted (a <see cref="RecordedRename"/> or a
    /// <see cref="RecordedRemoval"/>), as <see cref="ObstacleTo"/> does for a shift.
    /// </summary>
    internal Func<RecordedChange, MoveObstacle>? ObstacleToSheetChange { get; set; }

    /// <summary>Whether the file has the history of a workbook that several people change at once. Belongs to the file.</summary>
    internal bool IsShared { get; set; }

    /// <summary>What copied cells know the workbook by, for as long as it is open. The same file opened again is another one.</summary>
    internal Guid Id => _id ??= Guid.NewGuid();

    /// <summary>The same number as long as every cell is where it was: another one after each shift, and the former one again when the last shift is taken back.</summary>
    internal long Places { get; private set; }

    /// <summary>The highest id given so far. Ids are given from 1 up, so these are all there can be.</summary>
    internal SheetId LastId => new(_byId.Count - 1);

    /// <summary>The id that the next new sheet gets.</summary>
    internal SheetId NextId => new(_byId.Count);

    /// <summary>The sheet with an id.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The workbook has no such sheet.</exception>
    public Worksheet Sheet(SheetId id) => TrySheet(id, out var sheet) ? sheet : throw new ArgumentOutOfRangeException(nameof(id), id, "The workbook has no such sheet.");

    public bool TrySheet(SheetId id, [NotNullWhen(true)] out Worksheet? sheet)
    {
        sheet = (uint)id.Value < (uint)_byId.Count ? _byId[id.Value] : null;
        return sheet is not null;
    }

    /// <summary>
    /// The sheet a viewer shows first: <see cref="ActiveSheet"/> when it is a visible sheet of cells, else the first such sheet, else <see cref="SheetId.None"/>.
    /// </summary>
    public SheetId FirstSheetToShow() =>
        TrySheet(_activeSheet, out var active) && IsToShow(active) ? _activeSheet : _sheets.Find(IsToShow) is { } first ? first.Id : SheetId.None;

    /// <summary>
    /// The sheet to show once somebody has been looking at the workbook: <see cref="ActiveSheet"/> when it is visible, also one without cells, as he can have been there, else
    /// <see cref="FirstSheetToShow"/>.
    /// </summary>
    public SheetId SheetToShow() => TrySheet(_activeSheet, out var active) && active.Visibility == SheetVisibility.Visible ? _activeSheet : FirstSheetToShow();

    /// <summary>Adds an empty, loaded sheet at the end.</summary>
    public Worksheet AddSheet(string name) => InsertSheet(_sheets.Count, name);

    void IChangeOwner.CheckCanChange()
    {
    }

    void IChangeOwner.RaiseChanged() => Revision++;

    private static bool IsToShow(Worksheet sheet) => sheet is { Kind: SheetKind.Cells, Visibility: SheetVisibility.Visible };

    /// <summary>Sets the active sheet for a reader, or for an edit that raises the revision itself. It must be one of <see cref="Sheets"/>.</summary>
    internal void FillActiveSheet(SheetId sheet) => _activeSheet = sheet;

    internal void FillCalc(CalcSettings calc) => _calc = calc;

    /// <summary>Puts an empty sheet that is not loaded in the place of one, for a reader that is done with it.</summary>
    internal void ForgetSheet(SheetId id)
    {
        var old = Sheet(id);
        _sheets[old.Index] = _byId[id.Value] = new Worksheet(this, id, old.Index, old.Name) { IsLoaded = false, Kind = old.Kind, Visibility = old.Visibility };
    }

    /// <summary>
    /// Puts an empty, loaded sheet at a place. It is active only when it is the first one. Whether it can have the name is for the caller to ask
    /// (<see cref="SheetNameRules.Check"/>): a file can have others.
    /// </summary>
    internal Worksheet InsertSheet(int at, string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        CheckPlace(at, _sheets.Count);
        var sheet = new Worksheet(this, NextId, at, name);
        _byId.Add(null);
        Insert(at, sheet);
        return sheet;
    }

    /// <summary>Puts a sheet back that was removed from this workbook, with the id it had.</summary>
    internal void Insert(int at, Worksheet removed)
    {
        CheckPlace(at, _sheets.Count);
        if (!removed.IsOf(this) || TrySheet(removed.Id, out _))
        {
            throw new ArgumentException("The sheet was not removed from this workbook.", nameof(removed));
        }

        _sheets.Insert(at, removed);
        _byId[removed.Id.Value] = removed;
        MarkIfUnsaved(removed);
        if (_activeSheet == SheetId.None)
        {
            _activeSheet = removed.Id;
        }

        RaiseSheetsChanged(at);
    }

    /// <summary>
    /// Takes a sheet out, with the names that are limited to it. When it was the active one the next visible sheet to the right is, else the next to the left, as in Excel.
    /// Its id is not given again, so the sheet can come back with <see cref="Insert"/>.
    /// </summary>
    internal void RemoveSheet(SheetId id)
    {
        var sheet = Sheet(id);
        if (Names.Any(name => name.Sheet == id))
        {
            Names.Replace([.. Names.Where(name => name.Sheet != id)]);
        }

        IReadOnlyList<Worksheet> before = [.. _sheets];
        var at = sheet.Index;
        _sheets.RemoveAt(at);
        _byId[id.Value] = null;
        sheet.Index = -1;
        if (_activeSheet == id)
        {
            _activeSheet = NextTo(before, at);
        }

        RaiseSheetsChanged(at);
    }

    /// <summary>Moves a sheet so that <paramref name="to"/> is its place afterwards. The active sheet stays the same one.</summary>
    internal void MoveSheet(SheetId id, int to)
    {
        var sheet = Sheet(id);
        CheckPlace(to, _sheets.Count - 1);
        if (sheet.Index != to)
        {
            var first = Math.Min(sheet.Index, to);
            _sheets.RemoveAt(sheet.Index);
            _sheets.Insert(to, sheet);
            RaiseSheetsChanged(first);
        }
    }

    /// <summary>Gives a sheet another name, and nothing that refers to it. Whether it can have the name is for the caller to ask, as in <see cref="InsertSheet"/>.</summary>
    internal void RenameSheet(SheetId id, string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        var sheet = Sheet(id);
        if (!string.Equals(sheet.Name, name, StringComparison.Ordinal))
        {
            sheet.Name = name;
            RaiseSheetsChanged(sheet.Index);
        }
    }

    /// <summary>The list of sheets as it is now.</summary>
    internal SheetList SheetList() => new([.. _sheets.Select(sheet => (sheet, sheet.Name))], _activeSheet);

    /// <summary>Puts a former list of sheets back as if nothing had been: no revision.</summary>
    /// <param name="sheets">The sheets with their names, null to leave them.</param>
    /// <param name="active">The active sheet, null to leave it as long as it is there.</param>
    internal void FillSheets(IReadOnlyList<(Worksheet Sheet, string Name)>? sheets, SheetId? active)
    {
        if (sheets is not null)
        {
            IReadOnlyList<Worksheet> before = [.. _sheets];
            foreach (var sheet in before)
            {
                (_byId[sheet.Id.Value], sheet.Index) = (null, -1);
            }

            _sheets.Clear();
            foreach (var (sheet, name) in sheets)
            {
                _sheets.Add(sheet);
                (_byId[sheet.Id.Value], sheet.Name) = (sheet, name);
                MarkIfUnsaved(sheet);
            }

            Renumber(0);
            if (active is null && !TrySheet(_activeSheet, out _))
            {
                active = NextTo(before, before.TakeWhile(sheet => sheet.Id != _activeSheet).Count());
            }
        }

        _activeSheet = active ?? _activeSheet;
    }

    /// <summary>As <see cref="FillSheets"/>, as a change like any other.</summary>
    internal void Restore(IReadOnlyList<(Worksheet Sheet, string Name)>? sheets, SheetId? active)
    {
        FillSheets(sheets, active);
        Revision++;
        ChangedInputs |= sheets is not null;
    }

    // The visible sheet that stood next to a place in a former list and is still there, to the right before the left; a hidden one when there is no other.
    private SheetId NextTo(IReadOnlyList<Worksheet> before, int at)
    {
        List<Worksheet> next = [.. before.Skip(at + 1).Concat(before.Take(at).Reverse()).Where(sheet => TrySheet(sheet.Id, out _)), .. _sheets];
        return (next.Find(sheet => sheet.Visibility == SheetVisibility.Visible) ?? next.FirstOrDefault())?.Id ?? SheetId.None;
    }

    private static void CheckPlace(int at, int last)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(at);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(at, last);
    }

    // A sheet that the file does not have is changed against it, whatever was done on the sheet itself: a new one, and one that comes back after a save without it.
    private void MarkIfUnsaved(Worksheet sheet)
    {
        if (HasFile && !_inFile.Contains(sheet.Id))
        {
            sheet.MarkUnsaved();
        }
    }

    // From the first place that has another sheet now.
    private void RaiseSheetsChanged(int first)
    {
        Renumber(first);
        Revision++;
        ChangedInputs = true;
    }

    private void Renumber(int first)
    {
        for (var i = first; i < _sheets.Count; i++)
        {
            _sheets[i].Index = i;
        }
    }

    internal void AddChange(RecordedChange change)
    {
        _changes.Add(change);
        _formerPlaces.Push(Places);

        // The cells of a sheet with another name are where they were, and so are those of the others when one goes.
        Places = change is RecordedShift ? ++_lastPlaces : Places;
    }

    /// <summary>Takes the last change back out. False when it is another one, or was saved.</summary>
    internal bool RemoveChange(RecordedChange change)
    {
        if (_changes.Count == 0 || !ReferenceEquals(_changes[^1], change))
        {
            return false;
        }

        _changes.RemoveAt(_changes.Count - 1);
        Places = _formerPlaces.Pop();
        return true;
    }

    /// <summary>Begins an edit that changes names or the list of sheets, as <see cref="Worksheet.Capture"/> does for a sheet. It is taken back after the sheets.</summary>
    internal WorkbookState Capture()
    {
        ((ICapturedList)Names).Capture();
        return new WorkbookState(this, SheetList(), Revision, ChangedCells, ChangedInputs);
    }

    internal void Revert(WorkbookState state) => (Revision, ChangedCells, ChangedInputs) = (state.Revision, state.ChangedCells, state.ChangedInputs);

    /// <summary>Makes the present state the clean one, of the workbook, its styles and every sheet.</summary>
    internal void MarkClean()
    {
        _changes.Clear();
        _formerPlaces.Clear();
        _cleanRevision = Revision;
        ChangedCells = false;
        ChangedInputs = false;
        Styles.MarkClean();
        _inFile.Clear();
        foreach (var sheet in _sheets)
        {
            _inFile.Add(sheet.Id);
            sheet.MarkClean();
        }
    }
}
