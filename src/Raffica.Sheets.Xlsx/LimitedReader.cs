using System.Xml;

namespace Raffica.Sheets.Xlsx;

/// <summary>
/// The one reader of every part of a workbook: no DTD, no resolver, a refusal (<see cref="XlsxLimitException"/>, kind Depth) when the elements nest deeper than
/// <see cref="XlsxLimits.MaxXmlDepth"/>, and an <see cref="XlsxFormatException"/> for broken XML or data (a file that cannot be read stays a <see cref="FileReadException"/>). Everything else is the wrapped reader's, with nothing
/// added on the way. Only <see cref="Read"/> advances a node (the base class skips and reads content through it), so the depth is judged for every node.
/// </summary>
internal sealed class LimitedReader : XmlReader, IXmlLineInfo
{
    private readonly XmlReader _inner;
    private readonly int _maxDepth;
    private readonly string _partName;

    private LimitedReader(XmlReader inner, int maxDepth, string partName)
    {
        _inner = inner;
        _maxDepth = maxDepth;
        _partName = partName;
    }

    /// <summary>A reader over a part, which it closes with itself. Comments and processing instructions are passed over unless <paramref name="keepsComments"/>.</summary>
    public static XmlReader CreateReader(Stream part, string partName, NameTable names, XlsxLimits limits, bool keepsComments = false)
    {
        ArgumentNullException.ThrowIfNull(part);
        ArgumentNullException.ThrowIfNull(partName);
        ArgumentNullException.ThrowIfNull(names);
        ArgumentNullException.ThrowIfNull(limits);
        var settings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            IgnoreComments = !keepsComments,
            IgnoreProcessingInstructions = !keepsComments,
            NameTable = names,
            CloseInput = true,
        };
        try
        {
            // Creating the reader already reads the head of the part.
            return new LimitedReader(Create(part, settings), limits.MaxXmlDepth, partName);
        }
        catch (Exception ex)
        {
            part.Dispose();
            if (IsBrokenData(ex))
            {
                throw XlsxFormatException.ForPart(partName);
            }

            throw;
        }
    }

    public override XmlNodeType NodeType => _inner.NodeType;

    public override string LocalName => _inner.LocalName;

    public override string NamespaceURI => _inner.NamespaceURI;

    public override string Prefix => _inner.Prefix;

    public override string Name => _inner.Name;

    // The text of a long node is parsed only when it is asked for, so this can fail like Read.
    public override string Value
    {
        get
        {
            try
            {
                return _inner.Value;
            }
            catch (Exception ex) when (IsBrokenData(ex))
            {
                throw XlsxFormatException.ForPart(_partName);
            }
        }
    }

    public override XmlSpace XmlSpace => _inner.XmlSpace;

    public override int Depth => _inner.Depth;

    public override string BaseURI => _inner.BaseURI;

    public override bool IsEmptyElement => _inner.IsEmptyElement;

    public override int AttributeCount => _inner.AttributeCount;

    public override bool EOF => _inner.EOF;

    public override ReadState ReadState => _inner.ReadState;

    public override XmlNameTable NameTable => _inner.NameTable;

    public override bool HasValue => _inner.HasValue;

    public override bool HasAttributes => _inner.HasAttributes;

    public override bool CanReadValueChunk => _inner.CanReadValueChunk;

    public override int ReadValueChunk(char[] buffer, int index, int count)
    {
        try
        {
            return _inner.ReadValueChunk(buffer, index, count);
        }
        catch (Exception ex) when (IsBrokenData(ex))
        {
            throw XlsxFormatException.ForPart(_partName);
        }
    }

    public override bool Read()
    {
        bool more;
        try
        {
            more = _inner.Read();
        }
        catch (Exception ex) when (IsBrokenData(ex))
        {
            throw XlsxFormatException.ForPart(_partName);
        }

        if (more && _inner.Depth > _maxDepth && _inner.NodeType == XmlNodeType.Element)
        {
            throw new XlsxLimitException(XlsxLimitKind.Depth, _partName);
        }

        return more;
    }

    public override string? GetAttribute(string name) => _inner.GetAttribute(name);

    public override string? GetAttribute(string name, string? namespaceURI) => _inner.GetAttribute(name, namespaceURI);

    public override string GetAttribute(int i) => _inner.GetAttribute(i);

    public override bool MoveToAttribute(string name) => _inner.MoveToAttribute(name);

    public override bool MoveToAttribute(string name, string? ns) => _inner.MoveToAttribute(name, ns);

    public override bool MoveToFirstAttribute() => _inner.MoveToFirstAttribute();

    public override bool MoveToNextAttribute() => _inner.MoveToNextAttribute();

    public override bool MoveToElement() => _inner.MoveToElement();

    public override string? LookupNamespace(string prefix) => _inner.LookupNamespace(prefix);

    public int LineNumber => ((IXmlLineInfo)_inner).LineNumber;

    public int LinePosition => ((IXmlLineInfo)_inner).LinePosition;

    public bool HasLineInfo() => _inner is IXmlLineInfo info && info.HasLineInfo();

    public override bool ReadAttributeValue() => _inner.ReadAttributeValue();

    public override void ResolveEntity() => _inner.ResolveEntity();

    public override void Close() => _inner.Close();

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _inner.Dispose();
        }

        base.Dispose(disposing);
    }

    // Bad XML, or compressed data that does not inflate.
    private static bool IsBrokenData(Exception ex) => ex is XmlException or InvalidDataException or IOException and not FileReadException;
}
