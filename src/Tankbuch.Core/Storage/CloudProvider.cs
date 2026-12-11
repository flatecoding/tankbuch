namespace Tankbuch.Core.Storage;

/// <summary>Wo ein (nicht lokales) Profil seine Datei ablegt.</summary>
public enum CloudProvider
{
    Nextcloud = 0,
    GoogleDrive = 1,
    OneDrive = 2,
    Dropbox = 3,
}

public static class CloudProviderExtensions
{
    /// <summary>Produktname – wird nicht übersetzt.</summary>
    public static string DisplayName(this CloudProvider provider) => provider switch
    {
        CloudProvider.Nextcloud => "Nextcloud",
        CloudProvider.GoogleDrive => "Google Drive",
        CloudProvider.OneDrive => "OneDrive",
        CloudProvider.Dropbox => "Dropbox",
        _ => provider.ToString(),
    };

    /// <summary>Anmeldung per OAuth (Google, Microsoft, Dropbox) statt Nextcloud-App-Passwort.</summary>
    public static bool UsesOAuth(this CloudProvider provider) => provider != CloudProvider.Nextcloud;
}
