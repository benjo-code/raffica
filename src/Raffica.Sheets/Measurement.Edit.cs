using System.Diagnostics;
using System.Globalization;
using Avalonia.Input;
using Avalonia.Threading;
using Raffica.Sheets.Documents;
using Raffica.Sheets.Grid;
using Raffica.Sheets.Model;
using Raffica.Sheets.Reading;

namespace Raffica.Sheets;

/// <summary>
/// The runs of the entries. A number is typed over with the next one, in the box in the cell, and costs the time of the Enter key, of the worker from the start of the edit to the
/// scenes that show it and from there until it has nothing left to do, of the build and the painting of the frames up to the first one with the edit, and of the buttons that go on and off with the entry behind them. All of it is wall time. Each is
/// taken back outside the timing. <c>grid-edit case=first</c> is the first entry after the file was read and its formulas were prepared, <c>case=few</c> has the medians of 20 more
/// into the same cell; <c>--measure-edit-early</c> has <c>case=early</c>, one that is typed as soon as the first page is there. <c>gap-ms</c> is the time from the key to the end of
/// the painting that shows the edit.
/// </summary>
internal sealed partial class Measurement
{
    /// <summary>The entries behind the first one.</summary>
    private const int FewEdits = 20;

    private const string EditSwitch = "--measure-edit";
    private const string EarlyEditSwitch = "--measure-edit-early";

    private readonly List<EditSample> _edits = [];
    private GridView? _editedCells;
    private CellRef _editedCell;
    private double _number;

    // Of the entry that is on its way: the state of the workbook before it, the frames before its key, and what the ones since then cost.
    private long _stateBefore;
    private int _framesBeforeKey;
    private long _keyAt;
    private double _keyMs;
    private double _buildMs;
    private double _paintMs;
    private double _buttonsMs;
    private long _paintedAt;

    /// <summary>The line <c>grid-edit ...</c>: medians of the entries, in milliseconds. That of the whole can be another one than the sum of those of its parts.</summary>
    internal static string GridEditLine(string name, IReadOnlyList<EditSample> edits)
    {
        return string.Create(
            CultureInfo.InvariantCulture,
            $"grid-edit case={name} ms={Of(e => e.KeyMs + e.WorkerMs + e.RestMs + e.BuildMs + e.PaintMs + e.ButtonsMs):0.00} key-ms={Of(e => e.KeyMs):0.00} worker-ms={Of(e => e.WorkerMs):0.00} rest-ms={Of(e => e.RestMs):0.00} build-ms={Of(e => e.BuildMs):0.00} paint-ms={Of(e => e.PaintMs):0.00} buttons-ms={Of(e => e.ButtonsMs):0.00} gap-ms={Of(e => e.GapMs):0.00}");

        double Of(Func<EditSample, double> part) => Median(Sorted(edits.Select(part)));
    }

    /// <summary>
    /// The number to type over. The large workbooks of <c>sheets-corpus generate --large</c> are known by their sheets, as in <c>sheets-bench calculate</c>: Lookup!E4 has ten formulas that read
    /// it, a hit count of the 1,000,000 rules has one. In any other file it is the first number of the sheet that is shown.
    /// </summary>
    private static (int Sheet, CellRef Cell)? NumberToChange(SheetsTab tab, bool isEarly)
    {
        if (!isEarly && SheetOf(tab, "Lookup") is { } lookup)
        {
            return (lookup, new CellRef(3, 4));
        }

        return !isEarly && SheetOf(tab, "Rules") is { } rules && tab.Session.Scene(rules) is { Sheet: var counts } && FirstNumber(counts, counts.UsedRows / 2, 12, 13) is { } count ? (rules, count)
            : tab.View.Cells.Scene is { Sheet: var sheet } && FirstNumber(sheet, 0, 0, sheet.UsedColumns) is { } first ? (tab.ActiveSheet, first)
            : null;
    }

    private static int? SheetOf(SheetsTab tab, string name) => tab.Session.Outline.Sheets.Select((each, i) => (each.Name, Index: (int?)i)).FirstOrDefault(each => each.Name == name).Index;

    private static CellRef? FirstNumber(GridSheet sheet, int fromRow, int fromColumn, int stopColumn)
    {
        for (var row = fromRow; row < sheet.UsedRows; row++)
        {
            for (var column = fromColumn; column < stopColumn; column++)
            {
                if (sheet.Cells.Get(row, column).Kind == CellKind.Number && sheet.Cells.Formula(row, column) < 0)
                {
                    return new CellRef(row, column);
                }
            }
        }

        return null;
    }

    private void StartEdits()
    {
        if (IsFinished)
        {
            return;
        }

        if (_window.Workspace.Active is not { } tab)
        {
            Fail("no document is shown");
        }
        else if (NumberToChange(tab, _options.MeasureSwitch == EarlyEditSwitch) is not { } place)
        {
            Fail("the sheet has no number to change");
        }
        else
        {
            tab.GoTo(place.Sheet, new CellRange(place.Cell, place.Cell));
            _editedCell = place.Cell;
            _number = NumberIn(tab);
            _editedCells = tab.View.Cells;
            _editedCells.FrameMeasured = OnEditFrame;
            _window.CommandStatesMeasured = ms => _buttonsMs += ms;
            AfterTwoFrames(() => TypeNumber(tab));
        }
    }

    private void TypeNumber(SheetsTab tab) => Type(tab, (_number + 1).ToString(CultureInfo.InvariantCulture), () => EndEntry(tab));

    private void Type(SheetsTab tab, string text, Action next)
    {
        var cells = tab.View.Cells;
        cells.RaiseEvent(new TextInputEventArgs { RoutedEvent = InputElement.TextInputEvent, Source = cells, Text = text });
        if (tab.EntriesIfMade?.Edit is null || cells.EntryBox is null)
        {
            Fail("no entry could be opened");
            return;
        }

        AfterTwoFrames(() => OnceItIsReady(tab, next));
    }

    // The box is drawn before the key, and the worker has got ready for the edit, as while a user types (WorkbookSession.ExpectEdit). An early one waits for nothing.
    private void OnceItIsReady(SheetsTab tab, Action next)
    {
        if (_options.MeasureSwitch == EarlyEditSwitch || tab.Session.IsIdle)
        {
            next();
        }
        else
        {
            AfterTwoFrames(() => OnceItIsReady(tab, next));
        }
    }

    private void EndEntry(SheetsTab tab)
    {
        var cells = tab.View.Cells;
        (_stateBefore, _framesBeforeKey, _buildMs, _paintMs, _buttonsMs, _paintedAt) = (cells.Scene!.State, cells.MeasuredFrames, 0, 0, 0, 0);
        _keyAt = Stopwatch.GetTimestamp();
        PressEnter(cells);
        _keyMs = Stopwatch.GetElapsedTime(_keyAt).TotalMilliseconds;
        OnceItIsShown(tab, _number + 1, () =>
        {
            _edits.Add(new EditSample(_keyMs, tab.Entries.LastWorkerMs, tab.Session.RestMs, _buildMs, _paintMs, _buttonsMs, Stopwatch.GetElapsedTime(_keyAt, _paintedAt).TotalMilliseconds));
            tab.Entries.Undo();
            OnceItIsShown(tab, _number, () => NextEdit(tab));
        });
    }

    private static void PressEnter(GridView cells) =>
        cells.EntryBox!.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Source = cells.EntryBox, Key = Key.Enter, PhysicalKey = PhysicalKey.Enter });

    private void NextEdit(SheetsTab tab)
    {
        if (tab.Session.Status.State != _stateBefore)
        {
            Fail("an entry was not taken back");
        }
        else if (_options.MeasureSwitch == EarlyEditSwitch)
        {
            Write(GridEditLine("early", _edits));
            Finish(Success);
        }
        else if (_edits.Count > FewEdits)
        {
            Write(GridEditLine("first", _edits[..1]));
            Write(GridEditLine("few", _edits[1..]));
            Finish(Success);
        }
        else
        {
            TypeNumber(tab);
        }
    }

    // The worker has nothing left to do either, so no edit pays for what another one left.
    private void OnceItIsShown(SheetsTab tab, double number, Action next)
    {
        if (IsFinished)
        {
            return;
        }

        if (tab.View.Cells.IsDrawnInPart)
        {
            Fail("a frame could not be painted");
        }
        else if (tab.Entries.IsUnderWay || !tab.Session.IsIdle || _paintedAt == 0)
        {
            // Behind everything the edit has posted, the buttons above all.
            _window.RequestAnimationFrame(_ => _window.Dispatcher.Post(() => OnceItIsShown(tab, number, next), DispatcherPriority.ContextIdle));
        }
        else if (tab.Session.Faults != 0)
        {
            Fail("the calculation has a fault");
        }
        else if (tab.Session.Status.Calculation.Phase != CalcPhase.Idle)
        {
            Fail("the formulas were not calculated");
        }
        else if (tab.Entries.HasAny || NumberIn(tab) != number)
        {
            Fail("an entry was not made");
        }
        else
        {
            next();
        }
    }

    private double NumberIn(SheetsTab tab) => tab.View.Cells.Scene!.Sheet.Cells.Get(_editedCell.Row, _editedCell.Col).Number;

    private void AfterTwoFrames(Action next) => _window.RequestAnimationFrame(_ => _window.RequestAnimationFrame(_ =>
    {
        if (!IsFinished)
        {
            next();
        }
    }));

    // The frames before the one with the edit show the typed text as on its way: they belong to its cost.
    private void OnEditFrame(FrameCost cost)
    {
        if (cost.Number > _framesBeforeKey && _paintedAt == 0)
        {
            _buildMs += cost.BuildMs;
            _paintMs += cost.PaintMs;
            _paintedAt = cost.State != _stateBefore ? cost.PaintedAt : 0;
        }
    }
}

/// <summary>What an entry cost, in milliseconds of wall time.</summary>
/// <param name="WorkerMs">From the start of the edit to the scenes that show it.</param>
/// <param name="RestMs">What the worker did behind them until nothing was left: most of all the formulas that were not calculated yet.</param>
/// <param name="ButtonsMs">What it cost to ask the commands again: an entry turns them off, its end turns them on, and each scene of the worker can change them.</param>
/// <param name="GapMs">From the key to the end of the painting that shows it.</param>
internal readonly record struct EditSample(double KeyMs, double WorkerMs, double RestMs, double BuildMs, double PaintMs, double ButtonsMs, double GapMs);
