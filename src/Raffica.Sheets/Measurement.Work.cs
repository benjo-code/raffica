using System.Diagnostics;
using System.Globalization;
using Avalonia.Input;
using Avalonia.Threading;
using Raffica.Hosting.Saving;
using Raffica.Sheets.Commands;
using Raffica.Sheets.Documents;
using Raffica.Sheets.Grid;
using Raffica.Sheets.Model;
using Raffica.Sheets.Reading;

namespace Raffica.Sheets;

/// <summary>
/// The run of what takes long, and of the keys the user presses meanwhile: <c>grid-work case=...</c>, recorded and never judged. In the workbook of 50,000 rules, known by its sheets, that is
/// <c>many</c>, an entry that most formulas go by, and <c>insert</c>, a row at the top of the rules; in any other file <c>copy</c>, a recovery copy behind an edit, and <c>save</c>, a save under
/// another name, both beside the settings file. <c>ms</c> is the time until the worker has nothing left to do, <c>shown-ms</c> the one to the frame with the change, or until the file is there.
/// All the while an arrow key follows the other, each sent by a thread that nothing holds up: <c>gap-ms</c> is the longest time from one to the end of the painting behind it.
/// </summary>
internal sealed partial class Measurement
{
    private const string WorkSwitch = "--measure-work";

    /// <summary>The choice in the list of <see cref="SheetsCommandIds.InsertCells"/>.</summary>
    private const string InsertedRows = "rows";

    private KeyPresser? _keys;
    private long _workFrom;

    /// <summary>The line <c>grid-work ...</c>.</summary>
    /// <param name="gaps">From each key to its frame, in milliseconds.</param>
    internal static string GridWorkLine(string name, double milliseconds, double shownMs, IEnumerable<double> gaps)
    {
        var gap = Sorted(gaps);
        return string.Create(CultureInfo.InvariantCulture, $"grid-work case={name} ms={milliseconds:0.00} shown-ms={shownMs:0.00} gap-ms={gap[^1]:0.00} gap-median-ms={Median(gap):0.00}");
    }

    private void StartWork()
    {
        if (IsFinished)
        {
            return;
        }

        if (_window.Workspace.Active is not { } tab)
        {
            Fail("no document is shown");
        }
        else if (SheetOf(tab, "Lookup") is { } lookup && SheetOf(tab, "Rules") is { } rules)
        {
            // Lookup!E2 is the default service, as in sheets-bench calculate.
            Enter(tab, lookup, new CellRef(1, 4), "none", press: () => BeginWork(tab), () => EndWork(tab, "many", () => Insert(tab, rules)));
        }
        else if (NumberToChange(tab, isEarly: true) is { } place)
        {
            Enter(tab, place.Sheet, place.Cell, "1234", press: null, () => Copy(tab));
        }
        else
        {
            Fail("the sheet has no number to change");
        }
    }

    private void Enter(SheetsTab tab, SheetId sheet, CellRef cell, string text, Action? press, Action then)
    {
        tab.GoTo(sheet, new CellRange(cell, cell));
        AfterTwoFrames(() =>
        {
            Type(tab, text, () =>
            {
                WatchFrames(tab);
                press?.Invoke();
                PressEnter(tab.View.Cells);
                OnceTheWorkIsDone(tab, work: null, then);
            });
        });
    }

    // At the top of the rules, which the formulas of two sheets read.
    private void Insert(SheetsTab tab, SheetId rules)
    {
        tab.GoTo(rules, new CellRange(default, default));
        AfterTwoFrames(() =>
        {
            WatchFrames(tab);
            BeginWork(tab);
            _window.RunCommand(SheetsCommandIds.InsertCells, InsertedRows);
            OnceTheWorkIsDone(tab, work: null, () => EndWork(tab, "insert", () => Finish(Success)));
        });
    }

    private void Copy(SheetsTab tab)
    {
        BeginWork(tab);
        OnceTheWorkIsDone(tab, CopyAsync(), () => EndWork(tab, "copy", () => Save(tab)));

        async Task<bool> CopyAsync() => await tab.Session.WriteCopyAsync(Beside("copy"), CancellationToken.None) is { Skipped: null };
    }

    // The way of the user behind the dialog: the entries end, the buttons follow, and the file is that of the tab from then on.
    private void Save(SheetsTab tab)
    {
        _window.SavePicker = _ => Task.FromResult<SavePick?>(new SavePick(Beside("saved"), Existed: false));
        BeginWork(tab);
        OnceTheWorkIsDone(tab, _window.Saves.SaveAsAsync(tab), () => EndWork(tab, "save", () => Finish(Success)));
    }

    // Under a name that nothing has: the folder can be one of somebody's own, and a copy replaces what is there.
    private string Beside(string name) => Path.Combine(Path.GetDirectoryName(Path.GetFullPath(_options.SettingsFile!))!, $"{name}-{Guid.NewGuid():N}.xlsx");

    // The first frame of another state of the workbook ends the time to it.
    private void WatchFrames(SheetsTab tab) => (_stateBefore, _paintedAt) = (tab.View.Cells.Scene!.State, 0);

    private void BeginWork(SheetsTab tab)
    {
        _editedCells = tab.View.Cells;
        _keys = new KeyPresser(tab.View.Cells, painted => _paintedAt = _paintedAt == 0 && painted.State != _stateBefore ? painted.PaintedAt : _paintedAt);
        _workFrom = Stopwatch.GetTimestamp();
    }

    /// <param name="work">What is waited for besides the worker; false when there was a failure. Null for an edit, which has to be in a frame.</param>
    private void OnceTheWorkIsDone(SheetsTab tab, Task<bool>? work, Action next)
    {
        if (IsFinished)
        {
            return;
        }

        if (work is { IsCompleted: false } || (work is null && _keys is not null && _paintedAt == 0) || tab.EntriesIfMade?.IsUnderWay == true || !tab.Session.IsIdle || _keys is { Gaps.Count: 0 })
        {
            _window.RequestAnimationFrame(_ => OnceTheWorkIsDone(tab, work, next));
        }
        else if (work is not null && (!work.IsCompletedSuccessfully || !work.Result))
        {
            Fail("the work was not done");
        }
        else if (tab.Session.Faults != 0)
        {
            Fail("the calculation has a fault");
        }
        else if (tab.View.Cells.IsDrawnInPart)
        {
            Fail("a frame could not be painted");
        }
        else
        {
            next();
        }
    }

    private void EndWork(SheetsTab tab, string name, Action next)
    {
        var milliseconds = Stopwatch.GetElapsedTime(_workFrom).TotalMilliseconds;
        var isEdit = name is "many" or "insert";
        Write(GridWorkLine(name, milliseconds, isEdit ? Stopwatch.GetElapsedTime(_workFrom, _paintedAt).TotalMilliseconds : milliseconds, _keys!.Gaps));
        _keys.Dispose();
        _keys = null;
        next();
    }

    /// <summary>Presses Down and Up in turn, the next key a moment behind the frame of the one before, as if somebody else did: a busy UI thread makes a key wait and not come later.</summary>
    private sealed class KeyPresser : IDisposable
    {
        private const int EveryMs = 10;

        private readonly GridView _cells;
        private readonly Action<FrameCost> _painted;
        private readonly Dispatcher _dispatcher = Dispatcher.UIThread;
        private readonly Timer _timer;
        private long _sentAt;
        private bool _isPressed;
        private bool _isUp;
        private int _framesBefore;

        public KeyPresser(GridView cells, Action<FrameCost> painted)
        {
            (_cells, _painted) = (cells, painted);
            cells.FrameMeasured = OnFrame;
            _timer = new Timer(_ => Send(), null, 0, EveryMs);
        }

        /// <summary>From the moment a key was sent to the end of the first painting behind it, in milliseconds.</summary>
        public List<double> Gaps { get; } = [];

        public void Dispose()
        {
            _timer.Dispose();
            _cells.FrameMeasured = null;
        }

        // On a thread of the pool, which needs nothing of the UI thread. Nothing is sent while a key is on its way.
        private void Send()
        {
            if (Interlocked.CompareExchange(ref _sentAt, Stopwatch.GetTimestamp(), 0) == 0)
            {
                _dispatcher.Post(Press, DispatcherPriority.Input);
            }
        }

        private void Press()
        {
            if (_cells.FrameMeasured is null)
            {
                return;
            }

            (_framesBefore, _isPressed) = (_cells.MeasuredFrames, true);
            _cells.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Source = _cells, Key = _isUp ? Key.Up : Key.Down, PhysicalKey = _isUp ? PhysicalKey.ArrowUp : PhysicalKey.ArrowDown });
            _isUp = !_isUp;
        }

        private void OnFrame(FrameCost cost)
        {
            _painted(cost);
            if (_isPressed && cost.Number > _framesBefore)
            {
                Gaps.Add(Stopwatch.GetElapsedTime(Volatile.Read(ref _sentAt), cost.PaintedAt).TotalMilliseconds);
                _isPressed = false;
                Volatile.Write(ref _sentAt, 0);
            }
        }
    }
}
