using Raffica.Core.Text;

namespace Raffica.Write.Links;

/// <summary>
/// What an address typed into the Link card becomes. Blanks around it are dropped; an address that starts with <c>www.</c> and names a host gets <c>https://</c>; an address with an <c>@</c> and neither a scheme nor a slash
/// is a mail address and gets <c>mailto:</c>. Then it must pass <see cref="ExternalLink.TryParse"/>, the one gate of what Write writes and opens. Nothing else is repaired: what the gate refuses is refused.
/// </summary>
internal static class LinkAddress
{
    private const string Www = "www.";

    /// <summary>The address to write, or null when the typed text is none that Write opens.</summary>
    public static ExternalLink? Normalize(string typed)
    {
        ArgumentNullException.ThrowIfNull(typed);
        var text = typed.Trim();
        if (text.StartsWith(Www, StringComparison.OrdinalIgnoreCase))
        {
            // "www." alone, or with only punctuation behind it, names no host (the gate would take "https://www.").
            if (text.Length == Www.Length || !char.IsLetterOrDigit(text, Www.Length))
            {
                return null;
            }

            text = "https://" + text;
        }
        else if (IsBareMailAddress(text))
        {
            text = "mailto:" + text;
        }

        return ExternalLink.TryParse(text, out var link) ? link : null;
    }

    // A name, an "@" and a domain. A colon in front of the "@" is a scheme (or a drive), and a slash makes it a path: neither is turned into a mail address.
    private static bool IsBareMailAddress(string text)
    {
        var at = text.IndexOf('@', StringComparison.Ordinal);
        return at > 0 && at < text.Length - 1 && !text.AsSpan(0, at).Contains(':') && !text.Contains('/', StringComparison.Ordinal);
    }
}
