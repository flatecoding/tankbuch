using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Tankbuch.App.Services;
using Tankbuch.Core.Models;
using Tankbuch.App.Resources.Strings;
using Tankbuch.Core.Resources;

namespace Tankbuch.App.ViewModels;

/// <summary>
/// Neuer oder bestehender Eintrag. Preis pro Einheit und Gesamtpreis rechnen sich gegenseitig aus –
/// praktisch, wenn die Ladeabrechnung nur den Gesamtbetrag nennt. Ohne Preis wird der Eintrag als
/// "Abrechnung offen" gespeichert und kann später ergänzt werden.
/// </summary>
public partial class EntryEditViewModel : ObservableObject, IQueryAttributable
{
    private readonly DatabaseProvider _databases;
    private readonly SyncCoordinator _sync;
    private FuelEntry _entry = new();
    private Vehicle? _vehicle;
    private int? _previousOdometer;
    private bool _suppressPriceSync;

    [ObservableProperty]
    private string _title = AppResources.EntryNewTitle;

    [ObservableProperty]
    private DateTime? _date = DateTime.Today; // DatePicker.Date ist ab .NET 10 nullable

    [ObservableProperty]
    private string _odometerText = string.Empty;

    [ObservableProperty]
    private string _amountText = string.Empty;

    [ObservableProperty]
    private string _pricePerUnitText = string.Empty;

    [ObservableProperty]
    private string _totalPriceText = string.Empty;

    [ObservableProperty]
    private bool _isFull = true;

    [ObservableProperty]
    private string _notes = string.Empty;

    [ObservableProperty]
    private bool _isExisting;

    [ObservableProperty]
    private string _unit = "l";

    [ObservableProperty]
    private string _distanceHint = string.Empty;

    [ObservableProperty]
    private string _fullLabel = AppResources.EntryFullRefuel;

    public EntryEditViewModel(DatabaseProvider databases, SyncCoordinator sync)
    {
        _databases = databases;
        _sync = sync;
    }

    public string AmountLabel => Unit == "kWh" ? AppResources.EntryAmountCharge : AppResources.EntryAmountFuel;

    public string PriceLabel => AppResources.EntryPricePerUnit.Fmt(Unit, Format.CurrencySymbol);

    public string TotalPriceLabel => AppResources.EntryTotalPrice.Fmt(Format.CurrencySymbol);

    public async void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        var vehicleId = query.TryGetValue("vehicleId", out var v) ? v as string : null;
        var entryId = query.TryGetValue("entryId", out var e) ? e as string : null;
        if (vehicleId is null)
        {
            return;
        }

        var db = await _databases.GetActiveAsync();
        _vehicle = await db.GetVehicleAsync(vehicleId);
        if (_vehicle is null)
        {
            return;
        }

        Unit = _vehicle.UnitSymbol;
        FullLabel = _vehicle.EnergyType.IsElectric() ? AppResources.EntryFullCharge : AppResources.EntryFullRefuel;
        OnPropertyChanged(nameof(AmountLabel));
        OnPropertyChanged(nameof(PriceLabel));

        var existing = entryId is null ? null : await db.GetEntryAsync(entryId);
        if (existing is not null)
        {
            _entry = existing;
            IsExisting = true;
            Title = _vehicle.EnergyType.IsElectric() ? AppResources.EntryEditChargeTitle : AppResources.EntryEditRefuelTitle;
            Date = existing.Date;
            OdometerText = existing.OdometerKm.ToString(Format.Culture);
            AmountText = Format.Input(existing.Amount, 2);
            IsFull = existing.IsFull;
            Notes = existing.Notes ?? string.Empty;
            _suppressPriceSync = true;
            PricePerUnitText = existing.PricePerUnit is { } p ? Format.Input(p, 4) : string.Empty;
            TotalPriceText = existing.TotalPrice is { } t ? Format.Input(t, 2) : string.Empty;
            _suppressPriceSync = false;
        }
        else
        {
            _entry = new FuelEntry { VehicleId = vehicleId };
            Title = _vehicle.EnergyType.IsElectric() ? AppResources.EntryAddChargeTitle : AppResources.EntryAddRefuelTitle;
        }

        // Letzten Kilometerstand vor diesem Eintrag ermitteln (für Hinweis und Plausibilitätsprüfung).
        var others = (await db.GetEntriesAsync(vehicleId)).Where(x => x.Id != _entry.Id).ToList();
        var before = existing is null
            ? others
            : others.Where(x => x.OdometerKm < existing.OdometerKm || (x.OdometerKm == existing.OdometerKm && x.Date < existing.Date)).ToList();
        _previousOdometer = before.Count == 0 ? null : before.Max(x => x.OdometerKm);
        UpdateDistanceHint();
    }

    partial void OnOdometerTextChanged(string value) => UpdateDistanceHint();

    partial void OnAmountTextChanged(string value) => RecalculateTotal();

    partial void OnPricePerUnitTextChanged(string value) => RecalculateTotal();

    partial void OnTotalPriceTextChanged(string value)
    {
        if (_suppressPriceSync)
        {
            return;
        }

        // Gesamtpreis eingegeben → Preis pro Einheit ausrechnen
        if (Format.TryParseDecimal(value, out var total) && Format.TryParseDecimal(AmountText, out var amount) && amount > 0)
        {
            SetPriceTexts(Format.Input(Math.Round(total / amount, 4), 4), null);
        }
    }

    private void RecalculateTotal()
    {
        if (_suppressPriceSync)
        {
            return;
        }

        if (Format.TryParseDecimal(PricePerUnitText, out var price) && Format.TryParseDecimal(AmountText, out var amount))
        {
            SetPriceTexts(null, Format.Input(Math.Round(price * amount, 2), 2));
        }
        else if (string.IsNullOrWhiteSpace(PricePerUnitText))
        {
            SetPriceTexts(null, string.Empty);
        }
    }

    private void SetPriceTexts(string? perUnit, string? total)
    {
        _suppressPriceSync = true;
        try
        {
            if (perUnit is not null)
            {
                PricePerUnitText = perUnit;
            }

            if (total is not null)
            {
                TotalPriceText = total;
            }
        }
        finally
        {
            _suppressPriceSync = false;
        }
    }

    private void UpdateDistanceHint()
    {
        if (_previousOdometer is not { } prev)
        {
            DistanceHint = AppResources.EntryFirstForVehicle;
            return;
        }

        if (Format.TryParseKm(OdometerText, out var km))
        {
            var diff = km - prev;
            DistanceHint = diff >= 0
                ? (_vehicle?.EnergyType.IsElectric() == true ? AppResources.EntryDistanceHintCharge : AppResources.EntryDistanceHintRefuel)
                    .Fmt(Format.Km(diff), Format.Km(prev))
                : AppResources.EntryOdometerLower.Fmt(Format.Km(prev));
        }
        else
        {
            DistanceHint = AppResources.EntryPreviousOdometer.Fmt(Format.Km(prev));
        }
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        if (_vehicle is null)
        {
            return;
        }

        if (!Format.TryParseKm(OdometerText, out var odometer) || odometer <= 0)
        {
            await Dialogs.InfoAsync(AppResources.EntryOdometerTitle, AppResources.EntryOdometerInvalid);
            return;
        }

        if (!Format.TryParseDecimal(AmountText, out var amount) || amount <= 0)
        {
            await Dialogs.InfoAsync(AppResources.EntryAmountTitle, AppResources.EntryAmountInvalid.Fmt(Unit));
            return;
        }

        double? price = null;
        if (!string.IsNullOrWhiteSpace(PricePerUnitText))
        {
            if (!Format.TryParseDecimal(PricePerUnitText, out var p) || p < 0)
            {
                await Dialogs.InfoAsync(AppResources.EntryPriceTitle, AppResources.EntryPriceInvalid);
                return;
            }

            price = p;
        }

        if (_previousOdometer is { } prev && odometer < prev)
        {
            var go = await Dialogs.ConfirmAsync(
                AppResources.EntryCheckOdometerTitle,
                AppResources.EntryCheckOdometerMessage.Fmt(Format.Km(prev)),
                AppResources.Save);
            if (!go)
            {
                return;
            }
        }

        _entry.Date = Date ?? DateTime.Today;
        _entry.OdometerKm = odometer;
        _entry.Amount = amount;
        _entry.PricePerUnit = price;
        _entry.IsFull = IsFull;
        _entry.Notes = string.IsNullOrWhiteSpace(Notes) ? null : Notes.Trim();

        var db = await _databases.GetActiveAsync();
        await db.SaveEntryAsync(_entry);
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

        if (!await Dialogs.ConfirmAsync(AppResources.EntryDeleteTitle, AppResources.EntryDeleteMessage, AppResources.Delete))
        {
            return;
        }

        var db = await _databases.GetActiveAsync();
        await db.DeleteEntryAsync(_entry.Id);
        _sync.ScheduleAfterChange();
        await Shell.Current.GoToAsync("..");
    }
}
