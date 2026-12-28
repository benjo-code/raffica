using Raffica.Sheets.Model;
using Raffica.Sheets.Xlsx.Reading;

namespace Raffica.Sheets.Xlsx.Writing;

// Rows and cells: the loop a large sheet spends its time in. It makes no object for a cell that needs none.
internal sealed partial class SheetWriter
{
    private static readonly CellExtra s_noExtra = new(null, null, false, null, null, null);

    // The number in the file of each group of shared formulas, by the id of its formula.
    private readonly Dictionary<int, int> _groups = [];

    // For each column the last row that an array or data table which began in this row or above fills; empty when the sheet has none that fills other cells.
    private int[] _filledTo = [];

    private void WriteRows(PartWriter writer, CancellationToken token)
    {
        _groups.Clear();
        var filled = FilledRanges();
        var nextFilled = 0;

        // Three lists in the order of the file, each with an end that comes after everything.
        var end = new CellRef(int.MaxValue, 0);
        using var cells = _sheet.Cells.CellsInRowOrder().GetEnumerator();
        using var rows = _sheet.RowInfos.GetEnumerator();
        var extras = _sheet.ExtraItems.Count == 0 ? [] : _sheet.ExtraItems.OrderBy(e => e.Key.Row).ThenBy(e => e.Key.Col).ToArray();
        var nextExtra = 0;
        var cell = cells.MoveNext() ? cells.Current : end;
        var row = rows.MoveNext() ? rows.Current.Key : int.MaxValue;
        while (true)
        {
            var extra = nextExtra < extras.Length ? extras[nextExtra].Key : end;
            var current = Math.Min(row, Math.Min(cell.Row, extra.Row));
            if (current == int.MaxValue)
            {
                return;
            }

            token.ThrowIfCancellationRequested();
            for (; nextFilled < filled.Count && filled[nextFilled].First.Row <= current; nextFilled++)
            {
                var range = filled[nextFilled];
                for (var col = range.First.Col; col <= Math.Min(range.Last.Col, _filledTo.Length - 1); col++)
                {
                    _filledTo[col] = Math.Max(_filledTo[col], range.Last.Row);
                }
            }

            var info = row == current ? rows.Current.Value : null;
            writer.Start("row");
            writer.Attribute("r", current + 1);
            WriteRowInfo(writer, info);
            while (cell.Row == current || extra.Row == current)
            {
                // Metadata or a phonetic flag may stand in a cell that has nothing else.
                var isCell = cell.Row == current && (extra.Row != current || cell.Col <= extra.Col);
                var isExtra = extra.Row == current && (!isCell || cell.Col == extra.Col);
                WriteCell(writer, isCell ? cell : extra, isExtra ? extras[nextExtra].Value : s_noExtra);
                if (isCell)
                {
                    cell = cells.MoveNext() ? cells.Current : end;
                }

                if (isExtra)
                {
                    nextExtra++;
                    extra = nextExtra < extras.Length ? extras[nextExtra].Key : end;
                }
            }

            writer.Raw(info?.ChildXml);
            writer.End();
            if (info is not null)
            {
                row = rows.MoveNext() ? rows.Current.Key : int.MaxValue;
            }
        }
    }

    // The ranges of the arrays and data tables whose first cell still has the formula, from above.
    private List<CellRange> FilledRanges()
    {
        var ranges = new List<CellRange>();
        foreach (var id in _sheet.Formulas.Ranged)
        {
            ref readonly var formula = ref _sheet.Formulas.At(id);
            if (formula.More!.Range is { } range && range.First != range.Last && _sheet.Cells.Formula(formula.Anchor.Row, formula.Anchor.Col) == id)
            {
                ranges.Add(range);
            }
        }

        ranges.Sort((a, b) => a.First.Row.CompareTo(b.First.Row));
        _filledTo = new int[ranges.Count == 0 ? 0 : _sheet.Cells.ColumnCount];
        Array.Fill(_filledTo, -1);
        return ranges;
    }

    private static void WriteRowInfo(PartWriter writer, RowInfo? info)
    {
        if (info is null)
        {
            return;
        }

        if (info.Style is { } style)
        {
            writer.Attribute("s", style);
            writer.Flag("customFormat", true);
        }

        writer.Attribute("ht", info.Height);
        writer.Flag("hidden", info.Hidden);
        writer.Flag("customHeight", info.CustomHeight);
        if (info.OutlineLevel != 0)
        {
            writer.Attribute("outlineLevel", info.OutlineLevel);
        }

        writer.Flag("collapsed", info.Collapsed);
        writer.Others(info.OtherAttributes);
    }

    private void WriteCell(PartWriter writer, CellRef at, CellExtra extra)
    {
        var block = _sheet.Cells.BlockAt(at.Row, at.Col);
        var index = at.Row & CellBlock.Mask;
        var kind = block is null ? CellKind.Empty : (CellKind)block.Kinds[index];
        var style = block?.StyleAt(index) ?? 0;
        var formula = block?.FormulaAt(index) ?? -1;

        // Excel takes a text that an array fills in for #VALUE! unless it is written as the text of a formula.
        var isResult = formula >= 0 || (at.Col < _filledTo.Length && _filledTo[at.Col] >= at.Row);

        writer.Start("c");
        writer.Reference("r", at.Row, at.Col);
        if (style != 0)
        {
            writer.Attribute("s", style);
        }

        writer.Attribute("t", extra.RawValue is not null ? extra.RawType == "n" ? null : extra.RawType : TypeOf(kind, block, index, isResult));
        writer.Attribute("cm", extra.CellMetadata);
        writer.Attribute("vm", extra.ValueMetadata);
        writer.Flag("ph", extra.Phonetic);
        if (formula >= 0)
        {
            WriteFormula(writer, at, formula);
        }

        if (extra.RawValue is { } raw)
        {
            writer.Start("v");
            writer.Xml.WriteString(raw);
            writer.End();
        }
        else if (kind != CellKind.Empty)
        {
            WriteValue(writer, kind, block!, index, isResult);
        }

        writer.Raw(extra.ChildXml);
        writer.End();
    }

    // A formatted text is no result a formula can have, but a file may say so.
    private string? TypeOf(CellKind kind, CellBlock? block, int index, bool isResult) => kind switch
    {
        CellKind.Text when isResult && _workbook.Strings.RichXmlOf(block!.Codes![index]) is null => "str",
        CellKind.Text => _workbook.Strings.SharedIndexOf(block!.Codes![index]) >= 0 ? "s" : "inlineStr",
        CellKind.Bool => "b",
        CellKind.Error => "e",
        _ => null,
    };

    private void WriteValue(PartWriter writer, CellKind kind, CellBlock block, int index, bool isResult)
    {
        // A cell that refers to the shared strings needs no text, so none is read for it.
        if (kind == CellKind.Text && !(isResult && _workbook.Strings.RichXmlOf(block.Codes![index]) is null))
        {
            var id = block.Codes![index];
            var sharedIndex = _workbook.Strings.SharedIndexOf(id);
            if (sharedIndex < 0)
            {
                WriteInline(writer, id);
                return;
            }

            writer.Start("v");
            writer.Number(sharedIndex);
            writer.End();
            return;
        }

        writer.Start("v");
        switch (kind)
        {
            case CellKind.Text:
                var text = _workbook.Strings.TextOf(block.Codes![index]);
                CellLimits.CheckText(text.Length, _partName);
                writer.Text(text);
                break;
            case CellKind.Error:
                writer.Xml.WriteString(NameOf((CellError)block.Codes![index]));
                break;
            default:
                writer.Number(block.Numbers![index]);
                break;
        }

        writer.End();
    }

    private void WriteInline(PartWriter writer, int id)
    {
        CellLimits.CheckText(_workbook.Strings.SpanOf(id).Length, _partName);
        writer.Start("is");
        if (_workbook.Strings.RichXmlOf(id) is { } richXml)
        {
            writer.Raw(richXml);
        }
        else
        {
            writer.Element("t", _workbook.Strings.TextOf(id));
        }

        writer.End();
    }

    private void WriteFormula(PartWriter writer, CellRef at, int id)
    {
        ref readonly var formula = ref _sheet.Formulas.At(id);
        CellLimits.CheckFormula(formula.Text, _partName);
        writer.Start("f");
        if (formula.More is { } more)
        {
            var isFollower = more.Kind == FormulaKind.Shared && formula.Anchor != at;
            writer.Attribute("t", more.Kind switch
            {
                FormulaKind.Shared => "shared",
                FormulaKind.Array => "array",
                FormulaKind.DataTable => "dataTable",
                _ => null,
            });
            if (isFollower)
            {
                writer.Attribute("si", _groups[id]);

                // Whether it is always calculated is said by each cell.
                foreach (var attribute in more.OtherAttributes)
                {
                    if (attribute.LocalName == "ca" && attribute.Prefix.Length == 0)
                    {
                        writer.Attribute("ca", attribute.Value);
                    }
                }

                writer.End();
                return;
            }

            writer.Attribute("ref", more.Range?.ToString());
            if (more.Kind == FormulaKind.Shared)
            {
                _groups[id] = _groups.Count;
                writer.Attribute("si", _groups[id]);
            }

            writer.Others(more.OtherAttributes);
        }

        writer.Text(formula.Text);
        writer.End();
    }

    private static string NameOf(CellError error) => error switch
    {
        CellError.Null => "#NULL!",
        CellError.Div0 => "#DIV/0!",
        _ when error.IsWithoutName() => "#VALUE!",
        CellError.Value => "#VALUE!",
        CellError.Ref => "#REF!",
        CellError.Name => "#NAME?",
        CellError.Num => "#NUM!",
        CellError.NA => "#N/A",
        _ => throw new InvalidOperationException("An error value needs an error."),
    };
}
