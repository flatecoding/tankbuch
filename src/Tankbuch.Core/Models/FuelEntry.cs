using SQLite;

namespace Tankbuch.Core.Models;

/// <summary>Ein Tank- bzw. Ladevorgang – eine Zeile aus dem bisherigen Papierheft.</summary>
[Table("entries")]
public class FuelEntry : ISyncEntity
{
    [PrimaryKey]
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    [Indexed]
    public string VehicleId { get; set; } = string.Empty;

    /// <summary>Datum des Tankens/Ladens (nur das Datum ist relevant).</summary>
    public DateTime Date { get; set; } = DateTime.Today;

    /// <summary>Kilometerstand gesamt.</summary>
    public int OdometerKm { get; set; }

    /// <summary>
    /// Getankte Liter bzw. geladene kWh. <c>null</c> = Menge unbekannt
    /// (z. B. kostenlos bei Familie oder Freunden geladen, oder die kWh kommen erst mit der Abrechnung).
    /// </summary>
    public double? Amount { get; set; }

    /// <summary>
    /// Preis pro Liter bzw. pro kWh. <c>null</c> = Abrechnung steht noch aus
    /// (typisch beim Laden: Rechnung kommt später und wird nachgetragen).
    /// </summary>
    public double? PricePerUnit { get; set; }

    /// <summary>
    /// Tatsächlich bezahlter Gesamtbetrag – wird immer gespeichert, nicht aus Menge × Preis berechnet.
    /// Beim Erfassen schlägt die App Menge × Preis vor, der Betrag kann aber überschrieben werden
    /// (z. B. Ladeabrechnung: 41,537 kWh × 0,40 € = 16,61 €, bezahlt 16,53 €; oder Tankrabatt).
    /// <c>null</c> = Abrechnung steht noch aus.
    /// </summary>
    public double? TotalPrice { get; set; }

    /// <summary>
    /// Vollgetankt / vollgeladen. Nur zwischen zwei "vollen" Einträgen lässt sich der Verbrauch
    /// exakt berechnen; Teilbetankungen werden dem nächsten vollen Eintrag zugerechnet.
    /// </summary>
    public bool IsFull { get; set; } = true;

    /// <summary>
    /// Kostenlos geladen (z. B. bei Familie/Freunden oder an einer Gratis-Säule).
    /// Der Gesamtpreis ist dann 0 €, die Menge darf fehlen.
    /// </summary>
    public bool IsFree { get; set; }

    public string? Notes { get; set; }

    public long UpdatedAtUnixMs { get; set; }

    public bool IsDeleted { get; set; }

    [Ignore]
    public bool IsPricePending => TotalPrice is null;

    [Ignore]
    public bool HasAmount => Amount is > 0;

    /// <summary>
    /// Nicht erfasste Tankung: Platzhalter ohne Menge und Betrag, nicht voll. Er verhindert, dass für eine
    /// Lücke ein zu niedriger Verbrauch berechnet wird, und wird nie mehr nachgetragen – zählt deshalb nicht als
    /// offene Abrechnung. Beim Elektroauto nicht: Dort kann eine solche Ladung noch auf die Abrechnung warten.
    /// </summary>
    public bool IsMissedRefuel(EnergyType energyType) =>
        !energyType.IsElectric() && Amount is null && TotalPrice is null && !IsFull && !IsFree;

    /// <summary>Vorschlag für den Gesamtbetrag: Menge × Preis, auf Cent gerundet.</summary>
    public static double CalculateTotal(double amount, double pricePerUnit) =>
        Math.Round(amount * pricePerUnit, 2, MidpointRounding.AwayFromZero);
}
