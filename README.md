# Tankbuch

Android-App (.NET MAUI, C#) als Ersatz für das Papier-Tankheft. Mehrere Fahrzeuge (Diesel, Benzin, Elektro, LPG),
Daten als SQLite-Datei in der eigenen Nextcloud, Anmeldung per Nextcloud Login Flow v2 (Passwort oder Passkey).

## Projektstruktur

```
Tankbuch.slnx
src/Tankbuch.Core/          Plattformunabhängige Logik (net10.0) – hier steckt das meiste drin
  Models/                   Vehicle, FuelEntry, EnergyType, ISyncEntity
  Data/                     TankbuchDatabase (sqlite-net), DatabaseSchema
  Statistics/               Distanz seit letztem Tanken/Laden, Verbrauch, Kosten, Auswertung je Zeitraum
  Nextcloud/                LoginFlowV2Client, OcsClient, WebDavClient
  Sync/                     SyncEngine, DatabaseMerger
  Profiles/                 Profile (Benutzerprofil, ohne Passwort)
  Resources/                Strings.resx (+ .de.resx): Texte der Core-Bibliothek, z. B. Fehlermeldungen
src/Tankbuch.App/           MAUI-App (net10.0-android)
  Services/                 Profile, Einstellungen, Datenbank je Profil, SyncCoordinator
  Resources/Strings/        AppResources.resx (+ .de.resx): alle Texte der Oberfläche
  ViewModels/ Views/        MVVM mit CommunityToolkit.Mvvm
  Platforms/Android/        MainActivity, WorkManager-Hintergrundsync
tests/Tankbuch.Core.Tests/  xUnit-Tests für Statistik, Merge, URL-Normalisierung
```

## Bauen (Linux + Rider)

1. .NET 10 SDK installieren, dann `dotnet workload install maui-android`
2. Android SDK + JDK 17 (Rider: *Settings → Environment → Android*)
3. `Tankbuch.slnx` in Rider öffnen, Restore laufen lassen, Gerät per USB verbinden, `Tankbuch.App` starten
4. Tests: `dotnet test tests/Tankbuch.Core.Tests`

> Der Code wurde ohne Compiler geschrieben (kein .NET in der Erstellungsumgebung). Kleinere Build-Fehler
> beim ersten Restore – vor allem Paketversionen (`Xamarin.AndroidX.Work.Runtime`) – bitte in Rider anpassen.

## Funktionen

| Bereich | Umsetzung |
|---|---|
| Fahrzeuge | beliebig viele, Antrieb bestimmt Einheit (l bzw. kWh) |
| Einträge | Datum, km-Stand gesamt, Menge, Preis pro l/kWh, Gesamtpreis (rechnet sich gegenseitig aus), voll ja/nein, Notiz |
| Reichweite seit letztem Tanken/Laden | wird aus der km-Differenz berechnet – für beide Fahrzeuge |
| Verbrauch | l bzw. kWh/100 km zwischen zwei „vollen“ Einträgen, Teilbetankungen werden mitgerechnet |
| Späte Ladeabrechnung | Preis leer lassen → „Abrechnung offen“, Filter „Nur offene“, später nachtragen |
| Bearbeiten/Löschen | jeder Eintrag jederzeit, Löschungen werden als Tombstone mitsynchronisiert |
| Profile | mehrere Nextcloud-Anmeldungen, App-Passwort im Android Keystore (SecureStorage) – oder lokal ohne Nextcloud |
| Statistik | eigener Tab: Kosten im Zeitraum, Kennzahlen (Strecke, Ø Verbrauch, Ø Kosten/100 km, Ø Preis …), Kosten pro Monat/Jahr, Verbrauchs- und Preisverlauf, Bestwerte, Jahresübersicht; Filter nach Fahrzeug und Zeitraum (inkl. eigenem Zeitraum von–bis per Kalender) |
| Sicherung | Datenbank exportieren (Teilen-Menü) und importieren (wird zusammengeführt) |
| Sync | beim Start, beim Zurückkehren, nach dem Speichern, im Hintergrund (15 min – 12 h), optional nur WLAN |

## Anmeldung & Passkey

Die App nutzt den **Nextcloud Login Flow v2**: Die Anmeldeseite der Nextcloud öffnet sich im Browser (Custom Tab).
Dort meldest du dich ganz normal an – mit Passwort + 2FA **oder mit Passkey**, wenn in der Nextcloud unter
*Persönliche Einstellungen → Sicherheit → Passwortlose Authentifizierung* ein Gerät registriert ist.
Die App bekommt danach nur ein eigenes **App-Passwort**, das unter *Sicherheit → Geräte & Sitzungen* als
„Tankbuch“ erscheint und dort widerrufen werden kann. Beim Entfernen eines Profils widerruft die App es selbst.

## Ohne Nextcloud (lokales Profil)

Auf der Anmeldeseite (und unter *Einstellungen → Profile verwalten → + Profil*) gibt es **„Nur auf diesem Gerät nutzen“**.
Damit entsteht ein lokales Profil: Die SQLite-Datenbank liegt nur im App-Speicher des Handys, es gibt keine
Anmeldung und keinen Sync. Das eignet sich zum Testen der App (z. B. im Emulator ohne Server) und für alle, die das Tankbuch alleine nutzen.

- **Sicherung:** *Einstellungen → Sicherung exportieren* erzeugt eine Kopie der Datenbank (`VACUUM INTO`) und öffnet das
  Teilen-Menü (Drive, E-Mail, Dateien …). *Sicherung importieren* führt eine solche Datei datensatzweise mit den
  vorhandenen Daten zusammen, z. B. beim Umzug auf ein neues Handy. Beides funktioniert auch bei Nextcloud-Profilen.
- **Später mit Nextcloud verbinden:** *Einstellungen → Mit Nextcloud verbinden* startet den Login Flow. Das Profil
  behält seine lokalen Daten und lädt sie beim ersten Sync in die Datei in der Nextcloud hoch (bzw. führt sie mit einer schon vorhandenen Datei zusammen).
- **Achtung:** Beim Deinstallieren der App oder beim Löschen des Profils sind lokale Daten ohne Sicherung weg.

### Beispieldaten zum Testen

Im **Debug-Build** gibt es bei lokalen Profilen unter *Einstellungen → Entwicklung* den Button
**„Beispieldaten anlegen“**. Er legt „Beispiel Diesel“ und „Beispiel Elektro“ mit Einträgen der letzten gut zwei Jahre
an (Teilbetankungen, Urlaubsfahrten, Schnelllader, jahreszeitlich schwankender Verbrauch, zwei offene Abrechnungen).
Eigene Fahrzeuge bleiben unverändert; „Beispieldaten entfernen“ löscht nur die Beispielfahrzeuge. Bei Nextcloud-Profilen
und im Release-Build ist der Bereich ausgeblendet, damit keine Beispieldaten in die Nextcloud gelangen.

## Synchronisation

Jedes Gerät arbeitet mit einer lokalen SQLite-Datenbank (funktioniert offline). Beim Sync:

1. `GET` der Datei per WebDAV (`/remote.php/dav/files/<user>/Tankbuch/tankbuch.db`) samt ETag
2. Datensatzweises Zusammenführen: Jeder Datensatz hat eine GUID und einen Änderungszeitstempel, der neuere gewinnt
3. `PUT` mit `If-Match: <ETag>` – hat ein anderes Handy inzwischen hochgeladen (HTTP 412), wird neu gemerged

Dadurch gehen keine Einträge verloren, wenn zwei Handys offline gleichzeitig etwas eintragen.
Würde man stattdessen die ganze SQLite-Datei überschreiben, gewänne immer der letzte Upload.

**Gemeinsames Tankbuch:** Den Ordner `Tankbuch` in der Nextcloud mit dem Partner-Account teilen. Jeder meldet
sich mit dem eigenen Account an und trägt in den Einstellungen den Pfad ein, unter dem der geteilte Ordner bei
ihm liegt. Hinweis: Konflikte werden über die Geräteuhren aufgelöst – automatische Uhrzeit sollte an sein.

## Sprachen

Die App bringt Deutsch und Englisch mit und richtet sich nach der Sprache des Handys. Bei jeder anderen
Sprache (z. B. Französisch) erscheint sie auf Englisch. Ab Android 13 lässt
sich die Sprache zusätzlich je App wählen (Einstellungen → Apps → Tankbuch → Sprache). Zahlen und Datum
folgen ebenfalls dem Gerät (1.234,56 bzw. 1,234.56); Beträge sind immer in Euro. Die Datenbank speichert
Zahlen und Datum sprachunabhängig, ein Sprachwechsel ändert also nichts an den Daten. Namen, die man selbst
vergibt (Profile, Fahrzeuge, Notizen), werden nicht übersetzt.

Alle Texte stehen in `.resx`-Dateien. Die Datei ohne Sprachkürzel ist Englisch und gilt auch für jede Sprache
ohne eigene Übersetzung:

| Datei | Inhalt |
|---|---|
| `src/Tankbuch.App/Resources/Strings/AppResources.resx` | Texte der Oberfläche (Englisch, Standard) |
| `src/Tankbuch.App/Resources/Strings/AppResources.de.resx` | dieselben Texte auf Deutsch |
| `src/Tankbuch.Core/Resources/Strings.resx` / `Strings.de.resx` | Meldungen aus Sync und Anmeldung, Antriebsarten, Beispieldaten |

Im Code werden die Texte über die beim Build erzeugten Klassen angesprochen, in XAML z. B.
`Text="{x:Static res:AppResources.Save}"` und in C# `AppResources.Save`. Platzhalter wie `{0}` füllt
`AppResources.EntriesPendingCount.Fmt(3)`.

**Neue Sprache hinzufügen** (Beispiel Französisch):

1. `AppResources.resx` nach `AppResources.fr.resx` kopieren und die Werte übersetzen (Visual Studio und Rider
   haben dafür einen Tabellen-Editor). Für den Core ebenso `Strings.fr.resx`.
2. In `Platforms/Android/Resources/xml/locales_config.xml` die Zeile `<locale android:name="fr" />` ergänzen.
3. `dotnet test` ausführen: Ein Test prüft, dass jede Übersetzung alle Texte und dieselben Platzhalter enthält.

**Neuen Text hinzufügen:** In jeder `.resx`-Datei derselben Gruppe einen Eintrag mit demselben Namen anlegen.

## Mögliche Erweiterungen

- CSV-Import der alten Einträge aus dem Heft / CSV-Export
- App-Sperre per Fingerabdruck
- iOS: `net10.0-ios` ergänzen und Hintergrundsync über `BGTaskScheduler` implementieren (braucht einen Mac)

## Lizenz

Veröffentlicht unter der [MIT-Lizenz](LICENSE) – © 2026 flatecoding.
