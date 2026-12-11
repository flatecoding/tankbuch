using Tankbuch.App.Services;

namespace Tankbuch.App;

public partial class App : Application
{
    private readonly AppShell _shell;
    private readonly SyncCoordinator _sync;
    private readonly SettingsService _settings;
    private readonly ProfileService _profiles;
    private readonly IBackgroundSyncScheduler _scheduler;

    public App(AppShell shell, SyncCoordinator sync, SettingsService settings, ProfileService profiles, IBackgroundSyncScheduler scheduler)
    {
        InitializeComponent();
        _shell = shell;
        _sync = sync;
        _settings = settings;
        _profiles = profiles;
        _scheduler = scheduler;

        // Gewähltes Design (hell/dunkel/wie System) vor dem ersten Anzeigen setzen.
        UserAppTheme = _settings.Theme;

        // Hintergrund-Sync gemäß Einstellungen (neu) einplanen.
        _scheduler.Apply(_settings);
        _settings.BackgroundSyncSettingsChanged += (_, _) => _scheduler.Apply(_settings);
    }

    protected override Window CreateWindow(IActivationState? activationState)
    {
        var window = new Window(_shell);
        window.Resumed += (_, _) =>
        {
            if (_settings.SyncOnResume && _profiles.ActiveProfile is { IsLocal: false })
            {
                _ = _sync.SyncAsync(SyncTrigger.AppResume);
            }
        };
        return window;
    }

    protected override void OnStart()
    {
        base.OnStart();
        if (_settings.SyncOnStart && _profiles.ActiveProfile is { IsLocal: false })
        {
            _ = _sync.SyncAsync(SyncTrigger.AppStart);
        }
    }
}
