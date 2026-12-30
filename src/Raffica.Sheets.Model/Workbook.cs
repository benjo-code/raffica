namespace Raffica.Sheets.Model;

/// <summary>A workbook: its sheets and what they share. One thread at a time uses it; other threads read cells through a <see cref="CellSnapshot"/>.</summary>
public sealed partial class Workbook : IChangeOwner
{
    /// <summary>The <see cref="CompatibilityVersion"/> that Excel gives a new workbook (16.0, seen 2026-12-23).</summary>
    internal const int NewCompatibilityVersion = 2;

    private readonly List<Worksheet> _sheets = [];
    private int _activeSheet;
    private CalcSettings _calc = new(false, false, []);
    private long _cleanRevision;
    private readonly List<RecordedShift> _shifts = [];
    private readonly Stack<long> _formerPlaces = [];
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

    /// <summary>The zero-based index of the sheet that is shown.</summary>
    public int ActiveSheet
    {
        get => _activeSheet;
        set
        {
            ArgumentOutOfRangeException.ThrowIfNegative(value);
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(value, _sheets.Count);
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
    /// Whether something else that a formula can read changed since the workbook was read or saved: a name, a merged range (a result does not spill over one), a table, or
    /// whether a row is hidden.
    /// </summary>
    public bool ChangedInputs { get; internal set; }

    /// <summary>
    /// The shifts of cells since the workbook was read or saved, in their order. What the model does not hold (pictures, charts, notes) has to follow them in a save.
    /// </summary>
    internal IReadOnlyList<RecordedShift> Shifts => _shifts;

    /// <summary>
    /// Says what in the file that the model does not hold cannot follow one more shift, so that the workbook could not be saved after it; <see cref="MoveObstacle.None"/> when
    /// everything can. Changes nothing. An <see cref="IOException"/> says that the file cannot be read. Null without a file that is open. An edit has to ask before it moves
    /// cells. An undo has not: it goes back to a state that was asked for before, and so does a redo.
    /// </summary>
    internal Func<RecordedShift, MoveObstacle>? ObstacleTo { get; set; }

    /// <summary>What copied cells know the workbook by, for as long as it is open. The same file opened again is another one.</summary>
    internal Guid Id => _id ??= Guid.NewGuid();

    /// <summary>The same number as long as every cell is where it was: another one after each shift, and the former one again when the last shift is taken back.</summary>
    internal long Places { get; private set; }

    /// <summary>
    /// The index of the sheet a viewer shows first: <see cref="ActiveSheet"/> when it is a visible sheet of cells, else the first such sheet, else -1.
    /// </summary>
    public int FirstSheetToShow() => IsToShow(_activeSheet) ? _activeSheet : _sheets.FindIndex(IsToShow);

    /// <summary>Adds an empty, loaded sheet at the end.</summary>
    public Worksheet AddSheet(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        var sheet = new Worksheet(this, _sheets.Count, name);
        _sheets.Add(sheet);
        Revision++;
        return sheet;
    }

    void IChangeOwner.CheckCanChange()
    {
    }

    void IChangeOwner.RaiseChanged() => Revision++;

    private static bool IsToShow(Worksheet sheet) => sheet is { Kind: SheetKind.Cells, Visibility: SheetVisibility.Visible };

    private bool IsToShow(int index) => index >= 0 && index < _sheets.Count && IsToShow(_sheets[index]);

    /// <summary>Sets the active sheet for a reader, which must keep it inside <see cref="Sheets"/>.</summary>
    internal void FillActiveSheet(int index) => _activeSheet = index;

    internal void FillCalc(CalcSettings calc) => _calc = calc;

    /// <summary>Puts an empty sheet that is not loaded in the place of one, for a reader that is done with it.</summary>
    internal void ForgetSheet(int index)
    {
        var old = _sheets[index];
        _sheets[index] = new Worksheet(this, index, old.Name) { IsLoaded = false, Kind = old.Kind, Visibility = old.Visibility };
    }

    internal void AddShift(RecordedShift shift)
    {
        _shifts.Add(shift);
        _formerPlaces.Push(Places);
        Places = ++_lastPlaces;
    }

    /// <summary>Takes the last shift back out. False when it is another one, or was saved.</summary>
    internal bool RemoveShift(RecordedShift shift)
    {
        if (_shifts.Count == 0 || !ReferenceEquals(_shifts[^1], shift))
        {
            return false;
        }

        _shifts.RemoveAt(_shifts.Count - 1);
        Places = _formerPlaces.Pop();
        return true;
    }

    /// <summary>Begins an edit that changes names, as <see cref="Worksheet.Capture"/> does for a sheet. It is taken back after the sheets.</summary>
    internal WorkbookState Capture()
    {
        ((ICapturedList)Names).Capture();
        return new WorkbookState(this, Revision, ChangedCells, ChangedInputs);
    }

    internal void Revert(WorkbookState state) => (Revision, ChangedCells, ChangedInputs) = (state.Revision, state.ChangedCells, state.ChangedInputs);

    /// <summary>Makes the present state the clean one, of the workbook, its styles and every sheet.</summary>
    internal void MarkClean()
    {
        _shifts.Clear();
        _formerPlaces.Clear();
        _cleanRevision = Revision;
        ChangedCells = false;
        ChangedInputs = false;
        Styles.MarkClean();
        foreach (var sheet in _sheets)
        {
            sheet.MarkClean();
        }
    }
}
