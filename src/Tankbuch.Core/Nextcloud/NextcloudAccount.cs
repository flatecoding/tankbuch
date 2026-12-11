using System.Net.Http.Headers;
using System.Text;
using Tankbuch.Core.Resources;
using Tankbuch.Core.Storage;

namespace Tankbuch.Core.Nextcloud;

/// <summary>Zugangsdaten für einen Nextcloud-Benutzer (App-Passwort, nie das echte Passwort).</summary>
/// <param name="ServerUrl">Basis-URL, z. B. https://cloud.example.de (ohne / am Ende).</param>
/// <param name="LoginName">Login-Name für Basic Auth (kann auch eine E-Mail-Adresse sein).</param>
/// <param name="UserId">Interne Benutzer-ID für WebDAV-Pfade (/remote.php/dav/files/{UserId}/…).</param>
/// <param name="AppPassword">App-Passwort aus dem Login Flow.</param>
public sealed record NextcloudAccount(string ServerUrl, string LoginName, string UserId, string AppPassword)
{
    public AuthenticationHeaderValue CreateAuthHeader() =>
        new("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes($"{LoginName}:{AppPassword}")));
}

public static class ServerUrl
{
    /// <summary>Ergänzt https:// und entfernt abschließende Schrägstriche bzw. "/index.php".</summary>
    public static string Normalize(string input)
    {
        var url = (input ?? string.Empty).Trim();
        if (url.Length == 0)
        {
            throw new ArgumentException(Strings.ServerUrlEmpty);
        }

        if (!url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
            !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            url = "https://" + url;
        }

        url = url.TrimEnd('/');
        if (url.EndsWith("/index.php", StringComparison.OrdinalIgnoreCase))
        {
            url = url[..^"/index.php".Length];
        }

        if (!Uri.TryCreate(url, UriKind.Absolute, out _))
        {
            throw new ArgumentException(Strings.ServerUrlInvalid.Fmt(input));
        }

        return url;
    }
}

public sealed class NextcloudException : RemoteStorageException
{
    public NextcloudException(string message, Exception? inner = null) : base(message, inner)
    {
    }
}
