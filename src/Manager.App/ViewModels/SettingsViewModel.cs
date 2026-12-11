using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Manager.App.Boot;
using Manager.App.Services;
using Manager.Core;

namespace Manager.App.ViewModels;

public sealed partial class SettingsViewModel : ObservableObject
{
    private readonly ISettingsStore _settingsStore;
    private readonly IUiSettingsStore _uiSettingsStore;
    private readonly IGameLocator _gameLocator;
    private readonly IAppPaths _paths;
    private readonly IDialogService _dialogs;
    private readonly NotificationService _notifications;

    public SettingsViewModel(
        ISettingsStore settingsStore,
        IUiSettingsStore uiSettingsStore,
        IGameLocator gameLocator,
        IAppPaths paths,
        IDialogService dialogs,
        NotificationService notifications,
        GameSelectionViewModel gameSelection)
    {
        GameSelection = gameSelection;
        _settingsStore = settingsStore;
        _uiSettingsStore = uiSettingsStore;
        _gameLocator = gameLocator;
        _paths = paths;
        _dialogs = dialogs;
        _notifications = notifications;
    }

    public event Func<AppSettings, Task>? Saved;

    public GameSelectionViewModel GameSelection { get; }

    public Func<bool>? IsOperationBusy { get; set; }

    [ObservableProperty]
    private string? _gamePath;

    [ObservableProperty]
    private string _databaseUrl = ModIndexClient.DefaultDatabaseUrl;

    [ObservableProperty]
    private string? _metaUrl = ModMetaClient.DefaultMetaUrl;

    [ObservableProperty]
    private ThemeMode _themeMode = ThemeMode.Game;

    [ObservableProperty]
    private bool _isSaving;

    public const string RepositoryUrl = "https://github.com/constance-modding/mod-manager";

    public const string OrganizationUrl = "https://github.com/constance-modding";

    public const string IssuesUrl = "https://github.com/constance-modding/mod-manager/issues";

    public const string LicenseUrl = "https://github.com/constance-modding/mod-manager/blob/main/LICENSE";

    public string AppName => "Constance Mod Manager";

    public string VersionNumber => GetVersion();

    public string DataDirectoryText => _paths.DataDirectory;

    public string LogFilePath => Path.Combine(_paths.DataDirectory, "logs", "app.log");

    public string VersionText => $"Constance Mod Manager {GetVersion()}";

    public IReadOnlyList<ThemeMode> ThemeModeOptions { get; } = [ThemeMode.Game, ThemeMode.Fallback];

    public void Initialize(AppSettings settings, UiSettings uiSettings)
    {
        GamePath = settings.GamePath;
        DatabaseUrl = settings.DatabaseUrl;
        MetaUrl = settings.MetaUrl;
        ThemeMode = uiSettings.ThemeMode;
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        if (IsSaving)
        {
            return;
        }

        string? gamePath = string.IsNullOrWhiteSpace(GamePath) ? null : GamePath.Trim();
        if (gamePath != null && await Task.Run(() => _gameLocator.ValidateManualInstall(gamePath)) == null)
        {
            _notifications.ShowError("The game folder does not look like a Constance install (CONSTANCE.exe not found).");
            return;
        }

        string databaseUrl = string.IsNullOrWhiteSpace(DatabaseUrl)
            ? ModIndexClient.DefaultDatabaseUrl
            : DatabaseUrl.Trim();

        string metaUrl = ModMetaClient.NormalizeUrl(MetaUrl ?? string.Empty);

        IsSaving = true;
        try
        {
            AppSettings current = await Task.Run(() => _settingsStore.Load());
            bool wasLocal = IsLocalDatabase(current.DatabaseUrl);
            bool isLocal = IsLocalDatabase(databaseUrl);

            var updated = current with { GamePath = gamePath, DatabaseUrl = databaseUrl, MetaUrl = metaUrl };
            await _settingsStore.SaveAsync(updated);
            await _uiSettingsStore.SaveAsync(new UiSettings { ThemeMode = ThemeMode });
            GamePath = gamePath;
            DatabaseUrl = databaseUrl;
            MetaUrl = metaUrl;

            _notifications.ShowSuccess("Settings saved.");
            if (wasLocal != isLocal)
            {
                _notifications.ShowInfo("Restart the manager for the database source change to take full effect.");
            }

            if (Saved != null)
            {
                await Saved(updated);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _notifications.ShowError("Could not save settings: " + ex.Message);
        }
        finally
        {
            IsSaving = false;
        }
    }

    [RelayCommand]
    private void OpenUrl(string? url)
    {
        if (!string.IsNullOrEmpty(url))
        {
            _dialogs.OpenUrl(url);
        }
    }

    [RelayCommand]
    private void OpenDataFolder() => _dialogs.OpenFolder(_paths.DataDirectory);

    [RelayCommand]
    private void OpenLogFolder() => _dialogs.OpenFolder(Path.GetDirectoryName(LogFilePath)!);

    [RelayCommand]
    private Task BrowseGamePathAsync() => GameSelection.ChooseFolderCommand.ExecuteAsync(null);

    [RelayCommand]
    private async Task ClearCachesAsync()
    {
        if (IsOperationBusy?.Invoke() == true)
        {
            _notifications.ShowInfo("Wait for the running operation to finish before clearing caches.");
            return;
        }

        string[] directories =
        [
            _paths.DatabaseCacheDirectory,
            _paths.ZipsCacheDirectory,
            _paths.ThemeCacheDirectory,
            Path.Combine(_paths.DataDirectory, "icons"),
        ];

        int cleared = 0;
        await Task.Run(() =>
        {
            foreach (string directory in directories)
            {
                try
                {
                    if (Directory.Exists(directory))
                    {
                        Directory.Delete(directory, recursive: true);
                        Interlocked.Increment(ref cleared);
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    _notifications.ShowWarning($"Could not clear {directory}: {ex.Message}");
                }
            }
        });

        _notifications.ShowSuccess(cleared > 0
            ? $"Caches cleared ({cleared} folders removed). They will be rebuilt on next use."
            : "No caches to clear.");
    }

    private static bool IsLocalDatabase(string url) =>
        !Uri.TryCreate(url, UriKind.Absolute, out Uri? uri) || uri.IsFile;

    private static string GetVersion()
    {
        Version? version = typeof(SettingsViewModel).Assembly.GetName().Version;
        return version == null ? "dev" : version.ToString(3);
    }
}