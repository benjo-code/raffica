using System.IO.Packaging;
using System.Xml;

namespace SheetsBench;

/// <summary>
/// The floor the span reader is judged against: the same file held in memory and opened through the same package layer, with every part of the workbook the reader reads
/// (workbook, styles, worksheets, shared strings) run through a bare <c>XmlReader.Read()</c> loop with the reader's settings and nothing done with the nodes.
/// </summary>
internal static class RawPass
{
    private const string Main = "application/vnd.openxmlformats-officedocument.spreadsheetml.";

    /// <summary>Gives the number of nodes, so that the loop has a result.</summary>
    public static long Read(string file)
    {
        var settings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            IgnoreComments = true,
            IgnoreProcessingInstructions = true,
            NameTable = new NameTable(),
            CloseInput = true,
        };
        using var package = Package.Open(new MemoryStream(File.ReadAllBytes(file), writable: false), FileMode.Open, FileAccess.Read);
        var nodes = 0L;
        foreach (var part in package.GetParts())
        {
            if (part.ContentType is Main + "sheet.main+xml" or Main + "styles+xml" or Main + "worksheet+xml" or Main + "sharedStrings+xml")
            {
                using var reader = XmlReader.Create(part.GetStream(FileMode.Open, FileAccess.Read), settings);
                while (reader.Read())
                {
                    nodes++;
                }
            }
        }

        return nodes;
    }
}
