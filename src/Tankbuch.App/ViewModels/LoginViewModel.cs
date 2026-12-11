using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Tankbuch.App.Services;
using Tankbuch.Core.Nextcloud;
using Tankbuch.Core.Profiles;
using Tankbuch.App.Resources.Strings;
using Tankbuch.Core.Resources;
using Tankbuch.Core.Storage;

namespace Tankbuch.App.ViewModels;

/// <summary>Schaltfläche für einen Cloud-Anbieter auf der Anmeldeseite.</summary>
public sealed record CloudOption(CloudProvider Provider, string Text, System.Windows.Input.ICommand Command);

/// <summary>
/// Anmeldung über den Nextcloud Login Flow v2. Die eigentliche Anmeldung (Passwort, 2FA oder Passkey)
/// passiert im Browser auf der Nextcloud-Seite; die App erhält nur ein widerrufbares App-Passwort.
/// Alternativ Google Drive, OneDrive oder Dropbox (OAuth im Browser) oder ein lokales Profil ohne Netzwerkspeicher.
/// Mit dem Query-Parameter <c>connect=&lt;ProfilId&gt;</c> wird stattdessen ein bestehendes lokales Profil verbunden.
/// </summary>
public partial class LoginViewModel : ObservableObject, IQueryAttributable
{
    private readonly LoginFlowV2Client _loginFlow;
    private readonly OcsClient _ocs;
    private readonly ProfileService _profiles;
    private readonly SyncCoordinator _sync;
    private readonly CloudStorageService _cloud;
    private CancellationTokenSource? _cts;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(LoginCommand))]
    private string _serverUrl = Preferences.Default.Get("lastServerUrl", string.Empty);

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(LoginCommand), nameof(SignInCloudCommand))]
    private bool _isBusy;

    [ObservableProperty]
    private string _statusText = string.Empty;

    /// <summary>Lokales Profil, das mit der Nextcloud verbunden werden soll (null = normale Anmeldung).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsConnectMode), nameof(IntroText), nameof(CanGoBack))]
    private Profile? _connectProfile;

    public LoginViewModel(LoginFlowV2Client loginFlow, OcsClient ocs, ProfileService profiles, SyncCoordinator sync, CloudStorageService cloud)
    {
        _cloud = cloud;
        CloudOptions = CloudStorageService.ConfiguredProviders
            .Select(p => new CloudOption(p, AppResources.LoginCloudButton.Fmt(p.DisplayName()), SignInCloudCommand))
            .ToList();
        _loginFlow = loginFlow;
        _ocs = ocs;
        _profiles = profiles;
        _sync = sync;
    }

    public bool CanGoBack => _profiles.HasProfiles;

    public bool IsConnectMode => ConnectProfile is not null;

    /// <summary>Anbieter, für die beim Build eine Client-ID hinterlegt wurde.</summary>
    public IReadOnlyList<CloudOption> CloudOptions { get; }

    public bool HasCloudOptions => CloudOptions.Count > 0;

    public string IntroText => (ConnectProfile, HasCloudOptions) switch
    {
        ({ } p, true) => AppResources.LoginIntroConnectCloud.Fmt(p.Title),
        ({ } p, false) => AppResources.LoginIntroConnect.Fmt(p.Title),
        (null, true) => AppResources.LoginIntroCloud,
        _ => AppResources.LoginIntro,
    };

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

    private bool CanSignInCloud() => !IsBusy;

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
        catch (Exception ex) when (ex is RemoteStorageException or HttpRequestException or ArgumentException or UriFormatException)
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

    /// <summary>Anmeldung bei Google Drive, OneDrive oder Dropbox im Browser (OAuth mit PKCE).</summary>
    [RelayCommand(CanExecute = nameof(CanSignInCloud))]
    private async Task SignInCloudAsync(CloudProvider provider)
    {
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        IsBusy = true;

        try
        {
            StatusText = AppResources.LoginCloudWait.Fmt(provider.DisplayName());
            var signIn = await _cloud.SignInAsync(provider, ct);

            var existing = _profiles.Profiles.FirstOrDefault(p =>
                !p.IsLocal && p.Provider == provider && p.UserId == signIn.Account.Id);
            Profile profile;
            if (ConnectProfile is { } local)
            {
                await _profiles.ConnectLocalToCloudAsync(local, signIn);
                profile = local;
                ConnectProfile = null;
            }
            else if (existing is not null)
            {
                // Erneute Anmeldung desselben Kontos (z. B. Zugriff widerrufen): Daten und Einstellungen bleiben.
                await _profiles.ReplaceRefreshTokenAsync(existing, signIn);
                profile = existing;
            }
            else
            {
                profile = await _profiles.AddCloudAsync(signIn);
            }

            _profiles.SetActive(profile.Id);

            StatusText = string.Empty;
            await Shell.Current.GoToAsync(AppShell.VehiclesRoute);
            _ = _sync.SyncAsync(SyncTrigger.Manual);
        }
        catch (OperationCanceledException)
        {
            // Browser ohne Anmeldung geschlossen oder Abbrechen getippt
            StatusText = AppResources.LoginCancelled;
        }
        catch (Exception ex) when (ex is RemoteStorageException or HttpRequestException)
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
