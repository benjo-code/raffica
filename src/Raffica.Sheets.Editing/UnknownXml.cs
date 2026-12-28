using System.Xml;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Editing;

/// <summary>What an edit has to do with the elements of a sheet that the model only keeps.</summary>
internal static class UnknownXml
{
    private const string Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    /// <summary>A reader on an element. It throws <see cref="XmlException"/> for what is no XML.</summary>
    public static XmlReader Open(UnknownElement element)
    {
        var reader = XmlReader.Create(new StringReader(element.Xml), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
        reader.MoveToContent();
        return reader;
    }

    /// <summary>The names that a file has for the lists of a sheet that hold something.</summary>
    public static List<string> FilledLists(Worksheet sheet)
    {
        (string Name, int Count)[] lists =
        [
            ("cols", sheet.Columns.Count), ("mergeCells", sheet.Merges.Count), ("dataValidations", sheet.Validations.Count), ("hyperlinks", sheet.Hyperlinks.Count),
        ];
        return [.. from list in lists where list.Count > 0 select list.Name];
    }

    /// <summary>
    /// Takes away what the sheet keeps of the elements of lists that an edit has emptied. Excel refuses such an element without an item, so that a save would take it out,
    /// and an undo would not bring it back.
    /// </summary>
    /// <param name="sheet">The sheet.</param>
    /// <param name="filled">The lists that held something before the edit.</param>
    public static void RemoveEmptied(Worksheet sheet, List<string> filled)
    {
        var emptied = filled.Except(FilledLists(sheet)).ToHashSet(StringComparer.Ordinal);
        if (!sheet.Unknown.Elements.Any(element => emptied.Contains(element.LocalName)))
        {
            return;
        }

        // The first of a name belongs to the list.
        sheet.Unknown.Elements.Replace([.. sheet.Unknown.Elements.Where(element => !(emptied.Contains(element.LocalName) && IsMain(element) && emptied.Remove(element.LocalName)))]);
    }

    private static bool IsMain(UnknownElement element)
    {
        try
        {
            using var reader = Open(element);
            return reader.NamespaceURI == Main;
        }
        catch (XmlException)
        {
            return false;
        }
    }
}
