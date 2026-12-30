using Avalonia.Headless.XUnit;
using Raffica.Hosting;
using Raffica.Write.Documents;
using Raffica.Write.Proofing;
using Raffica.Write.Settings;
using Raffica.Write.Spelling;
using Xunit;

namespace Raffica.WriteApp.Tests.Spelling;

/// <summary>Start-cost guard of milestone 4.6c: a window that opens a file creates nothing of the spell check before the first sharp page, and nothing at all when the setting is off.</summary>
public sealed class StartupCreatesNoSpellingWorkTests
{
    [AvaloniaFact]
    public async Task NothingExistsBeforeTheFirstSharpPage()
    {
        using var fixture = new WindowFixture();
        var made = 0;
        var timers = new Raffica.WriteApp.Tests.Editing.ManualFieldClock();
        var folder = fixture.Folder;
        fixture.BeforeShow = window =>
        {
            window.SpellCheckerFactory = () =>
            {
                made++;
                return new SpellChecker(new UserDictionary(Path.Combine(folder, "user.txt")), new IgnoreList());
            };
            window.SpellSeams = new SpellRunnerSeams { Timers = timers };
        };
        var window = fixture.ShowWith(WriteSettings.Default with { Spelling = true });

        var tab = Assert.IsType<Opened>(await window.Flow.OpenAsync(WindowFixture.Thesis)).Tab;

        // The tab is open and its view made, but the dispatcher has not run a frame yet: no checker, no runner, no timer, no dictionary.
        Assert.Null(window.SpellOf(tab));
        Assert.Null(window.SpellCheckerIfMade);
        Assert.Equal(0, made);

        await WindowFixture.WaitAsync(() => window.ViewOf(tab) is { FirstSharpPageShown: true } && window.SpellOf(tab) is not null);

        // The runner exists from the first sharp page on, the checker with it; still no timer (the first edit makes it) and the dictionary loads only with the first lookup.
        Assert.Equal(1, made);
        Assert.NotNull(window.SpellCheckerIfMade);
        Assert.Equal(0, timers.Created);
        Assert.Null(tab.Editor);
    }

    [AvaloniaFact]
    public async Task NothingExistsWhenSpellingIsOff()
    {
        using var fixture = new WindowFixture();
        var made = 0;
        fixture.BeforeShow = window => window.SpellCheckerFactory = () =>
        {
            made++;
            return new SpellChecker(new UserDictionary(Path.Combine(fixture.Folder, "user.txt")), new IgnoreList());
        };
        var window = fixture.ShowWith(WriteSettings.Default with { Spelling = false });

        var tab = Assert.IsType<Opened>(await window.Flow.OpenAsync(WindowFixture.Thesis)).Tab;
        await WindowFixture.WaitAsync(() => window.ViewOf(tab) is { FirstSharpPageShown: true });
        WindowFixture.Pump();

        Assert.Null(window.SpellOf(tab));
        Assert.Null(window.SpellCheckerIfMade);
        Assert.Equal(0, made);
    }

    [AvaloniaTheory]
    [InlineData("--measure-startup")]
    [InlineData("--measure-typing")]
    [InlineData("--measure-comments")]
    [InlineData("--measure-review")]
    [InlineData("--measure-spell")]
    public async Task AMeasurementRunMakesNoSpellCheckEvenWithTheSettingOn(string measureSwitch)
    {
        using var fixture = new WindowFixture { MeasureSwitch = measureSwitch };
        var made = 0;
        fixture.BeforeShow = window => window.SpellCheckerFactory = () =>
        {
            made++;
            return new SpellChecker(new UserDictionary(Path.Combine(fixture.Folder, "user.txt")), new IgnoreList());
        };
        var window = fixture.ShowWith(WriteSettings.Default with { Spelling = true }, null, deferRibbon: false, WindowFixture.Thesis);

        var tab = Assert.IsType<Opened>(await window.Flow.OpenAsync(WindowFixture.Thesis)).Tab;
        await WindowFixture.WaitAsync(() => window.ViewOf(tab) is { FirstSharpPageShown: true });
        WindowFixture.Pump();

        // The same window without the switch makes a runner at this point (the next test); a measurement run never does, and the setting turned on later makes none either.
        Assert.Null(window.SpellOf(tab));
        window.ApplySpellingSetting();
        Assert.Null(window.SpellOf(tab));
        Assert.Null(window.SpellCheckerIfMade);
        Assert.Equal(0, made);
    }

    [AvaloniaFact]
    public async Task TheTypingSpellRunIsTheOneMeasurementRunWhoseWindowMakesTheCheck()
    {
        using var fixture = new WindowFixture { MeasureSwitch = "--measure-typing-spell" };
        var window = fixture.ShowWith(WriteSettings.Default with { Spelling = true }, null, deferRibbon: false, WindowFixture.Thesis);

        var tab = Assert.IsType<Opened>(await window.Flow.OpenAsync(WindowFixture.Thesis)).Tab;
        await WindowFixture.WaitAsync(() => window.ViewOf(tab) is { FirstSharpPageShown: true } && window.SpellOf(tab) is not null);

        Assert.NotNull(window.SpellOf(tab));
    }

    [AvaloniaFact]
    public async Task TheDefaultSettingsMakeTheRunnerAtTheFirstSharpPage()
    {
        using var fixture = new WindowFixture();
        var window = fixture.ShowWith(WriteSettings.Default);
        Assert.True(WriteSettings.Default.Spelling);

        var tab = Assert.IsType<Opened>(await window.Flow.OpenAsync(WindowFixture.Thesis)).Tab;
        await WindowFixture.WaitAsync(() => window.ViewOf(tab) is { FirstSharpPageShown: true } && window.SpellOf(tab) is not null);

        Assert.NotNull(window.SpellOf(tab));
    }

    [AvaloniaFact]
    public async Task ClosingATabEndsItsRunnerAndTheWindowLetsGoOfIt()
    {
        using var fixture = new WindowFixture();
        var window = fixture.ShowWith(WriteSettings.Default with { Spelling = true });
        var tab = Assert.IsType<Opened>(await window.Flow.OpenAsync(WindowFixture.Thesis)).Tab;
        await WindowFixture.WaitAsync(() => window.ViewOf(tab) is { FirstSharpPageShown: true } && window.SpellOf(tab) is not null);
        var runner = window.SpellOf(tab)!;
        var view = window.ViewOf(tab)!;

        window.Workspace.Close(tab);
        WindowFixture.Pump();

        Assert.Null(window.SpellOf(tab));

        // The view no longer lists the ended runner among those it tells about a scroll.
        var field = typeof(Raffica.Write.Viewing.PageView).GetField("ViewChanged", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        Assert.NotNull(field);
        var listeners = (field.GetValue(view) as Delegate)?.GetInvocationList() ?? [];
        Assert.DoesNotContain(listeners, d => ReferenceEquals(d.Target, runner));
    }

    [AvaloniaFact]
    public async Task TurningTheSettingOnMakesTheRunnerAndOffEndsIt()
    {
        using var fixture = new WindowFixture();
        var window = fixture.ShowWith(WriteSettings.Default with { Spelling = false });
        var tab = Assert.IsType<Opened>(await window.Flow.OpenAsync(WindowFixture.Thesis)).Tab;
        await WindowFixture.WaitAsync(() => window.ViewOf(tab) is { FirstSharpPageShown: true });
        Assert.Null(window.SpellOf(tab));

        window.Settings.SetSpelling(true);
        window.ApplySpellingSetting();
        Assert.NotNull(window.SpellOf(tab));

        window.Settings.SetSpelling(false);
        window.ApplySpellingSetting();
        Assert.Null(window.SpellOf(tab));
        await window.Settings.FlushAsync();
        Assert.False(new WriteSettingsStore(Raffica.Hosting.AppFiles.Write.AppSettingsPathFor(fixture.SettingsFile)).Load().Spelling);
    }
}
