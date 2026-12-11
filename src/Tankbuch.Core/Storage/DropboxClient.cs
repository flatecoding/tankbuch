using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Tankbuch.Core.Resources;
using Tankbuch.Core.Storage.OAuth;

namespace Tankbuch.Core.Storage;

/// <summary>
/// Dropbox (API v2). Hochladen im Modus "update" mit der zuletzt gelesenen Revision bzw. "add" –
/// Dropbox lehnt ab, wenn die Datei inzwischen geändert wurde. Fehlende Ordner legt Dropbox selbst an.
/// </summary>
public sealed class DropboxClient : ICloudStorageClient
{
    private const string ContentApi = "https://content.dropboxapi.com/2";
    private const string Api = "https://api.dropboxapi.com/2";
    private const CloudProvider Provider = CloudProvider.Dropbox;

    private readonly HttpClient _http;
    private readonly IAccessTokenSource _tokens;

    public DropboxClient(HttpClient http, IAccessTokenSource tokens)
    {
        _http = http;
        _tokens = tokens;
    }

    public async Task<RemoteFile?> DownloadAsync(string path, CancellationToken ct)
    {
        using var request = await CloudHttp.CreateAsync(HttpMethod.Post, $"{ContentApi}/files/download", _tokens, ct);
        request.Headers.TryAddWithoutValidation("Dropbox-API-Arg", new JsonObject { ["path"] = DropboxPath(path) }.ToJsonString());
        using var response = await _http.SendAsync(request, ct);

        if (response.StatusCode == HttpStatusCode.Conflict)
        {
            var error = await ReadErrorAsync(response, ct);
            if (error.StartsWith("path/not_found", StringComparison.Ordinal))
            {
                return null;
            }

            CloudHttp.EnsureSuccess(response, Provider, Strings.DavActionDownload, error);
        }

        CloudHttp.EnsureSuccess(response, Provider, Strings.DavActionDownload);
        string? rev = null;
        if (response.Headers.TryGetValues("Dropbox-API-Result", out var values))
        {
            rev = JsonSerializer.Deserialize(values.First(), StorageJsonContext.Default.DropboxMetadata)?.Rev;
        }

        return new RemoteFile(await response.Content.ReadAsByteArrayAsync(ct), rev);
    }

    /// <summary>Nichts zu tun – beim Hochladen legt Dropbox fehlende Ordner automatisch an.</summary>
    public Task EnsureFolderAsync(string folder, CancellationToken ct) => Task.CompletedTask;

    public async Task<UploadOutcome> UploadAsync(string path, byte[] content, string? expectedVersion, CancellationToken ct)
    {
        JsonNode mode = expectedVersion is null
            ? JsonValue.Create("add")
            : new JsonObject { [".tag"] = "update", ["update"] = expectedVersion };
        var arg = new JsonObject
        {
            ["path"] = DropboxPath(path),
            ["mode"] = mode,
            ["autorename"] = false,
            ["mute"] = true,
            ["strict_conflict"] = true,
        };

        using var request = await CloudHttp.CreateAsync(HttpMethod.Post, $"{ContentApi}/files/upload", _tokens, ct);
        // Der Standard-Encoder maskiert Nicht-ASCII-Zeichen (\u00e4) – HTTP-Header müssen ASCII sein.
        request.Headers.TryAddWithoutValidation("Dropbox-API-Arg", arg.ToJsonString());
        request.Content = new ByteArrayContent(content);
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        using var response = await _http.SendAsync(request, ct);

        if (response.StatusCode == HttpStatusCode.Conflict)
        {
            var error = await ReadErrorAsync(response, ct);
            if (error.StartsWith("path/conflict", StringComparison.Ordinal))
            {
                return UploadOutcome.Conflict;
            }

            if (error.StartsWith("path/insufficient_space", StringComparison.Ordinal))
            {
                throw new RemoteStorageException(Strings.DavActionFailed.Fmt(Strings.DavActionUpload, Strings.CloudStorageFull.Fmt(Provider.DisplayName())));
            }

            CloudHttp.EnsureSuccess(response, Provider, Strings.DavActionUpload, error);
        }

        CloudHttp.EnsureSuccess(response, Provider, Strings.DavActionUpload);
        return UploadOutcome.Success;
    }

    public async Task<CloudAccount> GetAccountAsync(CancellationToken ct)
    {
        using var request = await CloudHttp.CreateAsync(HttpMethod.Post, $"{Api}/users/get_current_account", _tokens, ct);
        using var response = await _http.SendAsync(request, ct);
        CloudHttp.EnsureSuccess(response, Provider, Strings.DavActionDownload);
        var account = await response.Content.ReadFromJsonAsync(StorageJsonContext.Default.DropboxAccount, ct);
        return new CloudAccount(account?.AccountId ?? string.Empty, account?.Name?.DisplayName ?? account?.Email ?? Provider.DisplayName(), account?.Email);
    }

    /// <summary>Widerruft das Token (und damit den Zugriff dieser Anmeldung).</summary>
    public async Task TryRevokeAsync(CancellationToken ct)
    {
        try
        {
            using var request = await CloudHttp.CreateAsync(HttpMethod.Post, $"{Api}/auth/token/revoke", _tokens, ct);
            using var _ = await _http.SendAsync(request, ct);
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or RemoteStorageException)
        {
            // Nicht kritisch: Der Zugriff lässt sich auch in den Dropbox-Einstellungen entfernen.
        }
    }

    /// <summary>"Tankbuch/tankbuch.db" → "/Tankbuch/tankbuch.db".</summary>
    internal static string DropboxPath(string path) => "/" + string.Join('/', CloudHttp.Segments(path));

    private static async Task<string> ReadErrorAsync(HttpResponseMessage response, CancellationToken ct)
    {
        try
        {
            var error = await response.Content.ReadFromJsonAsync(StorageJsonContext.Default.DropboxError, ct);
            return error?.ErrorSummary ?? string.Empty;
        }
        catch (JsonException)
        {
            return string.Empty;
        }
    }
}

internal sealed class DropboxMetadata
{
    [JsonPropertyName("rev")]
    public string? Rev { get; set; }
}

internal sealed class DropboxError
{
    [JsonPropertyName("error_summary")]
    public string? ErrorSummary { get; set; }
}

internal sealed class DropboxAccount
{
    [JsonPropertyName("account_id")]
    public string? AccountId { get; set; }

    [JsonPropertyName("email")]
    public string? Email { get; set; }

    [JsonPropertyName("name")]
    public DropboxName? Name { get; set; }
}

internal sealed class DropboxName
{
    [JsonPropertyName("display_name")]
    public string? DisplayName { get; set; }
}
