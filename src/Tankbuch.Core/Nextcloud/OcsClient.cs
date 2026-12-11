using System.Text.Json;
using Tankbuch.Core.Resources;

namespace Tankbuch.Core.Nextcloud;

/// <summary>Kleine Helfer für die Nextcloud-OCS-API.</summary>
public sealed class OcsClient
{
    private readonly HttpClient _http;

    public OcsClient(HttpClient http)
    {
        _http = http;
    }

    /// <summary>
    /// Ermittelt die Benutzer-ID. Sie kann vom Login-Namen abweichen (z. B. Anmeldung per E-Mail)
    /// und wird für den WebDAV-Pfad benötigt.
    /// </summary>
    public async Task<(string UserId, string DisplayName)> GetCurrentUserAsync(NextcloudAccount account, CancellationToken ct)
    {
        using var request = CreateRequest(HttpMethod.Get, account, "/ocs/v2.php/cloud/user?format=json");
        using var response = await _http.SendAsync(request, ct);
        if (!response.IsSuccessStatusCode)
        {
            throw new NextcloudException(Strings.UserDataReadFailed.Fmt((int)response.StatusCode));
        }

        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        using var json = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
        var data = json.RootElement.GetProperty("ocs").GetProperty("data");
        var id = data.GetProperty("id").GetString()!;
        var displayName = data.TryGetProperty("display-name", out var dn) && dn.ValueKind == JsonValueKind.String
            ? dn.GetString()!
            : id;
        return (id, displayName);
    }

    /// <summary>Widerruft das App-Passwort (beim Entfernen eines Profils). Fehler werden ignoriert.</summary>
    public async Task<bool> TryRevokeAppPasswordAsync(NextcloudAccount account, CancellationToken ct)
    {
        try
        {
            using var request = CreateRequest(HttpMethod.Delete, account, "/ocs/v2.php/core/apppassword");
            using var response = await _http.SendAsync(request, ct);
            return response.IsSuccessStatusCode;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static HttpRequestMessage CreateRequest(HttpMethod method, NextcloudAccount account, string path)
    {
        var request = new HttpRequestMessage(method, account.ServerUrl + path);
        request.Headers.Authorization = account.CreateAuthHeader();
        request.Headers.Add("OCS-APIRequest", "true");
        request.Headers.Accept.ParseAdd("application/json");
        return request;
    }
}
