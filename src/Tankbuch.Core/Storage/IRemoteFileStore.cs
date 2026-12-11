namespace Tankbuch.Core.Storage;

/// <summary>Inhalt der Datei auf dem Netzwerkspeicher und eine Kennung ihres Stands (ETag, Revision, Version).</summary>
public sealed record RemoteFile(byte[] Content, string? Version);

public enum UploadOutcome
{
    Success,

    /// <summary>Die Datei wurde zwischenzeitlich von einem anderen Gerät geändert.</summary>
    Conflict,
}

/// <summary>
/// Ein Netzwerkspeicher für genau eine Datei (Nextcloud, Google Drive, OneDrive, Dropbox).
/// Der Sync braucht nur drei Dinge: laden, Ordner anlegen und "hochladen, wenn sich nichts geändert hat".
/// </summary>
public interface IRemoteFileStore
{
    /// <summary>Lädt die Datei. Liefert null, wenn sie (noch) nicht existiert.</summary>
    Task<RemoteFile?> DownloadAsync(string path, CancellationToken ct);

    /// <summary>Legt alle Ordner des Pfads an (vorhandene werden übersprungen).</summary>
    Task EnsureFolderAsync(string folder, CancellationToken ct);

    /// <summary>
    /// Lädt die Datei hoch. Mit <paramref name="expectedVersion"/> nur, wenn sie seit dem Laden unverändert ist;
    /// ohne nur, wenn sie noch nicht existiert. Sonst <see cref="UploadOutcome.Conflict"/>.
    /// </summary>
    Task<UploadOutcome> UploadAsync(string path, byte[] content, string? expectedVersion, CancellationToken ct);
}

/// <summary>Fehler beim Zugriff auf einen Netzwerkspeicher; die Meldung ist für Benutzer gedacht.</summary>
public class RemoteStorageException : Exception
{
    public RemoteStorageException(string message, Exception? inner = null) : base(message, inner)
    {
    }
}
