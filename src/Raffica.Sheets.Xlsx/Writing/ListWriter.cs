using Raffica.Sheets.Model;
using Raffica.Sheets.Xlsx.Reading;

namespace Raffica.Sheets.Xlsx.Writing;

/// <summary>Writes a list element: its shell when the file had one, the number of items where the schema has it, the items, and the other children of the shell.</summary>
internal static class ListWriter
{
    public static void Write<T>(PartWriter writer, string name, UnknownElement? shell, IReadOnlyCollection<T> items, Action<T> writeItem, string partName, XlsxLimits limits, bool hasCount = true)
    {
        if (shell is null)
        {
            if (items.Count > 0)
            {
                writer.Start(name);
                WriteItems();
                writer.End();
            }

            return;
        }

        using var reader = XmlExtensions.OpenFragment(shell.Xml, partName, limits);
        reader.MoveToContent();
        writer.Xml.WriteStartElement(reader.Prefix, reader.LocalName, reader.NamespaceURI);
        writer.Xml.WriteAttributes(reader, false);
        reader.MoveToElement();
        WriteItems();
        if (reader.Enter())
        {
            while (reader.NextChild(0))
            {
                writer.Xml.WriteNode(reader, false);
            }
        }

        writer.End();

        void WriteItems()
        {
            if (hasCount)
            {
                writer.Attribute("count", items.Count);
            }

            foreach (var item in items)
            {
                writeItem(item);
            }
        }
    }
}
