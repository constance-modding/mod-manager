using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Manager.App.Boot;
using Manager.App.Services;
using Manager.Core;
using ModDb.Models;

namespace Manager.App.ViewModels;

public enum ShellSection
{
    Browse,
    Installed,
    Settings,
}

public sealed partial class ShellViewModel : ObservableObject
{
    private const string BepInExModId = DependencyResolver.BepInExModId;
    private const string ConstanceKitModId = InstalledViewModel.ConstanceKitModId;

    private readonly ISettingsStore _settingsStore;
    private readonly IUiSettingsStore _uiSettingsStore;
    private readonly IGameLocator _gameLocator;
    private readonly IGameVersionProvider _gameVersionProvider;
    private readonly IBepInExInstaller _bepInExInstaller;
    private readonly IInstalledModScanner _scanner;
    private readonly IInstallService _installService;
    private readonly IGameLauncher _gameLauncher;
    private readonly NotificationService _notifications;
    private readonly IDialogService _dialogs;

    private CancellationTokenSource? _launchCts;
    private bool _coreNeedsRepair;

    public ShellViewModel(
        ISettingsStore settingsStore,
        IUiSettingsStore uiSettingsStore,
        IGameLocator gameLocator,
        IGameVersionProvider gameVersionProvider,
        IBepInExInstaller bepinExInstaller,
        IInstalledModScanner scanner,
        IInstallService installService,
        IGameLauncher gameLauncher,
        NotificationService notifications,
        IDialogService dialogs,
        BrowseViewModel browse,
        InstalledViewModel installed,
        SettingsViewModel settings,
        GameSelectionViewModel gameSelection)
    {
        _settingsStore = settingsStore;
        _uiSettingsStore = uiSettingsStore;
        _gameLocator = gameLocator;
        _gameVersionProvider = gameVersionProvider;
        _bepInExInstaller = bepinExInstaller;
        _scanner = scanner;
        _installService = installService;
        _gameLauncher = gameLauncher;
        _notifications = notifications;
        _dialogs = dialogs;
        Browse = browse;
        Installed = installed;
        Settings = settings;
        GameSelection = gameSelection;
        GameSelection.InstallChosen = OnGameInstallChosenAsync;

        Installed.InstallStateChanged += () => _ = RefreshInstallStateAsync();
        Browse.InstalledChanged += () => _ = RefreshInstallStateAsync();
        Browse.DatabaseReloaded += OnDatabaseReloaded;
        Browse.CoreSetupRequested += InstallCoreAsync;
        Settings.Saved += OnSettingsSaved;
        Settings.IsOperationBusy = () => IsBusy || IsLaunching;
    }

    public event Action? GameChanged;

    public BrowseViewModel Browse { get; }

    public InstalledViewModel Installed { get; }

    public SettingsViewModel Settings { get; }

    public GameSelectionViewModel GameSelection { get; }

    public NotificationService Notifications => _notifications;

    public GameInstall? GameInstall { get; private set; }

    public string? GameDirectory => GameInstall?.Path;

    public string? GameVersion { get; private set; }

    public string? RawGameVersion { get; private set; }

    [ObservableProperty]
    private ShellSection _currentSection = ShellSection.Browse;

    [ObservableProperty]
    private string _gameStatusText = "Looking for Constance...";

    [ObservableProperty]
    private string _gameVersionTip = string.Empty;

    [ObservableProperty]
    private bool _hasLogo;

    [ObservableProperty]
    private bool _isGameReady;

    [ObservableProperty]
    private bool _needsCoreSetup;

    [ObservableProperty]
    private string _setupMessage = "Constance was not found on this machine.";

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private string _busyText = string.Empty;

    [ObservableProperty]
    private bool _isLaunching;

    public bool IsSetupRequired => !IsGameReady;

    public bool IsBrowseSelected => CurrentSection == ShellSection.Browse;

    public bool IsInstalledSelected => CurrentSection == ShellSection.Installed;

    public bool IsSettingsSelected => CurrentSection == ShellSection.Settings;

    public bool IsOperationRunning => IsBusy || IsLaunching;

    public bool CanLaunch => IsGameReady && !IsLaunching;

    public string LaunchButtonText => IsLaunching ? "Running..." : "Launch";

    public string CoreSetupButtonText => _coreNeedsRepair
        ? "Repair BepInEx + ConstanceKit"
        : "Install BepInEx + ConstanceKit";

    partial void OnIsGameReadyChanged(bool value)
    {
        OnPropertyChanged(nameof(IsSetupRequired));
        OnPropertyChanged(nameof(CanLaunch));
    }

    partial void OnIsLaunchingChanged(bool value)
    {
        OnPropertyChanged(nameof(LaunchButtonText));
        OnPropertyChanged(nameof(CanLaunch));
    }

    public async Task InitializeAsync()
    {
        AppSettings settings = await Task.Run(() => _settingsStore.Load());
        UiSettings uiSettings = await Task.Run(() => _uiSettingsStore.Load());
        Settings.Initialize(settings, uiSettings);

        await DetectGameAsync(settings.GamePath);
    }

    public async Task LoadDatabaseAsync(string databaseUrl, string? metaUrl = null)
    {
        await Browse.LoadDatabaseAsync(databaseUrl);
        _ = Browse.LoadMetaAsync(metaUrl);
    }

    [RelayCommand]
    private void NavigateTo(ShellSection section) => CurrentSection = section;

    [RelayCommand]
    private async Task LaunchGameAsync()
    {
        GameInstall? install = GameInstall;
        if (install == null || IsLaunching || IsBusy)
        {
            return;
        }

        IsLaunching = true;
        _launchCts = new CancellationTokenSource();
        try
        {
            GameLaunchResult result = await _gameLauncher.LaunchAsync(install, _launchCts.Token);
            if (!result.Success && !result.CrashDetected)
            {
                _notifications.ShowError(result.Error ?? "The game could not be launched.");
            }
            else if (result.CrashDetected)
            {
                string message = "Constance seems to have crashed shortly after launch.";
                if (!string.IsNullOrWhiteSpace(result.CrashDetails))
                {
                    message += "\n\n" + result.CrashDetails;
                }

                message += "\n\nOpen the log file?";
                bool openLog = await _dialogs.ConfirmAsync("Game crashed", message, "Open log", "Dismiss");
                if (openLog && !_gameLauncher.OpenLog(install.Path))
                {
                    _notifications.ShowInfo("No BepInEx log yet: launch the game once.");
                }
            }

            if (result.Success)
            {
                await RefreshGameVersionAsync();
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _notifications.ShowError("Launch failed: " + ex.Message);
        }
        finally
        {
            IsLaunching = false;
            _launchCts?.Dispose();
            _launchCts = null;
        }
    }

    [RelayCommand]
    private void OpenLog()
    {
        if (GameDirectory != null && !_gameLauncher.OpenLog(GameDirectory))
        {
            _notifications.ShowInfo("No BepInEx log yet: launch the game once.");
        }
    }

    private async Task OnGameInstallChosenAsync(GameInstall install)
    {
        await SaveGamePathAsync(install.Path);
        await DetectGameAsync(install.Path);
        if (GameInstall != null)
        {
            _notifications.ShowSuccess("Game folder set: " + GameInstall.Path);
            await RefreshInstallStateAsync();
        }
    }

    [RelayCommand]
    private async Task InstallCoreAsync()
    {
        GameInstall? install = GameInstall;
        ModDatabase? database = Browse.Database;
        if (install == null || database == null)
        {
            _notifications.ShowError("The mod database is not loaded yet. Check your connection and retry.");
            return;
        }

        if (IsBusy)
        {
            return;
        }

        DatabaseMod? bepEntry = database.Mods.FirstOrDefault(
            m => string.Equals(m.Id, BepInExModId, StringComparison.Ordinal));
        if (bepEntry == null)
        {
            _notifications.ShowError("The mod database has no BepInEx entry, so the setup cannot continue.");
            return;
        }

        bool kitInDatabase = database.Mods.Any(
            m => string.Equals(m.Id, ConstanceKitModId, StringComparison.Ordinal));
        if (!kitInDatabase)
        {
            _notifications.ShowError("The mod database has no ConstanceKit entry, so the setup cannot continue.");
            return;
        }

        IsBusy = true;
        BusyText = "Installing BepInEx and ConstanceKit...";
        string? launchHint = null;
        try
        {
            bool success = await _dialogs.ShowProgressAsync("Installing BepInEx and ConstanceKit",
                async (progress, cancellationToken) =>
                {
                    progress.Report(new ModOperationProgress(BepInExModId, "Checking the BepInEx install..."));
                    BepInExStatus status =
                        await Task.Run(() => _bepInExInstaller.Detect(install.Path), cancellationToken);
                    bool needBep = !status.IsInstalled
                        || !status.HasWinhttpDll
                        || !status.HasDoorstopConfig
                        || !_bepInExInstaller.IsVersionCurrent(status, bepEntry);

                    if (needBep)
                    {
                        BepInExInstallResult bepResult = await _bepInExInstaller.InstallAsync(
                            install,
                            bepEntry,
                            new Progress<string>(message =>
                                progress.Report(new ModOperationProgress(BepInExModId, message))),
                            cancellationToken);
                        if (!bepResult.Success)
                        {
                            _notifications.ShowError(
                                "BepInEx installation failed: " + (bepResult.Error ?? "unknown error."));
                            return false;
                        }

                        launchHint = bepResult.LaunchOptionHint;
                    }

                    IReadOnlyList<InstalledMod> installedMods = await _scanner.ScanAsync(install.Path, cancellationToken);
                    bool kitInstalled = installedMods.Any(
                        m => string.Equals(m.Id, ConstanceKitModId, StringComparison.Ordinal));
                    if (!kitInstalled)
                    {
                        ModOperationResult kitResult = await _installService.InstallModsAsync(
                            [new ModRequest(ConstanceKitModId)], install, database, progress, cancellationToken);
                        if (!kitResult.Success)
                        {
                            _notifications.ShowError(kitResult.Error ?? "ConstanceKit installation failed.");
                            return false;
                        }

                        foreach (string warning in kitResult.Warnings)
                        {
                            _notifications.ShowWarning(warning);
                        }
                    }

                    return true;
                });

            if (success)
            {
                _notifications.ShowSuccess("BepInEx and ConstanceKit installed.");
                if (!string.IsNullOrWhiteSpace(launchHint))
                {
                    await OfferProtonLaunchOptionAsync(launchHint);
                }

                await RefreshGameVersionAsync();
                await RefreshInstallStateAsync();
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _notifications.ShowError("Installation failed: " + ex.Message);
        }
        finally
        {
            IsBusy = false;
            BusyText = string.Empty;
        }
    }

    public async Task HandleDroppedFilesAsync(IReadOnlyList<string> paths)
    {
        GameInstall? install = GameInstall;
        if (install == null)
        {
            _notifications.ShowError("No game folder configured. Run the setup first.");
            return;
        }

        if (IsBusy)
        {
            _notifications.ShowInfo("Wait for the running operation to finish before dropping files.");
            return;
        }

        List<string> files =
        [
            .. paths.Where(p => p.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) ||
                                p.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)),
        ];

        if (files.Count == 0)
        {
            _notifications.ShowInfo("Drop .zip mod packages or single .dll plugin files to install them.");
            return;
        }

        IsBusy = true;
        BusyText = "Installing dropped files...";
        try
        {
            bool success = await _dialogs.ShowProgressAsync("Installing dropped files",
                async (progress, cancellationToken) =>
                {
                    bool allSucceeded = true;
                    foreach (string file in files)
                    {
                        progress.Report(new ModOperationProgress(Path.GetFileName(file), "Installing..."));
                        try
                        {
                            ModOperationResult result = await _installService.InstallLocalFileAsync(
                                file, install.Path, cancellationToken, Browse.Database);
                            if (!result.Success)
                            {
                                allSucceeded = false;
                                _notifications.ShowError($"{Path.GetFileName(file)}: {result.Error ?? "installation failed."}");
                            }
                            else
                            {
                                foreach (string warning in result.Warnings)
                                {
                                    _notifications.ShowWarning(warning);
                                }
                            }
                        }
                        catch (OperationCanceledException)
                        {
                            allSucceeded = false;
                            break;
                        }
                        catch (Exception ex)
                        {
                            allSucceeded = false;
                            _notifications.ShowError($"{Path.GetFileName(file)}: {ex.Message}");
                        }
                    }

                    return allSucceeded;
                });

            if (success)
            {
                _notifications.ShowSuccess("Dropped files installed.");
                await RefreshInstallStateAsync();
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _notifications.ShowError("Installation failed: " + ex.Message);
        }
        finally
        {
            IsBusy = false;
            BusyText = string.Empty;
        }
    }

    public void CancelOperations() => _launchCts?.Cancel();

    public async Task<bool> ConfirmCloseWhileRunningAsync() =>
        await _dialogs.ConfirmAsync(
            "Operation in progress",
            "An installation or game launch is still running. Closing the manager cancels it.\n\nClose anyway?",
            "Close",
            "Stay");

    private async Task DetectGameAsync(string? preferredPath)
    {
        try
        {
            GameInstall? install = null;
            if (!string.IsNullOrWhiteSpace(preferredPath))
            {
                install = await Task.Run(() => _gameLocator.ValidateManualInstall(preferredPath));
            }

            IReadOnlyList<GameInstall> found = await GameSelection.ScanAsync();
            if (install == null && found.Count == 1)
            {
                install = found[0];
            }
            else if (install != null)
            {
                install = found.FirstOrDefault(f => GameSelectionViewModel.SamePath(f.Path, install.Path)) ?? install;
            }

            bool gameChanged = install?.Path != GameInstall?.Path;
            GameInstall = install;
            IsGameReady = install != null;

            GameSelection.SetCurrent(install?.Path);
            if (install == null)
            {
                GameVersion = null;
                RawGameVersion = null;
                GameVersionTip = string.Empty;
                NeedsCoreSetup = false;
                if (found.Count > 1)
                {
                    GameStatusText = $"{found.Count} Constance installs detected";
                    SetupMessage = "Several Constance installs were found. Pick the one to use.";
                }
                else
                {
                    GameStatusText = "Constance not found";
                    SetupMessage = "Constance was not found on this machine. Locate the game folder to continue.";
                }
            }
            else
            {
                if (!GameSelectionViewModel.SamePath(preferredPath, install.Path))
                {
                    await SaveGamePathAsync(install.Path);
                }

                Settings.GamePath = install.Path;
                await RefreshGameVersionAsync();
                await UpdateCoreStateAsync();
            }

            Browse.GameDirectory = GameDirectory;
            Installed.GameDirectory = GameDirectory;
            OnPropertyChanged(nameof(IsBrowseSelected));
            OnPropertyChanged(nameof(IsInstalledSelected));
            OnPropertyChanged(nameof(IsSettingsSelected));

            if (gameChanged && install != null)
            {
                GameChanged?.Invoke();
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            GameStatusText = "Game detection failed: " + ex.Message;
        }
    }

    private async Task RefreshGameVersionAsync()
    {
        GameInstall? install = GameInstall;
        if (install == null)
        {
            GameVersion = null;
            RawGameVersion = null;
            GameVersionTip = string.Empty;
            return;
        }

        GameVersionInfo version = await _gameVersionProvider.GetVersionAsync(install);
        GameVersion = version.GameVersion;
        RawGameVersion = version.RawGameVersion;

        string displayVersion = version.RawGameVersion ?? version.GameVersion ?? string.Empty;
        GameStatusText = version.IsKnown
            ? $"Constance {displayVersion} ({install.Store})"
            : $"Constance ({install.Store}), game version unknown";
        GameVersionTip = version.IsKnown
            ? $"Raw version: {version.RawGameVersion}\nCompatibility version: {version.GameVersion}\nSource: {DescribeVersionSource(version.Source)}"
            : "The game version could not be read from this install.";

        Browse.GameVersion = GameVersion;
        Installed.GameVersion = GameVersion;
    }

    private static string DescribeVersionSource(GameVersionSource source) => source switch
    {
        GameVersionSource.ConstanceKit => "ConstanceKit",
        GameVersionSource.GameData => "game data",
        _ => "unknown",
    };

    private void OnDatabaseReloaded()
    {
        Installed.Database = Browse.Database;
        Installed.DatabaseIsLocal = Browse.DatabaseIsLocal;
        _ = RefreshInstallStateAsync();
    }

    private async Task OnSettingsSaved(AppSettings settings)
    {
        await DetectGameAsync(settings.GamePath);
        await LoadDatabaseAsync(settings.DatabaseUrl, settings.MetaUrl);
    }

    private async Task UpdateCoreStateAsync()
    {
        if (GameInstall == null)
        {
            NeedsCoreSetup = false;
            return;
        }

        try
        {
            string gameDirectory = GameDirectory!;
            BepInExStatus status = await Task.Run(() => _bepInExInstaller.Detect(gameDirectory));
            IReadOnlyList<InstalledMod> installed = await _scanner.ScanAsync(gameDirectory);
            bool kitInstalled = installed.Any(m => string.Equals(m.Id, ConstanceKitModId, StringComparison.Ordinal));

            DatabaseMod? bepEntry = Browse.Database?.Mods.FirstOrDefault(
                m => string.Equals(m.Id, BepInExModId, StringComparison.Ordinal));
            bool bepCurrent = bepEntry != null && _bepInExInstaller.IsVersionCurrent(status, bepEntry);
            _coreNeedsRepair = status.IsInstalled && bepEntry != null && !bepCurrent;

            NeedsCoreSetup = !status.IsInstalled
                || !status.HasWinhttpDll
                || !status.HasDoorstopConfig
                || (bepEntry != null && !bepCurrent)
                || !kitInstalled;
            OnPropertyChanged(nameof(CoreSetupButtonText));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            NeedsCoreSetup = false;
            _notifications.ShowWarning("Could not check the BepInEx install: " + ex.Message);
        }
    }

    private async Task RefreshInstallStateAsync()
    {
        await UpdateCoreStateAsync();
        await Browse.RefreshInstallStateAsync();
        await Installed.LoadAsync();
    }

    private async Task SaveGamePathAsync(string path)
    {
        try
        {
            AppSettings current = await Task.Run(() => _settingsStore.Load());
            await _settingsStore.SaveAsync(current with { GamePath = path });
            Settings.GamePath = path;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _notifications.ShowWarning("Could not save the game path: " + ex.Message);
        }
    }

    private async Task OfferProtonLaunchOptionAsync(string hint)
    {
        bool copy = await _dialogs.ConfirmAsync(
            "Proton launch option",
            "This game runs through Proton. Add this launch option in Steam:\n\n" + hint +
            "\n\nCopy it to the clipboard?",
            "Copy",
            "Close");
        if (copy)
        {
            await _dialogs.SetClipboardAsync(hint);
        }
    }

    partial void OnCurrentSectionChanged(ShellSection value)
    {
        OnPropertyChanged(nameof(IsBrowseSelected));
        OnPropertyChanged(nameof(IsInstalledSelected));
        OnPropertyChanged(nameof(IsSettingsSelected));
    }
}