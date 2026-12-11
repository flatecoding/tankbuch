using SQLite;
using Tankbuch.Core.Models;

namespace Tankbuch.Core.Sync;

public sealed record MergeResult(int PulledToLocal, int PushedToRemote)
{
    public static MergeResult operator +(MergeResult a, MergeResult b) =>
        new(a.PulledToLocal + b.PulledToLocal, a.PushedToRemote + b.PushedToRemote);
}

/// <summary>
/// Führt zwei Datenbanken datensatzweise zusammen ("last writer wins" je Datensatz).
/// So gehen keine Einträge verloren, wenn beide Handys offline etwas eingetragen haben –
/// anders als beim simplen Überschreiben der ganzen Datei.
/// </summary>
public static class DatabaseMerger
{
    public static MergeResult Merge(SQLiteConnection local, SQLiteConnection remote)
    {
        return MergeTable<Vehicle>(local, remote) + MergeTable<FuelEntry>(local, remote);
    }

    internal static MergeResult MergeTable<T>(SQLiteConnection local, SQLiteConnection remote)
        where T : class, ISyncEntity, new()
    {
        var localRows = local.Table<T>().ToList().ToDictionary(r => r.Id);
        var remoteRows = remote.Table<T>().ToList().ToDictionary(r => r.Id);

        int pulled = 0, pushed = 0;

        foreach (var id in localRows.Keys.Union(remoteRows.Keys))
        {
            localRows.TryGetValue(id, out var l);
            remoteRows.TryGetValue(id, out var r);

            if (l is null && r is not null)
            {
                local.InsertOrReplace(r);
                pulled++;
            }
            else if (r is null && l is not null)
            {
                remote.InsertOrReplace(l);
                pushed++;
            }
            else if (l is not null && r is not null)
            {
                if (r.UpdatedAtUnixMs > l.UpdatedAtUnixMs)
                {
                    local.InsertOrReplace(r);
                    pulled++;
                }
                else if (l.UpdatedAtUnixMs > r.UpdatedAtUnixMs)
                {
                    remote.InsertOrReplace(l);
                    pushed++;
                }
            }
        }

        return new MergeResult(pulled, pushed);
    }
}
