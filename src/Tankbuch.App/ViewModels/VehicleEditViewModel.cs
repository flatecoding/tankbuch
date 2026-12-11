using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Tankbuch.App.Services;
using Tankbuch.Core.Models;
using Tankbuch.App.Resources.Strings;
using Tankbuch.Core.Resources;

namespace Tankbuch.App.ViewModels;

public sealed record EnergyTypeOption(EnergyType Value, string Display)
{
    // Der Picker zeigt ToString() an.
    public override string ToString() => Display;
}

public partial class VehicleEditViewModel : ObservableObject, IQueryAttributable
{
    private readonly DatabaseProvider _databases;
    private readonly SyncCoordinator _sync;
    private Vehicle _vehicle = new();

    [ObservableProperty]
    private string _title = AppResources.VehicleNewTitle;

    [ObservableProperty]
    private string _name = string.Empty;

    [ObservableProperty]
    private string _licensePlate = string.Empty;

    [ObservableProperty]
    private EnergyTypeOption _selectedEnergyType;

    [ObservableProperty]
    private string _notes = string.Empty;

    [ObservableProperty]
    private bool _isExisting;

    public VehicleEditViewModel(DatabaseProvider databases, SyncCoordinator sync)
    {
        _databases = databases;
        _sync = sync;
        _selectedEnergyType = EnergyTypes[0];
    }

    public IReadOnlyList<EnergyTypeOption> EnergyTypes { get; } =
        Enum.GetValues<EnergyType>().Select(t => new EnergyTypeOption(t, t.DisplayName())).ToList();

    public async void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        if (!query.TryGetValue("id", out var idObj) || idObj is not string id)
        {
            return;
        }

        var db = await _databases.GetActiveAsync();
        var vehicle = await db.GetVehicleAsync(id);
        if (vehicle is null)
        {
            return;
        }

        _vehicle = vehicle;
        IsExisting = true;
        Title = AppResources.VehicleEditTitle;
        Name = vehicle.Name;
        LicensePlate = vehicle.LicensePlate ?? string.Empty;
        SelectedEnergyType = EnergyTypes.First(o => o.Value == vehicle.EnergyType);
        Notes = vehicle.Notes ?? string.Empty;
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        if (string.IsNullOrWhiteSpace(Name))
        {
            await Dialogs.InfoAsync(AppResources.VehicleMissingTitle, AppResources.VehicleMissingName);
            return;
        }

        var db = await _databases.GetActiveAsync();
        if (!IsExisting)
        {
            var count = (await db.GetVehiclesAsync()).Count;
            _vehicle.SortOrder = count;
        }

        _vehicle.Name = Name.Trim();
        _vehicle.LicensePlate = string.IsNullOrWhiteSpace(LicensePlate) ? null : LicensePlate.Trim().ToUpperInvariant();
        _vehicle.EnergyType = SelectedEnergyType.Value;
        _vehicle.Notes = string.IsNullOrWhiteSpace(Notes) ? null : Notes.Trim();

        await db.SaveVehicleAsync(_vehicle);
        _sync.ScheduleAfterChange();
        await Shell.Current.GoToAsync("..");
    }

    [RelayCommand]
    private async Task DeleteAsync()
    {
        if (!IsExisting)
        {
            return;
        }

        var confirmed = await Dialogs.ConfirmAsync(
            AppResources.VehicleDeleteTitle,
            AppResources.VehicleDeleteMessage.Fmt(_vehicle.Name),
            AppResources.Delete);
        if (!confirmed)
        {
            return;
        }

        var db = await _databases.GetActiveAsync();
        await db.DeleteVehicleAsync(_vehicle.Id);
        _sync.ScheduleAfterChange();
        // Zurück zur Fahrzeugliste (auch wenn wir aus der Eintragsliste kamen).
        await Shell.Current.GoToAsync(AppShell.VehiclesRoute);
    }
}
