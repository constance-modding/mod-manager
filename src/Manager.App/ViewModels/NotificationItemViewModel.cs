namespace Manager.App.ViewModels;

public enum NotificationLevel
{
    Info,
    Success,
    Warning,
    Error,
}

public sealed class NotificationItemViewModel
{
    private static int _nextId;

    public NotificationItemViewModel(NotificationLevel level, string message, TimeSpan? autoDismiss)
    {
        Id = Interlocked.Increment(ref _nextId);
        Level = level;
        Message = message;
        CreatedAtUtc = DateTimeOffset.UtcNow;
        AutoDismiss = autoDismiss;
    }

    public int Id { get; }

    public NotificationLevel Level { get; }

    public string Message { get; }

    public DateTimeOffset CreatedAtUtc { get; }

    public TimeSpan? AutoDismiss { get; }

    public bool IsError => Level == NotificationLevel.Error;

    public bool IsSuccess => Level == NotificationLevel.Success;

    public bool IsWarning => Level == NotificationLevel.Warning;

    public bool HasExpired => AutoDismiss is { } ttl && DateTimeOffset.UtcNow - CreatedAtUtc >= ttl;

    public Action<NotificationItemViewModel>? DismissRequested { get; set; }
}