using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Tankbuch.App.Services;
using Tankbuch.App.Views;
using Tankbuch.Core.Models;
using Tankbuch.Core.Statistics;
using Tankbuch.App.Resources.Strings;
using Tankbuch.Core.Resources;

namespace Tankbuch.App.ViewModels;

/// <summary>Eine Zeile der Eintragsliste – entspricht einer Zeile im Papierheft plus berechneter Werte.</summary>
public sealed class EntryRow
{
    public required string Id { get; init; }

    public required string DateText { get; init; }

    public required string OdometerText { get; init; }

    public required string AmountText { get; init; }

    public required string PriceText { get; init; }

    public required string TotalText { get; init; }

    /// <summary>"+ 612 km seit letztem Tanken/Laden"</summary>
    public string DistanceText { get; init; } = string.Empty;

    public string ConsumptionText { get; init; } = string.Empty;

    public string NotesText { get; init; } = string.Empty;

    public bool IsPending { get; init; }

    public bool IsPartial { get; init; }
}

public partial class EntriesViewModel : ObservableObject, IQueryAttributable
{
    private readonly DatabaseProvider _databases;
    private readonly SyncCoordinator _sync;
    private List<EntryRow> _allRows = [];
    private bool _subscribed;

    [ObservableProperty]
    private string _vehicleId = string.Empty;

    [ObservableProperty]
    private string _title = string.Empty;

    [ObservableProperty]
    private string _summaryLine1 = string.Empty;

    [ObservableProperty]
    private string _summaryLine2 = string.Empty;

    [ObservableProperty]
    private string _pendingText = string.Empty;

    [ObservableProperty]
    private bool _showOnlyPending;

    [ObservableProperty]
    private bool _isRefreshing;

    [ObservableProperty]
    private bool _isEmpty;

    public EntriesViewModel(DatabaseProvider databases, SyncCoordinator sync)
    {
        _databases = databases;
        _sync = sync;
    }

    public ObservableCollection<EntryRow> Entries { get; } = [];

    public void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        if (query.TryGetValue("vehicleId", out var id) && id is string vehicleId)
        {
            VehicleId = vehicleId;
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
    }

    public void Unsubscribe()
    {
        _subscribed = false;
        _databases.DataChanged -= OnDataChanged;
    }

    [RelayCommand]
    public async Task LoadAsync()
    {
        if (string.IsNullOrEmpty(VehicleId))
        {
            return;
        }

        var db = await _databases.GetActiveAsync();
        var vehicle = await db.GetVehicleAsync(VehicleId);
        if (vehicle is null)
        {
            // Fahrzeug wurde (evtl. auf dem anderen Handy) gelöscht.
            await Shell.Current.GoToAsync(AppShell.VehiclesRoute);
            return;
        }

        var unit = vehicle.UnitSymbol;
        var isElectric = vehicle.EnergyType.IsElectric();
        Title = vehicle.Name;

        var stats = FuelStatistics.Calculate(await db.GetEntriesAsync(VehicleId), vehicle.EnergyType);
        var totals = FuelStatistics.CalculateTotals(stats);

        SummaryLine1 = totals.AverageConsumptionPer100Km is { } avg
            ? AppResources.AverageValue.Fmt(Format.Consumption(avg, unit)) +
              (totals.AverageCostPer100Km is { } cost ? $" · {Format.Money(cost)}/100 km" : string.Empty)
            : AppResources.EntriesConsumptionLater;
        SummaryLine2 = totals.EntryCount == 0
            ? string.Empty
            : AppResources.EntriesTracked.Fmt(Format.Km(totals.TrackedDistanceKm), Format.Money(totals.TotalCost)) +
              (totals.AveragePricePerUnit is { } p ? " · " + AppResources.AverageValue.Fmt(Format.UnitPrice(p, unit)) : string.Empty) +
              (totals.UnknownAmountCount > 0 ? " · " + AppResources.EntriesUnknownAmountCount.Fmt(totals.UnknownAmountCount) : string.Empty);
        PendingText = totals.PendingPriceCount == 0 ? string.Empty : AppResources.EntriesPendingCount.Fmt(totals.PendingPriceCount);

        _allRows = stats
            .AsEnumerable()
            .Reverse() // neueste oben
            .Select(s => new EntryRow
            {
                Id = s.Entry.Id,
                DateText = Format.Date(s.Entry.Date),
                OdometerText = Format.Km(s.Entry.OdometerKm),
                AmountText = s.Entry.Amount is { } amount ? Format.Amount(amount, unit) : AppResources.EntryAmountUnknown.Fmt(unit),
                PriceText = s.Entry.IsFree
                    ? AppResources.EntryFreeBadge
                    : s.Entry.PricePerUnit is { } price ? Format.UnitPrice(price, unit) : s.IsMissedRefuel ? AppResources.EntryMissedRefuel : AppResources.EntryPricePending,
                TotalText = s.Entry.TotalPrice is { } total ? Format.Money(total) : "–",
                DistanceText = s.DistanceSincePreviousKm is { } d
                    ? (isElectric ? AppResources.EntryDistanceSinceCharge : AppResources.EntryDistanceSinceRefuel).Fmt(Format.Km(d))
                    : AppResources.EntryFirst,
                ConsumptionText = s.ConsumptionPer100Km is { } c ? Format.Consumption(c, unit) : string.Empty,
                NotesText = s.Entry.Notes ?? string.Empty,
                IsPending = s.Entry.IsPricePending && !s.IsMissedRefuel,
                IsPartial = !s.Entry.IsFull && !s.IsMissedRefuel,
            })
            .ToList();

        ApplyFilter();
    }

    partial void OnShowOnlyPendingChanged(bool value) => ApplyFilter();

    private void ApplyFilter()
    {
        Entries.Clear();
        foreach (var row in _allRows.Where(r => !ShowOnlyPending || r.IsPending))
        {
            Entries.Add(row);
        }

        IsEmpty = Entries.Count == 0;
    }

    [RelayCommand]
    private async Task RefreshAsync()
    {
        try
        {
            var result = await _sync.SyncAsync(SyncTrigger.Manual);
            if (!result.Success)
            {
                await Dialogs.InfoAsync(AppResources.Sync, result.Message);
            }

            await LoadAsync();
        }
        finally
        {
            IsRefreshing = false;
        }
    }

    [RelayCommand]
    private Task AddEntryAsync() =>
        Shell.Current.GoToAsync($"{nameof(EntryEditPage)}?vehicleId={VehicleId}");

    [RelayCommand]
    private Task OpenEntryAsync(EntryRow row) =>
        Shell.Current.GoToAsync($"{nameof(EntryEditPage)}?vehicleId={VehicleId}&entryId={row.Id}");

    [RelayCommand]
    private Task OpenStatisticsAsync() =>
        Shell.Current.GoToAsync($"{AppShell.StatisticsRoute}?vehicleId={VehicleId}");

    [RelayCommand]
    private Task EditVehicleAsync() =>
        Shell.Current.GoToAsync($"{nameof(VehicleEditPage)}?id={VehicleId}");

    private void OnDataChanged(object? sender, EventArgs e) =>
        MainThread.BeginInvokeOnMainThread(async () => await LoadAsync());
}
