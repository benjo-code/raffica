using Raffica.Sheets.Model;

namespace Raffica.Sheets.Xlsx.Writing;

/// <summary>Writes the workbook part. It never says which program and version wrote it (<c>fileVersion</c>): Excel then calculates what it does not trust.</summary>
internal sealed class WorkbookWriter
{
    private const string BookViews = "bookViews";

    private readonly Workbook _workbook;
    private readonly string _partName;
    private readonly XlsxLimits _limits;
    private readonly PlacedElements _elements;

    /// <summary>Brings the workbook into the form of the file: see <see cref="PlacedElements"/>.</summary>
    public WorkbookWriter(Workbook workbook, string partName, XlsxLimits limits)
    {
        (_workbook, _partName, _limits) = (workbook, partName, limits);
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

        _elements = new PlacedElements(workbook.Unknown, SchemaOrder.Workbook, new Dictionary<string, bool> { ["definedNames"] = true }, partName, limits);
    }

    public void Write(Stream part)
    {
        using var writer = new PartWriter(part, "workbook", _workbook.Unknown);
        _elements.Write(writer, (name, shell) =>
        {
            switch (name)
            {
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

    // The model holds the active sheet and not the element, see WorkbookReader.
    private void WriteKept(PartWriter writer, UnknownElement element)
    {
        if (PlaceOf(_workbook.ActiveSheet) == 0 || !HasView(element))
        {
            writer.Raw(element.Xml);
            return;
        }

        var views = Fragment.Parse(element.Xml, _partName, _limits);
        views.Descendants(Fragment.Main + "workbookView").First().SetAttributeValue("activeTab", PlaceOf(_workbook.ActiveSheet));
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
