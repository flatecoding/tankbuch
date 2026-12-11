using Tankbuch.App.ViewModels;

namespace Tankbuch.App.Views;

public partial class ProfilesPage : ContentPage
{
    private readonly ProfilesViewModel _vm;

    public ProfilesPage(ProfilesViewModel vm)
    {
        InitializeComponent();
        BindingContext = _vm = vm;
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        _vm.Load();
    }

    private void OnProfileTapped(object? sender, TappedEventArgs e)
    {
        if ((sender as BindableObject)?.BindingContext is ProfileItem item)
        {
            _vm.ActivateCommand.Execute(item);
        }
    }

    private void OnRemoveClicked(object? sender, EventArgs e)
    {
        if ((sender as BindableObject)?.BindingContext is ProfileItem item)
        {
            _vm.RemoveCommand.Execute(item);
        }
    }
}
