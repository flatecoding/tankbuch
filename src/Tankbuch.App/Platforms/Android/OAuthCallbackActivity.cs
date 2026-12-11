using Android.App;
using Android.Content;
using Android.Content.PM;
using Tankbuch.App.Services;

namespace Tankbuch.App.Droid;

/// <summary>
/// Fängt den Rücksprung aus dem Browser nach der Anmeldung bei Google, Microsoft oder Dropbox ab
/// (z. B. io.github.flatecoding.tankbuch://oauth2redirect?code=…) und reicht ihn an den WebAuthenticator weiter.
/// </summary>
[Activity(NoHistory = true, LaunchMode = LaunchMode.SingleTop, Exported = true)]
[IntentFilter(
    [Intent.ActionView],
    Categories = [Intent.CategoryDefault, Intent.CategoryBrowsable],
    DataScheme = CloudStorageService.RedirectScheme)]
public class OAuthCallbackActivity : WebAuthenticatorCallbackActivity
{
}
