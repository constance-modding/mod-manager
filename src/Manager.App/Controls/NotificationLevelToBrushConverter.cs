using System.Globalization;
using Avalonia.Data.Converters;
using Avalonia.Media;
using Manager.App.ViewModels;

namespace Manager.App.Controls;

public class NotificationLevelToBrushConverter : IValueConverter
{
    public static readonly NotificationLevelToBrushConverter Instance = new();

    private static readonly IBrush ErrorBrush = new SolidColorBrush(Color.Parse("#E5484D"));
    private static readonly IBrush SuccessBrush = new SolidColorBrush(Color.Parse("#46A758"));
    private static readonly IBrush WarningBrush = new SolidColorBrush(Color.Parse("#F5A524"));
    private static readonly IBrush InfoBrush = new SolidColorBrush(Color.Parse("#8E8E99"));

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is NotificationLevel level
            ? level switch
            {
                NotificationLevel.Error => ErrorBrush,
                NotificationLevel.Success => SuccessBrush,
                NotificationLevel.Warning => WarningBrush,
                _ => InfoBrush,
            }
            : InfoBrush;

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}