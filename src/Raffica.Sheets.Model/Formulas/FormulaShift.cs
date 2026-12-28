using System.Globalization;
using System.Text;

namespace Raffica.Sheets.Model;

/// <summary>
/// Moves the relative references of a formula by rows and columns: how the text of a shared formula becomes the text of each of its cells.
/// Only references are touched: a text, a quoted sheet name, what is in brackets and a name before "(", "[" or "!" stay.
/// A cell, column or row reference or range that leaves the sheet becomes #REF!.
/// </summary>
internal static class FormulaShift
{
    private enum PartKind
    {
        Cell,
        Column,
        Row,
    }

    public static string Shift(string formula, int rows, int cols)
    {
        ArgumentNullException.ThrowIfNull(formula);
        if (rows == 0 && cols == 0)
        {
            return formula;
        }

        var result = new StringBuilder(formula.Length + 8);
        var i = 0;
        while (i < formula.Length)
        {
            var c = formula[i];
            int end;
            if (c is '"' or '\'')
            {
                end = QuotedEnd(formula, i);
            }
            else if (c == '[')
            {
                end = BracketEnd(formula, i);
            }
            else if (IsWordChar(c))
            {
                end = WordEnd(formula, i);
                i = AppendWord(result, formula, i, end, rows, cols);
                continue;
            }
            else
            {
                end = i + 1;
            }

            result.Append(formula, i, end - i);
            i = end;
        }

        return result.ToString();
    }

    private static bool IsWordChar(char c) => char.IsLetterOrDigit(c) || char.IsSurrogate(c) || c is '_' or '.' or '\\' or '?' or '$'
        // Accents written as marks of their own belong to their letter; a space of another script ends a word.
        || char.GetUnicodeCategory(c) is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark
        // Only a sheet has other signs, and Excel writes "x–C5!A1" without quotes.
        || (c >= '\u0080' && !char.IsWhiteSpace(c) && !char.IsControl(c));

    private static int WordEnd(string text, int start)
    {
        var i = start;
        while (i < text.Length && IsWordChar(text[i]))
        {
            i++;
        }

        return i;
    }

    /// <summary>One past the closing quote; a doubled quote is part of the text.</summary>
    private static int QuotedEnd(string text, int start)
    {
        var quote = text[start];
        for (var i = start + 1; i < text.Length; i++)
        {
            if (text[i] == quote)
            {
                if (i + 1 >= text.Length || text[i + 1] != quote)
                {
                    return i + 1;
                }

                i++;
            }
        }

        return text.Length;
    }

    /// <summary>One past the bracket that closes the one at <paramref name="start"/>. Brackets nest, and in a column name an apostrophe escapes the next character.</summary>
    private static int BracketEnd(string text, int start)
    {
        var depth = 0;
        for (var i = start; i < text.Length; i++)
        {
            switch (text[i])
            {
                case '\'':
                    i++;
                    break;
                case '[':
                    depth++;
                    break;
                case ']' when --depth == 0:
                    return i + 1;
            }
        }

        return text.Length;
    }

    /// <summary>Appends the word at <paramref name="start"/>, with its partner of a range, shifted when it is a reference. Gives the place after what was appended.</summary>
    private static int AppendWord(StringBuilder result, string text, int start, int end, int rows, int cols)
    {
        var next = end < text.Length ? text[end] : '\0';
        var secondStart = end + 1;
        var secondEnd = next == ':' ? WordEnd(text, secondStart) : secondStart;
        var second = secondEnd > secondStart && secondEnd < text.Length ? text[secondEnd] : '\0';

        // A function, a table or a sheet name.
        if (next is '(' or '[' or '!')
        {
            result.Append(text, start, end - start);
            return end;
        }

        var isPart = TryParse(text.AsSpan(start, end - start), out var first);

        // "First:Last!A1" names two sheets. It cannot when the first word follows a "!", or when it is a cell and the second is not:
        // a sheet named like a cell is quoted, and Excel quotes such a pair as a whole.
        if (second == '!' && (start == 0 || text[start - 1] != '!')
            && !(isPart && first.Kind == PartKind.Cell && !(TryParse(text.AsSpan(secondStart, secondEnd - secondStart), out var other) && other.Kind == PartKind.Cell)))
        {
            result.Append(text, start, secondEnd - start);
            return secondEnd;
        }

        if (isPart && secondEnd > secondStart && second is not ('(' or '[' or '!')
            && TryParse(text.AsSpan(secondStart, secondEnd - secondStart), out var last) && last.Kind == first.Kind)
        {
            if (first.TryShift(rows, cols, out var from) && last.TryShift(rows, cols, out var to))
            {
                from.AppendTo(result);
                result.Append(':');
                to.AppendTo(result);
            }
            else
            {
                result.Append("#REF!");
            }

            return secondEnd;
        }

        // A column or row alone is a name or a number.
        if (!isPart || first.Kind != PartKind.Cell)
        {
            result.Append(text, start, end - start);
        }
        else if (first.TryShift(rows, cols, out var moved))
        {
            moved.AppendTo(result);
        }
        else
        {
            result.Append("#REF!");
        }

        return end;
    }

    /// <summary>Reads a whole word as a cell ("$A$1"), a column ("$A") or a row ("$1") of a sheet.</summary>
    private static bool TryParse(ReadOnlySpan<char> word, out Part part)
    {
        part = default;
        var i = 0;
        var dollar = i < word.Length && word[i] == '$';
        i += dollar ? 1 : 0;

        var col = 0;
        var letters = 0;
        for (; i < word.Length && char.IsAsciiLetter(word[i]) && col <= CellRef.MaxColumns; i++, letters++)
        {
            col = (col * 26) + (word[i] | 0x20) - 'a' + 1;
        }

        if (col > CellRef.MaxColumns)
        {
            return false;
        }

        if (letters > 0 && i == word.Length)
        {
            part = new Part(PartKind.Column, 0, col - 1, false, dollar);
            return true;
        }

        var rowDollar = dollar;
        if (letters > 0)
        {
            rowDollar = i < word.Length && word[i] == '$';
            i += rowDollar ? 1 : 0;
        }

        if (i == word.Length || word[i] == '0')
        {
            return false;
        }

        var row = 0;
        for (; i < word.Length; i++)
        {
            if (!char.IsAsciiDigit(word[i]))
            {
                return false;
            }

            row = (row * 10) + word[i] - '0';
            if (row > CellRef.MaxRows)
            {
                return false;
            }
        }

        part = letters > 0
            ? new Part(PartKind.Cell, row - 1, col - 1, rowDollar, dollar)
            : new Part(PartKind.Row, row - 1, 0, rowDollar, false);
        return true;
    }

    /// <summary>One end of a reference, zero-based; a fixed row or column has a dollar sign and does not move.</summary>
    private readonly record struct Part(PartKind Kind, int Row, int Col, bool FixedRow, bool FixedColumn)
    {
        public bool TryShift(int rows, int cols, out Part moved)
        {
            var row = FixedRow || Kind == PartKind.Column ? Row : (long)Row + rows;
            var col = FixedColumn || Kind == PartKind.Row ? Col : (long)Col + cols;
            moved = this with { Row = (int)row, Col = (int)col };
            return row is >= 0 and < CellRef.MaxRows && col is >= 0 and < CellRef.MaxColumns;
        }

        public void AppendTo(StringBuilder result)
        {
            if (Kind != PartKind.Row)
            {
                if (FixedColumn)
                {
                    result.Append('$');
                }

                // The name of the cell in the first row, without its "1".
                var name = new CellRef(0, Col).ToString();
                result.Append(name, 0, name.Length - 1);
            }

            if (Kind != PartKind.Column)
            {
                if (FixedRow)
                {
                    result.Append('$');
                }

                result.Append(CultureInfo.InvariantCulture, $"{Row + 1}");
            }
        }
    }
}
