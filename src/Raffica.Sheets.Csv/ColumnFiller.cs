using System.Runtime.InteropServices;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Csv;

/// <summary>Counts the blocks of cells of all columns: one cell in a block of its own takes 9 KB, so a small file could fill the memory.</summary>
internal sealed class BlockBudget(int max)
{
    private int _used;

    public void Take()
    {
        if (Interlocked.Increment(ref _used) > max)
        {
            throw new CsvFormatException(CsvProblem.TooManyCells);
        }
    }
}

/// <summary>
/// The cells of one column, filled from top to bottom by one thread at a time. The first value decides the type; the first one that does not fit makes the
/// column text, and the values before it get back the characters they were read from, which the rule of <see cref="ColumnTyper"/> allows.
/// </summary>
internal sealed class ColumnFiller(CsvFormat format, BlockBudget budget)
{
    private const int MaxBlocks = CellRef.MaxRows >> CellBlock.Shift;

    /// <summary>The most characters of a cell.</summary>
    private const int MaxText = 32_767;

    private readonly byte _decimalMark = (byte)format.DecimalMark;
    private readonly byte _quote = (byte)format.Quote;

    // Texts have an id of the column until the end, because only one thread may add to the pool of the workbook.
    private readonly List<string> _texts = [];
    private readonly Dictionary<string, int> _textIds = new(StringComparer.Ordinal);
    private CellBlock?[] _blocks = [];

    public CsvColumn Column { get; private set; } = ColumnTyper.Empty;

    /// <summary>Writes a field that is not empty; <paramref name="buffer"/> is for its characters.</summary>
    public void Write(int row, ReadOnlySpan<byte> data, CsvField field, ref char[] buffer)
    {
        // The header has no type and no say in it.
        if (row > 0 && Column.Type != ColumnType.Text)
        {
            if (field.IsVerbatim && TryValue(data.Slice(field.Start, field.Length), out var value))
            {
                var typed = BlockOf(row);
                (typed.Numbers ??= new double[CellBlock.Rows])[row & CellBlock.Mask] = value;
                typed.Kinds[row & CellBlock.Mask] = (byte)KindOf(Column);
                return;
            }

            MakeText();
        }

        // Three bytes make at least one character, a doubled quote one too. So a huge field is refused before it is decoded.
        var text = field.Length > (3 * MaxText) + 2 ? throw new CsvFormatException(CsvProblem.CellTooLong) : CsvRecordParser.Decode(data, field, format.Encoding, _quote, ref buffer);
        if (text.Length > MaxText)
        {
            throw new CsvFormatException(CsvProblem.CellTooLong);
        }

        if (!text.IsEmpty)
        {
            SetText(BlockOf(row), row & CellBlock.Mask, IdOf(text));
        }
    }

    /// <summary>Adds the texts to the pool of the workbook, for one column after the other. A text of two columns is there twice, which costs less than looking for it among millions.</summary>
    public int[] AddTextsTo(StringPool pool)
    {
        _textIds.Clear();
        _textIds.TrimExcess();
        var ids = new int[_texts.Count];
        for (var i = 0; i < ids.Length; i++)
        {
            ids[i] = pool.AddPlain(_texts[i]);
        }

        return ids;
    }

    /// <summary>The finished blocks: texts by their ids in the pool, every value of a date column with its style.</summary>
    public CellBlock?[] Finish(int[] poolIds, int style)
    {
        foreach (var block in _blocks)
        {
            for (var i = 0; block is not null && i < CellBlock.Rows; i++)
            {
                if (block.Kinds[i] == (byte)CellKind.Text)
                {
                    block.Codes![i] = poolIds[block.Codes[i]];
                }
                else if (style != 0 && block.Kinds[i] != 0)
                {
                    (block.Styles ??= new int[CellBlock.Rows])[i] = style;
                }
            }
        }

        return _blocks;
    }

    private static CellKind KindOf(CsvColumn column) => column.Type == ColumnType.Bool ? CellKind.Bool : CellKind.Number;

    private static void SetText(CellBlock block, int index, int id)
    {
        (block.Codes ??= new int[CellBlock.Rows])[index] = id;
        block.Kinds[index] = (byte)CellKind.Text;
    }

    private bool TryValue(ReadOnlySpan<byte> text, out double value)
    {
        if (Column.Type != ColumnType.Empty)
        {
            return ColumnTyper.TryParse(text, Column, _decimalMark, out value);
        }

        Column = ColumnTyper.Detect(text, _decimalMark, out value);
        return Column.Type != ColumnType.Text;
    }

    private void MakeText()
    {
        foreach (var block in _blocks)
        {
            if (block?.Numbers is not { } numbers)
            {
                continue;
            }

            for (var i = 0; i < CellBlock.Rows; i++)
            {
                if ((CellKind)block.Kinds[i] is CellKind.Number or CellKind.Bool)
                {
                    SetText(block, i, IdOf(ColumnTyper.Show(Column, numbers[i], format.DecimalMark)));
                }
            }

            block.Numbers = null;
        }

        Column = ColumnTyper.Text;
    }

    private int IdOf(ReadOnlySpan<char> text)
    {
        ref var id = ref CollectionsMarshal.GetValueRefOrAddDefault(_textIds.GetAlternateLookup<ReadOnlySpan<char>>(), text, out var isKnown);
        if (!isKnown)
        {
            id = _texts.Count;
            _texts.Add(text.ToString());
        }

        return id;
    }

    private CellBlock BlockOf(int row)
    {
        var index = row >> CellBlock.Shift;
        if (index >= _blocks.Length)
        {
            Array.Resize(ref _blocks, Math.Max(index + 1, Math.Min(_blocks.Length * 2, MaxBlocks)));
        }

        if (_blocks[index] is not { } block)
        {
            budget.Take();
            _blocks[index] = block = new CellBlock(0);
        }

        return block;
    }
}
