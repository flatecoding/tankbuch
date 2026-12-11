using System.Reflection;
using Tankbuch.App.Resources.Strings;
using Tankbuch.Core.Profiles;
using Tankbuch.Core.Resources;
using Tankbuch.Core.Storage;
using Tankbuch.Core.Storage.OAuth;

namespace Tankbuch.App.Services;

/// <summary>Ergebnis einer Anmeldung bei Google, Microsoft oder Dropbox.</summary>
public sealed record CloudSignIn(CloudProvider Provider, CloudAccount Account, string RefreshToken, OAuthTokens Tokens);

/// <summary>
/// Anmeldung bei Google Drive, OneDrive und Dropbox (OAuth 2.0 mit PKCE im Browser) und Zugriff auf die Datei.
/// Die Client-IDs kommen beim Build aus CloudClientIds.props (siehe README); ein Anbieter ohne Client-ID
/// wird in der App nicht angeboten.
/// </summary>
public sealed class CloudStorageService
{
    /// <summary>
    /// URI-Schema für den Rücksprung aus dem Browser. Muss der ApplicationId entsprechen (Google verlangt bei
    /// Android-Clients den Paketnamen) und bei jedem Anbieter als Redirect-URI eingetragen sein.
    /// </summary>
    public const string RedirectScheme = "io.github.flatecoding.tankbuch";

    private readonly HttpClient _http;
    private readonly Dictionary<string, OAuthTokenSource> _tokenSources = [];
    private readonly object _lock = new();

    public CloudStorageService(HttpClient http)
    {
        _http = http;
    }

    public static IReadOnlyList<CloudProvider> ConfiguredProviders { get; } =
        [.. new[] { CloudProvider.GoogleDrive, CloudProvider.OneDrive, CloudProvider.Dropbox }.Where(p => ClientId(p) is not null)];

    /// <summary>Redirect-URI, die bei der App-Registrierung des Anbieters eingetragen werden muss.</summary>
    public static string RedirectUri(CloudProvider provider) => provider == CloudProvider.GoogleDrive
        ? $"{RedirectScheme}:/oauth2redirect"
        : $"{RedirectScheme}://oauth2redirect";

    /// <summary>Öffnet die Anmeldeseite des Anbieters im Browser und tauscht den erhaltenen Code gegen Tokens.</summary>
    public async Task<CloudSignIn> SignInAsync(CloudProvider provider, CancellationToken ct)
    {
        var oauth = CreateOAuthClient(provider);
        var verifier = Pkce.CreateVerifier();
        var state = Pkce.CreateState();

        // Wirft TaskCanceledException, wenn der Browser ohne Anmeldung geschlossen wird.
        var result = await WebAuthenticator.Default.AuthenticateAsync(new WebAuthenticatorOptions
        {
            Url = new Uri(oauth.BuildAuthorizeUrl(state, Pkce.CreateChallenge(verifier))),
            CallbackUrl = new Uri(RedirectUri(provider)),
            PrefersEphemeralWebBrowserSession = true,
        });
        ct.ThrowIfCancellationRequested();

        var properties = result.Properties;
        if (properties.TryGetValue("error", out var error))
        {
            var reason = properties.TryGetValue("error_description", out var description) ? Uri.UnescapeDataString(description.Replace('+', ' ')) : error;
            throw new RemoteStorageException(Strings.OAuthTokenFailed.Fmt(reason));
        }

        if (!properties.TryGetValue("state", out var returnedState) || returnedState != state ||
            !properties.TryGetValue("code", out var code))
        {
            throw new RemoteStorageException(AppResources.LoginCloudStateMismatch);
        }

        var tokens = await oauth.ExchangeCodeAsync(code, verifier, ct);
        if (string.IsNullOrEmpty(tokens.RefreshToken))
        {
            throw new RemoteStorageException(AppResources.LoginCloudNoRefreshToken.Fmt(provider.DisplayName()));
        }

        var source = new OAuthTokenSource(oauth, tokens.RefreshToken, _ => Task.CompletedTask, tokens);
        var account = await CreateClient(provider, source).GetAccountAsync(ct);
        return new CloudSignIn(provider, account, tokens.RefreshToken, tokens);
    }

    /// <summary>
    /// Speicher für das Profil. Das Zugriffstoken wird zwischen den Syncs wiederverwendet; liefert der Anbieter
    /// ein neues Refresh-Token, wird es über <paramref name="saveRefreshToken"/> gespeichert.
    /// </summary>
    public ICloudStorageClient CreateStore(Profile profile, string refreshToken, Func<string, Task> saveRefreshToken)
    {
        OAuthTokenSource source;
        lock (_lock)
        {
            if (!_tokenSources.TryGetValue(profile.Id, out source!))
            {
                source = new OAuthTokenSource(CreateOAuthClient(profile.Provider), refreshToken, saveRefreshToken);
                _tokenSources[profile.Id] = source;
            }
        }

        return CreateClient(profile.Provider, source);
    }

    /// <summary>Nach neuer Anmeldung oder Abmeldung: zwischengespeichertes Zugriffstoken verwerfen.</summary>
    public void Forget(string profileId)
    {
        lock (_lock)
        {
            _tokenSources.Remove(profileId);
        }
    }

    /// <summary>
    /// Widerruft den Zugriff beim Anbieter, soweit möglich. Microsoft bietet dafür keine Schnittstelle für Apps –
    /// dort verfällt das Token nach 90 Tagen ohne Nutzung oder wird im Microsoft-Konto entfernt.
    /// </summary>
    public async Task TryRevokeAsync(Profile profile, string refreshToken, CancellationToken ct)
    {
        try
        {
            switch (profile.Provider)
            {
                case CloudProvider.GoogleDrive:
                    await GoogleDriveClient.TryRevokeAsync(_http, refreshToken, ct);
                    break;
                case CloudProvider.Dropbox when ClientId(CloudProvider.Dropbox) is not null:
                    var source = new OAuthTokenSource(CreateOAuthClient(CloudProvider.Dropbox), refreshToken, _ => Task.CompletedTask);
                    await new DropboxClient(_http, source).TryRevokeAsync(ct);
                    break;
            }
        }
        catch (Exception ex) when (ex is RemoteStorageException or HttpRequestException or OperationCanceledException)
        {
            // Nicht kritisch: Der Zugriff lässt sich auch in den Kontoeinstellungen entfernen.
        }
        finally
        {
            Forget(profile.Id);
        }
    }

    private OAuthClient CreateOAuthClient(CloudProvider provider)
    {
        var clientId = ClientId(provider)
            ?? throw new RemoteStorageException(Strings.OAuthTokenFailed.Fmt($"{provider.DisplayName()}: client ID missing"));
        return new OAuthClient(_http, OAuthEndpoints.For(provider), clientId, RedirectUri(provider));
    }

    private ICloudStorageClient CreateClient(CloudProvider provider, IAccessTokenSource tokens) => provider switch
    {
        CloudProvider.GoogleDrive => new GoogleDriveClient(_http, tokens),
        CloudProvider.OneDrive => new OneDriveClient(_http, tokens),
        CloudProvider.Dropbox => new DropboxClient(_http, tokens),
        _ => throw new ArgumentOutOfRangeException(nameof(provider), provider, null),
    };

    /// <summary>Client-ID aus den Assembly-Metadaten (gesetzt in Tankbuch.App.csproj aus CloudClientIds.props).</summary>
    private static string? ClientId(CloudProvider provider)
    {
        var key = $"{provider}ClientId";
        var value = typeof(CloudStorageService).Assembly
            .GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(a => a.Key == key)?.Value;
        return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }
}
