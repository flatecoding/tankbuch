using Android.Text;
using Android.Text.Method;
using Android.Widget;
using Microsoft.Maui.Handlers;

namespace Tankbuch.App.Droid;

/// <summary>
/// Zahlenfelder nehmen Komma und Punkt als Dezimaltrenner an.
/// MAUI lässt bei deutscher Sprache nur das Komma durch und verschluckt einen Punkt stillschweigend
/// (aus "12.5" wird "125"). Manche Tastaturen, z. B. ältere Samsung-Tastaturen (Galaxy S20), bieten in
/// Zahlenfeldern aber nur den Punkt an und grauen das Komma aus – dann ließen sich keine Nachkommastellen
/// eingeben. <see cref="Services.Format.TryParseDecimal"/> versteht beides.
/// </summary>
public static class DecimalEntryKeys
{
    private const string AcceptedChars = "0123456789.,";

    public static void Register()
    {
        // Nach jeder MAUI-Zuordnung, die Eingabetyp oder KeyListener neu setzt
        foreach (var property in new[] { nameof(IEntry.Keyboard), nameof(IEntry.IsTextPredictionEnabled), nameof(IEntry.IsSpellCheckEnabled), nameof(IEntry.IsReadOnly) })
        {
            EntryHandler.Mapper.AppendToMapping(property, (handler, entry) => Apply(handler.PlatformView, entry));
        }
    }

    private static void Apply(EditText editText, IEntry entry)
    {
        if (entry.Keyboard != Keyboard.Numeric || entry.IsReadOnly)
        {
            return;
        }

        // KeyListener setzt den Eingabetyp mit (bei eigenen Zeichen: Text) – daher danach den Typ für die
        // Tastatur wieder auf Zahl mit Nachkommastellen stellen. SetRawInputType lässt den KeyListener stehen.
        editText.KeyListener = DigitsKeyListener.GetInstance(AcceptedChars);
        editText.SetRawInputType(InputTypes.ClassNumber | InputTypes.NumberFlagDecimal);
    }
}
