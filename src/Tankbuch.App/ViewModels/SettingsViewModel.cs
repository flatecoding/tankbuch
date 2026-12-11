using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Tankbuch.App.Services;
using Tankbuch.App.Views;
using SQLite;
using Tankbuch.Core.Sync;
using Tankbuch.App.Resources.Strings;
using Tankbuch.Core.Resources;
using Tankbuch.Core.Storage;
using System.Globalization;

namespace Tankbuch.App.ViewModels;

public sealed record IntervalOption(int Minutes, string Display)
{
    // Der Picker zeigt ToString() an.
    public override string ToString() => Display;
}

public sealed record ThemeOption(AppTheme Theme, string Display)
{
    public override string ToString() => Display;
}

public partial class SettingsViewModel : ObservableObject
{
    private readonly SettingsService _settings;
    private readonly ProfileService _profiles;
    private readonly DatabaseProvider _databases;
    private readonly SyncCoordinator _sync;
    private readonly IBackgroundSyncScheduler _scheduler;
    private bool _loading;

    [ObservableProperty]
    private string _profileName = string.Empty;

    [ObservableProperty]
    private string _profileServer = string.Empty;

    /// <summary>Aktives Profil ist lokal (ohne Netzwerkspeicher) – blendet Speicherort- und Sync-Bereiche aus.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSyncedProfile))]
    private bool _isLocalProfile;

    [ObservableProperty]
    private string _localDatabasePath = string.Empty;

    [ObservableProperty]
    private bool _isBackupBusy;

    /// <summary>Entwicklerbereich (nur Debug-Build, nur lokale Profile): Beispieldaten anlegen/entfernen.</summary>
    [ObservableProperty]
    private bool _showDeveloperTools;

    [ObservableProperty]
    private bool _hasDemoData;

    [ObservableProperty]
    private string _remoteHeader = string.Empty;

    /// <summary>Hinweis zum gemeinsamen Tankbuch – hängt vom Anbieter ab.</summary>
    [ObservableProperty]
    private string _shareHint = string.Empty;

    [ObservableProperty]
    private string _remoteFolder = string.Empty;

    [ObservableProperty]
    private string _remoteFileName = string.Empty;

    [ObservableProperty]
    private string _lastSyncText = string.Empty;

    [ObservableProperty]
    private bool _isSyncing;

    [ObservableProperty]
    private bool _syncOnStart;

    [ObservableProperty]
    private bool _syncOnResume;

    [ObservableProperty]
    private bool _syncAfterChange;

    [ObservableProperty]
    private bool _backgroundSyncEnabled;

    [ObservableProperty]
    private IntervalOption? _selectedInterval;

    [ObservableProperty]
    private bool _wifiOnly;

    [ObservableProperty]
    private ThemeOption? _selectedTheme;

    public SettingsViewModel(SettingsService settings, ProfileService profiles, DatabaseProvider databases, SyncCoordinator sync, IBackgroundSyncScheduler scheduler)
    {
        _settings = settings;
        _profiles = profiles;
        _databases = databases;
        _sync = sync;
        _scheduler = scheduler;
    }

    public IReadOnlyList<IntervalOption> Intervals { get; } = SettingsService.BackgroundIntervals
        .Select(m => new IntervalOption(m, m < 60
            ? AppResources.SettingsIntervalMinutes.Fmt(m)
            : m == 60 ? AppResources.SettingsIntervalHourly : AppResources.SettingsIntervalHours.Fmt(m / 60)))
        .ToList();

    public IReadOnlyList<ThemeOption> Themes { get; } =
    [
        new(AppTheme.Unspecified, AppResources.ThemeSystem),
        new(AppTheme.Light, AppResources.ThemeLight),
        new(AppTheme.Dark, AppResources.ThemeDark),
    ];

    public bool BackgroundSupported => _scheduler.IsSupported;

    public bool IsSyncedProfile => !IsLocalProfile;

    public void OnAppearing()
    {
        _sync.SyncCompleted += OnSyncCompleted;
        _sync.SyncingChanged += OnSyncingChanged;
        Load();
    }

    public void OnDisappearing()
    {
        _sync.SyncCompleted -= OnSyncCompleted;
        _sync.SyncingChanged -= OnSyncingChanged;
    }

    private void Load()
    {
        _loading = true;
        try
        {
            var profile = _profiles.ActiveProfile;
            ProfileName = profile?.Title ?? AppResources.SettingsNoProfile;
            IsLocalProfile = profile?.IsLocal == true;
            ProfileServer = profile switch
            {
                null => string.Empty,
                { IsLocal: true } => AppResources.SettingsLocalServer,
                _ => profile.AccountDisplay,
            };
            var provider = profile?.Provider ?? CloudProvider.Nextcloud;
            RemoteHeader = AppResources.SettingsRemoteHeader.Fmt(provider.DisplayName().ToUpper(CultureInfo.CurrentCulture));
            ShareHint = provider switch
            {
                CloudProvider.Nextcloud => AppResources.SettingsShareHint,
                CloudProvider.Dropbox => AppResources.SettingsShareHintDropbox,
                _ => AppResources.SettingsShareHintSameAccount.Fmt(provider.DisplayName()),
            };
            LocalDatabasePath = profile is null ? string.Empty : ProfileService.GetLocalDatabasePath(profile);
#if DEBUG
            ShowDeveloperTools = IsLocalProfile;
            if (ShowDeveloperTools)
            {
                _ = RefreshDemoStateAsync();
            }
#else
            ShowDeveloperTools = false;
#endif
            RemoteFolder = profile?.RemoteFolder ?? string.Empty;
            RemoteFileName = profile?.RemoteFileName ?? string.Empty;
            UpdateLastSync();

            SyncOnStart = _settings.SyncOnStart;
            SyncOnResume = _settings.SyncOnResume;
            SyncAfterChange = _settings.SyncAfterChange;
            BackgroundSyncEnabled = _settings.BackgroundSyncEnabled;
            WifiOnly = _settings.WifiOnly;
            SelectedInterval = Intervals.FirstOrDefault(i => i.Minutes == _settings.BackgroundIntervalMinutes) ?? Intervals[2];
            SelectedTheme = Themes.FirstOrDefault(t => t.Theme == _settings.Theme) ?? Themes[0];
            IsSyncing = _sync.IsSyncing;
        }
        finally
        {
            _loading = false;
        }
    }

    private void UpdateLastSync()
    {
        var profile = _profiles.ActiveProfile;
        if (profile is null || profile.IsLocal)
        {
            LastSyncText = string.Empty;
            return;
        }

        var status = profile.LastSyncSucceeded switch
        {
            true => $"✓ {profile.LastSyncMessage}",
            false => $"⚠ {profile.LastSyncMessage}",
            null => string.Empty,
        };
        LastSyncText = AppResources.SettingsLastSync.Fmt(Format.Relative(profile.LastSyncAt), status).Trim();
    }

    partial void OnSyncOnStartChanged(bool value)
    {
        if (!_loading) _settings.SyncOnStart = value;
    }

    partial void OnSyncOnResumeChanged(bool value)
    {
        if (!_loading) _settings.SyncOnResume = value;
    }

    partial void OnSyncAfterChangeChanged(bool value)
    {
        if (!_loading) _settings.SyncAfterChange = value;
    }

    partial void OnBackgroundSyncEnabledChanged(bool value)
    {
        if (!_loading) _settings.BackgroundSyncEnabled = value;
    }

    partial void OnSelectedIntervalChanged(IntervalOption? value)
    {
        if (!_loading && value is not null) _settings.BackgroundIntervalMinutes = value.Minutes;
    }

    partial void OnSelectedThemeChanged(ThemeOption? value)
    {
        if (!_loading && value is not null) _settings.Theme = value.Theme;
    }

    partial void OnWifiOnlyChanged(bool value)
    {
        if (!_loading) _settings.WifiOnly = value;
    }

    [RelayCommand]
    private async Task SyncNowAsync()
    {
        var result = await _sync.SyncAsync(SyncTrigger.Manual);
        UpdateLastSync();
        if (!result.Success)
        {
            await Dialogs.InfoAsync(AppResources.Sync, result.Message);
        }
    }

    [RelayCommand]
    private async Task SaveRemotePathAsync()
    {
        var profile = _profiles.ActiveProfile;
        if (profile is null)
        {
            return;
        }

        var folder = (RemoteFolder ?? string.Empty).Trim().Trim('/');
        var file = (RemoteFileName ?? string.Empty).Trim();
        if (file.Length == 0 || file.Contains('/'))
        {
            await Dialogs.InfoAsync(AppResources.SettingsFileName, AppResources.SettingsFileNameInvalid);
            return;
        }

        if (!file.EndsWith(".db", StringComparison.OrdinalIgnoreCase))
        {
            file += ".db";
        }

        var ok = await Dialogs.ConfirmAsync(
            AppResources.SettingsChangeLocationTitle,
            AppResources.SettingsChangeLocationMessage.Fmt(folder, file),
            AppResources.Apply);
        if (!ok)
        {
            return;
        }

        profile.RemoteFolder = folder;
        profile.RemoteFileName = file;
        _profiles.Update(profile);
        RemoteFolder = folder;
        RemoteFileName = file;
        await SyncNowAsync();
    }

    private async Task RefreshDemoStateAsync()
    {
        var db = await _databases.GetActiveAsync();
        var has = await db.HasDemoDataAsync();
        MainThread.BeginInvokeOnMainThread(() => HasDemoData = has);
    }

    /// <summary>Zwei Beispielfahrzeuge mit gut zwei Jahren Einträgen anlegen – zum Ausprobieren der Statistik.</summary>
    [RelayCommand]
    private async Task AddDemoDataAsync()
    {
        if (_profiles.ActiveProfile is not { IsLocal: true })
        {
            return;
        }

        var db = await _databases.GetActiveAsync();
        await db.AddDemoDataAsync(DateTime.Today);
        HasDemoData = true;
        await Dialogs.InfoAsync(AppResources.SettingsDemoTitle, AppResources.SettingsDemoAdded.Fmt(Strings.DemoDieselName, Strings.DemoElectricName));
    }

    [RelayCommand]
    private async Task RemoveDemoDataAsync()
    {
        var db = await _databases.GetActiveAsync();
        await db.RemoveDemoDataAsync();
        HasDemoData = false;
    }

    /// <summary>Lokales Profil mit einer Nextcloud verbinden (Login Flow, lokale Daten bleiben erhalten).</summary>
    [RelayCommand]
    private async Task ConnectStorageAsync()
    {
        var profile = _profiles.ActiveProfile;
        if (profile is not { IsLocal: true })
        {
            return;
        }

        await Shell.Current.GoToAsync($"{AppShell.LoginRoute}?connect={profile.Id}");
    }

    /// <summary>Kopie der Datenbank erstellen und über das Teilen-Menü weitergeben (Drive, E-Mail, Dateien …).</summary>
    [RelayCommand]
    private async Task ExportDatabaseAsync()
    {
        var profile = _profiles.ActiveProfile;
        if (profile is null || IsBackupBusy)
        {
            return;
        }

        IsBackupBusy = true;
        try
        {
            var db = await _databases.GetAsync(profile);
            var safeName = string.Concat(profile.Title.Split(Path.GetInvalidFileNameChars())).Replace(' ', '_');
            var fileName = $"Tankbuch_{safeName}_{DateTime.Now:yyyy-MM-dd_HHmm}.db";
            var target = Path.Combine(FileSystem.CacheDirectory, "export", fileName);
            await db.ExportToAsync(target);

            await Share.Default.RequestAsync(new ShareFileRequest
            {
                Title = AppResources.SettingsBackupShareTitle,
                File = new ShareFile(target, "application/x-sqlite3"),
            });
        }
        catch (Exception ex)
        {
            await Dialogs.InfoAsync(AppResources.SettingsExportFailed, ex.Message);
        }
        finally
        {
            IsBackupBusy = false;
        }
    }

    /// <summary>Eine Tankbuch-Datei (Sicherung) auswählen und mit den vorhandenen Daten zusammenführen.</summary>
    [RelayCommand]
    private async Task ImportDatabaseAsync()
    {
        var profile = _profiles.ActiveProfile;
        if (profile is null || IsBackupBusy)
        {
            return;
        }

        var ok = await Dialogs.ConfirmAsync(
            AppResources.SettingsImportTitle,
            AppResources.SettingsImportMessage,
            AppResources.SettingsImportChooseFile);
        if (!ok)
        {
            return;
        }

        FileResult? picked;
        try
        {
            picked = await FilePicker.Default.PickAsync(new PickOptions { PickerTitle = AppResources.SettingsImportPickerTitle });
        }
        catch (Exception ex)
        {
            await Dialogs.InfoAsync(AppResources.SettingsImportShort, ex.Message);
            return;
        }

        if (picked is null)
        {
            return;
        }

        IsBackupBusy = true;
        var tempDir = Path.Combine(FileSystem.CacheDirectory, "import");
        var copy = Path.Combine(tempDir, $"picked-{Guid.NewGuid():N}.db");
        try
        {
            Directory.CreateDirectory(tempDir);
            await using (var source = await picked.OpenReadAsync())
            await using (var target = File.Create(copy))
            {
                await source.CopyToAsync(target);
            }

            var db = await _databases.GetAsync(profile);
            var imported = await db.ImportFromAsync(copy, tempDir);
            await Dialogs.InfoAsync(AppResources.SettingsImportShort, imported == 0
                ? AppResources.SettingsImportNothingNew
                : AppResources.SettingsImportDone.Fmt(imported));

            _sync.ScheduleAfterChange();
        }
        catch (SQLiteException)
        {
            await Dialogs.InfoAsync(AppResources.SettingsImportFailed, AppResources.SettingsImportInvalid);
        }
        catch (Exception ex)
        {
            await Dialogs.InfoAsync(AppResources.SettingsImportFailed, ex.Message);
        }
        finally
        {
            IsBackupBusy = false;
            try
            {
                File.Delete(copy);
            }
            catch (IOException)
            {
                // temporäre Datei
            }
        }
    }

    [RelayCommand]
    private Task ManageProfilesAsync() => Shell.Current.GoToAsync(nameof(ProfilesPage));

    private void OnSyncCompleted(object? sender, SyncResult e) => MainThread.BeginInvokeOnMainThread(UpdateLastSync);

    private void OnSyncingChanged(object? sender, bool syncing) => MainThread.BeginInvokeOnMainThread(() => IsSyncing = syncing);
}
