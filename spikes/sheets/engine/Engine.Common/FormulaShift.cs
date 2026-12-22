using System.Globalization;
using System.Text;

namespace Engine.Common;

/// <summary>Moves the relative references of a formula by a row and column offset: how a shared formula's text becomes each cell's own text.</summary>
public static class FormulaShift
{
    static bool IsNameChar(char c) => char.IsAsciiLetterOrDigit(c) || c is '_' or '.' or '\\' || c > 127;

    public static string Shift(string text, int dRow, int dCol)
    {
        if (dRow == 0 && dCol == 0) return text;
        var sb = new StringBuilder(text.Length + 8);
        int i = 0;
        while (i < text.Length)
        {
            char ch = text[i];
            if (ch == '"' || ch == '\'')
            {
                int j = i + 1;
                while (j < text.Length)
                {
                    if (text[j] == ch) { if (j + 1 < text.Length && text[j + 1] == ch) { j += 2; continue; } break; }
                    j++;
                }
                j = Math.Min(j + 1, text.Length);
                sb.Append(text, i, j - i);
                i = j;
                continue;
            }
            if (ch == '[')
            {
                int j = text.IndexOf(']', i);
                j = j < 0 ? text.Length : j + 1;
                sb.Append(text, i, j - i);
                i = j;
                continue;
            }
            bool boundary = i == 0 || !IsNameChar(text[i - 1]) && text[i - 1] != '$';
            if (boundary && (ch == '$' || char.IsAsciiLetterOrDigit(ch)))
            {
                if (TryRef(text, i, dRow, dCol, sb, out int end)) { i = end; continue; }
                // not a reference: copy the whole name or number so its tail is never read as one
                int k = i;
                while (k < text.Length && (IsNameChar(text[k]) || text[k] == '$')) k++;
                sb.Append(text, i, k - i);
                i = k;
                continue;
            }
            sb.Append(ch);
            i++;
        }
        return sb.ToString();
    }

    static bool TryRef(string t, int i, int dRow, int dCol, StringBuilder sb, out int end)
    {
        end = i;
        // a cell reference: $?letters$?digits
        if (Cell(t, i, out bool ca, out int col, out bool ra, out int row, out int e) && !Follows(t, e))
        {
            Emit(sb, ca, col, ra, row, dRow, dCol);
            end = e;
            return true;
        }
        // a column range A:C
        if (Col(t, i, out ca, out col, out e) && e < t.Length && t[e] == ':' && Col(t, e + 1, out bool ca2, out int col2, out int e2) && !Follows(t, e2))
        {
            EmitCol(sb, ca, col, dCol); sb.Append(':'); EmitCol(sb, ca2, col2, dCol);
            end = e2;
            return true;
        }
        // a row range 2:5
        if (Row(t, i, out ra, out row, out e) && e < t.Length && t[e] == ':' && Row(t, e + 1, out bool ra2, out int row2, out e2) && !Follows(t, e2))
        {
            EmitRow(sb, ra, row, dRow); sb.Append(':'); EmitRow(sb, ra2, row2, dRow);
            end = e2;
            return true;
        }
        return false;
    }

    static bool Follows(string t, int e) => e < t.Length && (IsNameChar(t[e]) || t[e] is '(' or '!' or '$');

    static bool Col(string t, int i, out bool abs, out int col, out int end)
    {
        abs = false; col = 0; end = i;
        if (i < t.Length && t[i] == '$') { abs = true; i++; }
        int n = 0;
        while (i < t.Length && char.IsAsciiLetter(t[i]) && n < 4) { col = col * 26 + (char.ToUpperInvariant(t[i]) - 'A' + 1); i++; n++; }
        if (n is 0 or > 3 || col > A1.MaxCols) return false;
        if (i < t.Length && char.IsAsciiLetter(t[i])) return false;
        col--; end = i;
        return true;
    }

    static bool Row(string t, int i, out bool abs, out int row, out int end)
    {
        abs = false; row = 0; end = i;
        if (i < t.Length && t[i] == '$') { abs = true; i++; }
        int n = 0;
        while (i < t.Length && char.IsAsciiDigit(t[i]) && n < 8) { row = row * 10 + (t[i] - '0'); i++; n++; }
        if (n is 0 or > 7 || row < 1 || row > A1.MaxRows) return false;
        if (i < t.Length && (char.IsAsciiDigit(t[i]) || t[i] == '.')) return false;
        row--; end = i;
        return true;
    }

    static bool Cell(string t, int i, out bool ca, out int col, out bool ra, out int row, out int end)
    {
        ra = false; row = 0; end = i;
        if (!Col(t, i, out ca, out col, out int e)) return false;
        return Row(t, e, out ra, out row, out end);
    }

    static void EmitCol(StringBuilder sb, bool abs, int col, int d)
    {
        int c = abs ? col : col + d;
        if (c < 0 || c >= A1.MaxCols) { sb.Append("#REF!"); return; }
        if (abs) sb.Append('$');
        sb.Append(A1.Letters(c));
    }

    static void EmitRow(StringBuilder sb, bool abs, int row, int d)
    {
        int r = abs ? row : row + d;
        if (r < 0 || r >= A1.MaxRows) { sb.Append("#REF!"); return; }
        if (abs) sb.Append('$');
        sb.Append((r + 1).ToString(CultureInfo.InvariantCulture));
    }

    static void Emit(StringBuilder sb, bool ca, int col, bool ra, int row, int dRow, int dCol)
    {
        int c = ca ? col : col + dCol, r = ra ? row : row + dRow;
        if (c < 0 || c >= A1.MaxCols || r < 0 || r >= A1.MaxRows) { sb.Append("#REF!"); return; }
        if (ca) sb.Append('$');
        sb.Append(A1.Letters(c));
        if (ra) sb.Append('$');
        sb.Append((r + 1).ToString(CultureInfo.InvariantCulture));
    }
}
