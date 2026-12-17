# Tankbuch

Android app (.NET MAUI, C#) that replaces the paper fuel log. Multiple vehicles (diesel, petrol, electric, LPG),
data stored as an SQLite file in your own Nextcloud (Login Flow v2, password or passkey), in Google Drive, OneDrive
or Dropbox – or used on the device only, without any server.

## Project structure

```
Tankbuch.slnx
src/Tankbuch.Core/          Platform-independent logic (net10.0) – most of the code lives here
  Models/                   Vehicle, FuelEntry, EnergyType, ISyncEntity
  Data/                     TankbuchDatabase (sqlite-net), DatabaseSchema, demo data
  Statistics/               Distance since last refuel/charge, consumption, costs, reports per period
  Nextcloud/                LoginFlowV2Client, OcsClient, WebDavClient
  Storage/                  IRemoteFileStore, Google Drive / OneDrive / Dropbox clients, OAuth with PKCE
  Sync/                     SyncEngine, DatabaseMerger
  Profiles/                 Profile (user profile, without password)
  Resources/                Strings.resx (+ .de.resx): texts of the core library, e.g. error messages
src/Tankbuch.App/           MAUI app (net10.0-android)
  Services/                 Profiles, settings, database per profile, SyncCoordinator, CloudStorageService
  Resources/Strings/        AppResources.resx (+ .de.resx): all UI texts
  Charts/                   Column and line charts drawn with MAUI Graphics (no third-party library)
  ViewModels/ Views/        MVVM with CommunityToolkit.Mvvm
  Platforms/Android/        MainActivity, OAuth callback, WorkManager background sync, per-app language config
tools/Tankbuch.Import/      One-off CSV import of old entries into a tankbuch.db (command line)
tests/Tankbuch.Core.Tests/  xUnit tests for statistics, merging, sync, cloud clients, URL normalisation, translations
```

## Building (Linux + Rider)

1. Install the .NET 10 SDK, then run `dotnet workload install maui-android`
2. Android SDK + JDK 17 (Rider: *Settings → Environment → Android*)
3. Open `Tankbuch.slnx` in Rider, run the restore, connect a device via USB and start `Tankbuch.App`
4. Tests: `dotnet test tests/Tankbuch.Core.Tests`

Visual Studio on Windows works as well (workload *.NET Multi-platform App UI development*).

## Installing on a phone (without an app store)

Releases are signed APK files. Android only installs an update if it is signed with **the same key** as the
installed app – keep the key file and its password safe (e.g. in a password manager). If the key is lost, the app
has to be uninstalled and reinstalled; local data survives only via sync or an exported backup.

### 1. Create the signing key (once)

```
keytool -genkeypair -v -keystore tankbuch.jks -storetype PKCS12 -alias tankbuch -keyalg RSA -keysize 4096 -validity 36500
```

`keytool` comes with every JDK. Store `tankbuch.jks` **outside** the repository (`*.jks` is ignored by Git anyway).
For the Google Drive client ID you need the SHA-1 fingerprint: `keytool -list -v -keystore tankbuch.jks`.

### 2a. Build locally

```
# PowerShell
$env:TANKBUCH_KEYSTORE_PASSWORD = "<password>"
dotnet publish src/Tankbuch.App -f net10.0-android -c Release -o publish -p:TankbuchKeystore=C:\path\to\tankbuch.jks
```

The installable file is `publish/io.github.flatecoding.tankbuch-Signed.apk` (about 20 MB).
Release builds target 64-bit ARM phones only; add `-p:RuntimeIdentifiers=android-x64` for the emulator.
Copy the APK to the phone (USB, email, cloud) and open it; Android asks once to allow installing from that app.
For an update, raise `ApplicationVersion` in `Tankbuch.App.csproj`, rebuild and install over the old version.

### 2b. Build on GitHub (recommended)

`.github/workflows/release.yml` builds a signed APK whenever a version tag is pushed and attaches it to a
GitHub release. Add these secrets under *Settings → Secrets and variables → Actions*:

| Secret | Value |
|---|---|
| `TANKBUCH_KEYSTORE_BASE64` | the key file as Base64, e.g. PowerShell: `[Convert]::ToBase64String([IO.File]::ReadAllBytes("tankbuch.jks")) \| Set-Clipboard` |
| `TANKBUCH_KEYSTORE_PASSWORD` | the key password |
| `TANKBUCH_GOOGLE_DRIVE_CLIENT_ID`, `TANKBUCH_ONEDRIVE_CLIENT_ID`, `TANKBUCH_DROPBOX_CLIENT_ID` | optional, see [Google Drive, OneDrive and Dropbox](#google-drive-onedrive-and-dropbox) |

Then publish a version:

```
git tag v1.0.0
git push origin v1.0.0
```

The version name comes from the tag; the version code is derived from it (v1.2.3 → 10203), so every new tag must
be higher than the previous one.

### 3. Updates via Obtainium

[Obtainium](https://github.com/ImranR98/Obtainium) installs and updates apps directly from GitHub releases.
Install it on the phone (APK from its releases page), add the app with the URL
`https://github.com/flatecoding/tankbuch` and install. Obtainium then reports new releases and installs them.

Later options: [IzzyOnDroid](https://izzyondroid.org/docs/general/AppInclusionPolicy/) (an F-Droid repository that
takes APKs from GitHub releases) or Google Play. A Play installation is signed with a different key, so switching
from the APK to Play requires a reinstall – sync or export a backup first.

## Features

| Area | Implementation |
|---|---|
| Vehicles | any number; the fuel type determines the unit (litres or kWh) |
| Entries | date, total odometer, amount, price per l/kWh, total price (each calculates the other), full yes/no, note |
| Distance since last refuel/charge | calculated from the odometer difference – for every vehicle |
| Consumption | l or kWh/100 km between two "full" entries; partial fills are included |
| Late charging bills | leave the price empty → "Price pending", filter "Only pending prices", fill in later |
| Edit/delete | every entry at any time; deletions are synced as tombstones |
| Profiles | multiple accounts (Nextcloud, Google Drive, OneDrive, Dropbox), credentials in the Android Keystore (SecureStorage) – or local without network storage |
| Statistics | own tab: costs in the period, key figures (distance, avg. consumption, avg. cost/100 km, avg. price …), costs per month/year, consumption and price history, records, yearly overview; filter by vehicle and period (including a custom from–to range via calendar) |
| Backup | export the database (share menu) and import it (merged with the existing data) |
| Sync | on start, when returning to the app, after saving, in the background (15 min – 12 h), optionally Wi-Fi only |
| Languages | English and German, following the phone's language (see below) |
| Appearance | light, dark or following the system (*Settings → Appearance*), switches instantly |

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
- **Connect network storage later:** *Settings → Connect network storage* opens the sign-in page (Nextcloud,
  Google Drive, OneDrive or Dropbox). The profile keeps its local data and uploads it to the file on the first sync
  (or merges it with an existing file).
- **Caution:** uninstalling the app or deleting the profile removes local data unless you have a backup.

### Example data for testing

In **debug builds**, local profiles have a button **"Add example data"** under *Settings → Development*. It adds
"Example diesel" and "Example electric" with entries from the last two years or so (partial fills, holiday trips,
fast chargers, seasonal consumption, two pending prices). Your own vehicles stay unchanged; "Remove example data"
deletes only the example vehicles. The section is hidden for Nextcloud profiles and in release builds, so no
example data ends up in Nextcloud.

## Importing old entries (one-off)

Older entries, e.g. from a paper log book, can be imported once with a small command-line tool. It is
deliberately not part of the app, since most users only add new entries.

1. Create the vehicle in the app and sync on every phone.
2. Get a copy of the database: download `tankbuch.db` from Nextcloud/cloud storage, or use the export in the app.
3. Fill in a CSV file, e.g. in LibreOffice, saved with `;` as separator. Template: `tools/Tankbuch.Import/vorlage.csv`

   | Column | Content |
   |---|---|
   | `Datum` | date, e.g. `26.11.25` or `26.11.2025` (required) |
   | `km` | total odometer reading (required) |
   | `Menge` | litres or kWh, `ca. 25` is accepted (stored as 25, with a note in the output) |
   | `Preis` | price per litre/kWh |
   | `Gesamt` | total paid – kept as is, even if it differs from amount × price |
   | `Voll` | `nein` for a partial fill (default: full) |
   | `Kostenlos` | `x` for free charging, e.g. at family or friends – only date and km needed |
   | `Notiz` | free text |

   `-`, `—` and `?` count as empty. Without a total the entry is imported as "billing pending".
   English column names (`Date;Odometer;Amount;Price;Total;Full;Free;Notes`) work as well.

   Alternatively enter the rows in the browser with `tools/Tankbuch.Import/csv-erfassung.html` (offline, German
   UI; date, odometer, price, litres, total and partial fill only). It saves `Tankdaten_yyyymmdd_hhmm.csv` and
   can load such a file again to continue.
4. Dry run (without `--apply`) – checks everything and changes nothing:
   ```
   dotnet run --project tools/Tankbuch.Import -- tankbuch.db --vehicle "Seat" --csv ~/Downloads/Tankdaten_20261217_0801.csv
   ```
   The CSV is checked against a temporary copy of the database. Every row is listed as new, already present or
   faulty (unreadable date, missing odometer), with hints: total far off amount × price (swapped columns?),
   odometer lower than on an earlier date, estimated values.
5. Import (with `--apply`):
   ```
   dotnet run --project tools/Tankbuch.Import -- tankbuch.db --vehicle "Seat" --csv ~/Downloads/Tankdaten_20261217_0801.csv --apply
   ```
   Same checks, but the new rows are written to `tankbuch.db`, after a backup `tankbuch.db.backup-…` has been
   created. Faulty rows abort the import; add `--skip-invalid` to import only the valid ones. Hints do not stop
   it, so check them in the dry run. Rows with the same date and odometer as an existing entry are skipped: the
   import can be repeated, but it does not correct entries that were already imported.
   Fill-ups that were never written down: add a row with only date, km and `Voll` = `nein`. No consumption is
   calculated across the gap, and for combustion vehicles the app shows it as "not recorded" instead of pending.
6. Upload `tankbuch.db` again (or import it in the app). The phones pick up the new entries on the next sync;
   entries they added in the meantime are kept, because sync merges record by record.

## Synchronisation

Every device works with a local SQLite database (works offline). During a sync:

1. Download the file including a version marker (with Nextcloud via WebDAV:
   `/remote.php/dav/files/<user>/Tankbuch/tankbuch.db` and its ETag)
2. Merge record by record: every record has a GUID and a modification timestamp; the newer one wins
3. Upload only if the file is still at that version – if another phone uploaded in the meantime, merge again

| Storage | Version marker | Conditional upload |
|---|---|---|
| Nextcloud | ETag | `PUT` with `If-Match` (HTTP 412 on conflict) |
| OneDrive | eTag | `PUT …:/content` with `If-Match` or `conflictBehavior=fail` |
| Dropbox | rev | `files/upload` with mode `update` + rev or `add` |
| Google Drive | version | Drive v3 has no conditional upload: the version is compared right before uploading (a tiny window remains) |

This way no entries are lost when two phones record something offline at the same time.
Overwriting the whole SQLite file instead would always let the last upload win.

**Shared fuel log:** share the `Tankbuch` folder in Nextcloud or Dropbox with your partner's account. Each person
signs in with their own account and enters in the settings the path under which the shared folder appears for them.
With Google Drive and OneDrive all devices must use the same account: the app only accesses files it created itself
(Google scope `drive.file`) or the own OneDrive (`Files.ReadWrite`), not folders shared by others.
Note: conflicts are resolved using the device clocks – automatic time should be enabled.

## Google Drive, OneDrive and Dropbox

Sign-in runs in the browser (Custom Tab) with OAuth 2.0 *Authorization Code + PKCE* – the app never sees the password
and needs no client secret. The refresh token is stored in the Android Keystore (SecureStorage); removing a profile
revokes it at Google and Dropbox (Microsoft offers no revocation endpoint for apps – remove access in the Microsoft
account if needed).

Each provider requires an app registration whose **client ID** is compiled into the app. Providers without a client
ID are simply not shown. Copy `src/Tankbuch.App/CloudClientIds.props.example` to `CloudClientIds.props` (ignored by
Git) and fill in the IDs – or pass them on the command line, e.g. `dotnet build -p:TankbuchDropboxClientId=…`.

The redirect URIs use the scheme `io.github.flatecoding.tankbuch` (= `ApplicationId`). If you change the `ApplicationId`,
also change `CloudStorageService.RedirectScheme` and the redirect URIs below.

**Google Drive** – [Google Cloud Console](https://console.cloud.google.com/)

1. Create a project, enable the **Google Drive API**.
2. *OAuth consent screen*: user type "External", add the scope `…/auth/drive.file`. While the app is in "Testing",
   add your Google accounts as test users – Google then expires the sign-in after 7 days; "In production" avoids
   this (`drive.file` is not a restricted scope, so no security assessment is needed).
3. *Credentials → Create OAuth client ID → Android*: package name `io.github.flatecoding.tankbuch` and the SHA-1 of your
   signing key (`keytool -list -v -keystore …`). Under *Advanced settings* enable **Custom URI scheme**
   (disabled by default for new clients).
4. Redirect URI used by the app: `io.github.flatecoding.tankbuch:/oauth2redirect` → `TankbuchGoogleDriveClientId`.

**OneDrive** – [Microsoft Entra admin center](https://entra.microsoft.com/) → *App registrations → New registration*

1. Supported account types: "Accounts in any organizational directory and personal Microsoft accounts".
2. *Authentication → Add a platform → Mobile and desktop applications*, custom redirect URI
   `io.github.flatecoding.tankbuch://oauth2redirect`.
3. *API permissions*: Microsoft Graph (delegated) `Files.ReadWrite`, `User.Read`, `offline_access`.
4. *Application (client) ID* → `TankbuchOneDriveClientId`.

**Dropbox** – [Dropbox App Console](https://www.dropbox.com/developers/apps)

1. *Create app*: Scoped access, "Full Dropbox" (needed for shared folders; "App folder" also works if every device
   uses the same account).
2. *Permissions*: `files.content.read`, `files.content.write`, `account_info.read` – click *Submit*.
3. *Settings → OAuth 2 → Redirect URIs*: `io.github.flatecoding.tankbuch://oauth2redirect`; "Allow public clients (PKCE)"
   must be enabled.
4. *App key* → `TankbuchDropboxClientId`. In development status, up to 500 users can sign in without a review.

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

- CSV export
- App lock via fingerprint
- Currency setting per profile (instead of the device region)
- iOS: add `net10.0-ios` and implement background sync via `BGTaskScheduler` (requires a Mac)

## License

Released under the [MIT License](LICENSE) – © 2026 flatecoding.
