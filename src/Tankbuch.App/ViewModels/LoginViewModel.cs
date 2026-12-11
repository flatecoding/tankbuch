using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Tankbuch.App.Services;
using Tankbuch.Core.Nextcloud;
using Tankbuch.Core.Profiles;
using Tankbuch.App.Resources.Strings;
using Tankbuch.Core.Resources;

namespace Tankbuch.App.ViewModels;

/// <summary>
/// Anmeldung über den Nextcloud Login Flow v2. Die eigentliche Anmeldung (Passwort, 2FA oder Passkey)
/// passiert im Browser auf der Nextcloud-Seite; die App erhält nur ein widerrufbares App-Passwort.
/// Alternativ kann ein lokales Profil ohne Nextcloud angelegt werden. Mit dem Query-Parameter
/// <c>connect=&lt;ProfilId&gt;</c> wird stattdessen ein bestehendes lokales Profil mit der Nextcloud verbunden.
/// </summary>
public partial class LoginViewModel : ObservableObject, IQueryAttributable
{
    private readonly LoginFlowV2Client _loginFlow;
    private readonly OcsClient _ocs;
    private readonly ProfileService _profiles;
    private readonly SyncCoordinator _sync;
    private CancellationTokenSource? _cts;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(LoginCommand))]
    private string _serverUrl = Preferences.Default.Get("lastServerUrl", string.Empty);

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(LoginCommand))]
    private bool _isBusy;

    [ObservableProperty]
    private string _statusText = string.Empty;

    /// <summary>Lokales Profil, das mit der Nextcloud verbunden werden soll (null = normale Anmeldung).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsConnectMode), nameof(IntroText), nameof(CanGoBack))]
    private Profile? _connectProfile;

    public LoginViewModel(LoginFlowV2Client loginFlow, OcsClient ocs, ProfileService profiles, SyncCoordinator sync)
    {
        _loginFlow = loginFlow;
        _ocs = ocs;
        _profiles = profiles;
        _sync = sync;
    }

    public bool CanGoBack => _profiles.HasProfiles;

    public bool IsConnectMode => ConnectProfile is not null;

    public string IntroText => ConnectProfile is { } p
        ? AppResources.LoginIntroConnect.Fmt(p.Title)
        : AppResources.LoginIntro;

    public void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        var id = query.TryGetValue("connect", out var value) ? value as string : null;
        ConnectProfile = id is null ? null : _profiles.Profiles.FirstOrDefault(p => p.Id == id && p.IsLocal);
    }

    public void OnAppearing()
    {
        OnPropertyChanged(nameof(CanGoBack));
    }

    public void OnDisappearing()
    {
        // Seite wird wiederverwendet – beim nächsten Öffnen ohne Parameter wieder normale Anmeldung.
        if (!IsBusy)
        {
            ConnectProfile = null;
        }
    }

    /// <summary>Lokales Profil anlegen: keine Nextcloud nötig, die Datenbank liegt nur auf dem Gerät.</summary>
    [RelayCommand]
    private async Task UseLocallyAsync()
    {
        var name = await Dialogs.PromptAsync(
            AppResources.LoginUseLocallyTitle,
            AppResources.LoginUseLocallyMessage,
            initialValue: Strings.LocalProfileDefaultName,
            accept: AppResources.Create);
        if (name is null)
        {
            return;
        }

        var profile = _profiles.AddLocal(name);
        _profiles.SetActive(profile.Id);
        await Shell.Current.GoToAsync(AppShell.VehiclesRoute);
    }

    private bool CanLogin() => !IsBusy && !string.IsNullOrWhiteSpace(ServerUrl);

    [RelayCommand(CanExecute = nameof(CanLogin))]
    private async Task LoginAsync()
    {
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        IsBusy = true;

        try
        {
            StatusText = AppResources.LoginConnecting;
            var start = await _loginFlow.StartAsync(ServerUrl, ct);
            Preferences.Default.Set("lastServerUrl", ServerUrl.Trim());

            StatusText = AppResources.LoginWaitForBrowser;
            await Browser.Default.OpenAsync(start.LoginUrl, BrowserLaunchMode.SystemPreferred);

            var result = await _loginFlow.WaitForCompletionAsync(start, ct);

            StatusText = AppResources.LoginReadingUser;
            var tempAccount = new NextcloudAccount(result.Server, result.LoginName, result.LoginName, result.AppPassword);
            var (userId, displayName) = await _ocs.GetCurrentUserAsync(tempAccount, ct);

            var existing = _profiles.Profiles.FirstOrDefault(p =>
                !p.IsLocal && string.Equals(p.ServerUrl, result.Server, StringComparison.OrdinalIgnoreCase) && p.UserId == userId);
            Profile profile;
            if (ConnectProfile is { } local)
            {
                // Lokales Profil wird zum Nextcloud-Profil; lokale Daten werden beim Sync hochgeladen.
                await _profiles.ConnectLocalAsync(local, result.Server, result.LoginName, userId, result.AppPassword);
                profile = local;
                ConnectProfile = null;
            }
            else if (existing is not null)
            {
                // Erneute Anmeldung desselben Benutzers (z. B. App-Passwort widerrufen):
                // nur Zugangsdaten tauschen, lokale Daten und Einstellungen bleiben.
                existing.LoginName = result.LoginName;
                await _profiles.ReplaceCredentialsAsync(existing, result.AppPassword);
                profile = existing;
            }
            else
            {
                profile = new Profile
                {
                    DisplayName = displayName,
                    ServerUrl = result.Server,
                    LoginName = result.LoginName,
                    UserId = userId,
                };
                await _profiles.AddAsync(profile, result.AppPassword);
            }

            _profiles.SetActive(profile.Id);

            StatusText = string.Empty;
            await Shell.Current.GoToAsync(AppShell.VehiclesRoute);
            _ = _sync.SyncAsync(SyncTrigger.Manual);
        }
        catch (OperationCanceledException)
        {
            StatusText = AppResources.LoginCancelled;
        }
        catch (Exception ex) when (ex is NextcloudException or HttpRequestException or ArgumentException or UriFormatException)
        {
            StatusText = string.Empty;
            await Dialogs.InfoAsync(AppResources.LoginFailed, ex.Message);
        }
        finally
        {
            IsBusy = false;
            _cts?.Dispose();
            _cts = null;
        }
    }

    [RelayCommand]
    private void Cancel()
    {
        _cts?.Cancel();
    }

    [RelayCommand]
    private async Task BackAsync()
    {
        _cts?.Cancel();
        await Shell.Current.GoToAsync(AppShell.SettingsRoute);
    }
}
