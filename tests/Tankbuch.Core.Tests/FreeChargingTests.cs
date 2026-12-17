using SQLite;
using Tankbuch.Core.Data;
using Tankbuch.Core.Models;
using Tankbuch.Core.Statistics;
using Tankbuch.Core.Sync;

namespace Tankbuch.Core.Tests;

/// <summary>
/// Kostenlos bei Familie/Freunden geladen: nur der Kilometerstand ist bekannt,
/// Gesamtpreis 0 €, keine kWh.
/// </summary>
public sealed class FreeChargingTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "tankbuch-tests-" + Guid.NewGuid().ToString("N"));

    private static FuelEntry Paid(int km, double kWh, double price) => new()
    {
        VehicleId = "v",
        OdometerKm = km,
        Amount = kWh,
        PricePerUnit = price,
        TotalPrice = FuelEntry.CalculateTotal(kWh, price),
    };

    private static FuelEntry Free(int km, double? kWh = null) => new()
    {
        Id = "free",
        VehicleId = "v",
        OdometerKm = km,
        Amount = kWh,
        IsFree = true,
        TotalPrice = 0,
    };

    [Fact]
    public void Free_entry_is_not_pending()
    {
        Assert.False(Free(1000).IsPricePending);
        Assert.False(Free(1000).HasAmount);
    }

    [Fact]
    public void Distance_works_without_amount()
    {
        var stats = FuelStatistics.Calculate([Paid(1000, 40, 0.40), Free(1250)], EnergyType.Elektro);

        Assert.Equal(250, stats[1].DistanceSincePreviousKm);
    }

    [Fact]
    public void Unknown_amount_hides_consumption_but_keeps_cost()
    {
        // 1000 → 1200 kostenlos ohne kWh, 1200 → 1500 bezahlt
        var stats = FuelStatistics.Calculate([Paid(1000, 40, 0.40), Free(1200), Paid(1500, 45, 0.40)], EnergyType.Elektro);

        Assert.Null(stats[1].ConsumptionPer100Km);
        Assert.Equal(0.0, stats[1].CostPer100Km!.Value, 3);
        Assert.Equal(15.0, stats[2].ConsumptionPer100Km!.Value, 3);     // 45 kWh / 300 km

        var totals = FuelStatistics.CalculateTotals(stats);
        Assert.Equal(15.0, totals.AverageConsumptionPer100Km!.Value, 3); // nur der vollständige Abschnitt
        Assert.Equal(18.0 / 500 * 100, totals.AverageCostPer100Km!.Value, 3); // 0 € + 18 € auf 500 km
        Assert.Equal(1, totals.UnknownAmountCount);
        Assert.Equal(1, totals.FreeCount);
        Assert.Equal(0, totals.PendingPriceCount);
        Assert.Equal(0.40, totals.AveragePricePerUnit!.Value, 3);       // ohne die Ladung ohne kWh
    }

    [Fact]
    public void Free_entry_with_known_amount_counts_for_consumption()
    {
        var stats = FuelStatistics.Calculate([Paid(1000, 40, 0.40), Free(1200, 30)], EnergyType.Elektro);

        Assert.Equal(15.0, stats[1].ConsumptionPer100Km!.Value, 3);
    }

    [Fact]
    public void Pending_bill_without_amount_is_pending_and_unknown()
    {
        // kWh und Betrag kommen erst mit der Abrechnung
        var pending = new FuelEntry { VehicleId = "v", OdometerKm = 1200 };
        var stats = FuelStatistics.Calculate([Paid(1000, 40, 0.40), pending, Paid(1500, 45, 0.40)], EnergyType.Elektro);

        Assert.True(pending.IsPricePending);
        Assert.Null(stats[1].ConsumptionPer100Km);
        Assert.Null(stats[1].CostPer100Km);
        Assert.Equal(15.0, stats[2].ConsumptionPer100Km!.Value, 3);

        var totals = FuelStatistics.CalculateTotals(stats);
        Assert.Equal(1, totals.PendingPriceCount);
        Assert.Equal(1, totals.UnknownAmountCount);
        Assert.Equal(0, totals.FreeCount);
        Assert.Equal(15.0, totals.AverageConsumptionPer100Km!.Value, 3);
        Assert.Equal(18.0 / 300 * 100, totals.AverageCostPer100Km!.Value, 3); // nur der vollständige Abschnitt
    }

    [Fact]
    public void Report_counts_free_and_unknown_amount()
    {
        var stats = FuelStatistics.Calculate([Paid(1000, 40, 0.40), Free(1200), Paid(1500, 45, 0.40)], EnergyType.Elektro);

        var summary = StatisticsCalculator.Build(stats, StatisticsPeriod.All, new DateTime(2026, 12, 13)).Summary;

        Assert.Equal(1, summary.UnknownAmountCount);
        Assert.Equal(1, summary.FreeCount);
        Assert.Equal(85, summary.TotalAmount, 3);
        Assert.NotNull(summary.AverageCostPer100Km);
    }

    [Fact]
    public void Entry_without_amount_is_stored_and_synchronized()
    {
        Directory.CreateDirectory(_dir);
        var local = new SQLiteConnection(Path.Combine(_dir, "local.db"));
        var remote = new SQLiteConnection(Path.Combine(_dir, "remote.db"));
        try
        {
            DatabaseSchema.Ensure(local);
            DatabaseSchema.Ensure(remote);
            var entry = Free(1200);
            entry.UpdatedAtUnixMs = 10;
            local.Insert(entry);

            DatabaseMerger.Merge(local, remote);

            var synced = remote.Find<FuelEntry>("free");
            Assert.Null(synced.Amount);
            Assert.True(synced.IsFree);
            Assert.Equal(0, synced.TotalPrice);
        }
        finally
        {
            local.Close();
            remote.Close();
        }
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_dir, recursive: true);
        }
        catch (IOException)
        {
            // auch DirectoryNotFoundException: Verzeichnis wurde nie angelegt
        }
    }
}
