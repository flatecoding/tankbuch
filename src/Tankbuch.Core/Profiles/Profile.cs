using System.Globalization;
using System.Text.Json.Serialization;
using Tankbuch.Core.Resources;

namespace Tankbuch.Core.Profiles;

/// <summary>
/// Ein Benutzerprofil = eine Nextcloud-Anmeldung plus Speicherort des Tankbuchs – oder ein
/// rein lokales Profil (<see cref="IsLocal"/>), dessen Datenbank nur auf dem Gerät liegt.
/// Das App-Passwort liegt NICHT hier, sondern im sicheren Speicher des Geräts.
/// </summary>
public sealed class Profile
{
    /// <summary>Sprachen mit eigenem Text in Strings.resx (Standard Englisch) bzw. Strings.&lt;sprache&gt;.resx.</summary>
    private static readonly string[] Languages = ["en", "de"];

    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    /// <summary>Gespeicherter Name, z. B. "Alex". Zur Anzeige <see cref="Title"/> verwenden.</summary>
    public string DisplayName { get; set; } = string.Empty;

    /// <summary>
    /// Lokales Profil, das noch den vorgeschlagenen Namen trägt ("Dieses Gerät", "This device" …) –
    /// egal, in welcher Sprache es angelegt wurde.
    /// </summary>
    [JsonIgnore]
    public bool HasDefaultName => IsLocal && (string.IsNullOrWhiteSpace(DisplayName) || Languages.Any(language =>
        string.Equals(
            DisplayName.Trim(),
            Strings.ResourceManager.GetString(nameof(Strings.LocalProfileDefaultName), CultureInfo.GetCultureInfo(language)),
            StringComparison.OrdinalIgnoreCase)));

    /// <summary>Name für die Anzeige: Der vorgeschlagene Name erscheint in der aktuellen Sprache, eigene Namen unverändert.</summary>
    [JsonIgnore]
    public string Title => HasDefaultName ? Strings.LocalProfileDefaultName : DisplayName;

    /// <summary>
    /// Lokales Profil ohne Nextcloud: Die Datenbank liegt nur auf diesem Gerät, es wird nie synchronisiert.
    /// Kann später mit einer Nextcloud verbunden werden (dann wird es ein normales Profil, die Daten bleiben).
    /// </summary>
    public bool IsLocal { get; set; }

    public string ServerUrl { get; set; } = string.Empty;

    public string LoginName { get; set; } = string.Empty;

    public string UserId { get; set; } = string.Empty;

    /// <summary>
    /// Ordner relativ zum eigenen Nextcloud-Stammordner. Wird ein Ordner mit dem Partner geteilt,
    /// trägt jeder hier den Pfad ein, unter dem der geteilte Ordner bei ihm erscheint.
    /// </summary>
    public string RemoteFolder { get; set; } = "Tankbuch";

    public string RemoteFileName { get; set; } = "tankbuch.db";

    public DateTimeOffset? LastSyncAt { get; set; }

    public bool? LastSyncSucceeded { get; set; }

    public string? LastSyncMessage { get; set; }

    public static Profile CreateLocal(string displayName) => new()
    {
        DisplayName = string.IsNullOrWhiteSpace(displayName) ? Strings.LocalProfileDefaultName : displayName.Trim(),
        IsLocal = true,
        RemoteFolder = string.Empty,
        RemoteFileName = string.Empty,
    };

    /// <summary>Macht aus einem lokalen Profil ein Nextcloud-Profil. Id und damit die lokale Datenbank bleiben erhalten.</summary>
    public void ConnectToNextcloud(string serverUrl, string loginName, string userId)
    {
        IsLocal = false;
        ServerUrl = serverUrl;
        LoginName = loginName;
        UserId = userId;
        if (string.IsNullOrWhiteSpace(RemoteFileName))
        {
            RemoteFolder = "Tankbuch";
            RemoteFileName = "tankbuch.db";
        }

        LastSyncAt = null;
        LastSyncSucceeded = null;
        LastSyncMessage = null;
    }

    [JsonIgnore]
    public string ServerHost => Uri.TryCreate(ServerUrl, UriKind.Absolute, out var uri) ? uri.Host : ServerUrl;

    [JsonIgnore]
    public string RemotePathDisplay => $"/{RemoteFolder.Trim('/')}/{RemoteFileName}".Replace("//", "/");
}

[JsonSerializable(typeof(List<Profile>))]
public sealed partial class ProfileJsonContext : JsonSerializerContext
{
}
