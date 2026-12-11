using System.Globalization;
using Tankbuch.App.Resources.Strings;
using Tankbuch.Core.Resources;

namespace Tankbuch.App.Services;

/// <summary>
/// Eingabe-Parsing und Anzeigeformate. Zahlen und Datum folgen der Sprache und Region des Geräts
/// (z. B. 1.234,56 in Deutschland, 1,234.56 in England), ebenso das Währungssymbol (€, £, CHF, $ …).
/// Gespeichert werden nur Zahlen – die Währung ist reine Anzeige und wird nie umgerechnet.
/// </summary>
public static class Format
{
    /// <summary>Sprache und Region des Geräts (wird von Android beim Start gesetzt).</summary>
    public static CultureInfo Culture => CultureInfo.CurrentCulture;

    /// <summary>Währungssymbol der Region des Geräts; ohne Region (nur Sprache eingestellt) Euro.</summary>
    public static string CurrencySymbol =>
        Culture.IsNeutralCulture || Culture.NumberFormat.CurrencySymbol is "" or "¤" ? "€" : Culture.NumberFormat.CurrencySymbol;

    /// <summary>Zahlenformat für Beträge: Schreibweise und Stellung des Symbols wie in der Region üblich.</summary>
    private static NumberFormatInfo CurrencyFormat
    {
        get
        {
            var format = (NumberFormatInfo)Culture.NumberFormat.Clone();
            format.CurrencySymbol = CurrencySymbol;
            return format;
        }
    }

    /// <summary>
    /// Akzeptiert "1,739" und "1.739" (ein Trennzeichen = Dezimaltrennzeichen) – unabhängig von der
    /// Geräte-Sprache, weil viele Tastaturen nur eines von beiden anbieten.
    /// </summary>
    public static bool TryParseDecimal(string? text, out double value)
    {
        value = 0;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        // Währungssymbol und Leerzeichen (auch geschützte, wie sie in "1.234,56 €" stecken) ignorieren
        var normalized = text.Trim().Replace(CurrencySymbol, string.Empty).Replace("€", string.Empty)
            .Replace(" ", string.Empty).Replace("\u00A0", string.Empty).Replace("\u202F", string.Empty).Replace(',', '.');
        // Mehrere Punkte → Tausendertrennzeichen, nur der letzte ist Dezimaltrenner
        var lastDot = normalized.LastIndexOf('.');
        if (lastDot >= 0 && normalized.IndexOf('.') != lastDot)
        {
            normalized = normalized[..lastDot].Replace(".", string.Empty) + normalized[lastDot..];
        }

        return double.TryParse(normalized, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
    }

    /// <summary>Kilometerstand (ganze Zahl): Punkte, Kommas und Leerzeichen gelten als Tausendertrennzeichen.</summary>
    public static bool TryParseKm(string? text, out int value)
    {
        value = 0;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var normalized = text.Trim().Replace(".", string.Empty).Replace(",", string.Empty).Replace(" ", string.Empty);
        return int.TryParse(normalized, NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
    }

    public static string Km(int km) => km.ToString("N0", Culture) + " km";

    public static string Amount(double amount, string unit) => amount.ToString("N2", Culture) + " " + unit;

    /// <summary>Betrag mit Währung, z. B. "1.234,56 €" bzw. "$1,234.56".</summary>
    public static string Money(double value, int decimals = 2) => value.ToString("C" + decimals, CurrencyFormat);

    /// <summary>Preis pro Einheit, z. B. "1,739 €/l" bzw. "$1.739/l".</summary>
    public static string UnitPrice(double value, string unit) => Money(value, 3) + "/" + unit;

    public static string Consumption(double value, string unit) => value.ToString("N1", Culture) + " " + unit + "/100 km";

    /// <summary>Wochentag und Datum, z. B. "Fr., 11.12.2026" bzw. "Fri, 12/11/2026".</summary>
    public static string Date(DateTime date) => date.ToString("ddd", Culture) + ", " + date.ToString("d", Culture);

    /// <summary>Kurzes Datum in der Schreibweise des Geräts, z. B. "11.12.2026".</summary>
    public static string ShortDate(DateTime date) => date.ToString("d", Culture);

    /// <summary>Kurzes Datum mit zweistelligem Jahr für Diagramme, z. B. "11.12.26".</summary>
    public static string CompactDate(DateTime date) =>
        date.ToString(Culture.DateTimeFormat.ShortDatePattern.Replace("yyyy", "yy"), Culture);

    public static string Input(double value, int decimals) => value.ToString("0." + new string('#', decimals), Culture);

    public static string Relative(DateTimeOffset? timestamp)
    {
        if (timestamp is null)
        {
            return AppResources.RelativeNever;
        }

        var diff = DateTimeOffset.Now - timestamp.Value;
        return diff.TotalMinutes switch
        {
            < 1 => AppResources.RelativeJustNow,
            < 60 => AppResources.RelativeMinutes.Fmt((int)diff.TotalMinutes),
            < 24 * 60 => AppResources.RelativeHours.Fmt((int)diff.TotalHours),
            _ => timestamp.Value.LocalDateTime.ToString("g", Culture),
        };
    }
}
