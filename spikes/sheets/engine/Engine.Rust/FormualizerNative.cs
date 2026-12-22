using System.Runtime.InteropServices;

namespace Engine.Rust;

/// <summary>
/// The C interface of spikes/sheets/engine/formualizer-shim (a Rust static library, linked into the Native AOT
/// executable through DirectPInvoke and NativeLibrary in EngineBench.csproj). Strings are UTF-8, pointer and length;
/// rows and columns are zero-based; kinds and error kinds are the byte values of Engine.Common's CellKind and ErrorKind.
/// Every function returns 0 for success and a negative code for a failure (-1 bad argument, -2 engine error,
/// -3 a Rust panic caught at the boundary).
/// </summary>
internal static unsafe partial class FormualizerNative
{
    internal const string Lib = "formualizer_shim";

    [LibraryImport(Lib)] internal static partial nint fz_new();
    [LibraryImport(Lib)] internal static partial void fz_free(nint engine);
    [LibraryImport(Lib)] internal static partial int fz_add_sheet(nint e, byte* name, nuint len);
    [LibraryImport(Lib)] internal static partial int fz_set_value(nint e, int sheet, int row, int col, byte kind, double number, byte* text, nuint len, byte error);
    [LibraryImport(Lib)] internal static partial int fz_set_formula(nint e, int sheet, int row, int col, byte* formula, nuint len);
    [LibraryImport(Lib)] internal static partial int fz_define_name(nint e, byte* name, nuint nlen, byte* refers, nuint rlen);
    [LibraryImport(Lib)] internal static partial int fz_end_load(nint e);
    [LibraryImport(Lib)] internal static partial int fz_recalc_all(nint e);
    [LibraryImport(Lib)] internal static partial int fz_recalc(nint e);
    /// <summary>The text of a text value is owned by the engine handle and valid until the next call on that handle; copy it at once.</summary>
    [LibraryImport(Lib)] internal static partial int fz_get(nint e, int sheet, int row, int col, byte* kind, double* number, byte** text, nuint* len, byte* error);
    [LibraryImport(Lib)] internal static partial int fz_read_range(nint e, int sheet, int row, int col, int rows, int cols, byte* kinds, double* numbers);
    /// <summary>1 computes, 0 does not (an unknown function, a parse failure or an unimplemented feature), negative an error.</summary>
    [LibraryImport(Lib)] internal static partial int fz_computes(nint e, int sheet, int row, int col);
    [LibraryImport(Lib)] internal static partial byte* fz_build_profile();
}
