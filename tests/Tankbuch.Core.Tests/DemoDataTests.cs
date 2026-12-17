using Tankbuch.Core.Models;
using Tankbuch.Core.Data;
using Tankbuch.Core.Statistics;

namespace Tankbuch.Core.Tests;

public sealed class DemoDataTests : IDisposable
{
    private static readonly DateTime Today = new(2026, 12, 11);
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "tankbuch-tests-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public void Demo_data_is_plausible()
    {
        var (vehicles, entries) = DemoData.Create(Today);

        Assert.Equal(2, vehicles.Count);
        Assert.All(vehicles, v => Assert.True(DemoData.IsDemo(v)));
        Assert.All(entries, e => Assert.True(e.Date <= Today));

        foreach (var vehicle in vehicles)
        {
            var own = entries.Where(e => e.VehicleId == vehicle.Id).ToList();
            Assert.True(own.Count > 30);
            Assert.Contains(own, e => !e.IsFull);

            // km-Stand steigt mit dem Datum
            var ordered = own.OrderBy(e => e.Date).ToList();
            Assert.True(ordered.Zip(ordered.Skip(1)).All(p => p.Second.OdometerKm > p.First.OdometerKm));

            var totals = FuelStatistics.CalculateTotals(FuelStatistics.Calculate(own, EnergyType.Diesel));
            var expected = vehicle.EnergyType == Models.EnergyType.Elektro ? (12.0, 22.0) : (4.5, 7.5);
            Assert.InRange(totals.AverageConsumptionPer100Km!.Value, expected.Item1, expected.Item2);
        }

        Assert.Equal(2, entries.Count(e => e.IsPricePending));
        Assert.Contains(entries, e => e.IsFree && e.Amount is null && e.TotalPrice == 0);
    }

    [Fact]
    public async Task Demo_data_can_be_added_twice_and_removed()
    {
        Directory.CreateDirectory(_dir);
        var db = await TankbuchDatabase.OpenAsync(Path.Combine(_dir, "t.db"));
        await db.SaveVehicleAsync(new Models.Vehicle { Id = "own", Name = "Eigenes" });

        await db.AddDemoDataAsync(Today);
        var count = (await db.GetAllEntriesAsync()).Count;
        await db.AddDemoDataAsync(Today); // ersetzt, verdoppelt nicht

        Assert.True(await db.HasDemoDataAsync());
        Assert.Equal(count, (await db.GetAllEntriesAsync()).Count);

        await db.RemoveDemoDataAsync();
        Assert.False(await db.HasDemoDataAsync());
        Assert.Empty(await db.GetAllEntriesAsync());
        Assert.Single(await db.GetVehiclesAsync());
        await db.DisposeAsync();
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_dir, recursive: true);
        }
        catch (IOException)
        {
        }
    }
}
