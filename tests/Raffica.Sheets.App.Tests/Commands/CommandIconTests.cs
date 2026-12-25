using System.Globalization;
using Avalonia;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Raffica.Sheets;
using Raffica.Sheets.Commands;
using Xunit;

namespace Raffica.SheetsApp.Tests.Commands;

public sealed class CommandIconTests
{
    [AvaloniaFact]
    public void EveryCommandHasItsOwnIconBothLanguagesAndAReason()
    {
        Assert.Equal(17, SheetsCommandCatalog.Commands.Count);
        Assert.Equal(SheetsCommandCatalog.Commands.Count, SheetsCommandCatalog.Commands.Select(c => c.Icon).Distinct().Count());
        var none = new SheetsCommandRules(static () => false, static _ => true);
        var unwired = new SheetsCommandRules(static () => true, static _ => false);
        foreach (var command in SheetsCommandCatalog.Commands)
        {
            Assert.True(Application.Current!.TryGetResource("Raffica.Icon." + command.Icon, Application.Current.ActualThemeVariant, out var icon), command.Icon);
            Assert.IsAssignableFrom<Geometry>(icon);
            foreach (var language in new[] { "en", "de" })
            {
                var culture = CultureInfo.GetCultureInfo(language);
                Assert.False(string.IsNullOrWhiteSpace(SheetsStrings.GetIn(command.NameKey, culture)), command.Id);
                if (command.DescriptionKey is { } key)
                {
                    Assert.False(string.IsNullOrWhiteSpace(SheetsStrings.GetIn(key, culture)), key);
                }

                TestCulture.Use(language);
                foreach (var rules in new[] { none, unwired })
                {
                    Assert.Equal(rules.Allows(command.Id), rules.ReasonFor(command.Id) is null);
                    Assert.True(rules.Allows(command.Id) || rules.ReasonFor(command.Id)!.Length > 0);
                }
            }
        }
    }
}
