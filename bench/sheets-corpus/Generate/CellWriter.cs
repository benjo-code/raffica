using System.Globalization;
using System.Text;

namespace SheetsCorpus.Generate;

/// <summary>Writes rows and their cells one after the other. A cell goes behind the one before it; <see cref="At"/> leaves cells out.</summary>
internal sealed class CellWriter(TextWriter writer, SharedStringList strings)
{
    private static readonly string[] s_letters = [.. Enumerable.Range(0, 52).Select(i => (i < 26 ? "" : "A") + (char)('A' + (i % 26)))];

    private int _row;
    private int _col;

    public CellWriter Row(int number, string attributes = "")
    {
        End();
        (_row, _col) = (number, 0);
        writer.Write("<row r=\"");
        writer.Write(number);
        writer.Write('"');
        writer.Write(attributes);
        writer.Write('>');
        return this;
    }

    /// <summary>Goes to a column of the first 26.</summary>
    public CellWriter At(char letter)
    {
        _col = letter - 'A';
        return this;
    }

    /// <summary>Goes to a column up to AZ.</summary>
    public CellWriter At(string column)
    {
        _col = Array.IndexOf(s_letters, column);
        return this;
    }

    public CellWriter Number(double value, int style = 0) => Number(value.ToString("R", CultureInfo.InvariantCulture), style);

    /// <summary>A number with the characters it has in the part.</summary>
    public CellWriter Number(string value, int style = 0) => Cell(null, value, style);

    public CellWriter Text(string text, int style = 0) => Cell("s", strings.Add(text).ToString(CultureInfo.InvariantCulture), style);

    /// <summary>A shared string with runs, given as its XML.</summary>
    public CellWriter Rich(string xml) => Cell("s", strings.AddXml(xml).ToString(CultureInfo.InvariantCulture), 0);

    /// <summary>A value of any type, with the characters it has in the part.</summary>
    public CellWriter Value(string type, string value, int style = 0) => Cell(type, value, style);

    public CellWriter Blank(int style)
    {
        Start(style, null);
        writer.Write("/>");
        return this;
    }

    public CellWriter Inline(string xml)
    {
        Start(0, "inlineStr");
        writer.Write("><is>");
        writer.Write(xml);
        writer.Write("</is></c>");
        return this;
    }

    /// <param name="formula">The formula; empty for a cell that has the formula of a group.</param>
    /// <param name="result">Its result.</param>
    /// <param name="type">The type of the result.</param>
    /// <param name="attributes">More attributes of the formula.</param>
    /// <param name="cell">More attributes of the cell.</param>
    /// <param name="style">The cell format.</param>
    public CellWriter Formula(string formula, string result, string? type = null, string attributes = "", string cell = "", int style = 0)
    {
        Start(style, type);
        writer.Write(cell);
        writer.Write("><f");
        writer.Write(attributes);
        writer.Write('>');
        writer.Write(Escape(formula));
        writer.Write("</f><v>");
        writer.Write(Escape(result));
        writer.Write("</v></c>");
        return this;
    }

    public void End()
    {
        if (_row > 0)
        {
            writer.Write("</row>");
            _row = 0;
        }
    }

    /// <summary>The text element of a string. White space at its ends is kept only when the element says so.</summary>
    public static string TextXml(string text) =>
        (text.Length > 0 && (char.IsWhiteSpace(text[0]) || char.IsWhiteSpace(text[^1]) || text.Contains('\n', StringComparison.Ordinal)) ? "<t xml:space=\"preserve\">" : "<t>") + Escape(text) + "</t>";

    public static string Escape(string text) => text.AsSpan().IndexOfAny('&', '<', '>') < 0
        ? text
        : new StringBuilder(text).Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").ToString();

    private CellWriter Cell(string? type, string value, int style)
    {
        Start(style, type);
        writer.Write("><v>");
        writer.Write(value);
        writer.Write("</v></c>");
        return this;
    }

    private void Start(int style, string? type)
    {
        writer.Write("<c r=\"");
        writer.Write(s_letters[_col++]);
        writer.Write(_row);
        writer.Write('"');
        if (style > 0)
        {
            writer.Write(" s=\"");
            writer.Write(style);
            writer.Write('"');
        }

        if (type is not null)
        {
            writer.Write(" t=\"");
            writer.Write(type);
            writer.Write('"');
        }
    }
}
