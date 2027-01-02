using System.Collections.ObjectModel;

namespace Raffica.Sheets.Model;

/// <summary>What an edit of a cell did.</summary>
public enum CellChange
{
    /// <summary>The cell holds what was asked for.</summary>
    Changed,

    /// <summary>Nothing was changed: the cell belongs to the range of an array or data table formula.</summary>
    PartOfArray,
}

/// <summary>
/// A sheet of a workbook. Every public change raises <see cref="Revision"/> and throws <see cref="InvalidOperationException"/> while the sheet is not loaded.
/// A reader fills it through the internal members and the cell store, which do neither, and then sets <see cref="IsLoaded"/> and calls <see cref="MarkClean"/>.
/// </summary>
public sealed partial class Worksheet : IChangeOwner
{
    private readonly Workbook _workbook;
    private SortedDictionary<int, RowInfo> _rows = [];

    // Whether a frozen sheet, the one it was made of, or a snapshot has the same rows: whoever writes first makes a copy.
    private bool _areRowsShared;
    private IReadOnlyDictionary<int, RowInfo>? _rowSnapshot;
    private readonly CellExtras _extras;
    private SheetView _view = new(0, 0, 100, true, false, null);
    private long _cleanRevision;
    private long _cleanFormulaRevision;

    internal Worksheet(Workbook workbook, SheetId id, int index, string name)
        : this(workbook, id, index, name, new CellStore(workbook.Strings), new FormulaTable())
    {
    }

    private Worksheet(Workbook workbook, SheetId id, int index, string name, CellStore cells, FormulaTable formulas)
    {
        _workbook = workbook;
        Id = id;
        Index = index;
        Name = name;
        Cells = cells;
        Formulas = formulas;
        Columns = new TrackedList<ColumnInfo>(this);
        Merges = new TrackedList<CellRange>(new InputOwner(this, workbook));
        ConditionalFormats = new TrackedList<ConditionalFormat>(this);
        Validations = new TrackedList<DataValidation>(this);
        Hyperlinks = new TrackedList<Hyperlink>(this);
        Tables = new TrackedList<SheetTable>(new InputOwner(this, workbook));
        Unknown = new UnknownContent(this);
        _extras = new CellExtras(this);
    }

    /// <summary>What the sheet is known by, see <see cref="SheetId"/>.</summary>
    public SheetId Id { get; }

    /// <summary>
    /// The zero-based place of the sheet in the workbook, for its order and for files. Whatever keeps a sheet for later keeps <see cref="Id"/>.
    /// Only the workbook changes it. -1 for a sheet that was removed from it.
    /// </summary>
    public int Index { get; internal set; }

    /// <summary>The name, which <see cref="Workbook.RenameSheet"/> changes.</summary>
    public string Name { get; internal set; }

    /// <summary>What the sheet holds. Belongs to the file.</summary>
    public SheetKind Kind { get; internal set; }

    /// <summary>Whether the file offers the sheet to the user. Belongs to the file.</summary>
    public SheetVisibility Visibility { get; internal set; }

    /// <summary>Whether the whole sheet was read. Before that it cannot be changed. A sheet that is no worksheet (<see cref="Kind"/>) is never loaded: only its name, kind and visibility are known.</summary>
    public bool IsLoaded { get; internal set; } = true;

    /// <summary>Rises with every change of the sheet, and not while a reader fills it (<see cref="CellStore.Revision"/> of <see cref="Cells"/> does).</summary>
    public long Revision { get; private set; }

    /// <summary>Whether the sheet was changed since it was read or saved.</summary>
    public bool IsDirty => Revision != _cleanRevision;

    /// <summary>Whether a cell got, lost or changed its formula since the sheet was read or saved.</summary>
    public bool FormulasChanged => IsLoaded && Cells.FormulaRevision != _cleanFormulaRevision;

    /// <summary>Whether a cell of the read file has a formula this model has no text for, so that the cell is a plain value here and in every file written from it.</summary>
    public bool HasLostFormulas { get; internal set; }

    /// <summary>
    /// What the file has with places on this sheet that no edit can move: a pivot table that stands here or takes its data from here, cells of an XML map, or a part that is
    /// not known. <see cref="MoveObstacle.None"/> when there is nothing like that.
    /// </summary>
    internal MoveObstacle FixedParts { get; set; }

    public CellStore Cells { get; }

    public FormulaTable Formulas { get; }

    /// <summary>The rows that have something of their own, by zero-based index in ascending order. <see cref="SetRow"/> changes them.</summary>
    public IReadOnlyDictionary<int, RowInfo> RowInfos => _rows;

    /// <summary>
    /// <see cref="RowInfos"/> as they are now, for other threads too: a dictionary that never changes. Nothing is copied before the next change of a row, and until then
    /// it is the same object, so who has it can tell.
    /// </summary>
    public IReadOnlyDictionary<int, RowInfo> SnapshotRows()
    {
        _areRowsShared = true;
        return _rowSnapshot ??= new ReadOnlyDictionary<int, RowInfo>(_rows);
    }

    public TrackedList<ColumnInfo> Columns { get; }

    public TrackedList<CellRange> Merges { get; }

    public TrackedList<ConditionalFormat> ConditionalFormats { get; }

    public TrackedList<DataValidation> Validations { get; }

    public TrackedList<Hyperlink> Hyperlinks { get; }

    public TrackedList<SheetTable> Tables { get; }

    public SheetView View
    {
        get => _view;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            CheckCanChange();
            if (_view != value)
            {
                _view = value;
                Revision++;
            }
        }
    }

    /// <summary>What single cells have besides value, style and formula.</summary>
    public IDictionary<CellRef, CellExtra> Extras => _extras;

    /// <summary>What the model does not understand of the sheet.</summary>
    public UnknownContent Unknown { get; }

    /// <summary><see cref="Extras"/> for reading only.</summary>
    internal IReadOnlyDictionary<CellRef, CellExtra> ExtraItems => _extras.Items;

    /// <summary>Sets what a row has of its own; null removes it.</summary>
    public void SetRow(int row, RowInfo? info)
    {
        CheckCanChange();
        CellGrid.CheckCell(row, 0);
        _rows.TryGetValue(row, out var old);
        if (old != info)
        {
            FillRow(row, info);
            Revision++;
            _workbook.ChangedInputs |= old is { Hidden: true } != info is { Hidden: true };
        }
    }

    /// <summary>
    /// Gives a cell a style: 0 (the default) or an index of <see cref="StyleTable.CellFormats"/>.
    /// A blank cell with the default style stays there when its row or column has another one, which it would show otherwise.
    /// </summary>
    public void SetStyle(CellRef at, int style)
    {
        CheckCanChange();
        ArgumentOutOfRangeException.ThrowIfNegative(style);
        if (style > 0)
        {
            // Excel repairs a file whose cell refers to a format that is not there.
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(style, _workbook.Styles.CellFormats.Count);
        }

        var isChanged = Cells.Style(at.Row, at.Col) != style;
        if (isChanged)
        {
            Cells.SetStyle(at.Row, at.Col, style);
        }

        // For a cell that was not there this is a change of its own.
        isChanged |= KeepDefaultStyle(at, ColumnStyle(at.Col));
        Revision += isChanged ? 1 : 0;
    }

    /// <summary>
    /// Sets the value of a cell and removes its formula; the style stays. The followers of a shared formula whose first cell this is get a formula of their own.
    /// The first cell of a dynamic array (it has cell metadata) or of an array of one cell takes the whole array with it, results included.
    /// Every other cell of an array is refused, as is every cell of an array of several cells entered the old way and of a data table of more than one cell.
    /// </summary>
    public CellChange SetValue(CellRef at, in CellValue value)
    {
        CheckCanChange();
        CellGrid.CheckCell(at.Row, at.Col);
        if (IsPartOfArray(at))
        {
            return CellChange.PartOfArray;
        }

        if (Cells.Formula(at.Row, at.Col) < 0 && Holds(at, value))
        {
            if (_extras.DropValue(at))
            {
                RaiseCellChanged();
            }

            return CellChange.Changed;
        }

        // The value first: an invalid one throws before anything has changed.
        Cells.Set(at.Row, at.Col, value);
        RemoveFormula(at);
        KeepDefaultStyle(at, ColumnStyle(at.Col));
        _extras.DropValue(at);
        RaiseCellChanged();
        return CellChange.Changed;
    }

    /// <summary>Gives a cell a formula of its own, without the equals sign; its value is empty until it is calculated. Otherwise as <see cref="SetValue"/>.</summary>
    public CellChange SetFormula(CellRef at, string text)
    {
        CheckCanChange();
        ArgumentException.ThrowIfNullOrEmpty(text);
        CellGrid.CheckCell(at.Row, at.Col);
        if (IsPartOfArray(at))
        {
            return CellChange.PartOfArray;
        }

        var id = Cells.Formula(at.Row, at.Col);
        if (id >= 0 && Formulas[id].Kind == FormulaKind.Normal && string.Equals(Formulas[id].Text, text, StringComparison.Ordinal))
        {
            return CellChange.Changed;
        }

        RemoveFormula(at);
        Cells.Set(at.Row, at.Col, default);
        Cells.SetFormula(at.Row, at.Col, Formulas.Add(new CellFormula(FormulaKind.Normal, text, at, null, [])));
        _extras.DropValue(at);
        RaiseCellChanged();
        return CellChange.Changed;
    }

    /// <summary>The formula of a cell as this cell reads it, without the equals sign; null for a cell without one, the other cells of an array included.</summary>
    public string? FormulaText(CellRef at)
    {
        var id = Cells.Formula(at.Row, at.Col);
        return id < 0 ? null : Formulas.TextAt(id, at);
    }

    void IChangeOwner.CheckCanChange() => CheckCanChange();

    void IChangeOwner.RaiseChanged() => Revision++;

    /// <summary>Sets what a row has for a reader; null removes it.</summary>
    internal void FillRow(int row, RowInfo? info)
    {
        _capture?.KeepRow(row, RowInfos.GetValueOrDefault(row));
        if (_areRowsShared)
        {
            (_rows, _areRowsShared, _rowSnapshot) = (new SortedDictionary<int, RowInfo>(_rows), false, null);
        }

        if (info is null)
        {
            _rows.Remove(row);
        }
        else
        {
            _rows[row] = info;
        }
    }

    /// <summary>The style of a column, 0 when it has none.</summary>
    internal int ColumnStyle(int col)
    {
        foreach (var column in Columns)
        {
            if (column.Min <= col && col <= column.Max)
            {
                return column.Style;
            }
        }

        return 0;
    }

    /// <summary>Whether this is a sheet of a workbook, or was one.</summary>
    internal bool IsOf(Workbook workbook) => _workbook == workbook;

    internal void FillView(SheetView view) => _view = view;

    internal void FillExtra(CellRef at, CellExtra? extra) => _extras.Fill(at, extra);

    /// <summary>
    /// Brings the cells into the form in which a file can hold them, for a save; nobody sees a difference and no revision of the sheet rises.
    /// A follower of a shared formula that stands before the first cell of its group, or whose first cell has another formula, gets a formula of its own: a file
    /// has the text in the first cell only and is read from top to bottom. So does every cell of a group without a range, which Excel refuses. A blank cell kept because of the style of its row or column goes when there is none any more.
    /// </summary>
    internal void TidyCells()
    {
        foreach (var cell in StoredCells(s_all, (block, index, cell) => block.FormulaAt(index) is >= 0 and var id && IsStray(cell, id)))
        {
            GiveOwnFormula(cell, Cells.Formula(cell.Row, cell.Col));
        }

        TidyBlanks(s_all);
    }

    internal void MarkClean()
    {
        _cleanRevision = Revision;
        _cleanFormulaRevision = Cells.FormulaRevision;
        ResultsChanged = false;
    }

    /// <summary>Makes the sheet a changed one until the next <see cref="MarkClean"/>, whatever is done on it or taken back.</summary>
    internal void MarkUnsaved() => _cleanRevision = -1;

    /// <summary>
    /// Keeps a cell that has nothing any more as a blank one when its row or column has a style: without the cell that style would show, in a file too.
    /// A style of the row, the default one included, goes before the style of the column. Gives whether the cell was not there.
    /// </summary>
    private bool KeepDefaultStyle(CellRef at, int columnStyle) =>
        StyleAround(at, columnStyle) != 0 && Cells.SetBlank(at.Row, at.Col);

    /// <summary>The style a cell is shown with, whether it is there or not.</summary>
    internal int ShownStyle(CellRef at) => Cells.Contains(at.Row, at.Col) ? Cells.Style(at.Row, at.Col) : StyleAround(at, ColumnStyle(at.Col));

    /// <summary>The style a cell shows that is not there.</summary>
    private int StyleAround(CellRef at, int columnStyle) => _rows.TryGetValue(at.Row, out var row) && row.Style is { } style ? style : columnStyle;

    /// <summary>Whether a file cannot say that this cell belongs to the group of its shared formula.</summary>
    private bool IsStray(CellRef cell, int id)
    {
        ref readonly var formula = ref Formulas.At(id);
        var anchor = formula.Anchor;
        return formula.More is { Kind: FormulaKind.Shared } more
            && (more.Range is null || anchor.Row > cell.Row || (anchor.Row == cell.Row && anchor.Col > cell.Col) || Cells.Formula(anchor.Row, anchor.Col) != id);
    }

    /// <summary>Gives a cell of a shared formula the same formula for itself.</summary>
    private void GiveOwnFormula(CellRef cell, int shared) =>
        Cells.SetFormula(cell.Row, cell.Col, Formulas.Add(FormulaKind.Normal, Formulas.TextAt(shared, cell), cell, null, Formulas[shared].OtherAttributes));

    private void RaiseCellChanged()
    {
        Revision++;
        _workbook.ChangedCells = true;
    }

    /// <summary>Whether a cell already holds exactly this value.</summary>
    private bool Holds(CellRef at, in CellValue value)
    {
        var old = Cells.Get(at.Row, at.Col);
        return old.Kind == value.Kind && value.Kind switch
        {
            CellKind.Empty => true,
            // By their bits, so that -0 is not 0.
            CellKind.Number => BitConverter.DoubleToInt64Bits(old.Number) == BitConverter.DoubleToInt64Bits(value.Number),
            CellKind.Bool => (old.Number != 0) == (value.Number != 0),
            // A formatted text is replaced by the same text without its runs.
            CellKind.Text => string.Equals(old.Text, value.Text ?? string.Empty, StringComparison.Ordinal)
                && _workbook.Strings.RichXmlOf(Cells.TextId(at.Row, at.Col)) is null,
            CellKind.Error => old.Error == value.Error,
            _ => false,
        };
    }

    /// <summary>Whether a cell may not be edited alone because an array or data table formula fills it.</summary>
    private bool IsPartOfArray(CellRef at)
    {
        foreach (var id in Formulas.Ranged)
        {
            var formula = Formulas[id];
            var range = formula.Range ?? new CellRange(formula.Anchor, formula.Anchor);

            // A formula the anchor no longer holds is gone.
            if (range.Contains(at) && Cells.Formula(formula.Anchor.Row, formula.Anchor.Col) == id
                && (at != formula.Anchor || (range.First != range.Last && !IsDynamicArray(formula))))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>An array that spills: its first cell points to cell metadata. Excel lets that cell be changed, and no cell of an older array of several cells.</summary>
    private bool IsDynamicArray(CellFormula formula) =>
        formula.Kind == FormulaKind.Array && _extras.Items.TryGetValue(formula.Anchor, out var extra) && extra.CellMetadata is not null;

    /// <summary>Removes the formula of a cell and what depends on it being there.</summary>
    private void RemoveFormula(CellRef at)
    {
        var id = Cells.Formula(at.Row, at.Col);
        if (id < 0)
        {
            return;
        }

        var formula = Formulas[id];
        Cells.SetFormula(at.Row, at.Col, -1);
        if (formula.Kind == FormulaKind.Shared && formula.Anchor == at)
        {
            // The group loses its first cell, which alone holds the text in a file.
            GiveOwnFormulas([id]);
        }
        else if (formula.Kind == FormulaKind.Array && formula.Range is { } range)
        {
            // The other cells of the range hold results of the formula that is gone.
            EmptyResults(at, range);
        }
    }

    /// <summary>The cells of a range that match, found through the blocks the store has, so a range as large as the sheet costs no more than what is in it.</summary>
    private List<CellRef> StoredCells(CellRange range, Func<CellBlock, int, CellRef, bool> match)
    {
        var found = new List<CellRef>();
        var lastRow = Math.Min(range.Last.Row, Cells.RowCount - 1);
        var lastColumn = Math.Min(range.Last.Col, Cells.ColumnCount - 1);
        for (var col = range.First.Col; col <= lastColumn; col++)
        {
            for (var top = range.First.Row & ~CellBlock.Mask; top <= lastRow; top += CellBlock.Rows)
            {
                if (Cells.BlockAt(top, col) is not { } block)
                {
                    continue;
                }

                var end = Math.Min(CellBlock.Rows - 1, lastRow - top);
                for (var index = Math.Max(0, range.First.Row - top); index <= end; index++)
                {
                    var cell = new CellRef(top + index, col);
                    if (match(block, index, cell))
                    {
                        found.Add(cell);
                    }
                }
            }
        }

        return found;
    }

    private void CheckCanChange()
    {
        if (!IsLoaded)
        {
            throw new InvalidOperationException("A sheet that is not read completely cannot be changed.");
        }
    }
}
