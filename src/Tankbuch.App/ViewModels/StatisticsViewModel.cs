using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Tankbuch.App.Charts;
using Tankbuch.App.Services;
using Tankbuch.Core.Models;
using Tankbuch.Core.Statistics;
using Tankbuch.App.Resources.Strings;
using Tankbuch.Core.Resources;

namespace Tankbuch.App.ViewModels;

/// <summary>Auswahl im Fahrzeug-Filter. <c>Vehicle == null</c> = alle Fahrzeuge.</summary>
public sealed record VehicleOption(Vehicle? Vehicle, string Display)
{
    public override string ToString() => Display;
}

public enum PeriodKind
{
    Last12Months,
    ThisYear,
    LastYear,
    All,
    Custom,
}

public sealed record PeriodOption(PeriodKind Kind, string Display)
{
    public override string ToString() => Display;
}

/// <summary>Eine Kachel der Übersicht.</summary>
public sealed record StatTile(string Label, string Value, string Caption = "")
{
    public bool HasCaption => Caption.Length > 0;
}

/// <summary>Eine Zeile der Bestwerte.</summary>
public sealed record RecordRow(string Label, string Value, string DateText);

/// <summary>Eine Zeile der Jahresübersicht (zugleich Tabellenansicht der Diagramme).</summary>
public sealed record YearRow(string Year, string Distance, string Cost, string Consumption);

public partial class StatisticsViewModel : ObservableObject, IQueryAttributable
{
    /// <summary>Monatskürzel der Gerätesprache ("Jan|Feb|…" aus den Ressourcen).</summary>
    private static string MonthName(int month) => AppResources.MonthAbbreviations.Split('|')[month - 1];

    private readonly DatabaseProvider _databases;
    private readonly ProfileService _profiles;
    private string? _requestedVehicleId;
    private bool _loading;
    private bool _subscribed;

    [ObservableProperty]
    private VehicleOption? _selectedVehicle;

    [ObservableProperty]
    private PeriodOption _selectedPeriod;

    /// <summary>Eigener Zeitraum: von (DatePicker.Date ist ab .NET 10 nullable).</summary>
    [ObservableProperty]
    private DateTime? _customFrom = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);

    [ObservableProperty]
    private DateTime? _customTo = DateTime.Today;

    [ObservableProperty]
    private bool _isCustomPeriod;

    [ObservableProperty]
    private bool _hasVehicles;

    [ObservableProperty]
    private bool _hasData;

    [ObservableProperty]
    private string _emptyText = string.Empty;

    [ObservableProperty]
    private string _heroLabel = string.Empty;

    [ObservableProperty]
    private string _heroValue = string.Empty;

    [ObservableProperty]
    private string _heroCaption = string.Empty;

    [ObservableProperty]
    private string _pendingNote = string.Empty;

    /// <summary>Hinweis, wenn Ladungen ohne kWh-Angabe im Verbrauch fehlen.</summary>
    [ObservableProperty]
    private string _unknownAmountNote = string.Empty;

    [ObservableProperty]
    private string _costChartTitle = string.Empty;

    [ObservableProperty]
    private IReadOnlyList<ChartPoint> _costPoints = [];

    [ObservableProperty]
    private bool _hasCosts;

    [ObservableProperty]
    private string _consumptionChartTitle = string.Empty;

    [ObservableProperty]
    private IReadOnlyList<ChartPoint> _consumptionPoints = [];

    [ObservableProperty]
    private double? _consumptionAverage;

    [ObservableProperty]
    private string _consumptionAverageText = string.Empty;

    [ObservableProperty]
    private bool _showConsumption;

    [ObservableProperty]
    private string _priceChartTitle = string.Empty;

    [ObservableProperty]
    private IReadOnlyList<ChartPoint> _pricePoints = [];

    [ObservableProperty]
    private bool _showPrice;

    [ObservableProperty]
    private bool _showRecords;

    [ObservableProperty]
    private string _singleVehicleHint = string.Empty;

    public StatisticsViewModel(DatabaseProvider databases, ProfileService profiles)
    {
        _databases = databases;
        _profiles = profiles;
        _selectedPeriod = Periods[0];
    }

    public ObservableCollection<VehicleOption> VehicleOptions { get; } = [];

    public IReadOnlyList<PeriodOption> Periods { get; } =
    [
        new(PeriodKind.Last12Months, AppResources.StatsPeriodLast12Months),
        new(PeriodKind.ThisYear, AppResources.StatsPeriodThisYear),
        new(PeriodKind.LastYear, AppResources.StatsPeriodLastYear),
        new(PeriodKind.All, AppResources.StatsPeriodAll),
        new(PeriodKind.Custom, AppResources.StatsPeriodCustom),
    ];

    public ObservableCollection<StatTile> Tiles { get; } = [];

    public ObservableCollection<RecordRow> Records { get; } = [];

    public ObservableCollection<YearRow> Years { get; } = [];

    /// <summary>Aus der Eintragsliste: Statistik direkt für dieses Fahrzeug öffnen.</summary>
    public void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        if (query.TryGetValue("vehicleId", out var id) && id is string vehicleId)
        {
            _requestedVehicleId = vehicleId;
        }
    }

    public void Subscribe()
    {
        if (_subscribed)
        {
            return;
        }

        _subscribed = true;
        _databases.DataChanged += OnDataChanged;
        _profiles.ActiveProfileChanged += OnDataChanged;
    }

    public void Unsubscribe()
    {
        _subscribed = false;
        _databases.DataChanged -= OnDataChanged;
        _profiles.ActiveProfileChanged -= OnDataChanged;
    }

    partial void OnSelectedVehicleChanged(VehicleOption? value)
    {
        if (!_loading)
        {
            _ = LoadAsync();
        }
    }

    partial void OnSelectedPeriodChanged(PeriodOption value)
    {
        IsCustomPeriod = value.Kind == PeriodKind.Custom;
        if (!_loading)
        {
            _ = LoadAsync();
        }
    }

    public async Task LoadAsync()
    {
        if (_profiles.ActiveProfile is null)
        {
            return;
        }

        var db = await _databases.GetActiveAsync();
        var vehicles = await db.GetVehiclesAsync();
        var entries = (await db.GetAllEntriesAsync()).GroupBy(e => e.VehicleId).ToDictionary(g => g.Key, g => g.ToList());

        RefreshVehicleOptions(vehicles);
        HasVehicles = vehicles.Count > 0;
        if (!HasVehicles)
        {
            HasData = false;
            EmptyText = AppResources.StatsNoVehicles;
            return;
        }

        var selected = SelectedVehicle?.Vehicle;
        var scope = selected is null ? vehicles : [selected];

        // Jedes Fahrzeug einzeln berechnen (Verbrauch braucht den Vorgänger desselben Fahrzeugs).
        var stats = scope
            .SelectMany(v => FuelStatistics.Calculate(entries.GetValueOrDefault(v.Id) ?? [], v.EnergyType))
            .ToList();

        var today = DateTime.Today;
        var period = SelectedPeriod.Kind switch
        {
            PeriodKind.ThisYear => StatisticsPeriod.Year(today.Year),
            PeriodKind.LastYear => StatisticsPeriod.Year(today.Year - 1),
            PeriodKind.All => StatisticsPeriod.All,
            PeriodKind.Custom => CustomPeriod(),
            _ => StatisticsPeriod.Last12Months(today),
        };

        var report = StatisticsCalculator.Build(stats, period, today);
        var s = report.Summary;
        HasData = s.EntryCount > 0;
        EmptyText = HasData ? string.Empty : AppResources.StatsNoEntries;

        // Menge und Verbrauch nur, wenn alle betrachteten Fahrzeuge dieselbe Einheit haben.
        var unitsInScope = scope.Where(v => entries.ContainsKey(v.Id)).Select(v => v.UnitSymbol).Distinct().ToList();
        var unit = unitsInScope.Count == 1 ? unitsInScope[0] : null;
        bool? isElectric = unit switch { "kWh" => true, "l" => false, _ => null };
        var refuels = isElectric switch
        {
            true => AppResources.StatsCountCharges,
            false => AppResources.StatsCountRefuels,
            null => AppResources.StatsCountMixed,
        };
        var refueled = isElectric switch
        {
            true => AppResources.StatsAmountCharged,
            false => AppResources.StatsAmountFueled,
            null => AppResources.StatsAmountMixed,
        };

        HeroLabel = SelectedPeriod.Kind == PeriodKind.Custom
            ? AppResources.StatsHeroLabel.Fmt($"{Format.ShortDate(period.From!.Value)} – {Format.ShortDate(period.To!.Value)}")
            : AppResources.StatsHeroLabel.Fmt(SelectedPeriod.Display);
        HeroValue = Format.Money(s.TotalCost);
        HeroCaption = s.AverageCostPerMonth is { } perMonth ? AppResources.StatsPerMonth.Fmt(Format.Money(perMonth)) : string.Empty;
        PendingNote = s.PendingPriceCount switch
        {
            0 => string.Empty,
            1 => AppResources.StatsPendingOne,
            var n => AppResources.StatsPendingMany.Fmt(n),
        };

        UnknownAmountNote = unit is null ? string.Empty : s.UnknownAmountCount switch
        {
            0 => string.Empty,
            1 => AppResources.StatsUnknownAmountOne,
            var n => AppResources.StatsUnknownAmountMany.Fmt(n),
        };

        Tiles.Clear();
        Tiles.Add(new StatTile(AppResources.StatsDistanceDriven, Format.Km(s.DistanceKm)));
        if (unit is not null && selected is not null)
        {
            Tiles.Add(new StatTile(AppResources.StatsAvgConsumption, s.AverageConsumptionPer100Km is { } c ? Format.Consumption(c, unit) : "–",
                s.AverageConsumptionPer100Km is null ? AppResources.StatsConsumptionLater : string.Empty));
        }

        Tiles.Add(new StatTile(AppResources.StatsAvgCostPer100, s.AverageCostPer100Km is { } c100 ? Format.Money(c100) : "–"));
        if (unit is not null)
        {
            Tiles.Add(new StatTile(AppResources.StatsAvgPricePerUnit.Fmt(unit), s.AveragePricePerUnit is { } p ? Format.UnitPrice(p, unit) : "–"));
            Tiles.Add(new StatTile(refueled, Format.Amount(s.TotalAmount, unit)));
        }

        Tiles.Add(new StatTile(refuels, s.EntryCount.ToString(Format.Culture)));
        if (s.FreeCount > 0)
        {
            Tiles.Add(new StatTile(AppResources.StatsFreeCount, s.FreeCount.ToString(Format.Culture)));
        }
        Tiles.Add(new StatTile(AppResources.StatsAvgDistanceBetween, s.AverageDistanceBetweenKm is { } d ? Format.Km((int)Math.Round(d)) : "–"));
        if (s.DistanceKm > 0 && s.TotalCost > 0)
        {
            Tiles.Add(new StatTile(AppResources.StatsCostPerKm, Format.Money(s.TotalCost / s.DistanceKm, 3)));
        }

        // Kostendiagramm: bei "Gesamt" nach Jahren, sonst nach Monaten
        var byYear = SelectedPeriod.Kind == PeriodKind.All && report.YearlyCosts.Count > 1;
        CostChartTitle = byYear ? AppResources.StatsCostsPerYear : AppResources.StatsCostsPerMonth;
        CostPoints = (byYear ? report.YearlyCosts : report.MonthlyCosts)
            .Select(b => new ChartPoint(
                b.Start,
                b.Cost,
                byYear ? b.Start.Year.ToString(Format.Culture) : MonthName(b.Start.Month),
                $"{(byYear ? b.Start.Year.ToString(Format.Culture) : MonthName(b.Start.Month) + " " + b.Start.ToString("yy", Format.Culture))}: {Format.Money(b.Cost)}"))
            .ToList();
        // Ein einzelner Balken ist kein Diagramm – dafür steht die Zahl schon oben.
        HasCosts = HasData && CostPoints.Count > 1 && CostPoints.Any(p => p.Value > 0);

        // Verbrauch und Preis nur für ein einzelnes Fahrzeug sinnvoll
        if (selected is not null && unit is not null)
        {
            ConsumptionChartTitle = AppResources.StatsConsumptionTitle.Fmt(unit);
            ConsumptionPoints = report.Consumption
                .Select(p => new ChartPoint(p.Date, p.Value, Format.CompactDate(p.Date), Format.Consumption(p.Value, unit)))
                .ToList();
            ConsumptionAverage = s.AverageConsumptionPer100Km;
            ConsumptionAverageText = s.AverageConsumptionPer100Km is { } avg ? AppResources.AverageValue.Fmt(avg.ToString("N1", Format.Culture)) : string.Empty;
            ShowConsumption = ConsumptionPoints.Count >= 2;

            PriceChartTitle = AppResources.StatsPricePerUnit.Fmt(unit);
            PricePoints = report.PricePerUnit
                .Select(p => new ChartPoint(p.Date, p.Value, Format.CompactDate(p.Date), Format.UnitPrice(p.Value, unit)))
                .ToList();
            ShowPrice = PricePoints.Count >= 2;

            Records.Clear();
            var r = report.Records;
            AddRecord(AppResources.StatsLowestConsumption, r.LowestConsumption, v => Format.Consumption(v, unit));
            AddRecord(AppResources.StatsHighestConsumption, r.HighestConsumption, v => Format.Consumption(v, unit));
            AddRecord(AppResources.StatsLowestPrice.Fmt(unit), r.LowestPrice, v => Format.UnitPrice(v, unit));
            AddRecord(AppResources.StatsHighestPrice.Fmt(unit), r.HighestPrice, v => Format.UnitPrice(v, unit));
            AddRecord(
                selected.EnergyType.IsElectric() ? AppResources.StatsLongestDistanceCharge : AppResources.StatsLongestDistanceRefuel, r.LongestDistance, v => Format.Km((int)v));
            ShowRecords = HasData && Records.Count > 0;
            SingleVehicleHint = string.Empty;
        }
        else
        {
            ShowConsumption = false;
            ShowPrice = false;
            ShowRecords = false;
            Records.Clear();
            SingleVehicleHint = HasData ? AppResources.StatsSingleVehicleHint : string.Empty;
        }

        Years.Clear();
        foreach (var y in report.Years)
        {
            Years.Add(new YearRow(
                y.Year.ToString(Format.Culture),
                Format.Km(y.DistanceKm),
                Format.Money(y.TotalCost),
                unit is not null && selected is not null && y.AverageConsumptionPer100Km is { } yc ? Format.Consumption(yc, unit) : "–"));
        }
    }

    partial void OnCustomFromChanged(DateTime? value) => OnCustomRangeChanged();

    partial void OnCustomToChanged(DateTime? value) => OnCustomRangeChanged();

    private void OnCustomRangeChanged()
    {
        if (!_loading && IsCustomPeriod)
        {
            _ = LoadAsync();
        }
    }

    /// <summary>Von/Bis aus den Kalendern; vertauschte Angaben werden einfach umgedreht.</summary>
    private StatisticsPeriod CustomPeriod()
    {
        var from = (CustomFrom ?? DateTime.Today).Date;
        var to = (CustomTo ?? DateTime.Today).Date;
        return from <= to ? new StatisticsPeriod(from, to) : new StatisticsPeriod(to, from);
    }

    private void AddRecord(string label, RecordValue? value, Func<double, string> format)
    {
        if (value is not null)
        {
            Records.Add(new RecordRow(label, format(value.Value), Format.Date(value.Date)));
        }
    }

    private void RefreshVehicleOptions(List<Vehicle> vehicles)
    {
        _loading = true;
        try
        {
            var wantedId = _requestedVehicleId ?? SelectedVehicle?.Vehicle?.Id;
            _requestedVehicleId = null;

            VehicleOptions.Clear();
            VehicleOptions.Add(new VehicleOption(null, AppResources.StatsAllVehicles));
            foreach (var v in vehicles)
            {
                VehicleOptions.Add(new VehicleOption(v, v.Name));
            }

            // Mit nur einem Fahrzeug direkt dieses zeigen (dann gibt es auch Verbrauch und Bestwerte).
            SelectedVehicle = VehicleOptions.FirstOrDefault(o => o.Vehicle?.Id == wantedId)
                ?? (vehicles.Count == 1 ? VehicleOptions[1] : VehicleOptions[0]);
        }
        finally
        {
            _loading = false;
        }
    }

    private void OnDataChanged(object? sender, EventArgs e) =>
        MainThread.BeginInvokeOnMainThread(async () => await LoadAsync());
}
