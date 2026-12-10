using System.Collections.ObjectModel;
using Avalonia.Threading;
using Manager.App.ViewModels;

namespace Manager.App.Services;

public sealed class NotificationService
{
    private static readonly TimeSpan DefaultSuccessTtl = TimeSpan.FromSeconds(8);
    private static readonly TimeSpan DefaultWarningTtl = TimeSpan.FromSeconds(15);

    private readonly DispatcherTimer _timer;
    private bool _timerStarted;

    public NotificationService()
    {
        Items = new ObservableCollection<NotificationItemViewModel>();
        _timer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromSeconds(1),
        };
        _timer.Tick += (_, _) => Sweep();
    }

    public ObservableCollection<NotificationItemViewModel> Items { get; }

    public void ShowSuccess(string message) => Show(NotificationLevel.Success, message, DefaultSuccessTtl);

    public void ShowInfo(string message) => Show(NotificationLevel.Info, message, DefaultSuccessTtl);

    public void ShowError(string message) => Show(NotificationLevel.Error, message, null);

    public void ShowWarning(string message) => Show(NotificationLevel.Warning, message, DefaultWarningTtl);

    public void Dismiss(NotificationItemViewModel item) => Items.Remove(item);

    private void Show(NotificationLevel level, string message, TimeSpan? autoDismiss)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            return;
        }

        var item = new NotificationItemViewModel(level, message.Trim(), autoDismiss)
        {
            DismissRequested = Dismiss,
        };
        Items.Add(item);
        StartTimer();
    }

    private void StartTimer()
    {
        if (_timerStarted)
        {
            return;
        }

        _timerStarted = true;
        _timer.Start();
    }

    private void Sweep()
    {
        for (int i = Items.Count - 1; i >= 0; i--)
        {
            if (Items[i].HasExpired)
            {
                Items.RemoveAt(i);
            }
        }
    }
}