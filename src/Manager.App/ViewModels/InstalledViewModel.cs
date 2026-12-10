using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.Input;
using Manager.App.Services;
using Manager.Core;
using ModDb.Models;

namespace Manager.App.ViewModels;

public enum InstalledSort
{
    NameAscending,
    NameDescending,
    RecentlyInstalled,
    EnabledFirst,
    UpdatesFirst,
}

public sealed record InstalledSortOption(InstalledSort Value, string Label);

public sealed partial class InstalledViewModel : ObservableObject
{
    internal const string ConstanceKitModId = "constance-modding.constancekit";

    private readonly List<InstalledModItemViewModel> _allMods = [];
    private readonly IInstalledModScanner _scanner;
    private readonly IInstallService _installService;
    private readonly IDialogService _dialogs;
    private readonly NotificationService _notifications;
    private readonly IconCache _iconCache;
    private CancellationTokenSource? _iconCts;
    private readonly HashSet<string> _shownWarnings = new(StringComparer.Ordinal);

    public InstalledViewModel(
        IInstalledModScanner scanner,
        IInstallService installService,
        IDialogService dialogs,
        NotificationService notifications,
        IconCache iconCache)
    {
        _iconCache = iconCache;
        _scanner = scanner;
        _installService = installService;
        _dialogs = dialogs;
        _notifications = notifications;
        _selectedSort = SortOptions[0];
    }

    public event Action? InstallStateChanged;

    public ObservableCollection<InstalledModItemViewModel> Mods { get; } = new();

    public IReadOnlyList<InstalledSortOption> SortOptions { get; } =
    [
        new(InstalledSort.NameAscending, "Name A-Z"),
        new(InstalledSort.NameDescending, "Name Z-A"),
        new(InstalledSort.RecentlyInstalled, "Recently installed"),
        new(InstalledSort.EnabledFirst, "Enabled first"),
        new(InstalledSort.UpdatesFirst, "Updates first"),
    ];

    public Func<string, bool> IsGameRunning { get; set; } = GameProcess.IsRunning;

    [ObservableProperty]
    private string _searchText = string.Empty;

    [ObservableProperty]
    private InstalledSortOption _selectedSort;

    public string CountText => Mods.Count == _allMods.Count
        ? $"{_allMods.Count} mods"
        : $"{Mods.Count} of {_allMods.Count} mods";

    public bool HasNoMatches => _allMods.Count > 0 && Mods.Count == 0;

    public bool CanEnableAll => !IsBusy && GameDirectory != null && _allMods.Any(m => !m.IsEnabled);

    public bool CanDisableAll =>
        !IsBusy && GameDirectory != null && _allMods.Any(m => m.IsEnabled && !IsProtected(m));

    partial void OnSearchTextChanged(string value) => ApplyView();

    partial void OnSelectedSortChanged(InstalledSortOption value) => ApplyView();

    public static IReadOnlyList<InstalledModItemViewModel> Arrange(
        IEnumerable<InstalledModItemViewModel> items,
        string? search,
        InstalledSort sort)
    {
        string query = search?.Trim() ?? string.Empty;
        IEnumerable<InstalledModItemViewModel> filtered = query.Length == 0
            ? items
            : items.Where(m => m.DisplayName.Contains(query, StringComparison.OrdinalIgnoreCase)
                || m.Id.Contains(query, StringComparison.OrdinalIgnoreCase));

        IOrderedEnumerable<InstalledModItemViewModel> ordered = sort switch
        {
            InstalledSort.NameDescending => filtered.OrderByDescending(m => m.DisplayName, StringComparer.OrdinalIgnoreCase),
            InstalledSort.RecentlyInstalled => filtered.OrderByDescending(m => m.InstalledAt),
            InstalledSort.EnabledFirst => filtered.OrderByDescending(m => m.IsEnabled),
            InstalledSort.UpdatesFirst => filtered.OrderByDescending(m => m.HasUpdate),
            _ => filtered.OrderBy(m => m.DisplayName, StringComparer.OrdinalIgnoreCase),
        };

        return [.. ordered.ThenBy(m => m.DisplayName, StringComparer.OrdinalIgnoreCase)];
    }

    private static bool IsProtected(InstalledModItemViewModel item) =>
        item.IsRequired || string.Equals(item.Id, ConstanceKitModId, StringComparison.Ordinal);

    private void ApplyView()
    {
        IReadOnlyList<InstalledModItemViewModel> view = Arrange(_allMods, SearchText, SelectedSort.Value);
        Mods.Clear();
        foreach (InstalledModItemViewModel item in view)
        {
            Mods.Add(item);
        }

        OnPropertyChanged(nameof(CountText));
        OnPropertyChanged(nameof(HasNoMatches));
    }

    public string? GameDirectory { get; set; }

    public string? GameVersion { get; set; }

    public ModDatabase? Database { get; set; }

    public bool DatabaseIsLocal { get; set; }

    [ObservableProperty]
    private bool _isLoading;

    [ObservableProperty]
    private string? _loadError;

    [ObservableProperty]
    private bool _isBusy;

    public bool HasUpdates => _allMods.Any(m => m.HasUpdate);

    public bool HasLoadError => LoadError != null;

    partial void OnLoadErrorChanged(string? value) => OnPropertyChanged(nameof(HasLoadError));

    partial void OnIsBusyChanged(bool value)
    {
        OnPropertyChanged(nameof(CanUpdateAll));
        OnPropertyChanged(nameof(CanEnableAll));
        OnPropertyChanged(nameof(CanDisableAll));
    }

    public bool CanUpdateAll => !IsBusy && HasUpdates && GameDirectory != null && Database != null;

    public async Task LoadAsync(CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(GameDirectory))
        {
            _allMods.Clear();
            ApplyView();
            return;
        }

        IsLoading = true;
        LoadError = null;
        try
        {
            IReadOnlyList<InstalledMod> scanned =
                await _scanner.ScanAsync(GameDirectory, cancellationToken);

            var updates = new Dictionary<string, ModUpdate>(StringComparer.Ordinal);
            if (Database != null)
            {
                try
                {
                    UpdateCheckResult result = await _installService.CheckForUpdatesAsync(
                        GameDirectory, Database, GameVersion, cancellationToken);
                    foreach (ModUpdate update in result.Updates)
                    {
                        updates[update.ModId] = update;
                    }

                    foreach (string warning in result.Warnings)
                    {
                        if (_shownWarnings.Add(warning))
                        {
                            _notifications.ShowWarning(warning);
                        }
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    _notifications.ShowWarning("Update check failed: " + ex.Message);
                }
            }

            List<InstalledMod> ordered = [.. scanned.OrderBy(m => m.Name ?? m.Id, StringComparer.OrdinalIgnoreCase)];
            _allMods.Clear();
            foreach (InstalledMod mod in ordered)
            {
                var item = new InstalledModItemViewModel(mod)
                {
                    InstalledAt = GetInstalledAt(mod),
                    EnabledChanged = OnItemEnabledChangedAsync,
                    UninstallRequested = UninstallAsync,
                    IsRequired = Database?.Mods.Any(m =>
                        string.Equals(m.Id, mod.Id, StringComparison.Ordinal) && m.Required) ?? false,
                };
                if (updates.TryGetValue(mod.Id, out ModUpdate? update))
                {
                    item.SetUpdate(update.TargetVersion);
                }

                item.MarkReady();
                _allMods.Add(item);
            }

            ApplyView();
            NotifyUpdateState();
            _ = LoadIconsAsync([.. _allMods]);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            LoadError = "Installed mods scan failed: " + ex.Message;
        }
        finally
        {
            IsLoading = false;
        }
    }

    private async Task LoadIconsAsync(IReadOnlyList<InstalledModItemViewModel> items)
    {
        _iconCts?.Cancel();
        var cts = new CancellationTokenSource();
        _iconCts = cts;
        try
        {
            await Parallel.ForEachAsync(
                items,
                new ParallelOptions { CancellationToken = cts.Token, MaxDegreeOfParallelism = 4 },
                async (item, token) =>
                {
                    string? databaseIcon = Database?.Mods
                        .FirstOrDefault(m => string.Equals(m.Id, item.Id, StringComparison.Ordinal))?.Icon;
                    Bitmap? icon = null;
                    if (!string.IsNullOrWhiteSpace(databaseIcon))
                    {
                        icon = await _iconCache.LoadAsync(databaseIcon, token, DatabaseIsLocal);
                    }

                    icon ??= await _iconCache.LoadAsync(Path.Combine(item.InstallPath, "icon.png"), token, databaseIsLocal: true);
                    if (icon != null)
                    {
                        Dispatcher.UIThread.Post(() => item.Icon = icon);
                    }
                });
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            if (ReferenceEquals(_iconCts, cts))
            {
                _iconCts = null;
                cts.Dispose();
            }
        }
    }

    [RelayCommand]
    private Task RefreshAsync() => LoadAsync();

    [RelayCommand]
    private async Task UninstallAsync(InstalledModItemViewModel? item)
    {
        if (item == null || string.IsNullOrWhiteSpace(GameDirectory) || IsBusy)
        {
            return;
        }

        string message = item.IsRequired
            ? $"\"{item.DisplayName}\" ({item.Id}) is marked as required: other Constance mods may stop working without it.\n\nThis removes the mod from the game folder."
            : $"Uninstall \"{item.DisplayName}\" ({item.Id})?\n\nThis removes the mod from the game folder.";
        bool confirmed = await _dialogs.ConfirmAsync(
            "Uninstall mod",
            message,
            item.IsRequired ? "Uninstall anyway" : "Uninstall",
            "Cancel");
        if (!confirmed)
        {
            return;
        }

        IsBusy = true;
        try
        {
            ModOperationResult result = await _installService.UninstallAsync(item.Id, GameDirectory);
            if (!result.Success && result.Dependents.Count > 0)
            {
                confirmed = await _dialogs.ConfirmAsync(
                    "Dependent mods",
                    $"These installed mods depend on \"{item.Id}\":\n\n" +
                    string.Join("\n", result.Dependents) +
                    "\n\nUninstalling anyway may break them.",
                    "Uninstall anyway",
                    "Cancel");
                if (confirmed)
                {
                    result = await _installService.UninstallAsync(item.Id, GameDirectory, force: true);
                }
            }

            if (result.Success)
            {
                _notifications.ShowSuccess($"{item.DisplayName} uninstalled.");
                InstallStateChanged?.Invoke();
            }
            else
            {
                _notifications.ShowError(result.Error ?? "Uninstall failed.");
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _notifications.ShowError("Uninstall failed: " + ex.Message);
        }
        finally
        {
            IsBusy = false;
            NotifyUpdateState();
        }
    }

    [RelayCommand]
    private async Task UpdateAllAsync()
    {
        if (GameDirectory == null || Database == null || IsBusy)
        {
            return;
        }

        IsBusy = true;
        try
        {
            bool success = await _dialogs.ShowProgressAsync("Updating mods", async (progress, cancellationToken) =>
            {
                ModOperationResult result = await _installService.UpdateAllAsync(
                    GameDirectory, Database, GameVersion, progress, cancellationToken);
                if (!result.Success)
                {
                    _notifications.ShowError(result.Error ?? "Update failed.");
                }

                return result.Success;
            });

            if (success)
            {
                _notifications.ShowSuccess("All mods updated.");
                InstallStateChanged?.Invoke();
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _notifications.ShowError("Update failed: " + ex.Message);
        }
        finally
        {
            IsBusy = false;
            NotifyUpdateState();
        }
    }

    private async Task OnItemEnabledChangedAsync(InstalledModItemViewModel item, bool enabled)
    {
        if (string.IsNullOrWhiteSpace(GameDirectory) || item.IsToggling)
        {
            return;
        }

        item.IsToggling = true;
        try
        {
            if (item.IsRequired && !enabled)
            {
                bool proceed = await _dialogs.ConfirmAsync(
                    "Required mod",
                    $"\"{item.DisplayName}\" is marked as required: every Constance mod needs it to run.\n\n" +
                    "Disabling it may break installed mods.",
                    "Disable anyway",
                    "Cancel");
                if (!proceed)
                {
                    item.SetEnabledSilently(true);
                    return;
                }
            }

            ModOperationResult result = await _installService.SetEnabledAsync(item.Id, GameDirectory, enabled);
            if (!result.Success)
            {
                item.SetEnabledSilently(!enabled);
                _notifications.ShowError(result.Error ?? "Could not change the mod state.");
            }
            else
            {
                _notifications.ShowSuccess($"{item.DisplayName} {(enabled ? "enabled" : "disabled")}.");
            }

            InstallStateChanged?.Invoke();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            item.SetEnabledSilently(!enabled);
            _notifications.ShowError("Could not change the mod state: " + ex.Message);
        }
        finally
        {
            item.IsToggling = false;
            NotifyUpdateState();
        }
    }

    [RelayCommand]
    private Task EnableAllAsync() => SetAllEnabledAsync(true);

    [RelayCommand]
    private Task DisableAllAsync() => SetAllEnabledAsync(false);

    private async Task SetAllEnabledAsync(bool enabled)
    {
        if (string.IsNullOrWhiteSpace(GameDirectory) || IsBusy)
        {
            return;
        }

        string gameDirectory = GameDirectory;
        if (IsGameRunning(gameDirectory))
        {
            _notifications.ShowError("Close the game before changing mod state.");
            return;
        }

        List<InstalledModItemViewModel> targets =
            [.. _allMods.Where(m => m.IsEnabled != enabled && (enabled || !IsProtected(m)))];
        int kept = enabled ? 0 : _allMods.Count(m => m.IsEnabled && IsProtected(m));
        string verb = enabled ? "enabled" : "disabled";
        if (targets.Count == 0)
        {
            _notifications.ShowInfo(enabled ? "Every mod is already enabled." : "No mod can be disabled.");
            return;
        }

        IsBusy = true;
        int changed = 0;
        string? firstError = null;
        int failed = 0;
        try
        {
            await _dialogs.ShowProgressAsync(enabled ? "Enabling mods" : "Disabling mods", async (progress, cancellationToken) =>
            {
                for (int i = 0; i < targets.Count; i++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    InstalledModItemViewModel item = targets[i];
                    progress.Report(new ModOperationProgress(
                        item.DisplayName, enabled ? "Enabling..." : "Disabling...", (double)i / targets.Count));
                    ModOperationResult result =
                        await _installService.SetEnabledAsync(item.Id, gameDirectory, enabled, cancellationToken);
                    if (result.Success)
                    {
                        changed++;
                        item.SetEnabledSilently(enabled);
                    }
                    else
                    {
                        failed++;
                        firstError ??= result.Error;
                    }
                }

                return failed == 0;
            });
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            failed++;
            firstError ??= ex.Message;
        }
        finally
        {
            IsBusy = false;
            NotifyUpdateState();
        }

        string summary = $"{changed} of {targets.Count} mods {verb}.";
        if (kept > 0)
        {
            summary += $" {kept} required mod{(kept == 1 ? string.Empty : "s")} kept enabled.";
        }

        if (failed > 0)
        {
            _notifications.ShowWarning($"{summary} {firstError}".TrimEnd());
        }
        else
        {
            _notifications.ShowSuccess(summary);
        }

        if (changed > 0)
        {
            InstallStateChanged?.Invoke();
        }
    }

    private static DateTime GetInstalledAt(InstalledMod mod)
    {
        try
        {
            return mod.IsFile ? File.GetCreationTimeUtc(mod.InstallPath) : Directory.GetCreationTimeUtc(mod.InstallPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return DateTime.MinValue;
        }
    }

    private void NotifyUpdateState()
    {
        OnPropertyChanged(nameof(HasUpdates));
        OnPropertyChanged(nameof(CanUpdateAll));
        OnPropertyChanged(nameof(CanEnableAll));
        OnPropertyChanged(nameof(CanDisableAll));
    }
}