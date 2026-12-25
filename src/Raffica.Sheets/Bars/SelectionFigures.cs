using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Raffica.Sheets.Engine.Formats;
using Raffica.Sheets.Grid;
using Raffica.Sheets.Model;
using Raffica.Sheets.Reading;
using Raffica.Shell.Frame;

namespace Raffica.Sheets.Bars;

/// <summary>
/// The figures of the selection in the status bar: average, count, least, greatest and sum. They are calculated on the pool from the capture that is shown, a moment
/// after the last change. A selection with rows that were not read has none, because a sum of a part would be a wrong number.
/// </summary>
internal sealed class SelectionFigures
{
    private const int Average = 0;
    private const int Count = 1;
    private const int Least = 2;
    private const int Greatest = 3;
    private const int Sum = 4;

    // For figures that are being calculated.
    private const string Unknown = "…";

    // The usual width of a character of the figures, and what a figure and the separator behind it take besides the text.
    private const double CharacterWidth = 6.8;
    private const double Separator = 3;

    // What the zoom takes at the right end with the edges of the bar, and the margins of the note.
    private const double ZoomWidth = 236;
    private const double NoteMargin = 18;

    private static readonly TimeSpan s_wait = TimeSpan.FromMilliseconds(100);

    // In a narrow window they go in this order. Count and sum give way only to a long refusal, which is gone with the next move.
    private static readonly int[][] s_goFirst = [[Least, Greatest], [Average], [Sum], [Count]];

    private readonly StatusBar _bar;
    private readonly Func<Action, TimeSpan, IDisposable> _runLater;
    private readonly Func<GridSheet, GridSelection, CancellationToken, SelectionStats> _calculate;
    private readonly string?[] _values = new string?[5];

    private (GridView Cells, CellRange[] Ranges)? _selected;
    private (SheetScene Scene, GridSelection Selection)? _asked;
    private IDisposable? _waiting;
    private CancellationTokenSource? _run;
    private bool _isAskedAgain;

    /// <param name="runLater">Runs something on the UI thread after a time, unless it is disposed before.</param>
    /// <param name="calculate">Runs on the pool.</param>
    public SelectionFigures(StatusBar bar, Func<Action, TimeSpan, IDisposable> runLater, Func<GridSheet, GridSelection, CancellationToken, SelectionStats> calculate)
    {
        (_bar, _runLater, _calculate) = (bar, runLater, calculate);
        Items = new StatusItem[_values.Length];
        for (var i = 0; i < Items.Length; i++)
        {
            // A figure that stays within this many digits moves nothing beside it.
            var label = TemplateOf(i).Length - "{0}".Length;
            Items[i] = new StatusItem
            {
                Text = SheetsStrings.Fill(TemplateOf(i), Unknown),
                FigureMinWidth = (label + (i == Count ? 7 : 9)) * CharacterWidth,
                IsVisible = false,
                Focusable = false,
                IsHitTestVisible = false,
            };
            bar.Trailing.Add(Items[i]);
        }

        bar.PropertyChanged += (_, e) =>
        {
            if (e.Property == Visual.BoundsProperty || e.Property == StatusBar.MessageProperty || e.Property == StatusBar.HintProperty || e.Property == StatusBar.FocusPaneProperty)
            {
                Fit();
            }
        };
    }

    public StatusItem[] Items { get; }

    /// <summary>Something about the selection of these cells may be another one, or other cells are shown; null for none.</summary>
    /// <param name="isLost">Whether the rows that were not read cannot be read.</param>
    public void Update(GridView? cells, bool isLost)
    {
        if (cells?.Scene is not { } scene || cells.Position.Selection is var selection && selection.IsOneCell(scene.Sheet) && selection.Others.Count == 0)
        {
            Clear(null);
            return;
        }

        CellRange[] ranges = [.. selection.Others, selection.Primary];
        if (!scene.Sheet.IsComplete && ranges.Any(r => r.Last.Row >= scene.Sheet.LoadedRows))
        {
            Clear(isLost ? SheetsStrings.StatusRowsNotRead : SheetsStrings.StatusRowsLoading);
            return;
        }

        var isSame = _selected is { } selected && ReferenceEquals(selected.Cells, cells) && selected.Ranges.AsSpan().SequenceEqual(ranges);
        if (isSame && ReferenceEquals(_asked?.Scene, scene))
        {
            return;
        }

        _bar.Context = null;
        _asked = (scene, selection);
        if (isSame)
        {
            // A newer capture of the same rows: what is shown stays, and a run goes on.
            _waiting ??= _runLater(Calculate, s_wait);
            return;
        }

        _selected = (cells, ranges);
        Stop();
        for (var i = 0; i < _values.Length; i++)
        {
            _values[i] = _values[i] is null ? null : Unknown;
        }

        ShowValues();
        _waiting = _runLater(Calculate, s_wait);
    }

    private void Clear(string? context)
    {
        Stop();
        (_selected, _asked) = (null, null);
        _bar.Context = context;
        Array.Clear(_values);
        ShowValues();
    }

    private void Stop()
    {
        _waiting?.Dispose();
        _run?.Cancel();
        (_waiting, _run, _isAskedAgain) = (null, null, false);
    }

    private void Calculate()
    {
        _waiting = null;
        if (_run is null)
        {
            _ = CalculateAsync();
        }
        else
        {
            _isAskedAgain = true;
        }
    }

    private async Task CalculateAsync()
    {
        do
        {
            _isAskedAgain = false;
            var (scene, selection) = _asked!.Value;
            using var stop = new CancellationTokenSource();
            _run = stop;
            var token = stop.Token;
            SelectionStats? stats = null;
            try
            {
                stats = await Task.Run(() => _calculate(scene.Sheet, selection, token), token);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // Another selection by now, or none can be given.
            }

            if (!ReferenceEquals(_run, stop))
            {
                return;
            }

            _run = null;
            SetValues(stats, scene.Styles.Culture);
        }
        while (_isAskedAgain);
    }

    // With an error in the selection Excel shows the count alone.
    private void SetValues(SelectionStats? stats, CultureInfo culture)
    {
        Array.Clear(_values);
        if (stats is { Count: > 0 })
        {
            _values[Count] = stats.Count.ToString("N0", culture);
            if (stats is { Errors: 0, Average: { } average, Min: { } least, Max: { } greatest } && double.IsFinite(stats.Sum))
            {
                (_values[Average], _values[Least], _values[Greatest], _values[Sum]) = (TextOf(average, culture), TextOf(least, culture), TextOf(greatest, culture), TextOf(stats.Sum, culture));
            }
        }

        ShowValues();
    }

    /// <summary>As many digits as the General form has, and never fewer than two decimals, with separators between the thousands.</summary>
    private static string TextOf(double value, CultureInfo culture)
    {
        var size = Math.Abs(value);
        if (size is >= 1E15 or (> 0 and < 1E-4))
        {
            return NumberFormat.General.Format(CellValue.Num(value), new FormatContext(false, culture)).Text;
        }

        var digits = size < 1 ? 1 : (int)Math.Floor(Math.Log10(size)) + 1;
        return value.ToString("#,##0." + new string('#', Math.Max(2, 10 - digits)), culture);
    }

    private void ShowValues()
    {
        for (var i = 0; i < Items.Length; i++)
        {
            if (_values[i] is { } value)
            {
                Items[i].Text = SheetsStrings.Fill(TemplateOf(i), value);
            }
        }

        Fit();
    }

    /// <summary>Shows as many figures as there is room for beside the zoom and the words of the bar. A cut number would be a wrong one.</summary>
    private void Fit()
    {
        var words = _bar.Message ?? _bar.Hint ?? _bar.FocusPane ?? string.Empty;
        var room = _bar.Bounds.Width - ZoomWidth - (words.Length == 0 ? 0 : (words.Length * CharacterWidth) + NoteMargin);
        var width = 0.0;
        foreach (var (item, value) in Items.Zip(_values))
        {
            item.IsVisible = value is not null;
            if (value is not null)
            {
                item.Measure(Size.Infinity);
                width += item.DesiredSize.Width + Separator;
            }
        }

        foreach (var group in s_goFirst.TakeWhile(_ => width > room))
        {
            foreach (var item in group.Select(i => Items[i]).Where(i => i.IsVisible))
            {
                width -= item.DesiredSize.Width + Separator;
                item.IsVisible = false;
            }
        }
    }

    private static string TemplateOf(int figure) => figure switch
    {
        Average => SheetsStrings.StatusAverage,
        Count => SheetsStrings.StatusCount,
        Least => SheetsStrings.StatusMin,
        Greatest => SheetsStrings.StatusMax,
        _ => SheetsStrings.StatusSum,
    };
}
