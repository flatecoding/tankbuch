using Tankbuch.Core.Resources;
namespace Tankbuch.Core.Models;

/// <summary>Antriebsart. Der Wert wird als Zahl in der Datenbank gespeichert – Reihenfolge nicht ändern.</summary>
public enum EnergyType
{
    Diesel = 0,
    Benzin = 1,
    Elektro = 2,
    Autogas = 3,
}

public static class EnergyTypeExtensions
{
    public static bool IsElectric(this EnergyType type) => type == EnergyType.Elektro;

    /// <summary>Einheit der Menge: "l" oder "kWh".</summary>
    public static string UnitSymbol(this EnergyType type) => type.IsElectric() ? "kWh" : "l";

    /// <summary>Übersetzter Name der Antriebsart für die Oberfläche.</summary>
    public static string DisplayName(this EnergyType type) => type switch
    {
        EnergyType.Diesel => Strings.EnergyDiesel,
        EnergyType.Benzin => Strings.EnergyPetrol,
        EnergyType.Elektro => Strings.EnergyElectric,
        EnergyType.Autogas => Strings.EnergyLpg,
        _ => type.ToString(),
    };
}
