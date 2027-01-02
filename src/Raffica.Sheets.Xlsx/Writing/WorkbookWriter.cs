using Raffica.Sheets.Model;

namespace Raffica.Sheets.Xlsx.Writing;

/// <summary>Writes the workbook part. It never says which program and version wrote it (<c>fileVersion</c>): Excel then calculates what it does not trust.</summary>
internal sealed class WorkbookWriter
{
    private const string BookViews = "bookViews";

    private readonly Workbook _workbook;
    private readonly IReadOnlyList<SheetPart> _sheets;
    private readonly string _partName;
    private readonly XlsxLimits _limits;
    private readonly PlacedElements _elements;

    // The element with the views is known by its content, and only the first one with some counts.
    private readonly UnknownElement? _views;

    /// <summary>Brings the workbook into the form of the file: see <see cref="PlacedElements"/>.</summary>
    /// <param name="workbook">The workbook.</param>
    /// <param name="sheets">Its sheets as the file lists them.</param>
    /// <param name="partName">For a failure.</param>
    /// <param name="limits">For reading what is kept.</param>
    public WorkbookWriter(Workbook workbook, IReadOnlyList<SheetPart> sheets, string partName, XlsxLimits limits)
    {
        (_workbook, _sheets, _partName, _limits) = (workbook, sheets, partName, limits);
        if (workbook.Calc is { Manual: true } calc && calc.OtherAttributes.Any(IsMode))
        {
            workbook.FillCalc(calc with { OtherAttributes = [.. calc.OtherAttributes.Where(a => !IsMode(a))] });
        }

        if (PlaceOf(workbook.ActiveSheet) > 0 && !workbook.Unknown.Elements.Any(HasView))
        {
            // Without a view there is no place for the active sheet.
            var views = Fragment.Normalize($"<{BookViews}><workbookView/></{BookViews}>", partName, limits);
            workbook.Unknown.Elements.Refill([.. workbook.Unknown.Elements.Where(e => e.LocalName != BookViews), new UnknownElement(BookViews, views)]);
        }

        _elements = new PlacedElements(workbook.Unknown, SchemaOrder.Workbook, new Dictionary<string, bool> { [SheetListWriter.List] = true, ["definedNames"] = true }, partName, limits);
        _views = workbook.Unknown.Elements.FirstOrDefault(HasView);
    }

    public void Write(Stream part)
    {
        using var writer = new PartWriter(part, "workbook", _workbook.Unknown);
        _elements.Write(writer, (name, shell) =>
        {
            switch (name)
            {
                case SheetListWriter.List:
                    SheetListWriter.Write(writer, _sheets, shell, _partName, _limits);
                    break;
                case "definedNames":
                    ListWriter.Write(writer, name, shell, _workbook.Names, item => WriteName(writer, item), _partName, _limits, hasCount: false);
                    break;
                case "calcPr":
                    WriteCalc(writer);
                    break;
            }
        }, element => WriteKept(writer, element));
        writer.Finish();
    }

    private static bool IsMode(RawAttr attribute) => attribute.LocalName == "calcMode" && attribute.Prefix.Length == 0;

    // A file says a sheet by its place.
    private int PlaceOf(SheetId sheet) => _workbook.Sheet(sheet).Index;

    private bool HasView(UnknownElement element) =>
        element.LocalName == BookViews && Fragment.Parse(element.Xml, _partName, _limits).Descendants(Fragment.Main + "workbookView").Any();

    // The model holds the sheets that a window shows and not the element, see WorkbookReader.
    private void WriteKept(PartWriter writer, UnknownElement element)
    {
        var places = ReferenceEquals(element, _views) ? _workbook.WindowPlaces() : [];
        if (places.All(place => place == default))
        {
            writer.Raw(element.Xml);
            return;
        }

        var views = Fragment.Parse(element.Xml, _partName, _limits);
        foreach (var (view, (active, first)) in views.Descendants(Fragment.Main + "workbookView").Zip(places))
        {
            view.SetAttributeValue("firstSheet", first == 0 ? null : first);
            view.SetAttributeValue("activeTab", active == 0 ? null : active);
        }

        views.WriteTo(writer.Xml);
    }

    private void WriteName(PartWriter writer, DefinedName name)
    {
        writer.Start("definedName");
        writer.Attribute("name", EscapedText.Escape(name.Name));
        if (name.Sheet is { } sheet)
        {
            writer.Attribute("localSheetId", PlaceOf(sheet));
        }

        writer.Flag("hidden", name.Hidden);
        writer.Others(name.OtherAttributes);
        writer.Text(name.Formula);
        writer.End();
    }

    private void WriteCalc(PartWriter writer)
    {
        var calc = _workbook.Calc;
        if (calc.Manual || calc.FullCalcOnLoad || calc.OtherAttributes.Count > 0)
        {
            writer.Start("calcPr");
            writer.Attribute("calcMode", calc.Manual ? "manual" : null);
            writer.Flag("fullCalcOnLoad", calc.FullCalcOnLoad);
            writer.Others(calc.OtherAttributes);
            writer.End();
        }
    }
}
