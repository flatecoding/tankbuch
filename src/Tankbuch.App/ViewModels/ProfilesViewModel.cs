using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Tankbuch.App.Services;
using Tankbuch.Core.Profiles;
using Tankbuch.App.Resources.Strings;
using Tankbuch.Core.Resources;
using Tankbuch.Core.Storage;

namespace Tankbuch.App.ViewModels;

public sealed class ProfileItem
{
    public required Profile Profile { get; init; }

    public bool IsActive { get; init; }

    public string Title => Profile.Title;

    public string Subtitle => Profile.IsLocal
        ? AppResources.ProfileLocalSubtitle
        : $"{Profile.AccountDisplay} · {Profile.RemotePathDisplay}";

    public string RemoveText => Profile.IsLocal ? AppResources.ProfileDelete : AppResources.ProfileSignOut;

    public string ActiveText => IsActive ? AppResources.ProfileActive : string.Empty;
}

public partial class ProfilesViewModel : ObservableObject
{
    private readonly ProfileService _profiles;
    private readonly DatabaseProvider _databases;
    private readonly SyncCoordinator _sync;

    public ProfilesViewModel(ProfileService profiles, DatabaseProvider databases, SyncCoordinator sync)
    {
        _profiles = profiles;
        _databases = databases;
        _sync = sync;
    }

    public ObservableCollection<ProfileItem> Items { get; } = [];

    public void Load()
    {
        var activeId = _profiles.ActiveProfile?.Id;
        Items.Clear();
        foreach (var p in _profiles.Profiles)
        {
            Items.Add(new ProfileItem { Profile = p, IsActive = p.Id == activeId });
        }
    }

    [RelayCommand]
    private async Task ActivateAsync(ProfileItem item)
    {
        _profiles.SetActive(item.Profile.Id);
        await Shell.Current.GoToAsync(AppShell.VehiclesRoute);
        _ = _sync.SyncAsync(SyncTrigger.Manual);
    }

    [RelayCommand]
    private async Task RemoveAsync(ProfileItem item)
    {
        var ok = item.Profile.IsLocal
            ? await Dialogs.ConfirmAsync(
                AppResources.ProfileDeleteLocalTitle,
                AppResources.ProfileDeleteLocalMessage.Fmt(item.Title),
                AppResources.ProfileDeleteLocalAccept)
            : await Dialogs.ConfirmAsync(
                AppResources.ProfileRemoveTitle,
                item.Profile.Provider == CloudProvider.Nextcloud
                    ? AppResources.ProfileRemoveMessage.Fmt(item.Title)
                    : AppResources.ProfileRemoveCloudMessage.Fmt(item.Title, item.Profile.Provider.DisplayName()),
                AppResources.ProfileRemoveAccept);
        if (!ok)
        {
            return;
        }

        await _profiles.RemoveAsync(item.Profile, _databases);

        if (!_profiles.HasProfiles)
        {
            await Shell.Current.GoToAsync(AppShell.LoginRoute);
            return;
        }

        Load();
    }

    [RelayCommand]
    private Task AddAsync() => Shell.Current.GoToAsync(AppShell.LoginRoute);
}
