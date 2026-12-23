namespace SheetsCorpus;

/// <summary>A minimal option parser: named values, switches and a fixed number of positional arguments.</summary>
internal sealed class Options
{
    private readonly Dictionary<string, string> _values = new(StringComparer.Ordinal);
    private readonly HashSet<string> _switches = new(StringComparer.Ordinal);

    public List<string> Positional { get; } = [];

    public string? Value(string name) => _values.GetValueOrDefault(name);

    public bool Has(string name) => _switches.Contains(name);

    public static bool TryParse(string[] args, string[] valueNames, string[] switchNames, int positional, out Options options, out string? problem)
    {
        options = new Options();
        problem = null;
        for (var i = 0; i < args.Length; i++)
        {
            var arg = args[i];
            if (valueNames.Contains(arg, StringComparer.Ordinal))
            {
                if (i + 1 >= args.Length)
                {
                    problem = $"{arg} needs a value";
                    return false;
                }

                options._values[arg] = args[++i];
            }
            else if (switchNames.Contains(arg, StringComparer.Ordinal))
            {
                options._switches.Add(arg);
            }
            else if (!arg.StartsWith("--", StringComparison.Ordinal) && options.Positional.Count < positional)
            {
                options.Positional.Add(arg);
            }
            else
            {
                problem = $"unexpected argument '{arg}'";
                return false;
            }
        }

        if (options.Positional.Count != positional)
        {
            problem = "a file argument is missing";
            return false;
        }

        return true;
    }
}
