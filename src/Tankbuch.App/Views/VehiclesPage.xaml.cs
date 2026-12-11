using Tankbuch.App.ViewModels;

namespace Tankbuch.App.Views;

public partial class VehiclesPage : ContentPage
{
    private readonly VehiclesViewModel _vm;

    public VehiclesPage(VehiclesViewModel vm)
    {
        InitializeComponent();
        BindingContext = _vm = vm;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        _vm.Subscribe();
        await _vm.LoadAsync();
    }

    private void OnVehicleTapped(object? sender, TappedEventArgs e)
    {
        if ((sender as BindableObject)?.BindingContext is VehicleCard card)
        {
            _vm.OpenVehicleCommand.Execute(card);
        }
    }

    private void OnAddEntryClicked(object? sender, EventArgs e)
    {
        if ((sender as BindableObject)?.BindingContext is VehicleCard card)
        {
            _vm.AddEntryCommand.Execute(card);
        }
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        _vm.Unsubscribe();
    }
}
