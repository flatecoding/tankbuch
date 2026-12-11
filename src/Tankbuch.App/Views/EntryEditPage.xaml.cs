using Tankbuch.App.ViewModels;

namespace Tankbuch.App.Views;

public partial class EntryEditPage : ContentPage
{
    public EntryEditPage(EntryEditViewModel vm)
    {
        InitializeComponent();
        BindingContext = vm;
    }
}
