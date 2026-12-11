using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Tankbuch.Core.Resources;
using Tankbuch.Core.Storage.OAuth;

namespace Tankbuch.Core.Storage;

/// <summary>
/// Google Drive (REST v3). Drive kennt keine Pfade, nur Ordner-IDs – Pfade werden Ordner für Ordner aufgelöst.
/// Drive v3 bietet kein bedingtes Hochladen; deshalb wird die Version unmittelbar vor dem Hochladen
/// verglichen. Es bleibt ein sehr kleines Zeitfenster, in dem zwei Geräte gleichzeitig schreiben könnten.
/// </summary>
public sealed class GoogleDriveClient : ICloudStorageClient
{
    private const string FilesApi = "https://www.googleapis.com/drive/v3/files";
    private const string UploadApi = "https://www.googleapis.com/upload/drive/v3/files";
    private const string FolderMimeType = "application/vnd.google-apps.folder";
    private const CloudProvider Provider = CloudProvider.GoogleDrive;

    private readonly HttpClient _http;
    private readonly IAccessTokenSource _tokens;

    public GoogleDriveClient(HttpClient http, IAccessTokenSource tokens)
    {
        _http = http;
        _tokens = tokens;
    }

    public async Task<RemoteFile?> DownloadAsync(string path, CancellationToken ct)
    {
        var (folder, fileName) = CloudHttp.SplitPath(path);
        var folderId = await ResolveFolderAsync(folder, create: false, ct);
        if (folderId is null)
        {
            return null;
        }

        var file = await FindAsync(fileName, folderId, isFolder: false, ct);
        if (file?.Id is null)
        {
            return null;
        }

        using var request = await CloudHttp.CreateAsync(HttpMethod.Get, $"{FilesApi}/{file.Id}?alt=media", _tokens, ct);
        using var response = await _http.SendAsync(request, ct);
        CloudHttp.EnsureSuccess(response, Provider, Strings.DavActionDownload);
        return new RemoteFile(await response.Content.ReadAsByteArrayAsync(ct), file.Version);
    }

    public async Task EnsureFolderAsync(string folder, CancellationToken ct) =>
        await ResolveFolderAsync(folder, create: true, ct);

    public async Task<UploadOutcome> UploadAsync(string path, byte[] content, string? expectedVersion, CancellationToken ct)
    {
        var (folder, fileName) = CloudHttp.SplitPath(path);
        var folderId = await ResolveFolderAsync(folder, create: true, ct) ?? "root";
        var existing = await FindAsync(fileName, folderId, isFolder: false, ct);

        HttpRequestMessage request;
        if (expectedVersion is null)
        {
            if (existing is not null)
            {
                return UploadOutcome.Conflict;
            }

            var metadata = new JsonObject { ["name"] = fileName, ["parents"] = new JsonArray(folderId) };
            var multipart = new MultipartContent("related")
            {
                new StringContent(metadata.ToJsonString(), Encoding.UTF8, "application/json"),
                Binary(content),
            };
            request = await CloudHttp.CreateAsync(HttpMethod.Post, $"{UploadApi}?uploadType=multipart&fields=id", _tokens, ct);
            request.Content = multipart;
        }
        else
        {
            if (existing?.Id is null || existing.Version != expectedVersion)
            {
                return UploadOutcome.Conflict;
            }

            request = await CloudHttp.CreateAsync(HttpMethod.Patch, $"{UploadApi}/{existing.Id}?uploadType=media&fields=id", _tokens, ct);
            request.Content = Binary(content);
        }

        using (request)
        using (var response = await _http.SendAsync(request, ct))
        {
            CloudHttp.EnsureSuccess(response, Provider, Strings.DavActionUpload);
        }

        return UploadOutcome.Success;
    }

    public async Task<CloudAccount> GetAccountAsync(CancellationToken ct)
    {
        using var request = await CloudHttp.CreateAsync(HttpMethod.Get, "https://openidconnect.googleapis.com/v1/userinfo", _tokens, ct);
        using var response = await _http.SendAsync(request, ct);
        CloudHttp.EnsureSuccess(response, Provider, Strings.DavActionDownload);
        var user = await response.Content.ReadFromJsonAsync(StorageJsonContext.Default.GoogleUserInfo, ct);
        return new CloudAccount(user?.Sub ?? string.Empty, user?.Name ?? user?.Email ?? Provider.DisplayName(), user?.Email);
    }

    /// <summary>Widerruft den Zugriff der App auf das Google-Konto (Refresh- oder Zugriffstoken).</summary>
    public static async Task TryRevokeAsync(HttpClient http, string token, CancellationToken ct)
    {
        try
        {
            using var _ = await http.PostAsync(
                "https://oauth2.googleapis.com/revoke",
                new FormUrlEncodedContent(new Dictionary<string, string> { ["token"] = token }),
                ct);
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException)
        {
            // Nicht kritisch: Der Zugriff lässt sich auch im Google-Konto entfernen.
        }
    }

    /// <summary>Ordnerpfad → ID; "" ist der Stammordner. Ohne <paramref name="create"/> null, wenn etwas fehlt.</summary>
    private async Task<string?> ResolveFolderAsync(string folder, bool create, CancellationToken ct)
    {
        var parentId = "root";
        foreach (var name in CloudHttp.Segments(folder))
        {
            var existing = await FindAsync(name, parentId, isFolder: true, ct);
            if (existing?.Id is { } id)
            {
                parentId = id;
                continue;
            }

            if (!create)
            {
                return null;
            }

            parentId = await CreateFolderAsync(name, parentId, ct);
        }

        return parentId;
    }

    private async Task<GoogleFile?> FindAsync(string name, string parentId, bool isFolder, CancellationToken ct)
    {
        var query = BuildQuery(name, parentId, isFolder);
        var url = $"{FilesApi}?q={Uri.EscapeDataString(query)}&fields={Uri.EscapeDataString("files(id,version)")}" +
                  "&spaces=drive&orderBy=createdTime&pageSize=10";
        using var request = await CloudHttp.CreateAsync(HttpMethod.Get, url, _tokens, ct);
        using var response = await _http.SendAsync(request, ct);
        CloudHttp.EnsureSuccess(response, Provider, Strings.DavActionDownload);
        var list = await response.Content.ReadFromJsonAsync(StorageJsonContext.Default.GoogleFileList, ct);
        return list?.Files?.FirstOrDefault();
    }

    private async Task<string> CreateFolderAsync(string name, string parentId, CancellationToken ct)
    {
        var body = new JsonObject { ["name"] = name, ["mimeType"] = FolderMimeType, ["parents"] = new JsonArray(parentId) };
        using var request = await CloudHttp.CreateAsync(HttpMethod.Post, $"{FilesApi}?fields=id", _tokens, ct);
        request.Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
        using var response = await _http.SendAsync(request, ct);
        CloudHttp.EnsureSuccess(response, Provider, Strings.DavActionCreateFolder.Fmt(name));
        var created = await response.Content.ReadFromJsonAsync(StorageJsonContext.Default.GoogleFile, ct);
        return created?.Id ?? throw new RemoteStorageException(Strings.DavActionCreateFolder.Fmt(name));
    }

    /// <summary>Suchausdruck der Drive-API; Namen werden für '…' maskiert.</summary>
    internal static string BuildQuery(string name, string parentId, bool isFolder)
    {
        var escaped = name.Replace("\\", "\\\\").Replace("'", "\\'");
        var mime = isFolder ? $"mimeType = '{FolderMimeType}'" : $"mimeType != '{FolderMimeType}'";
        return $"name = '{escaped}' and '{parentId}' in parents and trashed = false and {mime}";
    }

    private static ByteArrayContent Binary(byte[] content)
    {
        var part = new ByteArrayContent(content);
        part.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        return part;
    }
}

internal sealed class GoogleFileList
{
    [JsonPropertyName("files")]
    public List<GoogleFile>? Files { get; set; }
}

internal sealed class GoogleFile
{
    [JsonPropertyName("id")]
    public string? Id { get; set; }

    [JsonPropertyName("version")]
    public string? Version { get; set; }
}

internal sealed class GoogleUserInfo
{
    [JsonPropertyName("sub")]
    public string? Sub { get; set; }

    [JsonPropertyName("name")]
    public string? Name { get; set; }

    [JsonPropertyName("email")]
    public string? Email { get; set; }
}
