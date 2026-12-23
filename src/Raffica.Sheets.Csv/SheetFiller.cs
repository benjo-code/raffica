using System.Runtime.InteropServices;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Csv;

/// <summary>Makes a workbook of the pieces of a file. The columns are independent of each other, so they are filled in parallel.</summary>
internal sealed class SheetFiller(CsvFormat format, int maxRows, int maxCellBlocks, int threads)
{
    // More parts than threads, because columns are not equally much work.
    private const int PartsPerThread = 4;

    private const string DefaultCellFormat = "<xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\"/>";
    private const string DateCellFormat = "<xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\" applyNumberFormat=\"1\"/>";

    private readonly BlockBudget _blocks = new(maxCellBlocks);
    private readonly List<ColumnFiller> _columns = [];
    private int _rows;

    /// <summary>The records that found no row, without blank lines.</summary>
    public long RowsNotLoaded { get; private set; }

    public IReadOnlyList<CsvColumn> Columns => [.. _columns.Select(c => c.Column)];

    /// <summary>Adds the records of the next pieces of the file.</summary>
    public void Add(ArraySegment<CsvSegment> segments, CancellationToken token)
    {
        var parts = new List<(CsvSegment Segment, int FirstRow, int Rows)>();
        foreach (var segment in segments)
        {
            var rows = Math.Min(segment.Records, maxRows - _rows);
            RowsNotLoaded += RecordsWithFields(segment, rows);
            if (rows == 0)
            {
                continue;
            }

            parts.Add((segment, _rows, rows));
            _rows += rows;
            var starts = CollectionsMarshal.AsSpan(segment.RecordStarts);
            for (var i = 0; i < rows; i++)
            {
                while (_columns.Count < starts[i + 1] - starts[i])
                {
                    _columns.Add(new ColumnFiller(format, _blocks));
                }
            }
        }

        if (parts.Count == 0)
        {
            return;
        }

        var bands = threads == 1 ? 1 : Math.Min(_columns.Count, threads * PartsPerThread);
        CsvParallel.For(bands, i => AddBand(parts, (int)((long)_columns.Count * i / bands), (int)((long)_columns.Count * (i + 1) / bands), token), token);
    }

    /// <summary>The workbook with one sheet, clean, and loaded when the file was read to its end.</summary>
    public Workbook Finish(bool isComplete, CancellationToken token)
    {
        var workbook = new Workbook { IsTruncated = RowsNotLoaded > 0 };
        var styles = workbook.Styles;
        styles.FillFont("<font><sz val=\"11\"/><name val=\"Calibri\"/><family val=\"2\"/></font>");
        styles.FillFill("<fill><patternFill patternType=\"none\"/></fill>");
        styles.FillFill("<fill><patternFill patternType=\"gray125\"/></fill>");
        styles.FillBorder("<border><left/><right/><top/><bottom/><diagonal/></border>");
        styles.FillCellFormat(new CellFormat(0, 0, 0, 0, 0, DefaultCellFormat));

        var sheet = workbook.AddSheet("Sheet1");
        var dateStyles = new Dictionary<DateStyle, int>();
        var (poolIds, columnStyles) = (new int[_columns.Count][], new int[_columns.Count]);
        for (var col = 0; col < _columns.Count; col++)
        {
            token.ThrowIfCancellationRequested();
            poolIds[col] = _columns[col].AddTextsTo(workbook.Strings);
            if (_columns[col].Column is { Type: ColumnType.Date, Style: var dateStyle })
            {
                if (!dateStyles.TryGetValue(dateStyle, out var style))
                {
                    var code = styles.AddNumberFormat(dateStyle == DateStyle.Iso ? "yyyy-mm-dd" : "dd.mm.yyyy");
                    style = styles.AddCellFormat(new CellFormat(code, 0, 0, 0, 0, DateCellFormat));
                    dateStyles.Add(dateStyle, style);
                }

                columnStyles[col] = style;
                sheet.Columns.Add(new ColumnInfo(col, col, null, false, false, style, []));
            }
        }

        var blocks = new CellBlock?[_columns.Count][];
        CsvParallel.For(_columns.Count, col => blocks[col] = _columns[col].Finish(poolIds[col], columnStyles[col]), token);
        for (var col = 0; col < blocks.Length; col++)
        {
            sheet.Cells.FillColumn(col, blocks[col]);
        }

        sheet.IsLoaded = isComplete;
        workbook.MarkClean();
        return workbook;
    }

    /// <summary>The number of records from <paramref name="first"/> on that are no blank line.</summary>
    private static int RecordsWithFields(CsvSegment segment, int first)
    {
        var starts = CollectionsMarshal.AsSpan(segment.RecordStarts);
        var count = 0;
        for (var i = first; i < segment.Records; i++)
        {
            count += starts[i + 1] - starts[i] > 1 || segment.Fields.Items[starts[i]] is not { Length: 0, Forms: CsvFieldForms.Plain } ? 1 : 0;
        }

        return count;
    }

    /// <summary>Fills the columns from <paramref name="first"/> up to <paramref name="end"/>. Goes along the records, so a few wide ones among many cost no more than their fields.</summary>
    private void AddBand(List<(CsvSegment Segment, int FirstRow, int Rows)> parts, int first, int end, CancellationToken token)
    {
        var columns = CollectionsMarshal.AsSpan(_columns);
        var buffer = new char[256];
        foreach (var (segment, firstRow, rows) in parts)
        {
            token.ThrowIfCancellationRequested();
            var data = segment.Data;
            var fields = segment.Fields.Items;
            var starts = CollectionsMarshal.AsSpan(segment.RecordStarts);
            for (var i = 0; i < rows; i++)
            {
                var start = starts[i];
                var stop = Math.Min(starts[i + 1], start + end);
                for (var at = start + first; at < stop; at++)
                {
                    if (fields[at].Length > 0)
                    {
                        columns[at - start].Write(firstRow + i, data, fields[at], ref buffer);
                    }
                }
            }
        }
    }
}
