using System.Globalization;

namespace Engine.Common;

/// <summary>Excel's value against ours: numbers equal at 15 significant digits, text ordinal, logicals, error kinds.</summary>
public static class ExcelEquality
{
    public static bool Same(CellValue excel, CellValue ours)
    {
        if (excel.Kind != ours.Kind) return false;
        return excel.Kind switch
        {
            CellKind.Empty => true,
            CellKind.Number => SameNumber(excel.Number, ours.Number),
            CellKind.Text => string.Equals(excel.Text, ours.Text, StringComparison.Ordinal),
            CellKind.Bool => (excel.Number != 0) == (ours.Number != 0),
            CellKind.Error => excel.Error == ours.Error,
            _ => false,
        };
    }

    public static bool SameNumber(double a, double b)
    {
        if (a == b) return true;
        if (double.IsNaN(a) || double.IsNaN(b) || double.IsInfinity(a) || double.IsInfinity(b)) return false;
        // 15 significant digits: one digit before the point and 14 after in scientific form.
        return a.ToString("E14", CultureInfo.InvariantCulture) == b.ToString("E14", CultureInfo.InvariantCulture);
    }
}
