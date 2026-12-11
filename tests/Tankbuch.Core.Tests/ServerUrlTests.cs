using Tankbuch.Core.Nextcloud;

namespace Tankbuch.Core.Tests;

public class ServerUrlTests
{
    [Theory]
    [InlineData("cloud.example.de", "https://cloud.example.de")]
    [InlineData("https://cloud.example.de/", "https://cloud.example.de")]
    [InlineData("https://example.de/nextcloud/index.php", "https://example.de/nextcloud")]
    [InlineData(" http://192.168.1.10:8080 ", "http://192.168.1.10:8080")]
    public void Normalizes(string input, string expected) =>
        Assert.Equal(expected, ServerUrl.Normalize(input));
}
