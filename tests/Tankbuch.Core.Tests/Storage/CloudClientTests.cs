using System.Net;
using System.Text;
using Tankbuch.Core.Storage;

namespace Tankbuch.Core.Tests.Storage;

/// <summary>Dasselbe Szenario für alle drei Anbieter – so verhält sich der Sync überall gleich.</summary>
public sealed class CloudClientTests
{
    private const string Path = "Tankbuch/Familie/tankbuch.db";

    public static TheoryData<string> Providers => ["Dropbox", "OneDrive", "GoogleDrive"];

    private static (ICloudStorageClient Client, FakeCloudServer Server) Create(string provider)
    {
        FakeCloudServer server = provider switch
        {
            "Dropbox" => new FakeDropbox(),
            "OneDrive" => new FakeOneDrive(),
            _ => new FakeGoogleDrive(),
        };
        var http = new HttpClient(server.Handler);
        ICloudStorageClient client = provider switch
        {
            "Dropbox" => new DropboxClient(http, new FixedToken()),
            "OneDrive" => new OneDriveClient(http, new FixedToken()),
            _ => new GoogleDriveClient(http, new FixedToken()),
        };
        return (client, server);
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task Missing_file_is_null(string provider)
    {
        var (client, _) = Create(provider);

        Assert.Null(await client.DownloadAsync(Path, default));
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task Upload_and_download_round_trip(string provider)
    {
        var (client, _) = Create(provider);

        await client.EnsureFolderAsync("Tankbuch/Familie", default);
        await client.EnsureFolderAsync("Tankbuch/Familie", default);
        Assert.Equal(UploadOutcome.Success, await client.UploadAsync(Path, Bytes("eins"), null, default));

        var file = await client.DownloadAsync(Path, default);
        Assert.NotNull(file);
        Assert.Equal("eins", Encoding.UTF8.GetString(file.Content));
        Assert.False(string.IsNullOrEmpty(file.Version));
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task New_file_is_not_created_twice(string provider)
    {
        var (client, _) = Create(provider);
        await client.EnsureFolderAsync("Tankbuch/Familie", default);
        await client.UploadAsync(Path, Bytes("Gerät A"), null, default);

        var outcome = await client.UploadAsync(Path, Bytes("Gerät B"), null, default);

        Assert.Equal(UploadOutcome.Conflict, outcome);
        Assert.Equal("Gerät A", Encoding.UTF8.GetString((await client.DownloadAsync(Path, default))!.Content));
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task Stale_version_is_rejected(string provider)
    {
        var (client, _) = Create(provider);
        await client.EnsureFolderAsync("Tankbuch/Familie", default);
        await client.UploadAsync(Path, Bytes("1"), null, default);
        var seenByA = (await client.DownloadAsync(Path, default))!;
        var seenByB = (await client.DownloadAsync(Path, default))!;

        Assert.Equal(UploadOutcome.Success, await client.UploadAsync(Path, Bytes("2 von B"), seenByB.Version, default));
        Assert.Equal(UploadOutcome.Conflict, await client.UploadAsync(Path, Bytes("2 von A"), seenByA.Version, default));

        var latest = (await client.DownloadAsync(Path, default))!;
        Assert.Equal("2 von B", Encoding.UTF8.GetString(latest.Content));
        Assert.NotEqual(seenByA.Version, latest.Version);
        Assert.Equal(UploadOutcome.Success, await client.UploadAsync(Path, Bytes("3 von A"), latest.Version, default));
    }

    [Fact]
    public async Task Google_folders_are_created_once_and_files_land_inside()
    {
        var server = new FakeGoogleDrive();
        var client = new GoogleDriveClient(new HttpClient(server.Handler), new FixedToken());

        await client.EnsureFolderAsync("Tankbuch/Familie", default);
        await client.EnsureFolderAsync("Tankbuch/Familie", default);
        await client.UploadAsync(Path, Bytes("x"), null, default);

        var tankbuch = server.Find("Tankbuch", "root")!;
        var familie = server.Find("Familie", tankbuch.Id)!;
        Assert.Equal(2, server.Items.Count(i => i.IsFolder));
        Assert.NotNull(server.Find("tankbuch.db", familie.Id));
    }

    [Fact]
    public void Google_query_escapes_quotes()
    {
        Assert.Equal(
            @"name = 'Alex\'s \\ Auto' and 'root' in parents and trashed = false and mimeType != 'application/vnd.google-apps.folder'",
            GoogleDriveClient.BuildQuery(@"Alex's \ Auto", "root", isFolder: false));
    }

    [Fact]
    public async Task OneDrive_upload_sends_if_match()
    {
        var server = new FakeOneDrive();
        var client = new OneDriveClient(new HttpClient(server.Handler), new FixedToken());
        server.Files["Tankbuch/tankbuch.db"] = (Bytes("1"), "\"e1\"");

        await client.UploadAsync("Tankbuch/tankbuch.db", Bytes("2"), "\"e1\"", default);

        Assert.Equal("\"e1\"", server.Handler.Requests.Last().Header("If-Match"));
    }

    [Fact]
    public async Task Dropbox_header_stays_ascii_for_umlauts()
    {
        var server = new FakeDropbox();
        var client = new DropboxClient(new HttpClient(server.Handler), new FixedToken());

        await client.UploadAsync("Fahrtenbücher/tankbuch.db", Bytes("x"), null, default);

        var header = server.Handler.Requests.Single().Header("Dropbox-API-Arg")!;
        Assert.All(header, c => Assert.True(c < 128, header));
        Assert.True(server.Files.ContainsKey("/Fahrtenbücher/tankbuch.db"));
    }

    [Fact]
    public async Task Unauthorized_is_reported_with_the_provider_name()
    {
        var handler = new FakeHttpHandler(_ => FakeHttpHandler.Status(HttpStatusCode.Unauthorized));
        var client = new OneDriveClient(new HttpClient(handler), new FixedToken());

        var ex = await Assert.ThrowsAsync<RemoteStorageException>(() => client.DownloadAsync(Path, default));

        Assert.Contains("OneDrive", ex.Message);
    }

    private static byte[] Bytes(string text) => Encoding.UTF8.GetBytes(text);
}
