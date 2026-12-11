namespace Tankbuch.Core.Models;

/// <summary>
/// Gemeinsame Felder aller Datensätze, die zwischen Geräten synchronisiert werden.
/// Ids sind GUIDs, damit zwei Handys offline Einträge anlegen können, ohne zu kollidieren.
/// Gelöschte Datensätze bleiben als "Tombstone" (IsDeleted = true) erhalten, damit die
/// Löschung beim nächsten Sync auch auf den anderen Geräten ankommt.
/// </summary>
public interface ISyncEntity
{
    string Id { get; set; }

    /// <summary>Letzte Änderung als Unix-Zeit in Millisekunden (UTC). Neuere Änderung gewinnt.</summary>
    long UpdatedAtUnixMs { get; set; }

    bool IsDeleted { get; set; }
}

public static class SyncClock
{
    public static long NowUnixMs() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    /// <summary>
    /// Liefert einen Zeitstempel, der garantiert größer ist als der bisherige Wert.
    /// Verhindert, dass eine Bearbeitung bei leicht falsch gehender Geräteuhr "verliert".
    /// </summary>
    public static long Next(long previous) => Math.Max(NowUnixMs(), previous + 1);
}
