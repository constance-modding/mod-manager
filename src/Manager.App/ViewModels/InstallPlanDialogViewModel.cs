using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Manager.Core;
using ModDb.Models;

namespace Manager.App.ViewModels;

public sealed partial class InstallPlanDialogViewModel : ObservableObject
{
    private readonly IInstallService _installService;
    private readonly ModDatabase _database;
    private readonly string _gameDirectory;
    private readonly string _targetModName;
    private CancellationTokenSource? _cancellationTokenSource;

    public InstallPlanDialogViewModel(
        ResolutionPlan plan,
        ModDatabase database,
        string gameDirectory,
        string targetModName,
        IInstallService installService)
    {
        _installService = installService;
        _database = database;
        _gameDirectory = gameDirectory;
        _targetModName = targetModName;
        Plan = plan;
        Operations = [.. plan.Operations.Select(op => new PlanOperationItemViewModel(op, database))];
        Warnings = plan.Warnings;
        Error = plan.Error;
        CanConfirm = plan.Success;
    }

    public ResolutionPlan Plan { get; }

    public IReadOnlyList<PlanOperationItemViewModel> Operations { get; }

    public IReadOnlyList<string> Warnings { get; }

    public string? Error { get; }

    public bool CanConfirm { get; }

    public bool HasError => Error != null;

    public bool HasResult => ResultText != null;

    partial void OnResultTextChanged(string? value) => OnPropertyChanged(nameof(HasResult));

    public string TargetModName => _targetModName;

    public string Title => IsSucceeded
        ? "Installation complete"
        : Error == null ? "Install plan" : "Install plan - problems found";

    public bool IsSucceeded => State == InstallPlanState.Succeeded;

    public bool IsFailed => State == InstallPlanState.Failed;

    public bool IsFinished => IsSucceeded || IsFailed;

    public bool CanInstall => CanConfirm && !IsInstalling && !IsFinished;

    public double PlanOpacity => IsSucceeded ? 0.55 : 1;

    public string SummaryText => $"Changes for \"{_targetModName}\" in the game folder:";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanInstall))]
    private bool _isInstalling;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSucceeded))]
    [NotifyPropertyChangedFor(nameof(IsFailed))]
    [NotifyPropertyChangedFor(nameof(IsFinished))]
    [NotifyPropertyChangedFor(nameof(CanInstall))]
    [NotifyPropertyChangedFor(nameof(PlanOpacity))]
    [NotifyPropertyChangedFor(nameof(Title))]
    private InstallPlanState _state = InstallPlanState.Review;

    [ObservableProperty]
    private string _progressText = string.Empty;

    [ObservableProperty]
    private string? _resultText;

    [ObservableProperty]
    private double _value = -1;

    public bool HasFraction => Value >= 0;

    partial void OnValueChanged(double value) => OnPropertyChanged(nameof(HasFraction));

    public TaskCompletionSource<bool> Completion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public event EventHandler? CloseRequested;

    [RelayCommand]
    private async Task ConfirmAsync()
    {
        if (IsInstalling || !CanConfirm || IsSucceeded)
        {
            return;
        }

        State = InstallPlanState.Review;
        IsInstalling = true;
        ResultText = null;
        ProgressText = string.Empty;
        Value = -1;
        _cancellationTokenSource = new CancellationTokenSource();
        var progress = new Progress<ModOperationProgress>(p =>
        {
            ProgressText = $"{p.ModId}: {p.Message}";
            if (p.Fraction is double fraction)
            {
                Value = Math.Clamp(fraction, 0, 1) * 100;
            }
        });

        try
        {
            ModOperationResult result =
                await _installService.InstallPlanAsync(Plan, _database, _gameDirectory, progress, _cancellationTokenSource.Token);
            if (result.Success)
            {
                ResultText = result.Warnings.Count > 0
                    ? "Installation completed with warnings."
                    : "Installation completed.";
                State = InstallPlanState.Succeeded;
            }
            else
            {
                ResultText = result.Error ?? "Installation failed.";
                State = InstallPlanState.Failed;
            }
        }
        catch (OperationCanceledException)
        {
            ResultText = "Installation cancelled.";
            Completion.TrySetResult(false);
            CloseRequested?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception ex)
        {
            ResultText = "Installation failed: " + ex.Message;
            State = InstallPlanState.Failed;
        }
        finally
        {
            IsInstalling = false;
            _cancellationTokenSource?.Dispose();
            _cancellationTokenSource = null;
        }
    }

    [RelayCommand]
    private void Close()
    {
        Completion.TrySetResult(IsSucceeded);
        CloseRequested?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand]
    private void Cancel()
    {
        if (IsInstalling)
        {
            _cancellationTokenSource?.Cancel();
            return;
        }

        Completion.TrySetResult(false);
        CloseRequested?.Invoke(this, EventArgs.Empty);
    }
}

public enum InstallPlanState
{
    Review,
    Succeeded,
    Failed,
}

public sealed class PlanOperationItemViewModel
{
    public PlanOperationItemViewModel(PlannedMod operation, ModDatabase database)
    {
        ModId = operation.ModId;
        ActionText = operation.Action switch
        {
            PlannedModAction.Upgrade => "Upgrade",
            PlannedModAction.Enable => "Enable",
            _ => "Install",
        };
        Version = operation.Version;
        DatabaseMod? mod = database.Mods.FirstOrDefault(
            m => string.Equals(m.Id, operation.ModId, StringComparison.Ordinal));
        Name = mod?.Name ?? operation.ModId;
        DatabaseModVersion? versionEntry = mod?.Versions.FirstOrDefault(
            v => string.Equals(v.Version, operation.Version, StringComparison.Ordinal));
        SizeText = operation.Action == PlannedModAction.Enable || versionEntry == null
            ? string.Empty
            : FormatSize(versionEntry.Size);
    }

    public string ModId { get; }

    public string Name { get; }

    public string ActionText { get; }

    public string Version { get; }

    public string SizeText { get; }

    private static string FormatSize(long bytes)
    {
        if (bytes <= 0)
        {
            return string.Empty;
        }

        string[] units = ["B", "KB", "MB", "GB"];
        double size = bytes;
        int unit = 0;
        while (size >= 1024 && unit < units.Length - 1)
        {
            size /= 1024;
            unit++;
        }

        return $"{size:0.#} {units[unit]}";
    }
}