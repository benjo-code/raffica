using System.Xml;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Xlsx.Reading;

/// <summary>Reads the styles part: the lists a cell format or a rule points into, each entry with its XML, and the rest as unknown elements.</summary>
internal sealed class StylesReader : IDisposable
{
    private readonly XmlReader _reader;
    private readonly StyleTable _styles;
    private readonly string _partName;
    private readonly XlsxLimits _limits;
    private readonly ReadTotals _totals;
    private readonly XmlCapture _capture;
    private readonly ListShell _lists;

    private StylesReader(XmlReader reader, StyleTable styles, string partName, XlsxLimits limits, ReadTotals totals)
    {
        _reader = reader;
        _styles = styles;
        _partName = partName;
        _limits = limits;
        _totals = totals;
        _capture = new XmlCapture(partName);
        _lists = new ListShell(styles.Unknown, totals, partName);
    }

    public static void Read(XmlReader reader, StyleTable styles, string partName, XlsxLimits limits, ReadTotals totals)
    {
        using var part = new StylesReader(reader, styles, partName, limits, totals);
        part.Read();
    }

    public void Dispose()
    {
        _capture.Dispose();
        _lists.Dispose();
    }

    private void Read()
    {
        _reader.MoveToRoot("styleSheet", _partName);
        ElementAttributes.FillRoot(_reader, _styles.Unknown);
        if (!_reader.Enter())
        {
            return;
        }

        while (_reader.NextChild(0))
        {
            switch (_reader.IsMain() ? _reader.LocalName : string.Empty)
            {
                case "numFmts":
                    _lists.Read(_reader, "numFmt", ReadNumberFormat);
                    break;
                case "fonts":
                    _lists.Read(_reader, "font", reader => _styles.FillFont(_capture.Take(reader)));
                    break;
                case "fills":
                    _lists.Read(_reader, "fill", reader => _styles.FillFill(_capture.Take(reader)));
                    break;
                case "borders":
                    _lists.Read(_reader, "border", reader => _styles.FillBorder(_capture.Take(reader)));
                    break;
                case "cellXfs":
                    // They have a limit of their own.
                    _lists.Read(_reader, "xf", ReadCellFormat, counts: false);
                    break;
                case "dxfs":
                    _lists.Read(_reader, "dxf", reader => _styles.FillDifferential(_capture.Take(reader)));
                    break;
                default:
                    _totals.AddItems(1, _partName);
                    var name = _reader.LocalName;
                    _styles.Unknown.Elements.Fill(new UnknownElement(name, _capture.Take(_reader)));
                    break;
            }
        }
    }

    private void ReadNumberFormat(XmlReader reader)
    {
        var attributes = new ElementAttributes(reader, _partName);
        var id = ElementAttributes.Int(attributes.TakeRequired("numFmtId"), _partName);
        _styles.FillNumberFormat(id, EscapedText.Unescape(attributes.TakeRequired("formatCode")), attributes.Rest());
        reader.Skip();
    }

    private void ReadCellFormat(XmlReader reader)
    {
        if (_styles.CellFormats.Count == _limits.MaxCellFormats)
        {
            throw new XlsxLimitException(XlsxLimitKind.CellFormats, _partName);
        }

        var attributes = new ElementAttributes(reader, _partName);
        _styles.FillCellFormat(new CellFormat(
            attributes.TakeInt("numFmtId") ?? 0,
            attributes.TakeInt("fontId") ?? 0,
            attributes.TakeInt("fillId") ?? 0,
            attributes.TakeInt("borderId") ?? 0,
            attributes.TakeInt("xfId") ?? 0,
            _capture.Take(reader)));
    }
}
