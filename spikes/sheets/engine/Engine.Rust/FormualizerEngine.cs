using System.Text;
using Engine.Common;
using static Engine.Rust.FormualizerNative;

namespace Engine.Rust;

/// <summary>
/// The Rust candidate: Formualizer (crate 0.18.0, as released) behind the C interface of formualizer-shim. Values and
/// formulas are pushed from C# cell by cell, as the C# candidate gets them; the shim holds a Formualizer workbook.
/// </summary>
public sealed unsafe class FormualizerEngine : ISheetEngine
{
    nint _e;

    public string Name => "formualizer";

    /// <summary>"release" or "debug": the profile the static library was built with (the bench refuses to time a debug one).</summary>
    public static string BuildProfile => Marshal(fz_build_profile());

    static string Marshal(byte* p) => System.Runtime.InteropServices.Marshal.PtrToStringUTF8((nint)p) ?? "";

    nint Handle => _e != 0 ? _e : throw new InvalidOperationException("the engine is not loaded");

    static void Check(int rc, string what)
    {
        if (rc < 0) throw new InvalidOperationException($"formualizer-shim: {what} failed with code {rc}");
    }

    public void Load(WorkbookInput workbook)
    {
        if (_e != 0) fz_free(_e);
        _e = fz_new();
        if (_e == 0) throw new InvalidOperationException("formualizer-shim: fz_new failed");
        foreach (var sheet in workbook.Sheets)
            fixed (byte* p = Encoding.UTF8.GetBytes(sheet.Name)) Check(fz_add_sheet(_e, p, (nuint)Encoding.UTF8.GetByteCount(sheet.Name)), "fz_add_sheet");
        foreach (var (name, refers) in workbook.Names)
        {
            var n = Encoding.UTF8.GetBytes(name);
            var r = Encoding.UTF8.GetBytes(refers);
            fixed (byte* pn = n) fixed (byte* pr = r) Check(fz_define_name(_e, pn, (nuint)n.Length, pr, (nuint)r.Length), "fz_define_name " + name);
        }
        var buf = new byte[256];
        for (int s = 0; s < workbook.Sheets.Count; s++)
            foreach (var c in workbook.Sheets[s].Cells)
            {
                if (c.Formula is not null)
                {
                    int n = Utf8(c.Formula, ref buf);
                    fixed (byte* p = buf) Check(fz_set_formula(_e, s, c.Row, c.Col, p, (nuint)n), "fz_set_formula");
                }
                else if (!c.Value.IsEmpty) Set(s, c.Row, c.Col, c.Value, ref buf);
            }
        // The engine holds every cell after the load: the bulk handover to Formualizer happens here, not in the first
        // recalculation (the dependency graph is still built there, Formualizer's interactive mode).
        Check(fz_end_load(_e), "fz_end_load");
    }

    static int Utf8(string s, ref byte[] buf)
    {
        int max = Encoding.UTF8.GetMaxByteCount(s.Length);
        if (buf.Length < max) buf = new byte[Math.Max(max, buf.Length * 2)];
        return Encoding.UTF8.GetBytes(s, buf);
    }

    byte[] _edit = new byte[256];

    void Set(int sheet, int row, int col, CellValue v, ref byte[] buf)
    {
        if (v.Kind == CellKind.Text)
        {
            int n = Utf8(v.Text ?? "", ref buf);
            fixed (byte* p = buf) Check(fz_set_value(_e, sheet, row, col, (byte)CellKind.Text, 0, p, (nuint)n, 0), "fz_set_value");
            return;
        }
        Check(fz_set_value(_e, sheet, row, col, (byte)v.Kind, v.Number, null, 0, (byte)v.Error), "fz_set_value");
    }

    public void RecalculateAll() => Check(fz_recalc_all(Handle), "fz_recalc_all");

    public void SetValue(CellRef cell, CellValue value)
    {
        _ = Handle;
        Set(cell.Sheet, cell.Row, cell.Col, value, ref _edit);
    }

    public void Recalculate() => Check(fz_recalc(Handle), "fz_recalc");

    public CellValue Get(CellRef cell)
    {
        byte kind, error;
        double number;
        byte* text;
        nuint len;
        Check(fz_get(Handle, cell.Sheet, cell.Row, cell.Col, &kind, &number, &text, &len, &error), "fz_get");
        return kind switch
        {
            (byte)CellKind.Number => CellValue.Num(number),
            (byte)CellKind.Text => CellValue.Str(Encoding.UTF8.GetString(text, checked((int)len))),
            (byte)CellKind.Bool => CellValue.Bool(number != 0),
            (byte)CellKind.Error => CellValue.Err((ErrorKind)error),
            _ => CellValue.Empty,
        };
    }

    byte[] _kinds = [];
    double[] _numbers = [];

    /// <summary>Kinds and numbers come in one call; a text value is fetched with fz_get (the interface's split).</summary>
    public void ReadRange(int sheet, int row, int col, int rows, int cols, Span<CellValue> into)
    {
        int n = rows * cols;
        if (into.Length < n) throw new ArgumentException("buffer too small", nameof(into));
        if (_kinds.Length < n) { _kinds = new byte[n]; _numbers = new double[n]; }
        fixed (byte* k = _kinds) fixed (double* x = _numbers) Check(fz_read_range(Handle, sheet, row, col, rows, cols, k, x), "fz_read_range");
        for (int i = 0; i < n; i++)
        {
            into[i] = _kinds[i] switch
            {
                (byte)CellKind.Number => CellValue.Num(_numbers[i]),
                (byte)CellKind.Text => Get(new CellRef(sheet, row + i / cols, col + i % cols)),
                (byte)CellKind.Bool => CellValue.Bool(_numbers[i] != 0),
                // for an error the number is the ErrorKind byte
                (byte)CellKind.Error => CellValue.Err((ErrorKind)(byte)_numbers[i]),
                _ => CellValue.Empty,
            };
        }
    }

    public bool Computes(CellRef cell)
    {
        int rc = fz_computes(Handle, cell.Sheet, cell.Row, cell.Col);
        Check(rc, "fz_computes");
        return rc == 1;
    }

    public void Dispose()
    {
        if (_e != 0) { fz_free(_e); _e = 0; }
    }
}
