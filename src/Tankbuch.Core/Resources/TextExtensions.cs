using System.Globalization;

namespace Tankbuch.Core.Resources;

public static class TextExtensions
{
    /// <summary>
    /// Setzt Werte in einen übersetzten Text mit Platzhaltern ({0}, {1} …) ein – mit der aktuellen Sprache
    /// des Geräts, z. B. <c>Strings.SyncPulledPushed.Fmt(3, 1)</c>.
    /// </summary>
    public static string Fmt(this string format, params object?[] args) =>
        string.Format(CultureInfo.CurrentCulture, format, args);
}
