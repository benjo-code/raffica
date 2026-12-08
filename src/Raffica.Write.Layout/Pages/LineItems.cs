namespace Raffica.Write.Layout;

/// <summary>Turns one laid-out line into page items: highlight fills, glyph runs, underline and strike-through rules, and inline boxes.</summary>
internal static class LineItems
{
    private const uint Black = 0xFF000000;

    private const float BarGap = 6f;
    private const float CellBarGap = 3f;
    private const float BarWidth = 1.5f;
    private const float BarOverlap = 0.5f;

    // The bar of the markup: a line that holds a change (an insertion or ghost text) has a thin bar in the author's colour just left of the text area, never over the text: the
    // bar ends before x (in a table cell closer to the text, so it stays inside the cell's padding), and where the page has no room left of x (a margin under the gap) it
    // lies outside the page and is clipped. The bars of consecutive lines overlap a little, so no seam shows where the lines meet at a fractional coordinate. An index loop: this
    // runs for every line of every layout, and an enumerator of the list would allocate.
    private static void ChangeBar(PageBuilder page, LineBox line, float x, float top, bool inCell)
    {
        var runs = line.Runs;
        for (var i = 0; i < runs.Count; i++)
        {
            var run = runs[i];
            if (run.Run.Mark != RevisionMark.None && !run.IsLabel)
            {
                var gap = inCell ? CellBarGap : BarGap;
                page.Add(new RuleItem(x - gap, top, BarWidth, line.Height + BarOverlap, run.Run.Color ?? Black));
                return;
            }
        }
    }

    /// <summary>Adds the items of <paramref name="line"/>, whose left edge is <paramref name="x"/> and top is <paramref name="top"/> on the page.</summary>
    public static void Emit(PageBuilder page, LineBox line, float x, float top, bool inCell = false)
    {
        var baseline = top + line.Baseline;
        ChangeBar(page, line, x, top, inCell);
        foreach (var run in line.Runs)
        {
            if (run.Glyphs.Length == 0 && run.Width <= 0f)
            {
                continue;
            }

            var left = x + run.X;
            var formatting = run.Run;
            var color = formatting.Color ?? Black;
            var runBaseline = baseline - run.Raise;
            var decorated = !run.IsLabel && !run.IsLeader;
            if (decorated && formatting.Highlight is { } highlight && run.Width > 0f)
            {
                var ascent = run.Face.Ascent * run.Size;
                page.Add(new FillItem(left, runBaseline - ascent, run.Width, (run.Face.Ascent + run.Face.Descent) * run.Size, highlight));
            }

            if (run.Glyphs.Length > 0)
            {
                page.Add(new GlyphRunItem(run.Face, run.Size, color, run.GlyphArray, run.XArray, left, runBaseline, run.Text, run.Clusters));
            }

            if (!decorated || run.Width <= 0f)
            {
                continue;
            }

            var thickness = Math.Max(0.5f, run.Size / 18f);
            if (formatting.Underline != UnderlineKind.None)
            {
                var y = runBaseline + (run.Size * 0.1f);
                var weight = formatting.Underline == UnderlineKind.Thick ? thickness * 2f : thickness;
                page.Add(new RuleItem(left, y, run.Width, weight, color));
                if (formatting.Underline == UnderlineKind.DoubleLine)
                {
                    page.Add(new RuleItem(left, y + (thickness * 2f), run.Width, weight, color));
                }
            }

            if (formatting.Strike)
            {
                page.Add(new RuleItem(left, runBaseline - (run.Size * 0.28f), run.Width, thickness, color));
            }
        }

        foreach (var placed in line.Boxes)
        {
            var box = placed.Box;
            var left = x + placed.X;
            var y = top + placed.Top;
            if (box.Image is { } image)
            {
                page.Add(new ImageItem(image, left, y, box.Width, box.Height));
                page.AddPicture(box.Anchor, left, y, box.Width, box.Height);
            }
            else
            {
                page.Add(new PlaceholderItem(left, y, box.Width, box.Height));
            }
        }
    }
}
