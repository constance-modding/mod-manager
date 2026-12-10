using System.Diagnostics.CodeAnalysis;
using ModDb.Models;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Manager.Core;

public sealed record ModOperationProgress(string ModId, string Message, double? Fraction = null);

public sealed record ModOperationResult
{
    public bool Success { get; init; }

    public string? Error { get; init; }

    public IReadOnlyList<string> Warnings { get; init; } = [];

    public IReadOnlyList<string> Dependents { get; init; } = [];

    public IReadOnlyList<string> CompletedModIds { get; init; } = [];

    public IReadOnlyList<string> RolledBackModIds { get; init; } = [];
}

public sealed record ModUpdate(string ModId, string InstalledVersion, string TargetVersion);

public sealed record UpdateCheckResult
{
    public IReadOnlyList<ModUpdate> Updates { get; init; } = [];

    public IReadOnlyList<string> Warnings { get; init; } = [];
}

public interface IInstallService
{
    Task<ModOperationResult> InstallPlanAsync(
        ResolutionPlan plan,
        ModDatabase database,
        string gameDirectory,
        IProgress<ModOperationProgress>? progress = null,
        CancellationToken cancellationToken = default);

    Task<ModOperationResult> InstallPlanAsync(
        ResolutionPlan plan,
        ModDatabase database,
        GameInstall install,
        IProgress<ModOperationProgress>? progress = null,
        CancellationToken cancellationToken = default);

    Task<ModOperationResult> InstallModsAsync(
        IReadOnlyList<ModRequest> requests,
        GameInstall install,
        ModDatabase database,
        IProgress<ModOperationProgress>? progress = null,
        CancellationToken cancellationToken = default);

    Task<ModOperationResult> InstallModsAsync(
        IReadOnlyList<ModRequest> requests,
        string gameDirectory,
        ModDatabase database,
        IProgress<ModOperationProgress>? progress = null,
        CancellationToken cancellationToken = default);

    Task<ModOperationResult> UninstallAsync(
        string modId,
        string gameDirectory,
        bool force = false,
        CancellationToken cancellationToken = default);

    Task<ModOperationResult> SetEnabledAsync(
        string modId,
        string gameDirectory,
        bool enabled,
        CancellationToken cancellationToken = default);

    Task<UpdateCheckResult> CheckForUpdatesAsync(
        string gameDirectory,
        ModDatabase database,
        string? gameVersion = null,
        CancellationToken cancellationToken = default);

    Task<ModOperationResult> UpdateAllAsync(
        string gameDirectory,
        ModDatabase database,
        string? gameVersion = null,
        IProgress<ModOperationProgress>? progress = null,
        CancellationToken cancellationToken = default);

    Task<ModOperationResult> InstallLocalFileAsync(
        string filePath,
        string gameDirectory,
        CancellationToken cancellationToken = default,
        ModDatabase? database = null);
}

public sealed class InstallService : IInstallService
{
    private readonly IInstalledModScanner _scanner;
    private readonly IAppPaths _paths;
    private readonly HttpClient _http;
    private readonly ILogger<InstallService> _logger;
    private readonly IGameMutationLock _mutationLock;
    private readonly IDependencyResolver _resolver;
    private readonly bool _allowLocalPackages;

    public InstallService(
        IInstalledModScanner scanner,
        IAppPaths paths,
        HttpClient httpClient,
        ILogger<InstallService>? logger = null,
        IGameMutationLock? gameMutationLock = null,
        IDependencyResolver? dependencyResolver = null,
        bool allowLocalPackages = false)
    {
        _scanner = scanner ?? throw new ArgumentNullException(nameof(scanner));
        _paths = paths ?? throw new ArgumentNullException(nameof(paths));
        _http = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
        _logger = logger ?? NullLogger<InstallService>.Instance;
        _mutationLock = gameMutationLock ?? GameMutationLock.Shared;
        _resolver = dependencyResolver ?? new DependencyResolver();
        _allowLocalPackages = allowLocalPackages;
    }

    public Task<ModOperationResult> InstallPlanAsync(
        ResolutionPlan plan,
        ModDatabase database,
        string gameDirectory,
        IProgress<ModOperationProgress>? progress = null,
        CancellationToken cancellationToken = default) =>
        InstallPlanAsync(plan, database, ToInstall(gameDirectory), progress, cancellationToken);

    public async Task<ModOperationResult> InstallPlanAsync(
        ResolutionPlan plan,
        ModDatabase database,
        GameInstall install,
        IProgress<ModOperationProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(database);
        ArgumentNullException.ThrowIfNull(install);

        string gameDirectory = install.Path;
        if (string.IsNullOrWhiteSpace(gameDirectory) || !Directory.Exists(gameDirectory))
        {
            return Fail("The game directory was not found.");
        }

        if (!plan.Success)
        {
            return Fail(plan.Error ?? "The install plan is invalid.");
        }

        foreach (PlannedMod operation in plan.Operations)
        {
            if (!ManifestValidator.IsValidId(operation.ModId))
            {
                return Fail($"'{operation.ModId}' is not a valid mod id.");
            }
        }

        await using IGameMutationLease lease = await _mutationLock.AcquireAsync(cancellationToken).ConfigureAwait(false);
        return await InstallPlanCoreAsync(plan, database, gameDirectory, progress, cancellationToken).ConfigureAwait(false);
    }

    public Task<ModOperationResult> InstallModsAsync(
        IReadOnlyList<ModRequest> requests,
        string gameDirectory,
        ModDatabase database,
        IProgress<ModOperationProgress>? progress = null,
        CancellationToken cancellationToken = default) =>
        InstallModsAsync(requests, ToInstall(gameDirectory), database, progress, cancellationToken);

    public async Task<ModOperationResult> InstallModsAsync(
        IReadOnlyList<ModRequest> requests,
        GameInstall install,
        ModDatabase database,
        IProgress<ModOperationProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(requests);
        ArgumentNullException.ThrowIfNull(database);
        ArgumentNullException.ThrowIfNull(install);

        string gameDirectory = install.Path;
        if (string.IsNullOrWhiteSpace(gameDirectory) || !Directory.Exists(gameDirectory))
        {
            return Fail("The game directory was not found.");
        }

        await using IGameMutationLease lease = await _mutationLock.AcquireAsync(cancellationToken).ConfigureAwait(false);

        if (GameProcess.IsRunning(gameDirectory))
        {
            return Fail("Close the game before installing mods.");
        }

        IReadOnlyList<InstalledMod> installed =
            await _scanner.ScanAsync(gameDirectory, cancellationToken).ConfigureAwait(false);

        ResolutionPlan plan = _resolver.Resolve(new ResolutionRequest
        {
            Requests = requests,
            Database = database,
            InstalledMods = installed,
        });
        if (!plan.Success)
        {
            return Fail(plan.Error ?? "The install plan is invalid.");
        }

        return await InstallPlanCoreAsync(plan, database, gameDirectory, progress, cancellationToken).ConfigureAwait(false);
    }

    public async Task<ModOperationResult> UninstallAsync(
        string modId,
        string gameDirectory,
        bool force = false,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(modId))
        {
            return Fail("The mod id is required.");
        }

        if (string.IsNullOrWhiteSpace(gameDirectory) || !Directory.Exists(gameDirectory))
        {
            return Fail("The game directory was not found.");
        }

        await using IGameMutationLease lease = await _mutationLock.AcquireAsync(cancellationToken).ConfigureAwait(false);

        if (GameProcess.IsRunning(gameDirectory))
        {
            return Fail("Close the game before uninstalling mods.");
        }

        IReadOnlyList<InstalledMod> installed = await _scanner.ScanAsync(gameDirectory, cancellationToken).ConfigureAwait(false);
        InstalledMod? mod = FindInstalledMod(installed, modId);
        if (mod == null)
        {
            return Fail($"Mod '{modId}' is not installed.");
        }

        List<string> dependents = installed
            .Where(candidate => candidate.Id != modId &&
                candidate.Manifest?.Dependencies.ContainsKey(modId) == true)
            .Select(candidate => candidate.Id)
            .ToList();
        if (dependents.Count > 0 && !force)
        {
            return new ModOperationResult
            {
                Success = false,
                Error = $"Other installed mods depend on '{modId}': {string.Join(", ", dependents)}. " +
                    "Uninstall them first, or force the removal.",
                Dependents = dependents,
            };
        }

        try
        {
            await Task.Run(() => MoveToTrash(gameDirectory, mod.InstallPath), cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Fail($"'{modId}' could not be removed: {ex.Message}");
        }

        return new ModOperationResult { Success = true, Dependents = dependents };
    }

    public async Task<ModOperationResult> SetEnabledAsync(
        string modId,
        string gameDirectory,
        bool enabled,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(modId))
        {
            return Fail("The mod id is required.");
        }

        if (string.IsNullOrWhiteSpace(gameDirectory) || !Directory.Exists(gameDirectory))
        {
            return Fail("The game directory was not found.");
        }

        await using IGameMutationLease lease = await _mutationLock.AcquireAsync(cancellationToken).ConfigureAwait(false);

        if (GameProcess.IsRunning(gameDirectory))
        {
            return Fail("Close the game before changing mod state.");
        }

        IReadOnlyList<InstalledMod> installed = await _scanner.ScanAsync(gameDirectory, cancellationToken).ConfigureAwait(false);
        InstalledMod? mod = FindInstalledMod(installed, modId);
        if (mod == null)
        {
            return Fail($"Mod '{modId}' is not installed.");
        }

        if (mod.IsEnabled == enabled)
        {
            return new ModOperationResult { Success = true };
        }

        var warnings = new List<string>();
        if (enabled)
        {
            CollectEnableWarnings(mod, installed, warnings);
        }
        else
        {
            List<string> dependents = installed
                .Where(candidate => candidate.Id != modId && candidate.IsEnabled &&
                    candidate.Manifest?.Dependencies.ContainsKey(modId) == true)
                .Select(candidate => candidate.Id)
                .ToList();
            if (dependents.Count > 0)
            {
                warnings.Add($"'{modId}' is a dependency of enabled mods: {string.Join(", ", dependents)}.");
            }
        }

        string targetRoot = enabled
            ? InstalledModScanner.GetPluginsDirectory(gameDirectory)
            : InstalledModScanner.GetDisabledPluginsDirectory(gameDirectory);
        string targetPath = Path.Combine(targetRoot, Path.GetFileName(mod.InstallPath));

        try
        {
            await Task.Run(() =>
            {
                Directory.CreateDirectory(targetRoot);
                if (mod.IsFile)
                {
                    File.Move(mod.InstallPath, targetPath, overwrite: false);
                }
                else
                {
                    Directory.Move(mod.InstallPath, targetPath);
                }
            }, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Fail($"'{modId}' could not be {(enabled ? "enabled" : "disabled")}: {ex.Message}");
        }

        return new ModOperationResult { Success = true, Warnings = warnings };
    }

    public async Task<UpdateCheckResult> CheckForUpdatesAsync(
        string gameDirectory,
        ModDatabase database,
        string? gameVersion = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(database);
        if (string.IsNullOrWhiteSpace(gameDirectory) || !Directory.Exists(gameDirectory))
        {
            return new UpdateCheckResult { Warnings = ["The game directory was not found."] };
        }

        IReadOnlyList<InstalledMod> installed = await _scanner.ScanAsync(gameDirectory, cancellationToken).ConfigureAwait(false);

        var warnings = new List<string>();
        SemVersion? gameVersionSem = null;
        if (!string.IsNullOrWhiteSpace(gameVersion))
        {
            if (!GameVersionParser.TryParse(gameVersion, out gameVersionSem))
            {
                warnings.Add($"The game version '{gameVersion}' is not valid; compatibility was not filtered.");
            }
        }

        var updates = new List<ModUpdate>();
        foreach (InstalledMod mod in installed)
        {
            if (mod.IsUnindexed || mod.Manifest == null || string.IsNullOrWhiteSpace(mod.Version))
            {
                continue;
            }

            if (!TryFindDatabaseMod(database, mod.Id, out DatabaseMod? databaseMod))
            {
                continue;
            }

            if (!SemVersion.TryParse(mod.Version, out SemVersion? installedVersion))
            {
                warnings.Add($"The installed version '{mod.Version}' of '{mod.Id}' is not valid SemVer.");
                continue;
            }

            SemVersion? targetSem = null;
            string? targetText = null;
            foreach (DatabaseModVersion version in databaseMod!.Versions)
            {
                if (!SemVersion.TryParse(version.Version, out SemVersion? versionSem))
                {
                    continue;
                }

                // A prerelease is only offered when the installed version is already a prerelease.
                if (versionSem!.PreRelease != null && installedVersion!.PreRelease == null)
                {
                    continue;
                }

                if (gameVersionSem != null && !IsGameVersionCompatible(databaseMod.Id, version, gameVersionSem, warnings))
                {
                    continue;
                }

                if (targetSem == null || VersionOrdering.Compare(versionSem!, targetSem) > 0)
                {
                    targetSem = versionSem;
                    targetText = version.Version;
                }
            }

            if (targetSem != null && targetText != null && VersionOrdering.Compare(targetSem, installedVersion!) > 0)
            {
                updates.Add(new ModUpdate(mod.Id, mod.Version, targetText));
            }
        }

        return new UpdateCheckResult { Updates = updates, Warnings = warnings };
    }

    public async Task<ModOperationResult> UpdateAllAsync(
        string gameDirectory,
        ModDatabase database,
        string? gameVersion = null,
        IProgress<ModOperationProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(database);
        if (string.IsNullOrWhiteSpace(gameDirectory) || !Directory.Exists(gameDirectory))
        {
            return Fail("The game directory was not found.");
        }

        UpdateCheckResult check =
            await CheckForUpdatesAsync(gameDirectory, database, gameVersion, cancellationToken).ConfigureAwait(false);
        if (check.Updates.Count == 0)
        {
            return new ModOperationResult { Success = true, Warnings = check.Warnings };
        }

        await using IGameMutationLease lease = await _mutationLock.AcquireAsync(cancellationToken).ConfigureAwait(false);

        IReadOnlyList<InstalledMod> installed =
            await _scanner.ScanAsync(gameDirectory, cancellationToken).ConfigureAwait(false);

        ResolutionPlan plan = _resolver.Resolve(new ResolutionRequest
        {
            Requests = check.Updates
                .Select(update => new ModRequest(update.ModId, update.TargetVersion))
                .ToList(),
            Database = database,
            InstalledMods = installed,
            GameVersion = gameVersion,
        });
        if (!plan.Success)
        {
            return Fail(plan.Error ?? "The update plan is invalid.");
        }

        ModOperationResult install =
            await InstallPlanCoreAsync(plan, database, gameDirectory, progress, cancellationToken).ConfigureAwait(false);
        if (!install.Success)
        {
            return install;
        }

        return new ModOperationResult
        {
            Success = true,
            Warnings = check.Warnings.Concat(install.Warnings).ToList(),
            CompletedModIds = install.CompletedModIds,
            RolledBackModIds = install.RolledBackModIds,
        };
    }

    public async Task<ModOperationResult> InstallLocalFileAsync(
        string filePath,
        string gameDirectory,
        CancellationToken cancellationToken = default,
        ModDatabase? database = null)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            return Fail($"The local file was not found: {filePath}");
        }

        if (string.IsNullOrWhiteSpace(gameDirectory) || !Directory.Exists(gameDirectory))
        {
            return Fail("The game directory was not found.");
        }

        string extension = Path.GetExtension(filePath).ToLowerInvariant();
        if (extension is not (".zip" or ".dll"))
        {
            return Fail("Only .zip and .dll files can be installed from a local file.");
        }

        await using IGameMutationLease lease = await _mutationLock.AcquireAsync(cancellationToken).ConfigureAwait(false);

        if (GameProcess.IsRunning(gameDirectory))
        {
            return Fail("Close the game before installing local files.");
        }

        IReadOnlyList<InstalledMod> installed = await _scanner.ScanAsync(gameDirectory, cancellationToken).ConfigureAwait(false);

        return extension == ".zip"
            ? await InstallLocalZipAsync(filePath, gameDirectory, installed, database, cancellationToken).ConfigureAwait(false)
            : InstallLocalDll(filePath, gameDirectory, installed);
    }

    private async Task<ModOperationResult> InstallPlanCoreAsync(
        ResolutionPlan plan,
        ModDatabase database,
        string gameDirectory,
        IProgress<ModOperationProgress>? progress,
        CancellationToken cancellationToken)
    {
        if (GameProcess.IsRunning(gameDirectory))
        {
            return Fail("Close the game before installing mods.");
        }

        IReadOnlyList<InstalledMod> installed =
            await _scanner.ScanAsync(gameDirectory, cancellationToken).ConfigureAwait(false);

        string stagingRoot = Path.Combine(InstalledModScanner.GetBepInExDirectory(gameDirectory), ".cmm-staging");
        GameFileOps.TryDeleteDirectory(stagingRoot);

        var stagedMods = new List<StagedMod>();
        foreach (PlannedMod operation in plan.Operations)
        {
            InstalledMod? existing = FindInstalledMod(installed, operation.ModId);
            (StagedMod? staged, string? error) = await StageModAsync(
                database, gameDirectory, stagingRoot, existing, operation, progress, cancellationToken).ConfigureAwait(false);
            if (error != null)
            {
                GameFileOps.TryDeleteDirectory(stagingRoot);
                return Fail(error);
            }

            if (staged != null)
            {
                stagedMods.Add(staged);
            }
        }

        return await CommitPhaseAsync(stagedMods, gameDirectory, stagingRoot, plan.Warnings, progress, cancellationToken)
            .ConfigureAwait(false);
    }

    private async Task<(StagedMod? Staged, string? Error)> StageModAsync(
        ModDatabase database,
        string gameDirectory,
        string stagingRoot,
        InstalledMod? existing,
        PlannedMod operation,
        IProgress<ModOperationProgress>? progress,
        CancellationToken cancellationToken)
    {
        string modId = operation.ModId;

        if (operation.Action == PlannedModAction.Enable)
        {
            return StageEnable(gameDirectory, existing, operation);
        }

        if (!TryFindDatabaseMod(database, modId, out DatabaseMod? mod))
        {
            return (null, $"Mod '{modId}' was not found in the index.");
        }

        if (!TryFindDatabaseVersion(mod!, operation.Version, out DatabaseModVersion? version))
        {
            return (null, $"Version '{operation.Version}' of '{modId}' was not found in the index.");
        }

        if (!PackageSource.IsValidSha256(version!.Sha256))
        {
            return (null, $"The package entry for '{modId}' {operation.Version} has an invalid SHA-256 checksum.");
        }

        if (string.IsNullOrWhiteSpace(version.Url))
        {
            return (null, $"The package entry for '{modId}' {operation.Version} has no download URL.");
        }

        string stagingDirectory = Path.Combine(stagingRoot, modId + "-" + Guid.NewGuid().ToString("N"));
        try
        {
            string downloadMessage = $"Downloading {modId} {operation.Version}...";
            progress?.Report(new ModOperationProgress(modId, downloadMessage));
            string zipPath = await PackageCache.EnsureCachedAsync(
                version.Url,
                version.Sha256,
                version.Size,
                _http,
                _paths.ZipsCacheDirectory,
                _allowLocalPackages,
                new FractionProgress(modId, progress, downloadMessage),
                cancellationToken).ConfigureAwait(false);

            progress?.Report(new ModOperationProgress(modId, "Extracting..."));
            await Task.Run(() => SafeZipExtractor.Extract(zipPath, stagingDirectory, cancellationToken), cancellationToken)
                .ConfigureAwait(false);

            string? error = ValidateStagedManifest(stagingDirectory, modId, operation.Version);
            if (error != null)
            {
                GameFileOps.TryDeleteDirectory(stagingDirectory);
                return (null, error);
            }

            string targetPath = existing?.InstallPath
                ?? Path.Combine(InstalledModScanner.GetPluginsDirectory(gameDirectory), modId);
            return (new StagedMod
            {
                Operation = operation,
                StagingPath = stagingDirectory,
                TargetPath = targetPath,
                OriginalPath = existing?.InstallPath,
            }, null);
        }
        catch (Exception ex) when (IsRecoverable(ex, cancellationToken))
        {
            _logger.LogWarning(ex, "Installing '{ModId}' {Version} failed.", modId, operation.Version);
            GameFileOps.TryDeleteDirectory(stagingDirectory);
            return (null, DescribeFailure(ex, cancellationToken));
        }
    }

    private static (StagedMod? Staged, string? Error) StageEnable(
        string gameDirectory,
        InstalledMod? existing,
        PlannedMod operation)
    {
        if (existing == null)
        {
            return (null, $"Mod '{operation.ModId}' is not installed and cannot be enabled.");
        }

        if (existing.IsEnabled)
        {
            return (null, null);
        }

        string targetPath = Path.Combine(
            InstalledModScanner.GetPluginsDirectory(gameDirectory),
            Path.GetFileName(existing.InstallPath));
        return (new StagedMod
        {
            Operation = operation,
            TargetPath = targetPath,
            OriginalPath = existing.InstallPath,
        }, null);
    }

    private static string? ValidateStagedManifest(string stagingDirectory, string modId, string plannedVersion)
    {
        string manifestPath = Path.Combine(stagingDirectory, "manifest.json");
        if (!File.Exists(manifestPath))
        {
            return $"The package for '{modId}' has no manifest.json at its root.";
        }

        ModManifest manifest;
        try
        {
            manifest = ModDbJson.DeserializeModManifest(File.ReadAllText(manifestPath));
        }
        catch (Exception ex) when (ex is InvalidDataException or ModDbJsonException or IOException or UnauthorizedAccessException)
        {
            return $"The package manifest for '{modId}' could not be read: {ex.Message}";
        }

        if (!string.Equals(manifest.Id, modId, StringComparison.Ordinal))
        {
            return $"The package manifest id '{manifest.Id}' does not match the planned mod id '{modId}'.";
        }

        if (!SemVersion.TryParse(manifest.Version, out SemVersion? manifestVersion) ||
            !SemVersion.TryParse(plannedVersion, out SemVersion? plannedVersionSem) ||
            manifestVersion != plannedVersionSem)
        {
            return $"The package version '{manifest.Version}' does not match the planned version '{plannedVersion}' of '{modId}'.";
        }

        return null;
    }

    private async Task<ModOperationResult> CommitPhaseAsync(
        IReadOnlyList<StagedMod> stagedMods,
        string gameDirectory,
        string stagingRoot,
        IReadOnlyList<string> warnings,
        IProgress<ModOperationProgress>? progress,
        CancellationToken cancellationToken)
    {
        if (stagedMods.Count == 0)
        {
            GameFileOps.TryDeleteDirectory(stagingRoot);
            return new ModOperationResult { Success = true, Warnings = warnings };
        }

        string backupRoot = Path.Combine(
            InstalledModScanner.GetBepInExDirectory(gameDirectory),
            ".cmm-backup",
            Guid.NewGuid().ToString("N"));
        var committed = new List<CommittedOp>();

        foreach (StagedMod staged in stagedMods)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                string? backupPath = await Task.Run(() => CommitStaged(staged, backupRoot), cancellationToken)
                    .ConfigureAwait(false);
                committed.Add(new CommittedOp(staged, backupPath));

                string message = staged.Operation.Action == PlannedModAction.Enable
                    ? $"Enabled {staged.Operation.ModId}."
                    : $"Installed {staged.Operation.ModId} {staged.Operation.Version}.";
                progress?.Report(new ModOperationProgress(staged.Operation.ModId, message));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _logger.LogWarning(ex, "Committing '{ModId}' failed; rolling back.", staged.Operation.ModId);

                var rolledBack = new List<string>();
                var unrestorable = new List<string>();
                for (int i = committed.Count - 1; i >= 0; i--)
                {
                    try
                    {
                        RollbackCommitted(committed[i]);
                        rolledBack.Add(committed[i].Staged.Operation.ModId);
                    }
                    catch (Exception rollbackEx) when (rollbackEx is IOException or UnauthorizedAccessException)
                    {
                        _logger.LogError(rollbackEx, "Rolling back '{ModId}' failed.", committed[i].Staged.Operation.ModId);
                        unrestorable.Add(committed[i].Staged.Operation.ModId);
                    }
                }

                GameFileOps.TryDeleteDirectory(backupRoot);
                GameFileOps.TryDeleteDirectory(stagingRoot);

                string error = $"'{staged.Operation.ModId}' could not be installed: {ex.Message}";
                if (unrestorable.Count > 0)
                {
                    error += $" The game directory was left modified: {string.Join(", ", unrestorable)}.";
                }

                return new ModOperationResult
                {
                    Success = false,
                    Error = error,
                    Warnings = warnings,
                    CompletedModIds = unrestorable,
                    RolledBackModIds = rolledBack,
                };
            }
        }

        GameFileOps.TryDeleteDirectory(backupRoot);
        GameFileOps.TryDeleteDirectory(stagingRoot);
        return new ModOperationResult
        {
            Success = true,
            Warnings = warnings,
            CompletedModIds = stagedMods.Select(staged => staged.Operation.ModId).ToList(),
        };
    }

    private static string? CommitStaged(StagedMod staged, string backupRoot)
    {
        switch (staged.Operation.Action)
        {
            case PlannedModAction.Enable:
                Directory.Move(staged.OriginalPath!, staged.TargetPath);
                return null;

            case PlannedModAction.Install when staged.OriginalPath == null:
                if (Directory.Exists(staged.TargetPath) || File.Exists(staged.TargetPath))
                {
                    throw new IOException($"The install target already exists: {staged.TargetPath}");
                }

                GameFileOps.CreateParentDirectory(staged.TargetPath);
                Directory.Move(staged.StagingPath!, staged.TargetPath);
                return null;

            default:
                string backupPath = Path.Combine(backupRoot, staged.Operation.ModId, Path.GetFileName(staged.OriginalPath!));
                GameFileOps.CreateParentDirectory(backupPath);
                bool originalIsDirectory = Directory.Exists(staged.OriginalPath);
                if (originalIsDirectory)
                {
                    Directory.Move(staged.OriginalPath!, backupPath);
                }
                else
                {
                    File.Move(staged.OriginalPath!, backupPath);
                }

                // A file install being replaced by a zip installs a folder named after the mod id.
                string targetDirectory = originalIsDirectory
                    ? staged.TargetPath
                    : Path.ChangeExtension(staged.TargetPath, null)!;
                try
                {
                    GameFileOps.CreateParentDirectory(targetDirectory);
                    Directory.Move(staged.StagingPath!, targetDirectory);
                }
                catch
                {
                    RestoreBackup(backupPath, staged.OriginalPath!);
                    throw;
                }

                return backupPath;
        }
    }

    private static void RollbackCommitted(CommittedOp op)
    {
        StagedMod staged = op.Staged;
        if (op.BackupPath != null)
        {
            string createdPath = Directory.Exists(op.BackupPath)
                ? staged.TargetPath
                : Path.ChangeExtension(staged.TargetPath, null)!;
            GameFileOps.TryDeleteDirectory(createdPath);
            GameFileOps.TryDeleteFile(createdPath);
            RestoreBackup(op.BackupPath, staged.OriginalPath!);
            return;
        }

        if (staged.Operation.Action == PlannedModAction.Enable)
        {
            GameFileOps.CreateParentDirectory(staged.OriginalPath!);
            Directory.Move(staged.TargetPath, staged.OriginalPath!);
            return;
        }

        GameFileOps.TryDeleteDirectory(staged.TargetPath);
    }

    private static void RestoreBackup(string backupPath, string originalPath)
    {
        GameFileOps.CreateParentDirectory(originalPath);
        if (Directory.Exists(backupPath))
        {
            Directory.Move(backupPath, originalPath);
        }
        else
        {
            File.Move(backupPath, originalPath);
        }
    }

    private static void MoveToTrash(string gameDirectory, string installPath)
    {
        string trashRoot = Path.Combine(InstalledModScanner.GetBepInExDirectory(gameDirectory), ".cmm-trash");
        Directory.CreateDirectory(trashRoot);
        string trashPath = Path.Combine(trashRoot, Guid.NewGuid().ToString("N"));
        if (Directory.Exists(installPath))
        {
            Directory.Move(installPath, trashPath);
        }
        else
        {
            Directory.CreateDirectory(trashPath);
            File.Move(installPath, Path.Combine(trashPath, Path.GetFileName(installPath)));
        }

        GameFileOps.TryDeleteDirectory(trashPath);
    }

    private static void CollectEnableWarnings(InstalledMod mod, IReadOnlyList<InstalledMod> installed, List<string> warnings)
    {
        if (mod.Manifest == null)
        {
            return;
        }

        List<string> conflicts = installed
            .Where(candidate => candidate.Id != mod.Id && candidate.IsEnabled &&
                candidate.Manifest?.Conflicts.Contains(mod.Id) == true)
            .Select(candidate => candidate.Id)
            .ToList();
        if (conflicts.Count > 0)
        {
            warnings.Add($"'{mod.Id}' conflicts with enabled mods: {string.Join(", ", conflicts)}.");
        }

        foreach ((string dependencyId, string range) in mod.Manifest.Dependencies)
        {
            if (string.Equals(dependencyId, DependencyResolver.BepInExModId, StringComparison.Ordinal))
            {
                continue;
            }

            InstalledMod? dependency = FindInstalledMod(installed, dependencyId);
            if (dependency == null)
            {
                warnings.Add($"'{mod.Id}' depends on '{dependencyId}' which is not installed.");
            }
            else if (!dependency.IsEnabled)
            {
                warnings.Add($"'{mod.Id}' depends on '{dependencyId}' which is installed but disabled.");
            }
            else if (!string.IsNullOrWhiteSpace(dependency.Version) &&
                VersionRange.TryParse(range, out VersionRange? parsedRange) &&
                !parsedRange!.IsSatisfiedBy(dependency.Version))
            {
                warnings.Add($"'{mod.Id}' depends on '{dependencyId}' {range} but version '{dependency.Version}' is installed.");
            }
        }
    }

    private async Task<ModOperationResult> InstallLocalZipAsync(
        string zipPath,
        string gameDirectory,
        IReadOnlyList<InstalledMod> installed,
        ModDatabase? database,
        CancellationToken cancellationToken)
    {
        string stagingRoot = Path.Combine(InstalledModScanner.GetBepInExDirectory(gameDirectory), ".cmm-staging");
        string stagingDirectory = Path.Combine(stagingRoot, "local-" + Guid.NewGuid().ToString("N"));

        ModManifest manifest;
        try
        {
            await Task.Run(() => SafeZipExtractor.Extract(zipPath, stagingDirectory, cancellationToken), cancellationToken)
                .ConfigureAwait(false);

            string manifestPath = Path.Combine(stagingDirectory, "manifest.json");
            if (!File.Exists(manifestPath))
            {
                GameFileOps.TryDeleteDirectory(stagingDirectory);
                return Fail($"The local zip has no manifest.json at its root: {zipPath}");
            }

            manifest = ModDbJson.DeserializeModManifest(File.ReadAllText(manifestPath));
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException or ModDbJsonException)
        {
            GameFileOps.TryDeleteDirectory(stagingDirectory);
            return Fail($"The local zip could not be read: {ex.Message}");
        }

        if (!ManifestValidator.IsValidId(manifest.Id))
        {
            GameFileOps.TryDeleteDirectory(stagingDirectory);
            return Fail($"The manifest id '{manifest.Id}' is not a valid mod id.");
        }

        var warnings = new List<string>();
        if (database != null)
        {
            ResolutionPlan plan = _resolver.Resolve(new ResolutionRequest
            {
                Requests = [new ModRequest(manifest.Id, manifest.Version)],
                Database = database,
                InstalledMods = installed,
            });
            warnings.AddRange(plan.Warnings);
            if (!plan.Success && plan.Error != null)
            {
                warnings.Add(plan.Error);
            }
        }

        InstalledMod? existing = FindInstalledMod(installed, manifest.Id);
        string targetPath = existing?.InstallPath
            ?? Path.Combine(InstalledModScanner.GetPluginsDirectory(gameDirectory), manifest.Id);
        var stagedMods = new List<StagedMod>
        {
            new()
            {
                Operation = new PlannedMod(
                    manifest.Id,
                    manifest.Version,
                    existing == null ? PlannedModAction.Install : PlannedModAction.Upgrade),
                StagingPath = stagingDirectory,
                TargetPath = targetPath,
                OriginalPath = existing?.InstallPath,
            },
        };

        return await CommitPhaseAsync(stagedMods, gameDirectory, stagingRoot, warnings, null, cancellationToken)
            .ConfigureAwait(false);
    }

    private static ModOperationResult InstallLocalDll(
        string dllPath,
        string gameDirectory,
        IReadOnlyList<InstalledMod> installed)
    {
        string fileName = Path.GetFileName(dllPath);
        var owners = new List<string>();
        foreach (InstalledMod candidate in installed)
        {
            if (candidate.IsFile)
            {
                if (string.Equals(Path.GetFileName(candidate.InstallPath), fileName, StringComparison.OrdinalIgnoreCase))
                {
                    owners.Add(candidate.Id);
                }
            }
            else if (File.Exists(Path.Combine(candidate.InstallPath, fileName)))
            {
                owners.Add(candidate.Id);
            }
        }

        string targetDirectory = Path.Combine(
            InstalledModScanner.GetPluginsDirectory(gameDirectory),
            Path.GetFileNameWithoutExtension(dllPath));
        try
        {
            Directory.CreateDirectory(targetDirectory);
            File.Copy(dllPath, Path.Combine(targetDirectory, fileName), overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Fail(ex.Message);
        }

        return new ModOperationResult
        {
            Success = true,
            Warnings = owners.Count > 0
                ? [$"'{fileName}' already exists in installed mods: {string.Join(", ", owners)}. The new copy may shadow it."]
                : [],
        };
    }

    private static InstalledMod? FindInstalledMod(IReadOnlyList<InstalledMod> installed, string modId) =>
        installed.FirstOrDefault(candidate => string.Equals(candidate.Id, modId, StringComparison.Ordinal));

    private static bool IsGameVersionCompatible(string modId, DatabaseModVersion version, SemVersion gameVersion, List<string> warnings)
    {
        if (string.IsNullOrWhiteSpace(version.GameVersion))
        {
            return true;
        }

        if (!VersionRange.TryParse(version.GameVersion, out VersionRange? constraint))
        {
            warnings.Add(
                $"The game version range '{version.GameVersion}' of '{modId}' {version.Version} is not valid and was ignored.");
            return true;
        }

        return constraint!.IsSatisfiedBy(gameVersion);
    }

    private static bool TryFindDatabaseMod(ModDatabase database, string modId, [NotNullWhen(true)] out DatabaseMod? mod)
    {
        foreach (DatabaseMod candidate in database.Mods)
        {
            if (string.Equals(candidate.Id, modId, StringComparison.Ordinal))
            {
                mod = candidate;
                return true;
            }
        }

        mod = null;
        return false;
    }

    private static bool TryFindDatabaseVersion(DatabaseMod mod, string version, [NotNullWhen(true)] out DatabaseModVersion? databaseVersion)
    {
        foreach (DatabaseModVersion candidate in mod.Versions)
        {
            if (string.Equals(candidate.Version, version, StringComparison.Ordinal))
            {
                databaseVersion = candidate;
                return true;
            }
        }

        databaseVersion = null;
        return false;
    }

    private static bool IsRecoverable(Exception exception, CancellationToken cancellationToken) =>
        exception is InvalidDataException or IOException or HttpRequestException or UnauthorizedAccessException
            or ArgumentException or UriFormatException or NotSupportedException or InvalidOperationException
            || (exception is OperationCanceledException && !cancellationToken.IsCancellationRequested);

    private static string DescribeFailure(Exception exception, CancellationToken cancellationToken) =>
        exception is OperationCanceledException && !cancellationToken.IsCancellationRequested
            ? "The download timed out."
            : exception.Message;

    private static GameInstall ToInstall(string gameDirectory) => new()
    {
        Path = gameDirectory,
        Store = GameStore.Manual,
        Platform = DetectPlatform(),
    };

    private static GamePlatform DetectPlatform() =>
        OperatingSystem.IsWindows()
            ? GamePlatform.WindowsNative
            : OperatingSystem.IsLinux()
                ? GamePlatform.LinuxProton
                : GamePlatform.Unknown;

    private static ModOperationResult Fail(string error) => new() { Success = false, Error = error };

    private sealed class FractionProgress(string modId, IProgress<ModOperationProgress>? progress, string message) : IProgress<double>
    {
        public void Report(double value) => progress?.Report(new ModOperationProgress(modId, message, value));
    }

    private sealed class StagedMod
    {
        public required PlannedMod Operation { get; init; }

        public string? StagingPath { get; init; }

        public required string TargetPath { get; init; }

        public string? OriginalPath { get; init; }
    }

    private sealed class CommittedOp(StagedMod staged, string? backupPath)
    {
        public StagedMod Staged { get; } = staged;

        public string? BackupPath { get; } = backupPath;
    }
}