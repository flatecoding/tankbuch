using SQLite;
using Tankbuch.Core.Models;

namespace Tankbuch.Core.Data;

/// <summary>
/// Lokale SQLite-Datenbank eines Benutzerprofils. Die App arbeitet immer gegen diese lokale Datei
/// (funktioniert also auch offline); <see cref="Sync.SyncEngine"/> gleicht sie mit der Datei
/// auf der Nextcloud ab.
/// </summary>
public sealed class TankbuchDatabase : IAsyncDisposable
{
    private TankbuchDatabase(SQLiteAsyncConnection connection, string path)
    {
        Connection = connection;
        Path = path;
    }

    public SQLiteAsyncConnection Connection { get; }

    public string Path { get; }

    /// <summary>Wird ausgelöst, wenn sich Daten geändert haben (lokal gespeichert oder per Sync geholt).</summary>
    public event EventHandler? Changed;

    public static async Task<TankbuchDatabase> OpenAsync(string path)
    {
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
        var connection = new SQLiteAsyncConnection(
            path,
            SQLiteOpenFlags.ReadWrite | SQLiteOpenFlags.Create | SQLiteOpenFlags.FullMutex);
        await connection.RunInTransactionAsync(DatabaseSchema.Ensure);
        return new TankbuchDatabase(connection, path);
    }

    public void NotifyChanged() => Changed?.Invoke(this, EventArgs.Empty);

    // ---------- Fahrzeuge ----------

    public Task<List<Vehicle>> GetVehiclesAsync() =>
        Connection.Table<Vehicle>()
            .Where(v => !v.IsDeleted)
            .OrderBy(v => v.SortOrder)
            .ThenBy(v => v.Name)
            .ToListAsync();

    public async Task<Vehicle?> GetVehicleAsync(string id)
    {
        var vehicle = await Connection.FindAsync<Vehicle>(id);
        return vehicle is { IsDeleted: false } ? vehicle : null;
    }

    public async Task SaveVehicleAsync(Vehicle vehicle)
    {
        vehicle.UpdatedAtUnixMs = SyncClock.Next(vehicle.UpdatedAtUnixMs);
        await Connection.InsertOrReplaceAsync(vehicle);
        NotifyChanged();
    }

    /// <summary>Löscht das Fahrzeug samt aller Einträge (als Tombstones, damit es überall verschwindet).</summary>
    public async Task DeleteVehicleAsync(string id)
    {
        await Connection.RunInTransactionAsync(conn =>
        {
            var vehicle = conn.Find<Vehicle>(id);
            if (vehicle is null)
            {
                return;
            }

            vehicle.IsDeleted = true;
            vehicle.UpdatedAtUnixMs = SyncClock.Next(vehicle.UpdatedAtUnixMs);
            conn.InsertOrReplace(vehicle);

            var entries = conn.Table<FuelEntry>().Where(e => e.VehicleId == id && !e.IsDeleted).ToList();
            foreach (var entry in entries)
            {
                entry.IsDeleted = true;
                entry.UpdatedAtUnixMs = SyncClock.Next(entry.UpdatedAtUnixMs);
                conn.InsertOrReplace(entry);
            }
        });
        NotifyChanged();
    }

    // ---------- Einträge ----------

    public Task<List<FuelEntry>> GetEntriesAsync(string vehicleId) =>
        Connection.Table<FuelEntry>()
            .Where(e => e.VehicleId == vehicleId && !e.IsDeleted)
            .ToListAsync();

    public Task<List<FuelEntry>> GetAllEntriesAsync() =>
        Connection.Table<FuelEntry>()
            .Where(e => !e.IsDeleted)
            .ToListAsync();

    public async Task<FuelEntry?> GetEntryAsync(string id)
    {
        var entry = await Connection.FindAsync<FuelEntry>(id);
        return entry is { IsDeleted: false } ? entry : null;
    }

    public async Task SaveEntryAsync(FuelEntry entry)
    {
        entry.Date = entry.Date.Date;
        entry.UpdatedAtUnixMs = SyncClock.Next(entry.UpdatedAtUnixMs);
        await Connection.InsertOrReplaceAsync(entry);
        NotifyChanged();
    }

    public async Task DeleteEntryAsync(string id)
    {
        var entry = await Connection.FindAsync<FuelEntry>(id);
        if (entry is null)
        {
            return;
        }

        entry.IsDeleted = true;
        entry.UpdatedAtUnixMs = SyncClock.Next(entry.UpdatedAtUnixMs);
        await Connection.InsertOrReplaceAsync(entry);
        NotifyChanged();
    }

    // ---------- Beispieldaten ----------

    /// <summary>Legt die Beispielfahrzeuge samt Einträgen in einem Rutsch an (ersetzt vorhandene Beispieldaten).</summary>
    public async Task AddDemoDataAsync(DateTime today)
    {
        var (vehicles, entries) = DemoData.Create(today);
        await Connection.RunInTransactionAsync(conn =>
        {
            RemoveDemo(conn);
            foreach (var vehicle in vehicles)
            {
                vehicle.UpdatedAtUnixMs = SyncClock.Next(0);
                conn.InsertOrReplace(vehicle);
            }

            foreach (var entry in entries)
            {
                entry.UpdatedAtUnixMs = SyncClock.Next(0);
                conn.InsertOrReplace(entry);
            }
        });
        NotifyChanged();
    }

    /// <summary>Entfernt die Beispielfahrzeuge und ihre Einträge vollständig (ohne Tombstones).</summary>
    public async Task RemoveDemoDataAsync()
    {
        await Connection.RunInTransactionAsync(RemoveDemo);
        NotifyChanged();
    }

    public async Task<bool> HasDemoDataAsync() =>
        await Connection.Table<Vehicle>().Where(v => v.Id.StartsWith(DemoData.IdPrefix)).CountAsync() > 0;

    private static void RemoveDemo(SQLiteConnection conn)
    {
        conn.Execute("DELETE FROM entries WHERE VehicleId LIKE ?", DemoData.IdPrefix + "%");
        conn.Execute("DELETE FROM vehicles WHERE Id LIKE ?", DemoData.IdPrefix + "%");
    }

    // ---------- Sicherung ----------

    /// <summary>
    /// Schreibt eine konsistente Kopie der Datenbank nach <paramref name="targetPath"/> (per VACUUM INTO,
    /// funktioniert also auch, während die Datenbank geöffnet ist). Eine vorhandene Datei wird ersetzt.
    /// </summary>
    public async Task ExportToAsync(string targetPath)
    {
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(targetPath)!);
        if (File.Exists(targetPath))
        {
            File.Delete(targetPath);
        }

        await Connection.ExecuteAsync("VACUUM INTO ?", targetPath);
    }

    /// <summary>
    /// Führt eine Tankbuch-Datei (z. B. eine frühere Sicherung oder die Datei aus der Nextcloud)
    /// datensatzweise mit dieser Datenbank zusammen – wie beim Sync gewinnt der neuere Stand.
    /// Die Quelldatei selbst wird nicht verändert.
    /// </summary>
    /// <returns>Anzahl der übernommenen Datensätze.</returns>
    public async Task<int> ImportFromAsync(string sourcePath, string tempDirectory)
    {
        Directory.CreateDirectory(tempDirectory);
        var tempFile = System.IO.Path.Combine(tempDirectory, $"import-{Guid.NewGuid():N}.db");
        File.Copy(sourcePath, tempFile, overwrite: true);

        try
        {
            var merge = new Sync.MergeResult(0, 0);
            var source = new SQLiteConnection(tempFile);
            try
            {
                DatabaseSchema.Ensure(source);
                await Connection.RunInTransactionAsync(localConnection =>
                {
                    source.BeginTransaction();
                    try
                    {
                        merge = Sync.DatabaseMerger.Merge(localConnection, source);
                        source.Commit();
                    }
                    catch
                    {
                        source.Rollback();
                        throw;
                    }
                });
            }
            finally
            {
                source.Close();
            }

            if (merge.PulledToLocal > 0)
            {
                NotifyChanged();
            }

            return merge.PulledToLocal;
        }
        finally
        {
            foreach (var file in new[] { tempFile, tempFile + "-journal" })
            {
                try
                {
                    File.Delete(file);
                }
                catch (IOException)
                {
                    // temporäre Datei
                }
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        await Connection.CloseAsync();
    }
}
