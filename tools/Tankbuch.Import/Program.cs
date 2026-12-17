using System.Globalization;
using System.Text;
using Tankbuch.Core.Data;
using Tankbuch.Core.Models;
using Tankbuch.Import;

// Einmaliger Import alter Einträge per CSV in eine tankbuch.db (Kopie aus Nextcloud/Cloud oder App-Export).
// Ohne --apply wird nur geprüft und angezeigt, die Datenbank bleibt unverändert.

Console.OutputEncoding = Encoding.UTF8;
var de = CultureInfo.GetCultureInfo("de-DE");

if (args.Length == 0 || args.Contains("--help") || args.Contains("-h"))
{
    PrintUsage();
    return 1;
}

var dbPath = args[0];
var vehicleName = Option("--vehicle");
var csvPath = Option("--csv");
var apply = args.Contains("--apply");
var skipInvalid = args.Contains("--skip-invalid");

if (!File.Exists(dbPath))
{
    Console.Error.WriteLine($"Datenbank nicht gefunden: {dbPath}");
    return 1;
}

// Prüfen immer auf einer Kopie: Das Öffnen kann das Schema ergänzen, und ein Probelauf soll nichts ändern.
var workDir = Path.Combine(Path.GetTempPath(), "tankbuch-import-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(workDir);
var checkCopy = Path.Combine(workDir, "check.db");
File.Copy(dbPath, checkCopy);

try
{
    List<Vehicle> vehicles;
    List<FuelEntry> allEntries;
    var checkDb = await TankbuchDatabase.OpenAsync(checkCopy);
    await using (checkDb)
    {
        vehicles = await checkDb.GetVehiclesAsync();
        allEntries = await checkDb.GetAllEntriesAsync();
    }

    if (args.Contains("--list") || vehicleName is null)
    {
        PrintVehicles(vehicles, allEntries);
        if (vehicleName is null && !args.Contains("--list"))
        {
            Console.Error.WriteLine("\nBitte das Fahrzeug mit --vehicle \"Name\" angeben.");
            return 1;
        }

        return 0;
    }

    var vehicle = FindVehicle(vehicles, vehicleName);
    if (vehicle is null)
    {
        Console.Error.WriteLine($"Fahrzeug \"{vehicleName}\" nicht eindeutig gefunden.");
        PrintVehicles(vehicles, allEntries);
        return 1;
    }

    if (csvPath is null || !File.Exists(csvPath))
    {
        Console.Error.WriteLine(csvPath is null ? "Bitte die CSV-Datei mit --csv angeben." : $"CSV-Datei nicht gefunden: {csvPath}");
        return 1;
    }

    var table = CsvTable.Parse(await File.ReadAllTextAsync(csvPath));
    var rows = EntryImporter.Read(table, vehicle.Id, DateTime.Today);
    EntryImporter.CheckAgainst(rows, allEntries.Where(e => e.VehicleId == vehicle.Id).ToList());

    PrintRows(rows, vehicle);

    var toImport = rows.Where(r => r.Status == RowStatus.New).ToList();
    var invalid = rows.Count(r => r.Status == RowStatus.Invalid);
    var duplicates = rows.Count(r => r.Status == RowStatus.Duplicate);
    var warnings = rows.Count(r => r.Warnings.Count > 0 && r.Status == RowStatus.New);

    Console.WriteLine();
    Console.WriteLine($"Fahrzeug: {vehicle.Name} ({vehicle.EnergyType.DisplayName()})");
    Console.WriteLine($"Neu: {toImport.Count}   Schon vorhanden: {duplicates}   Fehlerhaft: {invalid}   Mit Hinweis: {warnings}");

    if (!apply)
    {
        Console.WriteLine("\nProbelauf – nichts geändert. Zum Importieren mit --apply erneut starten.");
        return invalid > 0 ? 2 : 0;
    }

    if (invalid > 0 && !skipInvalid)
    {
        Console.Error.WriteLine("\nEs gibt fehlerhafte Zeilen. Bitte korrigieren oder mit --skip-invalid nur die gültigen importieren.");
        return 2;
    }

    if (toImport.Count == 0)
    {
        Console.WriteLine("\nNichts zu importieren.");
        return 0;
    }

    var backup = $"{dbPath}.backup-{DateTime.Now:yyyyMMdd-HHmmss}";
    File.Copy(dbPath, backup);
    Console.WriteLine($"\nSicherung: {backup}");

    var db = await TankbuchDatabase.OpenAsync(Path.GetFullPath(dbPath));
    await using (db)
    {
        foreach (var row in toImport)
        {
            // Setzt den Änderungszeitstempel, damit die Einträge beim nächsten Sync auf alle Geräte kommen.
            await db.SaveEntryAsync(row.Entry!);
        }
    }

    Console.WriteLine($"{toImport.Count} Einträge importiert. Datei jetzt wieder in die Nextcloud/Cloud hochladen.");
    return 0;
}
catch (FormatException ex)
{
    Console.Error.WriteLine(ex.Message);
    return 1;
}
finally
{
    try
    {
        Directory.Delete(workDir, recursive: true);
    }
    catch (IOException)
    {
    }
}

string? Option(string name)
{
    var index = Array.IndexOf(args, name);
    return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
}

static Vehicle? FindVehicle(List<Vehicle> vehicles, string name)
{
    var exact = vehicles.Where(v => string.Equals(v.Name, name, StringComparison.OrdinalIgnoreCase)).ToList();
    if (exact.Count == 1)
    {
        return exact[0];
    }

    var partial = vehicles.Where(v => v.Name.Contains(name, StringComparison.OrdinalIgnoreCase)).ToList();
    return partial.Count == 1 ? partial[0] : null;
}

void PrintVehicles(List<Vehicle> vehicles, List<FuelEntry> entries)
{
    Console.WriteLine("Fahrzeuge in der Datenbank:");
    foreach (var v in vehicles)
    {
        var count = entries.Count(e => e.VehicleId == v.Id);
        Console.WriteLine($"  {v.Name,-25} {v.EnergyType.DisplayName(),-14} {count,4} Einträge");
    }
}

void PrintRows(List<ImportRow> rows, Vehicle vehicle)
{
    var unit = vehicle.UnitSymbol;
    Console.WriteLine($"{"Zeile",5}  {"Datum",-10}  {"km",7}  {unit,9}  {"€/" + unit,7}  {"€",8}  Status");
    foreach (var row in rows)
    {
        var e = row.Entry;
        var status = row.Status switch
        {
            RowStatus.New when e!.IsFree => "neu, kostenlos",
            RowStatus.New when e!.IsPricePending => "neu, Abrechnung offen",
            RowStatus.New => "neu",
            RowStatus.Duplicate => "schon vorhanden",
            _ => "FEHLER",
        };

        Console.WriteLine(e is null
            ? $"{row.LineNumber,5}  {"",-10}  {"",7}  {"",9}  {"",7}  {"",8}  {status}"
            : $"{row.LineNumber,5}  {e.Date.ToString("dd.MM.yyyy", de),-10}  {e.OdometerKm,7}  " +
              $"{Num(e.Amount, "0.000"),9}  {Num(e.PricePerUnit, "0.000"),7}  {Num(e.TotalPrice, "0.00"),8}  {status}");

        foreach (var error in row.Errors)
        {
            Console.WriteLine($"{"",7}✗ {error}");
        }

        foreach (var warning in row.Warnings)
        {
            Console.WriteLine($"{"",7}! {warning}");
        }
    }
}

string Num(double? value, string format) => value is { } v ? v.ToString(format, de) : "–";

static void PrintUsage()
{
    Console.WriteLine("""
        Tankbuch-Import: alte Einträge aus einer CSV-Datei in eine tankbuch.db übernehmen.

          tankbuch-import <tankbuch.db> --list
          tankbuch-import <tankbuch.db> --vehicle "Peugeot" --csv peugeot.csv            (Probelauf)
          tankbuch-import <tankbuch.db> --vehicle "Peugeot" --csv peugeot.csv --apply    (importieren)

        Optionen:
          --vehicle <Name>   Fahrzeug (Name oder eindeutiger Teil davon), muss in der App angelegt sein
          --csv <Datei>      CSV mit Kopfzeile, Spalten siehe vorlage.csv (Trennzeichen ; oder ,)
          --apply            wirklich schreiben (vorher wird eine Sicherung *.backup-… angelegt)
          --skip-invalid     fehlerhafte Zeilen auslassen statt abzubrechen

        Spalten: Datum; km; Menge; Preis; Gesamt; Voll; Kostenlos; Notiz
        Pflicht sind Datum und km. "-", "—" und "?" gelten als leer, "ca. 25" wird als 25 übernommen.
        Gleiches Datum + km-Stand wie ein vorhandener Eintrag wird übersprungen – der Import ist wiederholbar.
        """);
}
