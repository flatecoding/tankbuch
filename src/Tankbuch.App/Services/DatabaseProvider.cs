using Tankbuch.Core.Data;
using Tankbuch.Core.Profiles;
using Tankbuch.App.Resources.Strings;

namespace Tankbuch.App.Services;

/// <summary>Hält pro Profil genau eine offene Datenbankverbindung.</summary>
public sealed class DatabaseProvider
{
    private readonly ProfileService _profiles;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Dictionary<string, TankbuchDatabase> _open = new();

    public DatabaseProvider(ProfileService profiles)
    {
        _profiles = profiles;
    }

    /// <summary>Wird ausgelöst, wenn sich Daten in irgendeiner geöffneten Datenbank geändert haben.</summary>
    public event EventHandler? DataChanged;

    public async Task<TankbuchDatabase> GetActiveAsync()
    {
        var profile = _profiles.ActiveProfile
            ?? throw new InvalidOperationException(AppResources.NoProfileSignedIn);
        return await GetAsync(profile);
    }

    public async Task<TankbuchDatabase> GetAsync(Profile profile)
    {
        await _gate.WaitAsync();
        try
        {
            if (_open.TryGetValue(profile.Id, out var db))
            {
                return db;
            }

            db = await TankbuchDatabase.OpenAsync(ProfileService.GetLocalDatabasePath(profile));
            db.Changed += (_, _) => DataChanged?.Invoke(this, EventArgs.Empty);
            _open[profile.Id] = db;
            return db;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task CloseAsync(string profileId)
    {
        await _gate.WaitAsync();
        try
        {
            if (_open.Remove(profileId, out var db))
            {
                await db.DisposeAsync();
            }
        }
        finally
        {
            _gate.Release();
        }
    }
}
