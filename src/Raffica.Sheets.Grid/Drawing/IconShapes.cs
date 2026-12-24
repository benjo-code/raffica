using SkiaSharp;

namespace Raffica.Sheets.Grid;

/// <summary>The shapes of the icons in a square with sides of 1. They are never changed or disposed, so every thread may draw them.</summary>
internal static class IconShapes
{
    private static readonly SKPath s_circle = Circle();
    private static readonly SKPath s_arrow = Polygon(0.5f, 0.05f, 0.92f, 0.5f, 0.66f, 0.5f, 0.66f, 0.95f, 0.34f, 0.95f, 0.34f, 0.5f, 0.08f, 0.5f);
    private static readonly SKPath s_arrowRight = Turned(s_arrow, 90);
    private static readonly SKPath s_arrowDown = Turned(s_arrow, 180);
    private static readonly SKPath s_arrowUpRight = Turned(s_arrow, 45);
    private static readonly SKPath s_arrowDownRight = Turned(s_arrow, 135);
    private static readonly SKPath s_check = Polygon(0.06f, 0.54f, 0.2f, 0.4f, 0.4f, 0.6f, 0.8f, 0.14f, 0.94f, 0.28f, 0.4f, 0.88f);

    private static readonly SKPath s_cross = Polygon(
        0.1f, 0.24f, 0.24f, 0.1f, 0.5f, 0.36f, 0.76f, 0.1f, 0.9f, 0.24f, 0.64f, 0.5f, 0.9f, 0.76f, 0.76f, 0.9f, 0.5f, 0.64f, 0.24f, 0.9f, 0.1f, 0.76f, 0.36f, 0.5f);

    private static readonly SKPath s_exclamation = Rects(new SKRect(0.39f, 0.06f, 0.61f, 0.64f), new SKRect(0.39f, 0.74f, 0.61f, 0.94f));
    private static readonly SKPath s_flag = Polygon(0.14f, 0.05f, 0.92f, 0.33f, 0.26f, 0.61f, 0.26f, 0.95f, 0.14f, 0.95f);
    private static readonly SKPath s_triangle = Polygon(0.5f, 0.16f, 0.95f, 0.84f, 0.05f, 0.84f);
    private static readonly SKPath s_triangleDown = Turned(s_triangle, 180);
    private static readonly SKPath s_dash = Rects(new SKRect(0.08f, 0.38f, 0.92f, 0.62f));
    private static readonly SKPath s_rating = Rects(new SKRect(0.08f, 0.62f, 0.32f, 0.92f), new SKRect(0.38f, 0.36f, 0.62f, 0.92f), new SKRect(0.68f, 0.08f, 0.92f, 0.92f));
    private static readonly SKPath s_star = Star();

    /// <summary>The shape of an icon, null for a kind that does not exist.</summary>
    public static SKPath? Of(IconKind kind) => kind switch
    {
        IconKind.ArrowUp => s_arrow,
        IconKind.ArrowRight => s_arrowRight,
        IconKind.ArrowDown => s_arrowDown,
        IconKind.ArrowUpRight => s_arrowUpRight,
        IconKind.ArrowDownRight => s_arrowDownRight,
        IconKind.CircleGreen or IconKind.CircleYellow or IconKind.CircleRed or IconKind.CircleBlack => s_circle,
        IconKind.Check => s_check,
        IconKind.Exclamation => s_exclamation,
        IconKind.Cross => s_cross,
        IconKind.Flag => s_flag,
        IconKind.Triangle => s_triangle,
        IconKind.TriangleDown => s_triangleDown,
        IconKind.Dash => s_dash,
        IconKind.Star => s_star,
        IconKind.Rating => s_rating,
        _ => null,
    };

    private static SKPath Circle()
    {
        var path = new SKPath();
        path.AddCircle(0.5f, 0.5f, 0.45f);
        return path;
    }

    private static SKPath Polygon(params float[] places)
    {
        var points = new SKPoint[places.Length / 2];
        for (var i = 0; i < points.Length; i++)
        {
            points[i] = new SKPoint(places[2 * i], places[(2 * i) + 1]);
        }

        var path = new SKPath();
        path.AddPoly(points, close: true);
        return path;
    }

    private static SKPath Rects(params SKRect[] rects)
    {
        var path = new SKPath();
        foreach (var rect in rects)
        {
            path.AddRect(rect);
        }

        return path;
    }

    private static SKPath Star()
    {
        var places = new float[20];
        for (var i = 0; i < 10; i++)
        {
            var (sin, cos) = MathF.SinCos(MathF.PI * i / 5);
            var radius = i % 2 == 0 ? 0.48f : 0.2f;
            (places[2 * i], places[(2 * i) + 1]) = (0.5f + (radius * sin), 0.52f - (radius * cos));
        }

        return Polygon(places);
    }

    private static SKPath Turned(SKPath path, float degrees)
    {
        var turned = new SKPath(path);
        turned.Transform(SKMatrix.CreateRotationDegrees(degrees, 0.5f, 0.5f));
        return turned;
    }
}
