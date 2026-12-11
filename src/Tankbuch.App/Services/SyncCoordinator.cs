using Tankbuch.Core.Nextcloud;
using Tankbuch.Core.Storage;
using Tankbuch.Core.Sync;
using Tankbuch.App.Resources.Strings;
using Tankbuch.Core.Resources;

namespace Tankbuch.App.Services;

public enum SyncTrigger
{
    Manual,
    AppStart,
    AppResume,
    AfterChange,
    Background,
}

/// <summary>
/// Zentrale Stelle für alle Synchronisationen: verhindert parallele Läufe,
/// beachtet "nur WLAN" und speichert das Ergebnis im Profil.
/// </summary>
public sealed class SyncCoordinator
{
    private static readonly TimeSpan AfterChangeDelay = TimeSpan.FromSeconds(3);

    private readonly ProfileService _profiles;
    private readonly DatabaseProvider _databases;
    private readonly SettingsService _settings;
    private readonly HttpClient _http;
    private readonly CloudStorageService _cloud;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private CancellationTokenSource? _debounce;

    public SyncCoordinator(ProfileService profiles, DatabaseProvider databases, SettingsService settings, HttpClient http, CloudStorageService cloud)
    {
        _cloud = cloud;
        _profiles = profiles;
        _databases = databases;
        _settings = settings;
        _http = http;
    }

    public event EventHandler<bool>? SyncingChanged;

    public event EventHandler<SyncResult>? SyncCompleted;

    public bool IsSyncing { get; private set; }

    /// <summary>Ergebnis für lokale Profile – zählt als Erfolg, damit keine Fehlermeldung erscheint.</summary>
    public static SyncResult LocalOnly { get; } = new(true, AppResources.SyncLocalOnly, 0, 0, DateTimeOffset.Now);

    /// <summary>Nach dem Speichern: kurz warten (weitere Änderungen sammeln), dann synchronisieren.</summary>
    public void ScheduleAfterChange()
    {
        if (!_settings.SyncAfterChange)
        {
            return;
        }

        _debounce?.Cancel();
        var cts = _debounce = new CancellationTokenSource();
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(AfterChangeDelay, cts.Token);
                await SyncAsync(SyncTrigger.AfterChange);
            }
            catch (OperationCanceledException)
            {
                // durch neuere Änderung ersetzt
            }
        });
    }

    public async Task<SyncResult> SyncAsync(SyncTrigger trigger, CancellationToken ct = default)
    {
        var profile = _profiles.ActiveProfile;
        if (profile is null)
        {
            return SyncResult.Failed(AppResources.NoProfileSignedIn);
        }

        if (profile.IsLocal)
        {
            // Lokales Profil: nichts zu tun, die Daten liegen ausschließlich auf dem Gerät.
            return LocalOnly;
        }

        if (Connectivity.Current.NetworkAccess != NetworkAccess.Internet)
        {
            return Report(trigger, SyncResult.Failed(AppResources.SyncNoInternet), profile, store: trigger == SyncTrigger.Manual);
        }

        if (trigger != SyncTrigger.Manual && _settings.WifiOnly && !IsOnUnmeteredNetwork())
        {
            return SyncResult.Failed(AppResources.SyncWifiOnly);
        }

        // Läuft schon ein Sync, auf dessen Ende warten statt doppelt zu laufen.
        await _gate.WaitAsync(ct);
        SetSyncing(true);
        try
        {
            var store = await CreateStoreAsync(profile);
            if (store is null)
            {
                return Report(trigger, SyncResult.Failed(AppResources.SyncNoAppPassword), profile, store: true);
            }

            var db = await _databases.GetAsync(profile);
            var engine = new SyncEngine(Path.Combine(FileSystem.CacheDirectory, "sync"));
            var storageName = profile.Provider.DisplayName();

            SyncResult result;
            try
            {
                result = await engine.SyncAsync(db, store, profile.RemoteFolder, profile.RemoteFileName, ct);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                result = SyncResult.Failed(AppResources.SyncTimeout.Fmt(storageName));
            }
            catch (HttpRequestException ex)
            {
                result = SyncResult.Failed(AppResources.SyncUnreachable.Fmt(storageName, ex.Message));
            }
            catch (RemoteStorageException ex)
            {
                result = SyncResult.Failed(ex.Message);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                result = SyncResult.Failed(AppResources.SyncFailed.Fmt(ex.Message));
            }

            return Report(trigger, result, profile, store: true);
        }
        finally
        {
            SetSyncing(false);
            _gate.Release();
        }
    }

    /// <summary>WebDAV für Nextcloud, sonst der passende Cloud-Client. Null, wenn keine Anmeldedaten gespeichert sind.</summary>
    private async Task<IRemoteFileStore?> CreateStoreAsync(Core.Profiles.Profile profile)
    {
        if (profile.Provider == CloudProvider.Nextcloud)
        {
            return await _profiles.GetAccountAsync(profile) is { } account ? new WebDavClient(_http, account) : null;
        }

        var refreshToken = await _profiles.GetRefreshTokenAsync(profile);
        return refreshToken is null
            ? null
            : _cloud.CreateStore(profile, refreshToken, token => _profiles.SaveRefreshTokenAsync(profile.Id, token));
    }

    private SyncResult Report(SyncTrigger trigger, SyncResult result, Core.Profiles.Profile profile, bool store)
    {
        if (store)
        {
            profile.LastSyncAt = result.Timestamp;
            profile.LastSyncSucceeded = result.Success;
            profile.LastSyncMessage = result.Message;
            _profiles.Update(profile);
        }

        SyncCompleted?.Invoke(this, result);
        return result;
    }

    private void SetSyncing(bool value)
    {
        IsSyncing = value;
        SyncingChanged?.Invoke(this, value);
    }

    private static bool IsOnUnmeteredNetwork()
    {
        var profiles = Connectivity.Current.ConnectionProfiles;
        return profiles.Contains(ConnectionProfile.WiFi) || profiles.Contains(ConnectionProfile.Ethernet);
    }
}
