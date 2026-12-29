using Raffica.Sheets.Model;

namespace Raffica.Sheets.Csv;

/// <summary>What a change of a column's type did.</summary>
/// <param name="Import">The import with the new list of columns. It takes the place of the one that was given, whose list no longer describes the cells; <see cref="ColumnTypes.Set(CsvImport, int, ColumnType, CancellationToken)"/> refuses that one from now on.</param>
/// <param name="Converted">The values below the header that have the type now.</param>
/// <param name="LeftAsText">The values below the header that would not print back in the type, so they are text.</param>
public sealed record CsvRetype(CsvImport Import, int Converted, int LeftAsText);

/// <summary>Changes the type of a column after the import, without a loss: every value goes through the characters it was read from.</summary>
public static class ColumnTypes
{
    /// <summary>
    /// Makes the values of a column text, numbers, dates or logical values. A value that would not print back as it is written stays text and is counted; the
    /// column has the type nevertheless. Dates take the style that fits more values, ISO on a draw. The header is never converted.
    /// The workbook of the import is changed as one step. It stays clean, unless an XLSX file was made of it, which a save has to know about. An earlier
    /// <see cref="CellSnapshot"/> does not change, and no style is added.
    /// It has to be called by the thread that uses the workbook.
    /// </summary>
    /// <param name="import">An import that was read to its end; the cells of a first screen are not all there are.</param>
    /// <param name="column">A zero-based index of <see cref="CsvImport.Columns"/>.</param>
    /// <param name="type">Any type but <see cref="ColumnType.Empty"/>.</param>
    /// <param name="token">Cancels the change: it throws <see cref="OperationCanceledException"/> and no cell has changed.</param>
    /// <exception cref="ArgumentOutOfRangeException">The import has no such column, or the type cannot be asked for.</exception>
    /// <exception cref="InvalidOperationException">The import is not complete, or a cell was changed since it was made, by an edit or by another change of a type, so that its columns no longer say what the cells are.</exception>
    public static CsvRetype Set(CsvImport import, int column, ColumnType type, CancellationToken token = default) =>
        Set(import, column, type, null, token);

    /// <summary>The same; <paramref name="beforeBlock"/> is called with the index of each block of 1,024 rows before it is converted.</summary>
    internal static CsvRetype Set(CsvImport import, int column, ColumnType type, Action<int>? beforeBlock, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(import);
        ArgumentOutOfRangeException.ThrowIfNegative(column);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(column, import.Columns.Count);
        if (type is not (ColumnType.Text or ColumnType.Number or ColumnType.Date or ColumnType.Bool))
        {
            throw new ArgumentOutOfRangeException(nameof(type), "A column cannot be given this type.");
        }

        if (!import.Complete)
        {
            throw new InvalidOperationException("The file was not read to its end.");
        }

        var sheet = import.Workbook.Sheets[0];
        if (sheet.Cells.Revision != import.CellsRevision)
        {
            throw new InvalidOperationException("The cells were changed since this import was made.");
        }

        var values = new ColumnValues(import, column);
        var asked = new CsvColumn(type, type == ColumnType.Date ? values.CommonDateStyle(token) : DateStyle.None);
        var (blocks, converted, leftAsText) = values.ConvertTo(asked, beforeBlock, token);
        token.ThrowIfCancellationRequested();

        if (Array.Exists(blocks, block => block is not null))
        {
            sheet.Cells.ReplaceColumn(column, blocks);
        }

        SetColumnStyle(sheet, column, SheetFiller.StyleOf(asked));
        if (import.Workbook.HasFile)
        {
            ((IChangeOwner)sheet).RaiseChanged();
        }

        CsvColumn[] columns = [.. import.Columns];
        columns[column] = asked;
        return new CsvRetype(import with { Columns = columns, CellsRevision = sheet.Cells.Revision }, converted, leftAsText);
    }

    /// <summary>Gives a column its style without a mark that the sheet is changed, and drops its entry when nothing else is in it.</summary>
    private static void SetColumnStyle(Worksheet sheet, int column, int style)
    {
        var plain = new ColumnInfo(column, column, SheetFiller.UsualWidth, false, false, 0, []);
        var info = (sheet.Columns.FirstOrDefault(c => c.Min == column) ?? plain) with { Style = style };
        var others = sheet.Columns.Where(c => c.Min != column);
        sheet.Columns.Refill([.. (info == plain ? others : others.Append(info)).OrderBy(c => c.Min)]);
    }

    /// <summary>The values of one column of an import, read as the characters they are in the file.</summary>
    private sealed class ColumnValues(CsvImport import, int column)
    {
        private readonly CellStore _cells = import.Workbook.Sheets[0].Cells;
        private readonly StringPool _strings = import.Workbook.Strings;
        private readonly CsvColumn _type = import.Columns[column];
        private readonly char _decimalMark = import.Format.DecimalMark;

        private int BlockCount => (_cells.RowCount + CellBlock.Mask) >> CellBlock.Shift;

        public DateStyle CommonDateStyle(CancellationToken token)
        {
            var (iso, german) = (new CsvColumn(ColumnType.Date, DateStyle.Iso), new CsvColumn(ColumnType.Date, DateStyle.German));
            var lead = 0;
            for (var i = 0; i < BlockCount; i++)
            {
                token.ThrowIfCancellationRequested();
                if (BlockAt(i) is not { } block)
                {
                    continue;
                }

                for (var index = FirstValue(i); index < CellBlock.Rows; index++)
                {
                    if (block.Kinds[index] != (byte)CellKind.Empty)
                    {
                        var text = TextOf(block, index);
                        lead += ColumnTyper.TryParse(text, iso, _decimalMark, out _) ? -1 : ColumnTyper.TryParse(text, german, _decimalMark, out _) ? 1 : 0;
                    }
                }
            }

            return lead > 0 ? DateStyle.German : DateStyle.Iso;
        }

        /// <summary>
        /// The blocks of the column with its values in another type. The present ones are only read, because a snapshot may share them. A cancelled change can
        /// leave texts in the pool that no cell has; they are found there by the next one.
        /// </summary>
        public (CellBlock?[] Blocks, int Converted, int LeftAsText) ConvertTo(CsvColumn asked, Action<int>? beforeBlock, CancellationToken token)
        {
            var blocks = new CellBlock?[BlockCount];
            var style = SheetFiller.StyleOf(asked);
            var (converted, leftAsText) = (0, 0);
            for (var i = 0; i < blocks.Length; i++)
            {
                beforeBlock?.Invoke(i);
                token.ThrowIfCancellationRequested();
                if (BlockAt(i) is not { } old)
                {
                    continue;
                }

                var block = blocks[i] = old.Clone(0);
                for (var index = FirstValue(i); index < CellBlock.Rows; index++)
                {
                    if (old.Kinds[index] == (byte)CellKind.Empty)
                    {
                        continue;
                    }

                    var text = TextOf(old, index);
                    var isValue = ColumnTyper.TryParse(text, asked, _decimalMark, out var value);
                    if (isValue)
                    {
                        block.Kinds[index] = (byte)ColumnTyper.KindOf(asked);
                        (block.Numbers ??= new double[CellBlock.Rows])[index] = value;
                    }
                    else if (old.Kinds[index] != (byte)CellKind.Text)
                    {
                        block.Kinds[index] = (byte)CellKind.Text;
                        (block.Codes ??= new int[CellBlock.Rows])[index] = _strings.Intern(text);
                    }

                    if (isValue ? style != 0 : block.Styles is not null)
                    {
                        (block.Styles ??= new int[CellBlock.Rows])[index] = isValue ? style : 0;
                    }

                    var isAsked = isValue || asked.Type == ColumnType.Text;
                    converted += isAsked ? 1 : 0;
                    leftAsText += isAsked ? 0 : 1;
                }

                DropUnused(block);
            }

            return (blocks, converted, leftAsText);
        }

        /// <summary>The place of the first value in a block; the first cell of all is the header.</summary>
        private static int FirstValue(int block) => block == 0 ? 1 : 0;

        /// <summary>Lets go of the arrays that say nothing any more: a million numbers take 8 MB.</summary>
        private static void DropUnused(CellBlock block)
        {
            var kinds = block.Kinds.AsSpan();
            block.Numbers = kinds.ContainsAny((byte)CellKind.Number, (byte)CellKind.Bool) ? block.Numbers : null;
            block.Codes = kinds.ContainsAny((byte)CellKind.Text, (byte)CellKind.Error) ? block.Codes : null;
            block.Styles = block.Styles.AsSpan().ContainsAnyExcept(0) ? block.Styles : null;
        }

        private CellBlock? BlockAt(int index) => _cells.BlockAt(index << CellBlock.Shift, column);

        /// <summary>The characters of a value. Those of a text are not copied, as a column may have a million of them.</summary>
        private ReadOnlySpan<char> TextOf(CellBlock block, int index) => block.Kinds[index] == (byte)CellKind.Text
            ? _strings.SpanOf(block.Codes![index])
            : ColumnTyper.Show(_type, block.Numbers![index], _decimalMark);
    }
}
