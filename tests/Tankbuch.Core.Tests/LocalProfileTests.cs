using System.Globalization;
using Tankbuch.Core.Data;
using Tankbuch.Core.Models;
using Tankbuch.Core.Profiles;

namespace Tankbuch.Core.Tests;

public sealed class LocalProfileTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "tankbuch-tests-" + Guid.NewGuid().ToString("N"));

    public LocalProfileTests()
    {
        Directory.CreateDirectory(_dir);
    }

    [Fact]
    public void Local_profile_has_no_nextcloud_data()
    {
        var profile = Profile.CreateLocal("  ");

        Assert.True(profile.IsLocal);
        Assert.Equal("Dieses Gerät", profile.DisplayName);
        Assert.Empty(profile.ServerUrl);
    }

    [Theory]
    [InlineData("Dieses Gerät")]
    [InlineData("This device")]
    [InlineData("")]
    public void Default_name_is_shown_in_the_current_language(string storedName)
    {
        var profile = new Profile { DisplayName = storedName, IsLocal = true };
        var before = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en-US");
            Assert.True(profile.HasDefaultName);
            Assert.Equal("This device", profile.Title);

            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("de-DE");
            Assert.Equal("Dieses Gerät", profile.Title);
        }
        finally
        {
            CultureInfo.CurrentUICulture = before;
        }
    }

    [Fact]
    public void Own_name_is_never_translated()
    {
        var profile = Profile.CreateLocal("Familienauto");
        Assert.False(profile.HasDefaultName);
        Assert.Equal("Familienauto", profile.Title);
    }

    [Fact]
    public void Connecting_keeps_id_and_sets_default_remote_path()
    {
        var profile = Profile.CreateLocal("Alex");
        var id = profile.Id;

        profile.ConnectToNextcloud("https://cloud.example.de", "login", "user");

        Assert.False(profile.IsLocal);
        Assert.Equal(id, profile.Id);
        Assert.Equal("Tankbuch", profile.RemoteFolder);
        Assert.Equal("tankbuch.db", profile.RemoteFileName);
        Assert.Equal("cloud.example.de", profile.ServerHost);
    }

    [Fact]
    public async Task Export_and_import_roundtrip_merges_entries()
    {
        var source = await TankbuchDatabase.OpenAsync(Path.Combine(_dir, "source.db"));
        await source.SaveVehicleAsync(new Vehicle { Id = "v", Name = "Seat" });
        await source.SaveEntryAsync(new FuelEntry { Id = "a", VehicleId = "v", OdometerKm = 1000 });

        var backup = Path.Combine(_dir, "backup", "tankbuch.db");
        await source.ExportToAsync(backup);
        await source.ExportToAsync(backup); // vorhandene Datei wird ersetzt
        await source.DisposeAsync();

        var target = await TankbuchDatabase.OpenAsync(Path.Combine(_dir, "target.db"));
        await target.SaveEntryAsync(new FuelEntry { Id = "b", VehicleId = "v", OdometerKm = 1500 });

        var imported = await target.ImportFromAsync(backup, Path.Combine(_dir, "tmp"));

        Assert.Equal(2, imported);
        Assert.Single(await target.GetVehiclesAsync());
        Assert.Equal(2, (await target.GetEntriesAsync("v")).Count);
        Assert.Equal(0, await target.ImportFromAsync(backup, Path.Combine(_dir, "tmp")));
        await target.DisposeAsync();
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_dir, recursive: true);
        }
        catch (IOException)
        {
        }
    }
}
