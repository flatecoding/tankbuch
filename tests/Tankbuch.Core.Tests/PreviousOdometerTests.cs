using Tankbuch.Core.Models;
using Tankbuch.Core.Statistics;

namespace Tankbuch.Core.Tests;

public sealed class PreviousOdometerTests
{
    private static FuelEntry Entry(int month, int day, int km) => new() { Date = new DateTime(2026, month, day), OdometerKm = km };

    private static readonly FuelEntry[] Entries = [Entry(1, 10, 1000), Entry(3, 5, 2000), Entry(11, 20, 9000)];

    [Theory]
    [InlineData(2, 1, 1500, 1000)] // nachgetragen: spätere, höhere Stände zählen nicht
    [InlineData(12, 1, 9500, 9000)]
    [InlineData(3, 5, 2100, 2000)] // selber Tag, später getankt
    [InlineData(3, 5, 1900, 1000)] // selber Tag, früher getankt
    public void Uses_last_entry_before_the_date(int month, int day, int km, int expected)
    {
        Assert.Equal(expected, FuelStatistics.PreviousOdometer(Entries, new DateTime(2026, month, day), km));
    }

    [Fact]
    public void Is_null_without_earlier_entry()
    {
        Assert.Null(FuelStatistics.PreviousOdometer(Entries, new DateTime(2026, 1, 1), 500));
    }
}
