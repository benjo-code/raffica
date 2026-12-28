using System.Text;
using Raffica.Sheets.Engine.Formulas;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Editing.Fill;

/// <summary>
/// Makes the formula of a cell whose rows become columns: a reference to a cell so many rows and columns away leads to the one so many columns and rows away, and a fixed
/// row is a fixed column there. As in Excel (probed, testdata/sheets-copies) that goes for a reference with a relative corner, and for each one to copied cells,
/// a fixed one too. Any other stays.
/// </summary>
/// <param name="sheet">The name of the sheet that is copied from.</param>
/// <param name="source">The copied cells.</param>
internal sealed class TransposedReferences(string sheet, CellRange source)
{
    private const string Gone = "#REF!";

    /// <summary>
    /// The formula for its new place. False when it has a reference to whole relative rows or columns, which would be a part of a column or row, or one to the copied cells
    /// on several sheets.
    /// </summary>
    /// <param name="formula">The formula.</param>
    /// <param name="from">The cell that reads it.</param>
    /// <param name="to">The cell it goes to.</param>
    /// <param name="result">The formula there.</param>
    public bool TryTranspose(string formula, CellRef from, CellRef to, out string result)
    {
        var (text, done) = (new StringBuilder(formula.Length), 0);
        result = formula;
        try
        {
            foreach (var token in Lexer.Read(formula))
            {
                if (Find(formula, token) is not { } place)
                {
                    continue;
                }

                if (Turned(place.Token, IsHere(token, place.Token), from, to) is not { } turned)
                {
                    return false;
                }

                if (turned.Length > 0)
                {
                    text.Append(formula, done, place.Start - done).Append(turned);
                    done = place.End;
                }
            }
        }
        catch (FormulaException)
        {
            return false;
        }

        result = text.Append(formula, done, formula.Length - done).ToString();
        return true;
    }

    /// <summary>The cells that a token refers to, behind its sheet; null when it refers to none. A name or a column of a table is the same from every cell.</summary>
    private static (Token Token, int Start, int End)? Find(string formula, in Token token)
    {
        if (token.Kind == TokenKind.Reference)
        {
            return (token, token.TargetStart, token.End);
        }

        // Of several sheets, or of another workbook.
        if (token.Kind != TokenKind.Unsupported || formula.LastIndexOf('!', token.End - 1, token.Length) is not (>= 0 and var sign) || sign + 1 == token.End)
        {
            return null;
        }

        var target = Lexer.Read(formula[(sign + 1)..token.End]);
        return target.Count == 2 && target[0].Kind == TokenKind.Reference ? (target[0], sign + 1, token.End) : null;
    }

    /// <summary>Whether a reference is one to copied cells; null when it is to those of several sheets.</summary>
    private bool? IsHere(in Token token, in Token cells)
    {
        if (cells.First.Row < 0 || cells.First.Col < 0 || !source.Overlaps(new CellRange(new CellRef(cells.First.Row, cells.First.Col), new CellRef(cells.Last.Row, cells.Last.Col))))
        {
            return false;
        }

        return token.Kind == TokenKind.Reference ? token.Sheet is null || token.Sheet.Equals(sheet, StringComparison.OrdinalIgnoreCase) : token.Unsupported == NotSupported.SheetSpan ? null : false;
    }

    /// <summary>The cells for the new place, nothing when they stay, and null when that is not known.</summary>
    private static string? Turned(in Token reference, bool? isHere, CellRef from, CellRef to)
    {
        var (first, last) = (reference.First, reference.Last);
        return first.Row < 0 ? (first.FixedColumn && last.FixedColumn ? string.Empty : null)
            : first.Col < 0 ? (first.FixedRow && last.FixedRow ? string.Empty : null)
            : !IsRelative(first) && !IsRelative(last) && isHere != true ? (isHere is null ? null : string.Empty)
            : Turned(first, from, to) is { } a && Turned(last, from, to) is { } b ? (first == last ? a : a + ":" + b)
            : Gone;
    }

    private static bool IsRelative(RefPart part) => part is { FixedRow: false, FixedColumn: false };

    private static string? Turned(RefPart part, CellRef from, CellRef to)
    {
        var cell = new CellRef(to.Row + part.Col - from.Col, to.Col + part.Row - from.Row);
        if (cell.Row is < 0 or >= CellRef.MaxRows || cell.Col is < 0 or >= CellRef.MaxColumns)
        {
            return null;
        }

        var name = cell.ToString();
        var digits = name.AsSpan().IndexOfAnyInRange('0', '9');
        return (part.FixedRow ? "$" : string.Empty) + name[..digits] + (part.FixedColumn ? "$" : string.Empty) + name[digits..];
    }
}
