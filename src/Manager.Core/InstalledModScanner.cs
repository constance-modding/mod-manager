using ModDb.Models;

namespace Manager.Core;

public sealed record InstalledMod
{
    public required string Id { get; init; }

    public required string InstallPath { get; init; }

    public ModManifest? Manifest { get; init; }

    public string? Name { get; init; }

    public string? Version { get; init; }

    public bool IsEnabled { get; init; }

    public bool IsUnindexed { get; init; }

    public bool IsFile { get; init; }
}

public interface IInstalledModScanner
{
    Task<IReadOnlyList<InstalledMod>> ScanAsync(string gameDirectory, CancellationToken cancellationToken = default);
}

public sealed class InstalledModScanner : IInstalledModScanner
{
    public static string GetBepInExDirectory(string gameDirectory) =>
        Path.Combine(gameDirectory, "BepInEx");

    public static string GetPluginsDirectory(string gameDirectory) =>
        Path.Combine(gameDirectory, "BepInEx", "plugins");

    public static string GetDisabledPluginsDirectory(string gameDirectory) =>
        Path.Combine(gameDirectory, "BepInEx", "plugins-disabled");

    public Task<IReadOnlyList<InstalledMod>> ScanAsync(string gameDirectory, CancellationToken cancellationToken = default) =>
        Task.Run(() => Scan(gameDirectory), cancellationToken);

    private static IReadOnlyList<InstalledMod> Scan(string gameDirectory)
    {
        var mods = new List<InstalledMod>();
        ScanDirectory(GetPluginsDirectory(gameDirectory), enabled: true, mods);
        ScanDirectory(GetDisabledPluginsDirectory(gameDirectory), enabled: false, mods);
        mods.Sort((left, right) => string.CompareOrdinal(left.Id, right.Id));
        return mods;
    }

    private static void ScanDirectory(string directory, bool enabled, List<InstalledMod> mods)
    {
        if (!Directory.Exists(directory))
        {
            return;
        }

        foreach (DirectoryInfo info in SafeGetDirectories(directory))
        {
            // Dot-prefixed entries are manager-internal (staging), not mods.
            if (info.Name.Length > 0 && info.Name[0] == '.')
            {
                continue;
            }

            ModManifest? manifest = TryReadManifest(Path.Combine(info.FullName, "manifest.json"));
            if (manifest != null)
            {
                mods.Add(new InstalledMod
                {
                    Id = manifest.Id,
                    InstallPath = info.FullName,
                    Manifest = manifest,
                    Name = manifest.Name,
                    Version = manifest.Version,
                    IsEnabled = enabled,
                    IsUnindexed = false,
                    IsFile = false,
                });
                continue;
            }

            mods.Add(new InstalledMod
            {
                Id = info.Name,
                InstallPath = info.FullName,
                IsEnabled = enabled,
                IsUnindexed = true,
                IsFile = false,
            });
        }

        foreach (string file in SafeGetFiles(directory, "*.dll"))
        {
            mods.Add(new InstalledMod
            {
                Id = Path.GetFileNameWithoutExtension(file),
                InstallPath = file,
                IsEnabled = enabled,
                IsUnindexed = true,
                IsFile = true,
            });
        }
    }

    private static ModManifest? TryReadManifest(string manifestPath)
    {
        try
        {
            if (!File.Exists(manifestPath))
            {
                return null;
            }

            return ModDbJson.DeserializeModManifest(File.ReadAllText(manifestPath));
        }
        catch (Exception ex) when (ex is ModDbJsonException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static IEnumerable<DirectoryInfo> SafeGetDirectories(string directory)
    {
        try
        {
            return new DirectoryInfo(directory).GetDirectories().ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    private static IEnumerable<string> SafeGetFiles(string directory, string searchPattern)
    {
        try
        {
            return Directory.GetFiles(directory, searchPattern).ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }
}