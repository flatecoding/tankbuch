using Tankbuch.App.Services;
using Tankbuch.App.ViewModels;
using Tankbuch.App.Views;
using Tankbuch.Core.Nextcloud;

namespace Tankbuch.App;

public static class MauiProgram
{
    public static MauiApp CreateMauiApp()
    {
        var builder = MauiApp.CreateBuilder();
        builder.UseMauiApp<App>();
#if ANDROID
        // Statusleiste im Design der Titelleiste färben (siehe TankbuchShellRenderer)
        builder.ConfigureMauiHandlers(handlers => handlers.AddHandler<Shell, Droid.TankbuchShellRenderer>());
        // Zahlenfelder: Komma und Punkt als Dezimaltrenner (siehe DecimalEntryKeys)
        Droid.DecimalEntryKeys.Register();
#endif

        // Ein gemeinsamer HttpClient. SocketsHttpHandler statt des Android-Standard-Handlers,
        // weil dieser keine WebDAV-Methoden wie MKCOL unterstützt.
        builder.Services.AddSingleton(_ =>
        {
            var handler = new SocketsHttpHandler
            {
                UseCookies = false,
                PooledConnectionLifetime = TimeSpan.FromMinutes(5),
                AutomaticDecompression = System.Net.DecompressionMethods.All,
            };
            var http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(60) };
            // Erscheint in der Nextcloud unter Einstellungen → Sicherheit als Gerätename.
            http.DefaultRequestHeaders.UserAgent.TryParseAdd($"Tankbuch/{AppInfo.Current.VersionString} ({DeviceInfo.Current.Platform}; {DeviceInfo.Current.Model})");
            return http;
        });

        builder.Services.AddSingleton<LoginFlowV2Client>();
        builder.Services.AddSingleton<OcsClient>();
        builder.Services.AddSingleton<CloudStorageService>();

        builder.Services.AddSingleton<SettingsService>();
        builder.Services.AddSingleton<ProfileService>();
        builder.Services.AddSingleton<DatabaseProvider>();
        builder.Services.AddSingleton<SyncCoordinator>();

#if ANDROID
        builder.Services.AddSingleton<IBackgroundSyncScheduler, Droid.AndroidBackgroundSyncScheduler>();
#else
        builder.Services.AddSingleton<IBackgroundSyncScheduler, NoBackgroundSyncScheduler>();
#endif

        builder.Services.AddSingleton<AppShell>();

        builder.Services.AddTransient<LoginViewModel>();
        builder.Services.AddTransient<LoginPage>();
        builder.Services.AddTransient<VehiclesViewModel>();
        builder.Services.AddTransient<VehiclesPage>();
        builder.Services.AddTransient<VehicleEditViewModel>();
        builder.Services.AddTransient<VehicleEditPage>();
        builder.Services.AddTransient<EntriesViewModel>();
        builder.Services.AddTransient<EntriesPage>();
        builder.Services.AddTransient<EntryEditViewModel>();
        builder.Services.AddTransient<EntryEditPage>();
        builder.Services.AddTransient<StatisticsViewModel>();
        builder.Services.AddTransient<StatisticsPage>();
        builder.Services.AddTransient<SettingsViewModel>();
        builder.Services.AddTransient<SettingsPage>();
        builder.Services.AddTransient<ProfilesViewModel>();
        builder.Services.AddTransient<ProfilesPage>();

        return builder.Build();
    }
}
