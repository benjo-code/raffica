using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using Raffica.Sheets.Model;
using Raffica.Sheets.Xlsx.Reading;

namespace Raffica.Sheets.Xlsx.Writing;

/// <summary>
/// Whether a sheet is selected in the first window (<c>tabSelected</c>), whose active sheet the model holds. Two selected sheets are a group: what the user enters in
/// one goes into the other too. A second window has a selection of its own, which stays.
/// </summary>
internal static class SelectedSheet
{
    public const string Attribute = "tabSelected";

    private static readonly XName s_view = Fragment.Main + "sheetView";

    /// <summary>Whether a view belongs to the first window.</summary>
    public static bool IsFirstWindow(string? workbookViewId) =>
        workbookViewId is null || (int.TryParse(workbookViewId, NumberStyles.Integer, CultureInfo.InvariantCulture, out var id) && id == 0);

    /// <summary>The view with the sheet selected or not, in the same form in which <see cref="SheetHead"/> writes it. Without a view for it nothing changes.</summary>
    public static SheetView Apply(SheetView view, bool isSelected, string partName, XlsxLimits limits)
    {
        if (view.Xml is null)
        {
            return view;
        }

        var root = Fragment.Parse(view.Xml, partName, limits);
        var element = root.Elements(s_view).FirstOrDefault(v => IsFirstWindow((string?)v.Attribute("workbookViewId")));
        var old = element?.Attribute(Attribute);
        if (element is null || ElementAttributes.IsTrue(old?.Value) == isSelected)
        {
            return view;
        }

        if (old is not null)
        {
            old.Value = isSelected ? "1" : "0";
        }
        else
        {
            element.ReplaceAttributes(new XAttribute(Attribute, "1"), element.Attributes().ToList());
        }

        return view with { Xml = Fragment.TextOf(root, partName, limits) };
    }
}
