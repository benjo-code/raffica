using Avalonia;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Raffica.Shell.Controls;
using Xunit;

namespace Raffica.Shell.Tests.Icons;

public sealed class IconTests
{
    public static TheoryData<string> Names =>
    [
        "Check", "ChevronDown", "ChevronRight", "X", "Search", "Plus", "Minus", "Info", "TriangleAlert",
        "OctagonAlert", "Bold", "Italic", "Underline", "Undo", "Redo", "AlignLeft", "AlignCenter", "AlignRight",
        "ArrowDown", "ArrowLeft", "ArrowRight", "ArrowUp", "BookCopy", "BookOpen", "Brush", "ChevronLeft", "ChevronsLeft",
        "ChevronsRight", "Circle", "CircleHelp", "CircleX", "Copy", "CopyPlus", "CornerDownLeft", "CornerDownRight", "CornerLeftUp",
        "CornerRightDown", "Eraser", "EyeOff", "File", "FileInput", "FileOutput", "FilePlus", "FileX", "FolderOpen",
        "GalleryVertical", "Highlighter", "Image", "ImageDown", "Languages", "LayoutGrid", "ListChecks", "ListTree", "LogOut", "Maximize",
        "Moon", "MousePointer", "MoveDown", "MoveHorizontal", "MoveUp", "MoveUpRight", "OctagonX", "PanelLeft", "PanelRight",
        "PenLine", "Pencil", "Percent", "Printer", "RefreshCw", "RotateCcw", "RotateCw", "Save", "SaveAll", "ScanSearch", "ScanText",
        "Scissors", "Settings", "Signature", "Slash", "Square", "SquareDashed", "SquarePen", "SquareX",
        "Strikethrough", "TextSelect", "Trash2", "Type", "Undo2", "ZoomIn", "ZoomOut",
        "ALargeSmall", "AArrowUp", "AArrowDown", "Superscript", "Subscript", "CaseSensitive", "CaseUpper", "RemoveFormatting", "Palette", "AlignJustify", "ListIndentIncrease", "ListIndentDecrease", "ListChevronsUpDown", "ArrowUpToLine", "ArrowDownToLine", "Link", "Pin", "FileUp", "FileDown", "ListEnd", "Pilcrow", "Baseline", "Ellipsis", "Reply", "Folder", "Monitor", "Download",
    ];

    [AvaloniaTheory]
    [MemberData(nameof(Names))]
    public void EveryIconKeyParsesToANonEmptyGeometry(string name)
    {
        Assert.True(Application.Current!.TryGetResource("Raffica.Icon." + name, Application.Current!.ActualThemeVariant, out var value));

        var geometry = Assert.IsAssignableFrom<Geometry>(value);
        Assert.False(geometry.Bounds.Width <= 0 && geometry.Bounds.Height <= 0);
        Assert.InRange(geometry.Bounds.Right, 0, 24.001);
        Assert.InRange(geometry.Bounds.Bottom, 0, 24.001);
    }

    [Fact]
    public void TheStrokeKeepsOnePointFiveScreenPixels()
    {
        Assert.Equal(2.25, StrokeIcon.StrokeThicknessFor(16));
        Assert.Equal(1.8, StrokeIcon.StrokeThicknessFor(20));
        Assert.Equal(2.4, StrokeIcon.StrokeThicknessFor(15), 10);
    }

    [AvaloniaTheory]
    [InlineData(14)]
    [InlineData(15)]
    [InlineData(16)]
    [InlineData(20)]
    public void TheGridSizesAreAccepted(int size)
    {
        var icon = new StrokeIcon { Size = size };

        icon.Measure(Size.Infinity);

        Assert.Equal(new Size(size, size), icon.DesiredSize);
    }

    [AvaloniaTheory]
    [InlineData(0)]
    [InlineData(18)]
    [InlineData(24)]
    public void ASizeOffTheGridThrows(int size)
    {
        var icon = new StrokeIcon();

        Assert.Throws<ArgumentOutOfRangeException>(() => icon.Size = size);
    }
}
