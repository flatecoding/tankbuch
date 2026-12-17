using SQLite;
using Tankbuch.Core.Data;
using Tankbuch.Core.Models;
using Tankbuch.Core.Statistics;
using Tankbuch.Core.Sync;

namespace Tankbuch.Core.Tests;

/// <summary>
/// Der Gesamtpreis wird gespeichert und nicht berechnet. Beispiele aus dem Papierheft:
/// Laden 41,537 kWh × 0,40 €/kWh = 16,61 €, bezahlt 16,53 €; Diesel 35,89 l × 1,589 €/l = 57,03 €.
/// </summary>
public sealed class TotalPriceTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "tankbuch-tests-" + Guid.NewGuid().ToString("N"));

    private static FuelEntry Charging() => new()
    {
        Id = "e",
        VehicleId = "v",
        OdometerKm = 1000,
        Amount = 41.537,
        PricePerUnit = 0.40,
        TotalPrice = 16.53,
    };

    [Theory]
    [InlineData(41.537, 0.40, 16.61)]
    [InlineData(35.89, 1.589, 57.03)]
    public void Suggestion_is_amount_times_price_rounded_to_cents(double amount, double price, double expected)
    {
        Assert.Equal(expected, FuelEntry.CalculateTotal(amount, price));
    }

    [Fact]
    public void Stored_total_is_kept_next_to_unit_price()
    {
        var entry = Charging();

        Assert.Equal(16.53, entry.TotalPrice);
        Assert.Equal(0.40, entry.PricePerUnit);
    }

    [Fact]
    public void Entry_without_total_is_pending()
    {
        Assert.False(Charging().IsPricePending);
        Assert.True(new FuelEntry { Amount = 41.537, PricePerUnit = 0.40 }.IsPricePending);
    }

    [Fact]
    public void Statistics_use_stored_total()
    {
        var first = new FuelEntry { VehicleId = "v", OdometerKm = 800, Amount = 30, PricePerUnit = 0.40, TotalPrice = 12.0 };
        var stats = FuelStatistics.Calculate([first, Charging()], EnergyType.Elektro);
        var totals = FuelStatistics.CalculateTotals(stats);

        Assert.Equal(12.0 + 16.53, totals.TotalCost, 2);
        Assert.Equal(16.53 / 200 * 100, stats[1].CostPer100Km!.Value, 3);
    }

    [Fact]
    public void Total_is_stored_and_synchronized()
    {
        Directory.CreateDirectory(_dir);
        var local = new SQLiteConnection(Path.Combine(_dir, "local.db"));
        var remote = new SQLiteConnection(Path.Combine(_dir, "remote.db"));
        try
        {
            DatabaseSchema.Ensure(local);
            DatabaseSchema.Ensure(remote);
            var entry = Charging();
            entry.UpdatedAtUnixMs = 10;
            local.Insert(entry);

            DatabaseMerger.Merge(local, remote);

            Assert.Equal(16.53, remote.Find<FuelEntry>("e").TotalPrice);
        }
        finally
        {
            local.Close();
            remote.Close();
        }
    }

    [Fact]
    public void Existing_entries_get_a_total_only_once()
    {
        Directory.CreateDirectory(_dir);
        var db = new SQLiteConnection(Path.Combine(_dir, "old.db"));
        try
        {
            // Datenbank im Stand vor der Spalte TotalPrice nachstellen
            DatabaseSchema.Ensure(db);
            db.Execute("ALTER TABLE entries DROP COLUMN TotalPrice");
            db.Execute("INSERT INTO entries (Id, VehicleId, Amount, PricePerUnit) VALUES ('priced', 'v', 35.89, 1.589)");
            db.Execute("INSERT INTO entries (Id, VehicleId, Amount) VALUES ('open', 'v', 20)");

            DatabaseSchema.Ensure(db);

            Assert.Equal(57.03, db.Find<FuelEntry>("priced").TotalPrice);
            Assert.Null(db.Find<FuelEntry>("open").TotalPrice);

            // Später offen mit bekanntem Preis: bleibt offen
            db.Execute("UPDATE entries SET TotalPrice = NULL WHERE Id = 'priced'");
            DatabaseSchema.Ensure(db);

            Assert.Null(db.Find<FuelEntry>("priced").TotalPrice);
        }
        finally
        {
            db.Close();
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
        }
    }
}
