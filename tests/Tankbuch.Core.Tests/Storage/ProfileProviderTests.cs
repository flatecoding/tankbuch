using System.Text.Json;
using Tankbuch.Core.Profiles;
using Tankbuch.Core.Storage;

namespace Tankbuch.Core.Tests.Storage;

public sealed class ProfileProviderTests
{
    [Fact]
    public void Profiles_saved_before_cloud_support_stay_nextcloud_profiles()
    {
        const string json = """[{"Id":"p1","DisplayName":"Alex","IsLocal":false,"ServerUrl":"https://cloud.example.com","LoginName":"alex","UserId":"alex"}]""";

        var profile = JsonSerializer.Deserialize(json, ProfileJsonContext.Default.ListProfile)!.Single();

        Assert.Equal(CloudProvider.Nextcloud, profile.Provider);
        Assert.Equal("alex @ cloud.example.com", profile.AccountDisplay);
    }

    [Fact]
    public void Local_profile_can_be_connected_to_dropbox()
    {
        var profile = Profile.CreateLocal("Alex");
        var id = profile.Id;

        profile.ConnectToCloud(CloudProvider.Dropbox, "dbid:123", "alex@example.com");

        Assert.False(profile.IsLocal);
        Assert.Equal(id, profile.Id);
        Assert.Equal(CloudProvider.Dropbox, profile.Provider);
        Assert.Equal("dbid:123", profile.UserId);
        Assert.Equal("/Tankbuch/tankbuch.db", profile.RemotePathDisplay);
        Assert.Equal("alex@example.com @ Dropbox", profile.AccountDisplay);
    }

    [Fact]
    public void Provider_survives_saving()
    {
        var profile = new Profile { DisplayName = "Alex", Provider = CloudProvider.GoogleDrive };

        var json = JsonSerializer.Serialize([profile], ProfileJsonContext.Default.ListProfile);

        Assert.Equal(CloudProvider.GoogleDrive, JsonSerializer.Deserialize(json, ProfileJsonContext.Default.ListProfile)!.Single().Provider);
    }

    [Fact]
    public void Nextcloud_is_not_connected_through_oauth()
    {
        Assert.Throws<ArgumentException>(() => Profile.CreateLocal("x").ConnectToCloud(CloudProvider.Nextcloud, "a", "b"));
    }
}
