using System.Buffers;
using System.Text;

namespace Raffica.Core.Distribution;

/// <summary>The <c>.desktop</c> file of an app of the suite on Linux (Desktop Entry Specification).</summary>
public static class DesktopEntry
{
    private static readonly SearchValues<char> ReservedInExec = SearchValues.Create(" \t\n\"'\\><~|&;$*?#()`");

    /// <summary>Renders the file of <paramref name="app"/> for the executable <paramref name="execPath"/>; the packaging template differs only in <c>Exec</c>.</summary>
    /// <param name="app">The app the file starts.</param>
    /// <param name="execPath">The program to start, such as the AppImage.</param>
    /// <param name="iconName">The icon name without extension.</param>
    /// <returns>The file content with LF line ends.</returns>
    public static string Render(SuiteApp app, string execPath, string iconName)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentException.ThrowIfNullOrWhiteSpace(execPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(iconName);
        RejectControlCharacters(iconName, nameof(iconName));
        return new StringBuilder()
            .Append("[Desktop Entry]\n")
            .Append("Type=Application\n")
            .Append("Name=").Append(app.ProductName).Append('\n')
            .Append("GenericName=").Append(app.GenericName).Append('\n')
            .Append("GenericName[de]=").Append(app.GenericNameDe).Append('\n')
            .Append("Comment=").Append(app.Description).Append('\n')
            .Append("Comment[de]=").Append(app.DescriptionDe).Append('\n')
            .Append("Exec=").Append(EscapeExec(execPath)).Append(" %F\n")
            .Append("Icon=").Append(iconName).Append('\n')
            .Append("Terminal=false\n")
            .Append("Categories=").Append(app.Categories).Append('\n')
            .Append("MimeType=").Append(app.MimeType).Append(";\n")
            .Append("StartupWMClass=").Append(app.ExecutableName).Append('\n')
            .ToString();
    }

    /// <summary>
    /// Escapes a program path for the <c>Exec</c> key: <c>%</c> is doubled and a path with a reserved character is put in
    /// double quotes, with <c>"</c>, <c>`</c>, <c>$</c> and <c>\</c> escaped (the backslash twice, as a string value is unescaped first).
    /// </summary>
    /// <param name="path">The path.</param>
    /// <returns>The text for <c>Exec=</c>.</returns>
    public static string EscapeExec(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        RejectControlCharacters(path, nameof(path));
        var text = path.Replace("%", "%%", StringComparison.Ordinal);
        if (text.AsSpan().IndexOfAny(ReservedInExec) < 0)
        {
            return text;
        }

        var quoted = new StringBuilder("\"");
        foreach (var c in text)
        {
            switch (c)
            {
                case '\\':
                    quoted.Append("\\\\\\\\");
                    break;
                case '"' or '`' or '$':
                    quoted.Append('\\').Append(c);
                    break;
                default:
                    quoted.Append(c);
                    break;
            }
        }

        return quoted.Append('"').ToString();
    }

    // A desktop entry is read line by line: a line break (or any control character) in a value would end the line, and the
    // rest of the name would become another key of the entry, which the quoting of Exec does not prevent.
    private static void RejectControlCharacters(string value, string parameter)
    {
        foreach (var c in value)
        {
            if (char.IsControl(c))
            {
                throw new ArgumentException("A desktop entry value cannot contain a control character.", parameter);
            }
        }
    }
}
