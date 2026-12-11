using System.Net.Http.Json;
using System.Text.Json.Serialization;
using Tankbuch.Core.Resources;

namespace Tankbuch.Core.Storage.OAuth;

/// <summary>Adressen und Berechtigungen eines OAuth-Anbieters.</summary>
public sealed record OAuthEndpoints(
    string AuthorizeUrl,
    string TokenUrl,
    string Scopes,
    IReadOnlyDictionary<string, string> ExtraAuthorizeParameters)
{
    /// <summary>
    /// Google Drive: nur Dateien, die die App selbst angelegt hat (drive.file) – braucht keine Prüfung durch
    /// Google, sieht aber keine Ordner, die andere freigegeben haben.
    /// </summary>
    public static OAuthEndpoints Google { get; } = new(
        "https://accounts.google.com/o/oauth2/v2/auth",
        "https://oauth2.googleapis.com/token",
        "https://www.googleapis.com/auth/drive.file openid email profile",
        new Dictionary<string, string> { ["access_type"] = "offline", ["prompt"] = "consent" });

    /// <summary>OneDrive (privat und geschäftlich), nur die eigenen Dateien.</summary>
    public static OAuthEndpoints Microsoft { get; } = new(
        "https://login.microsoftonline.com/common/oauth2/v2.0/authorize",
        "https://login.microsoftonline.com/common/oauth2/v2.0/token",
        "Files.ReadWrite User.Read offline_access",
        new Dictionary<string, string> { ["prompt"] = "select_account" });

    public static OAuthEndpoints Dropbox { get; } = new(
        "https://www.dropbox.com/oauth2/authorize",
        "https://api.dropboxapi.com/oauth2/token",
        "files.content.read files.content.write account_info.read",
        new Dictionary<string, string> { ["token_access_type"] = "offline" });

    public static OAuthEndpoints For(CloudProvider provider) => provider switch
    {
        CloudProvider.GoogleDrive => Google,
        CloudProvider.OneDrive => Microsoft,
        CloudProvider.Dropbox => Dropbox,
        _ => throw new ArgumentOutOfRangeException(nameof(provider), provider, "Nextcloud nutzt kein OAuth"),
    };
}

public sealed record OAuthTokens(string AccessToken, string? RefreshToken, DateTimeOffset ExpiresAt);

/// <summary>
/// OAuth 2.0 Authorization-Code-Flow mit PKCE für eine öffentliche App (ohne Client-Secret).
/// Den Browser-Teil (Anmeldeseite öffnen, Rücksprung abfangen) übernimmt die App.
/// </summary>
public sealed class OAuthClient
{
    private readonly HttpClient _http;
    private readonly OAuthEndpoints _endpoints;
    private readonly string _clientId;
    private readonly string _redirectUri;

    public OAuthClient(HttpClient http, OAuthEndpoints endpoints, string clientId, string redirectUri)
    {
        _http = http;
        _endpoints = endpoints;
        _clientId = clientId;
        _redirectUri = redirectUri;
    }

    public string BuildAuthorizeUrl(string state, string codeChallenge)
    {
        var parameters = new Dictionary<string, string>
        {
            ["client_id"] = _clientId,
            ["response_type"] = "code",
            ["redirect_uri"] = _redirectUri,
            ["scope"] = _endpoints.Scopes,
            ["state"] = state,
            ["code_challenge"] = codeChallenge,
            ["code_challenge_method"] = "S256",
        };
        foreach (var (key, value) in _endpoints.ExtraAuthorizeParameters)
        {
            parameters[key] = value;
        }

        var query = string.Join('&', parameters.Select(p => $"{Uri.EscapeDataString(p.Key)}={Uri.EscapeDataString(p.Value)}"));
        return $"{_endpoints.AuthorizeUrl}?{query}";
    }

    public Task<OAuthTokens> ExchangeCodeAsync(string code, string codeVerifier, CancellationToken ct) =>
        RequestTokensAsync(new Dictionary<string, string>
        {
            ["grant_type"] = "authorization_code",
            ["code"] = code,
            ["redirect_uri"] = _redirectUri,
            ["client_id"] = _clientId,
            ["code_verifier"] = codeVerifier,
        }, ct);

    /// <summary>Holt ein neues Zugriffstoken. Manche Anbieter (Microsoft) liefern dabei auch ein neues Refresh-Token.</summary>
    public Task<OAuthTokens> RefreshAsync(string refreshToken, CancellationToken ct) =>
        RequestTokensAsync(new Dictionary<string, string>
        {
            ["grant_type"] = "refresh_token",
            ["refresh_token"] = refreshToken,
            ["client_id"] = _clientId,
        }, ct);

    private async Task<OAuthTokens> RequestTokensAsync(Dictionary<string, string> form, CancellationToken ct)
    {
        using var response = await _http.PostAsync(_endpoints.TokenUrl, new FormUrlEncodedContent(form), ct);
        var body = await ReadAsync(response, ct);

        if (!response.IsSuccessStatusCode || string.IsNullOrEmpty(body?.AccessToken))
        {
            // invalid_grant: Refresh-Token abgelaufen oder Zugriff in den Konto-Einstellungen widerrufen
            if (body?.Error is "invalid_grant")
            {
                throw new RemoteStorageException(Strings.CloudSignInExpired);
            }

            var reason = body?.ErrorDescription ?? body?.Error ?? $"HTTP {(int)response.StatusCode}";
            throw new RemoteStorageException(Strings.OAuthTokenFailed.Fmt(reason));
        }

        var lifetime = body.ExpiresIn is > 0 ? body.ExpiresIn.Value : 3600;
        return new OAuthTokens(body.AccessToken, body.RefreshToken, DateTimeOffset.UtcNow.AddSeconds(lifetime));
    }

    private static async Task<TokenResponse?> ReadAsync(HttpResponseMessage response, CancellationToken ct)
    {
        try
        {
            return await response.Content.ReadFromJsonAsync(StorageJsonContext.Default.TokenResponse, ct);
        }
        catch (System.Text.Json.JsonException)
        {
            return null;
        }
    }
}

internal sealed class TokenResponse
{
    [JsonPropertyName("access_token")]
    public string? AccessToken { get; set; }

    [JsonPropertyName("refresh_token")]
    public string? RefreshToken { get; set; }

    [JsonPropertyName("expires_in")]
    public int? ExpiresIn { get; set; }

    [JsonPropertyName("error")]
    public string? Error { get; set; }

    [JsonPropertyName("error_description")]
    public string? ErrorDescription { get; set; }
}
