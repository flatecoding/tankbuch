using Tankbuch.Core.Models;
using Tankbuch.Core.Statistics;

namespace Tankbuch.Core.Tests;

public class FuelStatisticsTests
{
    private static FuelEntry Entry(int km, double amount, double? price = 1.5, bool full = true, int day = 1) => new()
    {
        VehicleId = "v",
        OdometerKm = km,
        Amount = amount,
        PricePerUnit = price,
        TotalPrice = price is { } p ? FuelEntry.CalculateTotal(amount, p) : null,
        IsFull = full,
        Date = new DateTime(2026, 1, day),
    };

    [Fact]
    public void Distance_is_difference_to_previous_entry()
    {
        var stats = FuelStatistics.Calculate([Entry(1500, 40, day: 2), Entry(1000, 40, day: 1)], EnergyType.Diesel);

        Assert.Null(stats[0].DistanceSincePreviousKm);
        Assert.Equal(500, stats[1].DistanceSincePreviousKm);
    }

    [Fact]
    public void Consumption_between_two_full_entries()
    {
        var stats = FuelStatistics.Calculate([Entry(1000, 40), Entry(1500, 30, price: 2.0)], EnergyType.Diesel);

        Assert.Null(stats[0].ConsumptionPer100Km);
        Assert.Equal(6.0, stats[1].ConsumptionPer100Km!.Value, 3);   // 30 l / 500 km
        Assert.Equal(12.0, stats[1].CostPer100Km!.Value, 3);         // 60 € / 500 km
    }

    [Fact]
    public void Partial_fill_is_added_to_next_full_span()
    {
        var stats = FuelStatistics.Calculate([
            Entry(1000, 40),
            Entry(1200, 10, full: false),
            Entry(1500, 20),
        ], EnergyType.Diesel);

        Assert.Null(stats[1].ConsumptionPer100Km);
        Assert.Equal(6.0, stats[2].ConsumptionPer100Km!.Value, 3);   // (10 + 20) / 500 km
        Assert.Equal(500, stats[2].ConsumptionSpanKm);
    }

    [Fact]
    public void Pending_price_hides_cost_but_not_consumption()
    {
        var stats = FuelStatistics.Calculate([Entry(1000, 40), Entry(1300, 18, price: null)], EnergyType.Diesel);

        Assert.Equal(6.0, stats[1].ConsumptionPer100Km!.Value, 3);
        Assert.Null(stats[1].CostPer100Km);

        var totals = FuelStatistics.CalculateTotals(stats);
        Assert.Equal(1, totals.PendingPriceCount);
        Assert.Equal(60.0, totals.TotalCost, 2);
    }

    [Fact]
    public void Totals_weight_average_by_distance()
    {
        var stats = FuelStatistics.Calculate([
            Entry(0, 10),
            Entry(100, 10),     // 10 l/100 km über 100 km
            Entry(1100, 50),    // 5 l/100 km über 1000 km
        ], EnergyType.Diesel);

        var totals = FuelStatistics.CalculateTotals(stats);

        Assert.Equal(60.0 / 1100 * 100, totals.AverageConsumptionPer100Km!.Value, 3);
        Assert.Equal(1100, totals.TrackedDistanceKm);
        Assert.Equal(1100, totals.LastOdometerKm);
    }
}
