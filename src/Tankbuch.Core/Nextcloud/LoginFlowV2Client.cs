using System.Net;
using System.Text.Json;
using Tankbuch.Core.Resources;

namespace Tankbuch.Core.Nextcloud;

public sealed record LoginFlowStart(Uri LoginUrl, string PollToken, Uri PollEndpoint);

public sealed record LoginFlowResult(string Server, string LoginName, string AppPassword);

/// <summary>
/// Nextcloud Login Flow v2:
/// 1. App fordert einen Login an und bekommt eine Browser-URL plus Poll-Token.
/// 2. Benutzer meldet sich im Browser an – mit Passwort + 2FA oder mit Passkey (WebAuthn),
///    je nachdem was die Nextcloud anbietet. Die App sieht das Passwort nie.
/// 3. App pollt, bis Nextcloud ein App-Passwort ausgibt (unter Einstellungen → Sicherheit
///    als "Gerät" sichtbar und dort jederzeit widerrufbar).
/// </summary>
public sealed class LoginFlowV2Client
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan FlowTimeout = TimeSpan.FromMinutes(20); // Gültigkeit laut Nextcloud

    private readonly HttpClient _http;

    public LoginFlowV2Client(HttpClient http)
    {
        _http = http;
    }

    public async Task<LoginFlowStart> StartAsync(string serverUrl, CancellationToken ct)
    {
        var server = ServerUrl.Normalize(serverUrl);
        using var response = await _http.PostAsync($"{server}/index.php/login/v2", content: null, ct);

        if (!response.IsSuccessStatusCode)
        {
            throw new NextcloudException(
                Strings.LoginServerUnexpected.Fmt(server, (int)response.StatusCode));
        }

        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        using var json = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
        var root = json.RootElement;

        var poll = root.GetProperty("poll");
        return new LoginFlowStart(
            new Uri(root.GetProperty("login").GetString()!),
            poll.GetProperty("token").GetString()!,
            new Uri(poll.GetProperty("endpoint").GetString()!));
    }

    public async Task<LoginFlowResult> WaitForCompletionAsync(LoginFlowStart start, CancellationToken ct)
    {
        var deadline = DateTime.UtcNow + FlowTimeout;

        while (DateTime.UtcNow < deadline)
        {
            ct.ThrowIfCancellationRequested();

            using var content = new FormUrlEncodedContent(new Dictionary<string, string> { ["token"] = start.PollToken });
            using var response = await _http.PostAsync(start.PollEndpoint, content, ct);

            if (response.StatusCode == HttpStatusCode.OK)
            {
                await using var stream = await response.Content.ReadAsStreamAsync(ct);
                using var json = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
                var root = json.RootElement;
                return new LoginFlowResult(
                    ServerUrl.Normalize(root.GetProperty("server").GetString()!),
                    root.GetProperty("loginName").GetString()!,
                    root.GetProperty("appPassword").GetString()!);
            }

            if (response.StatusCode != HttpStatusCode.NotFound)
            {
                throw new NextcloudException(Strings.LoginFailedHttp.Fmt((int)response.StatusCode));
            }

            await Task.Delay(PollInterval, ct);
        }

        throw new NextcloudException(Strings.LoginTimeout);
    }
}
