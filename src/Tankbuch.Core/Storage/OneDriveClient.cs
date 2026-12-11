using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Tankbuch.Core.Resources;
using Tankbuch.Core.Storage.OAuth;

namespace Tankbuch.Core.Storage;

/// <summary>
/// OneDrive über Microsoft Graph, pfadbasiert ab dem Stammordner. Hochladen mit If-Match (eTag) bzw.
/// conflictBehavior=fail – damit überschreiben sich zwei Geräte nicht gegenseitig.
/// </summary>
public sealed class OneDriveClient : ICloudStorageClient
{
    private const string Root = "https://graph.microsoft.com/v1.0/me/drive/root";
    private const CloudProvider Provider = CloudProvider.OneDrive;

    private readonly HttpClient _http;
    private readonly IAccessTokenSource _tokens;

    public OneDriveClient(HttpClient http, IAccessTokenSource tokens)
    {
        _http = http;
        _tokens = tokens;
    }

    public async Task<RemoteFile?> DownloadAsync(string path, CancellationToken ct)
    {
        string? eTag;
        using (var request = await CloudHttp.CreateAsync(HttpMethod.Get, $"{ItemUrl(path)}?$select=id,eTag", _tokens, ct))
        using (var response = await _http.SendAsync(request, ct))
        {
            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                return null;
            }

            CloudHttp.EnsureSuccess(response, Provider, Strings.DavActionDownload);
            eTag = (await response.Content.ReadFromJsonAsync(StorageJsonContext.Default.GraphItem, ct))?.ETag;
        }

        // Liefert eine Weiterleitung auf eine vorab signierte Adresse; HttpClient folgt ihr ohne Token.
        using var contentRequest = await CloudHttp.CreateAsync(HttpMethod.Get, $"{ItemUrl(path)}:/content", _tokens, ct);
        using var contentResponse = await _http.SendAsync(contentRequest, ct);
        CloudHttp.EnsureSuccess(contentResponse, Provider, Strings.DavActionDownload);
        return new RemoteFile(await contentResponse.Content.ReadAsByteArrayAsync(ct), eTag);
    }

    public async Task EnsureFolderAsync(string folder, CancellationToken ct)
    {
        var current = string.Empty;
        foreach (var name in CloudHttp.Segments(folder))
        {
            var children = current.Length == 0 ? $"{Root}/children" : $"{ItemUrl(current)}:/children";
            var body = new JsonObject
            {
                ["name"] = name,
                ["folder"] = new JsonObject(),
                ["@microsoft.graph.conflictBehavior"] = "fail",
            };

            using var request = await CloudHttp.CreateAsync(HttpMethod.Post, children, _tokens, ct);
            request.Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
            using var response = await _http.SendAsync(request, ct);

            current = current.Length == 0 ? name : $"{current}/{name}";
            // 201 = angelegt, 409 = existiert bereits
            if (response.StatusCode != HttpStatusCode.Conflict)
            {
                CloudHttp.EnsureSuccess(response, Provider, Strings.DavActionCreateFolder.Fmt(current));
            }
        }
    }

    public async Task<UploadOutcome> UploadAsync(string path, byte[] content, string? expectedVersion, CancellationToken ct)
    {
        var url = $"{ItemUrl(path)}:/content";
        if (expectedVersion is null)
        {
            url += "?%40microsoft.graph.conflictBehavior=fail";
        }

        using var request = await CloudHttp.CreateAsync(HttpMethod.Put, url, _tokens, ct);
        request.Content = new ByteArrayContent(content);
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        if (expectedVersion is not null)
        {
            request.Headers.TryAddWithoutValidation("If-Match", expectedVersion);
        }

        using var response = await _http.SendAsync(request, ct);
        if (response.StatusCode is HttpStatusCode.PreconditionFailed or HttpStatusCode.Conflict)
        {
            return UploadOutcome.Conflict;
        }

        CloudHttp.EnsureSuccess(response, Provider, Strings.DavActionUpload);
        return UploadOutcome.Success;
    }

    public async Task<CloudAccount> GetAccountAsync(CancellationToken ct)
    {
        using var request = await CloudHttp.CreateAsync(
            HttpMethod.Get, "https://graph.microsoft.com/v1.0/me?$select=id,displayName,mail,userPrincipalName", _tokens, ct);
        using var response = await _http.SendAsync(request, ct);
        CloudHttp.EnsureSuccess(response, Provider, Strings.DavActionDownload);
        var user = await response.Content.ReadFromJsonAsync(StorageJsonContext.Default.GraphUser, ct);
        var email = user?.Mail ?? user?.UserPrincipalName;
        return new CloudAccount(user?.Id ?? string.Empty, user?.DisplayName ?? email ?? Provider.DisplayName(), email);
    }

    /// <summary>"Tankbuch/tankbuch.db" → …/root:/Tankbuch/tankbuch.db (Segmente maskiert).</summary>
    internal static string ItemUrl(string path) =>
        $"{Root}:/{string.Join('/', CloudHttp.Segments(path).Select(Uri.EscapeDataString))}";
}

internal sealed class GraphItem
{
    [JsonPropertyName("id")]
    public string? Id { get; set; }

    [JsonPropertyName("eTag")]
    public string? ETag { get; set; }
}

internal sealed class GraphUser
{
    [JsonPropertyName("id")]
    public string? Id { get; set; }

    [JsonPropertyName("displayName")]
    public string? DisplayName { get; set; }

    [JsonPropertyName("mail")]
    public string? Mail { get; set; }

    [JsonPropertyName("userPrincipalName")]
    public string? UserPrincipalName { get; set; }
}
