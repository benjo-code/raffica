using Raffica.Core;
using Raffica.Core.Text;
using Raffica.Distribution.About;
using Raffica.Hosting;

namespace Raffica.Sheets;

/// <summary>The About card. Nothing of it exists before the command runs: the notices are read when the card opens and are not kept.</summary>
internal sealed partial class SheetsWindow
{
    /// <summary>Where the About card gets the notices text (a test counts the reads).</summary>
    internal Func<string> NoticesSource { get; set; } = ThirdPartyNotices.Read;

    /// <summary>Opens a confirmed address with the system (a test puts its own in).</summary>
    internal Action<Uri> AddressLauncher { get; set; } = SystemLauncher.Open;

    /// <summary>Shows the About card; the task returns when it is closed.</summary>
    internal Task ShowAboutAsync()
    {
        var notices = NoticesSource();
        return Dialogs.ShowAsync<bool>(done => AboutCard.Create(
            SheetsStrings.WindowTitle, AppInfo.Version, testBuildNote: null, notices, () => done(true), () => _ = GuardAsync(OpenProjectAddressAsync)));
    }

    // The link has closed the card: the address is shown in full before it opens, and declining brings the About card back.
    private async Task OpenProjectAddressAsync()
    {
        if (!ExternalLink.TryParse(AboutCard.ProjectAddress, out var link))
        {
            return;
        }

        if (await Dialogs.ShowAsync<bool>(done => LinkCard.Create(link, () => done(true), () => done(false))))
        {
            AddressLauncher(new Uri(link.Url));
        }
        else if (!IsClosing)
        {
            await ShowAboutAsync();
        }
    }
}
