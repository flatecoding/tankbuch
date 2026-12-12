using SQLite;
using Tankbuch.Core.Models;

namespace Tankbuch.Core.Data;

/// <summary>
/// Legt die Tabellen an. sqlite-net ergänzt bei neuen Properties automatisch fehlende Spalten,
/// d. h. neue Felder in den Modellen sind ohne eigene Migration möglich (nur Umbenennen/Löschen nicht) –
/// außer vorhandene Zeilen brauchen dafür einen Wert.
/// Wird für die lokale Datenbank und für die heruntergeladene Nextcloud-Kopie verwendet.
/// </summary>
public static class DatabaseSchema
{
    public static void Ensure(SQLiteConnection connection)
    {
        connection.CreateTable<Vehicle>();

        // Vor dem Ergänzen der Spalten prüfen: Die Übernahme darf nur einmal laufen, denn danach
        // bedeutet ein leerer Gesamtpreis "Abrechnung offen" – auch mit bekanntem Preis pro Einheit.
        var columns = connection.GetTableInfo("entries");
        var needsTotalPrice = columns.Count > 0 && columns.All(c => c.Name != nameof(FuelEntry.TotalPrice));

        connection.CreateTable<FuelEntry>();

        if (needsTotalPrice)
        {
            // Bisher wurde der Gesamtpreis aus Menge × Preis berechnet → diesen Betrag jetzt speichern.
            connection.Execute(
                "UPDATE entries SET TotalPrice = ROUND(Amount * PricePerUnit, 2) WHERE PricePerUnit IS NOT NULL");
        }
    }
}
