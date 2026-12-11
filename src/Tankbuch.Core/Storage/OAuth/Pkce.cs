using System.Security.Cryptography;
using System.Text;

namespace Tankbuch.Core.Storage.OAuth;

/// <summary>
/// PKCE (RFC 7636): Die App beweist beim Eintauschen des Codes, dass sie die Anmeldung selbst gestartet hat.
/// Ersetzt das Client-Secret, das eine App nicht geheim halten könnte.
/// </summary>
public static class Pkce
{
    /// <summary>Zufälliger Code-Verifier (43 Zeichen, Base64url).</summary>
    public static string CreateVerifier() => Base64Url(RandomNumberGenerator.GetBytes(32));

    /// <summary>Zufälliger Wert gegen untergeschobene Rücksprünge (OAuth "state").</summary>
    public static string CreateState() => Base64Url(RandomNumberGenerator.GetBytes(16));

    /// <summary>Code-Challenge zur Methode S256: Base64url(SHA-256(verifier)).</summary>
    public static string CreateChallenge(string verifier) => Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));

    private static string Base64Url(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
