namespace Manager.Core;

public interface IAppPaths
{
    string DataDirectory { get; }

    string DatabaseCacheDirectory { get; }

    string ZipsCacheDirectory { get; }

    string ThemeCacheDirectory { get; }

    string SettingsFilePath { get; }

    void EnsureDirectories();
}

public sealed class AppPaths : IAppPaths
{
    public const string AppFolderName = "ConstanceModManager";

    public AppPaths(string? dataDirectoryOverride = null)
    {
        DataDirectory = dataDirectoryOverride ?? GetDefaultDataDirectory();
        DatabaseCacheDirectory = Path.Combine(DataDirectory, "database");
        ZipsCacheDirectory = Path.Combine(DataDirectory, "zips");
        ThemeCacheDirectory = Path.Combine(DataDirectory, "theme");
        SettingsFilePath = Path.Combine(DataDirectory, "settings.json");
    }

    public string DataDirectory { get; }

    public string DatabaseCacheDirectory { get; }

    public string ZipsCacheDirectory { get; }

    public string ThemeCacheDirectory { get; }

    public string SettingsFilePath { get; }

    public void EnsureDirectories()
    {
        Directory.CreateDirectory(DataDirectory);
        Directory.CreateDirectory(DatabaseCacheDirectory);
        Directory.CreateDirectory(ZipsCacheDirectory);
        Directory.CreateDirectory(ThemeCacheDirectory);
    }

    private static string GetDefaultDataDirectory()
    {
        if (OperatingSystem.IsWindows())
        {
            return Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                AppFolderName);
        }

        string? xdgDataHome = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
        string baseDirectory = !string.IsNullOrWhiteSpace(xdgDataHome)
            ? xdgDataHome!
            : Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                ".local",
                "share");
        return Path.Combine(baseDirectory, AppFolderName);
    }
}