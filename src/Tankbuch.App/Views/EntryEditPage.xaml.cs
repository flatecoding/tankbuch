using Tankbuch.App.ViewModels;

namespace Tankbuch.App.Views;

public partial class EntryEditPage : ContentPage
{
    public EntryEditPage(EntryEditViewModel vm)
    {
        InitializeComponent();
        BindingContext = vm;
    }

    // Beim Antippen alles markieren, damit man das vorbelegte Datum direkt überschreiben kann.
    private void OnDateFocused(object? sender, FocusEventArgs e)
    {
        if (sender is Entry entry)
        {
            // Erst nach dem Tippen setzen, sonst verschiebt Android den Cursor danach wieder.
            Dispatcher.Dispatch(() =>
            {
                entry.CursorPosition = 0;
                entry.SelectionLength = entry.Text?.Length ?? 0;
            });
        }
    }

    private void OnCalendarClicked(object? sender, EventArgs e)
    {
        (BindingContext as EntryEditViewModel)?.ResetDateText();
        CalendarPicker.IsOpen = true;
    }

    private void OnDateUnfocused(object? sender, FocusEventArgs e) =>
        (BindingContext as EntryEditViewModel)?.NormalizeDateText();
}
