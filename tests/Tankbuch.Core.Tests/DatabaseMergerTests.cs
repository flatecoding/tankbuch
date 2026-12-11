using SQLite;
using Tankbuch.Core.Data;
using Tankbuch.Core.Models;
using Tankbuch.Core.Sync;

namespace Tankbuch.Core.Tests;

public sealed class DatabaseMergerTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "tankbuch-tests-" + Guid.NewGuid().ToString("N"));
    private readonly SQLiteConnection _local;
    private readonly SQLiteConnection _remote;

    public DatabaseMergerTests()
    {
        Directory.CreateDirectory(_dir);
        _local = new SQLiteConnection(Path.Combine(_dir, "local.db"));
        _remote = new SQLiteConnection(Path.Combine(_dir, "remote.db"));
        DatabaseSchema.Ensure(_local);
        DatabaseSchema.Ensure(_remote);
    }

    [Fact]
    public void New_rows_on_both_sides_end_up_everywhere()
    {
        _local.Insert(new FuelEntry { Id = "a", VehicleId = "v", OdometerKm = 1, UpdatedAtUnixMs = 10 });
        _remote.Insert(new FuelEntry { Id = "b", VehicleId = "v", OdometerKm = 2, UpdatedAtUnixMs = 20 });

        var result = DatabaseMerger.Merge(_local, _remote);

        Assert.Equal(new MergeResult(1, 1), result);
        Assert.Equal(2, _local.Table<FuelEntry>().Count());
        Assert.Equal(2, _remote.Table<FuelEntry>().Count());
    }

    [Fact]
    public void Newer_edit_wins()
    {
        _local.Insert(new FuelEntry { Id = "a", VehicleId = "v", PricePerUnit = null, UpdatedAtUnixMs = 10 });
        _remote.Insert(new FuelEntry { Id = "a", VehicleId = "v", PricePerUnit = 0.59, UpdatedAtUnixMs = 20 });

        DatabaseMerger.Merge(_local, _remote);

        Assert.Equal(0.59, _local.Find<FuelEntry>("a").PricePerUnit);
    }

    [Fact]
    public void Deletion_is_propagated_as_tombstone()
    {
        _local.Insert(new Vehicle { Id = "v", Name = "Seat", UpdatedAtUnixMs = 10 });
        _remote.Insert(new Vehicle { Id = "v", Name = "Seat", UpdatedAtUnixMs = 30, IsDeleted = true });

        DatabaseMerger.Merge(_local, _remote);

        Assert.True(_local.Find<Vehicle>("v").IsDeleted);
    }

    [Fact]
    public void Identical_data_changes_nothing()
    {
        _local.Insert(new Vehicle { Id = "v", Name = "Peugeot", UpdatedAtUnixMs = 10 });
        _remote.Insert(new Vehicle { Id = "v", Name = "Peugeot", UpdatedAtUnixMs = 10 });

        Assert.Equal(new MergeResult(0, 0), DatabaseMerger.Merge(_local, _remote));
    }

    public void Dispose()
    {
        _local.Close();
        _remote.Close();
        try
        {
            Directory.Delete(_dir, recursive: true);
        }
        catch (IOException)
        {
        }
    }
}
