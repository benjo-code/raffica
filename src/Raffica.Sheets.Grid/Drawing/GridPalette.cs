using SkiaSharp;

namespace Raffica.Sheets.Grid;

/// <summary>The colours of everything in the grid that does not come from the file. <paramref name="SelectionFill"/> is drawn over the cells and lets them through.</summary>
public sealed record GridPalette(
    SKColor Background,
    SKColor GridLine,
    SKColor HeaderBackground,
    SKColor HeaderText,
    SKColor HeaderSelected,
    SKColor Selection,
    SKColor SelectionFill,
    SKColor FrozenLine,
    SKColor Loading)
{
    /// <summary>The colours on white paper: the warm grays of the shell and the green of Raffica Sheets.</summary>
    public static GridPalette Light { get; } = new(
        new SKColor(0xFFFFFFFF),
        new SKColor(0xFFDDD9D0),
        new SKColor(0xFFF1EEE8),
        new SKColor(0xFF57534C),
        new SKColor(0xFFD2E1DA),
        new SKColor(0xFF1E6B47),
        new SKColor(0x241E6B47),
        new SKColor(0xFF847F75),
        new SKColor(0xFFF1EEE8));
}
