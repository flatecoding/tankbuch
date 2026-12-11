using SQLite;
using Tankbuch.Core.Models;

namespace Tankbuch.Core.Data;

/// <summary>
/// Legt die Tabellen an. sqlite-net ergänzt bei neuen Properties automatisch fehlende Spalten,
/// d. h. neue Felder in den Modellen sind ohne eigene Migration möglich (nur Umbenennen/Löschen nicht).
/// Wird für die lokale Datenbank und für die heruntergeladene Nextcloud-Kopie verwendet.
/// </summary>
public static class DatabaseSchema
{
    public static void Ensure(SQLiteConnection connection)
    {
        connection.CreateTable<Vehicle>();
        connection.CreateTable<FuelEntry>();
    }
}
