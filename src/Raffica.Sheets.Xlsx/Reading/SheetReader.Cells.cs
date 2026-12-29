using System.Globalization;
using System.Runtime.InteropServices;
using System.Xml;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Xlsx.Reading;

// Rows and cells. This is the loop a large file spends its time in: it takes every attribute once, makes no string for a value and writes a cell in one call.
internal sealed partial class SheetReader
{
    private enum CellType
    {
        Number,
        Shared,
        Text,
        Inline,
        Bool,
        Error,
        Date,
        Unknown,
    }

    private static readonly RowInfo s_emptyRow = new(null, false, false, null, 0, false, []);

    private readonly char[] _short = new char[64];
    private readonly object _main, _row, _c, _r, _s, _t, _v, _f, _is, _spans, _cm, _vm, _ph, _si, _ref;

    // The groups of shared formulas by their number in the file.
    private readonly Dictionary<int, int> _shared = [];
    private readonly List<RawAttr> _rowAttributes = [];
    private readonly List<RawAttr> _lastRowAttributes = [];
    private RowInfo? _lastRowInfo;
    private CellExtra? _lastExtra;
    private bool _hasRoot;
    private int _rowsDepth;
    private int _rowIndex = -1;
    private int _maxRow = -1;
    private bool _isRowPending;
    private bool _isOutOfOrder;
    private int _blocks;
    private bool[]? _styledColumns;

    // The cell formats of the file; without any there is still the default one.
    private readonly int _formats;

    /// <summary>Goes to the next row and takes its number and attributes. False when there is none; the reader then stands behind the rows.</summary>
    private bool NextRow(XmlReader reader)
    {
        while (reader.NextChild(_rowsDepth))
        {
            if ((object)reader.LocalName != _row || (object)reader.NamespaceURI != _main)
            {
                reader.Skip();
                continue;
            }

            var row = _rowIndex + 1;
            _rowAttributes.Clear();
            for (var more = reader.MoveToFirstAttribute(); more; more = reader.MoveToNextAttribute())
            {
                object name = reader.LocalName;
                if (reader.Prefix.Length == 0 && name == _r)
                {
                    row = ParseRow(reader.Value);
                }
                else if ((reader.Prefix.Length > 0 || name != _spans) && !ElementAttributes.IsDeclaration(reader))
                {
                    _rowAttributes.Add(ElementAttributes.Raw(reader));
                    NamedPrefixes.AddTo(_rowAttributes, reader);
                }
            }

            reader.MoveToElement();
            if (row >= CellRef.MaxRows)
            {
                throw new XlsxLimitException(XlsxLimitKind.Row, _partName);
            }

            _rowIndex = row;
            _isOutOfOrder = row <= _maxRow;
            _maxRow = Math.Max(_maxRow, row);
            return true;
        }

        return false;
    }

    // Many rows of a file are alike, and an immutable record can stand for all of them.
    private RowInfo RowInfoOf(List<RawAttr> attributes)
    {
        if (_lastRowInfo is null || !CollectionsMarshal.AsSpan(attributes).SequenceEqual(CollectionsMarshal.AsSpan(_lastRowAttributes)))
        {
            _lastRowAttributes.Clear();
            _lastRowAttributes.AddRange(attributes);
            _lastRowInfo = ParseRowInfo(new ElementAttributes(attributes, _partName));
        }

        return _lastRowInfo;
    }

    private RowInfo ParseRowInfo(ElementAttributes attributes)
    {
        // Without customFormat the style says nothing about the cells of the row; it is kept as it is.
        var style = attributes.TakeBool("customFormat") ? attributes.TakeInt("s") ?? 0 : (int?)null;
        if (style < 0 || style >= _formats)
        {
            // Excel refuses a cell or column with such a style but opens the row and gives it the default one, which hides the style of a column (probed 2026-12-23).
            style = 0;
        }

        return new RowInfo(
            attributes.TakeDouble("ht"),
            attributes.TakeBool("customHeight"),
            attributes.TakeBool("hidden"),
            style,
            attributes.TakeInt("outlineLevel") ?? 0,
            attributes.TakeBool("collapsed"),
            attributes.Rest());
    }

    /// <summary>Reads the row the reader stands on, which is then behind the reader.</summary>
    private void ReadRow(XmlReader reader)
    {
        RowInfo? info = null;
        if (_rowAttributes.Count > 0)
        {
            _totals.AddCell(_partName);
            info = RowInfoOf(_rowAttributes);
            info = info.IsDefault ? null : info;
        }

        if (info is not null || _isOutOfOrder)
        {
            // The row may have been there before, and the last one counts.
            _sheet.FillRow(_rowIndex, info);
        }

        var depth = reader.Depth;
        if (!reader.Enter())
        {
            return;
        }

        var col = -1;
        while (reader.NextChild(depth))
        {
            if ((object)reader.LocalName == _c && (object)reader.NamespaceURI == _main)
            {
                ReadCell(reader, ref col);
            }
            else
            {
                _outer.Copy(reader);
            }
        }

        if (_outer.Take() is { } children)
        {
            _totals.AddCell(_partName);
            _sheet.FillRow(_rowIndex, (info ?? s_emptyRow) with { ChildXml = children });
        }
    }

    private void ReadCell(XmlReader reader, ref int lastCol)
    {
        _totals.AddCell(_partName);
        var (row, col, style) = (_rowIndex, lastCol + 1, 0);
        var type = CellType.Number;
        string? rawType = null, cellMetadata = null, valueMetadata = null;
        var phonetic = false;
        for (var more = reader.MoveToFirstAttribute(); more; more = reader.MoveToNextAttribute())
        {
            if (reader.Prefix.Length > 0)
            {
                continue;
            }

            object name = reader.LocalName;
            if (name == _r)
            {
                ParseReference(AttributeValue(reader), out row, out col);
            }
            else if (name == _t)
            {
                var value = AttributeValue(reader);
                type = TypeOf(value);
                rawType = type is CellType.Shared or CellType.Text ? null : value.ToString();
            }
            else if (name == _s)
            {
                style = ParseStyle(AttributeValue(reader));
            }
            else if (name == _cm)
            {
                cellMetadata = reader.Value;
            }
            else if (name == _vm)
            {
                valueMetadata = reader.Value;
            }
            else if (name == _ph)
            {
                phonetic = ElementAttributes.IsTrue(reader.Value);
            }
        }

        reader.MoveToElement();
        if (col >= CellRef.MaxColumns)
        {
            throw new XlsxLimitException(XlsxLimitKind.Column, _partName);
        }

        _isOutOfOrder |= col <= lastCol || row != _rowIndex;
        lastCol = col;
        _maxRow = Math.Max(_maxRow, row);
        CheckStyle(style);

        var (kind, number, code, formula) = (CellKind.Empty, 0d, 0, -1);
        string? rawValue = null;
        var hasChildren = false;
        var depth = reader.Depth;
        if (reader.Enter())
        {
            while (reader.NextChild(depth))
            {
                var name = (object)reader.NamespaceURI == _main ? (object)reader.LocalName : null;
                if (name == _v)
                {
                    (kind, number, code, rawValue) = ReadValue(reader, type);
                }
                else if (name == _f)
                {
                    formula = ReadFormula(reader, new CellRef(row, col));
                }
                else if (name == _is && type == CellType.Inline)
                {
                    (kind, number, code, rawValue) = (CellKind.Text, 0, _items.ReadInline(reader), null);
                }
                else
                {
                    hasChildren = true;
                    _inner.Copy(reader);
                }
            }
        }

        if (kind == CellKind.Empty && style == 0 && formula < 0 && HasStyleAround(row, col))
        {
            // Without the cell the style of its row or column would show.
            style = CellBlock.BlankStyle;
        }

        if (kind != CellKind.Empty || style != 0 || formula >= 0 || _isOutOfOrder)
        {
            _sheet.Cells.Fill(row, col, kind, number, code, style, formula);
            CountBlocks();
        }

        var children = hasChildren ? _inner.Take() : null;
        if (cellMetadata is not null || valueMetadata is not null || phonetic || rawValue is not null || children is not null)
        {
            var extra = new CellExtra(cellMetadata, valueMetadata, phonetic, rawValue is null ? null : rawType ?? "n", rawValue, children);
            _lastExtra = extra == _lastExtra ? _lastExtra : extra;
            _sheet.FillExtra(new CellRef(row, col), _lastExtra);
        }
        else if (_isOutOfOrder)
        {
            // The cell may have been there before, and the last one counts.
            _sheet.FillExtra(new CellRef(row, col), null);
        }
    }

    /// <summary>Whether a cell that is not there would show a style: that of its row, the default one included, or else that of its column.</summary>
    private bool HasStyleAround(int row, int col)
    {
        if (_sheet.RowInfos.TryGetValue(row, out var info) && info.Style is { } style)
        {
            return style != 0;
        }

        if (_styledColumns is null)
        {
            _styledColumns = new bool[CellRef.MaxColumns];
            foreach (var column in _sheet.Columns)
            {
                _styledColumns.AsSpan(column.Min, column.Max - column.Min + 1).Fill(column.Style != 0);
            }
        }

        return _styledColumns[col];
    }

    /// <summary>Excel refuses a file whose cell or column refers to a format that is not there.</summary>
    private void CheckStyle(int style)
    {
        if ((uint)style >= (uint)_formats)
        {
            throw XlsxFormatException.ForPart(_partName);
        }
    }

    private void CountBlocks()
    {
        var blocks = _sheet.Cells.BlockCount;
        if (blocks != _blocks)
        {
            _totals.AddBlocks(blocks - _blocks, _partName);
            _blocks = blocks;
        }
    }

    /// <summary>Reads a <c>v</c>. A value the model has no form for is a text, or the number of a date, and comes back as it is besides.</summary>
    private (CellKind Kind, double Number, int Code, string? Raw) ReadValue(XmlReader reader, CellType type)
    {
        var text = _text.ReadElement(reader, CellLimits.RawText, XlsxLimitKind.CellText);
        if (type == CellType.Text)
        {
            text = text[..EscapedText.Unescape(text)];
            CellLimits.CheckText(text.Length, _partName);
            return (CellKind.Text, 0, _workbook.Strings.Intern(text), null);
        }

        // Also where white space is preserved.
        text = TextBuffer.WithoutOuterSpace(text);
        if (text.IsEmpty)
        {
            return default;
        }

        switch (type)
        {
            case CellType.Shared:
                var id = TryParseDigits(text, out var index) || long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out index) ? _strings.IdOf(index) : -1;
                return id >= 0 ? (CellKind.Text, 0, id, null) : throw XlsxFormatException.ForPart(_partName);
            case CellType.Number when TryParseNumber(text, out var number):
                return (CellKind.Number, number, 0, null);
            case CellType.Bool when text is "0" or "1" or "true" or "false":
                return (CellKind.Bool, text is "1" or "true" ? 1 : 0, 0, null);
            case CellType.Error when ErrorOf(text) is var error and not CellError.None:
                return (CellKind.Error, 0, (int)error, null);
            case CellType.Date when IsoDate.TryParse(text, _workbook.Date1904, out var serial):
                return (CellKind.Number, serial, 0, text.ToString());
            default:
                CellLimits.CheckText(text.Length, _partName);
                return (CellKind.Text, 0, _workbook.Strings.Intern(text), text.ToString());
        }
    }

    /// <summary>Reads an <c>f</c> and gives the id of its formula, -1 for none: an empty one, or a follower of a group whose first cell is missing.</summary>
    private int ReadFormula(XmlReader reader, CellRef at)
    {
        var kind = FormulaKind.Normal;
        CellRange? range = null;
        var group = -1;
        List<RawAttr>? others = null;
        for (var more = reader.MoveToFirstAttribute(); more; more = reader.MoveToNextAttribute())
        {
            object name = reader.LocalName;
            var isPlain = reader.Prefix.Length == 0;
            if (isPlain && name == _t)
            {
                kind = FormulaKindOf(reader.Value);
            }
            else if (isPlain && name == _si)
            {
                group = ElementAttributes.Int(reader.Value, _partName);
            }
            else if (isPlain && name == _ref)
            {
                range = RangeText.TryParse(reader.Value, out var parsed) ? parsed : throw XlsxFormatException.ForPart(_partName);
            }
            else if (reader.Prefix != "xml" && !ElementAttributes.IsDeclaration(reader))
            {
                // xml:space says how the text is written, not what it is.
                (others ??= []).Add(ElementAttributes.Raw(reader));
                NamedPrefixes.AddTo(others, reader);
            }
        }

        reader.MoveToElement();
        var text = _text.ReadFormula(reader);
        if (kind == FormulaKind.Shared)
        {
            var isKnown = _shared.TryGetValue(group, out var first);
            if (text.IsEmpty)
            {
                // A cell in front of the one with the text gets no formula.
                _sheet.HasLostFormulas |= !isKnown;
                return isKnown ? first : -1;
            }

            // Some programs write the text into every cell of a group; only one with a range starts a group anew.
            if (group < 0 || (isKnown && range is null))
            {
                kind = FormulaKind.Normal;
            }
        }
        else if (text.IsEmpty && kind != FormulaKind.DataTable)
        {
            _sheet.HasLostFormulas = true;
            return -1;
        }

        var id = _sheet.Formulas.Add(kind, text.ToString(), at, kind == FormulaKind.Normal ? null : range, others is null ? [] : others.ToArray());
        if (kind == FormulaKind.Shared)
        {
            _shared[group] = id;
        }

        return id;
    }

    private FormulaKind FormulaKindOf(string type) => type switch
    {
        "normal" => FormulaKind.Normal,
        "shared" => FormulaKind.Shared,
        "array" => FormulaKind.Array,
        "dataTable" => FormulaKind.DataTable,
        _ => throw XlsxFormatException.ForPart(_partName),
    };

    private static CellType TypeOf(ReadOnlySpan<char> type) => type switch
    {
        "s" => CellType.Shared,
        "n" => CellType.Number,
        "str" => CellType.Text,
        "inlineStr" => CellType.Inline,
        "b" => CellType.Bool,
        "e" => CellType.Error,
        "d" => CellType.Date,
        _ => CellType.Unknown,
    };

    private static CellError ErrorOf(ReadOnlySpan<char> text) => text switch
    {
        "#NULL!" => CellError.Null,
        "#DIV/0!" => CellError.Div0,
        "#VALUE!" => CellError.Value,
        "#REF!" => CellError.Ref,
        "#NAME?" => CellError.Name,
        "#NUM!" => CellError.Num,
        "#N/A" => CellError.NA,
        "#SPILL!" => CellError.Spill,
        "#CALC!" => CellError.Calc,
        _ => CellError.None,
    };

    /// <summary>Up to 15 digits and nothing else: exact in a double, and most of the numbers of most files.</summary>
    private static bool TryParseDigits(ReadOnlySpan<char> text, out long number)
    {
        number = 0;
        if (text.Length is 0 or > 15)
        {
            return false;
        }

        foreach (var c in text)
        {
            if (!char.IsAsciiDigit(c))
            {
                return false;
            }

            number = (number * 10) + c - '0';
        }

        return true;
    }

    private static bool TryParseNumber(ReadOnlySpan<char> text, out double number)
    {
        if (TryParseDigits(text, out var whole))
        {
            number = whole;
            return true;
        }

        return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out number) && double.IsFinite(number);
    }

    /// <summary>The value of the attribute the reader stands on, valid until the next call. A string is made only for a long one, which means nothing here.</summary>
    private ReadOnlySpan<char> AttributeValue(XmlReader reader)
    {
        var length = reader.ReadValueChunk(_short, 0, _short.Length);
        return length < _short.Length ? _short.AsSpan(0, length) : string.Concat(_short, reader.Value);
    }

    private int ParseStyle(ReadOnlySpan<char> text) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var style) ? style : throw XlsxFormatException.ForPart(_partName);

    /// <summary>The zero-based index of a row number.</summary>
    private int ParseRow(ReadOnlySpan<char> text)
    {
        var row = 0;
        foreach (var c in text)
        {
            if (!char.IsAsciiDigit(c))
            {
                throw XlsxFormatException.ForPart(_partName);
            }

            // Stops growing past the last row, so it cannot overflow.
            row = Math.Min((row * 10) + c - '0', CellRef.MaxRows + 1);
        }

        return row switch
        {
            0 => throw XlsxFormatException.ForPart(_partName),
            > CellRef.MaxRows => throw new XlsxLimitException(XlsxLimitKind.Row, _partName),
            _ => row - 1,
        };
    }

    private void ParseReference(ReadOnlySpan<char> text, out int row, out int col)
    {
        var number = 0;
        var i = 0;
        for (; i < text.Length && char.IsAsciiLetter(text[i]); i++)
        {
            number = Math.Min((number * 26) + (text[i] | 0x20) - 'a' + 1, CellRef.MaxColumns + 1);
        }

        if (number == 0)
        {
            throw XlsxFormatException.ForPart(_partName);
        }

        row = ParseRow(text[i..]);
        col = number - 1;
    }
}
