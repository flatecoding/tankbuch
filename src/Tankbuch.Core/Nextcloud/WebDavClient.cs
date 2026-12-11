using System.Net;
using System.Net.Http.Headers;
using Tankbuch.Core.Resources;

namespace Tankbuch.Core.Nextcloud;

public sealed record RemoteFile(byte[] Content, string? ETag);

public enum UploadOutcome
{
    Success,

    /// <summary>Die Datei wurde zwischenzeitlich von einem anderen Gerät geändert (HTTP 412).</summary>
    Conflict,
}

/// <summary>
/// Minimaler WebDAV-Client für genau eine Datei. Nutzt ETags (If-Match / If-None-Match),
/// damit zwei Geräte sich beim gleichzeitigen Hochladen nicht gegenseitig überschreiben.
/// </summary>
public sealed class WebDavClient
{
    private static readonly HttpMethod MkCol = new("MKCOL");

    private readonly HttpClient _http;
    private readonly NextcloudAccount _account;

    public WebDavClient(HttpClient http, NextcloudAccount account)
    {
        _http = http;
        _account = account;
    }

    /// <summary>Baut die WebDAV-URL für einen Pfad relativ zum Benutzerordner, z. B. "Tankbuch/tankbuch.db".</summary>
    public string BuildUrl(string relativePath)
    {
        var segments = relativePath
            .Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(Uri.EscapeDataString);
        return $"{_account.ServerUrl}/remote.php/dav/files/{Uri.EscapeDataString(_account.UserId)}/{string.Join('/', segments)}";
    }

    /// <summary>Lädt die Datei herunter. Liefert null, wenn sie (noch) nicht existiert.</summary>
    public async Task<RemoteFile?> DownloadAsync(string relativePath, CancellationToken ct)
    {
        using var request = CreateRequest(HttpMethod.Get, relativePath);
        using var response = await _http.SendAsync(request, ct);

        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        EnsureSuccess(response, Strings.DavActionDownload);
        var content = await response.Content.ReadAsByteArrayAsync(ct);
        return new RemoteFile(content, GetETag(response));
    }

    /// <summary>
    /// Lädt die Datei hoch. Mit <paramref name="expectedETag"/> nur, wenn sie sich seit dem Download
    /// nicht geändert hat; ohne ETag nur, wenn sie noch nicht existiert.
    /// </summary>
    public async Task<UploadOutcome> UploadAsync(string relativePath, byte[] content, string? expectedETag, CancellationToken ct)
    {
        using var request = CreateRequest(HttpMethod.Put, relativePath);
        request.Content = new ByteArrayContent(content);
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/vnd.sqlite3");

        if (expectedETag is null)
        {
            request.Headers.TryAddWithoutValidation("If-None-Match", "*");
        }
        else
        {
            request.Headers.TryAddWithoutValidation("If-Match", expectedETag);
        }

        using var response = await _http.SendAsync(request, ct);
        if (response.StatusCode == HttpStatusCode.PreconditionFailed)
        {
            return UploadOutcome.Conflict;
        }

        EnsureSuccess(response, Strings.DavActionUpload);
        return UploadOutcome.Success;
    }

    /// <summary>Legt alle Ordner des Pfads an (bereits vorhandene werden übersprungen).</summary>
    public async Task EnsureFolderAsync(string relativeFolder, CancellationToken ct)
    {
        var segments = relativeFolder.Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var current = string.Empty;

        foreach (var segment in segments)
        {
            current = current.Length == 0 ? segment : $"{current}/{segment}";
            using var request = CreateRequest(MkCol, current);
            using var response = await _http.SendAsync(request, ct);

            // 201 = angelegt, 405 = existiert bereits
            if (response.StatusCode is HttpStatusCode.Created or HttpStatusCode.MethodNotAllowed)
            {
                continue;
            }

            EnsureSuccess(response, Strings.DavActionCreateFolder.Fmt(current));
        }
    }

    private HttpRequestMessage CreateRequest(HttpMethod method, string relativePath)
    {
        var request = new HttpRequestMessage(method, BuildUrl(relativePath));
        request.Headers.Authorization = _account.CreateAuthHeader();
        return request;
    }

    private static string? GetETag(HttpResponseMessage response)
    {
        if (response.Headers.TryGetValues("ETag", out var values))
        {
            return values.FirstOrDefault();
        }

        return response.Headers.ETag?.ToString();
    }

    private static void EnsureSuccess(HttpResponseMessage response, string action)
    {
        if (response.IsSuccessStatusCode)
        {
            return;
        }

        var message = response.StatusCode switch
        {
            HttpStatusCode.Unauthorized => Strings.DavUnauthorized,
            HttpStatusCode.Forbidden => Strings.DavForbidden,
            HttpStatusCode.InsufficientStorage => Strings.DavInsufficientStorage,
            _ => $"HTTP {(int)response.StatusCode} {response.ReasonPhrase}",
        };
        throw new NextcloudException(Strings.DavActionFailed.Fmt(action, message));
    }
}
