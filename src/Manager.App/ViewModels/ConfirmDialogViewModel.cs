using CommunityToolkit.Mvvm.Input;

namespace Manager.App.ViewModels;

public sealed partial class ConfirmDialogViewModel
{
    private readonly TaskCompletionSource<bool> _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public ConfirmDialogViewModel(string title, string message, string confirmText = "OK", string cancelText = "Cancel")
    {
        Title = title;
        Message = message;
        ConfirmText = confirmText;
        CancelText = cancelText;
    }

    public string Title { get; }

    public string Message { get; }

    public string ConfirmText { get; }

    public string CancelText { get; }

    public TaskCompletionSource<bool> Completion => _completion;

    public event EventHandler? CloseRequested;

    [RelayCommand]
    private void Confirm()
    {
        _completion.TrySetResult(true);
        CloseRequested?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand]
    private void Cancel()
    {
        _completion.TrySetResult(false);
        CloseRequested?.Invoke(this, EventArgs.Empty);
    }
}