using System.Buffers.Binary;
using System.Globalization;
using System.IO.Compression;
using System.Text;
using Raffica.Sheets.Tests.Support;

namespace Raffica.SheetsApp.Tests.Documents;

/// <summary>Small files of every kind, made in code.</summary>
internal static class SampleFiles
{
    private const string WorkbookPart = "xl/workbook.xml";
    private const string SheetType = "application/vnd.openxmlformats-officedocument.spreadsheetml.";

    /// <summary>A workbook whose sheets have a number in each row of the first column.</summary>
    public static byte[] Workbook(params int[] rowsOfSheets) => rowsOfSheets.Aggregate(new XlsxBuilder(), (builder, rows) => builder.Sheet(Numbers(rows))).Build();

    /// <summary>A workbook whose sheets cannot be read behind these rows; a negative number is a sheet with so many rows that can.</summary>
    public static byte[] BrokenBehind(params int[] rowsOfSheets) => rowsOfSheets
        .Aggregate(new XlsxBuilder(), (builder, rows) => builder.Sheet(rows < 0 ? Numbers(-rows) : Numbers(rows) + $"<row r=\"{rows + 1}\"><c t=\"s\"><v>99</v></c></row>"))
        .Build();

    /// <summary>A sheet of cells in the given state in front of a chart sheet.</summary>
    public static byte[] WithChartSheet(string state) => new XlsxBuilder()
        .Sheet(Numbers(3))
        .Part(
            WorkbookPart,
            $"<workbook xmlns=\"{XlsxBuilder.Main}\" xmlns:r=\"{XlsxBuilder.Rel}\"><sheets><sheet name=\"a\" sheetId=\"1\" state=\"{state}\" r:id=\"rId1\"/><sheet name=\"b\" sheetId=\"2\" r:id=\"rId2\"/></sheets></workbook>",
            SheetType + "sheet.main+xml")
        .Part("xl/chartsheets/sheet1.xml", $"<chartsheet xmlns=\"{XlsxBuilder.Main}\"/>", SheetType + "chartsheet+xml", WorkbookPart, XlsxBuilder.Rel + "/chartsheet")
        .Build();

    /// <summary>A text file with a header, a number and a word in each line.</summary>
    public static byte[] Records(int count, char separator = ';') =>
        Encoding.UTF8.GetBytes($"id{separator}name\n" + string.Concat(Enumerable.Range(1, count).Select(i => string.Create(CultureInfo.InvariantCulture, $"{i}{separator}n{i}\n"))));

    /// <summary>A package of entries that are stored as they are.</summary>
    public static byte[] Zip(params (string Name, string Content)[] entries)
    {
        using var file = new MemoryStream();
        using (var zip = new ZipArchive(file, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (name, content) in entries)
            {
                using var entry = zip.CreateEntry(name, CompressionLevel.NoCompression).Open();
                entry.Write(Encoding.UTF8.GetBytes(content));
            }
        }

        return file.ToArray();
    }

    public static byte[] OpenDocument => Zip(("mimetype", "application/vnd.oasis.opendocument.spreadsheet"), ("content.xml", "<x/>"));

    public static byte[] BinaryWorkbook => Zip(("[Content_Types].xml", "<Types/>"), ("xl/workbook.bin", "x"));

    /// <summary>The directory of an encrypted workbook, as Excel writes it: its entries fill several sectors.</summary>
    public static byte[] Encrypted(int sectorShift = 9, int directoryAt = 2) => Ole(
        sectorShift, directoryAt, "Root Entry", "\u0006DataSpaces", "Version", "DataSpaceMap", "DataSpaceInfo", "StrongEncryptionDataSpace", "TransformInfo", "StrongEncryptionTransform", "\u0006Primary", "EncryptionInfo", "EncryptedPackage");

    public static byte[] OldWorkbook => Ole(9, 2, "Root Entry", "Workbook", "\u0005SummaryInformation");

    /// <summary>A compound file whose directory begins at a sector and uses every other one from there.</summary>
    public static byte[] Ole(int sectorShift, int directoryAt, params string[] entries)
    {
        const uint End = 0xFFFFFFFE;
        var size = 1 << sectorShift;
        var perSector = size / 128;
        var perTable = size / 4;
        var directory = entries.Chunk(perSector).Select((names, i) => (Sector: directoryAt + (2 * i), Names: names)).ToList();

        // The odd sectors in front hold the tables of the chain, and one more the places of the tables that the header has no room for.
        var tables = directory.SelectMany(d => new[] { d.Sector / perTable }).Distinct().Order().Select((index, i) => (Index: index, Sector: 1 + (2 * i))).ToList();
        var more = 1 + (2 * tables.Count);
        var file = new byte[(Math.Max(directory[^1].Sector, more) + 2) << sectorShift];
        byte[] signature = [0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1];
        signature.CopyTo(file, 0);
        BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(0x1E), (ushort)sectorShift);
        Put(0x30, (uint)directoryAt);
        Put(0x44, tables.Exists(t => t.Index >= 109) ? (uint)more : End);
        for (var i = 0; i < 109; i++)
        {
            Put(0x4C + (4 * i), 0xFFFFFFFF);
        }

        foreach (var (index, sector) in tables)
        {
            Put(index < 109 ? 0x4C + (4 * index) : At(more) + (4 * (index - 109)), (uint)sector);
        }

        for (var i = 0; i < directory.Count; i++)
        {
            var (sector, names) = directory[i];
            Put(At(tables.Single(t => t.Index == sector / perTable).Sector) + (sector % perTable * 4), i + 1 < directory.Count ? (uint)directory[i + 1].Sector : End);
            for (var n = 0; n < names.Length; n++)
            {
                var entry = At(sector) + (128 * n);
                Encoding.Unicode.GetBytes(names[n]).CopyTo(file, entry);
                BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(entry + 64), (ushort)((names[n].Length + 1) * 2));
            }
        }

        return file;

        int At(int sector) => (sector + 1) << sectorShift;

        void Put(int at, uint value) => BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(at), value);
    }

    private static string Numbers(int count) =>
        string.Concat(Enumerable.Range(1, count).Select(i => string.Create(CultureInfo.InvariantCulture, $"<row r=\"{i}\"><c r=\"A{i}\"><v>{i}</v></c></row>")));
}
