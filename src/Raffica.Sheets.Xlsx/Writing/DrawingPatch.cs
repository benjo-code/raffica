using System.Globalization;
using System.Xml;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Xlsx.Writing;

/// <summary>One corner of a picture along the rows or the columns: a line of the sheet and how far behind its beginning.</summary>
internal readonly record struct Edge(int Line, string Offset)
{
    public bool IsAtLine => Offset.AsSpan().Trim() is "0";

    public static Edge At(int line) => new(line, "0");
}

/// <summary>How a picture takes part when the cells under it move.</summary>
internal enum AnchorKind
{
    /// <summary>It goes and grows with its cells.</summary>
    WithCells,

    /// <summary>It goes with its first cell and keeps its size, which the file says by the cells under it.</summary>
    WithFirstCell,

    /// <summary>It goes with its first cell and says its size itself.</summary>
    AtFirstCell,

    /// <summary>It stays where it is on the sheet, which the file says by the cells under it.</summary>
    Fixed,
}

/// <summary>The cells a picture, chart or shape stands on.</summary>
internal record struct Anchor(AnchorKind Kind, Edge Left, Edge Top, Edge Right, Edge Bottom)
{
    /// <summary>The cells under it, or the first of them when no more is known. An edge that is just at the beginning of a line has nothing of it.</summary>
    public readonly CellRange Cells => new(new CellRef(Top.Line, Left.Line), new CellRef(LastOf(Top, Bottom), LastOf(Left, Right)));

    /// <summary>Whether its corners are in order and on a sheet.</summary>
    public readonly bool IsValid =>
        Left.Line >= 0 && Top.Line >= 0 && Left.Line <= Right.Line && Top.Line <= Bottom.Line && Right.Line < CellRef.MaxColumns && Bottom.Line < CellRef.MaxRows;

    /// <summary>Follows a shift of its sheet. False when what becomes of it is not certain.</summary>
    public bool TryFollow(in ShiftPlaces places)
    {
        // What comes in just at the end of one, or below the first cell of one that says its size itself, is nothing to it.
        if (!Cells.Overlaps(places.Region))
        {
            return true;
        }

        var (start, end) = places.AlongRows ? (Top, Bottom) : (Left, Right);
        if (Kind == AnchorKind.Fixed || (!places.IsWhole && !IsPushedBySingleCells(places, start.Line)))
        {
            return false;
        }

        if (!TryFollow(places, ref start, ref end))
        {
            return false;
        }

        (Top, Bottom, Left, Right) = places.AlongRows ? (start, end, Left, Right) : (Top, Bottom, start, end);
        return IsValid;
    }

    /// <summary>Follows cells that go to another place of its sheet. False when what becomes of it is not certain.</summary>
    /// <param name="area">The cells.</param>
    /// <param name="target">Where they go.</param>
    public bool TryFollow(CellRange area, CellRange target)
    {
        // It goes with its cells only when all of them do, and what comes onto them is nothing to it.
        if (!area.Contains(Cells))
        {
            return true;
        }

        if (Kind != AnchorKind.WithCells)
        {
            return false;
        }

        var (rows, columns) = (target.First.Row - area.First.Row, target.First.Col - area.First.Col);
        (Left, Top, Right, Bottom) = (Left with { Line = Left.Line + columns }, Top with { Line = Top.Line + rows }, Right with { Line = Right.Line + columns }, Bottom with { Line = Bottom.Line + rows });
        return IsValid;
    }

    /// <summary>
    /// Whether single cells take one along as whole lines do: as many as it is wide, in front of it. With fewer of them, or among its own, Excel does this or that. One that
    /// keeps its size is measured again.
    /// </summary>
    private readonly bool IsPushedBySingleCells(in ShiftPlaces places, int first) =>
        Kind == AnchorKind.WithCells && (places.IsInsert ? places.First <= first : places.First + places.Count <= first)
        && (places.AlongRows
            ? places.Region.First.Col <= Cells.First.Col && places.Region.Last.Col >= Cells.Last.Col
            : places.Region.First.Row <= Cells.First.Row && places.Region.Last.Row >= Cells.Last.Row);

    private readonly bool TryFollow(in ShiftPlaces places, ref Edge start, ref Edge end)
    {
        var (first, last, count) = (start.Line, LastOf(start, end), places.Count);
        var behind = places.First + count;
        if (places.IsInsert ? places.First <= first : behind <= first)
        {
            var distance = places.IsInsert ? count : -count;
            (start, end) = (start with { Line = first + distance }, end with { Line = end.Line + distance });
            return true;
        }

        // Among its cells. How high the lines are is not known here, so one of a fixed size cannot be measured again. One without any cell left goes in Excel, which would take
        // its part out of the file too.
        if (Kind != AnchorKind.WithCells || (!places.IsInsert && places.First <= first && last < behind))
        {
            return false;
        }

        if (places.IsInsert)
        {
            end = end with { Line = end.Line + count };
            return true;
        }

        start = first >= places.First ? Edge.At(places.First) : start;
        end = end.Line < behind ? Edge.At(places.First) : end with { Line = end.Line - count };
        return true;
    }

    private static int LastOf(Edge start, Edge end) => end.IsAtLine && end.Line > start.Line ? end.Line - 1 : end.Line;
}

/// <summary>Pictures, charts and shapes go with the cells they stand on, and the cells that shapes show or pictures are taken of are followed.</summary>
internal static class DrawingPatch
{
    private const string Spreadsheet = "http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing";
    private const string TwoCells = "twoCellAnchor";
    private const string OneCell = "oneCellAnchor";
    private const string NoCell = "absoluteAnchor";
    private const string EditAs = "editAs";
    private const string TextLink = "textlink";
    private const string CameraRange = "cellRange";
    private const string From = "from.";
    private const string To = "to.";
    private const string Col = "col";
    private const string ColOff = "colOff";
    private const string Row = "row";
    private const string RowOff = "rowOff";

    /// <summary>The drawing of a sheet.</summary>
    public static PlaceMap Drawing { get; } = new SheetMap();

    /// <summary>The shapes in a chart, which stand on no cell.</summary>
    public static PlaceMap ChartShapes { get; } = new ShapeMap("userShapes");

    public static MovingItem Begin(PlacedItem item)
    {
        var isAnchor = item.Kind is TwoCells or OneCell;
        var formulas = item.Places.Where(IsFormula).ToArray();
        return new Drawn(item, isAnchor && TryAnchor(item, out var anchor) ? anchor : null, isAnchor)
        {
            Formulas = Array.ConvertAll(formulas, place => place.Text),
            AreLinks = Array.ConvertAll(formulas, place => place.Name == TextLink),
        };
    }

    private static bool IsFormula(Place place) => place.Name is TextLink or CameraRange;

    private static bool TryAnchor(PlacedItem item, out Anchor anchor)
    {
        anchor = default;
        if (!item.TryGet(EditAs, out var editAs) || !TryEdge(item, From + Col, From + ColOff, out var left) || !TryEdge(item, From + Row, From + RowOff, out var top))
        {
            return false;
        }

        if (item.Kind == OneCell)
        {
            anchor = new Anchor(AnchorKind.AtFirstCell, left, top, new Edge(left.Line, string.Empty), new Edge(top.Line, string.Empty));
            return anchor.IsValid;
        }

        AnchorKind? kind = editAs switch
        {
            null or "twoCell" => AnchorKind.WithCells,
            "oneCell" => AnchorKind.WithFirstCell,
            "absolute" => AnchorKind.Fixed,
            _ => null,
        };
        if (kind is not { } known || !TryEdge(item, To + Col, To + ColOff, out var right) || !TryEdge(item, To + Row, To + RowOff, out var bottom))
        {
            return false;
        }

        anchor = new Anchor(known, left, top, right, bottom);
        return anchor.IsValid;
    }

    private static bool TryEdge(PlacedItem item, string line, string offset, out Edge edge)
    {
        edge = default;
        if (!item.TryGet(line, out var number) || !item.TryGet(offset, out var distance) || distance is null
            || !int.TryParse(number.AsSpan().Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var at))
        {
            return false;
        }

        edge = new Edge(at, distance);
        return true;
    }

    /// <param name="Original">The item.</param>
    /// <param name="First">Where it stands in the file, null when it does not say so, or on no cell.</param>
    /// <param name="IsAnchor">Whether it has to stand on a cell.</param>
    private sealed record Drawn(PlacedItem Original, Anchor? First, bool IsAnchor) : MovingItem(Original)
    {
        private Anchor? At { get; init; } = First;

        /// <summary>What it reads, in the order of its places.</summary>
        public required string[] Formulas { get; init; }

        /// <summary>Which of them are links of a shape to the text of a cell. Excel keeps the shape with its text when the sheet of the cell goes.</summary>
        public required bool[] AreLinks { get; init; }

        public override PlacedItem Now
        {
            get
            {
                if (At == First && Formulas.Length == 0)
                {
                    return Original;
                }

                var (before, now, formula) = (First.GetValueOrDefault(), At.GetValueOrDefault(), 0);
                return Original.With(place => place.Name switch
                {
                    From + Col => Text(place, before.Left, now.Left),
                    From + ColOff => At is null ? place.Text : now.Left.Offset,
                    From + Row => Text(place, before.Top, now.Top),
                    From + RowOff => At is null ? place.Text : now.Top.Offset,
                    To + Col => Text(place, before.Right, now.Right),
                    To + ColOff => At is null ? place.Text : now.Right.Offset,
                    To + Row => Text(place, before.Bottom, now.Bottom),
                    To + RowOff => At is null ? place.Text : now.Bottom.Offset,
                    TextLink or CameraRange => Formulas[formula++],
                    _ => place.Text,
                });

                static string Text(Place place, Edge before, Edge now) => before.Line == now.Line ? place.Text : now.Line.ToString(CultureInfo.InvariantCulture);
            }
        }

        public override MovingItem? Follow(CellStep step, SheetId? sheet, SheetId? home)
        {
            var now = this;
            if (sheet is { } own && IsAnchor)
            {
                if (At is not { } anchor || !step.TryFollow(own, ref anchor))
                {
                    return null;
                }

                now = anchor == At ? this : this with { At = anchor };
            }

            for (var i = 0; i < Formulas.Length; i++)
            {
                // What becomes of a picture of cells then was not asked.
                if (step.Follow(Formulas[i], home, step.IsRemoval && AreLinks[i], out var isLost) is not { } formula || (isLost && !AreLinks[i]))
                {
                    return null;
                }

                if (formula != now.Formulas[i])
                {
                    now = ReferenceEquals(now.Formulas, Formulas) ? now with { Formulas = [.. Formulas] } : now;
                    now.Formulas[i] = formula;
                }
            }

            return now;
        }
    }

    /// <summary>Shapes that show the text of a cell, and pictures that Excel's camera takes of cells.</summary>
    private class ShapeMap(string root) : PlaceMap
    {
        public override bool IsRoot(XmlReader reader) => reader.LocalName == root;

        public override string? AttributeAt(XmlReader reader) => reader.LocalName switch
        {
            "sp" => TextLink,
            "cameraTool" => CameraRange,
            _ => null,
        };
    }

    private sealed class SheetMap() : ShapeMap("wsDr")
    {
        public override bool IsRoot(XmlReader reader) => base.IsRoot(reader) && reader.NamespaceURI == Spreadsheet;

        // An anchor can stand among alternatives for programs that do not know what is in it: each of them is one of its own.
        public override string? ItemAt(XmlReader reader) =>
            reader.NamespaceURI == Spreadsheet && reader.LocalName is TwoCells or OneCell or NoCell ? reader.LocalName
            : reader.NamespaceURI == Names.MarkupCompatibility ? null
            : throw new XlsxFormatException();

        public override string? TextAt(XmlReader reader, string parent, IReadOnlyList<string> above) =>
            reader.NamespaceURI == Spreadsheet && parent is "from" or "to" ? (reader.LocalName, parent == "from") switch
            {
                (Col, true) => From + Col,
                (ColOff, true) => From + ColOff,
                (Row, true) => From + Row,
                (RowOff, true) => From + RowOff,
                (Col, false) => To + Col,
                (ColOff, false) => To + ColOff,
                (Row, false) => To + Row,
                (RowOff, false) => To + RowOff,
                _ => null,
            }
            : null;

        public override string? AttributeAt(XmlReader reader) =>
            reader is { LocalName: TwoCells, NamespaceURI: Spreadsheet } ? EditAs : base.AttributeAt(reader);
    }
}
