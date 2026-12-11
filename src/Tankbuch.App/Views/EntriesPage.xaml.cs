using Tankbuch.App.ViewModels;

namespace Tankbuch.App.Views;

public partial class EntriesPage : ContentPage
{
    private readonly EntriesViewModel _vm;

    public EntriesPage(EntriesViewModel vm)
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

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        _vm.Unsubscribe();
    }

    private void OnEntryTapped(object? sender, TappedEventArgs e)
    {
        if ((sender as BindableObject)?.BindingContext is EntryRow row)
        {
            _vm.OpenEntryCommand.Execute(row);
        }
    }
}
