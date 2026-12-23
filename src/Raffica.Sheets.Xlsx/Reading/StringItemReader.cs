using System.Xml;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Xlsx.Reading;

/// <summary>
/// Reads a string item (<c>si</c> of the shared strings, <c>is</c> of a cell) into the pool. A plain one is a single <c>t</c>; of every other one the pool keeps the
/// text without its phonetic parts and what is inside the element.
/// </summary>
internal sealed class StringItemReader(StringPool pool, string partName) : IDisposable
{
    private readonly TextBuffer _plain = new(partName);
    private readonly TextBuffer _rich = new(partName);
    private readonly XmlCapture _capture = new(partName) { KeepsSpace = true };

    /// <summary>Reads the <c>is</c> of a cell, which is then behind the reader, and gives its pool id.</summary>
    public int ReadInline(XmlReader reader)
    {
        if (ReadItem(reader) is { } rich)
        {
            return pool.AddRich(rich.Text, rich.Xml);
        }

        return pool.Intern(_plain.Text);
    }

    /// <summary>Reads the <c>si</c> the reader stands on, which is then behind the reader. The pool is left alone, so this may run beside its user.</summary>
    public PooledText ReadShared(XmlReader reader, int sharedIndex) =>
        ReadItem(reader) is { } rich ? new PooledText(rich.Text, rich.Xml, sharedIndex) : new PooledText(_plain.Text.ToString(), null, sharedIndex);

    public void Dispose() => _capture.Dispose();

    /// <summary>Null for a plain text, which <see cref="_plain"/> then holds.</summary>
    private (string Text, string Xml)? ReadItem(XmlReader reader)
    {
        _plain.Clear();
        var depth = reader.Depth;
        if (!reader.Enter())
        {
            return null;
        }

        var hasFirst = false;
        var isPreserved = false;
        var prefix = string.Empty;
        while (reader.NextChild(depth))
        {
            if (hasFirst || !reader.IsMain("t"))
            {
                return ReadRich(reader, depth, hasFirst ? new First(prefix, _plain.Text.ToString(), isPreserved) : null);
            }

            hasFirst = true;
            isPreserved = reader.XmlSpace == XmlSpace.Preserve;
            prefix = reader.Prefix;
            _plain.ReadElement(reader, CellLimits.RawText, XlsxLimitKind.CellText);
        }

        _plain.Unescape(0);
        CellLimits.CheckText(_plain.Length, partName);
        return null;
    }

    // The reader stands on the first child that makes the item more than a plain text.
    private (string Text, string Xml) ReadRich(XmlReader reader, int depth, First? first)
    {
        _rich.Clear();
        if (first is not null)
        {
            _capture.Writer.WriteStartElement(first.Prefix, "t", Names.Main);
            if (first.IsPreserved)
            {
                _capture.Writer.WriteAttributeString("xml", "space", null, "preserve");
            }

            _capture.Writer.WriteString(first.Text);
            _capture.Writer.WriteEndElement();
            _rich.Append(first.Text, CellLimits.RawText, XlsxLimitKind.CellText);
            _rich.Unescape(0);
        }

        do
        {
            _capture.Copy(reader, reader.IsMain("t") || reader.IsMain("r") ? _rich : null);
        }
        while (reader.NextChild(depth));

        CellLimits.CheckText(_rich.Length, partName);
        return (_rich.Text.ToString(), _capture.Take()!);
    }

    /// <summary>A <c>t</c> that was read before the item turned out to have more.</summary>
    private sealed record First(string Prefix, string Text, bool IsPreserved);
}
