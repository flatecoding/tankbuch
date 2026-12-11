using Tankbuch.App.Resources.Strings;

namespace Tankbuch.App.Services;

/// <summary>Kurze Helfer für Meldungen und Rückfragen.</summary>
public static class Dialogs
{
    private static Page CurrentPage => Shell.Current?.CurrentPage ?? Application.Current!.Windows[0].Page!;

    public static Task InfoAsync(string title, string message) =>
        MainThread.InvokeOnMainThreadAsync(() => CurrentPage.DisplayAlertAsync(title, message, AppResources.Ok));

    public static Task<bool> ConfirmAsync(string title, string message, string? accept = null, string? cancel = null) =>
        MainThread.InvokeOnMainThreadAsync(() => CurrentPage.DisplayAlertAsync(title, message, accept ?? AppResources.Yes, cancel ?? AppResources.Cancel));

    /// <summary>Texteingabe; liefert null bei Abbruch.</summary>
    public static Task<string?> PromptAsync(string title, string message, string initialValue = "", string? accept = null, string? cancel = null) =>
        MainThread.InvokeOnMainThreadAsync(() =>
            CurrentPage.DisplayPromptAsync(title, message, accept ?? AppResources.Ok, cancel ?? AppResources.Cancel, initialValue: initialValue));

    public static Task ToastAsync(string message) => InfoAsync("Tankbuch", message);
}
