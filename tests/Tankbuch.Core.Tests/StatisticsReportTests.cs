using Tankbuch.Core.Models;
using Tankbuch.Core.Statistics;

namespace Tankbuch.Core.Tests;

public sealed class StatisticsReportTests
{
    private static readonly DateTime Today = new(2026, 12, 11);

    private static FuelEntry Entry(DateTime date, int km, double amount, double? price, bool full = true) =>
        new()
        {
            VehicleId = "v", Date = date, OdometerKm = km, Amount = amount, PricePerUnit = price, IsFull = full,
            TotalPrice = price is { } p ? FuelEntry.CalculateTotal(amount, p) : null,
        };

    private static List<EntryStatistics> Sample() => FuelStatistics.Calculate(
    [
        Entry(new DateTime(2025, 11, 20), 10_000, 40, 1.70),
        Entry(new DateTime(2026, 10, 5), 10_600, 30, 1.60),
        Entry(new DateTime(2026, 11, 2), 11_200, 36, 1.80),
        Entry(new DateTime(2026, 12, 1), 11_700, 25, null), // Abrechnung offen
    ], EnergyType.Diesel);

    [Fact]
    public void Summary_for_this_year_ignores_older_entries_but_uses_them_for_consumption()
    {
        var report = StatisticsCalculator.Build(Sample(), StatisticsPeriod.Year(2026), Today);
        var s = report.Summary;

        Assert.Equal(3, s.EntryCount);
        Assert.Equal(1_700, s.DistanceKm);
        Assert.Equal(48 + 64.8, s.TotalCost, 2);
        Assert.Equal(1, s.PendingPriceCount);
        // (30 + 36 + 25) l auf 1.700 km
        Assert.Equal(91.0 / 1_700 * 100, s.AverageConsumptionPer100Km!.Value, 6);
        // Jan bis Dez (heute) = 12 Monate
        Assert.Equal((48 + 64.8) / 12, s.AverageCostPerMonth!.Value, 6);
        Assert.Equal(1_700 / 3.0, s.AverageDistanceBetweenKm!.Value, 6);
    }

    [Fact]
    public void Monthly_costs_are_gapless_and_capped_to_twelve_months()
    {
        var report = StatisticsCalculator.Build(Sample(), StatisticsPeriod.All, Today);

        Assert.Equal(StatisticsCalculator.MaxMonths, report.MonthlyCosts.Count);
        Assert.Equal(new DateTime(2026, 1, 1), report.MonthlyCosts[0].Start);
        Assert.Equal(new DateTime(2026, 12, 1), report.MonthlyCosts[^1].Start);
        Assert.Equal(0, report.MonthlyCosts[^1].Cost); // nur offener Preis
        Assert.Equal(64.8, report.MonthlyCosts[^2].Cost, 2);
        Assert.Equal([2025, 2026], report.YearlyCosts.Select(b => b.Start.Year));
    }

    [Fact]
    public void Records_and_years()
    {
        var report = StatisticsCalculator.Build(Sample(), StatisticsPeriod.All, Today);

        Assert.Equal(1.60, report.Records.LowestPrice!.Value);
        Assert.Equal(1.80, report.Records.HighestPrice!.Value);
        Assert.Equal(600, report.Records.LongestDistance!.Value);
        Assert.Equal(new DateTime(2026, 10, 5), report.Records.LongestDistance.Date); // erster der beiden 600-km-Abschnitte
        Assert.Equal([2026, 2025], report.Years.Select(y => y.Year));
        Assert.Equal(3, report.Consumption.Count);
    }

    [Fact]
    public void Empty_period_gives_empty_report()
    {
        var report = StatisticsCalculator.Build(Sample(), StatisticsPeriod.Year(2020), Today);

        Assert.Equal(0, report.Summary.EntryCount);
        Assert.Null(report.Summary.AverageConsumptionPer100Km);
        Assert.Empty(report.YearlyCosts);
        Assert.Equal(12, report.MonthlyCosts.Count);
        Assert.All(report.MonthlyCosts, b => Assert.Equal(0, b.Cost));
    }

    [Theory]
    [InlineData(0, 47.3, 0, 50)]
    [InlineData(5.1, 7.9, 5, 8)]
    [InlineData(0, 1234, 0, 1500)]
    public void Nice_scale_rounds_outward(double min, double max, double expectedMin, double expectedMax)
    {
        var (niceMin, niceMax, step) = NiceScale.For(min, max);

        Assert.Equal(expectedMin, niceMin, 6);
        Assert.Equal(expectedMax, niceMax, 6);
        Assert.True(step > 0);
    }
}

public sealed class CustomPeriodTests
{
    [Fact]
    public void Single_month_period_counts_one_month_and_one_bucket()
    {
        var stats = FuelStatistics.Calculate(
        [
            new Models.FuelEntry { VehicleId = "v", Date = new DateTime(2026, 10, 30), OdometerKm = 1000, Amount = 40, PricePerUnit = 1.7, TotalPrice = 68.0 },
            new Models.FuelEntry { VehicleId = "v", Date = new DateTime(2026, 11, 14), OdometerKm = 1600, Amount = 36, PricePerUnit = 1.8, TotalPrice = 64.8 },
        ], EnergyType.Diesel);
        var period = new StatisticsPeriod(new DateTime(2026, 11, 1), new DateTime(2026, 11, 30));

        var report = StatisticsCalculator.Build(stats, period, new DateTime(2026, 12, 11));

        Assert.Equal(1, report.Summary.EntryCount);
        Assert.Equal(64.8, report.Summary.AverageCostPerMonth!.Value, 2);
        Assert.Single(report.MonthlyCosts);
        Assert.Equal(6.0, report.Summary.AverageConsumptionPer100Km!.Value, 6);
    }
}
