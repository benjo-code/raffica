using Engine.Common;
using Engine.Rust;

namespace EngineBench;

/// <summary>The candidates by name. Checks and the bench only see ISheetEngine.</summary>
static class Engines
{
    public static Func<ISheetEngine>? Find(string name, out string problem)
    {
        problem = "";
        switch (name)
        {
            case "csharp":
                return () => new Engine.CSharp.CSharpEngine();
            case "formualizer":
                if (FormualizerProfile(out problem) is null) return null;
                return () => new FormualizerEngine();
            default:
                problem = $"unknown engine '{name}' (known: csharp, formualizer)";
                return null;
        }
    }

    /// <summary>Why the engine must not be timed, or null. Formualizer: the static library must be a release build.</summary>
    public static string? TimingProblem(string name)
    {
        if (name != "formualizer") return null;
        string? profile = FormualizerProfile(out var problem);
        if (profile is null) return problem;
        return profile == "release" ? null : $"the Formualizer shim is a '{profile}' build (fz_build_profile); build it with cargo build --release";
    }

    /// <summary>Whether the Formualizer shim is linked into this executable (its size then includes the Rust core).</summary>
    public static bool ShimLinked => FormualizerProfile(out _) is not null;

    /// <summary>The shim's build profile, or null when it is not linked into this executable (a JIT build, or a publish without the library).</summary>
    static string? FormualizerProfile(out string problem)
    {
        problem = "";
        try
        {
            return FormualizerEngine.BuildProfile;
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
        {
            problem = "the Formualizer candidate is not linked into this executable: it exists only in a Native AOT publish for a runtime identifier, with formualizer-shim built (cargo build --release in spikes/sheets/engine/formualizer-shim)";
            return null;
        }
    }
}
