using System.Net;
using Tankbuch.Core.Resources;
using Tankbuch.Core.Storage;
using Tankbuch.Core.Storage.OAuth;

namespace Tankbuch.Core.Tests.Storage;

public sealed class OAuthTests
{
    [Fact]
    public void Challenge_is_base64url_of_sha256_without_padding()
    {
        // Vergleichswert unabhängig berechnet: base64.urlsafe_b64encode(hashlib.sha256(verifier).digest()).rstrip("=")
        Assert.Equal("NVowgp7DKMG59xIOvUa6rIsIGIJNns9ytmxz9A1E43o", Pkce.CreateChallenge("dBjftJeZ4CVP-mJ92IG7tsOXW73Bh2KSjWWzBXw3Zx4"));
    }

    [Fact]
    public void Verifier_is_url_safe_and_long_enough()
    {
        var verifier = Pkce.CreateVerifier();

        Assert.InRange(verifier.Length, 43, 128);
        Assert.Matches("^[A-Za-z0-9_-]+$", verifier);
        Assert.NotEqual(verifier, Pkce.CreateVerifier());
    }

    [Fact]
    public void Authorize_url_contains_pkce_and_provider_parameters()
    {
        var client = new OAuthClient(new HttpClient(), OAuthEndpoints.Dropbox, "app key", "io.github.flatecoding.tankbuch://oauth2redirect");

        var url = new Uri(client.BuildAuthorizeUrl("st", "ch"));
        var query = Parse(url.Query);

        Assert.Equal("www.dropbox.com", url.Host);
        Assert.Equal("app key", query["client_id"]);
        Assert.Equal("code", query["response_type"]);
        Assert.Equal("io.github.flatecoding.tankbuch://oauth2redirect", query["redirect_uri"]);
        Assert.Equal("st", query["state"]);
        Assert.Equal("ch", query["code_challenge"]);
        Assert.Equal("S256", query["code_challenge_method"]);
        Assert.Equal("offline", query["token_access_type"]);
    }

    [Fact]
    public async Task Code_is_exchanged_with_the_verifier()
    {
        var handler = new FakeHttpHandler(_ => FakeHttpHandler.Json("""{"access_token":"at","refresh_token":"rt","expires_in":3600}"""));
        var client = new OAuthClient(new HttpClient(handler), OAuthEndpoints.Google, "id", "io.github.flatecoding.tankbuch:/oauth2redirect");

        var tokens = await client.ExchangeCodeAsync("the-code", "the-verifier", default);

        Assert.Equal("at", tokens.AccessToken);
        Assert.Equal("rt", tokens.RefreshToken);
        Assert.InRange(tokens.ExpiresAt, DateTimeOffset.UtcNow.AddMinutes(59), DateTimeOffset.UtcNow.AddMinutes(61));
        var form = Parse(handler.Requests.Single().BodyText);
        Assert.Equal("authorization_code", form["grant_type"]);
        Assert.Equal("the-code", form["code"]);
        Assert.Equal("the-verifier", form["code_verifier"]);
        Assert.False(form.ContainsKey("client_secret"));
    }

    [Fact]
    public async Task Revoked_refresh_token_asks_to_sign_in_again()
    {
        var handler = new FakeHttpHandler(_ => FakeHttpHandler.Json("""{"error":"invalid_grant"}""", HttpStatusCode.BadRequest));
        var client = new OAuthClient(new HttpClient(handler), OAuthEndpoints.Microsoft, "id", "x://y");

        var ex = await Assert.ThrowsAsync<RemoteStorageException>(() => client.RefreshAsync("old", default));

        Assert.Equal(Strings.CloudSignInExpired, ex.Message);
    }

    [Fact]
    public async Task Access_token_is_reused_until_shortly_before_it_expires()
    {
        var calls = 0;
        var handler = new FakeHttpHandler(_ =>
        {
            calls++;
            return FakeHttpHandler.Json($$"""{"access_token":"at{{calls}}","expires_in":3600}""");
        });
        var source = new OAuthTokenSource(
            new OAuthClient(new HttpClient(handler), OAuthEndpoints.Google, "id", "x:/y"), "rt", _ => Task.CompletedTask);

        Assert.Equal("at1", await source.GetAccessTokenAsync(default));
        Assert.Equal("at1", await source.GetAccessTokenAsync(default));
        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task Rotated_refresh_token_is_stored()
    {
        var handler = new FakeHttpHandler(_ => FakeHttpHandler.Json("""{"access_token":"at","refresh_token":"rt2","expires_in":3600}"""));
        string? stored = null;
        var expired = new OAuthTokens("old", "rt1", DateTimeOffset.UtcNow.AddSeconds(30));
        var source = new OAuthTokenSource(
            new OAuthClient(new HttpClient(handler), OAuthEndpoints.Microsoft, "id", "x://y"),
            "rt1",
            token => { stored = token; return Task.CompletedTask; },
            expired);

        Assert.Equal("at", await source.GetAccessTokenAsync(default));
        Assert.Equal("rt2", stored);
        Assert.Equal("rt1", Parse(handler.Requests.Single().BodyText)["refresh_token"]);
    }

    private static Dictionary<string, string> Parse(string query) =>
        query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Select(p => p.Split('=', 2))
            .ToDictionary(p => Uri.UnescapeDataString(p[0].Replace('+', ' ')), p => Uri.UnescapeDataString(p[1].Replace('+', ' ')));
}
