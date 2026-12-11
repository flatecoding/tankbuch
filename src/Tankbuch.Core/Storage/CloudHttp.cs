using System.Net;
using System.Net.Http.Headers;
using System.Text.Json.Serialization;
using Tankbuch.Core.Resources;
using Tankbuch.Core.Storage.OAuth;

namespace Tankbuch.Core.Storage;

/// <summary>Benutzerkonto beim Cloud-Anbieter (für Profilname und Wiedererkennung bei erneuter Anmeldung).</summary>
public sealed record CloudAccount(string Id, string Name, string? Email);

/// <summary>Ein Cloud-Speicher mit OAuth-Anmeldung.</summary>
public interface ICloudStorageClient : IRemoteFileStore
{
    Task<CloudAccount> GetAccountAsync(CancellationToken ct);
}

internal static class CloudHttp
{
    public static async Task<HttpRequestMessage> CreateAsync(HttpMethod method, string url, IAccessTokenSource tokens, CancellationToken ct)
    {
        var request = new HttpRequestMessage(method, url);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await tokens.GetAccessTokenAsync(ct));
        return request;
    }

    /// <summary>Wirft bei einem Fehler eine verständliche <see cref="RemoteStorageException"/>.</summary>
    public static void EnsureSuccess(HttpResponseMessage response, CloudProvider provider, string action, string? detail = null)
    {
        if (response.IsSuccessStatusCode)
        {
            return;
        }

        var name = provider.DisplayName();
        var message = response.StatusCode switch
        {
            HttpStatusCode.Unauthorized => Strings.CloudUnauthorized.Fmt(name),
            HttpStatusCode.Forbidden => Strings.CloudForbidden.Fmt(name),
            HttpStatusCode.InsufficientStorage => Strings.CloudStorageFull.Fmt(name),
            _ => detail ?? $"HTTP {(int)response.StatusCode} {response.ReasonPhrase}",
        };
        throw new RemoteStorageException(Strings.DavActionFailed.Fmt(action, message));
    }

    /// <summary>"Tankbuch/Unterordner/tankbuch.db" → ("Tankbuch/Unterordner", "tankbuch.db").</summary>
    public static (string Folder, string FileName) SplitPath(string path)
    {
        var segments = Segments(path);
        return segments.Length == 0
            ? (string.Empty, string.Empty)
            : (string.Join('/', segments[..^1]), segments[^1]);
    }

    public static string[] Segments(string path) =>
        path.Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}

/// <summary>JSON-Typen der Anbieter, per Source-Generator (trimm-sicher auf Android).</summary>
[JsonSerializable(typeof(TokenResponse))]
[JsonSerializable(typeof(GoogleFileList))]
[JsonSerializable(typeof(GoogleFile))]
[JsonSerializable(typeof(GoogleUserInfo))]
[JsonSerializable(typeof(GraphItem))]
[JsonSerializable(typeof(GraphUser))]
[JsonSerializable(typeof(DropboxMetadata))]
[JsonSerializable(typeof(DropboxError))]
[JsonSerializable(typeof(DropboxAccount))]
internal sealed partial class StorageJsonContext : JsonSerializerContext
{
}
