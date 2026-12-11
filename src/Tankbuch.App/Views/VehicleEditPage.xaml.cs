using Tankbuch.App.ViewModels;

namespace Tankbuch.App.Views;

public partial class VehicleEditPage : ContentPage
{
    public VehicleEditPage(VehicleEditViewModel vm)
    {
        InitializeComponent();
        BindingContext = vm;
    }
}
