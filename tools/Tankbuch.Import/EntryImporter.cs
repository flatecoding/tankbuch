using System.Globalization;
using Tankbuch.Core;
using Tankbuch.Core.Models;

namespace Tankbuch.Import;

public enum RowStatus
{
    /// <summary>Wird importiert.</summary>
    New,

    /// <summary>Gleiches Datum und gleicher km-Stand gibt es schon – wird übersprungen (Import ist wiederholbar).</summary>
    Duplicate,

    /// <summary>Fehlerhafte Zeile – wird nicht importiert.</summary>
    Invalid,
}

/// <summary>Eine gelesene CSV-Zeile mit dem daraus erzeugten Eintrag und allen Hinweisen.</summary>
public sealed class ImportRow
{
    public required int LineNumber { get; init; }

    public FuelEntry? Entry { get; set; }

    public RowStatus Status { get; set; } = RowStatus.New;

    public List<string> Errors { get; } = [];

    public List<string> Warnings { get; } = [];
}

/// <summary>
/// Liest CSV-Zeilen in <see cref="FuelEntry"/>s um – mit denselben Regeln wie die App:
/// <list type="bullet">
///   <item>Datum und km-Stand sind Pflicht.</item>
///   <item>Kostenlos: Gesamtpreis 0 €, kein Preis, Menge optional.</item>
///   <item>Sonst wird der Gesamtpreis aus Menge × Preis ergänzt bzw. der Preis aus dem Gesamtpreis.
///         Ein abweichender Gesamtpreis (z. B. Ladeabrechnung) bleibt, wie er ist.</item>
///   <item>Ohne Gesamtpreis und ohne Preis = "Abrechnung offen".</item>
/// </list>
/// Platzhalter wie "-", "—" oder "?" gelten als leer, "ca." vor einer Zahl wird entfernt (mit Hinweis).
/// </summary>
public static class EntryImporter
{
    /// <summary>Ab dieser Abweichung zwischen Gesamtpreis und Menge × Preis gibt es einen Hinweis.</summary>
    public const double DeviationWarningThreshold = 0.50;

    private static readonly CultureInfo German = CultureInfo.GetCultureInfo("de-DE");

    private static readonly Dictionary<string, string[]> ColumnNames = new()
    {
        ["date"] = ["datum", "date"],
        ["odometer"] = ["km", "kmstand", "km-stand", "kilometerstand", "odometer", "mileage"],
        ["amount"] = ["menge", "kwh", "liter", "l", "amount"],
        ["price"] = ["preis", "€/kwh", "€/l", "eur/kwh", "eur/l", "preisproeinheit", "price", "priceperunit"],
        ["total"] = ["gesamt", "gesamtpreis", "€", "eur", "betrag", "total", "totalprice"],
        ["full"] = ["voll", "vollgeladen", "vollgetankt", "full"],
        ["free"] = ["kostenlos", "gratis", "free"],
        ["notes"] = ["notiz", "notizen", "bemerkung", "notes", "note"],
    };

    private static readonly string[] EmptyPlaceholders = ["-", "–", "—", "?", "/"];

    public static List<ImportRow> Read(CsvTable table, string vehicleId, DateTime today)
    {
        var columns = MapColumns(table.Header);
        var missing = new[] { "date", "odometer" }.Where(c => !columns.ContainsKey(c)).ToList();
        if (missing.Count > 0)
        {
            throw new FormatException(
                $"Pflichtspalte fehlt in der Kopfzeile: {string.Join(", ", missing)}. " +
                $"Gefunden: {string.Join(" | ", table.Header)}");
        }

        return table.Lines.Select(line => ReadLine(line, columns, vehicleId, today)).ToList();
    }

    private static Dictionary<string, int> MapColumns(IReadOnlyList<string> header)
    {
        var result = new Dictionary<string, int>();
        for (var i = 0; i < header.Count; i++)
        {
            var name = header[i].Trim().ToLowerInvariant().Replace(" ", string.Empty);
            foreach (var (key, aliases) in ColumnNames)
            {
                if (!result.ContainsKey(key) && aliases.Contains(name))
                {
                    result[key] = i;
                    break;
                }
            }
        }

        return result;
    }

    private static ImportRow ReadLine(CsvLine line, Dictionary<string, int> columns, string vehicleId, DateTime today)
    {
        var row = new ImportRow { LineNumber = line.LineNumber };
        string Field(string key) => columns.TryGetValue(key, out var c) ? line.Get(c) : string.Empty;

        // Datum
        var dateText = Field("date");
        if (!DateInput.TryParse(dateText, German, today, out var date))
        {
            row.Errors.Add($"Datum \"{dateText}\" nicht lesbar");
        }
        else if (date > today)
        {
            row.Errors.Add($"Datum {date:dd.MM.yyyy} liegt in der Zukunft");
        }

        // km-Stand
        var kmText = Field("odometer");
        var odometer = ReadKm(kmText, row);
        if (odometer is null)
        {
            row.Errors.Add(IsEmpty(kmText) ? "km-Stand fehlt" : $"km-Stand \"{kmText}\" nicht lesbar");
        }

        var isFree = ReadBool(Field("free"), defaultValue: false, "Kostenlos", row);
        var isFull = ReadBool(Field("full"), defaultValue: true, "Voll", row);
        var amount = ReadNumber(Field("amount"), "Menge", row);
        var price = ReadNumber(Field("price"), "Preis", row);
        var total = ReadNumber(Field("total"), "Gesamtpreis", row);
        var notes = Field("notes");

        if (amount is <= 0)
        {
            row.Errors.Add("Menge muss größer als 0 sein");
        }

        if (isFree)
        {
            if (price is > 0 || total is > 0)
            {
                row.Warnings.Add("kostenlos – Preis/Gesamtpreis werden ignoriert");
            }

            price = null;
            total = 0;
        }
        else
        {
            if (total is null && price is { } p && amount is { } a)
            {
                total = FuelEntry.CalculateTotal(a, p);
            }
            else if (price is null && total is { } t && amount is { } a2)
            {
                price = Math.Round(t / a2, 4);
            }
            else if (price is { } p3 && total is { } t3 && amount is { } a3)
            {
                var deviation = t3 - FuelEntry.CalculateTotal(a3, p3);
                if (Math.Abs(deviation) >= DeviationWarningThreshold)
                {
                    row.Warnings.Add(
                        $"Gesamtpreis weicht um {deviation.ToString("+0.00;-0.00", German)} € von Menge × Preis ab – Spalten vertauscht?");
                }
            }

            if (total is null)
            {
                row.Warnings.Add(price is null && amount is null
                    ? "nur Datum und km – als \"Abrechnung offen\" importiert (oder Spalte Kostenlos setzen?)"
                    : "ohne Gesamtpreis – als \"Abrechnung offen\" importiert");
            }
        }

        if (row.Errors.Count > 0)
        {
            row.Status = RowStatus.Invalid;
            return row;
        }

        row.Entry = new FuelEntry
        {
            VehicleId = vehicleId,
            Date = date.Date,
            OdometerKm = odometer!.Value,
            Amount = amount,
            PricePerUnit = price,
            TotalPrice = total is { } sum ? Math.Round(sum, 2) : null,
            IsFull = isFull,
            IsFree = isFree,
            Notes = string.IsNullOrWhiteSpace(notes) ? null : notes,
        };
        return row;
    }

    /// <summary>
    /// Markiert Duplikate (gleiches Datum und km-Stand wie ein vorhandener oder früherer Eintrag)
    /// und prüft, ob der km-Stand mit dem Datum steigt.
    /// </summary>
    public static void CheckAgainst(IReadOnlyList<ImportRow> rows, IReadOnlyList<FuelEntry> existing)
    {
        var known = existing.Select(e => (e.Date.Date, e.OdometerKm)).ToHashSet();
        foreach (var row in rows.Where(r => r.Status == RowStatus.New))
        {
            var key = (row.Entry!.Date.Date, row.Entry.OdometerKm);
            if (!known.Add(key))
            {
                row.Status = RowStatus.Duplicate;
            }
        }

        // km-Stand muss mit dem Datum steigen – über vorhandene und neue Einträge hinweg
        var timeline = existing.Select(e => (Entry: e, Row: (ImportRow?)null))
            .Concat(rows.Where(r => r.Status == RowStatus.New).Select(r => (Entry: r.Entry!, Row: (ImportRow?)r)))
            .OrderBy(x => x.Entry.Date)
            .ThenBy(x => x.Entry.OdometerKm)
            .ToList();

        for (var i = 1; i < timeline.Count; i++)
        {
            var (previous, _) = timeline[i - 1];
            var (current, row) = timeline[i];
            if (row is not null && current.OdometerKm < previous.OdometerKm)
            {
                row.Warnings.Add($"km-Stand kleiner als am {previous.Date:dd.MM.yyyy} ({previous.OdometerKm} km)");
            }
        }
    }

    private static bool IsEmpty(string text) =>
        string.IsNullOrWhiteSpace(text) || EmptyPlaceholders.Contains(text.Trim());

    private static string StripApprox(string text, string field, ImportRow row)
    {
        var trimmed = text.Trim();
        foreach (var prefix in new[] { "ca.", "ca", "~", "≈" })
        {
            if (trimmed.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                row.Warnings.Add($"{field} ist ein Schätzwert (\"{trimmed}\")");
                return trimmed[prefix.Length..].Trim();
            }
        }

        return trimmed;
    }

    private static int? ReadKm(string text, ImportRow row)
    {
        if (IsEmpty(text))
        {
            return null;
        }

        var normalized = StripApprox(text, "km-Stand", row).Replace(".", string.Empty).Replace(" ", string.Empty);
        return int.TryParse(normalized, NumberStyles.Integer, CultureInfo.InvariantCulture, out var km) && km > 0 ? km : null;
    }

    /// <summary>Zahl mit Komma oder Punkt als Dezimaltrenner, optional mit "€". Leer → null.</summary>
    internal static double? ReadNumber(string text, string field, ImportRow row)
    {
        if (IsEmpty(text))
        {
            return null;
        }

        var normalized = StripApprox(text, field, row)
            .Replace("€", string.Empty)
            .Replace(" ", string.Empty)
            .Replace(',', '.');

        // Mehrere Punkte → nur der letzte ist Dezimaltrenner (1.234,56)
        var lastDot = normalized.LastIndexOf('.');
        if (lastDot >= 0 && normalized.IndexOf('.') != lastDot)
        {
            normalized = normalized[..lastDot].Replace(".", string.Empty) + normalized[lastDot..];
        }

        if (double.TryParse(normalized, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && value >= 0)
        {
            return value;
        }

        row.Errors.Add($"{field} \"{text}\" ist keine Zahl");
        return null;
    }

    private static bool ReadBool(string text, bool defaultValue, string field, ImportRow row)
    {
        var value = text.Trim().ToLowerInvariant();
        if (value.Length == 0)
        {
            return defaultValue;
        }

        if (value is "ja" or "j" or "x" or "1" or "yes" or "y" or "true" or "wahr")
        {
            return true;
        }

        if (value is "nein" or "n" or "0" or "no" or "false" or "falsch" or "-")
        {
            return false;
        }

        row.Errors.Add($"{field} \"{text}\" – erlaubt sind ja/nein, x, 1/0");
        return defaultValue;
    }
}
