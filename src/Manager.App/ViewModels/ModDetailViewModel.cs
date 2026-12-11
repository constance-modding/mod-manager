using System.Collections.ObjectModel;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Manager.App.Services;
using ModDb.Models;

namespace Manager.App.ViewModels;

public sealed partial class ModDetailViewModel : ObservableObject
{
    private const int ThumbDecodeWidth = 320;
    private const int BannerDecodeWidth = 1100;
    private const int FullDecodeWidth = 1920;

    private readonly IReadmeService _readmeService;
    private readonly IconCache? _iconCache;
    private readonly IDialogService? _dialogs;
    private CancellationTokenSource? _imagesCts;
    private bool _metaIsLocal;

    public ModDetailViewModel(
        DatabaseMod mod,
        IReadmeService readmeService,
        ModMeta? meta = null,
        bool metaIsLocal = false,
        IconCache? iconCache = null,
        IDialogService? dialogs = null)
    {
        _readmeService = readmeService;
        _iconCache = iconCache;
        _dialogs = dialogs;
        Mod = mod;
        ApplyMetaCore(meta, metaIsLocal);

        List<DatabaseModVersion> versions = [.. mod.Versions.OrderByDescending(v => ParseVersion(v.Version))];
        Versions = [.. versions.Select((v, index) => new ModVersionItemViewModel(v, index == 0))];
        _selectedVersion = Versions.FirstOrDefault();
    }

    public DatabaseMod Mod { get; }

    public string Name => Mod.Name;

    public string Author => Mod.Author;

    public string? Description => Mod.Description;

    public ModMeta? Meta { get; private set; }

    public string? Summary => string.IsNullOrWhiteSpace(Meta?.Summary) ? null : Meta.Summary.Trim();

    public bool HasSummary => Summary != null;

    public bool HasRating => Meta?.Rating is { Count: > 0 };

    public string RatingText => Meta?.Rating is { Count: > 0 } rating ? RatingFormat.Format(rating) : string.Empty;

    public bool HasPage => !string.IsNullOrWhiteSpace(Meta?.PageUrl);

    public bool HasMetaDescription => MetaDescriptionText != null;

    public string DescriptionTitle => HasMetaDescription ? "Description" : "README";

    public ObservableCollection<ScreenshotItemViewModel> Screenshots { get; } = new();

    public bool HasScreenshots => Screenshots.Count > 0;

    public bool HasBanner => Banner != null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasBanner))]
    private Bitmap? _banner;

    public string DownloadsText => $"{Mod.Downloads:N0} downloads";

    public bool HasTags => Mod.Tags.Count > 0;

    public string TagsText => string.Join("  ", Mod.Tags);

    public IReadOnlyList<ModVersionItemViewModel> Versions { get; }

    [ObservableProperty]
    private ModVersionItemViewModel? _selectedVersion;

    [ObservableProperty]
    private string? _readmeText;

    [ObservableProperty]
    private bool _isReadmeLoading;

    private string? MetaDescriptionText
    {
        get
        {
            if (string.IsNullOrWhiteSpace(Meta?.DescriptionMarkdown))
            {
                return null;
            }

            string text = ReadmeService.StripMarkdown(Meta.DescriptionMarkdown);
            return text.Length == 0 ? null : text;
        }
    }

    public void ApplyMeta(ModMeta? meta, bool metaIsLocal)
    {
        ApplyMetaCore(meta, metaIsLocal);
        OnPropertyChanged(string.Empty);
        if (MetaDescriptionText is { } description)
        {
            ReadmeText = description;
            IsReadmeLoading = false;
        }
    }

    public async Task LoadImagesAsync()
    {
        IconCache? cache = _iconCache;
        if (cache == null || Meta == null)
        {
            return;
        }

        _imagesCts?.Cancel();
        var cts = new CancellationTokenSource();
        _imagesCts = cts;
        CancellationToken token = cts.Token;
        bool local = _metaIsLocal;
        try
        {
            if (Meta.Banner is { } banner)
            {
                Bitmap? bitmap = await cache.LoadAsync(banner.Url, token, local, BannerDecodeWidth);
                if (bitmap != null)
                {
                    Dispatcher.UIThread.Post(() => Banner = bitmap);
                }
            }

            foreach (ScreenshotItemViewModel item in Screenshots.ToList())
            {
                string url = string.IsNullOrWhiteSpace(item.Image.ThumbUrl) ? item.Image.Url : item.Image.ThumbUrl;
                Bitmap? thumb = await cache.LoadAsync(url, token, local, ThumbDecodeWidth);
                if (thumb != null)
                {
                    Dispatcher.UIThread.Post(() => item.Thumbnail = thumb);
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    public void CancelImages() => _imagesCts?.Cancel();

    [RelayCommand]
    private async Task OpenScreenshotAsync(ScreenshotItemViewModel? item)
    {
        if (item == null || _dialogs == null || _iconCache == null)
        {
            return;
        }

        ModMetaImage image = item.Image;
        var viewer = new ImageViewerViewModel(Name, image.Caption);
        Task dialog = _dialogs.ShowImageAsync(viewer);
        int width = image.Width > 0 ? Math.Min(image.Width, FullDecodeWidth) : FullDecodeWidth;
        Bitmap? full = await _iconCache.LoadAsync(image.Url, CancellationToken.None, _metaIsLocal, width);
        viewer.Image = full ?? item.Thumbnail;
        viewer.IsLoading = false;
        await dialog;
    }

    [RelayCommand]
    private void OpenWebsite()
    {
        if (HasPage)
        {
            _dialogs?.OpenUrl(Meta!.PageUrl);
        }
    }

    [RelayCommand]
    private void OpenComments()
    {
        if (HasPage)
        {
            _dialogs?.OpenUrl(Meta!.PageUrl.TrimEnd('/') + "#comments");
        }
    }

    private void ApplyMetaCore(ModMeta? meta, bool metaIsLocal)
    {
        Meta = meta;
        _metaIsLocal = metaIsLocal;
        Screenshots.Clear();
        foreach (ModMetaImage image in meta?.Screenshots ?? [])
        {
            Screenshots.Add(new ScreenshotItemViewModel(image));
        }
    }

    public async Task LoadReadmeAsync(CancellationToken cancellationToken = default)
    {
        if (MetaDescriptionText is { } description)
        {
            ReadmeText = description;
            IsReadmeLoading = false;
            return;
        }

        IsReadmeLoading = true;
        ReadmeText = null;
        try
        {
            string? text = await _readmeService.FetchAsync(Mod.Repo, cancellationToken);
            ReadmeText = text ?? "No README could be fetched for this mod.";
        }
        finally
        {
            IsReadmeLoading = false;
        }
    }

    private static SemVersion ParseVersion(string version)
    {
        return SemVersion.TryParse(version, out SemVersion? parsed) && parsed != null
            ? parsed
            : SemVersion.Parse("0.0.0");
    }
}

public sealed class ModVersionItemViewModel
{
    public ModVersionItemViewModel(DatabaseModVersion version, bool isLatest)
    {
        Version = version;
        IsLatest = isLatest;
    }

    public DatabaseModVersion Version { get; }

    public bool IsLatest { get; }

    public string VersionString => Version.Version;

    public string GameVersionText => string.IsNullOrWhiteSpace(Version.GameVersion)
        ? "Any game version"
        : Version.GameVersion;

    public string PublishedText => Version.PublishedAt.ToString("yyyy-MM-dd");

    public string DependenciesText => Version.Dependencies.Count == 0
        ? "None"
        : string.Join(", ", Version.Dependencies.Select(kv => $"{kv.Key}: {kv.Value}"));

    public string SizeText => FormatSize(Version.Size);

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