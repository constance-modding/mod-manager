using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Manager.App.Services;
using Manager.Core;
using ModDb.Models;

namespace Manager.App.ViewModels;

public sealed partial class BrowseViewModel : ObservableObject
{
    private const string AllTagsLabel = "All tags";
    private const int SearchDebounceMilliseconds = 200;

    private readonly IModIndexClient _indexClient;
    private readonly IModMetaClient _metaClient;
    private readonly IInstalledModScanner _scanner;
    private readonly IDependencyResolver _resolver;
    private readonly IInstallService _installService;
    private readonly IBepInExInstaller _bepInExInstaller;
    private readonly IconCache _iconCache;
    private readonly IReadmeService _readmeService;
    private readonly IDialogService _dialogs;
    private readonly NotificationService _notifications;

    private readonly Dictionary<string, ModListItemViewModel> _itemById = new(StringComparer.Ordinal);
    private ModDatabase? _database;
    private List<DatabaseMod> _allMods = [];
    private List<InstalledMod> _installedMods = [];
    private CancellationTokenSource? _iconCts;
    private CancellationTokenSource? _searchCts;
    private bool _databaseLocal;

    public bool DatabaseIsLocal => _databaseLocal;
    private bool _isRefreshing;
    private bool _refreshPending;
    private string _lastDatabaseUrl = ModIndexClient.DefaultDatabaseUrl;

    public BrowseViewModel(
        IModIndexClient indexClient,
        IModMetaClient metaClient,
        IInstalledModScanner scanner,
        IDependencyResolver resolver,
        IInstallService installService,
        IBepInExInstaller bepinExInstaller,
        IconCache iconCache,
        IReadmeService readmeService,
        IDialogService dialogs,
        NotificationService notifications)
    {
        _indexClient = indexClient;
        _metaClient = metaClient;
        _scanner = scanner;
        _resolver = resolver;
        _installService = installService;
        _bepInExInstaller = bepinExInstaller;
        _iconCache = iconCache;
        _readmeService = readmeService;
        _dialogs = dialogs;
        _notifications = notifications;
    }

    public event Action? InstalledChanged;

    public event Action? DatabaseReloaded;

    public event Func<Task>? CoreSetupRequested;

    public ObservableCollection<ModListItemViewModel> Mods { get; } = new();

    public ObservableCollection<string> TagOptions { get; } = new();

    public ModDatabase? Database => _database;

    public bool HasDetail => Detail != null;

    public bool HasLoadError => LoadError != null;

    public bool HasSchemaWarning => SchemaWarning != null;

    public string? GameDirectory { get; set; }

    public string? GameVersion { get; set; }

    [ObservableProperty]
    private bool _isLoading;

    [ObservableProperty]
    private string? _loadError;

    [ObservableProperty]
    private string? _schemaWarning;

    [ObservableProperty]
    private string _searchText = string.Empty;

    [ObservableProperty]
    private string? _selectedTagOption;

    [ObservableProperty]
    private ModListItemViewModel? _selectedMod;

    [ObservableProperty]
    private ModDetailViewModel? _detail;

    public string InstallButtonText
    {
        get
        {
            ModDetailViewModel? detail = Detail;
            if (detail == null)
            {
                return "Install";
            }

            if (_itemById.TryGetValue(detail.Mod.Id, out ModListItemViewModel? item) && item.IsInstalled)
            {
                return item.HasUpdate
                    ? detail.SelectedVersion is { } selected
                        ? $"Update to {selected.VersionString}"
                        : "Update"
                    : "Reinstall";
            }

            return "Install";
        }
    }

    public async Task LoadDatabaseAsync(string databaseUrl, CancellationToken cancellationToken = default)
    {
        _lastDatabaseUrl = databaseUrl;
        IsLoading = true;
        LoadError = null;
        try
        {
            ModIndexLoadResult result = await _indexClient.LoadAsync(databaseUrl, cancellationToken);
            if (!result.Success || result.Database == null)
            {
                LoadError = result.Error ?? "The mod database could not be loaded.";
                return;
            }

            _itemById.Clear();
            _database = result.Database;
            _databaseLocal = result.IsLocal;
            SchemaWarning = result.SchemaUnsupported
                ? "This database needs a newer Constance Mod Manager. The cached list is shown."
                : null;
            if (result.Warning is { } warning)
            {
                _notifications.ShowWarning("Mod database loaded from cache: " + warning);
            }

            _allMods = [.. _database.Mods.Where(m => !m.Hidden)];
            BuildTagOptions();
            ApplyFilter();
            DatabaseReloaded?.Invoke();
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            LoadError = "Database load failed: " + ex.Message;
        }
        finally
        {
            IsLoading = false;
        }
    }

    public ModMetaIndex? Meta { get; private set; }

    public async Task LoadMetaAsync(string? metaUrl, CancellationToken cancellationToken = default)
    {
        try
        {
            Meta = await _metaClient.LoadAsync(metaUrl, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        Dispatcher.UIThread.Post(ApplyMeta);
    }

    private void ApplyMeta()
    {
        foreach (ModListItemViewModel item in _itemById.Values)
        {
            item.Rating = FindMeta(item.Id)?.Rating;
        }

        if (Detail is { } detail)
        {
            detail.ApplyMeta(FindMeta(detail.Mod.Id), _metaClient.IsLocal);
            _ = detail.LoadImagesAsync();
        }
    }

    private ModMeta? FindMeta(string modId) =>
        Meta?.Mods.TryGetValue(modId, out ModMeta? meta) == true ? meta : null;

    public async Task RefreshInstallStateAsync(CancellationToken cancellationToken = default)
    {
        if (_database == null || string.IsNullOrWhiteSpace(GameDirectory))
        {
            return;
        }

        if (_isRefreshing)
        {
            _refreshPending = true;
            return;
        }

        _isRefreshing = true;
        try
        {
            do
            {
                _refreshPending = false;
                await RefreshCoreAsync(cancellationToken);
            }
            while (_refreshPending);
        }
        finally
        {
            _isRefreshing = false;
        }
    }

    private async Task RefreshCoreAsync(CancellationToken cancellationToken)
    {
        string? gameDirectory = GameDirectory;
        ModDatabase? database = _database;
        if (gameDirectory == null || database == null)
        {
            return;
        }

        try
        {
            _installedMods = [.. await _scanner.ScanAsync(gameDirectory, cancellationToken)];
            HashSet<string> installedIds = [.. _installedMods.Select(m => m.Id)];
            BepInExStatus bepStatus =
                await Task.Run(() => _bepInExInstaller.Detect(gameDirectory), cancellationToken);

            HashSet<string> updateIds = [];
            try
            {
                UpdateCheckResult updates =
                    await _installService.CheckForUpdatesAsync(gameDirectory, database, GameVersion, cancellationToken);
                updateIds = [.. updates.Updates.Select(u => u.ModId)];
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _notifications.ShowWarning("Update check failed: " + ex.Message);
            }

            foreach (ModListItemViewModel item in _itemById.Values)
            {
                item.IsInstalled = installedIds.Contains(item.Id)
                    || (string.Equals(item.Id, DependencyResolver.BepInExModId, StringComparison.Ordinal) && bepStatus.IsInstalled);
                item.HasUpdate = updateIds.Contains(item.Id);
            }

            OnPropertyChanged(nameof(InstallButtonText));
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _notifications.ShowError("Installed mods scan failed: " + ex.Message);
        }
    }

    [RelayCommand]
    private async Task InstallAsync()
    {
        ModDetailViewModel? detail = Detail;
        if (detail == null || _database == null)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(GameDirectory))
        {
            _notifications.ShowError("No game folder configured. Run the setup first.");
            return;
        }

        if (string.Equals(detail.Mod.Id, DependencyResolver.BepInExModId, StringComparison.Ordinal))
        {
            if (CoreSetupRequested != null)
            {
                await CoreSetupRequested();
            }

            return;
        }

        ResolutionPlan plan = _resolver.Resolve(new ResolutionRequest
        {
            Requests = [new ModRequest(detail.Mod.Id, detail.SelectedVersion is { IsLatest: false } version
                ? version.VersionString
                : null)],
            Database = _database,
            InstalledMods = _installedMods,
            GameVersion = GameVersion,
        });

        var dialogViewModel = new InstallPlanDialogViewModel(
            plan, _database, GameDirectory, detail.Name, _installService);

        bool installed = await _dialogs.ShowInstallPlanAsync(dialogViewModel);
        if (installed)
        {
            _notifications.ShowSuccess($"{detail.Name} installed.");
            InstalledChanged?.Invoke();
        }
    }

    [RelayCommand]
    private Task RetryLoadAsync() => LoadDatabaseAsync(_lastDatabaseUrl);

    partial void OnLoadErrorChanged(string? value) => OnPropertyChanged(nameof(HasLoadError));

    partial void OnSchemaWarningChanged(string? value) => OnPropertyChanged(nameof(HasSchemaWarning));

    partial void OnDetailChanged(ModDetailViewModel? value) => OnPropertyChanged(nameof(InstallButtonText));

    partial void OnSearchTextChanged(string value)
    {
        _searchCts?.Cancel();
        var cts = new CancellationTokenSource();
        _searchCts = cts;
        _ = DebouncedFilterAsync(cts);
    }

    partial void OnSelectedTagOptionChanged(string? value) => ApplyFilter();

    partial void OnSelectedModChanged(ModListItemViewModel? value)
    {
        if (ReferenceEquals(value?.Mod, Detail?.Mod))
        {
            return;
        }

        _ = LoadDetailAsync(value);
    }

    private async Task DebouncedFilterAsync(CancellationTokenSource cts)
    {
        try
        {
            await Task.Delay(SearchDebounceMilliseconds, cts.Token);
            ApplyFilter();
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            if (ReferenceEquals(_searchCts, cts))
            {
                _searchCts = null;
                cts.Dispose();
            }
        }
    }

    private void BuildTagOptions()
    {
        string? current = SelectedTagOption;
        TagOptions.Clear();
        TagOptions.Add(AllTagsLabel);
        foreach (string tag in _allMods
                     .SelectMany(m => m.Tags)
                     .Distinct(StringComparer.OrdinalIgnoreCase)
                     .OrderBy(t => t, StringComparer.OrdinalIgnoreCase))
        {
            TagOptions.Add(tag);
        }

        if (current == null || !TagOptions.Contains(current))
        {
            SelectedTagOption = AllTagsLabel;
        }
    }

    private void ApplyFilter()
    {
        string? tag = SelectedTagOption == null || SelectedTagOption == AllTagsLabel
            ? null
            : SelectedTagOption;
        string search = SearchText.Trim();

        IEnumerable<DatabaseMod> filtered = _allMods;
        if (tag != null)
        {
            filtered = filtered.Where(m => m.Tags.Any(
                t => string.Equals(t, tag, StringComparison.OrdinalIgnoreCase)));
        }

        if (search.Length > 0)
        {
            filtered = filtered.Where(m =>
                m.Name.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                m.Author.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                m.Id.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                (m.Description?.Contains(search, StringComparison.OrdinalIgnoreCase) ?? false) ||
                m.Tags.Any(t => t.Contains(search, StringComparison.OrdinalIgnoreCase)));
        }

        List<ModListItemViewModel> items = [];
        foreach (DatabaseMod mod in filtered)
        {
            if (!_itemById.TryGetValue(mod.Id, out ModListItemViewModel? item))
            {
                item = new ModListItemViewModel(mod) { Rating = FindMeta(mod.Id)?.Rating };
                _itemById[mod.Id] = item;
            }

            items.Add(item);
        }

        ModListItemViewModel? selected = SelectedMod;
        Mods.Clear();
        foreach (ModListItemViewModel item in items)
        {
            Mods.Add(item);
        }

        if (selected != null && items.Contains(selected))
        {
            SelectedMod = selected;
        }

        _ = LoadIconsAsync(items);
    }

    private async Task LoadIconsAsync(IReadOnlyList<ModListItemViewModel> items)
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
                    if (item.Icon != null || string.IsNullOrWhiteSpace(item.IconUrl))
                    {
                        return;
                    }

                    Avalonia.Media.Imaging.Bitmap? icon =
                        await _iconCache.LoadAsync(item.IconUrl, token, _databaseLocal);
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

    private async Task LoadDetailAsync(ModListItemViewModel? item)
    {
        if (item == null)
        {
            Detail = null;
            OnPropertyChanged(nameof(HasDetail));
            return;
        }

        Detail?.CancelImages();
        var detail = new ModDetailViewModel(
            item.Mod, _readmeService, FindMeta(item.Id), _metaClient.IsLocal, _iconCache, _dialogs);
        Detail = detail;
        _ = detail.LoadImagesAsync();
        OnPropertyChanged(nameof(HasDetail));
        try
        {
            await detail.LoadReadmeAsync();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            detail.ReadmeText = "No README could be fetched for this mod.";
        }
    }
}