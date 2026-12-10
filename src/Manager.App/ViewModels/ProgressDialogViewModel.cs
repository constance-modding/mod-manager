using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Manager.Core;

namespace Manager.App.ViewModels;

public sealed partial class ProgressDialogViewModel : ObservableObject
{
    public ProgressDialogViewModel(string title)
    {
        Title = title;
        Progress = new Progress<ModOperationProgress>(progress =>
        {
            Message = $"{progress.ModId}: {progress.Message}";
            if (progress.Fraction is double fraction)
            {
                Value = Math.Clamp(fraction, 0, 1) * 100;
            }
        });
    }

    public string Title { get; }

    [ObservableProperty]
    private string _message = "Working...";

    [ObservableProperty]
    private bool _isRunning = true;

    [ObservableProperty]
    private double _value = -1;

    public bool HasFraction => Value >= 0;

    partial void OnValueChanged(double value) => OnPropertyChanged(nameof(HasFraction));

    public IProgress<ModOperationProgress> Progress { get; }

    public event EventHandler? CancelRequested;

    [RelayCommand]
    private void Cancel()
    {
        CancelRequested?.Invoke(this, EventArgs.Empty);
    }
}