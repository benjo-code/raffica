using System.Globalization;
using Raffica.Sheets.Model;
using SkiaSharp;

namespace SheetsBench;

/// <summary>A picture of a sheet, to look at what the grid draws.</summary>
internal static class Render
{
    private const float LeastScale = 0.1f;
    private const float MostScale = 8;

    public static int Picture(Options options, TextWriter output)
    {
        using var sheet = OpenSheet.Read(options.File, options.Sheet);
        var (rows, columns) = (sheet.Geometry.Rows, sheet.Geometry.Columns);
        var x = columns.Offset(Math.Min(options.At.Col, columns.Count)) - columns.Offset(Math.Min(sheet.Sheet.FrozenTo.Col, columns.Count));
        var y = rows.Offset(Math.Min(options.At.Row, rows.Count)) - rows.Offset(Math.Min(sheet.Sheet.FrozenTo.Row, rows.Count));

        using var bitmap = new SKBitmap((int)Math.Ceiling(OpenSheet.Width * options.Scale), (int)Math.Ceiling(OpenSheet.Height * options.Scale));
        using (var canvas = new SKCanvas(bitmap))
        {
            sheet.Draw(canvas, Math.Max(0, x), Math.Max(0, y), options.At, options.Scale);
        }

        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        using (var stream = File.Create(options.Out))
        {
            data.SaveTo(stream);
        }

        Samples.Say(output, $"width={bitmap.Width} height={bitmap.Height}");
        return 0;
    }

    /// <param name="File">The workbook or CSV file.</param>
    /// <param name="Out">The picture, whose name ends in .png, so that no file with data is replaced by mistake.</param>
    /// <param name="Sheet">Counted from 0; null for the active one.</param>
    /// <param name="At">The cell at the top left, which is also the selected one.</param>
    /// <param name="Scale">Pixels of the picture for each one of the view.</param>
    internal sealed record Options(string File, string Out, int? Sheet, CellRef At, float Scale)
    {
        /// <summary>Null for options that are not in their form.</summary>
        public static Options? Parse(string[] args)
        {
            string? file = null, target = null;
            int? sheet = null;
            var (at, scale) = (default(CellRef), 1.25f);
            for (var i = 0; i < args.Length; i += 2)
            {
                var value = i + 1 < args.Length ? args[i + 1] : string.Empty;
                switch (args[i])
                {
                    case "--file":
                        file = value;
                        break;
                    case "--out" when value.EndsWith(".png", StringComparison.OrdinalIgnoreCase):
                        target = value;
                        break;
                    case "--sheet" when int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var number) && number > 0:
                        sheet = number - 1;
                        break;
                    case "--at" when CellRef.TryParse(value, out var cell):
                        at = cell;
                        break;
                    case "--scale" when float.TryParse(value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var factor) && factor is >= LeastScale and <= MostScale:
                        scale = factor;
                        break;
                    default:
                        return null;
                }
            }

            return file is null || target is null ? null : new Options(file, target, sheet, at, scale);
        }
    }
}
