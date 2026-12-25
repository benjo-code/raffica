#:property PublishAot=false

// Draws the 16 and 24 px app icons by hand (milestone 1.3.1, spec 2026-12-09-shell-redesign-b1-design.md, section 4.4).
//   dotnet run tools/icons-small.cs -- generate --out <dir>   writes the eight PNGs (four apps, two sizes) and an enlarged sheet.png to <dir>
//   dotnet run tools/icons-small.cs -- apply                  writes the PDF, Write and Sheets PNGs into Docs/design/icons/linux/hicolor and the
//                                                             16 and 24 px entries of their .ico files (every other entry stays byte-identical)
//   dotnet run tools/icons-small.cs -- --check                makes the files in memory and fails (exit 1) when a committed file differs
// Run from the repository root (--root <dir> names another one). The tool never uses the network.
//
// Each size has its own drawing, not a downscale of the 1024 px master: no streaks, larger letters, and every horizontal edge (cap
// line, x-height, baseline, bars) on a whole pixel. The letters are drawn upright in pixel units and then slanted by 0.25 about the
// baseline, so only the slanted sides of the stems carry grey pixels. Coverage comes from 16 x 16 samples per pixel. The PNGs hold
// their pixels in stored (uncompressed) deflate blocks and no time chunk, so every run on every system writes the same bytes.
// Slides is generated but not applied: its app does not exist yet. `Sl` can still read as `SI` at 16 px.

using System.Buffers.Binary;
using System.Text;

var root = ".";
string? verb = null;
string? outDir = null;
for (var i = 0; i < args.Length; i++)
{
    switch (args[i])
    {
        case "--root" when i + 1 < args.Length:
            root = args[++i];
            break;
        case "--out" when i + 1 < args.Length:
            outDir = args[++i];
            break;
        case "--check" or "check":
            verb = "check";
            break;
        case "generate" or "apply":
            verb = args[i];
            break;
        default:
            return Usage();
    }
}

if (verb is null || (verb == "generate") != (outDir is not null))
{
    return Usage();
}

var apps = new Dictionary<string, (string Brand, string Mono)>
{
    ["write"] = ("#1D4F91", "Wr"),
    ["sheets"] = ("#1E6B47", "Sh"),
    ["pdf"] = ("#5E1A3E", "Pd"),
    ["slides"] = ("#A3420F", "Sl"),
};
int[] sizes = [24, 16];

// The apps that exist, with the project whose Assets folder holds the .ico.
var packaged = new Dictionary<string, string> { ["pdf"] = "Raffica.Pdf", ["write"] = "Raffica.Write", ["sheets"] = "Raffica.Sheets" };

if (verb == "generate")
{
    Directory.CreateDirectory(outDir!);
    foreach (var app in apps.Keys)
    {
        foreach (var size in sizes)
        {
            File.WriteAllBytes(Path.Combine(outDir!, $"{app}-{size}.png"), Png.Encode(size, size, Icons.Render(apps[app], size)));
        }
    }

    File.WriteAllBytes(Path.Combine(outDir!, "sheet.png"), Icons.Sheet(apps, sizes));
    Console.WriteLine($"written to {outDir}");
    return 0;
}

// The files the packaging reads: path and expected bytes.
var expected = new List<(string Path, byte[] Bytes)>();
foreach (var (app, project) in packaged)
{
    foreach (var size in sizes)
    {
        var png = Png.Encode(size, size, Icons.Render(apps[app], size));
        expected.Add((Path.Combine(root, "Docs", "design", "icons", "linux", "hicolor", $"{size}x{size}", "apps", $"raffica-{app}.png"), png));
    }

    var ico = Path.Combine(root, "src", project, "Assets", $"raffica-{app}.ico");
    if (!File.Exists(ico))
    {
        Console.Error.WriteLine($"missing {ico} (run from the repository root)");
        return 2;
    }

    var replacements = sizes.ToDictionary(s => s, s => Png.Encode(s, s, Icons.Render(apps[app], s)));
    expected.Add((ico, IcoFile.Replace(File.ReadAllBytes(ico), replacements)));
}

if (verb == "apply")
{
    foreach (var (path, bytes) in expected)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, bytes);
        Console.WriteLine($"wrote {Path.GetRelativePath(root, path)}");
    }

    return 0;
}

var stale = expected.Where(e => !File.Exists(e.Path) || !File.ReadAllBytes(e.Path).AsSpan().SequenceEqual(e.Bytes)).ToList();
foreach (var (path, _) in stale)
{
    Console.Error.WriteLine($"{Path.GetRelativePath(root, path)}: not what tools/icons-small.cs makes (run it with apply)");
}

if (stale.Count == 0)
{
    Console.WriteLine($"the {expected.Count} small icon files are up to date");
}

return stale.Count == 0 ? 0 : 1;

static int Usage()
{
    Console.Error.WriteLine("usage: dotnet run tools/icons-small.cs -- generate --out <dir> | apply | --check  [--root <dir>]");
    return 2;
}

/// <summary>A point test in pixel units: true when (x, y) lies inside the shape.</summary>
internal delegate bool Shape(double x, double y);

/// <summary>The metrics of one size: square, its radius, cap line, baseline, x-height line, stem width, bar thickness, slant, letter gap.</summary>
internal sealed record Metrics(double[] Square, double Radius, double T, double B, double X, double Sw, double Bt, double S, double Gap)
{
    /// <summary>The 24 px drawing (the larger letter set): cap height 10 px in the 22 px square.</summary>
    public bool Big => T == 7;
}

internal static class Icons
{
    private static readonly byte[] Letter = Hex("#F7F7F5");

    private static readonly Dictionary<int, Metrics> s_sizes = new()
    {
        [24] = new([1, 1, 23, 23], 5, T: 7, B: 17, X: 9, Sw: 2.5, Bt: 2, S: 0.25, Gap: 0.5),
        [16] = new([0, 0, 16, 16], 3.5, T: 4, B: 12, X: 6, Sw: 2, Bt: 2, S: 0.25, Gap: 0.35),
    };

    /// <summary>The icon of one app at one size as RGBA, row by row.</summary>
    public static byte[] Render((string Brand, string Mono) app, int size, int samples = 16)
    {
        var m = s_sizes[size];
        var (square, letters) = Drawing(app.Mono, m);
        var brand = Hex(app.Brand);
        var px = new byte[size * size * 4];
        for (var y = 0; y < size; y++)
        {
            for (var x = 0; x < size; x++)
            {
                long r = 0, g = 0, b = 0, covered = 0;
                for (var j = 0; j < samples; j++)
                {
                    for (var i = 0; i < samples; i++)
                    {
                        double sx = x + ((i + 0.5) / samples), sy = y + ((j + 0.5) / samples);
                        if (!square(sx, sy))
                        {
                            continue;
                        }

                        var c = letters(sx, sy) ? Letter : brand;
                        r += c[0];
                        g += c[1];
                        b += c[2];
                        covered++;
                    }
                }

                var o = ((y * size) + x) * 4;
                if (covered > 0)
                {
                    px[o] = Round((double)r / covered);
                    px[o + 1] = Round((double)g / covered);
                    px[o + 2] = Round((double)b / covered);
                }

                px[o + 3] = Round((double)covered / (samples * samples) * 255);
            }
        }

        return px;
    }

    /// <summary>A contact sheet: per size a row of the four apps enlarged 12 times on the light board, and each at 1:1 below it.</summary>
    public static byte[] Sheet(Dictionary<string, (string Brand, string Mono)> apps, int[] sizes)
    {
        const int K = 12, Pad = 16;
        int width = (apps.Count * ((24 * K) + Pad)) + Pad, height = (sizes.Length * ((24 * K) + 24 + (2 * Pad))) + Pad;
        var sheet = new byte[width * height * 4];
        Array.Fill(sheet, (byte)255);
        byte[] board = [232, 229, 223];
        for (var row = 0; row < sizes.Length; row++)
        {
            var col = 0;
            foreach (var app in apps.Values)
            {
                var size = sizes[row];
                var px = Render(app, size);
                int x0 = Pad + (col * ((24 * K) + Pad)), y0 = Pad + (row * ((24 * K) + 24 + (2 * Pad)));
                for (var y = 0; y < size * K; y++)
                {
                    for (var x = 0; x < size * K; x++)
                    {
                        var s = (((y / K) * size) + (x / K)) * 4;
                        var d = (((y0 + y) * width) + x0 + x) * 4;
                        for (var c = 0; c < 3; c++)
                        {
                            sheet[d + c] = Blend(px[s + c], board[c], px[s + 3]);
                        }
                    }
                }

                for (var y = 0; y < size; y++)
                {
                    for (var x = 0; x < size; x++)
                    {
                        var s = ((y * size) + x) * 4;
                        var d = (((y0 + (24 * K) + Pad + y) * width) + x0 + x) * 4;
                        for (var c = 0; c < 3; c++)
                        {
                            sheet[d + c] = Blend(px[s + c], sheet[d + c], px[s + 3]);
                        }
                    }
                }

                col++;
            }
        }

        return Png.Encode(width, height, sheet);
    }

    private static (Shape Square, Shape Letters) Drawing(string mono, Metrics m)
    {
        var g1 = Glyph(mono[0], m);
        var g2 = Glyph(mono[1], m);
        var span = g1.W + m.Gap + g2.W + (m.S * (m.B - m.T));
        var x0 = Math.Floor((((m.Square[0] + m.Square[2] - span) / 2) * 4) + 0.5) / 4;
        bool Letters(double x, double y)
        {
            var ux = x - x0 - (m.S * (m.B - y));
            return g1.F(ux, y) || g2.F(ux - g1.W - m.Gap, y);
        }

        return (RoundRect(m.Square[0], m.Square[1], m.Square[2], m.Square[3], [m.Radius, m.Radius, m.Radius, m.Radius]), Letters);
    }

    // The glyphs in upright letter space, each starting at x = 0: width and shape.
    private static (double W, Shape F) Glyph(char letter, Metrics m)
    {
        var big = m.Big;
        switch (letter)
        {
            case 'W':
            {
                var w = big ? 10.6 : 8.4;
                var a = w / 12;
                double t = m.T, b = m.B;
                double[][] p =
                [
                    [0, t], [2.6, t], [3.3, b - 3], [4.7, t + 3.4], [6, t + 2], [7.3, t + 3.4], [8.7, b - 3], [9.4, t], [12, t], [11, b],
                    [8.4, b], [6, b - 4.2], [3.6, b], [1, b],
                ];
                return (w, Polygon(p.Select(q => new[] { q[0] * a, q[1] }).ToArray()));
            }

            case 'r':
            {
                var w = big ? 5 : 3.9;
                return (w, Union([Rect(0, m.X, m.Sw, m.B), RoundRect(0, m.X, w, m.X + m.Bt, [m.Bt, 0, 0, 0])], []));
            }

            case 'S':
            {
                var w = big ? 6.6 : 5.3;
                var mid = (m.T + m.B) / 2;
                var r = big ? 2.6 : 2;
                var midT = Math.Floor(mid - (m.Bt / 2));
                var midB = midT + m.Bt;
                return (w, Union(
                    [RoundRect(0, m.T, w, midB, [r, r, 0, r]), RoundRect(0, midT, w, m.B, [0, r, r, r])],
                    [Rect(m.Sw, m.T + m.Bt, w + 1, midT), Rect(-1, midB, w - m.Sw, m.B - m.Bt)]));
            }

            case 'h':
            {
                var w = big ? 7 : 6;
                var r = big ? 2.6 : 2;
                return (w, Union(
                    [Rect(0, m.T, m.Sw, m.B), RoundRect(0, m.X, w, m.B, [0, r, 0, 0])],
                    [RoundRect(m.Sw, m.X + m.Bt, w - m.Sw, m.B + 1, [big ? 1 : 0.6, 0, 0, 0])]));
            }

            case 'P':
            {
                var w = big ? 7 : 5.6;
                var bowlB = big ? m.T + 6 : m.T + 5;
                var r = big ? 2.6 : 2;
                var ri = big ? 1 : 0.6;
                return (w, Union(
                    [Rect(0, m.T, m.Sw, m.B), RoundRect(0, m.T, w, bowlB, [0, r, r, 0])],
                    [RoundRect(m.Sw, m.T + m.Bt, w - m.Sw, bowlB - m.Bt, [0, ri, ri, 0])]));
            }

            case 'd':
            {
                var w = big ? 6.6 : 5.4;
                var r = big ? 2.6 : 2;
                var ri = big ? 1 : 0.6;
                return (w, Union(
                    [Rect(w - m.Sw, m.T, w, m.B), RoundRect(0, m.X, w, m.B, [r, 0, 0, r])],
                    [RoundRect(m.Sw, m.X + m.Bt, w - m.Sw, m.B - m.Bt, [ri, 0, 0, ri])]));
            }

            case 'l':
                return (m.Sw, Rect(0, m.T, m.Sw, m.B));

            default:
                throw new ArgumentOutOfRangeException(nameof(letter), letter, "no drawing for this letter");
        }
    }

    private static Shape Rect(double x0, double y0, double x1, double y1) => (x, y) => x >= x0 && x < x1 && y >= y0 && y < y1;

    // Corner radii top left, top right, bottom right, bottom left; 0 is a square corner.
    private static Shape RoundRect(double x0, double y0, double x1, double y1, double[] radii)
    {
        double tl = radii[0], tr = radii[1], br = radii[2], bl = radii[3];
        return (x, y) =>
        {
            if (!(x >= x0 && x < x1 && y >= y0 && y < y1))
            {
                return false;
            }

            static bool InCircle(double x, double y, double cx, double cy, double r) => ((x - cx) * (x - cx)) + ((y - cy) * (y - cy)) <= r * r;
            if (tl != 0 && x < x0 + tl && y < y0 + tl)
            {
                return InCircle(x, y, x0 + tl, y0 + tl, tl);
            }

            if (tr != 0 && x > x1 - tr && y < y0 + tr)
            {
                return InCircle(x, y, x1 - tr, y0 + tr, tr);
            }

            if (br != 0 && x > x1 - br && y > y1 - br)
            {
                return InCircle(x, y, x1 - br, y1 - br, br);
            }

            if (bl != 0 && x < x0 + bl && y > y1 - bl)
            {
                return InCircle(x, y, x0 + bl, y1 - bl, bl);
            }

            return true;
        };
    }

    // Even-odd rule.
    private static Shape Polygon(double[][] points) => (x, y) =>
    {
        var inside = false;
        for (int i = 0, j = points.Length - 1; i < points.Length; j = i++)
        {
            double xi = points[i][0], yi = points[i][1], xj = points[j][0], yj = points[j][1];
            if ((yi > y) != (yj > y) && x < (((xj - xi) * (y - yi)) / (yj - yi)) + xi)
            {
                inside = !inside;
            }
        }

        return inside;
    };

    private static Shape Union(Shape[] add, Shape[] subtract) => (x, y) => add.Any(f => f(x, y)) && !subtract.Any(f => f(x, y));

    // Half up, as the canvas generator (JavaScript Math.round) did; every value here is positive.
    private static byte Round(double v) => (byte)Math.Floor(v + 0.5);

    private static byte Blend(byte top, byte under, byte alpha) => Round((top * (alpha / 255.0)) + (under * (1 - (alpha / 255.0))));

    private static byte[] Hex(string hex) => [Convert.ToByte(hex[1..3], 16), Convert.ToByte(hex[3..5], 16), Convert.ToByte(hex[5..7], 16)];
}

/// <summary>A minimal RGBA PNG writer: IHDR, one IDAT of stored deflate blocks, IEND. No time chunk, so the bytes depend on the pixels only.</summary>
internal static class Png
{
    private static readonly uint[] s_crcTable = MakeCrcTable();

    public static byte[] Encode(int width, int height, byte[] rgba)
    {
        var raw = new byte[((width * 4) + 1) * height];
        for (var y = 0; y < height; y++)
        {
            Buffer.BlockCopy(rgba, y * width * 4, raw, (y * ((width * 4) + 1)) + 1, width * 4);
        }

        var ihdr = new byte[13];
        BinaryPrimitives.WriteUInt32BigEndian(ihdr, (uint)width);
        BinaryPrimitives.WriteUInt32BigEndian(ihdr.AsSpan(4), (uint)height);
        ihdr[8] = 8;
        ihdr[9] = 6;

        using var output = new MemoryStream();
        output.Write([137, 80, 78, 71, 13, 10, 26, 10]);
        Chunk(output, "IHDR", ihdr);
        Chunk(output, "IDAT", StoredZlib(raw));
        Chunk(output, "IEND", []);
        return output.ToArray();
    }

    private static byte[] StoredZlib(byte[] data)
    {
        using var z = new MemoryStream();
        z.WriteByte(0x78);
        z.WriteByte(0x01);
        var offset = 0;
        do
        {
            var length = Math.Min(65535, data.Length - offset);
            var last = offset + length == data.Length;
            z.WriteByte(last ? (byte)1 : (byte)0);
            z.WriteByte((byte)length);
            z.WriteByte((byte)(length >> 8));
            z.WriteByte((byte)~length);
            z.WriteByte((byte)(~length >> 8));
            z.Write(data, offset, length);
            offset += length;
        }
        while (offset < data.Length);

        uint a = 1, b = 0;
        foreach (var d in data)
        {
            a = (a + d) % 65521;
            b = (b + a) % 65521;
        }

        var adler = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(adler, (b << 16) | a);
        z.Write(adler);
        return z.ToArray();
    }

    private static void Chunk(Stream output, string type, byte[] data)
    {
        var head = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(head, (uint)data.Length);
        output.Write(head);
        var typeBytes = Encoding.ASCII.GetBytes(type);
        output.Write(typeBytes);
        output.Write(data);
        var crc = 0xFFFFFFFFu;
        foreach (var b in typeBytes.Concat(data))
        {
            crc = s_crcTable[(crc ^ b) & 0xFF] ^ (crc >> 8);
        }

        BinaryPrimitives.WriteUInt32BigEndian(head, crc ^ 0xFFFFFFFFu);
        output.Write(head);
    }

    private static uint[] MakeCrcTable()
    {
        var table = new uint[256];
        for (uint n = 0; n < 256; n++)
        {
            var c = n;
            for (var k = 0; k < 8; k++)
            {
                c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            }

            table[n] = c;
        }

        return table;
    }
}

/// <summary>Replaces images of an .ico by size and keeps every other directory field and image byte as it is.</summary>
internal static class IcoFile
{
    public static byte[] Replace(byte[] ico, IReadOnlyDictionary<int, byte[]> pngBySize)
    {
        if (ico.Length < 6 || BinaryPrimitives.ReadUInt16LittleEndian(ico.AsSpan(2)) != 1)
        {
            throw new InvalidDataException("not an icon file");
        }

        int count = BinaryPrimitives.ReadUInt16LittleEndian(ico.AsSpan(4));
        var entries = new List<(byte[] Directory, byte[] Image)>();
        for (var i = 0; i < count; i++)
        {
            var e = 6 + (i * 16);
            var directory = ico.AsSpan(e, 16).ToArray();
            var size = (int)BinaryPrimitives.ReadUInt32LittleEndian(ico.AsSpan(e + 8));
            var offset = (int)BinaryPrimitives.ReadUInt32LittleEndian(ico.AsSpan(e + 12));
            var width = directory[0] == 0 ? 256 : directory[0];
            var image = pngBySize.TryGetValue(width, out var png) && directory[1] == directory[0] ? png : ico.AsSpan(offset, size).ToArray();
            entries.Add((directory, image));
        }

        using var output = new MemoryStream();
        output.Write(ico.AsSpan(0, 6));
        var next = 6 + (count * 16);
        foreach (var (directory, image) in entries)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(directory.AsSpan(8), (uint)image.Length);
            BinaryPrimitives.WriteUInt32LittleEndian(directory.AsSpan(12), (uint)next);
            output.Write(directory);
            next += image.Length;
        }

        foreach (var (_, image) in entries)
        {
            output.Write(image);
        }

        return output.ToArray();
    }
}
