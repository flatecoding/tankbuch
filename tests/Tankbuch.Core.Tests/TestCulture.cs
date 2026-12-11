using System.Globalization;
using System.Runtime.CompilerServices;

namespace Tankbuch.Core.Tests;

/// <summary>Tests laufen immer auf Deutsch – unabhängig von der Sprache des Rechners.</summary>
internal static class TestCulture
{
    [ModuleInitializer]
    internal static void UseGerman()
    {
        var german = CultureInfo.GetCultureInfo("de-DE");
        CultureInfo.DefaultThreadCurrentCulture = german;
        CultureInfo.DefaultThreadCurrentUICulture = german;
        CultureInfo.CurrentCulture = german;
        CultureInfo.CurrentUICulture = german;
    }
}
