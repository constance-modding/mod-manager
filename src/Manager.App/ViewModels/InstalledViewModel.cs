using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.Input;
using Manager.App.Services;
using Manager.Core;
using ModDb.Models;

namespace Manager.App.ViewModels;

public sealed partial class InstalledViewModel : ObservableObject
{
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
    }

    public event Action? InstallStateChanged;

    public ObservableCollection<InstalledModItemViewModel> Mods { get; } = new();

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

    public bool HasUpdates => Mods.Any(m => m.HasUpdate);

    public bool HasLoadError => LoadError != null;

    partial void OnLoadErrorChanged(string? value) => OnPropertyChanged(nameof(HasLoadError));

    partial void OnIsBusyChanged(bool value) => OnPropertyChanged(nameof(CanUpdateAll));

    public bool CanUpdateAll => !IsBusy && HasUpdates && GameDirectory != null && Database != null;

    public async Task LoadAsync(CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(GameDirectory))
        {
            Mods.Clear();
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
            Mods.Clear();
            foreach (InstalledMod mod in ordered)
            {
                var item = new InstalledModItemViewModel(mod)
                {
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
                Mods.Add(item);
            }

            NotifyUpdateState();
            _ = LoadIconsAsync([.. Mods]);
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
        }
    }

    private void NotifyUpdateState()
    {
        OnPropertyChanged(nameof(HasUpdates));
        OnPropertyChanged(nameof(CanUpdateAll));
    }
}