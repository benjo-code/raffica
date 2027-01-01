using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using Raffica.Sheets.Model;
using Raffica.Sheets.Xlsx.Writing;

namespace Raffica.Sheets.Xlsx.Reading;

/// <summary>
/// Reads what the workbook part says besides its sheets (<see cref="PackageIndex"/> reads those): date system, names, calculation. The rest stays as unknown elements,
/// with three exceptions: <c>fileVersion</c> is dropped, because Sheets never writes it, of the <c>sheets</c> element only what it has besides the sheets is kept, and the
/// places of sheets are taken out of <c>bookViews</c>, because the model holds them (<see cref="Workbook.Windows"/>).
/// </summary>
internal static class WorkbookReader
{
    public static void Read(XmlReader reader, Workbook workbook, string partName, ReadTotals totals)
    {
        reader.MoveToRoot("workbook", partName);
        ElementAttributes.FillRoot(reader, workbook.Unknown);
        if (!reader.Enter())
        {
            return;
        }

        while (reader.NextChild(0))
        {
            switch (reader.IsMain() ? reader.LocalName : string.Empty)
            {
                case "fileVersion":
                    reader.Skip();
                    break;
                case "definedNames":
                    ReadNames(reader, workbook, partName, totals);
                    break;
                case "calcPr":
                    ReadCalc(reader, workbook, partName);
                    break;
                case "workbookPr":
                    workbook.Date1904 = ElementAttributes.IsTrue(reader.GetAttribute("date1904"));
                    Keep(reader, workbook, partName, totals);
                    break;
                case "extLst":
                    ReadExtensions(reader, workbook, partName, totals);
                    break;
                case "bookViews":
                    ReadViews(reader, workbook, partName, totals);
                    break;
                case "sheets":
                    using (var list = new ListShell(workbook.Unknown, totals, partName))
                    {
                        list.Read(reader, "sheet", sheet => sheet.Skip(), counts: false);
                    }

                    break;
                default:
                    Keep(reader, workbook, partName, totals);
                    break;
            }
        }
    }

    private static void Keep(XmlReader reader, Workbook workbook, string partName, ReadTotals totals, Func<XmlReader, int, bool>? leaveOut = null)
    {
        totals.AddItems(1, partName);
        var name = reader.LocalName;
        workbook.Unknown.Elements.Fill(new UnknownElement(name, XmlCapture.Element(reader, partName, leaveOut)));
    }

    /// <summary>A file says a sheet by its place, which is another one when the sheets change.</summary>
    private static void ReadViews(XmlReader reader, Workbook workbook, string partName, ReadTotals totals)
    {
        totals.AddItems(1, partName);
        var (name, xml) = (reader.LocalName, XmlCapture.Element(reader, partName));
        if (workbook.Windows.Count == 0)
        {
            var element = Fragment.Parse(xml, partName, totals.Limits);
            workbook.Windows = [.. element.Descendants(Fragment.Main + "workbookView").Select(view => new WindowSheets(SheetAt(Take(view, "activeTab")), Take(view, "firstSheet") is > 0 and var first ? SheetAt(first) : null))];
            xml = workbook.Windows.Count > 0 ? Fragment.TextOf(element, partName, totals.Limits) : xml;
        }

        workbook.Unknown.Elements.Fill(new UnknownElement(name, xml));

        static int Take(XElement view, string attribute)
        {
            var value = view.Attribute(attribute);
            value?.Remove();
            return int.TryParse(value?.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var place) ? place : 0;
        }

        SheetId? SheetAt(int place) => place < workbook.Sheets.Count ? workbook.Sheets[place].Id : null;
    }

    // The list is kept whole; only the version is read from it, the one attribute of its name.
    private static void ReadExtensions(XmlReader reader, Workbook workbook, string partName, ReadTotals totals) =>
        Keep(reader, workbook, partName, totals, (attribute, _) =>
        {
            if (attribute.LocalName == "setVersion" && attribute.Prefix.Length == 0)
            {
                // A version that cannot be read is taken for the one in which counting differs: then nothing is calculated that might be wrong.
                workbook.CompatibilityVersion = int.TryParse(attribute.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var version) ? version : 2;
            }

            return false;
        });

    private static void ReadCalc(XmlReader reader, Workbook workbook, string partName)
    {
        var attributes = new ElementAttributes(reader, partName);
        var mode = attributes.Take("calcMode");
        if (mode is not (null or "auto" or "manual"))
        {
            attributes.PutBack(new RawAttr(string.Empty, "calcMode", string.Empty, mode));
        }

        workbook.FillCalc(new CalcSettings(mode == "manual", attributes.TakeBool("fullCalcOnLoad"), attributes.Rest()));
        reader.Skip();
    }

    private static void ReadNames(XmlReader part, Workbook workbook, string partName, ReadTotals totals)
    {
        using var list = new ListShell(workbook.Unknown, totals, partName);
        var text = new TextBuffer(partName);
        list.Read(part, "definedName", reader =>
        {
            var attributes = new ElementAttributes(reader, partName);
            var name = EscapedText.Unescape(attributes.TakeRequired("name"));
            var place = attributes.TakeInt("localSheetId");
            if (place < 0 || place >= workbook.Sheets.Count)
            {
                throw XlsxFormatException.ForPart(partName);
            }

            var hidden = attributes.TakeBool("hidden");

            // xml:space says how the text is written, not what it is.
            attributes.Take("space", Names.Xml);
            workbook.Names.Fill(new DefinedName(name, place is { } own ? workbook.Sheets[own].Id : null, text.ReadFormula(reader).ToString(), hidden, attributes.Rest()));
        });
    }
}
