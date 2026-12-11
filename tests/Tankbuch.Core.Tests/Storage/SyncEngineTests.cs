using Tankbuch.Core.Data;
using Tankbuch.Core.Models;
using Tankbuch.Core.Storage;
using Tankbuch.Core.Sync;

namespace Tankbuch.Core.Tests.Storage;

/// <summary>Zwei Geräte synchronisieren über einen beliebigen <see cref="IRemoteFileStore"/>.</summary>
public sealed class SyncEngineTests : IAsyncLifetime
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "tankbuch-sync-" + Guid.NewGuid().ToString("N"));
    private TankbuchDatabase _deviceA = null!;
    private TankbuchDatabase _deviceB = null!;

    public async Task InitializeAsync()
    {
        Directory.CreateDirectory(_dir);
        _deviceA = await TankbuchDatabase.OpenAsync(Path.Combine(_dir, "a.db"));
        _deviceB = await TankbuchDatabase.OpenAsync(Path.Combine(_dir, "b.db"));
    }

    public async Task DisposeAsync()
    {
        await _deviceA.DisposeAsync();
        await _deviceB.DisposeAsync();
        try
        {
            Directory.Delete(_dir, recursive: true);
        }
        catch (IOException)
        {
            // Temporäre Dateien – egal
        }
    }

    [Fact]
    public async Task Entries_from_both_devices_meet_in_the_cloud_file()
    {
        var store = new MemoryStore();
        var engine = new SyncEngine(Path.Combine(_dir, "tmp"));
        await _deviceA.SaveVehicleAsync(new Vehicle { Id = "v1", Name = "A" });
        await _deviceB.SaveVehicleAsync(new Vehicle { Id = "v2", Name = "B" });

        var first = await engine.SyncAsync(_deviceA, store, "Tankbuch", "tankbuch.db", default);
        var second = await engine.SyncAsync(_deviceB, store, "Tankbuch", "tankbuch.db", default);
        var third = await engine.SyncAsync(_deviceA, store, "Tankbuch", "tankbuch.db", default);

        Assert.True(first.Success && second.Success && third.Success);
        Assert.Equal(["A", "B"], (await _deviceA.GetVehiclesAsync()).Select(v => v.Name).Order());
        Assert.Equal(["A", "B"], (await _deviceB.GetVehiclesAsync()).Select(v => v.Name).Order());
        Assert.Contains("Tankbuch", store.Folders);
    }

    [Fact]
    public async Task Conflict_is_resolved_by_merging_again()
    {
        var store = new MemoryStore();
        var engine = new SyncEngine(Path.Combine(_dir, "tmp"));
        await _deviceB.SaveVehicleAsync(new Vehicle { Id = "v2", Name = "B" });
        await engine.SyncAsync(_deviceB, store, string.Empty, "tankbuch.db", default);

        // Während Gerät A zusammenführt, lädt Gerät B noch einmal hoch.
        await _deviceA.SaveVehicleAsync(new Vehicle { Id = "v1", Name = "A" });
        await _deviceB.SaveVehicleAsync(new Vehicle { Id = "v3", Name = "C" });
        store.BeforeNextUpload = () => engine.SyncAsync(_deviceB, store, string.Empty, "tankbuch.db", default);

        var result = await engine.SyncAsync(_deviceA, store, string.Empty, "tankbuch.db", default);

        Assert.True(result.Success);
        Assert.Equal(["A", "B", "C"], (await _deviceA.GetVehiclesAsync()).Select(v => v.Name).Order());
    }

    private sealed class MemoryStore : IRemoteFileStore
    {
        private RemoteFile? _file;
        private int _version;

        public HashSet<string> Folders { get; } = [];

        public Func<Task>? BeforeNextUpload { get; set; }

        public Task<RemoteFile?> DownloadAsync(string path, CancellationToken ct) => Task.FromResult(_file);

        public Task EnsureFolderAsync(string folder, CancellationToken ct)
        {
            Folders.Add(folder);
            return Task.CompletedTask;
        }

        public async Task<UploadOutcome> UploadAsync(string path, byte[] content, string? expectedVersion, CancellationToken ct)
        {
            if (BeforeNextUpload is { } before)
            {
                BeforeNextUpload = null;
                await before();
            }

            if (_file?.Version != expectedVersion)
            {
                return UploadOutcome.Conflict;
            }

            _file = new RemoteFile(content, $"v{++_version}");
            return UploadOutcome.Success;
        }
    }
}
