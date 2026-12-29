using System.Xml.Linq;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Editing.Structure;

/// <summary>
/// The tables of a sheet when cells move. A table goes with its cells when all of them move on their sheet; otherwise it stays, and only its formulas follow.
/// </summary>
internal sealed class MoveTables(FormulaFollower follower, MovePlaces places, Worksheet sheet)
{
    /// <summary>Says why a move cannot be made for a table.</summary>
    public EditRefusal Check()
    {
        foreach (var table in sheet.Tables)
        {
            var isFrom = sheet.Index == places.FromSheet;
            if (isFrom && places.Source.Contains(table.Range))
            {
                // A table cannot be given to another sheet: it is a part of the file that belongs to the one it is on.
                if (places.LeavesSheet)
                {
                    return EditRefusal.CannotMove;
                }

                if (sheet.Tables.Any(other => !places.Source.Contains(other.Range) && other.Range.Overlaps(places.Moved(table.Range))))
                {
                    return EditRefusal.SplitsTable;
                }

                continue;
            }

            if (table.HasHeader && ((isFrom && HeaderOf(table).Overlaps(places.Source)) || (sheet.Index == places.ToSheet && HeaderOf(table).Overlaps(places.Target))))
            {
                return EditRefusal.TableHeader;
            }
        }

        return EditRefusal.None;
    }

    /// <summary>The tables afterwards, the same objects for those that stay as they are. False when one cannot be followed.</summary>
    public bool TryFollow(out List<SheetTable> tables)
    {
        tables = [];
        foreach (var table in sheet.Tables)
        {
            var moves = sheet.Index == places.FromSheet && places.Source.Contains(table.Range);
            if (!moves && !TableFollower.MayHaveFormulas(table))
            {
                tables.Add(table);
                continue;
            }

            if (!KeptXml.TryParse(table.Xml, out var root)
                || !TableFollower.TryFormulas(root, (string text, bool isArray, out string now) => moves ? follower.TryFollowMoved(text, out now) : follower.TryFollow(sheet.Index, text, out now, isArray))
                || (moves && !TryPlace(root)))
            {
                return false;
            }

            var now = moves ? table with { Range = places.Moved(table.Range) } : table;
            var xml = KeptXml.TextOf(root);
            tables.Add(xml == table.Xml ? now : now with { Xml = xml });
        }

        return true;
    }

    private bool TryPlace(XElement root) =>
        KeptXml.TryMove(root.Attribute("ref"), places) && root.Elements().All(each => each.Name.LocalName switch
        {
            "autoFilter" => MoveElements.TryMoveFilter(each, places),
            "sortState" => MoveElements.TryMoveOrder(each, places),
            _ => true,
        });

    private static CellRange HeaderOf(SheetTable table) => table.Range with { Last = table.Range.Last with { Row = table.Range.First.Row } };
}
