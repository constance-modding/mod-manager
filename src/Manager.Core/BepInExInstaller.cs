using System.Diagnostics;
using System.Reflection;
using ModDb.Models;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Manager.Core;

public sealed record BepInExStatus
{
    public bool IsInstalled { get; init; }

    public string? Version { get; init; }

    public bool HasWinhttpDll { get; init; }

    public bool HasDoorstopConfig { get; init; }

    public bool HasCoreAssembly { get; init; }
}

public sealed record BepInExInstallResult
{
    public bool Success { get; init; }

    public string? Version { get; init; }

    public string? Error { get; init; }

    // Proton needs this launch option so winhttp.dll loads as a native override.
    public string? LaunchOptionHint { get; init; }
}

public interface IBepInExInstaller
{
    BepInExStatus Detect(string gameDirectory);

    bool IsVersionCurrent(BepInExStatus status, DatabaseMod entry);

    Task<BepInExInstallResult> InstallAsync(
        string gameDirectory,
        DatabaseMod entry,
        IProgress<string>? progress = null,
        CancellationToken cancellationToken = default);

    Task<BepInExInstallResult> InstallAsync(
        GameInstall install,
        DatabaseMod entry,
        IProgress<string>? progress = null,
        CancellationToken cancellationToken = default);

    string? GetLaunchOptionHint(GamePlatform platform);
}

public sealed class BepInExInstaller : IBepInExInstaller
{
    public const string ProtonLaunchOption = "WINEDLLOVERRIDES=\"winhttp=n,b\" %command%";

    private readonly HttpClient _http;
    private readonly IAppPaths _paths;
    private readonly ILogger<BepInExInstaller> _logger;
    private readonly IGameMutationLock _mutationLock;
    private readonly bool _allowLocalPackages;

    public BepInExInstaller(
        HttpClient httpClient,
        IAppPaths paths,
        ILogger<BepInExInstaller>? logger = null,
        IGameMutationLock? gameMutationLock = null,
        bool allowLocalPackages = false)
    {
        _http = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
        _paths = paths ?? throw new ArgumentNullException(nameof(paths));
        _logger = logger ?? NullLogger<BepInExInstaller>.Instance;
        _mutationLock = gameMutationLock ?? GameMutationLock.Shared;
        _allowLocalPackages = allowLocalPackages;
    }

    public BepInExStatus Detect(string gameDirectory)
    {
        if (string.IsNullOrWhiteSpace(gameDirectory) || !Directory.Exists(gameDirectory))
        {
            return new BepInExStatus();
        }

        bool hasWinhttp = File.Exists(Path.Combine(gameDirectory, "winhttp.dll"));
        bool hasDoorstop = File.Exists(Path.Combine(gameDirectory, "doorstop_config.ini"));
        string coreAssemblyPath = Path.Combine(gameDirectory, "BepInEx", "core", "BepInEx.dll");
        bool hasCore = File.Exists(coreAssemblyPath);

        return new BepInExStatus
        {
            IsInstalled = hasWinhttp && hasDoorstop && hasCore,
            Version = hasCore ? ReadAssemblyVersion(coreAssemblyPath) : null,
            HasWinhttpDll = hasWinhttp,
            HasDoorstopConfig = hasDoorstop,
            HasCoreAssembly = hasCore,
        };
    }

    public bool IsVersionCurrent(BepInExStatus status, DatabaseMod entry)
    {
        ArgumentNullException.ThrowIfNull(status);
        ArgumentNullException.ThrowIfNull(entry);

        if (!status.IsInstalled || string.IsNullOrWhiteSpace(status.Version))
        {
            return false;
        }

        string? targetVersion = GetTargetVersion(entry);
        return targetVersion == null || AreBepInExVersionsEqual(status.Version, targetVersion);
    }

    public Task<BepInExInstallResult> InstallAsync(
        string gameDirectory,
        DatabaseMod entry,
        IProgress<string>? progress = null,
        CancellationToken cancellationToken = default) =>
        InstallAsync(
            new GameInstall
            {
                Path = gameDirectory,
                Store = GameStore.Manual,
                Platform = CurrentPlatform,
            },
            entry,
            progress,
            cancellationToken);

    public async Task<BepInExInstallResult> InstallAsync(
        GameInstall install,
        DatabaseMod entry,
        IProgress<string>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(install);
        ArgumentNullException.ThrowIfNull(entry);

        string gameDirectory = install.Path;
        if (string.IsNullOrWhiteSpace(gameDirectory) || !Directory.Exists(gameDirectory))
        {
            return Fail("The game directory was not found.");
        }

        if (GameProcess.IsRunning(gameDirectory))
        {
            return Fail("Close the game before installing BepInEx.");
        }

        string? targetVersion = GetTargetVersion(entry);
        if (targetVersion == null)
        {
            return Fail($"'{entry.Id}' has no installable version in the index.");
        }

        DatabaseModVersion version = entry.Versions.First(candidate =>
            string.Equals(candidate.Version, targetVersion, StringComparison.Ordinal));

        if (!PackageSource.IsValidSha256(version.Sha256))
        {
            return Fail($"The BepInEx package entry for {targetVersion} has an invalid SHA-256 checksum.");
        }

        if (string.IsNullOrWhiteSpace(version.Url))
        {
            return Fail($"The BepInEx package entry for {targetVersion} has no download URL.");
        }

        await using IGameMutationLease lease = await _mutationLock.AcquireAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            progress?.Report($"Downloading BepInEx {targetVersion}...");
            string zipPath = await PackageCache.EnsureCachedAsync(
                version.Url,
                version.Sha256,
                version.Size,
                _http,
                _paths.ZipsCacheDirectory,
                _allowLocalPackages,
                downloadProgress: null,
                cancellationToken).ConfigureAwait(false);

            progress?.Report("Extracting BepInEx...");
            await Task.Run(() => MergeIntoGameRoot(zipPath, gameDirectory, cancellationToken), cancellationToken)
                .ConfigureAwait(false);

            BepInExStatus status = Detect(gameDirectory);
            progress?.Report($"BepInEx {status.Version ?? targetVersion} installed.");
            return new BepInExInstallResult
            {
                Success = true,
                Version = status.Version,
                LaunchOptionHint = GetLaunchOptionHint(install.Platform),
            };
        }
        catch (Exception ex) when (IsRecoverable(ex, cancellationToken))
        {
            _logger.LogWarning(ex, "Installing BepInEx {Version} failed.", targetVersion);
            return Fail(DescribeFailure(ex, cancellationToken));
        }
    }

    public string? GetLaunchOptionHint(GamePlatform platform) =>
        platform == GamePlatform.LinuxProton ? ProtonLaunchOption : null;

    private static GamePlatform CurrentPlatform =>
        OperatingSystem.IsWindows()
            ? GamePlatform.WindowsNative
            : OperatingSystem.IsLinux()
                ? GamePlatform.LinuxProton
                : GamePlatform.Unknown;

    // File-level merge: never delete the game's BepInEx tree, only replace the files the zip carries.
    private static void MergeIntoGameRoot(string zipPath, string gameDirectory, CancellationToken cancellationToken)
    {
        string stagingDirectory = Path.Combine(gameDirectory, ".bepinex-staging-" + Guid.NewGuid().ToString("N"));
        try
        {
            SafeZipExtractor.Extract(zipPath, stagingDirectory, cancellationToken);
            ValidateStaging(stagingDirectory);

            string backupDirectory = Path.Combine(gameDirectory, ".cmm-bepinex-backup-" + Guid.NewGuid().ToString("N"));
            var createdTargets = new List<string>();
            var backedUp = new List<(string BackupPath, string TargetPath)>();

            try
            {
                MergeStagedFiles(stagingDirectory, gameDirectory, backupDirectory, createdTargets, backedUp, cancellationToken);
            }
            catch
            {
                RollbackMerge(createdTargets, backedUp, backupDirectory);
                throw;
            }

            GameFileOps.TryDeleteDirectory(backupDirectory);
        }
        finally
        {
            GameFileOps.TryDeleteDirectory(stagingDirectory);
        }
    }

    private static void ValidateStaging(string stagingDirectory)
    {
        if (!File.Exists(Path.Combine(stagingDirectory, "winhttp.dll")) ||
            !File.Exists(Path.Combine(stagingDirectory, "doorstop_config.ini")) ||
            !File.Exists(Path.Combine(stagingDirectory, "BepInEx", "core", "BepInEx.dll")))
        {
            throw new InvalidDataException(
                "The BepInEx package is missing winhttp.dll, doorstop_config.ini or BepInEx/core/BepInEx.dll.");
        }
    }

    private static void MergeStagedFiles(
        string stagingDirectory,
        string gameDirectory,
        string backupDirectory,
        List<string> createdTargets,
        List<(string BackupPath, string TargetPath)> backedUp,
        CancellationToken cancellationToken)
    {
        foreach (string stagedFile in Directory.EnumerateFiles(stagingDirectory, "*", SearchOption.AllDirectories).ToList())
        {
            cancellationToken.ThrowIfCancellationRequested();

            string relative = Path.GetRelativePath(stagingDirectory, stagedFile);
            string target = Path.Combine(gameDirectory, relative);

            string? targetParent = Path.GetDirectoryName(target);
            if (!string.IsNullOrEmpty(targetParent))
            {
                Directory.CreateDirectory(targetParent);
            }

            if (File.Exists(target))
            {
                string backupPath = Path.Combine(backupDirectory, relative);
                string? backupParent = Path.GetDirectoryName(backupPath);
                if (!string.IsNullOrEmpty(backupParent))
                {
                    Directory.CreateDirectory(backupParent);
                }

                File.Move(target, backupPath);
                backedUp.Add((backupPath, target));
            }
            else
            {
                createdTargets.Add(target);
            }

            File.Move(stagedFile, target);
        }
    }

    private static void RollbackMerge(
        List<string> createdTargets,
        List<(string BackupPath, string TargetPath)> backedUp,
        string backupDirectory)
    {
        foreach (string target in createdTargets)
        {
            GameFileOps.TryDeleteFile(target);
        }

        foreach ((string backupPath, string targetPath) in backedUp)
        {
            try
            {
                string? parent = Path.GetDirectoryName(targetPath);
                if (!string.IsNullOrEmpty(parent))
                {
                    Directory.CreateDirectory(parent);
                }

                if (!File.Exists(targetPath) && File.Exists(backupPath))
                {
                    File.Move(backupPath, targetPath);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }

        GameFileOps.TryDeleteDirectory(backupDirectory);
    }

    private static string? GetTargetVersion(DatabaseMod entry)
    {
        string? best = null;
        SemVersion? bestSem = null;
        foreach (DatabaseModVersion version in entry.Versions)
        {
            if (!SemVersion.TryParse(version.Version, out SemVersion? semVersion))
            {
                continue;
            }

            if (bestSem == null || VersionOrdering.Compare(semVersion!, bestSem) > 0)
            {
                bestSem = semVersion;
                best = version.Version;
            }
        }

        return best;
    }

    private static bool AreBepInExVersionsEqual(string installedVersion, string databaseVersion) =>
        TryParseBepInExVersion(installedVersion, out BepInExVersion installed) &&
        TryParseBepInExVersion(databaseVersion, out BepInExVersion database) &&
        installed.Major == database.Major &&
        installed.Minor == database.Minor &&
        installed.Patch == database.Patch &&
        string.Equals(installed.Build, database.Build, StringComparison.Ordinal);

    private static bool TryParseBepInExVersion(string version, out BepInExVersion result)
    {
        result = default;
        if (string.IsNullOrWhiteSpace(version))
        {
            return false;
        }

        if (version.Contains('+', StringComparison.Ordinal) && SemVersion.TryParse(version, out SemVersion? semVersion))
        {
            result = new BepInExVersion(semVersion!.Major, semVersion.Minor, semVersion.Patch, semVersion.BuildMetadata);
            return true;
        }

        string[] parts = version.Split('+')[0].Split('.');
        if (parts.Length < 3 || parts.Length > 4)
        {
            return false;
        }

        if (!int.TryParse(parts[0], out int major) ||
            !int.TryParse(parts[1], out int minor) ||
            !int.TryParse(parts[2], out int patch))
        {
            return false;
        }

        result = new BepInExVersion(major, minor, patch, parts.Length == 4 ? parts[3] : null);
        return true;
    }

    private static string? ReadAssemblyVersion(string assemblyPath)
    {
        if (OperatingSystem.IsWindows())
        {
            try
            {
                string? fileVersion = FileVersionInfo.GetVersionInfo(assemblyPath).FileVersion;
                if (!string.IsNullOrWhiteSpace(fileVersion))
                {
                    return fileVersion;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or BadImageFormatException)
            {
            }
        }

        try
        {
            return AssemblyName.GetAssemblyName(assemblyPath).Version?.ToString();
        }
        catch (Exception ex) when (ex is BadImageFormatException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static bool IsRecoverable(Exception exception, CancellationToken cancellationToken) =>
        exception is InvalidDataException or IOException or HttpRequestException or UnauthorizedAccessException
            or ArgumentException or UriFormatException or NotSupportedException or InvalidOperationException
            || (exception is OperationCanceledException && !cancellationToken.IsCancellationRequested);

    private static string DescribeFailure(Exception exception, CancellationToken cancellationToken) =>
        exception is OperationCanceledException && !cancellationToken.IsCancellationRequested
            ? "The download timed out."
            : exception.Message;

    private static BepInExInstallResult Fail(string error) => new() { Success = false, Error = error };

    private readonly record struct BepInExVersion(int Major, int Minor, int Patch, string? Build);
}
