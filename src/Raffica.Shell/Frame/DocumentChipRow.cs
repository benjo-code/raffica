using Avalonia;
using Avalonia.Controls;

namespace Raffica.Shell.Frame;

/// <summary>
/// The row of <see cref="DocumentTabs"/> (author's call 6): the chips 2 px apart, then the "+" button and the list button (28 x 28 each,
/// no gap before them). The chips are as wide as their titles want, at most <c>min(232, room / n)</c> and at least 120; when n chips of
/// 120 do not fit, as many as fit stay (at least one) and the rest is only in the list. The shown chips are the first ones, except that
/// the current chip, when it would be in the list, takes the place of the last one shown. A chip in the list is not visible, so it is no
/// tab stop and is offscreen for assistive technology. Everything is centred on the row's height.
/// </summary>
internal sealed class DocumentChipRow : Panel
{
    /// <summary>The space between two chips.</summary>
    public const double Gap = 2;

    private const double ChipMin = TitleBarMetrics.ChipMin;
    private const double ChipMax = TitleBarMetrics.ChipMax;

    private readonly Button _list;
    private readonly Button _plus;
    private readonly Func<DocumentTab?> _current;
    private readonly List<DocumentTabItem> _shown = [];

    public DocumentChipRow(Button plus, Button list, Func<DocumentTab?> current)
    {
        _plus = plus;
        _list = list;
        _current = current;

        // The order of the children is the tab order: the chips (inserted before these), "+", then the list (B1 spec 5, item 2: "a list at the end").
        Children.Add(plus);
        Children.Add(list);
    }

    /// <summary>The chips shown, left to right, as the last measure placed them.</summary>
    public IReadOnlyList<DocumentTabItem> Shown => _shown;

    protected override Size MeasureOverride(Size availableSize)
    {
        var unbounded = new Size(double.PositiveInfinity, availableSize.Height);
        _list.Measure(unbounded);
        _plus.Measure(unbounded);
        var buttons = (_list.IsVisible ? _list.DesiredSize.Width : 0) + _plus.DesiredSize.Width;
        var chips = Children.OfType<DocumentTabItem>().ToList();
        var room = availableSize.Width - buttons;

        var count = chips.Count;
        double cap = ChipMax;
        if (count > 0 && !double.IsInfinity(room))
        {
            cap = Math.Min(ChipMax, Share(room, count));
            if (cap < ChipMin)
            {
                // Not every chip fits at the minimum width: as many as do stay, the rest go into the list.
                count = Math.Max(1, (int)Math.Floor((room + Gap) / (ChipMin + Gap)));
                cap = Math.Clamp(Share(room, count), ChipMin, ChipMax);
            }
        }

        ChooseShown(chips, count);
        double width = 0;
        double height = Math.Max(_list.DesiredSize.Height, _plus.DesiredSize.Height);
        foreach (var chip in _shown)
        {
            chip.MaxWidth = cap;
            chip.Measure(unbounded);
            width += chip.DesiredSize.Width;
            height = Math.Max(height, chip.DesiredSize.Height);
        }

        width += Gap * Math.Max(0, _shown.Count - 1);
        return new Size(width + buttons, height);
    }

    // The first `count` chips, with the current chip in the place of the last one when it is not among them.
    private void ChooseShown(List<DocumentTabItem> chips, int count)
    {
        _shown.Clear();
        _shown.AddRange(chips.Take(count));
        if (_current() is { } current && count < chips.Count && count > 0 && !_shown.Exists(c => ReferenceEquals(c.Model, current))
            && chips.Find(c => ReferenceEquals(c.Model, current)) is { } chip)
        {
            _shown[^1] = chip;
        }

        foreach (var view in chips)
        {
            var shown = _shown.Contains(view);
            if (view.IsVisible != shown)
            {
                view.IsVisible = shown;
            }
        }
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var x = 0.0;
        foreach (var chip in _shown)
        {
            var size = chip.DesiredSize;
            chip.Arrange(new Rect(x, Centre(finalSize.Height, size.Height), size.Width, size.Height));
            x += size.Width + Gap;
        }

        if (_shown.Count > 0)
        {
            x -= Gap;
        }

        _plus.Arrange(new Rect(new Point(x, Centre(finalSize.Height, _plus.DesiredSize.Height)), _plus.DesiredSize));
        x += _plus.DesiredSize.Width;
        if (_list.IsVisible)
        {
            _list.Arrange(new Rect(new Point(x, Centre(finalSize.Height, _list.DesiredSize.Height)), _list.DesiredSize));
        }

        return finalSize;
    }

    private static double Centre(double outer, double inner) => Math.Max(0, (outer - inner) / 2);

    // The width of each of `count` chips in `room` with the gaps between them, in whole pixels: the layout rounds a chip's width to the
    // pixel, and a share of 134.5 would make four chips 2 px wider than the room.
    private static double Share(double room, int count) => Math.Floor((room - (Gap * (count - 1))) / count);
}
