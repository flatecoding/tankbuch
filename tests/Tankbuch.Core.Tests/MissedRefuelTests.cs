using Tankbuch.Core.Models;
using Tankbuch.Core.Statistics;

namespace Tankbuch.Core.Tests;

public class MissedRefuelTests
{
    private static FuelEntry Full(int km, int day) => new()
    {
        VehicleId = "v", OdometerKm = km, Date = new DateTime(2024, 1, day),
        Amount = 30, PricePerUnit = 1.5, TotalPrice = 45,
    };

    private static FuelEntry Placeholder(int km, int day) => new()
    {
        VehicleId = "v", OdometerKm = km, Date = new DateTime(2024, 1, day), IsFull = false,
    };

    private static List<EntryStatistics> Sample(EnergyType type) =>
        FuelStatistics.Calculate([Full(1000, 1), Placeholder(1500, 2), Full(2000, 3), Full(2500, 4)], type);

    [Theory]
    [InlineData(EnergyType.Diesel)]
    [InlineData(EnergyType.Benzin)]
    [InlineData(EnergyType.Autogas)]
    public void Placeholder_is_not_pending_and_not_unknown(EnergyType type)
    {
        var stats = Sample(type);
        var totals = FuelStatistics.CalculateTotals(stats);
        var summary = StatisticsCalculator.Build(stats, StatisticsPeriod.All, new DateTime(2024, 2, 1)).Summary;

        Assert.True(stats[1].IsMissedRefuel);
        Assert.Equal(0, totals.PendingPriceCount);
        Assert.Equal(0, totals.UnknownAmountCount);
        Assert.Equal(0, summary.PendingPriceCount);
        Assert.Equal(0, summary.UnknownAmountCount);
    }

    [Fact]
    public void Gap_has_no_consumption_or_cost()
    {
        var stats = Sample(EnergyType.Diesel);

        Assert.Null(stats[2].ConsumptionPer100Km);
        Assert.Null(stats[2].CostPer100Km);
        Assert.Equal(6.0, stats[3].ConsumptionPer100Km!.Value, 3);
    }

    [Fact]
    public void Electric_charge_without_data_stays_pending()
    {
        var totals = FuelStatistics.CalculateTotals(Sample(EnergyType.Elektro));

        Assert.Equal(1, totals.PendingPriceCount);
        Assert.Equal(1, totals.UnknownAmountCount);
    }

    [Fact]
    public void Entry_with_amount_or_marked_full_stays_pending()
    {
        var withAmount = Placeholder(1000, 1);
        withAmount.Amount = 20;
        var full = Placeholder(1100, 2);
        full.IsFull = true;

        var totals = FuelStatistics.CalculateTotals(FuelStatistics.Calculate([withAmount, full], EnergyType.Diesel));

        Assert.Equal(2, totals.PendingPriceCount);
    }
}
