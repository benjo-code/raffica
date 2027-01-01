using System.Runtime.ExceptionServices;
using System.Xml;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Xlsx.Reading;

/// <summary>
/// Reads one worksheet part into the model, as far as it is asked to: the elements in front of the cells, the rows, and at the end the elements behind them, which make
/// the sheet loaded and clean. After a failure the sheet stays as it is, not loaded, and every call fails the same way; after a cancellation the next call goes on.
/// </summary>
internal sealed partial class SheetReader : IDisposable
{
    private enum Stage
    {
        Start,
        Rows,
        Tail,
        Done,
    }

    private readonly PackageIndex _package;
    private readonly NameTable _names;
    private readonly SheetPart _own;
    private readonly Uri _part;
    private readonly string _partName;
    private readonly Workbook _workbook;
    private readonly Worksheet _sheet;
    private readonly SharedStrings _strings;
    private readonly XlsxLimits _limits;
    private readonly ReadTotals _totals;
    private readonly TextBuffer _text;
    private readonly StringItemReader _items;
    private readonly ListShell _lists;

    // An element is copied by the inner one; the outer one collects the other children of a row or of a group of rules meanwhile.
    private readonly XmlCapture _inner;
    private readonly XmlCapture _outer;
    private XmlReader? _reader;
    private Stage _stage;
    private ExceptionDispatchInfo? _failure;

    public SheetReader(PackageIndex package, NameTable names, SheetPart own, Workbook workbook, Worksheet sheet, SharedStrings strings, XlsxLimits limits, ReadTotals totals)
    {
        _package = package;
        _names = names;
        _own = own;
        _part = own.Part;
        _partName = own.Part.OriginalString;
        _workbook = workbook;
        _sheet = sheet;
        _strings = strings;
        _limits = limits;
        _totals = totals;
        _formats = Math.Max(1, workbook.Styles.CellFormats.Count);
        _text = new TextBuffer(_partName);
        _items = new StringItemReader(workbook.Strings, _partName);
        _lists = new ListShell(sheet.Unknown, totals, _partName);
        _inner = new XmlCapture(_partName);
        _outer = new XmlCapture(_partName);

        // Names of the hot loop, compared by reference: the name table gives every reader of this file the same instance.
        _main = names.Add(Names.Main);
        _row = names.Add("row");
        _c = names.Add("c");
        _r = names.Add("r");
        _s = names.Add("s");
        _t = names.Add("t");
        _v = names.Add("v");
        _f = names.Add("f");
        _is = names.Add("is");
        _spans = names.Add("spans");
        _cm = names.Add("cm");
        _vm = names.Add("vm");
        _ph = names.Add("ph");
        _si = names.Add("si");
        _ref = names.Add("ref");
    }

    /// <summary>The tables of the sheet with their parts, in the order of the file.</summary>
    public List<TablePart> TableParts { get; } = [];

    /// <summary>Reads the rows in front of <paramref name="stopRow"/>, and the elements behind the rows when no row is left.</summary>
    public void ReadTo(int stopRow, CancellationToken token)
    {
        _failure?.Throw();
        try
        {
            Read(stopRow, token);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _failure = ExceptionDispatchInfo.Capture(ex);
            Dispose();
            throw;
        }
    }

    public void Dispose()
    {
        _reader?.Dispose();
        _items.Dispose();
        _lists.Dispose();
        _inner.Dispose();
        _outer.Dispose();
    }

    // The token is asked only where the reader stands between two things, so that the next call can go on from there.
    private void Read(int stopRow, CancellationToken token)
    {
        if (_stage == Stage.Start)
        {
            token.ThrowIfCancellationRequested();
            _reader = _package.CreateReaderAhead(_part, _names, CancellationToken.None);
            _stage = ReadHead(_reader) ? Stage.Rows : Stage.Tail;
        }

        while (_stage == Stage.Rows)
        {
            token.ThrowIfCancellationRequested();
            if (!_isRowPending && !NextRow(_reader!))
            {
                _stage = Stage.Tail;
                break;
            }

            _isRowPending = _rowIndex >= stopRow;
            if (_isRowPending)
            {
                return;
            }

            ReadRow(_reader!);
        }

        while (_stage == Stage.Tail)
        {
            token.ThrowIfCancellationRequested();
            if (_hasRoot && _reader!.NextChild(0))
            {
                ReadElement(_reader!, isTail: true);
                continue;
            }

            _sheet.FixedParts = _package.FixedParts.On(_own);
            Dispose();
            _stage = Stage.Done;
            _sheet.IsLoaded = true;
            _sheet.MarkClean();
        }
    }

    /// <summary>Reads up to the first row. False when there is no row to come.</summary>
    private bool ReadHead(XmlReader reader)
    {
        reader.MoveToRoot("worksheet", _partName);
        ElementAttributes.FillRoot(reader, _sheet.Unknown);
        _hasRoot = reader.Enter();
        while (_hasRoot && reader.NextChild(0))
        {
            if (reader.IsMain("sheetData"))
            {
                _rowsDepth = reader.Depth;
                return reader.Enter();
            }

            ReadElement(reader, isTail: false);
        }

        _hasRoot = false;
        return false;
    }
}
