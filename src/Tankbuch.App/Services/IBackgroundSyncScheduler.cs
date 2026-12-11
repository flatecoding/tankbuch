namespace Tankbuch.App.Services;

/// <summary>Plattformspezifische Planung der Hintergrund-Synchronisation.</summary>
public interface IBackgroundSyncScheduler
{
    bool IsSupported { get; }

    /// <summary>Plant den periodischen Sync gemäß Einstellungen ein bzw. beendet ihn.</summary>
    void Apply(SettingsService settings);
}

public sealed class NoBackgroundSyncScheduler : IBackgroundSyncScheduler
{
    public bool IsSupported => false;

    public void Apply(SettingsService settings)
    {
    }
}
