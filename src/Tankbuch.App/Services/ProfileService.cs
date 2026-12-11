using System.Text.Json;
using Tankbuch.Core.Nextcloud;
using Tankbuch.Core.Profiles;

namespace Tankbuch.App.Services;

/// <summary>
/// Verwaltet die Benutzerprofile. Profildaten liegen in den Preferences,
/// App-Passwörter im SecureStorage (Android Keystore).
/// </summary>
public sealed class ProfileService
{
    private const string ProfilesKey = "profiles";
    private const string ActiveProfileKey = "activeProfileId";

    private readonly OcsClient _ocs;
    private readonly object _lock = new();
    private List<Profile> _profiles;

    public ProfileService(OcsClient ocs)
    {
        _ocs = ocs;
        _profiles = Load();
    }

    public event EventHandler? ActiveProfileChanged;

    public event EventHandler? ProfilesChanged;

    public IReadOnlyList<Profile> Profiles
    {
        get
        {
            lock (_lock)
            {
                return _profiles.ToList();
            }
        }
    }

    public bool HasProfiles => Profiles.Count > 0;

    public Profile? ActiveProfile
    {
        get
        {
            var id = Preferences.Default.Get<string?>(ActiveProfileKey, null);
            lock (_lock)
            {
                return _profiles.FirstOrDefault(p => p.Id == id) ?? _profiles.FirstOrDefault();
            }
        }
    }

    public static string GetLocalDatabasePath(Profile profile) =>
        Path.Combine(FileSystem.AppDataDirectory, "profiles", profile.Id, "tankbuch.db");

    public async Task AddAsync(Profile profile, string appPassword)
    {
        await SecureStorage.Default.SetAsync(SecretKey(profile.Id), appPassword);
        lock (_lock)
        {
            _profiles.Add(profile);
            Save();
        }

        ProfilesChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Legt ein lokales Profil ohne Nextcloud an (Daten nur auf diesem Gerät).</summary>
    public Profile AddLocal(string displayName)
    {
        var profile = Profile.CreateLocal(displayName);
        lock (_lock)
        {
            _profiles.Add(profile);
            Save();
        }

        ProfilesChanged?.Invoke(this, EventArgs.Empty);
        return profile;
    }

    /// <summary>
    /// Verbindet ein lokales Profil mit einer Nextcloud. Die lokale Datenbank bleibt bestehen und wird beim
    /// ersten Sync mit der Datei in der Nextcloud zusammengeführt.
    /// </summary>
    public async Task ConnectLocalAsync(Profile profile, string serverUrl, string loginName, string userId, string appPassword)
    {
        await SecureStorage.Default.SetAsync(SecretKey(profile.Id), appPassword);
        profile.ConnectToNextcloud(serverUrl, loginName, userId);
        Update(profile);
    }

    /// <summary>Tauscht das App-Passwort eines bestehenden Profils (altes wird – falls noch gültig – widerrufen).</summary>
    public async Task ReplaceCredentialsAsync(Profile profile, string newAppPassword)
    {
        var oldAccount = await GetAccountAsync(profile);
        if (oldAccount is not null && oldAccount.AppPassword != newAppPassword)
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            await _ocs.TryRevokeAppPasswordAsync(oldAccount, cts.Token);
        }

        await SecureStorage.Default.SetAsync(SecretKey(profile.Id), newAppPassword);
        Update(profile);
    }

    public void Update(Profile profile)
    {
        lock (_lock)
        {
            var index = _profiles.FindIndex(p => p.Id == profile.Id);
            if (index < 0)
            {
                return;
            }

            _profiles[index] = profile;
            Save();
        }

        ProfilesChanged?.Invoke(this, EventArgs.Empty);
    }

    public void SetActive(string profileId)
    {
        Preferences.Default.Set(ActiveProfileKey, profileId);
        ActiveProfileChanged?.Invoke(this, EventArgs.Empty);
    }

    public async Task<NextcloudAccount?> GetAccountAsync(Profile profile)
    {
        if (profile.IsLocal)
        {
            return null;
        }

        var password = await SecureStorage.Default.GetAsync(SecretKey(profile.Id));
        return password is null
            ? null
            : new NextcloudAccount(profile.ServerUrl, profile.LoginName, profile.UserId, password);
    }

    /// <summary>
    /// Entfernt das Profil, widerruft das App-Passwort auf der Nextcloud und löscht die lokale Kopie.
    /// Bei einem lokalen Profil sind die Daten damit endgültig weg (außer es gibt eine Sicherung).
    /// </summary>
    public async Task RemoveAsync(Profile profile, DatabaseProvider databases)
    {
        var wasActive = ActiveProfile?.Id == profile.Id;

        var account = await GetAccountAsync(profile);
        if (account is not null)
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            await _ocs.TryRevokeAppPasswordAsync(account, cts.Token);
        }

        SecureStorage.Default.Remove(SecretKey(profile.Id));
        await databases.CloseAsync(profile.Id);

        var folder = Path.GetDirectoryName(GetLocalDatabasePath(profile))!;
        if (Directory.Exists(folder))
        {
            Directory.Delete(folder, recursive: true);
        }

        lock (_lock)
        {
            _profiles.RemoveAll(p => p.Id == profile.Id);
            Save();
        }

        ProfilesChanged?.Invoke(this, EventArgs.Empty);
        if (wasActive)
        {
            Preferences.Default.Remove(ActiveProfileKey);
            ActiveProfileChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private static string SecretKey(string profileId) => $"appPassword:{profileId}";

    private static List<Profile> Load()
    {
        var json = Preferences.Default.Get<string?>(ProfilesKey, null);
        if (string.IsNullOrEmpty(json))
        {
            return [];
        }

        try
        {
            return JsonSerializer.Deserialize(json, ProfileJsonContext.Default.ListProfile) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private void Save()
    {
        var json = JsonSerializer.Serialize(_profiles, ProfileJsonContext.Default.ListProfile);
        Preferences.Default.Set(ProfilesKey, json);
    }
}
