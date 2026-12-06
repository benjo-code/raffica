using System.Xml;

namespace Raffica.Write.Docx.Xml;

/// <summary>Counts the bytes taken from a stream, so a reader that stops at its character limit can be told from one that met bad XML.</summary>
internal sealed class CountingStream(Stream inner) : Stream
{
    public long Count { get; private set; }

    public override bool CanRead => true;

    public override bool CanSeek => false;

    public override bool CanWrite => false;

    public override long Length => throw new NotSupportedException();

    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    public override void Flush()
    {
    }

    public override int Read(byte[] buffer, int offset, int count)
    {
        var read = inner.Read(buffer, offset, count);
        Count += read;
        return read;
    }

    public override int Read(Span<byte> buffer)
    {
        var read = inner.Read(buffer);
        Count += read;
        return read;
    }

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}

/// <summary>
/// An <see cref="XmlReader"/> that refuses a part nested deeper than the limit and says so as a <see cref="DocxLimitException"/> (never an <see cref="XmlException"/>, which means
/// "not well-formed"). Everything else is the wrapped reader's. Only <c>Read</c> advances a node, so the depth is judged for every node every consumer sees.
/// </summary>
internal sealed class LimitedReader(XmlReader inner, CountingStream counted, DocxLimits limits, string partName) : XmlReader, IXmlLineInfo
{
    public override XmlNodeType NodeType => inner.NodeType;

    public override string LocalName => inner.LocalName;

    public override string NamespaceURI => inner.NamespaceURI;

    public override string Prefix => inner.Prefix;

    public override string Value => inner.Value;

    public override int Depth => inner.Depth;

    public override string BaseURI => inner.BaseURI;

    public override bool IsEmptyElement => inner.IsEmptyElement;

    public override int AttributeCount => inner.AttributeCount;

    public override bool EOF => inner.EOF;

    public override ReadState ReadState => inner.ReadState;

    public override XmlNameTable NameTable => inner.NameTable;

    public override bool HasValue => inner.HasValue;

    public override bool HasAttributes => inner.HasAttributes;

    public override string Name => inner.Name;

    public override string this[int i] => inner[i];

    public override string? this[string name] => inner[name];

    public override string? this[string name, string? namespaceURI] => inner[name, namespaceURI];

    public int LineNumber => (inner as IXmlLineInfo)?.LineNumber ?? 0;

    public int LinePosition => (inner as IXmlLineInfo)?.LinePosition ?? 0;

    public bool HasLineInfo() => (inner as IXmlLineInfo)?.HasLineInfo() ?? false;

    public override bool Read()
    {
        bool more;
        try
        {
            more = inner.Read();
        }
        catch (XmlException) when (counted.Count > limits.MaxPartCharacters)
        {
            // More bytes were taken than the limit has characters, and a character is at least a byte: the reader stopped at its character limit.
            throw new DocxLimitException(DocxLimitKind.Characters, partName);
        }

        if (more && inner.Depth > limits.MaxXmlDepth)
        {
            throw new DocxLimitException(DocxLimitKind.Depth, partName);
        }

        return more;
    }

    public override string? GetAttribute(string name) => inner.GetAttribute(name);

    public override string? GetAttribute(string name, string? namespaceURI) => inner.GetAttribute(name, namespaceURI);

    public override string GetAttribute(int i) => inner.GetAttribute(i);

    public override bool MoveToAttribute(string name) => inner.MoveToAttribute(name);

    public override bool MoveToAttribute(string name, string? ns) => inner.MoveToAttribute(name, ns);

    public override bool MoveToFirstAttribute() => inner.MoveToFirstAttribute();

    public override bool MoveToNextAttribute() => inner.MoveToNextAttribute();

    public override bool MoveToElement() => inner.MoveToElement();

    public override string? LookupNamespace(string prefix) => inner.LookupNamespace(prefix);

    public override bool ReadAttributeValue() => inner.ReadAttributeValue();

    public override void ResolveEntity() => inner.ResolveEntity();

    public override void Close() => inner.Close();

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            inner.Dispose();
        }

        base.Dispose(disposing);
    }
}
