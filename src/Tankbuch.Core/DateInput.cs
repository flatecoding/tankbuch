using System.Globalization;

namespace Tankbuch.Core;

/// <summary>
/// Liest ein von Hand getipptes Datum. Reihenfolge von Tag und Monat wie in der Region des Geräts.
/// Erlaubt sind z. B. "15.01.2026", "15.1.26", "15.1." (ohne Jahr), "1501", "150126", "15012026" und "2026-01-15".
/// Ohne Jahr gilt das laufende Jahr – läge das Datum damit in der Zukunft, das Vorjahr.
/// </summary>
public static class DateInput
{
    private static readonly char[] Separators = ['.', '/', '-', ' ', ','];

    public static bool TryParse(string? text, CultureInfo culture, DateTime today, out DateTime date)
    {
        date = default;
        var input = text?.Trim() ?? string.Empty;
        var parts = input.Split(Separators, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0 || parts.Any(p => !p.All(char.IsAsciiDigit)))
        {
            return false;
        }

        var pattern = culture.DateTimeFormat.ShortDatePattern;
        var monthFirst = pattern.IndexOf('M') < pattern.IndexOf('d');
        var yearFirst = pattern.StartsWith('y');

        // Ohne Trennzeichen: in zwei bzw. drei Teile zerlegen
        if (parts.Length == 1)
        {
            var digits = parts[0];
            parts = digits.Length switch
            {
                4 => [digits[..2], digits[2..]],
                6 when yearFirst => [digits[..2], digits[2..4], digits[4..]],
                8 when yearFirst => [digits[..4], digits[4..6], digits[6..]],
                6 or 8 => [digits[..2], digits[2..4], digits[4..]],
                _ => parts,
            };
        }

        if (parts.Length is < 2 or > 3)
        {
            return false;
        }

        string? yearText = null;
        string first = parts[0], second = parts[1];
        if (parts.Length == 3)
        {
            if (yearFirst || parts[0].Length == 4)
            {
                (yearText, first, second) = (parts[0], parts[1], parts[2]);
                monthFirst = true;
            }
            else
            {
                yearText = parts[2];
            }
        }

        if (first.Length > 2 || second.Length > 2 || yearText is { Length: not (2 or 4) })
        {
            return false;
        }

        var month = int.Parse(monthFirst ? first : second, CultureInfo.InvariantCulture);
        var day = int.Parse(monthFirst ? second : first, CultureInfo.InvariantCulture);
        var year = yearText is null ? today.Year : int.Parse(yearText, CultureInfo.InvariantCulture);
        if (yearText is { Length: 2 })
        {
            year += 2000;
        }

        if (yearText is null && IsValid(year, month, day) && new DateTime(year, month, day) > today.Date)
        {
            year--;
        }

        if (!IsValid(year, month, day))
        {
            return false;
        }

        date = new DateTime(year, month, day);
        return true;
    }

    // Jahresgrenzen wie beim DatePicker
    private static bool IsValid(int year, int month, int day) =>
        year is >= 1900 and <= 2100 && month is >= 1 and <= 12 && day >= 1 && day <= DateTime.DaysInMonth(year, month);
}
