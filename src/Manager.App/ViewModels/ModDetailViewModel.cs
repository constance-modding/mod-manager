using CommunityToolkit.Mvvm.ComponentModel;
using Manager.App.Services;
using ModDb.Models;

namespace Manager.App.ViewModels;

public sealed partial class ModDetailViewModel : ObservableObject
{
    private readonly IReadmeService _readmeService;

    public ModDetailViewModel(DatabaseMod mod, IReadmeService readmeService)
    {
        _readmeService = readmeService;
        Mod = mod;

        List<DatabaseModVersion> versions = [.. mod.Versions.OrderByDescending(v => ParseVersion(v.Version))];
        Versions = [.. versions.Select((v, index) => new ModVersionItemViewModel(v, index == 0))];
        _selectedVersion = Versions.FirstOrDefault();
    }

    public DatabaseMod Mod { get; }

    public string Name => Mod.Name;

    public string Author => Mod.Author;

    public string? Description => Mod.Description;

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

    public async Task LoadReadmeAsync(CancellationToken cancellationToken = default)
    {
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