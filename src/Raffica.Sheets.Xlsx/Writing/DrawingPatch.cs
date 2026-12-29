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
        // What comes in below the first cell of one that says its size itself is nothing to it.
        if (!Cells.Overlaps(places.Region))
        {
            return true;
        }

        if (!places.IsWhole || Kind == AnchorKind.Fixed)
        {
            return false;
        }

        var (start, end) = places.AlongRows ? (Top, Bottom) : (Left, Right);
        if (!TryFollow(places, ref start, ref end))
        {
            return false;
        }

        (Top, Bottom, Left, Right) = places.AlongRows ? (start, end, Left, Right) : (Top, Bottom, start, end);
        return IsValid;
    }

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

        // Among its cells. How high the lines are is not known here, so one of a fixed size cannot be measured again; of one without any cell left Excel was not asked.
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

    /// <summary>The items afterwards, null when one cannot be followed. Without a sheet, or on one whose cells have not moved, only formulas are.</summary>
    public static List<PlacedItem?>? Follow(IReadOnlyList<PlacedItem> items, int? sheet, CellMoves moves)
    {
        var after = new List<PlacedItem?>(items.Count);
        foreach (var item in items)
        {
            var now = item;
            if (sheet is { } index && item.Kind is TwoCells or OneCell && !TryFollow(ref now, index, moves))
            {
                return null;
            }

            var isLost = false;
            now = now.With(place =>
            {
                var formula = place.Name is TextLink or CameraRange ? moves.Follow(place.Text) : place.Text;
                isLost |= formula is null;
                return formula ?? string.Empty;
            });
            if (isLost)
            {
                return null;
            }

            after.Add(now);
        }

        return after;
    }

    private static bool TryFollow(ref PlacedItem item, int sheet, CellMoves moves)
    {
        if (!item.TryGet(EditAs, out var editAs) || !TryEdge(item, From + Col, From + ColOff, out var left) || !TryEdge(item, From + Row, From + RowOff, out var top))
        {
            return false;
        }

        Edge right, bottom;
        AnchorKind kind;
        if (item.Kind == OneCell)
        {
            (kind, right, bottom) = (AnchorKind.AtFirstCell, new Edge(left.Line, string.Empty), new Edge(top.Line, string.Empty));
        }
        else if (!TryEdge(item, To + Col, To + ColOff, out right) || !TryEdge(item, To + Row, To + RowOff, out bottom))
        {
            return false;
        }
        else
        {
            switch (editAs)
            {
                case null or "twoCell":
                    kind = AnchorKind.WithCells;
                    break;
                case "oneCell":
                    kind = AnchorKind.WithFirstCell;
                    break;
                case "absolute":
                    kind = AnchorKind.Fixed;
                    break;
                default:
                    return false;
            }
        }

        var anchor = new Anchor(kind, left, top, right, bottom);
        if (!anchor.IsValid || !moves.TryFollow(sheet, ref anchor))
        {
            return false;
        }

        item = item.With(place => place.Name switch
        {
            From + Col => Text(place, left, anchor.Left),
            From + ColOff => anchor.Left.Offset,
            From + Row => Text(place, top, anchor.Top),
            From + RowOff => anchor.Top.Offset,
            To + Col => Text(place, right, anchor.Right),
            To + ColOff => anchor.Right.Offset,
            To + Row => Text(place, bottom, anchor.Bottom),
            To + RowOff => anchor.Bottom.Offset,
            _ => place.Text,
        });
        return true;

        static string Text(Place place, Edge before, Edge now) => before.Line == now.Line ? place.Text : now.Line.ToString(CultureInfo.InvariantCulture);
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

        public override string? TextAt(XmlReader reader, string parent) =>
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
