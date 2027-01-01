using System.Globalization;
using System.Xml;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Xlsx.Reading;

/// <summary>
/// Reads what the workbook part says besides its list of sheets (<see cref="PackageIndex"/> reads that one): date system, names, calculation. The rest stays as
/// unknown elements, the <c>sheets</c> element too, with two exceptions: <c>fileVersion</c> is dropped, because Sheets never writes it, and the active sheet is taken
/// out of <c>bookViews</c>, because the model holds it.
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
                    // Element 1 is the first view, whose active tab counts.
                    Keep(reader, workbook, partName, totals, (attribute, element) => element == 1 && attribute.LocalName == "activeTab" && attribute.Prefix.Length == 0);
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
