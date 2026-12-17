using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace Raffica.Shell.Frame;

/// <summary>
/// One group of items of the <see cref="StatusBar"/>: its children stand side by side, each at the width it asks for, with a 1 x 11 separator between two
/// visible ones. Two neighbours with the class <c>switch</c> are one group 1 px apart, with 6 px around it and no separator in it.
/// </summary>
internal sealed class StatusItemRow : Panel
{
    /// <summary>The colour of the separators.</summary>
    public static readonly StyledProperty<IBrush?> SeparatorBrushProperty = AvaloniaProperty.Register<StatusItemRow, IBrush?>(nameof(SeparatorBrush));

    private const double SeparatorHeight = 11;
    private const double SeparatorWidth = 1;
    private const double SeparatorMargin = 1;
    private const double SwitchGap = 1;
    private const double SwitchPadding = 6;

    private readonly Lines _lines;
    private List<Rect> _separators = [];

    public StatusItemRow()
    {
        _lines = new Lines(this) { IsHitTestVisible = false };
        VisualChildren.Add(_lines);
        Bind(SeparatorBrushProperty, this.GetResourceObservable("Raffica.Brush.Edge.Sheet", value => value as IBrush));
    }

    public IBrush? SeparatorBrush { get => GetValue(SeparatorBrushProperty); set => SetValue(SeparatorBrushProperty, value); }

    /// <summary>Whether a separator follows the last item (something else of the bar stands behind the group).</summary>
    public bool SeparatorAtEnd { get; init; }

    /// <summary>Where the separators are, in the coordinates of the row.</summary>
    internal IReadOnlyList<Rect> Separators => _separators;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == SeparatorBrushProperty)
        {
            _lines.InvalidateVisual();
        }
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var height = 0.0;
        foreach (var child in Children)
        {
            child.Measure(Size.Infinity);
            height = Math.Max(height, child.DesiredSize.Height);
        }

        _lines.Measure(Size.Infinity);
        return new Size(Walk(null, null), height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var separators = new List<Rect>();
        Walk(
            (child, x) => child.Arrange(new Rect(x, 0, child.DesiredSize.Width, finalSize.Height)),
            x => separators.Add(new Rect(x, (finalSize.Height - SeparatorHeight) / 2, SeparatorWidth, SeparatorHeight)));
        if (!separators.SequenceEqual(_separators))
        {
            _separators = separators;
            _lines.InvalidateVisual();
        }

        _lines.Arrange(new Rect(finalSize));
        return finalSize;
    }

    // Goes through the visible children from the left, tells where each one and each separator stands, and returns the width of the row.
    private double Walk(Action<Control, double>? place, Action<double>? separate)
    {
        var x = 0.0;
        Control? previous = null;
        foreach (var child in Children)
        {
            if (!child.IsVisible)
            {
                continue;
            }

            if (previous is not null && IsSwitch(previous) && IsSwitch(child))
            {
                x += SwitchGap;
            }
            else
            {
                x = previous is null ? x : Separate(x + PaddingOf(previous));
                x += PaddingOf(child);
            }

            place?.Invoke(child, x);
            x += child.DesiredSize.Width;
            previous = child;
        }

        if (previous is not null)
        {
            x += PaddingOf(previous);
            x = SeparatorAtEnd ? Separate(x) : x;
        }

        return x;

        double Separate(double at)
        {
            separate?.Invoke(at + SeparatorMargin);
            return at + SeparatorMargin + SeparatorWidth + SeparatorMargin;
        }
    }

    private static bool IsSwitch(Control child) => child.Classes.Contains("switch");

    private static double PaddingOf(Control child) => IsSwitch(child) ? SwitchPadding : 0;

    // A panel draws nothing of its own, so the separators have a visual of their own behind the items.
    private sealed class Lines(StatusItemRow row) : Control
    {
        public override void Render(DrawingContext context)
        {
            if (row.SeparatorBrush is not { } brush)
            {
                return;
            }

            var scale = LayoutHelper.GetLayoutScale(this);
            foreach (var line in row._separators)
            {
                // On whole device pixels, or a thin line is blurred on a scaled screen.
                var origin = new Point(LayoutHelper.RoundLayoutValue(line.X, scale), LayoutHelper.RoundLayoutValue(line.Y, scale));
                var size = new Size(Math.Max(1 / scale, LayoutHelper.RoundLayoutValue(line.Width, scale)), LayoutHelper.RoundLayoutValue(line.Height, scale));
                context.FillRectangle(brush, new Rect(origin, size));
            }
        }
    }
}
