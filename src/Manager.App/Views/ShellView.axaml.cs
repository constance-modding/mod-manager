using Avalonia.Controls;
using Avalonia.Interactivity;
using Manager.App.ViewModels;

namespace Manager.App.Views;

public partial class ShellView : UserControl
{
    public ShellView()
    {
        InitializeComponent();
    }

    private void OnDismissNotificationClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: NotificationItemViewModel item })
        {
            item.DismissRequested?.Invoke(item);
        }
    }
}