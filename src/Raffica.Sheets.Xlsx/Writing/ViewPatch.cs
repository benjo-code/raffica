using System.Globalization;
using System.Xml.Linq;
using Raffica.Sheets.Model;
using Raffica.Sheets.Xlsx.Reading;

namespace Raffica.Sheets.Xlsx.Writing;

/// <summary>Brings the XML of a view in line with its other properties. What did not change stays as it is.</summary>
internal static class ViewPatch
{
    private static readonly XName s_view = Fragment.Main + "sheetView";
    private static readonly XName s_pane = Fragment.Main + "pane";
    private static readonly XName s_selection = Fragment.Main + "selection";

    public static SheetView Apply(SheetView view, string partName, XlsxLimits limits)
    {
        var old = view.Xml is null ? new SheetView(0, 0, 100, true, false, null) : ViewReader.Read(view.Xml, partName, limits);

        // The saved places are those of the XML, whatever the view says.
        view = view with { FrozenFrom = old.FrozenFrom, ScrollStart = old.ScrollStart, ActiveCell = old.ActiveCell };
        if (old == view)
        {
            return view;
        }

        var root = view.Xml is null ? new XElement(Fragment.Main + "sheetViews") : Fragment.Parse(view.Xml, partName, limits);
        var element = root.Descendants(s_view).FirstOrDefault();
        if (element is null)
        {
            element = new XElement(s_view, new XAttribute("workbookViewId", 0));
            root.AddFirst(element);
        }

        if (view.ZoomPercent != old.ZoomPercent)
        {
            element.SetAttributeValue("zoomScale", view.ZoomPercent == 100 ? null : view.ZoomPercent);
            if (element.Attribute("zoomScaleNormal") is { } normal && element.Attribute("view") is null or { Value: "normal" })
            {
                // The zoom of the normal view once more, which counts when the user comes back to it.
                normal.Value = view.ZoomPercent.ToString(CultureInfo.InvariantCulture);
            }
        }

        if (view.ShowGridLines != old.ShowGridLines)
        {
            element.SetAttributeValue("showGridLines", view.ShowGridLines ? null : "0");
        }

        if (view.RightToLeft != old.RightToLeft)
        {
            element.SetAttributeValue("rightToLeft", view.RightToLeft ? "1" : null);
        }

        if ((view.FrozenRows, view.FrozenColumns) != (old.FrozenRows, old.FrozenColumns))
        {
            Freeze(element, view.FrozenRows, view.FrozenColumns);
            view = view with { FrozenFrom = default, ScrollStart = FirstScrolled(view.FrozenRows, view.FrozenColumns), ActiveCell = ActiveCell(element) };
        }

        return view with { Xml = Fragment.TextOf(root, partName, limits) };
    }

    private static void Freeze(XElement view, int rows, int columns)
    {
        // Excel refuses a selection in a pane that is not there (probed 2026-12-23), and what is frozen begins at the first cell.
        view.Elements(s_selection).Where(s => s.Attribute("pane") is not null).Remove();
        view.Elements(s_pane).Remove();
        view.SetAttributeValue("topLeftCell", null);
        if (rows == 0 && columns == 0)
        {
            return;
        }

        view.AddFirst(new XElement(
            s_pane,
            columns > 0 ? new XAttribute("xSplit", columns) : null,
            rows > 0 ? new XAttribute("ySplit", rows) : null,
            new XAttribute("topLeftCell", FirstScrolled(rows, columns).ToString()!),
            new XAttribute("activePane", (rows, columns) switch { (0, _) => "topRight", (_, 0) => "bottomLeft", _ => "bottomRight" }),
            new XAttribute("state", "frozen")));
    }

    /// <summary>The first cell behind the frozen ones, null without any.</summary>
    private static CellRef? FirstScrolled(int rows, int columns) => rows == 0 && columns == 0 ? null : new CellRef(rows, columns);

    /// <summary>What <see cref="Freeze"/> leaves of the active cell: a selection without a pane, which is the active one only where nothing is frozen.</summary>
    private static CellRef? ActiveCell(XElement view) =>
        view.Element(s_pane) is null && CellRef.TryParse(view.Element(s_selection)?.Attribute("activeCell")?.Value, out var cell) ? cell : null;
}
