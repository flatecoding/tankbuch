using Tankbuch.Core.Models;
using Tankbuch.Core.Resources;

namespace Tankbuch.Core.Data;

/// <summary>
/// Erzeugt realistische Beispieldaten zum Ausprobieren der App (v. a. der Statistik):
/// ein Verbrenner und ein Elektroauto über gut zwei Jahre, mit Teilbetankungen,
/// jahreszeitlich schwankendem Verbrauch, wechselnden Preisen und offenen Abrechnungen.
/// Beispielfahrzeuge erkennt man an der Id-Vorsilbe <see cref="IdPrefix"/>.
/// </summary>
public static class DemoData
{
    public const string IdPrefix = "demo-";

    public static bool IsDemo(Vehicle vehicle) => vehicle.Id.StartsWith(IdPrefix, StringComparison.Ordinal);

    public static (List<Vehicle> Vehicles, List<FuelEntry> Entries) Create(DateTime today, int seed = 42)
    {
        var random = new Random(seed);
        var start = today.Date.AddMonths(-26);

        var combustion = new Vehicle
        {
            Id = IdPrefix + "diesel",
            Name = Strings.DemoDieselName,
            LicensePlate = "XX-AB 123",
            EnergyType = EnergyType.Diesel,
            SortOrder = 100,
        };
        var electric = new Vehicle
        {
            Id = IdPrefix + "elektro",
            Name = Strings.DemoElectricName,
            LicensePlate = "XX-CD 456E",
            EnergyType = EnergyType.Elektro,
            SortOrder = 101,
        };

        var entries = new List<FuelEntry>();
        entries.AddRange(CreateCombustion(combustion.Id, start, today, random));
        entries.AddRange(CreateElectric(electric.Id, start, today, random));
        return ([combustion, electric], entries);
    }

    private static IEnumerable<FuelEntry> CreateCombustion(string vehicleId, DateTime start, DateTime today, Random random)
    {
        var date = start;
        var odometer = 61_250;
        var index = 0;

        while (true)
        {
            date = date.AddDays(random.Next(9, 23));
            if (date > today)
            {
                yield break;
            }

            // Ab und zu eine lange Fahrt (Urlaub), sonst Alltag
            var holiday = date.Month is 7 or 8 && random.NextDouble() < 0.4;
            var distance = holiday ? random.Next(700, 860) : random.Next(380, 690);
            odometer += distance;

            // Im Winter etwas mehr Verbrauch, auf der Langstrecke etwas weniger
            var consumption = 5.6 + Winter(date) * 0.9 + (holiday ? -0.4 : 0) + (random.NextDouble() - 0.5) * 0.8;
            var partial = index % 6 == 4;
            var amount = distance * consumption / 100.0 * (partial ? random.Next(45, 70) / 100.0 : 1);

            // Preis schwankt über die Zeit, an der Autobahn teurer
            var price = 1.62 + 0.12 * Math.Sin((date - start).TotalDays / 70.0) + (random.NextDouble() - 0.5) * 0.06 + (holiday ? 0.12 : 0);

            yield return new FuelEntry
            {
                VehicleId = vehicleId,
                Date = date,
                OdometerKm = odometer,
                Amount = Math.Round(amount, 2),
                PricePerUnit = Math.Round(price, 3),
                TotalPrice = FuelEntry.CalculateTotal(Math.Round(amount, 2), Math.Round(price, 3)),
                IsFull = !partial,
                Notes = holiday ? Strings.DemoNoteHoliday : (partial ? Strings.DemoNoteToppedUp : null),
            };
            index++;
        }
    }

    private static IEnumerable<FuelEntry> CreateElectric(string vehicleId, DateTime start, DateTime today, Random random)
    {
        var date = start.AddDays(3);
        var odometer = 18_400;
        var entries = new List<FuelEntry>();
        var fastChargerEntries = new List<FuelEntry>();

        while (true)
        {
            date = date.AddDays(random.Next(4, 11));
            if (date > today)
            {
                break;
            }

            var distance = random.Next(110, 320);
            odometer += distance;

            // Elektroautos brauchen im Winter deutlich mehr
            var consumption = 15.2 + Winter(date) * 4.5 + (random.NextDouble() - 0.5) * 2.0;
            var fastCharger = random.NextDouble() < 0.25;
            var partial = !fastCharger && random.NextDouble() < 0.3;
            var amount = distance * consumption / 100.0 * (partial ? random.Next(50, 80) / 100.0 : 1);
            var price = fastCharger ? 0.59 + random.Next(0, 10) / 100.0 : 0.31 + random.Next(0, 4) / 100.0;

            // Ab und zu kostenlos bei der Familie geladen – ohne kWh-Angabe.
            // Fester Rhythmus statt Zufall, damit die übrigen Demowerte unverändert bleiben.
            var free = !fastCharger && entries.Count % 9 == 5;

            var entry = free
                ? new FuelEntry
                {
                    VehicleId = vehicleId,
                    Date = date,
                    OdometerKm = odometer,
                    Amount = null,
                    IsFree = true,
                    TotalPrice = 0,
                    IsFull = !partial,
                    Notes = Strings.DemoNoteFamily,
                }
                : new FuelEntry
                {
                    VehicleId = vehicleId,
                    Date = date,
                    OdometerKm = odometer,
                    Amount = Math.Round(amount, 2),
                    PricePerUnit = price,
                    TotalPrice = FuelEntry.CalculateTotal(Math.Round(amount, 2), price),
                    IsFull = !partial,
                    Notes = fastCharger ? Strings.DemoNoteFastCharger : (partial ? Strings.DemoNoteTopUpCharge : Strings.DemoNoteWallbox),
                };
            entries.Add(entry);
            if (fastCharger)
            {
                fastChargerEntries.Add(entry);
            }
        }

        // Die Abrechnung der letzten Ladungen am Schnelllader kommt erst noch
        foreach (var pending in fastChargerEntries.TakeLast(2))
        {
            pending.PricePerUnit = null;
            pending.TotalPrice = null;
        }

        return entries;
    }

    /// <summary>1 im tiefsten Winter (Januar), 0 im Hochsommer (Juli).</summary>
    private static double Winter(DateTime date) => (Math.Cos((date.DayOfYear - 15) / 365.0 * 2 * Math.PI) + 1) / 2;
}
