#:property PublishAot=false

// Removes the TrueType hinting from a font file (milestone 1.3.1, decision "Design direction: B1 "Register, refined"").
//   dotnet run tools/font-dehint.cs -- dehint <in.ttf> <out.ttf>   writes a copy without hinting
//   dotnet run tools/font-dehint.cs -- check <file>...              exit 0 when no file carries TrueType hinting, 1 otherwise
// The tool never uses the network.
//
// Why: DirectWrite (Windows) and FreeType (Linux) run the hinting program of a TrueType font for every new glyph, size and weight.
// For the autohinted Barlow Semi Condensed of google/fonts that made the first drawing of a line of chrome text about three times
// as slow as for an unhinted face, and with it the start of Raffica PDF went over its limit; Windows and macOS take the copy, Linux the
// upstream file (FreeType hints an unhinted face itself and merged the dot of the i with its stem). The copy differs from the input only
// in that: the tables fpgm, prep and cvt are gone, every glyph has an empty instruction list, maxp has no hinting limits and head
// no longer says that instructions depend on the size or change advances. Outlines, metrics, names and every other table are
// copied byte for byte; the loca format of the input is kept. The output is deterministic (tables in tag order, 4-byte aligned).

using System.Buffers.Binary;
using System.Text;

if (args.Length == 3 && args[0] == "dehint")
{
    var output = Dehint(File.ReadAllBytes(args[1]));
    File.WriteAllBytes(args[2], output);
    Console.WriteLine($"{Path.GetFileName(args[2])}: {new FileInfo(args[1]).Length} -> {output.Length} bytes");
    return 0;
}

if (args.Length >= 2 && args[0] == "check")
{
    var failures = 0;
    foreach (var path in args[1..])
    {
        var reason = HintingIn(File.ReadAllBytes(path));
        Console.WriteLine($"{Path.GetFileName(path)}: {reason ?? "no TrueType hinting"}");
        failures += reason is null ? 0 : 1;
    }

    return failures == 0 ? 0 : 1;
}

Console.Error.WriteLine("usage: dotnet run tools/font-dehint.cs -- dehint <in.ttf> <out.ttf> | check <file>...");
return 2;

static Dictionary<string, byte[]> ReadTables(byte[] font)
{
    var tables = new Dictionary<string, byte[]>(StringComparer.Ordinal);
    var count = BinaryPrimitives.ReadUInt16BigEndian(font.AsSpan(4));
    for (var i = 0; i < count; i++)
    {
        var record = 12 + (i * 16);
        var tag = Encoding.ASCII.GetString(font, record, 4);
        var offset = (int)BinaryPrimitives.ReadUInt32BigEndian(font.AsSpan(record + 8));
        var length = (int)BinaryPrimitives.ReadUInt32BigEndian(font.AsSpan(record + 12));
        tables[tag] = font.AsSpan(offset, length).ToArray();
    }

    return tables;
}

static (bool Long, int Glyphs) LocaShape(Dictionary<string, byte[]> tables) =>
    (BinaryPrimitives.ReadInt16BigEndian(tables["head"].AsSpan(50)) == 1, BinaryPrimitives.ReadUInt16BigEndian(tables["maxp"].AsSpan(4)));

static int LocaAt(byte[] loca, bool isLong, int index) => isLong
    ? (int)BinaryPrimitives.ReadUInt32BigEndian(loca.AsSpan(index * 4))
    : BinaryPrimitives.ReadUInt16BigEndian(loca.AsSpan(index * 2)) * 2;

// The length of the component records of a composite glyph; clears the instruction flag of each when clear is set.
static int ComponentsEnd(Span<byte> glyph, bool clear, out bool hadInstructions)
{
    hadInstructions = false;
    var p = 10;
    while (true)
    {
        var flags = BinaryPrimitives.ReadUInt16BigEndian(glyph[p..]);
        hadInstructions |= (flags & 0x0100) != 0;
        if (clear)
        {
            BinaryPrimitives.WriteUInt16BigEndian(glyph[p..], (ushort)(flags & ~0x0100));
        }

        p += 4 + ((flags & 0x0001) != 0 ? 4 : 2);
        p += (flags & 0x0008) != 0 ? 2 : (flags & 0x0040) != 0 ? 4 : (flags & 0x0080) != 0 ? 8 : 0;
        if ((flags & 0x0020) == 0)
        {
            return p;
        }
    }
}

static string? HintingIn(byte[] font)
{
    var tables = ReadTables(font);
    foreach (var tag in new[] { "fpgm", "prep", "cvt " })
    {
        if (tables.ContainsKey(tag))
        {
            return $"has the table '{tag.Trim()}'";
        }
    }

    if (!tables.TryGetValue("glyf", out var glyf))
    {
        return null; // CFF outlines: no TrueType hinting program to run
    }

    var (isLong, glyphs) = LocaShape(tables);
    var loca = tables["loca"];
    for (var g = 0; g < glyphs; g++)
    {
        var start = LocaAt(loca, isLong, g);
        var end = LocaAt(loca, isLong, g + 1);
        if (end <= start)
        {
            continue;
        }

        var glyph = glyf.AsSpan(start, end - start);
        var contours = BinaryPrimitives.ReadInt16BigEndian(glyph);
        if (contours >= 0 && BinaryPrimitives.ReadUInt16BigEndian(glyph[(10 + (contours * 2))..]) != 0)
        {
            return $"glyph {g} has instructions";
        }

        if (contours < 0)
        {
            ComponentsEnd(glyph.ToArray(), clear: false, out var had);
            if (had)
            {
                return $"composite glyph {g} has instructions";
            }
        }
    }

    return null;
}

static uint Checksum(ReadOnlySpan<byte> data)
{
    uint sum = 0;
    for (var i = 0; i < data.Length; i += 4)
    {
        uint word = 0;
        for (var k = 0; k < 4; k++)
        {
            word = (word << 8) | (i + k < data.Length ? data[i + k] : 0u);
        }

        sum += word;
    }

    return sum;
}

static byte[] Dehint(byte[] font)
{
    var tables = ReadTables(font);
    if (!tables.ContainsKey("glyf"))
    {
        throw new InvalidDataException("not a TrueType-outline font (no glyf table)");
    }

    var (isLong, glyphs) = LocaShape(tables);
    var loca = tables["loca"];
    var glyf = tables["glyf"];
    var outGlyf = new MemoryStream();
    var offsets = new int[glyphs + 1];
    for (var g = 0; g < glyphs; g++)
    {
        offsets[g] = (int)outGlyf.Length;
        var start = LocaAt(loca, isLong, g);
        var end = LocaAt(loca, isLong, g + 1);
        if (end <= start)
        {
            continue;
        }

        var glyph = glyf.AsSpan(start, end - start).ToArray();
        var contours = BinaryPrimitives.ReadInt16BigEndian(glyph);
        byte[] result;
        if (contours >= 0)
        {
            var lengthAt = 10 + (contours * 2);
            var instructions = BinaryPrimitives.ReadUInt16BigEndian(glyph.AsSpan(lengthAt));
            result = new byte[glyph.Length - instructions];
            glyph.AsSpan(0, lengthAt).CopyTo(result);
            glyph.AsSpan(lengthAt + 2 + instructions).CopyTo(result.AsSpan(lengthAt + 2));
        }
        else
        {
            result = glyph.AsSpan(0, ComponentsEnd(glyph, clear: true, out _)).ToArray();
        }

        outGlyf.Write(result);
        while (outGlyf.Length % 4 != 0)
        {
            outGlyf.WriteByte(0);
        }
    }

    offsets[glyphs] = (int)outGlyf.Length;
    var newLoca = new byte[(glyphs + 1) * (isLong ? 4 : 2)];
    for (var i = 0; i <= glyphs; i++)
    {
        if (isLong)
        {
            BinaryPrimitives.WriteUInt32BigEndian(newLoca.AsSpan(i * 4), (uint)offsets[i]);
        }
        else
        {
            BinaryPrimitives.WriteUInt16BigEndian(newLoca.AsSpan(i * 2), (ushort)(offsets[i] / 2));
        }
    }

    tables["glyf"] = outGlyf.ToArray();
    tables["loca"] = newLoca;
    tables.Remove("fpgm");
    tables.Remove("prep");
    tables.Remove("cvt ");

    // maxp 1.0: maxZones (offset 14) 1, then twilight points, storage, function and instruction definitions, stack and
    // instruction size 0.
    var maxp = tables["maxp"];
    if (maxp.Length >= 32)
    {
        BinaryPrimitives.WriteUInt16BigEndian(maxp.AsSpan(14), 1);
        for (var o = 16; o <= 26; o += 2)
        {
            BinaryPrimitives.WriteUInt16BigEndian(maxp.AsSpan(o), 0);
        }
    }

    // head: flags bit 2 (instructions may depend on the size) and bit 4 (instructions may alter advances) cleared; the
    // checksum adjustment is written last.
    var head = tables["head"];
    var flagsValue = BinaryPrimitives.ReadUInt16BigEndian(head.AsSpan(16));
    BinaryPrimitives.WriteUInt16BigEndian(head.AsSpan(16), (ushort)(flagsValue & ~0x0014));
    head.AsSpan(8, 4).Clear();

    var tags = tables.Keys.OrderBy(t => t, StringComparer.Ordinal).ToList();
    var count = tags.Count;
    var selector = (int)Math.Floor(Math.Log2(count));
    var directory = new byte[12 + (count * 16)];
    BinaryPrimitives.WriteUInt32BigEndian(directory, 0x00010000);
    BinaryPrimitives.WriteUInt16BigEndian(directory.AsSpan(4), (ushort)count);
    BinaryPrimitives.WriteUInt16BigEndian(directory.AsSpan(6), (ushort)(16 << selector));
    BinaryPrimitives.WriteUInt16BigEndian(directory.AsSpan(8), (ushort)selector);
    BinaryPrimitives.WriteUInt16BigEndian(directory.AsSpan(10), (ushort)((count * 16) - (16 << selector)));

    var body = new MemoryStream();
    for (var i = 0; i < count; i++)
    {
        var data = tables[tags[i]];
        var record = 12 + (i * 16);
        Encoding.ASCII.GetBytes(tags[i]).CopyTo(directory, record);
        BinaryPrimitives.WriteUInt32BigEndian(directory.AsSpan(record + 4), Checksum(data));
        BinaryPrimitives.WriteUInt32BigEndian(directory.AsSpan(record + 8), (uint)(directory.Length + body.Length));
        BinaryPrimitives.WriteUInt32BigEndian(directory.AsSpan(record + 12), (uint)data.Length);
        body.Write(data);
        while (body.Length % 4 != 0)
        {
            body.WriteByte(0);
        }
    }

    var file = new byte[directory.Length + body.Length];
    directory.CopyTo(file, 0);
    body.ToArray().CopyTo(file, directory.Length);
    var headAt = (int)BinaryPrimitives.ReadUInt32BigEndian(directory.AsSpan(12 + (tags.IndexOf("head") * 16) + 8));
    BinaryPrimitives.WriteUInt32BigEndian(file.AsSpan(headAt + 8), 0xB1B0AFBA - Checksum(file));
    return file;
}
