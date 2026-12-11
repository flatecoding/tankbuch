using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Tankbuch.Core.Tests.Storage;

/// <summary>
/// Minimale Nachbauten der drei Cloud-APIs – nur das, was die Clients verwenden, aber mit derselben
/// Konfliktlogik wie die echten Dienste. So lässt sich jeder Client ohne Netz gegen dasselbe Szenario testen.
/// </summary>
public abstract class FakeCloudServer
{
    private int _version;

    public FakeHttpHandler Handler => field ??= new FakeHttpHandler(Respond);

    protected string NextVersion() => $"v{++_version}";

    protected abstract HttpResponseMessage Respond(RecordedRequest request);

    protected static string DecodedPath(Uri uri) => Uri.UnescapeDataString(uri.AbsolutePath);

    protected static Dictionary<string, string> Query(Uri uri) =>
        uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Select(p => p.Split('=', 2))
            .ToDictionary(p => Uri.UnescapeDataString(p[0]), p => p.Length > 1 ? Uri.UnescapeDataString(p[1]) : string.Empty);
}

public sealed class FakeDropbox : FakeCloudServer
{
    public Dictionary<string, (byte[] Content, string Rev)> Files { get; } = new(StringComparer.OrdinalIgnoreCase);

    protected override HttpResponseMessage Respond(RecordedRequest request)
    {
        Assert.Equal("Bearer test-token", request.Header("Authorization"));
        var arg = JsonNode.Parse(request.Header("Dropbox-API-Arg")!)!;
        var path = arg["path"]!.GetValue<string>();

        switch (request.Uri.AbsolutePath)
        {
            case "/2/files/download":
                if (!Files.TryGetValue(path, out var file))
                {
                    return FakeHttpHandler.Json("""{"error_summary":"path/not_found/.."}""", HttpStatusCode.Conflict);
                }

                var response = FakeHttpHandler.Bytes(file.Content);
                response.Headers.Add("Dropbox-API-Result", $$"""{"rev":"{{file.Rev}}"}""");
                return response;

            case "/2/files/upload":
                var mode = arg["mode"]!;
                var exists = Files.TryGetValue(path, out var current);
                var ok = mode is JsonValue
                    ? mode.GetValue<string>() == "add" && !exists
                    : mode[".tag"]!.GetValue<string>() == "update" && exists && current.Rev == mode["update"]!.GetValue<string>();
                if (!ok)
                {
                    return FakeHttpHandler.Json("""{"error_summary":"path/conflict/file/.."}""", HttpStatusCode.Conflict);
                }

                Files[path] = (request.Body, NextVersion());
                return FakeHttpHandler.Json("{}");

            default:
                return FakeHttpHandler.Status(HttpStatusCode.NotFound);
        }
    }
}

public sealed class FakeOneDrive : FakeCloudServer
{
    private const string Root = "/v1.0/me/drive/root";

    public Dictionary<string, (byte[] Content, string ETag)> Files { get; } = new(StringComparer.OrdinalIgnoreCase);

    public HashSet<string> Folders { get; } = new(StringComparer.OrdinalIgnoreCase);

    protected override HttpResponseMessage Respond(RecordedRequest request)
    {
        Assert.Equal("Bearer test-token", request.Header("Authorization"));
        var path = DecodedPath(request.Uri);
        Assert.StartsWith(Root, path);
        path = path[Root.Length..];

        if (request.Method == HttpMethod.Post && path.EndsWith("children", StringComparison.Ordinal))
        {
            var parent = path == "/children" ? string.Empty : path[2..^":/children".Length];
            var name = JsonNode.Parse(request.BodyText)!["name"]!.GetValue<string>();
            var folder = parent.Length == 0 ? name : $"{parent}/{name}";
            if (parent.Length > 0 && !Folders.Contains(parent))
            {
                return FakeHttpHandler.Status(HttpStatusCode.NotFound);
            }

            return Folders.Add(folder) ? FakeHttpHandler.Json("{}", HttpStatusCode.Created) : FakeHttpHandler.Status(HttpStatusCode.Conflict);
        }

        var isContent = path.EndsWith(":/content", StringComparison.Ordinal);
        var item = path[2..(isContent ? ^":/content".Length : ^0)];

        if (request.Method == HttpMethod.Get)
        {
            if (!Files.TryGetValue(item, out var file))
            {
                return FakeHttpHandler.Status(HttpStatusCode.NotFound);
            }

            return isContent ? FakeHttpHandler.Bytes(file.Content) : FakeHttpHandler.Json(new JsonObject { ["id"] = "x", ["eTag"] = file.ETag }.ToJsonString());
        }

        if (request.Method == HttpMethod.Put && isContent)
        {
            var exists = Files.TryGetValue(item, out var current);
            if (request.Header("If-Match") is { } ifMatch && (!exists || current.ETag != ifMatch))
            {
                return FakeHttpHandler.Status(HttpStatusCode.PreconditionFailed);
            }

            if (Query(request.Uri).GetValueOrDefault("@microsoft.graph.conflictBehavior") == "fail" && exists)
            {
                return FakeHttpHandler.Status(HttpStatusCode.Conflict);
            }

            Files[item] = (request.Body, $"\"{NextVersion()}\"");
            return FakeHttpHandler.Json("{}", exists ? HttpStatusCode.OK : HttpStatusCode.Created);
        }

        return FakeHttpHandler.Status(HttpStatusCode.MethodNotAllowed);
    }
}

public sealed class FakeGoogleDrive : FakeCloudServer
{
    private int _nextId;

    public sealed class Item
    {
        public required string Id { get; init; }

        public required string Name { get; init; }

        public required string Parent { get; init; }

        public bool IsFolder { get; init; }

        public byte[] Content { get; set; } = [];

        public string Version { get; set; } = "1";
    }

    public List<Item> Items { get; } = [];

    public Item? Find(string name, string parent) => Items.FirstOrDefault(i => i.Name == name && i.Parent == parent);

    protected override HttpResponseMessage Respond(RecordedRequest request)
    {
        Assert.Equal("Bearer test-token", request.Header("Authorization"));
        var path = request.Uri.AbsolutePath;
        var query = Query(request.Uri);

        if (request.Method == HttpMethod.Get && path == "/drive/v3/files")
        {
            var match = Regex.Match(query["q"], @"^name = '((?:[^'\\]|\\.)*)' and '([^']+)' in parents and trashed = false and mimeType (=|!=) ");
            Assert.True(match.Success, query["q"]);
            var name = Regex.Unescape(match.Groups[1].Value);
            var wantFolder = match.Groups[3].Value == "=";
            var files = new JsonArray(Items
                .Where(i => i.Name == name && i.Parent == match.Groups[2].Value && i.IsFolder == wantFolder)
                .Select(i => (JsonNode)new JsonObject { ["id"] = i.Id, ["version"] = i.Version })
                .ToArray());
            return FakeHttpHandler.Json(new JsonObject { ["files"] = files }.ToJsonString());
        }

        if (request.Method == HttpMethod.Get && path.StartsWith("/drive/v3/files/", StringComparison.Ordinal) && query["alt"] == "media")
        {
            var item = Items.Single(i => i.Id == path["/drive/v3/files/".Length..]);
            return FakeHttpHandler.Bytes(item.Content);
        }

        if (request.Method == HttpMethod.Post && path == "/drive/v3/files")
        {
            var body = JsonNode.Parse(request.BodyText)!;
            Assert.Equal("application/vnd.google-apps.folder", body["mimeType"]!.GetValue<string>());
            return Created(new Item { Id = NewId(), Name = body["name"]!.GetValue<string>(), Parent = body["parents"]![0]!.GetValue<string>(), IsFolder = true });
        }

        if (request.Method == HttpMethod.Post && path == "/upload/drive/v3/files" && query["uploadType"] == "multipart")
        {
            var (metadata, content) = ParseMultipart(request);
            return Created(new Item
            {
                Id = NewId(),
                Name = metadata["name"]!.GetValue<string>(),
                Parent = metadata["parents"]![0]!.GetValue<string>(),
                Content = content,
            });
        }

        if (request.Method == HttpMethod.Patch && path.StartsWith("/upload/drive/v3/files/", StringComparison.Ordinal))
        {
            var item = Items.Single(i => i.Id == path["/upload/drive/v3/files/".Length..]);
            item.Content = request.Body;
            item.Version = (int.Parse(item.Version) + 1).ToString();
            return FakeHttpHandler.Json($$"""{"id":"{{item.Id}}"}""");
        }

        return FakeHttpHandler.Status(HttpStatusCode.NotFound);
    }

    private string NewId() => $"id{++_nextId}";

    private HttpResponseMessage Created(Item item)
    {
        Items.Add(item);
        return FakeHttpHandler.Json($$"""{"id":"{{item.Id}}"}""");
    }

    /// <summary>multipart/related: Teil 1 = Metadaten (JSON), Teil 2 = Dateiinhalt. Für Tests mit Text-Inhalt genügt das.</summary>
    private static (JsonNode Metadata, byte[] Content) ParseMultipart(RecordedRequest request)
    {
        var boundary = Regex.Match(request.ContentType!, "boundary=\"?([^\";]+)\"?").Groups[1].Value;
        var parts = request.BodyText.Split("--" + boundary)
            .Select(p => p.Trim('\r', '\n'))
            .Where(p => p.Length > 0 && p != "--")
            .Select(p => p[(p.IndexOf("\r\n\r\n", StringComparison.Ordinal) + 4)..])
            .ToList();
        return (JsonNode.Parse(parts[0])!, Encoding.UTF8.GetBytes(parts[1]));
    }
}
