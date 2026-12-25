using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Headless;
using Raffica.Distribution;
using Raffica.Sheets;
using Raffica.SheetsApp.Tests;
using Raffica.Shell;
using Raffica.Shell.Localization;
using Xunit;
using Xunit.v3;

[assembly: AvaloniaTestApplication(typeof(TestAppBuilder))]

// The tests share process-wide state (the string languages, the application and its theme) and run on one UI thread, so one test at a time.
[assembly: CollectionBehavior(DisableTestParallelization = true)]

// Every test starts and ends in English, whatever the machine speaks and whatever an earlier test left behind.
[assembly: EnglishBeforeAndAfterEachTest]

namespace Raffica.SheetsApp.Tests;

/// <summary>The application of the headless tests: the shell styles (real Skia text shaping).</summary>
public sealed class TestApp : Application
{
    public override void Initialize() => Styles.Add(new RafficaStyles());
}

public static class TestAppBuilder
{
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<TestApp>()
            .UseSkia()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
}

/// <summary>The UI language of the app, the shell and the shared cards (the string tables default to the language of the system).</summary>
internal static class TestCulture
{
    [ModuleInitializer]
    internal static void PinEnglish() => Use("en");

    internal static void Use(string language)
    {
        var culture = CultureInfo.GetCultureInfo(language);
        ShellStrings.Culture = culture;
        SheetsStrings.Culture = culture;
        DistributionStrings.Culture = culture;
    }
}

/// <summary>Resets the string languages to English before and after each test (applied to the whole assembly).</summary>
[AttributeUsage(AttributeTargets.Assembly)]
public sealed class EnglishBeforeAndAfterEachTestAttribute : BeforeAfterTestAttribute
{
    public override void Before(MethodInfo methodUnderTest, IXunitTest test) => TestCulture.Use("en");

    public override void After(MethodInfo methodUnderTest, IXunitTest test) => TestCulture.Use("en");
}
