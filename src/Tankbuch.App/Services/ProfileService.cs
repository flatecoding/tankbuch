using System.Text.Json;
using Tankbuch.Core.Nextcloud;
using Tankbuch.Core.Profiles;
using Tankbuch.Core.Storage;

namespace Tankbuch.App.Services;

/// <summary>
/// Verwaltet die Benutzerprofile. Profildaten liegen in den Preferences,
/// App-Passwörter (Nextcloud) und Refresh-Tokens (Google, Microsoft, Dropbox) im SecureStorage (Android Keystore).
/// </summary>
public sealed class ProfileService
{
    private const string ProfilesKey = "profiles";
    private const string ActiveProfileKey = "activeProfileId";

    private readonly OcsClient _ocs;
    private readonly CloudStorageService _cloud;
    private readonly object _lock = new();
    private List<Profile> _profiles;

    public ProfileService(OcsClient ocs, CloudStorageService cloud)
    {
        _ocs = ocs;
        _cloud = cloud;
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

    /// <summary>Legt ein Profil mit Google Drive, OneDrive oder Dropbox an.</summary>
    public async Task<Profile> AddCloudAsync(CloudSignIn signIn)
    {
        var profile = new Profile
        {
            DisplayName = signIn.Account.Name,
            Provider = signIn.Provider,
            LoginName = signIn.Account.Email ?? signIn.Account.Name,
            UserId = signIn.Account.Id,
        };
        await SecureStorage.Default.SetAsync(TokenKey(profile.Id), signIn.RefreshToken);
        lock (_lock)
        {
            _profiles.Add(profile);
            Save();
        }

        ProfilesChanged?.Invoke(this, EventArgs.Empty);
        return profile;
    }

    /// <summary>Legt ein lokales Profil ohne Netzwerkspeicher an (Daten nur auf diesem Gerät).</summary>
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

    /// <summary>Verbindet ein lokales Profil mit Google Drive, OneDrive oder Dropbox; die lokalen Daten bleiben.</summary>
    public async Task ConnectLocalToCloudAsync(Profile profile, CloudSignIn signIn)
    {
        await SecureStorage.Default.SetAsync(TokenKey(profile.Id), signIn.RefreshToken);
        _cloud.Forget(profile.Id);
        profile.ConnectToCloud(signIn.Provider, signIn.Account.Id, signIn.Account.Email ?? signIn.Account.Name);
        Update(profile);
    }

    /// <summary>
    /// Erneute Anmeldung mit demselben Cloud-Konto: nur das Token tauschen. Das alte wird bewusst nicht widerrufen –
    /// bei Google würde das den Zugriff der App insgesamt und damit auch das neue Token aufheben.
    /// </summary>
    public async Task ReplaceRefreshTokenAsync(Profile profile, CloudSignIn signIn)
    {
        await SecureStorage.Default.SetAsync(TokenKey(profile.Id), signIn.RefreshToken);
        _cloud.Forget(profile.Id);
        profile.LoginName = signIn.Account.Email ?? signIn.Account.Name;
        Update(profile);
    }

    public Task<string?> GetRefreshTokenAsync(Profile profile) =>
        profile.IsLocal || !profile.Provider.UsesOAuth()
            ? Task.FromResult<string?>(null)
            : SecureStorage.Default.GetAsync(TokenKey(profile.Id));

    /// <summary>Speichert ein vom Anbieter erneuertes Refresh-Token (Microsoft tauscht es bei jeder Erneuerung).</summary>
    public Task SaveRefreshTokenAsync(string profileId, string refreshToken) =>
        SecureStorage.Default.SetAsync(TokenKey(profileId), refreshToken);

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
        if (profile.IsLocal || profile.Provider != CloudProvider.Nextcloud)
        {
            return null;
        }

        var password = await SecureStorage.Default.GetAsync(SecretKey(profile.Id));
        return password is null
            ? null
            : new NextcloudAccount(profile.ServerUrl, profile.LoginName, profile.UserId, password);
    }

    /// <summary>
    /// Entfernt das Profil, widerruft den Zugriff (App-Passwort bzw. Token, soweit der Anbieter das erlaubt)
    /// und löscht die lokale Kopie.
    /// Bei einem lokalen Profil sind die Daten damit endgültig weg (außer es gibt eine Sicherung).
    /// </summary>
    public async Task RemoveAsync(Profile profile, DatabaseProvider databases)
    {
        var wasActive = ActiveProfile?.Id == profile.Id;

        using (var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10)))
        {
            if (await GetAccountAsync(profile) is { } account)
            {
                await _ocs.TryRevokeAppPasswordAsync(account, cts.Token);
            }
            else if (await GetRefreshTokenAsync(profile) is { } refreshToken)
            {
                await _cloud.TryRevokeAsync(profile, refreshToken, cts.Token);
            }
        }

        SecureStorage.Default.Remove(SecretKey(profile.Id));
        SecureStorage.Default.Remove(TokenKey(profile.Id));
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

    private static string TokenKey(string profileId) => $"refreshToken:{profileId}";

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
