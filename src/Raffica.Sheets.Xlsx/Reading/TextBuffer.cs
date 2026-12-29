using System.Xml;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Xlsx.Reading;

/// <summary>
/// Reads the text of an element into a buffer that is used again and again. The text is taken in chunks and never through <see cref="XmlReader.Value"/>,
/// which would build a string of a node before anybody could say that it is too long.
/// </summary>
internal sealed class TextBuffer(string partName)
{
    private char[] _chars = new char[1024];
    private int _length;

    public int Length => _length;

    public ReadOnlySpan<char> Text => _chars.AsSpan(0, _length);

    public void Clear() => _length = 0;

    /// <summary>
    /// The text of the element the reader stands on, valid until the next call; afterwards the reader stands behind the element.
    /// More than <paramref name="max"/> characters are refused as <paramref name="kind"/>. An element inside is skipped. The white space around the text is left out
    /// as Excel does it: unless <c>xml:space="preserve"</c> is in force, and before escapes are decoded, so that an escaped space stays.
    /// </summary>
    public Span<char> ReadElement(XmlReader reader, int max, XlsxLimitKind kind)
    {
        _length = 0;
        var isEmpty = reader.IsEmptyElement;
        reader.Read();
        while (!isEmpty)
        {
            switch (reader.NodeType)
            {
                case XmlNodeType.Text or XmlNodeType.CDATA or XmlNodeType.Whitespace or XmlNodeType.SignificantWhitespace:
                    Append(reader, max, kind);
                    reader.Read();
                    break;
                case XmlNodeType.Element:
                    reader.Skip();
                    break;
                case XmlNodeType.EndElement:
                    if (_length > 0 && (_chars[0] <= ' ' || _chars[_length - 1] <= ' '))
                    {
                        Trim(0, reader);
                    }

                    reader.Read();
                    return _chars.AsSpan(0, _length);
                default:
                    if (!reader.Read())
                    {
                        throw XlsxFormatException.ForPart(partName);
                    }

                    break;
            }
        }

        return default;
    }

    /// <summary>Reads the element the reader stands on as a formula: decoded, and refused when it is longer or deeper than Excel allows.</summary>
    public ReadOnlySpan<char> ReadFormula(XmlReader reader)
    {
        var text = ReadElement(reader, CellLimits.RawFormula, XlsxLimitKind.FormulaLength);
        text = text[..EscapedText.Unescape(text)];
        CellLimits.CheckFormula(text, partName);
        return text;
    }

    public void Append(ReadOnlySpan<char> text, int max, XlsxLimitKind kind)
    {
        if (text.Length > max - _length)
        {
            throw new XlsxLimitException(kind, partName);
        }

        if (text.Length > _chars.Length - _length)
        {
            Array.Resize(ref _chars, Math.Max(_length + text.Length, _chars.Length * 2));
        }

        text.CopyTo(_chars.AsSpan(_length));
        _length += text.Length;
    }

    /// <summary>Decodes the escapes from <paramref name="start"/> on.</summary>
    public void Unescape(int start) => _length = start + EscapedText.Unescape(_chars.AsSpan(start, _length - start));

    /// <summary>Drops the outer white space of the text from <paramref name="start"/> on unless the element whose end tag the reader stands on preserves it.</summary>
    public void Trim(int start, XmlReader reader)
    {
        var text = WithoutOuterSpace(_chars.AsSpan(start, _length - start));
        if (text.Length < _length - start && reader.XmlSpace != XmlSpace.Preserve)
        {
            text.CopyTo(_chars.AsSpan(start));
            _length = start + text.Length;
        }
    }

    /// <summary>The text without the white space of XML at its ends. Nearly always there is none, and two looks say so.</summary>
    public static Span<char> WithoutOuterSpace(Span<char> text)
    {
        while (text.Length > 0 && IsSpace(text[0]))
        {
            text = text[1..];
        }

        while (text.Length > 0 && IsSpace(text[^1]))
        {
            text = text[..^1];
        }

        return text;
    }

    private static bool IsSpace(char c) => c is ' ' or '\t' or '\n' or '\r';

    private void Append(XmlReader reader, int max, XlsxLimitKind kind)
    {
        while (true)
        {
            // Always room for two: with room for one the reader gives nothing in front of a surrogate pair, which would look like the end.
            if (_chars.Length - _length < 2)
            {
                if (_length > max)
                {
                    throw new XlsxLimitException(kind, partName);
                }

                Array.Resize(ref _chars, Math.Max(_length + 2, Math.Min(max + 2, _chars.Length * 2)));
            }

            var read = reader.ReadValueChunk(_chars, _length, _chars.Length - _length);
            if (read == 0)
            {
                break;
            }

            _length += read;
        }

        if (_length > max)
        {
            throw new XlsxLimitException(kind, partName);
        }
    }
}
