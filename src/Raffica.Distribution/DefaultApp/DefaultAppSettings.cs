using Raffica.Core.Settings;

namespace Raffica.Distribution.DefaultApp;

/// <summary>What an app stores about the default app offer, read from its own settings.</summary>
/// <param name="Prompt">Whether the app may ask at start.</param>
/// <param name="SnoozedUntil">The day through which "Not now" keeps the card away, or <see langword="null"/>.</param>
internal sealed record DefaultAppSettings(DefaultAppPromptSetting Prompt, DateOnly? SnoozedUntil);
