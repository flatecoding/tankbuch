using SQLite;
using Tankbuch.Core.Data;
using Tankbuch.Core.Resources;
using Tankbuch.Core.Storage;

namespace Tankbuch.Core.Sync;

public sealed record SyncResult(bool Success, string Message, int Pulled, int Pushed, DateTimeOffset Timestamp)
{
    public static SyncResult Ok(int pulled, int pushed) =>
        new(true, Describe(pulled, pushed), pulled, pushed, DateTimeOffset.Now);

    public static SyncResult Failed(string message) =>
        new(false, message, 0, 0, DateTimeOffset.Now);

    private static string Describe(int pulled, int pushed) => (pulled, pushed) switch
    {
        (0, 0) => Strings.SyncUpToDate,
        _ => Strings.SyncPulledPushed.Fmt(pulled, pushed),
    };
}

/// <summary>
/// Synchronisiert die lokale Datenbank mit einer SQLite-Datei auf einem Netzwerkspeicher
/// (Nextcloud, Google Drive, OneDrive, Dropbox):
/// <list type="number">
///   <item>Datei herunterladen (inkl. Versionskennung) – oder leer beginnen, wenn sie noch fehlt.</item>
///   <item>Beide Datenbanken datensatzweise zusammenführen (<see cref="DatabaseMerger"/>).</item>
///   <item>Bei lokalen Änderungen die zusammengeführte Datei hochladen – nur, wenn die Version noch stimmt.</item>
///   <item>Hat ein anderes Gerät inzwischen hochgeladen, alles noch einmal.</item>
/// </list>
/// </summary>
public sealed class SyncEngine
{
    private const int MaxAttempts = 3;

    private readonly string _tempDirectory;

    public SyncEngine(string tempDirectory)
    {
        _tempDirectory = tempDirectory;
    }

    public async Task<SyncResult> SyncAsync(
        TankbuchDatabase local,
        IRemoteFileStore store,
        string remoteFolder,
        string remoteFileName,
        CancellationToken ct)
    {
        var remotePath = string.IsNullOrWhiteSpace(remoteFolder)
            ? remoteFileName
            : $"{remoteFolder.Trim('/')}/{remoteFileName}";

        int totalPulled = 0, totalPushed = 0;

        for (var attempt = 1; attempt <= MaxAttempts; attempt++)
        {
            ct.ThrowIfCancellationRequested();

            var remote = await store.DownloadAsync(remotePath, ct);
            if (remote is null && !string.IsNullOrWhiteSpace(remoteFolder))
            {
                await store.EnsureFolderAsync(remoteFolder, ct);
            }

            Directory.CreateDirectory(_tempDirectory);
            var tempFile = Path.Combine(_tempDirectory, $"remote-{Guid.NewGuid():N}.db");

            try
            {
                if (remote is not null)
                {
                    await File.WriteAllBytesAsync(tempFile, remote.Content, ct);
                }

                MergeResult merge = new(0, 0);
                var remoteConnection = new SQLiteConnection(tempFile);
                try
                {
                    DatabaseSchema.Ensure(remoteConnection);

                    await local.Connection.RunInTransactionAsync(localConnection =>
                    {
                        remoteConnection.BeginTransaction();
                        try
                        {
                            merge = DatabaseMerger.Merge(localConnection, remoteConnection);
                            remoteConnection.Commit();
                        }
                        catch
                        {
                            remoteConnection.Rollback();
                            throw;
                        }
                    });
                }
                finally
                {
                    remoteConnection.Close();
                }

                totalPulled += merge.PulledToLocal;
                if (merge.PulledToLocal > 0)
                {
                    local.NotifyChanged();
                }

                var mustUpload = remote is null || merge.PushedToRemote > 0;
                if (!mustUpload)
                {
                    return SyncResult.Ok(totalPulled, totalPushed);
                }

                var bytes = await File.ReadAllBytesAsync(tempFile, ct);
                var outcome = await store.UploadAsync(remotePath, bytes, remote?.Version, ct);
                if (outcome == UploadOutcome.Success)
                {
                    totalPushed += merge.PushedToRemote;
                    return SyncResult.Ok(totalPulled, totalPushed);
                }

                // Konflikt: Ein anderes Gerät war schneller – neu herunterladen und erneut zusammenführen.
            }
            finally
            {
                TryDelete(tempFile);
                TryDelete(tempFile + "-journal");
            }
        }

        return SyncResult.Failed(Strings.SyncConflict);
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (IOException)
        {
            // Temporäre Datei – wird beim nächsten Mal überschrieben bzw. vom System aufgeräumt.
        }
    }
}
