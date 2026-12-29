using System.Globalization;
using System.Xml;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Xlsx.Writing;

/// <summary>
/// Notes go with their cells: the notes themselves, the threads that newer versions of Excel show in their place, and the box of each, which is a VML shape. The note of
/// a deleted cell goes with it from all three.
/// </summary>
internal static class NotesPatch
{
    private const string Ref = "ref";
    private const string Threads = "http://schemas.microsoft.com/office/spreadsheetml/2018/threadedcomments";
    private const string Vml = "urn:schemas-microsoft-com:vml";
    private const string Excel = "urn:schemas-microsoft-com:office:excel";
    private const string Type = "ObjectType";
    private const string Link = "Fmla";
    private const string Row = "Row";
    private const string Column = "Column";
    private const string Box = "Anchor";

    public static PlaceMap Comments { get; } = new ListMap(Names.Main, "comments", "comment");

    public static PlaceMap ThreadedComments { get; } = new ListMap(Threads, "ThreadedComments", "threadedComment");

    public static PlaceMap Boxes { get; } = new BoxMap();

    /// <summary>Notes or threads afterwards; null for the whole when one cannot be followed.</summary>
    public static List<PlacedItem?>? Follow(IReadOnlyList<PlacedItem> notes, int sheet, CellMoves moves)
    {
        var after = new List<PlacedItem?>(notes.Count);
        foreach (var note in notes)
        {
            if (note.Places.Count != 1 || !CellRef.TryParse(note.Places[0].Text, out var cell))
            {
                return null;
            }

            var before = cell;
            switch (moves.Follow(sheet, ref cell))
            {
                case CellFate.Unclear:
                    return null;
                case CellFate.Gone:
                    after.Add(null);
                    break;
                default:
                    after.Add(cell == before ? note : note.With(_ => cell.ToString()));
                    break;
            }
        }

        return after;
    }

    /// <summary>The shapes of a sheet afterwards. Null when one is not the box of a note, but a control or an old picture.</summary>
    public static List<PlacedItem?>? FollowBoxes(IReadOnlyList<PlacedItem> shapes, int sheet, CellMoves moves)
    {
        var after = new List<PlacedItem?>(shapes.Count);
        foreach (var shape in shapes)
        {
            if (!shape.TryGet(Type, out var type) || type != "Note"
                || !shape.TryGet(Row, out var row) || !TryNumber(row, CellRef.MaxRows, out var atRow)
                || !shape.TryGet(Column, out var column) || !TryNumber(column, CellRef.MaxColumns, out var atColumn)
                || !shape.TryGet(Box, out var box))
            {
                return null;
            }

            var before = new CellRef(atRow, atColumn);
            var cell = before;
            switch (moves.Follow(sheet, ref cell))
            {
                case CellFate.Unclear:
                    return null;
                case CellFate.Gone:
                    after.Add(null);
                    continue;
                case CellFate.Kept when cell == before:
                    after.Add(shape);
                    continue;
            }

            if (box is not null)
            {
                box = Moved(box, cell.Row - before.Row, cell.Col - before.Col);
                if (box is null)
                {
                    return null;
                }
            }

            after.Add(shape.With(place => place.Name switch
            {
                Row => cell.Row.ToString(CultureInfo.InvariantCulture),
                Column => cell.Col.ToString(CultureInfo.InvariantCulture),
                Box => box!,
                _ => place.Text,
            }));
        }

        return after;
    }

    /// <summary>Whether a shape of any sheet is a control that takes its values from cells or gives them one.</summary>
    public static bool HasLink(PlacedItem shape) => shape.Places.Any(place => place.Name == Link && !string.IsNullOrWhiteSpace(place.Text));

    private static bool TryNumber(string? text, int limit, out int number)
    {
        number = 0;
        return text is not null && int.TryParse(text.AsSpan().Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out number) && number < limit;
    }

    /// <summary>The box as far from its cell as it was, or as near as the edge of the sheet lets it. It is "column, pixels, row, pixels" of two corners.</summary>
    private static string? Moved(string box, int rows, int columns)
    {
        var numbers = new int[8];
        var i = 0;
        foreach (var part in box.AsSpan().Split(','))
        {
            if (i == numbers.Length || !int.TryParse(box.AsSpan(part).Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out numbers[i++]))
            {
                return null;
            }
        }

        if (i < numbers.Length || !TryMove(numbers, 0, columns, CellRef.MaxColumns) || !TryMove(numbers, 2, rows, CellRef.MaxRows))
        {
            return null;
        }

        return string.Join(", ", numbers.Select(number => number.ToString(CultureInfo.InvariantCulture)));

        static bool TryMove(int[] numbers, int at, int distance, int limit)
        {
            ref var first = ref numbers[at];
            ref var last = ref numbers[at + 4];
            if (first < 0 || last < first || last >= limit)
            {
                return false;
            }

            distance = Math.Clamp(distance, -first, limit - 1 - last);
            (first, last) = (first + distance, last + distance);
            return true;
        }
    }

    /// <summary>A list whose items say their cell in an attribute.</summary>
    private sealed class ListMap(string space, string root, string item) : PlaceMap
    {
        public override bool IsRoot(XmlReader reader) => reader.LocalName == root && reader.NamespaceURI == space;

        public override string? ItemAt(XmlReader reader) => IsItem(reader) ? item : null;

        // A second place of the box, which only some versions of Excel write.
        public override string? TextAt(XmlReader reader, string parent) => reader.LocalName == "commentPr" ? throw new XlsxFormatException() : null;

        public override string? AttributeAt(XmlReader reader) => IsItem(reader) ? Ref : null;

        private bool IsItem(XmlReader reader) => reader.LocalName == item && reader.NamespaceURI == space;
    }

    private sealed class BoxMap : PlaceMap
    {
        public override bool IsRoot(XmlReader reader) => reader.LocalName == "xml";

        public override string? ItemAt(XmlReader reader) => reader is { Depth: 1, NamespaceURI: Vml } && reader.LocalName != "shapetype" ? "shape" : null;

        public override string? TextAt(XmlReader reader, string parent) =>
            reader.NamespaceURI != Excel ? null
            : reader.LocalName is Row or Column or Box ? reader.LocalName

            // The macro of a button is no cell.
            : reader.LocalName.StartsWith(Link, StringComparison.Ordinal) && reader.LocalName != "FmlaMacro" ? Link
            : null;

        public override string? AttributeAt(XmlReader reader) => reader is { LocalName: "ClientData", NamespaceURI: Excel } ? Type : null;
    }
}
