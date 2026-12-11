using System.Globalization;
using Tankbuch.Core.Models;
using Tankbuch.Core.Resources;

namespace Tankbuch.Core.Tests;

public sealed class LocalizationTests
{
    [Fact]
    public void German_texts_on_german_devices_and_english_for_all_other_languages()
    {
        var before = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("de-AT");
            Assert.Equal("Benzin", EnergyType.Benzin.DisplayName());
            Assert.Equal("3 empfangen, 1 gesendet", Strings.SyncPulledPushed.Fmt(3, 1));

            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en-GB");
            Assert.Equal("Petrol", EnergyType.Benzin.DisplayName());

            // Sprache ohne Übersetzung → Englisch
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("fr-FR");
            Assert.Equal("Petrol", EnergyType.Benzin.DisplayName());
            Assert.Equal("3 received, 1 sent", Strings.SyncPulledPushed.Fmt(3, 1));
        }
        finally
        {
            CultureInfo.CurrentUICulture = before;
        }
    }
}
