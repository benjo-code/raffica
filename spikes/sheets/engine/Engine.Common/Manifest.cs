using System.Text.Json;

namespace Engine.Common;

public readonly record struct ManifestCell(string Sheet, string Cell, int Dependents);

public readonly record struct ManifestViewport(string Sheet, int Row, int Col, int Rows, int Cols);

/// <summary>The parts of the generator's manifest.json the engine spike reads (JsonDocument, no reflection: AOT).</summary>
public sealed class Manifest
{
    public required ManifestCell EditFew { get; init; }
    public required ManifestCell EditMany { get; init; }
    public required ManifestViewport Viewport { get; init; }
    /// <summary>"Calc!L2" and the like: the volatile cells and every cell depending on one.</summary>
    public required HashSet<string> VolatileCone { get; init; }
    /// <summary>Anchor ("V2", sheet Calc) to (rows, cols).</summary>
    public required Dictionary<string, (int Rows, int Cols)> Spills { get; init; }

    public static Manifest Load(string path)
    {
        using var doc = JsonDocument.Parse(File.ReadAllBytes(path));
        var root = doc.RootElement;
        static ManifestCell Cell(JsonElement e) => new(e.GetProperty("sheet").GetString()!, e.GetProperty("cell").GetString()!, e.GetProperty("dependents").GetInt32());
        var vp = root.GetProperty("viewport");
        var spills = new Dictionary<string, (int, int)>(StringComparer.Ordinal);
        foreach (var p in root.GetProperty("spills").EnumerateObject())
        {
            var parts = p.Value.GetString()!.Split('x');
            spills[p.Name] = (int.Parse(parts[0]), int.Parse(parts[1]));
        }
        return new Manifest
        {
            EditFew = Cell(root.GetProperty("editFew")),
            EditMany = Cell(root.GetProperty("editMany")),
            Viewport = new(vp.GetProperty("sheet").GetString()!, vp.GetProperty("row").GetInt32(), vp.GetProperty("col").GetInt32(), vp.GetProperty("rows").GetInt32(), vp.GetProperty("cols").GetInt32()),
            VolatileCone = root.GetProperty("volatileCone").EnumerateArray().Select(e => e.GetString()!).ToHashSet(StringComparer.Ordinal),
            Spills = spills,
        };
    }
}
