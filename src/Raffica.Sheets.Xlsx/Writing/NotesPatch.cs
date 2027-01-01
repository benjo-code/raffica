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

    /// <summary>A note or a thread.</summary>
    public static MovingItem Begin(PlacedItem note) =>
        new Note(note, note.Places.Count == 1 && CellRef.TryParse(note.Places[0].Text, out var cell) ? cell : null, null);

    /// <summary>A shape of the old kind: the box of a note, or a control or an old picture, which are not followed.</summary>
    public static MovingItem BeginBox(PlacedItem shape) =>
        shape.TryGet(Type, out var type) && type == "Note"
            && shape.TryGet(Row, out var row) && TryNumber(row, CellRef.MaxRows, out var atRow)
            && shape.TryGet(Column, out var column) && TryNumber(column, CellRef.MaxColumns, out var atColumn)
            && shape.TryGet(Box, out var box)
            ? new Note(shape, new CellRef(atRow, atColumn), box)
            : new Note(shape, null, null);

    /// <summary>Whether a shape of any sheet is a control that takes its values from cells or gives them one.</summary>
    public static bool HasLink(PlacedItem shape) => shape.Places.Any(place => place.Name == Link && !string.IsNullOrWhiteSpace(place.Text));

    /// <summary>What a shape is that is not followed. A picture of the old kind says so; one that says nothing is taken for a control, as most of the kinds are.</summary>
    public static MoveObstacle ObstacleOf(PlacedItem shape) => (shape.TryGet(Type, out var type) ? type?.Trim() : null) switch
    {
        "Note" => MoveObstacle.Notes,
        "Pict" => MoveObstacle.Picture,
        _ => MoveObstacle.Controls,
    };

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

    /// <param name="Original">The item.</param>
    /// <param name="Cell">Its cell in the file, null when it does not say one.</param>
    /// <param name="BoxText">Where its box is in the file, null without one.</param>
    private sealed record Note(PlacedItem Original, CellRef? Cell, string? BoxText) : MovingItem(Original)
    {
        private CellRef At { get; init; } = Cell ?? default;

        private bool IsGone { get; init; }

        public override PlacedItem? Now
        {
            get
            {
                if (IsGone)
                {
                    return null;
                }

                if (Cell is not { } first || At == first)
                {
                    return Original;
                }

                var box = BoxText is null ? null : Moved(BoxText, At.Row - first.Row, At.Col - first.Col);
                return Original.With(place => place.Name switch
                {
                    Ref => At.ToString(),
                    Row => At.Row.ToString(CultureInfo.InvariantCulture),
                    Column => At.Col.ToString(CultureInfo.InvariantCulture),
                    Box => box!,
                    _ => place.Text,
                });
            }
        }

        public override MovingItem? Follow(CellStep step, SheetId? sheet, SheetId? home)
        {
            if (sheet is not { } own || IsGone)
            {
                return this;
            }

            var cell = At;
            return Cell is null ? null : step.Follow(own, ref cell) switch
            {
                CellFate.Unclear => null,
                CellFate.Gone => this with { IsGone = true },
                _ when cell == At => this,

                // What a box says can be moved by any distance or by none.
                _ => BoxText is not null && Moved(BoxText, 0, 0) is null ? null : this with { At = cell },
            };
        }
    }

    /// <summary>A list whose items say their cell in an attribute.</summary>
    private sealed class ListMap(string space, string root, string item) : PlaceMap
    {
        public override bool IsRoot(XmlReader reader) => reader.LocalName == root && reader.NamespaceURI == space;

        public override string? ItemAt(XmlReader reader) => IsItem(reader) ? item : null;

        // A second place of the box, which only some versions of Excel write.
        public override string? TextAt(XmlReader reader, string parent, IReadOnlyList<string> above) => reader.LocalName == "commentPr" ? throw new XlsxFormatException() : null;

        public override string? AttributeAt(XmlReader reader) => IsItem(reader) ? Ref : null;

        private bool IsItem(XmlReader reader) => reader.LocalName == item && reader.NamespaceURI == space;
    }

    private sealed class BoxMap : PlaceMap
    {
        public override bool IsRoot(XmlReader reader) => reader.LocalName == "xml";

        public override string? ItemAt(XmlReader reader) => reader is { Depth: 1, NamespaceURI: Vml } && reader.LocalName != "shapetype" ? "shape" : null;

        public override string? TextAt(XmlReader reader, string parent, IReadOnlyList<string> above) =>
            reader.NamespaceURI != Excel ? null
            : reader.LocalName is Row or Column or Box ? reader.LocalName

            // The macro of a button is no cell.
            : reader.LocalName.StartsWith(Link, StringComparison.Ordinal) && reader.LocalName != "FmlaMacro" ? Link
            : null;

        public override string? AttributeAt(XmlReader reader) => reader is { LocalName: "ClientData", NamespaceURI: Excel } ? Type : null;
    }
}
