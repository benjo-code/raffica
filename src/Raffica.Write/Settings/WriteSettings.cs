using System.Text.Json;
using System.Text.Json.Serialization;
using Raffica.Core.Printing;
using Raffica.Core.Settings;
using Raffica.Core.Viewing;

namespace Raffica.Write.Settings;

/// <summary>How a document is shown when its tab opens.</summary>
internal enum WriteView
{
    /// <summary>Pages with their margins on a desk, as printed.</summary>
    Page,

    /// <summary>One wide column of text without page chrome.</summary>
    Writing,
}

/// <summary>
/// The settings of the Write app beyond the shell's (theme, language, compact bar): the view and the zoom a tab opens with. The file is small, read once at
/// start and handed to the window; opening a tab reads no file. <see cref="Normalized"/> repairs a value that came from a hand-edited file.
/// </summary>
/// <param name="DefaultView">The view a new tab starts in.</param>
/// <param name="DefaultZoomMode">The zoom a new tab starts with: actual size, fit width or fit page (a free zoom is no default and is repaired to fit width).</param>
/// <param name="AuthorName">The name comments carry; empty means the app asks the first time a comment is added (never taken from the system).</param>
/// <param name="AuthorInitials">The initials that go with the name; empty means the card offers them from the name.</param>
/// <param name="Spelling">Whether the body is checked for misspelled words in the background (on by default; a measurement run keeps it off).</param>
/// <param name="LastPrinter">The printer the last print job went to (empty: the printer of the system); the print dialog starts with it.</param>
/// <param name="PrintScaling">How a page is fitted onto the paper when printing: actual size by default (Write's own default; the PDF app fits to the paper).</param>
/// <param name="DefaultAppPrompt">Whether the app may ask at start to become the default app for <c>.docx</c>.</param>
/// <param name="DefaultAppPromptSnoozedUntil">The day through which "Not now" keeps the offer away; null: no pause.</param>
/// <param name="UpdateCheck">Whether the app asks the release server for updates (on by default; the update flow reads it).</param>
internal sealed record WriteSettings(WriteView DefaultView = WriteView.Page, ZoomMode DefaultZoomMode = ZoomMode.FitWidth, string AuthorName = "", string AuthorInitials = "", bool Spelling = true, string LastPrinter = "", PrintScaling PrintScaling = PrintScaling.ActualSize, DefaultAppPromptSetting DefaultAppPrompt = DefaultAppPromptSetting.Ask, DateOnly? DefaultAppPromptSnoozedUntil = null, bool UpdateCheck = true)
{
    /// <summary>The longest author name a comment carries.</summary>
    public const int MaxAuthorNameLength = 255;

    /// <summary>The longest set of initials a comment carries (Word shows nine).</summary>
    public const int MaxAuthorInitialsLength = 9;

    public static WriteSettings Default { get; } = new();

    /// <summary>The settings with every value inside its range.</summary>
    public WriteSettings Normalized() => this with
    {
        DefaultView = Enum.IsDefined(DefaultView) ? DefaultView : WriteView.Page,
        DefaultZoomMode = DefaultZoomMode is ZoomMode.ActualSize or ZoomMode.FitWidth or ZoomMode.FitPage ? DefaultZoomMode : ZoomMode.FitWidth,
        AuthorName = CleanAuthorText(AuthorName, MaxAuthorNameLength),
        AuthorInitials = CleanAuthorText(AuthorInitials, MaxAuthorInitialsLength),
        LastPrinter = LastPrinter ?? string.Empty,
        PrintScaling = Enum.IsDefined(PrintScaling) ? PrintScaling : PrintScaling.ActualSize,
        DefaultAppPrompt = Enum.IsDefined(DefaultAppPrompt) ? DefaultAppPrompt : DefaultAppPromptSetting.Ask,
    };

    /// <summary>
    /// A name or initials as a comment may carry them: control characters, characters XML 1.0 forbids (including unpaired surrogates and U+FFFE and U+FFFF) become a space, runs of
    /// white space become one space, the result is trimmed, cut to <paramref name="max"/> UTF-16 units without splitting a surrogate pair and trimmed again. The one implementation
    /// for the settings file and the card, because the text goes into attributes of the comments part.
    /// </summary>
    internal static string CleanAuthorText(string? text, int max)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        var builder = new System.Text.StringBuilder(text.Length);
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            var valid = true;
            var width = 1;
            if (char.IsHighSurrogate(c) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
            {
                width = 2;
            }
            else if (char.IsSurrogate(c) || c is '\uFFFE' or '\uFFFF' || char.IsControl(c))
            {
                valid = false;
            }

            if (valid && width == 1 && char.IsWhiteSpace(c))
            {
                valid = false;
            }

            if (!valid)
            {
                if (builder.Length > 0 && builder[^1] != ' ')
                {
                    builder.Append(' ');
                }

                continue;
            }

            builder.Append(text, i, width);
            i += width - 1;
        }

        var cleaned = builder.ToString().Trim();
        if (cleaned.Length > max)
        {
            cleaned = char.IsHighSurrogate(cleaned[max - 1]) ? cleaned[..(max - 1)] : cleaned[..max];
        }

        return cleaned.Trim();
    }
}

/// <summary>Source-generated JSON metadata for the settings file (no reflection, Native AOT safe).</summary>
[JsonSourceGenerationOptions(
    WriteIndented = true,
    ReadCommentHandling = JsonCommentHandling.Skip,
    AllowTrailingCommas = true,
    UseStringEnumConverter = true)]
[JsonSerializable(typeof(WriteSettings))]
internal sealed partial class WriteSettingsJsonContext : JsonSerializerContext
{
}

/// <summary>
/// Reads and writes the Write settings file through Core's <c>JsonFile</c> (a missing, oversized or corrupt file gives the defaults, a corrupt one is copied to
/// <c>.bad</c> once; a write goes through a temporary file; neither method throws).
/// </summary>
internal sealed class WriteSettingsStore(string path)
{
    public string FilePath { get; } = path;

    /// <summary>Loads the settings; the result is always normalized. With <paramref name="keepBackup"/> false a corrupt file is left alone.</summary>
    public WriteSettings Load(bool keepBackup = false)
    {
        var text = JsonFile.ReadText(FilePath);
        if (text is null)
        {
            return WriteSettings.Default;
        }

        try
        {
            if (JsonSerializer.Deserialize(text, WriteSettingsJsonContext.Default.WriteSettings) is { } settings)
            {
                return settings.Normalized();
            }
        }
        catch (JsonException)
        {
            // Falls through to the backup below.
        }

        if (keepBackup)
        {
            JsonFile.KeepBackup(FilePath);
        }

        return WriteSettings.Default;
    }

    /// <summary>Writes the settings; false if that fails for a file system reason (the old file stays as it was).</summary>
    public bool TrySave(WriteSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return JsonFile.TryWrite(FilePath, JsonSerializer.Serialize(settings, WriteSettingsJsonContext.Default.WriteSettings));
    }
}
