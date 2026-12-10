using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Manager.Core;

namespace Manager.App.ViewModels;

public sealed partial class InstalledModItemViewModel : ObservableObject
{
    private bool _isReady;
    private string? _updateTargetVersion;
    private bool _hasUpdate;

    public InstalledModItemViewModel(InstalledMod mod)
    {
        Mod = mod;
        _isEnabled = mod.IsEnabled;
    }

    public InstalledMod Mod { get; }

    public string Id => Mod.Id;

    public string DisplayName => Mod.Name ?? Mod.Id;

    public string VersionText => Mod.Version ?? "unknown version";

    public bool IsUnindexed => Mod.IsUnindexed;

    public bool IsFileMod => Mod.IsFile;

    public bool IsRequired { get; init; }

    public DateTime InstalledAt { get; init; }

    public string InstallPath => Mod.InstallPath;

    [ObservableProperty]
    private Bitmap? _icon;

    [ObservableProperty]
    private bool _isEnabled;

    [ObservableProperty]
    private bool _isToggling;

    public bool HasUpdate => _hasUpdate;

    public string UpdateText => _hasUpdate && _updateTargetVersion != null
        ? $"Update available: {_updateTargetVersion}"
        : string.Empty;

    public Func<InstalledModItemViewModel, bool, Task>? EnabledChanged { get; set; }

    public Func<InstalledModItemViewModel, Task>? UninstallRequested { get; set; }

    [RelayCommand]
    private Task Uninstall() => UninstallRequested?.Invoke(this) ?? Task.CompletedTask;

    public void SetUpdate(string targetVersion)
    {
        _updateTargetVersion = targetVersion;
        _hasUpdate = true;
        OnPropertyChanged(nameof(HasUpdate));
        OnPropertyChanged(nameof(UpdateText));
    }

    public void ClearUpdate()
    {
        _updateTargetVersion = null;
        _hasUpdate = false;
        OnPropertyChanged(nameof(HasUpdate));
        OnPropertyChanged(nameof(UpdateText));
    }

    partial void OnIsEnabledChanged(bool value)
    {
        if (_isReady)
        {
            _ = EnabledChanged?.Invoke(this, value) ?? Task.CompletedTask;
        }
    }

    internal void MarkReady() => _isReady = true;

    internal void SetEnabledSilently(bool value)
    {
        _isReady = false;
        IsEnabled = value;
        _isReady = true;
    }
}