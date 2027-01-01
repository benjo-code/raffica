using Raffica.Sheets.Model;

namespace Raffica.Sheets.Xlsx.Writing;

/// <summary>Writes the list of sheets of the workbook part: the name, number, state and relationship of each, in the order of the workbook.</summary>
internal static class SheetListWriter
{
    /// <summary>The element of the list, and that of a sheet.</summary>
    public const string List = "sheets";

    public const string Item = "sheet";

    /// <param name="writer">Writes the workbook part.</param>
    /// <param name="sheets">The sheets.</param>
    /// <param name="shell">What the element of the list has besides them.</param>
    /// <param name="partName">For a failure.</param>
    /// <param name="limits">For reading the shell.</param>
    public static void Write(PartWriter writer, IReadOnlyList<SheetPart> sheets, UnknownElement? shell, string partName, XlsxLimits limits) =>
        ListWriter.Write(writer, List, shell, sheets, sheet => WriteSheet(writer, sheet), partName, limits, hasCount: false);

    /// <summary>What a file says of a sheet that is not visible, null for one that is.</summary>
    public static string? StateOf(SheetVisibility visibility) => visibility switch
    {
        SheetVisibility.Hidden => "hidden",
        SheetVisibility.VeryHidden => "veryHidden",
        _ => null,
    };

    private static void WriteSheet(PartWriter writer, SheetPart sheet)
    {
        writer.Start(Item);
        writer.Attribute("name", EscapedText.Escape(sheet.Name));
        writer.Attribute("sheetId", sheet.Number);
        writer.Attribute("state", StateOf(sheet.Visibility));
        writer.Xml.WriteAttributeString("r", "id", Names.Relationships, sheet.RelationshipId);
        writer.Others(sheet.OtherAttributes);
        writer.End();
    }
}
