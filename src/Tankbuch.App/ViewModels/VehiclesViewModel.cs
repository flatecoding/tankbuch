using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Tankbuch.App.Services;
using Tankbuch.App.Views;
using Tankbuch.Core.Models;
using Tankbuch.Core.Statistics;
using Tankbuch.Core.Sync;
using Tankbuch.App.Resources.Strings;
using Tankbuch.Core.Resources;

namespace Tankbuch.App.ViewModels;

public sealed class VehicleCard
{
    public required Vehicle Vehicle { get; init; }

    public string Title => Vehicle.Name;

    public string Subtitle { get; init; } = string.Empty;

    public string ConsumptionText { get; init; } = string.Empty;

    public string LastEntryText { get; init; } = string.Empty;

    public string PendingText { get; init; } = string.Empty;

    public bool HasPending => PendingText.Length > 0;

    public string Icon => Vehicle.EnergyType.IsElectric() ? "⚡" : "⛽";
}

public partial class VehiclesViewModel : ObservableObject
{
    private readonly DatabaseProvider _databases;
    private readonly SyncCoordinator _sync;
    private readonly ProfileService _profiles;
    private bool _subscribed;

    [ObservableProperty]
    private bool _isRefreshing;

    [ObservableProperty]
    private string _syncStatus = string.Empty;

    [ObservableProperty]
    private bool _isEmpty;

    /// <summary>Hinweis in der leeren Liste – ohne Sync-Tipp, wenn das Profil nur lokal gespeichert wird.</summary>
    [ObservableProperty]
    private string _emptyHint = string.Empty;

    public VehiclesViewModel(DatabaseProvider databases, SyncCoordinator sync, ProfileService profiles)
    {
        _databases = databases;
        _sync = sync;
        _profiles = profiles;
    }

    public ObservableCollection<VehicleCard> Vehicles { get; } = [];

    public void Subscribe()
    {
        if (_subscribed)
        {
            return;
        }

        _subscribed = true;
        _databases.DataChanged += OnDataChanged;
        _sync.SyncCompleted += OnSyncCompleted;
        _profiles.ActiveProfileChanged += OnDataChanged;
    }

    public void Unsubscribe()
    {
        if (!_subscribed)
        {
            return;
        }

        _subscribed = false;
        _databases.DataChanged -= OnDataChanged;
        _sync.SyncCompleted -= OnSyncCompleted;
        _profiles.ActiveProfileChanged -= OnDataChanged;
    }

    [RelayCommand]
    public async Task LoadAsync()
    {
        if (_profiles.ActiveProfile is null)
        {
            return;
        }

        var db = await _databases.GetActiveAsync();
        var vehicles = await db.GetVehiclesAsync();
        var allEntries = await db.GetAllEntriesAsync();

        var cards = vehicles.Select(v =>
        {
            var stats = FuelStatistics.Calculate(allEntries.Where(e => e.VehicleId == v.Id), v.EnergyType);
            var totals = FuelStatistics.CalculateTotals(stats);
            var last = stats.LastOrDefault()?.Entry;

            return new VehicleCard
            {
                Vehicle = v,
                Subtitle = string.Join(" · ", new[]
                {
                    v.EnergyType.DisplayName(),
                    v.LicensePlate,
                    totals.LastOdometerKm is { } km ? Format.Km(km) : null,
                }.Where(s => !string.IsNullOrWhiteSpace(s))),
                ConsumptionText = totals.AverageConsumptionPer100Km is { } c
                    ? AppResources.AverageValue.Fmt(Format.Consumption(c, v.UnitSymbol))
                    : AppResources.VehiclesNoConsumption,
                LastEntryText = last is null
                    ? AppResources.VehiclesNoEntries
                    : AppResources.VehiclesLastEntry.Fmt(Format.Date(last.Date)),
                PendingText = totals.PendingPriceCount switch
                {
                    0 => string.Empty,
                    1 => AppResources.PendingPriceOne,
                    var n => AppResources.PendingPriceMany.Fmt(n),
                },
            };
        }).ToList();

        Vehicles.Clear();
        foreach (var card in cards)
        {
            Vehicles.Add(card);
        }

        IsEmpty = Vehicles.Count == 0;
        UpdateSyncStatus();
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
    private Task AddVehicleAsync() => Shell.Current.GoToAsync(nameof(VehicleEditPage));

    [RelayCommand]
    private Task OpenVehicleAsync(VehicleCard card) =>
        Shell.Current.GoToAsync($"{nameof(EntriesPage)}?vehicleId={card.Vehicle.Id}");

    [RelayCommand]
    private Task AddEntryAsync(VehicleCard card) =>
        Shell.Current.GoToAsync($"{nameof(EntryEditPage)}?vehicleId={card.Vehicle.Id}");

    private void UpdateSyncStatus()
    {
        var profile = _profiles.ActiveProfile;
        if (profile is null)
        {
            SyncStatus = string.Empty;
            return;
        }

        EmptyHint = profile.IsLocal
            ? AppResources.VehiclesEmptyHintLocal
            : AppResources.VehiclesEmptyHintSync;

        if (profile.IsLocal)
        {
            // Beim vorgeschlagenen Namen wäre "Dieses Gerät · nur auf diesem Gerät" doppelt gemoppelt
            SyncStatus = profile.HasDefaultName
                ? AppResources.SyncLocalOnly
                : AppResources.VehiclesStatusLocal.Fmt(profile.Title);
            return;
        }

        var state = profile.LastSyncSucceeded == false ? $"⚠ {profile.LastSyncMessage}" : "✓";
        SyncStatus = AppResources.VehiclesStatusSync.Fmt(profile.Title, Format.Relative(profile.LastSyncAt), state);
    }

    private void OnDataChanged(object? sender, EventArgs e) =>
        MainThread.BeginInvokeOnMainThread(async () => await LoadAsync());

    private void OnSyncCompleted(object? sender, SyncResult e) =>
        MainThread.BeginInvokeOnMainThread(UpdateSyncStatus);
}
