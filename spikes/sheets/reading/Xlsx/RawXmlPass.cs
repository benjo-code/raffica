using System.Globalization;
using System.Xml;

namespace ReadBench.Xlsx;

/// <summary>
/// The floor: the same parts as <see cref="SpanXlsxReader"/> (the package opened the same way through <c>System.IO.Packaging</c>,
/// the same <c>XmlReaderSettings</c>), each read with a plain <c>XmlReader.Read()</c> loop that does nothing with the nodes:
/// workbook, styles, the active sheet and the shared strings. Whatever the span reader costs above this is its own work.
///
/// For the first screen it reads the sheet up to the start of row <c>rows</c> + 1 and the shared strings up to the largest index
/// those rows use (so it looks at the <c>t</c> attribute and the <c>v</c> text of their cells, the only work it does).
/// </summary>
public sealed class RawXmlPass : IXlsxReader
{
    readonly PackageIndex _pkg;
    readonly XmlReaderSettings _settings;
    readonly NameTable _names = new();
    XmlReader? _sheet, _sst;
    bool _sheetPending;
    long _nodes;

    public string Name => "raw";
    /// <summary>Nodes read, so the loops cannot be dropped as dead code.</summary>
    public long Nodes => _nodes;

    RawXmlPass(string path)
    {
        _settings = PackageIndex.Settings(_names);
        _pkg = PackageIndex.Open(path, _settings);
    }

    public static RawXmlPass Open(string path) => new(path);

    public void Dispose()
    {
        _sheet?.Dispose();
        _sst?.Dispose();
        _pkg.Dispose();
    }

    void Drain(Uri part)
    {
        using var r = XmlReader.Create(_pkg.Open(part), _settings);
        while (r.Read()) _nodes++;
    }

    public void FirstScreen(int rows)
    {
        Drain(_pkg.Workbook.Uri);
        if (_pkg.Styles is not null) Drain(_pkg.Styles);
        _sheet = XmlReader.Create(_pkg.Open(_pkg.Sheets[_pkg.ActiveTab].Part), _settings);
        int rowCount = 0, maxString = -1;
        bool shared = false, inV = false;
        var r = _sheet;
        while (r.Read())
        {
            _nodes++;
            if (r.NodeType == XmlNodeType.Element)
            {
                var n = r.LocalName;
                if (n == "row" && ++rowCount > rows) { _sheetPending = true; break; }
                if (n == "c") shared = r.GetAttribute("t") == "s";
                else if (n == "v") inV = shared;
            }
            else if (inV && r.NodeType == XmlNodeType.Text)
            {
                if (int.TryParse(r.Value, NumberStyles.None, CultureInfo.InvariantCulture, out int idx) && idx > maxString) maxString = idx;
                inV = false;
            }
        }
        if (_pkg.SharedStrings is null) return;
        _sst = XmlReader.Create(_pkg.Open(_pkg.SharedStrings), _settings);
        int items = 0;
        while (items <= maxString && _sst.Read())
        {
            _nodes++;
            if (_sst.NodeType == XmlNodeType.EndElement && _sst.LocalName == "si") items++;
        }
    }

    public void Rest()
    {
        if (_sheet is null) FirstScreen(0);
        if (_sheetPending) _nodes++;
        while (_sheet!.Read()) _nodes++;
        if (_sst is not null) while (_sst.Read()) _nodes++;
        else if (_pkg.SharedStrings is not null) Drain(_pkg.SharedStrings);
    }
}
