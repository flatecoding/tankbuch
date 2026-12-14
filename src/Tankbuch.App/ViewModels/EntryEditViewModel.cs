using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Tankbuch.App.Services;
using Tankbuch.Core;
using Tankbuch.Core.Models;
using Tankbuch.Core.Statistics;
using Tankbuch.App.Resources.Strings;
using Tankbuch.Core.Resources;

namespace Tankbuch.App.ViewModels;

/// <summary>
/// Neuer oder bestehender Eintrag – gleiche Regeln für Tanken und Laden:
/// <list type="bullet">
///   <item>Der Gesamtpreis wird aus Menge × Preis vorgeschlagen, solange er nicht von Hand überschrieben wurde.</item>
///   <item>Ein überschriebener Gesamtpreis bleibt stehen und ändert den Preis pro Einheit nicht
///         (Ladeabrechnung 41,537 kWh × 0,40 € = 16,61 €, bezahlt 16,53 €). Feld leeren = wieder Vorschlag.</item>
///   <item>Gespeichert wird immer der Gesamtpreis. Ist nur er bekannt, wird der Preis pro Einheit daraus abgeleitet.</item>
/// </list>
/// "Abrechnung offen" ist ein eigener Schalter (beim E-Auto für neue Einträge vorbelegt): Dann wird kein
/// Gesamtpreis gespeichert, ein schon bekannter Preis pro Einheit aber schon. Nachtragen = Schalter aus, Betrag rein.
/// "Kostenlos geladen" (nur E-Auto, z. B. bei Familie/Freunden): Preisfelder ausgeblendet, Gesamtpreis 0 €,
/// kWh optional – meist ist dort nur der Kilometerstand bekannt.
/// </summary>
public partial class EntryEditViewModel : ObservableObject, IQueryAttributable
{
    private readonly DatabaseProvider _databases;
    private readonly SyncCoordinator _sync;
    private FuelEntry _entry = new();
    private Vehicle? _vehicle;
    private List<FuelEntry> _others = [];
    private bool _suppressPriceSync;

    /// <summary>true, sobald der Gesamtpreis von Hand eingegeben wurde – dann kein automatischer Vorschlag mehr.</summary>
    private bool _totalIsManual;

    [ObservableProperty]
    private string _title = AppResources.EntryNewTitle;

    [ObservableProperty]
    private DateTime? _date = DateTime.Today; // DatePicker.Date ist ab .NET 10 nullable

    /// <summary>Von Hand tippbares Datum, gleichwertig zum Kalender (praktisch beim Nachtragen alter Belege).</summary>
    [ObservableProperty]
    private string _dateText = Format.ShortDate(DateTime.Today);

    private bool _typingDate;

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

    [ObservableProperty]
    private string _totalDeviationHint = string.Empty;

    /// <summary>
    /// Abrechnung steht noch aus → Gesamtpreis ausgeblendet und als null gespeichert.
    /// Beim E-Auto darf dann auch die Menge fehlen: Die genauen kWh stehen oft erst auf der Abrechnung.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AmountLabel))]
    private bool _isBillingOpen;

    /// <summary>Kostenlos geladen → keine Preise, Gesamtpreis 0 €, Menge optional.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AmountLabel))]
    private bool _isFree;

    /// <summary>Den Schalter "Kostenlos geladen" gibt es nur beim E-Auto.</summary>
    [ObservableProperty]
    private bool _canBeFree;

    public EntryEditViewModel(DatabaseProvider databases, SyncCoordinator sync)
    {
        _databases = databases;
        _sync = sync;
    }

    /// <summary>Beim E-Auto ist die Menge optional, wenn kostenlos geladen oder die Abrechnung noch offen ist.</summary>
    private bool IsAmountOptional => CanBeFree && (IsFree || IsBillingOpen);

    public string AmountLabel => Unit == "kWh"
        ? (IsAmountOptional ? AppResources.EntryAmountChargeOptional : AppResources.EntryAmountCharge)
        : AppResources.EntryAmountFuel;

    public string BillingOpenHint => CanBeFree ? AppResources.EntryBillingOpenHintCharge : AppResources.EntryBillingOpenHint;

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
        CanBeFree = _vehicle.EnergyType.IsElectric();
        OnPropertyChanged(nameof(AmountLabel));
        OnPropertyChanged(nameof(BillingOpenHint));
        OnPropertyChanged(nameof(PriceLabel));

        var existing = entryId is null ? null : await db.GetEntryAsync(entryId);
        if (existing is not null)
        {
            _entry = existing;
            IsExisting = true;
            Title = _vehicle.EnergyType.IsElectric() ? AppResources.EntryEditChargeTitle : AppResources.EntryEditRefuelTitle;
            Date = existing.Date;
            OdometerText = existing.OdometerKm.ToString(Format.Culture);
            AmountText = existing.Amount is { } a ? Format.Input(a, 2) : string.Empty;
            IsFree = existing.IsFree;
            IsFull = existing.IsFull;
            Notes = existing.Notes ?? string.Empty;
            _suppressPriceSync = true;
            PricePerUnitText = existing.PricePerUnit is { } p ? Format.Input(p, 4) : string.Empty;
            TotalPriceText = existing.TotalPrice is { } t ? Format.Input(t, 2) : string.Empty;
            _suppressPriceSync = false;

            // Weicht der gespeicherte Betrag vom Vorschlag ab, wurde er von Hand eingetragen und bleibt stehen.
            _totalIsManual = existing.TotalPrice is { } stored
                && (existing.PricePerUnit is not { } unitPrice
                    || existing.Amount is not { } storedAmount
                    || Math.Abs(stored - FuelEntry.CalculateTotal(storedAmount, unitPrice)) >= 0.005);
            IsBillingOpen = existing.IsPricePending;
        }
        else
        {
            _entry = new FuelEntry { VehicleId = vehicleId };
            // Beim Laden kommt die Abrechnung meist später, beim Tanken ist der Betrag sofort bekannt.
            IsBillingOpen = _vehicle.EnergyType.IsElectric();
            Title = _vehicle.EnergyType.IsElectric() ? AppResources.EntryAddChargeTitle : AppResources.EntryAddRefuelTitle;
        }

        // Für Hinweis und Plausibilitätsprüfung beim Kilometerstand.
        _others = (await db.GetEntriesAsync(vehicleId)).Where(x => x.Id != _entry.Id).ToList();
        UpdateDistanceHint();
        UpdateDeviationHint();
    }

    partial void OnDateChanged(DateTime? value)
    {
        // Im Kalender gewählt → Textfeld nachziehen. Beim Tippen den Text nicht anfassen.
        if (!_typingDate && value is { } date)
        {
            DateText = Format.ShortDate(date);
        }

        UpdateDistanceHint();
    }

    partial void OnDateTextChanged(string value)
    {
        if (!TryReadDate(value, out var date))
        {
            return;
        }

        _typingDate = true;
        try
        {
            Date = date;
        }
        finally
        {
            _typingDate = false;
        }
    }

    /// <summary>Nach dem Tippen einheitlich anzeigen ("1501" → "15.01.2026"). Ungültiges bleibt zum Korrigieren stehen.</summary>
    public void NormalizeDateText()
    {
        if (TryReadDate(DateText, out var date))
        {
            DateText = Format.ShortDate(date);
        }
    }

    /// <summary>
    /// Vor dem Öffnen des Kalenders: Text auf das Datum setzen, das der Kalender zeigt. Sonst bliebe eine
    /// ungültige Eingabe stehen, wenn dort dasselbe Datum bestätigt wird.
    /// </summary>
    public void ResetDateText() => DateText = Format.ShortDate(Date ?? DateTime.Today);

    private static bool TryReadDate(string text, out DateTime date) =>
        DateInput.TryParse(text, Format.Culture, DateTime.Today, out date);

    partial void OnOdometerTextChanged(string value) => UpdateDistanceHint();

    partial void OnAmountTextChanged(string value) => RecalculateTotal();

    partial void OnPricePerUnitTextChanged(string value) => RecalculateTotal();

    partial void OnTotalPriceTextChanged(string value)
    {
        if (!_suppressPriceSync)
        {
            // Von Hand eingetragen → ab jetzt kein Vorschlag mehr. Feld geleert → Vorschlag wieder aktiv.
            _totalIsManual = !string.IsNullOrWhiteSpace(value);
            if (!_totalIsManual)
            {
                RecalculateTotal();
            }
        }

        UpdateDeviationHint();
    }

    partial void OnIsFreeChanged(bool value) => UpdateDeviationHint();

    partial void OnIsBillingOpenChanged(bool value)
    {
        // Schalter aus → Vorschlag einsetzen (falls nicht schon von Hand ein Betrag drinsteht).
        if (!value)
        {
            RecalculateTotal();
        }

        UpdateDeviationHint();
    }

    /// <summary>Schlägt den Gesamtpreis aus Menge × Preis vor – nur solange er nicht von Hand eingegeben wurde.</summary>
    private void RecalculateTotal()
    {
        UpdateDeviationHint();
        if (_suppressPriceSync || _totalIsManual)
        {
            return;
        }

        var suggestion = Format.TryParseDecimal(PricePerUnitText, out var price) && Format.TryParseDecimal(AmountText, out var amount)
            ? Format.Input(FuelEntry.CalculateTotal(amount, price), 2)
            : string.Empty;

        _suppressPriceSync = true;
        try
        {
            TotalPriceText = suggestion;
        }
        finally
        {
            _suppressPriceSync = false;
        }

        UpdateDeviationHint();
    }

    /// <summary>Zeigt an, wenn der Gesamtpreis von Menge × Preis abweicht (z. B. Ladeabrechnung, Tankrabatt).</summary>
    private void UpdateDeviationHint()
    {
        TotalDeviationHint = string.Empty;
        if (IsBillingOpen
            || IsFree
            || !Format.TryParseDecimal(AmountText, out var amount)
            || !Format.TryParseDecimal(PricePerUnitText, out var price)
            || !Format.TryParseDecimal(TotalPriceText, out var total))
        {
            return;
        }

        var deviation = Math.Round(total - FuelEntry.CalculateTotal(amount, price), 2);
        if (Math.Abs(deviation) >= 0.01)
        {
            TotalDeviationHint = AppResources.EntryTotalDeviation.Fmt((deviation > 0 ? "+" : "−") + Format.Money(Math.Abs(deviation)));
        }
    }

    /// <summary>Letzter Kilometerstand vor dem gewählten Datum – wichtig beim Nachtragen alter Belege.</summary>
    private int? PreviousOdometer() => FuelStatistics.PreviousOdometer(
        _others, Date ?? DateTime.Today, Format.TryParseKm(OdometerText, out var km) ? km : null);

    private void UpdateDistanceHint()
    {
        if (PreviousOdometer() is not { } prev)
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

        // Sonst würde stillschweigend das zuletzt gültige Datum gespeichert.
        if (!TryReadDate(DateText, out _))
        {
            await Dialogs.InfoAsync(AppResources.EntryDate, AppResources.EntryDateInvalid);
            return;
        }

        if (!Format.TryParseKm(OdometerText, out var odometer) || odometer <= 0)
        {
            await Dialogs.InfoAsync(AppResources.EntryOdometerTitle, AppResources.EntryOdometerInvalid);
            return;
        }

        // E-Auto kostenlos geladen oder Abrechnung offen: Menge darf fehlen. Wenn angegeben, muss sie gültig sein.
        var isFree = CanBeFree && IsFree;
        double? amount = null;
        if (!IsAmountOptional || !string.IsNullOrWhiteSpace(AmountText))
        {
            if (!Format.TryParseDecimal(AmountText, out var a) || a <= 0)
            {
                await Dialogs.InfoAsync(AppResources.EntryAmountTitle, AppResources.EntryAmountInvalid.Fmt(Unit));
                return;
            }

            amount = a;
        }

        double? price = null;
        if (!isFree && !string.IsNullOrWhiteSpace(PricePerUnitText))
        {
            if (!Format.TryParseDecimal(PricePerUnitText, out var p) || p < 0)
            {
                await Dialogs.InfoAsync(AppResources.EntryPriceTitle, AppResources.EntryPriceInvalid);
                return;
            }

            price = p;
        }

        double? total = null;
        if (!isFree && !IsBillingOpen && !string.IsNullOrWhiteSpace(TotalPriceText))
        {
            if (!Format.TryParseDecimal(TotalPriceText, out var t) || t < 0)
            {
                await Dialogs.InfoAsync(AppResources.EntryPriceTitle, AppResources.EntryPriceInvalid);
                return;
            }

            total = Math.Round(t, 2);
        }

        if (isFree)
        {
            total = 0;
        }
        else if (!IsBillingOpen)
        {
            // Gesamtpreis wird immer gespeichert: fehlt er, aus Menge × Preis; fehlt der Preis, aus dem Gesamtpreis.
            // Hier ist die Menge immer bekannt (fehlen darf sie nur bei kostenlos oder offener Abrechnung).
            var knownAmount = amount!.Value;
            total ??= price is { } unitPrice ? FuelEntry.CalculateTotal(knownAmount, unitPrice) : null;
            price ??= total is { } paid ? Math.Round(paid / knownAmount, 4) : null;

            if (total is null)
            {
                await Dialogs.InfoAsync(AppResources.EntryPriceTitle, AppResources.EntryTotalMissing);
                return;
            }
        }

        if (PreviousOdometer() is { } prev && odometer < prev)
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
        _entry.TotalPrice = total;
        _entry.IsFree = isFree;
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
