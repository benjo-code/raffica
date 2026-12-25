using Raffica.Core;
using Raffica.Core.Distribution;
using Raffica.Core.Text;
using Raffica.Core.Updates;
using Raffica.Distribution.About;
using Raffica.Hosting;

namespace Raffica.Write;

/// <summary>The About card (M4.9). Nothing of it exists before the command runs: the notices are read when the card opens and are not kept.</summary>
internal sealed partial class WriteWindow
{
    /// <summary>Where the About card gets the notices text (a test replaces it to see that it is read only then); the default reads the text embedded in the assembly.</summary>
    internal Func<string> NoticesSource { get; set; } = ThirdPartyNotices.Read;

    /// <summary>Opens a confirmed address with the system (a test puts its own in).</summary>
    internal Action<Uri> AddressLauncher { get; set; } = SystemLauncher.Open;

    /// <summary>The About card: the notices are read now, when it opens, and the task returns when the card is closed.</summary>
    internal Task ShowAboutAsync()
    {
        var notices = NoticesSource();
        return Dialogs.ShowAsync<bool>(done => AboutCard.Create(
            SuiteApp.Write.ProductName, AppInfo.Version, UpdateTrust.TestBuildNote(WriteStrings.Culture), notices, () => done(true),
            // The link closes the card first; the address is shown in full before it opens, and declining brings the About card back.
            () => _ = GuardAsync(OpenProjectAddressAsync)));
    }

    private async Task OpenProjectAddressAsync()
    {
        if (!ExternalLink.TryParse(AboutCard.ProjectAddress, out var link))
        {
            return;
        }

        if (await LinkCards.ConfirmOpenAsync(link))
        {
            AddressLauncher(new Uri(link.Url));
        }
        else if (!IsClosing)
        {
            await ShowAboutAsync();
        }
    }
}
