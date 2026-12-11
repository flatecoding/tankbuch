namespace Tankbuch.App.Services;

/// <summary>Geräteweite Einstellungen (gelten für alle Profile).</summary>
public sealed class SettingsService
{
    private readonly IPreferences _prefs = Preferences.Default;

    public static IReadOnlyList<int> BackgroundIntervals { get; } = [15, 30, 60, 180, 360, 720];

    public event EventHandler? BackgroundSyncSettingsChanged;

    /// <summary>Beim Start der App synchronisieren.</summary>
    public bool SyncOnStart
    {
        get => _prefs.Get(nameof(SyncOnStart), true);
        set => _prefs.Set(nameof(SyncOnStart), value);
    }

    /// <summary>Synchronisieren, wenn die App wieder in den Vordergrund kommt.</summary>
    public bool SyncOnResume
    {
        get => _prefs.Get(nameof(SyncOnResume), true);
        set => _prefs.Set(nameof(SyncOnResume), value);
    }

    /// <summary>Wenige Sekunden nach dem Speichern eines Eintrags synchronisieren.</summary>
    public bool SyncAfterChange
    {
        get => _prefs.Get(nameof(SyncAfterChange), true);
        set => _prefs.Set(nameof(SyncAfterChange), value);
    }

    /// <summary>Periodisch im Hintergrund synchronisieren (auch wenn die App geschlossen ist).</summary>
    public bool BackgroundSyncEnabled
    {
        get => _prefs.Get(nameof(BackgroundSyncEnabled), false);
        set
        {
            _prefs.Set(nameof(BackgroundSyncEnabled), value);
            BackgroundSyncSettingsChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>Intervall in Minuten. Android erlaubt minimal 15 Minuten.</summary>
    public int BackgroundIntervalMinutes
    {
        get => Math.Max(15, _prefs.Get(nameof(BackgroundIntervalMinutes), 60));
        set
        {
            _prefs.Set(nameof(BackgroundIntervalMinutes), Math.Max(15, value));
            BackgroundSyncSettingsChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>Hell, dunkel oder wie im System eingestellt (<see cref="AppTheme.Unspecified"/>).</summary>
    public AppTheme Theme
    {
        get => _prefs.Get(nameof(Theme), (int)AppTheme.Unspecified) switch
        {
            (int)AppTheme.Light => AppTheme.Light,
            (int)AppTheme.Dark => AppTheme.Dark,
            _ => AppTheme.Unspecified,
        };
        set
        {
            _prefs.Set(nameof(Theme), (int)value);
            ApplyTheme();
        }
    }

    /// <summary>Setzt das Design für die laufende App; wirkt sofort auf alle Seiten.</summary>
    public void ApplyTheme()
    {
        if (Application.Current is { } app)
        {
            app.UserAppTheme = Theme;
        }
    }

    /// <summary>Automatische Synchronisation nur im WLAN (manuell geht immer).</summary>
    public bool WifiOnly
    {
        get => _prefs.Get(nameof(WifiOnly), false);
        set
        {
            _prefs.Set(nameof(WifiOnly), value);
            BackgroundSyncSettingsChanged?.Invoke(this, EventArgs.Empty);
        }
    }
}
