using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Manager.App.Services;
using Manager.Core;

namespace Manager.App.ViewModels;

public sealed partial class GameInstallOptionViewModel : ObservableObject
{
    public GameInstallOptionViewModel(GameInstall install)
    {
        Install = install;
    }

    public GameInstall Install { get; }

    public string Path => Install.Path;

    public string StoreText => Install.Store switch
    {
        GameStore.Steam => "Steam",
        GameStore.Gog => "GOG",
        _ => "Other",
    };

    public string DetailText => $"{StoreText}  |  {VersionText}";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DetailText))]
    private string _versionText = "reading version...";

    [ObservableProperty]
    private bool _isCurrent;

    public Func<GameInstallOptionViewModel, Task>? UseRequested { get; set; }

    [RelayCommand]
    private Task Use() => UseRequested?.Invoke(this) ?? Task.CompletedTask;
}

public sealed partial class GameSelectionViewModel : ObservableObject
{
    private readonly IGameLocator _gameLocator;
    private readonly IGameVersionProvider _versionProvider;
    private readonly IDialogService _dialogs;
    private readonly NotificationService _notifications;

    public GameSelectionViewModel(
        IGameLocator gameLocator,
        IGameVersionProvider versionProvider,
        IDialogService dialogs,
        NotificationService notifications)
    {
        _gameLocator = gameLocator;
        _versionProvider = versionProvider;
        _dialogs = dialogs;
        _notifications = notifications;
    }

    public Func<GameInstall, Task>? InstallChosen { get; set; }

    public ObservableCollection<GameInstallOptionViewModel> Installs { get; } = new();

    public Task VersionsTask { get; private set; } = Task.CompletedTask;

    public string? CurrentPath { get; private set; }

    public bool HasInstalls => Installs.Count > 0;

    public bool ShowEmptyHint => !HasInstalls && !IsScanning;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowEmptyHint))]
    private bool _isScanning;

    public async Task<IReadOnlyList<GameInstall>> ScanAsync(CancellationToken cancellationToken = default)
    {
        IsScanning = true;
        try
        {
            IReadOnlyList<GameInstall> found = await _gameLocator.FindAsync(cancellationToken);
            var merged = new List<GameInstall>(found);
            if (!string.IsNullOrWhiteSpace(CurrentPath) && !merged.Any(i => SamePath(i.Path, CurrentPath)))
            {
                GameInstall? current = await Task.Run(() => _gameLocator.ValidateManualInstall(CurrentPath), cancellationToken);
                if (current != null)
                {
                    merged.Add(current);
                }
            }

            Installs.Clear();
            foreach (GameInstall install in merged)
            {
                Installs.Add(CreateOption(install));
            }

            RefreshCurrent();
            OnPropertyChanged(nameof(HasInstalls));
            OnPropertyChanged(nameof(ShowEmptyHint));
            VersionsTask = LoadVersionsAsync([.. Installs]);
            return found;
        }
        finally
        {
            IsScanning = false;
        }
    }

    public void SetCurrent(string? path)
    {
        CurrentPath = path;
        RefreshCurrent();
    }

    [RelayCommand]
    private async Task RescanAsync()
    {
        IReadOnlyList<GameInstall> found = await ScanAsync();
        if (found.Count == 0)
        {
            _notifications.ShowInfo("No Constance install was detected. Use \"Choose folder...\" to pick it manually.");
        }
        else if (CurrentPath == null && found.Count == 1)
        {
            await ChooseAsync(found[0]);
        }
    }

    [RelayCommand]
    private async Task ChooseFolderAsync()
    {
        string? path = await _dialogs.PickFolderAsync();
        if (path == null)
        {
            return;
        }

        GameInstall? install = await Task.Run(() => _gameLocator.ValidateManualInstall(path));
        if (install == null)
        {
            _notifications.ShowError(
                $"That folder is not a Constance install: {GameLocator.GameExeName} and {GameLocator.GameDataFolderName} are required.");
            return;
        }

        if (!Installs.Any(o => SamePath(o.Path, install.Path)))
        {
            GameInstallOptionViewModel option = CreateOption(install);
            Installs.Add(option);
            OnPropertyChanged(nameof(HasInstalls));
            OnPropertyChanged(nameof(ShowEmptyHint));
            VersionsTask = LoadVersionsAsync([option]);
        }

        await ChooseAsync(install);
    }

    private async Task ChooseAsync(GameInstall install)
    {
        if (InstallChosen != null)
        {
            await InstallChosen(install);
        }
    }

    private GameInstallOptionViewModel CreateOption(GameInstall install) =>
        new(install) { UseRequested = option => ChooseAsync(option.Install) };

    private void RefreshCurrent()
    {
        foreach (GameInstallOptionViewModel option in Installs)
        {
            option.IsCurrent = CurrentPath != null && SamePath(option.Path, CurrentPath);
        }
    }

    private async Task LoadVersionsAsync(IReadOnlyList<GameInstallOptionViewModel> options) =>
        await Task.WhenAll(options.Select(LoadVersionAsync));

    private async Task LoadVersionAsync(GameInstallOptionViewModel option)
    {
        string text;
        try
        {
            GameVersionInfo version = await _versionProvider.GetVersionAsync(option.Install);
            text = version.IsKnown
                ? "version " + (version.RawGameVersion ?? version.GameVersion)
                : "version unknown";
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            text = "version unknown";
        }

        option.VersionText = text;
    }

    internal static bool SamePath(string? left, string? right)
    {
        if (left == null || right == null)
        {
            return false;
        }

        StringComparison comparison = OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;
        return string.Equals(Normalize(left), Normalize(right), comparison);
    }

    private static string Normalize(string path) =>
        Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
}
