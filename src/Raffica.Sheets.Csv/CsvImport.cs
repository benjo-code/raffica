using System.Text;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Csv;

/// <summary>What all values of a column are, or what the user made of it (<see cref="ColumnTypes"/>): then a value that does not fit is text.</summary>
public enum ColumnType : byte
{
    /// <summary>There is no value below the header.</summary>
    Empty,
    Text,
    Number,
    Date,
    Bool,
}

/// <summary>How the dates of a column are written.</summary>
public enum DateStyle : byte
{
    None,

    /// <summary><c>2026-03-14</c></summary>
    Iso,

    /// <summary><c>14.03.2026</c></summary>
    German,
}

/// <summary>The encodings that are read.</summary>
public enum CsvEncodingKind : byte
{
    Utf8,

    /// <summary>UTF-8 with a byte order mark.</summary>
    Utf8Bom,
    Windows1252,
}

/// <summary>How a file is written, found from its first bytes and never from the settings of the system.</summary>
/// <param name="BomLength">The bytes of the byte order mark in front of the text.</param>
/// <param name="Provisional">Whether only ASCII was seen so far, so that a later byte may still show another encoding.</param>
public sealed record CsvFormat(Encoding Encoding, char Separator, char Quote, char DecimalMark, CsvEncodingKind Kind, int BomLength, bool Provisional);

/// <summary>
/// How a file is read. <see cref="Separator"/> and <see cref="DecimalMark"/> are for what the user chose and for nothing else: the pair of a <see cref="CsvFormat"/>
/// that was detected must not be passed back, because it can be the same character twice (numbers in quotes), which is refused here.
/// </summary>
/// <param name="FirstRows">The rows of the first screen below the header.</param>
/// <param name="ChunkBytes">The bytes that are parsed in one piece, 0 for the default. The result does not depend on it.</param>
/// <param name="MaxRows">The most rows that are loaded, the header included.</param>
public sealed record CsvOptions(int FirstRows = 100, int ChunkBytes = 0, int MaxRows = CellRef.MaxRows)
{
    /// <summary>The separator of the file: a semicolon, a comma, a tab or a vertical bar. Null: it is detected.</summary>
    public char? Separator { get; init; }

    /// <summary>The decimal mark of the numbers: a point or a comma, and not a given <see cref="Separator"/>. Null: it is detected for the separator, which it can equal when the numbers are in quotes.</summary>
    public char? DecimalMark { get; init; }
}

/// <summary>The type of a column; <paramref name="Style"/> says how the dates of a date column are written.</summary>
public sealed record CsvColumn(ColumnType Type, DateStyle Style);

/// <summary>A file as a workbook of one sheet, whose first row is the first record.</summary>
/// <param name="Columns">One entry for each field of the longest record.</param>
/// <param name="Complete">Whether the file was read to its end. The types of a first screen that is not complete are those of its rows.</param>
/// <param name="RowsNotLoaded">The records behind <see cref="CsvOptions.MaxRows"/>, blank lines not counted.</param>
/// <param name="FellBackToWindows1252">Whether the file looked like UTF-8 at first and turned out not to be.</param>
public sealed record CsvImport(Workbook Workbook, CsvFormat Format, IReadOnlyList<CsvColumn> Columns, bool Complete, long RowsNotLoaded, bool FellBackToWindows1252)
{
    /// <summary>Whether a file that is UTF-8 by its first bytes has others that are not. They are shown as U+FFFD.</summary>
    public bool HasInvalidBytes { get; init; }

    /// <summary>The <see cref="CellStore.Revision"/> of the cells that <see cref="Columns"/> describes. After any other write to them the list may be wrong.</summary>
    internal long CellsRevision { get; init; }

    /// <summary>Whether a part of the file had to be parsed in one go because no safe place to cut it was found.</summary>
    internal bool IsSequential { get; init; }
}
