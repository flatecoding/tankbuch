using Tankbuch.Core.Models;

namespace Tankbuch.Core.Statistics;

/// <summary>Berechnete Werte zu einem Eintrag.</summary>
/// <param name="Entry">Der Eintrag selbst.</param>
/// <param name="DistanceSincePreviousKm">Gefahrene km seit dem vorherigen Eintrag ("Reichweite seit letztem Tanken/Laden").</param>
/// <param name="ConsumptionSpanKm">km des Verbrauchsabschnitts (von vollem Eintrag zu vollem Eintrag), sonst null.</param>
/// <param name="ConsumptionPer100Km">Verbrauch l/100 km bzw. kWh/100 km – nur bei vollen Einträgen mit vollem Vorgänger.</param>
/// <param name="CostPer100Km">Kosten €/100 km für denselben Abschnitt – nur wenn alle Preise im Abschnitt bekannt sind.</param>
public sealed record EntryStatistics(
    FuelEntry Entry,
    int? DistanceSincePreviousKm,
    int? ConsumptionSpanKm,
    double? ConsumptionPer100Km,
    double? CostPer100Km,
    bool IsMissedRefuel = false);

/// <summary>Zusammenfassung über alle Einträge eines Fahrzeugs.</summary>
public sealed record VehicleTotals(
    int EntryCount,
    int? LastOdometerKm,
    int TrackedDistanceKm,
    double TotalAmount,
    double TotalCost,
    double? AverageConsumptionPer100Km,
    double? AverageCostPer100Km,
    double? AveragePricePerUnit,
    int PendingPriceCount,
    int UnknownAmountCount = 0,
    int FreeCount = 0);

public static class FuelStatistics
{
    /// <summary>Sortiert aufsteigend: zuerst nach Kilometerstand, bei Gleichstand nach Datum.</summary>
    public static List<FuelEntry> SortChronologically(IEnumerable<FuelEntry> entries) =>
        entries.OrderBy(e => e.OdometerKm).ThenBy(e => e.Date).ThenBy(e => e.UpdatedAtUnixMs).ToList();

    /// <summary>
    /// Höchster Kilometerstand vor einem Eintrag an diesem Datum, <c>null</c> ohne früheren Eintrag.
    /// Vom selben Tag zählen nur Stände bis <paramref name="odometerKm"/> (höhere gelten als später);
    /// ohne Angabe zählen alle.
    /// </summary>
    public static int? PreviousOdometer(IEnumerable<FuelEntry> others, DateTime date, int? odometerKm) =>
        others.Where(e => e.Date.Date < date.Date
                || (e.Date.Date == date.Date && (odometerKm is null || e.OdometerKm <= odometerKm)))
            .Max(e => (int?)e.OdometerKm);

    /// <summary>Berechnet für jeden Eintrag Distanz, Verbrauch und Kosten. Ergebnis ist aufsteigend sortiert.</summary>
    /// <param name="entries">Einträge eines Fahrzeugs.</param>
    /// <param name="energyType">Antrieb des Fahrzeugs – nötig, um nicht erfasste Tankungen zu erkennen.</param>
    public static List<EntryStatistics> Calculate(IEnumerable<FuelEntry> entries, EnergyType energyType)
    {
        var sorted = SortChronologically(entries);
        var result = new List<EntryStatistics>(sorted.Count);

        FuelEntry? previous = null;
        FuelEntry? lastFull = null;
        double amountSinceFull = 0;
        double costSinceFull = 0;
        var costComplete = true;
        var amountComplete = true;

        foreach (var entry in sorted)
        {
            int? distance = previous is null ? null : entry.OdometerKm - previous.OdometerKm;

            if (entry.Amount is { } amount)
            {
                amountSinceFull += amount;
            }
            else
            {
                // Menge unbekannt → Verbrauch dieses Abschnitts nicht berechenbar (Kosten schon).
                amountComplete = false;
            }
            if (entry.TotalPrice is { } total)
            {
                costSinceFull += total;
            }
            else
            {
                costComplete = false;
            }

            int? spanKm = null;
            double? consumption = null;
            double? costPer100 = null;

            if (entry.IsFull)
            {
                if (lastFull is not null && entry.OdometerKm - lastFull.OdometerKm > 0)
                {
                    spanKm = entry.OdometerKm - lastFull.OdometerKm;
                    if (amountComplete)
                    {
                        consumption = amountSinceFull / spanKm.Value * 100.0;
                    }

                    if (costComplete)
                    {
                        costPer100 = costSinceFull / spanKm.Value * 100.0;
                    }
                }

                // Neuer Startpunkt: Die Menge dieses vollen Eintrags gehört zum Abschnitt davor.
                lastFull = entry;
                amountSinceFull = 0;
                costSinceFull = 0;
                costComplete = true;
                amountComplete = true;
            }

            result.Add(new EntryStatistics(entry, distance, spanKm, consumption, costPer100,
                entry.IsMissedRefuel(energyType)));
            previous = entry;
        }

        return result;
    }

    public static VehicleTotals CalculateTotals(IReadOnlyList<EntryStatistics> stats)
    {
        if (stats.Count == 0)
        {
            return new VehicleTotals(0, null, 0, 0, 0, null, null, null, 0);
        }

        var entries = stats.Select(s => s.Entry).ToList();
        var firstOdometer = entries.Min(e => e.OdometerKm);
        var lastOdometer = entries.Max(e => e.OdometerKm);

        // Durchschnitt = Summe Menge / Summe km aller berechenbaren Abschnitte (gewichtet, nicht Mittel der Mittel)
        double consumptionKm = 0, consumptionAmount = 0, costKm = 0, costSum = 0;
        foreach (var s in stats)
        {
            if (s.ConsumptionSpanKm is not { } km)
            {
                continue;
            }

            if (s.ConsumptionPer100Km is { } per100)
            {
                consumptionKm += km;
                consumptionAmount += per100 * km / 100.0;
            }

            if (s.CostPer100Km is { } cost)
            {
                costKm += km;
                costSum += cost * km / 100.0;
            }
        }

        var priced = entries.Where(e => e.TotalPrice is not null).ToList();
        var pricedCost = priced.Sum(e => e.TotalPrice!.Value);
        // Ø Preis pro Einheit nur über Einträge mit bekannter Menge, sonst wäre er verzerrt.
        var withAmount = priced.Where(e => e.HasAmount).ToList();
        var pricedAmount = withAmount.Sum(e => e.Amount!.Value);

        return new VehicleTotals(
            EntryCount: entries.Count,
            LastOdometerKm: lastOdometer,
            TrackedDistanceKm: lastOdometer - firstOdometer,
            TotalAmount: entries.Sum(e => e.Amount ?? 0),
            TotalCost: pricedCost,
            AverageConsumptionPer100Km: consumptionKm > 0 ? consumptionAmount / consumptionKm * 100.0 : null,
            AverageCostPer100Km: costKm > 0 ? costSum / costKm * 100.0 : null,
            AveragePricePerUnit: pricedAmount > 0 ? withAmount.Sum(e => e.TotalPrice!.Value) / pricedAmount : null,
            PendingPriceCount: stats.Count(s => s.Entry.IsPricePending && !s.IsMissedRefuel),
            UnknownAmountCount: stats.Count(s => !s.Entry.HasAmount && !s.IsMissedRefuel),
            FreeCount: entries.Count(e => e.IsFree));
    }
}
