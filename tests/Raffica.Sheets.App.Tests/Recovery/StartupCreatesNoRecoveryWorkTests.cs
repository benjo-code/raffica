using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Raffica.SheetsApp.Tests.Documents;
using Raffica.SheetsApp.Tests.Editing;
using Raffica.TestSupport;
using Xunit;

namespace Raffica.SheetsApp.Tests.Recovery;

/// <summary>A window in which files are opened and looked at has nothing of the recovery copies.</summary>
public sealed class StartupCreatesNoRecoveryWorkTests
{
    [AvaloniaFact]
    public async Task NothingIsThereBeforeTheFirstChange()
    {
        var clock = new ManualRecoveryClock();
        var clocks = 0;
        using var fixture = new WindowFixture();
        fixture.BeforeShow = window => window.RecoveryClockFactory = () =>
        {
            clocks++;
            return clock;
        };
        var sheet = await EditedSheet.OpenAsync(fixture, SampleFiles.Workbook(300, 3));
        var window = sheet.Window;
        sheet.GoTo("A200");
        sheet.Tab.ShowSheet(Nth(1));
        await sheet.SettleAsync();

        // An entry that is given up is no change, and a workbook without one closes without a trace.
        sheet.Type("5");
        sheet.Press(PhysicalKey.Escape);
        await window.NewWorkbookAsync();
        WindowFixture.Pump();
        window.RunCommand(Sheets.Commands.SheetsCommandIds.CloseTab);
        WindowFixture.Pump();
        Assert.Single(window.Workspace.Tabs);
        Assert.Equal((null, 0, null, null, false), (window.Autosave, clocks, window.RecoveryOfferTask, window.RecoverySweepTask, Directory.Exists(window.RecoveryFolder)));

        // The first change makes them, and no later one makes more.
        sheet.Tab.ShowSheet(Nth(0));
        await sheet.SettleAsync();
        foreach (var text in new[] { "10", "20", "30" })
        {
            sheet.Type(text);
            sheet.Press(PhysicalKey.Enter);
            await sheet.SettleAsync();
        }

        Assert.Equal((1, 1, 1), (clocks, clock.Started, window.Autosave!.TrackedCount));
        Assert.False(Directory.Exists(window.RecoveryFolder));
    }
}
