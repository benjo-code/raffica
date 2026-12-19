using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;

namespace Raffica.Shell.Controls;

/// <summary>
/// Draws a stroke icon whose geometry lives in a 24-unit space (the Lucide grid) at 14, 15, 16 or 20 device-independent pixels.
/// The stroke is always 1.5 px on screen, with round caps and joins; it has no fill unless <see cref="Fill"/> is set (the pin of a pinned file on Start).
/// </summary>
public sealed class StrokeIcon : Control
{
    /// <summary>The path data of the icon, in 24-unit space (resources <c>Raffica.Icon.*</c>).</summary>
    public static readonly StyledProperty<Geometry?> DataProperty =
        AvaloniaProperty.Register<StrokeIcon, Geometry?>(nameof(Data));

    /// <summary>The edge length on screen: 14 (the status bar), 15 (the side tabs), 16 or 20.</summary>
    public static readonly StyledProperty<int> SizeProperty =
        AvaloniaProperty.Register<StrokeIcon, int>(nameof(Size), 16, coerce: CoerceSize);

    /// <summary>The brush of the stroke. Unset, the icon takes the inherited text colour.</summary>
    public static readonly StyledProperty<IBrush?> StrokeProperty =
        AvaloniaProperty.Register<StrokeIcon, IBrush?>(nameof(Stroke));

    /// <summary>The brush the closed shapes of the icon are filled with; unset, the icon is a line drawing.</summary>
    public static readonly StyledProperty<IBrush?> FillProperty =
        AvaloniaProperty.Register<StrokeIcon, IBrush?>(nameof(Fill));

    private const double GridUnits = 24;
    private const double ScreenThickness = 1.5;

    static StrokeIcon()
    {
        AffectsMeasure<StrokeIcon>(SizeProperty);
        AffectsRender<StrokeIcon>(DataProperty, SizeProperty, StrokeProperty, FillProperty, TextElement.ForegroundProperty);
    }

    public Geometry? Data
    {
        get => GetValue(DataProperty);
        set => SetValue(DataProperty, value);
    }

    /// <exception cref="ArgumentOutOfRangeException">The value is none of these sizes.</exception>
    public int Size
    {
        get => GetValue(SizeProperty);
        set => SetValue(SizeProperty, value);
    }

    public IBrush? Stroke
    {
        get => GetValue(StrokeProperty);
        set => SetValue(StrokeProperty, value);
    }

    public IBrush? Fill
    {
        get => GetValue(FillProperty);
        set => SetValue(FillProperty, value);
    }

    /// <summary>The brush the icon is drawn with: its own <see cref="Stroke"/>, else the inherited text colour.</summary>
    internal IBrush? EffectiveStroke => Stroke ?? TextElement.GetForeground(this);

    /// <summary>The stroke thickness in the 24-unit space that comes out as 1.5 px on screen at <paramref name="size"/>.</summary>
    public static double StrokeThicknessFor(int size) => ScreenThickness * GridUnits / size;

    protected override Size MeasureOverride(Size availableSize) => new(Size, Size);

    public override void Render(DrawingContext context)
    {
        base.Render(context);

        // Without a stroke of its own the icon takes the text colour it sits in (an icon inside a button follows the button states).
        if (Data is not { } data || EffectiveStroke is not { } stroke)
        {
            return;
        }

        var pen = new Pen(stroke, StrokeThicknessFor(Size), lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
        var scale = Size / GridUnits;
        using (context.PushTransform(Matrix.CreateScale(scale, scale)))
        {
            context.DrawGeometry(Fill, pen, data);
        }
    }

    private static int CoerceSize(AvaloniaObject sender, int value) =>
        value is 14 or 15 or 16 or 20
            ? value
            : throw new ArgumentOutOfRangeException(nameof(value), value, "The icon size is 14, 15, 16 or 20.");
}
