namespace Tankbuch.Core.Storage.OAuth;

/// <summary>Liefert ein gültiges Zugriffstoken für die Cloud-Clients.</summary>
public interface IAccessTokenSource
{
    Task<string> GetAccessTokenAsync(CancellationToken ct);
}

/// <summary>
/// Hält das kurzlebige Zugriffstoken im Speicher und erneuert es mit dem Refresh-Token, kurz bevor es abläuft.
/// Liefert der Anbieter ein neues Refresh-Token, wird es über <c>onRefreshTokenChanged</c> gespeichert.
/// </summary>
public sealed class OAuthTokenSource : IAccessTokenSource
{
    private static readonly TimeSpan Margin = TimeSpan.FromMinutes(2);

    private readonly OAuthClient _client;
    private readonly Func<string, Task> _onRefreshTokenChanged;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private string _refreshToken;
    private OAuthTokens? _current;

    public OAuthTokenSource(OAuthClient client, string refreshToken, Func<string, Task> onRefreshTokenChanged, OAuthTokens? initial = null)
    {
        _client = client;
        _refreshToken = refreshToken;
        _onRefreshTokenChanged = onRefreshTokenChanged;
        _current = initial;
    }

    public async Task<string> GetAccessTokenAsync(CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try
        {
            if (_current is { } token && token.ExpiresAt - Margin > DateTimeOffset.UtcNow)
            {
                return token.AccessToken;
            }

            var fresh = await _client.RefreshAsync(_refreshToken, ct);
            _current = fresh;
            if (!string.IsNullOrEmpty(fresh.RefreshToken) && fresh.RefreshToken != _refreshToken)
            {
                _refreshToken = fresh.RefreshToken;
                await _onRefreshTokenChanged(fresh.RefreshToken);
            }

            return fresh.AccessToken;
        }
        finally
        {
            _gate.Release();
        }
    }
}
