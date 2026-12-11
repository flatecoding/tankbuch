using Tankbuch.App.Services;
using Tankbuch.App.Views;

namespace Tankbuch.App;

public partial class AppShell : Shell
{
    public const string LoginRoute = "//login";
    public const string VehiclesRoute = "//main/vehicles";
    public const string SettingsRoute = "//main/settings";
    public const string StatisticsRoute = "//main/statistics";

    public AppShell(ProfileService profiles)
    {
        InitializeComponent();

        Routing.RegisterRoute(nameof(EntriesPage), typeof(EntriesPage));
        Routing.RegisterRoute(nameof(EntryEditPage), typeof(EntryEditPage));
        Routing.RegisterRoute(nameof(VehicleEditPage), typeof(VehicleEditPage));
        Routing.RegisterRoute(nameof(ProfilesPage), typeof(ProfilesPage));

        // Ohne Profil startet die App auf der Anmeldeseite, sonst direkt bei den Fahrzeugen.
        CurrentItem = profiles.HasProfiles ? MainTabs : LoginItem;
    }
}
