using System.Globalization;

namespace Manager.Core;

public enum GameStore
{
    Steam,
    Gog,
    Manual,
}

public enum GamePlatform
{
    WindowsNative,
    LinuxProton,
    Unknown,
}

public sealed record GameInstall
{
    public required string Path { get; init; }

    public required GameStore Store { get; init; }

    public string? SteamBuildId { get; init; }

    public required GamePlatform Platform { get; init; }
}

public interface IGameLocator
{
    Task<IReadOnlyList<GameInstall>> FindAsync(CancellationToken cancellationToken = default);

    GameInstall? ValidateManualInstall(string path);
}

public sealed class GameLocator : IGameLocator
{
    public const int SteamAppId = 2313700;
    public const string GameExeName = "CONSTANCE.exe";
    public const string GameDataFolderName = "CONSTANCE_Data";

    private const string SteamRegistryKey = @"Software\Valve\Steam";
    private const string SteamRegistryWowKey = @"SOFTWARE\WOW6432Node\Valve\Steam";
    private const string GogGamesRegistryKey = @"SOFTWARE\WOW6432Node\GOG.com\Games";
    private const string GogGameName = "Constance";

    private const string DefaultInstallFolderName = "Constance";

    private readonly IRegistryReader _registry;
    private readonly IReadOnlyList<string> _commonLocations;

    public GameLocator(IRegistryReader? registryReader = null, IReadOnlyList<string>? commonLocations = null)
    {
        _registry = registryReader ?? new WindowsRegistryReader();
        _commonLocations = commonLocations ?? [];
    }

    public static IReadOnlyList<string> DefaultCommonLocations()
    {
        var locations = new List<string>();
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

        if (OperatingSystem.IsWindows())
        {
            var roots = new List<string>();
            foreach (Environment.SpecialFolder folder in new[]
                     {
                         Environment.SpecialFolder.ProgramFilesX86,
                         Environment.SpecialFolder.ProgramFiles,
                     })
            {
                string path = Environment.GetFolderPath(folder);
                if (!string.IsNullOrEmpty(path))
                {
                    roots.Add(path);
                }
            }

            foreach (string root in roots)
            {
                locations.Add(Path.Combine(root, "Steam", "steamapps", "common", DefaultInstallFolderName));
                locations.Add(Path.Combine(root, "GOG Galaxy", "Games", DefaultInstallFolderName));
            }

            try
            {
                foreach (DriveInfo drive in DriveInfo.GetDrives())
                {
                    if (drive.DriveType != DriveType.Fixed || !drive.IsReady)
                    {
                        continue;
                    }

                    string driveRoot = drive.RootDirectory.FullName;
                    locations.Add(Path.Combine(driveRoot, "SteamLibrary", "steamapps", "common", DefaultInstallFolderName));
                    locations.Add(Path.Combine(driveRoot, "Steam", "steamapps", "common", DefaultInstallFolderName));
                    locations.Add(Path.Combine(driveRoot, "GOG Games", DefaultInstallFolderName));
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }
        else
        {
            foreach (string steamRoot in new[]
                     {
                         Path.Combine(home, ".steam", "steam"),
                         Path.Combine(home, ".local", "share", "Steam"),
                         Path.Combine(home, ".var", "app", "com.valvesoftware.Steam", ".local", "share", "Steam"),
                         Path.Combine(home, "snap", "steam", "common", ".local", "share", "Steam"),
                     })
            {
                locations.Add(Path.Combine(steamRoot, "steamapps", "common", DefaultInstallFolderName));
            }

            locations.Add(Path.Combine(home, "GOG Games", DefaultInstallFolderName));
            locations.Add(Path.Combine(home, "Games", DefaultInstallFolderName));
        }

        return locations;
    }

    public Task<IReadOnlyList<GameInstall>> FindAsync(CancellationToken cancellationToken = default) =>
        Task.Run(() => FindCore(), cancellationToken);

    public GameInstall? ValidateManualInstall(string path) => ValidateGameDirectory(path);

    private IReadOnlyList<GameInstall> FindCore()
    {
        var installs = new List<GameInstall>();
        var seen = new HashSet<string>(PathComparer);

        foreach (string steamRoot in GetCandidateSteamRoots())
        {
            foreach (string libraryRoot in EnumerateLibraryRoots(steamRoot))
            {
                string manifestPath = Path.Combine(
                    libraryRoot,
                    "steamapps",
                    $"appmanifest_{SteamAppId}.acf");
                GameInstall? install = File.Exists(manifestPath)
                    ? TryReadSteamManifest(manifestPath, libraryRoot)
                    : null;
                install ??= TryReadDefaultSteamFolder(libraryRoot);
                if (install != null && seen.Add(install.Path))
                {
                    installs.Add(install);
                }
            }
        }

        if (_registry.IsAvailable)
        {
            foreach (GameInstall install in FindGogInstalls())
            {
                if (seen.Add(install.Path))
                {
                    installs.Add(install);
                }
            }
        }

        foreach (string location in _commonLocations)
        {
            GameInstall? install = ValidateGameDirectory(location);
            if (install != null && seen.Add(install.Path))
            {
                installs.Add(install with { Store = InferStore(install.Path) });
            }
        }

        return installs;
    }

    private static GameStore InferStore(string path)
    {
        if (path.Contains("steamapps", StringComparison.OrdinalIgnoreCase))
        {
            return GameStore.Steam;
        }

        return path.Contains("GOG", StringComparison.OrdinalIgnoreCase) ? GameStore.Gog : GameStore.Manual;
    }

    private static GameInstall? TryReadDefaultSteamFolder(string libraryRoot)
    {
        GameInstall? validated = ValidateGameDirectory(
            Path.Combine(libraryRoot, "steamapps", "common", DefaultInstallFolderName));
        return validated == null
            ? null
            : validated with { Store = GameStore.Steam, Platform = SteamPlatform(libraryRoot) };
    }

    private IEnumerable<string> GetCandidateSteamRoots()
    {
        var roots = new List<string>();

        if (_registry.IsAvailable)
        {
            string? steamPath = _registry.ReadString(
                RegistryHiveTarget.HkCurrentUser,
                SteamRegistryKey,
                "SteamPath");
            if (!string.IsNullOrWhiteSpace(steamPath) && Directory.Exists(steamPath))
            {
                roots.Add(steamPath!);
            }

            string? wowSteamPath = _registry.ReadString(
                RegistryHiveTarget.HkLocalMachine,
                SteamRegistryWowKey,
                "InstallPath");
            if (!string.IsNullOrWhiteSpace(wowSteamPath) && Directory.Exists(wowSteamPath))
            {
                roots.Add(wowSteamPath!);
            }
        }

        if (!OperatingSystem.IsWindows())
        {
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            roots.Add(Path.Combine(home, ".steam", "steam"));
            roots.Add(Path.Combine(home, ".local", "share", "Steam"));
            roots.Add(Path.Combine(home, ".var", "app", "com.valvesoftware.Steam", ".local", "share", "Steam"));
            roots.Add(Path.Combine(home, "snap", "steam", "common", ".local", "share", "Steam"));
        }

        return roots
            .Select(CanonicalizePath)
            .Where(Directory.Exists)
            .Distinct(PathComparer)
            .ToList();
    }

    private static List<string> EnumerateLibraryRoots(string steamRoot)
    {
        var roots = new List<string> { steamRoot };

        string vdfPath = Path.Combine(steamRoot, "steamapps", "libraryfolders.vdf");
        if (!File.Exists(vdfPath))
        {
            return roots;
        }

        try
        {
            VdfNode root = VdfParser.Parse(File.ReadAllText(vdfPath));
            VdfNode? folders = root["libraryfolders"];
            if (folders != null)
            {
                foreach (VdfNode child in folders.Children.Values)
                {
                    // New format nests the path under "path"; older files store it as the direct value.
                    string? path = child["path"]?.Value ?? child.Value;
                    if (!string.IsNullOrWhiteSpace(path))
                    {
                        roots.Add(path!);
                    }
                }
            }
        }
        catch (Exception ex) when (ex is FormatException or IOException or UnauthorizedAccessException)
        {
        }

        return roots.Select(CanonicalizePath).Distinct(PathComparer).ToList();
    }

    private static GameInstall? TryReadSteamManifest(string manifestPath, string libraryRoot)
    {
        try
        {
            VdfNode root = VdfParser.Parse(File.ReadAllText(manifestPath));
            VdfNode? status = root["AppState"];
            string? installDir = status?.GetString("installdir");
            if (string.IsNullOrWhiteSpace(installDir))
            {
                return null;
            }

            string gameDirectory = Path.Combine(libraryRoot, "steamapps", "common", installDir!);
            GameInstall? validated = ValidateGameDirectory(gameDirectory);
            if (validated == null)
            {
                return null;
            }

            return validated with
            {
                Store = GameStore.Steam,
                SteamBuildId = status!.GetString("buildid"),
                Platform = SteamPlatform(libraryRoot),
            };
        }
        catch (Exception ex) when (ex is FormatException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static GamePlatform SteamPlatform(string libraryRoot)
    {
        if (!OperatingSystem.IsLinux())
        {
            return CurrentPlatform;
        }

        // On Linux a Proton install is only confirmed by its compatdata folder.
        string compatData = Path.Combine(
            libraryRoot,
            "steamapps",
            "compatdata",
            SteamAppId.ToString(CultureInfo.InvariantCulture));
        return Directory.Exists(compatData)
            ? GamePlatform.LinuxProton
            : GamePlatform.Unknown;
    }

    private IEnumerable<GameInstall> FindGogInstalls()
    {
        foreach (string subKeyName in _registry.EnumerateSubKeyNames(RegistryHiveTarget.HkLocalMachine, GogGamesRegistryKey))
        {
            string subKeyPath = GogGamesRegistryKey + "\\" + subKeyName;
            string? gameName = _registry.ReadString(RegistryHiveTarget.HkLocalMachine, subKeyPath, "gameName");
            if (gameName is null ||
                !string.Equals(gameName.Trim(), GogGameName, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            string? installDirectory = ResolveGogInstallDirectory(subKeyPath);
            GameInstall? validated = ValidateGameDirectory(installDirectory);
            if (validated != null)
            {
                yield return validated with { Store = GameStore.Gog, SteamBuildId = null };
            }
        }
    }

    private string? ResolveGogInstallDirectory(string subKeyPath)
    {
        string? exe = _registry.ReadString(RegistryHiveTarget.HkLocalMachine, subKeyPath, "EXE");
        if (!string.IsNullOrWhiteSpace(exe))
        {
            return Path.GetDirectoryName(exe);
        }

        return _registry.ReadString(RegistryHiveTarget.HkLocalMachine, subKeyPath, "InstallDir")
            ?? _registry.ReadString(RegistryHiveTarget.HkLocalMachine, subKeyPath, "INSTALLDIR");
    }

    private static GameInstall? ValidateGameDirectory(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path))
        {
            return null;
        }

        if (!ExistsCaseInsensitive(path, GameExeName) ||
            !Directory.Exists(FindCaseInsensitiveDirectory(path, GameDataFolderName)))
        {
            return null;
        }

        return new GameInstall
        {
            Path = CanonicalizePath(path),
            Store = GameStore.Manual,
            Platform = CurrentPlatform,
        };
    }

    private static StringComparer PathComparer =>
        OperatingSystem.IsWindows()
            ? StringComparer.OrdinalIgnoreCase
            : StringComparer.Ordinal;

    private static string CanonicalizePath(string path)
    {
        try
        {
            string fullPath = Path.GetFullPath(path);
            string? resolved = new DirectoryInfo(fullPath).ResolveLinkTarget(returnFinalTarget: true)?.FullName;
            return TrimTrailingSeparator(resolved ?? fullPath);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or IOException or UnauthorizedAccessException)
        {
            return path;
        }
    }

    private static string TrimTrailingSeparator(string path)
    {
        if (path.Length == 0)
        {
            return path;
        }

        string trimmed = path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return trimmed.Length == 0 || trimmed[^1] == ':'
            ? path
            : trimmed;
    }

    private static GamePlatform CurrentPlatform =>
        OperatingSystem.IsWindows()
            ? GamePlatform.WindowsNative
            : OperatingSystem.IsLinux()
                ? GamePlatform.LinuxProton
                : GamePlatform.Unknown;

    private static bool ExistsCaseInsensitive(string directory, string fileName) =>
        FindCaseInsensitiveFile(directory, fileName) != null;

    private static string? FindCaseInsensitiveFile(string directory, string fileName)
    {
        try
        {
            foreach (string file in Directory.EnumerateFiles(directory))
            {
                if (string.Equals(Path.GetFileName(file), fileName, StringComparison.OrdinalIgnoreCase))
                {
                    return file;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }

        return null;
    }

    private static string? FindCaseInsensitiveDirectory(string directory, string folderName)
    {
        try
        {
            foreach (string subDirectory in Directory.EnumerateDirectories(directory))
            {
                if (string.Equals(Path.GetFileName(subDirectory), folderName, StringComparison.OrdinalIgnoreCase))
                {
                    return subDirectory;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }

        return null;
    }
}