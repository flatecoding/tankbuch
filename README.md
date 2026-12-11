# Tankbuch

Android app (.NET MAUI, C#) that replaces the paper fuel log. Multiple vehicles (diesel, petrol, electric, LPG),
data stored as an SQLite file in your own Nextcloud, sign-in via Nextcloud Login Flow v2 (password or passkey) –
or used on the device only, without any server.

## Project structure

```
Tankbuch.slnx
src/Tankbuch.Core/          Platform-independent logic (net10.0) – most of the code lives here
  Models/                   Vehicle, FuelEntry, EnergyType, ISyncEntity
  Data/                     TankbuchDatabase (sqlite-net), DatabaseSchema, demo data
  Statistics/               Distance since last refuel/charge, consumption, costs, reports per period
  Nextcloud/                LoginFlowV2Client, OcsClient, WebDavClient
  Sync/                     SyncEngine, DatabaseMerger
  Profiles/                 Profile (user profile, without password)
  Resources/                Strings.resx (+ .de.resx): texts of the core library, e.g. error messages
src/Tankbuch.App/           MAUI app (net10.0-android)
  Services/                 Profiles, settings, database per profile, SyncCoordinator
  Resources/Strings/        AppResources.resx (+ .de.resx): all UI texts
  Charts/                   Column and line charts drawn with MAUI Graphics (no third-party library)
  ViewModels/ Views/        MVVM with CommunityToolkit.Mvvm
  Platforms/Android/        MainActivity, WorkManager background sync, per-app language config
tests/Tankbuch.Core.Tests/  xUnit tests for statistics, merging, URL normalisation, translations
```

## Building (Linux + Rider)

1. Install the .NET 10 SDK, then run `dotnet workload install maui-android`
2. Android SDK + JDK 17 (Rider: *Settings → Environment → Android*)
3. Open `Tankbuch.slnx` in Rider, run the restore, connect a device via USB and start `Tankbuch.App`
4. Tests: `dotnet test tests/Tankbuch.Core.Tests`

Visual Studio on Windows works as well (workload *.NET Multi-platform App UI development*).

## Features

| Area | Implementation |
|---|---|
| Vehicles | any number; the fuel type determines the unit (litres or kWh) |
| Entries | date, total odometer, amount, price per l/kWh, total price (each calculates the other), full yes/no, note |
| Distance since last refuel/charge | calculated from the odometer difference – for every vehicle |
| Consumption | l or kWh/100 km between two "full" entries; partial fills are included |
| Late charging bills | leave the price empty → "Price pending", filter "Only pending prices", fill in later |
| Edit/delete | every entry at any time; deletions are synced as tombstones |
| Profiles | multiple Nextcloud accounts, app password in the Android Keystore (SecureStorage) – or local without Nextcloud |
| Statistics | own tab: costs in the period, key figures (distance, avg. consumption, avg. cost/100 km, avg. price …), costs per month/year, consumption and price history, records, yearly overview; filter by vehicle and period (including a custom from–to range via calendar) |
| Backup | export the database (share menu) and import it (merged with the existing data) |
| Sync | on start, when returning to the app, after saving, in the background (15 min – 12 h), optionally Wi-Fi only |
| Languages | English and German, following the phone's language (see below) |

## Sign-in & passkey

The app uses **Nextcloud Login Flow v2**: the Nextcloud login page opens in the browser (Custom Tab).
You sign in as usual – with password + 2FA **or with a passkey**, if a device is registered in Nextcloud under
*Personal settings → Security → Passwordless authentication*.
Afterwards the app only receives its own **app password**, which appears as "Tankbuch" under
*Security → Devices & sessions* and can be revoked there. When a profile is removed, the app revokes it itself.

## Without Nextcloud (local profile)

The sign-in page (and *Settings → Manage profiles → +*) offers **"Use on this device only"**.
This creates a local profile: the SQLite database is stored only in the app's storage on the phone; there is no
sign-in and no sync. This is useful for trying out the app (e.g. in the emulator without a server) and for anyone
who uses the fuel log on their own.

- **Backup:** *Settings → Export backup* creates a copy of the database (`VACUUM INTO`) and opens the share menu
  (Drive, email, Files …). *Import backup* merges such a file record by record with the existing data, e.g. when
  moving to a new phone. Both also work for Nextcloud profiles.
- **Connect to Nextcloud later:** *Settings → Connect to Nextcloud* starts the login flow. The profile keeps its
  local data and uploads it to the file in Nextcloud on the first sync (or merges it with an existing file).
- **Caution:** uninstalling the app or deleting the profile removes local data unless you have a backup.

### Example data for testing

In **debug builds**, local profiles have a button **"Add example data"** under *Settings → Development*. It adds
"Example diesel" and "Example electric" with entries from the last two years or so (partial fills, holiday trips,
fast chargers, seasonal consumption, two pending prices). Your own vehicles stay unchanged; "Remove example data"
deletes only the example vehicles. The section is hidden for Nextcloud profiles and in release builds, so no
example data ends up in Nextcloud.

## Synchronisation

Every device works with a local SQLite database (works offline). During a sync:

1. `GET` the file via WebDAV (`/remote.php/dav/files/<user>/Tankbuch/tankbuch.db`) including its ETag
2. Merge record by record: every record has a GUID and a modification timestamp; the newer one wins
3. `PUT` with `If-Match: <ETag>` – if another phone uploaded in the meantime (HTTP 412), merge again

This way no entries are lost when two phones record something offline at the same time.
Overwriting the whole SQLite file instead would always let the last upload win.

**Shared fuel log:** share the `Tankbuch` folder in Nextcloud with your partner's account. Each person signs in with
their own account and enters in the settings the path under which the shared folder appears for them.
Note: conflicts are resolved using the device clocks – automatic time should be enabled.

## Languages

The app ships with English and German and follows the phone's language. Any other language (e.g. French) shows
the app in English. From Android 13 on, the language can also be chosen per app
(*Settings → Apps → Tankbuch → Language*).

Numbers, dates and the currency symbol follow the phone's region ($1,234.56 vs. 1.234,56 €). The database stores
numbers and dates independently of language and currency – switching the language changes nothing in the data,
and amounts are never converted. Names you enter yourself (profiles, vehicles, notes) are not translated.

All texts live in `.resx` files. The file without a language code is English and is used for every language
without its own translation:

| File | Content |
|---|---|
| `src/Tankbuch.App/Resources/Strings/AppResources.resx` | UI texts (English, default) |
| `src/Tankbuch.App/Resources/Strings/AppResources.de.resx` | the same texts in German |
| `src/Tankbuch.Core/Resources/Strings.resx` / `Strings.de.resx` | sync and sign-in messages, fuel types, example data |

In code, the texts are accessed through classes generated at build time, e.g. in XAML
`Text="{x:Static res:AppResources.Save}"` and in C# `AppResources.Save`. Placeholders such as `{0}` are filled
with `AppResources.EntriesPendingCount.Fmt(3)`.

**Adding a language** (example: French):

1. Copy `AppResources.resx` to `AppResources.fr.resx` and translate the values (Visual Studio and Rider have a
   table editor for this). Do the same for the core with `Strings.fr.resx`.
2. Add the line `<locale android:name="fr" />` to `Platforms/Android/Resources/xml/locales_config.xml`.
3. Run `dotnet test`: a test checks that every translation contains all texts and the same placeholders.

**Adding a text:** add an entry with the same name to every `.resx` file of the same group.

## Possible extensions

- CSV import of old entries from the paper log / CSV export
- App lock via fingerprint
- Currency setting per profile (instead of the device region)
- iOS: add `net10.0-ios` and implement background sync via `BGTaskScheduler` (requires a Mac)

## License

Released under the [MIT License](LICENSE) – © 2026 flatecoding.
