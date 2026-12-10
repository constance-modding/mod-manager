using System.IO.Compression;
using System.Security.Cryptography;
using ModDb.Models;

namespace Manager.Core.Tests;

public class InstallServiceTests : IDisposable
{
    private readonly TempDir _temp = new();
    private readonly string _gameDirectory;
    private readonly AppPaths _paths;
    private readonly InstalledModScanner _scanner = new();
    private readonly InstallService _service;

    public InstallServiceTests()
    {
        _gameDirectory = System.IO.Path.Combine(_temp.Path, "game");
        Directory.CreateDirectory(_gameDirectory);
        _paths = new AppPaths(System.IO.Path.Combine(_temp.Path, "data"));
        _paths.EnsureDirectories();
        _service = new InstallService(_scanner, _paths, new HttpClient(), allowLocalPackages: true);
    }

    public void Dispose() => _temp.Dispose();

    [Fact]
    public async Task InstallPlanExtractsModToPlugins()
    {
        (_, string zipPath) = CreateModPackage("test.mod", "1.0.0", "dll-v1");
        ModDatabase database = DatabaseWithVersion("test.mod", "1.0.0", zipPath);

        ModOperationResult result = await _service.InstallPlanAsync(
            Plan(new PlannedMod("test.mod", "1.0.0", PlannedModAction.Install)),
            database,
            _gameDirectory);

        Assert.True(result.Success, result.Error);
        Assert.True(File.Exists(PluginPath("test.mod", "manifest.json")));

        InstalledMod mod = Assert.Single(await _scanner.ScanAsync(_gameDirectory));
        Assert.Equal("test.mod", mod.Id);
        Assert.True(mod.IsEnabled);
        Assert.False(mod.IsUnindexed);
    }

    [Fact]
    public async Task ShaMismatchIsRejected()
    {
        (_, string zipPath) = CreateModPackage("test.mod", "1.0.0", "dll");
        ModDatabase database = DatabaseWithVersion("test.mod", "1.0.0", zipPath, sha256: new string('a', 64));

        ModOperationResult result = await _service.InstallPlanAsync(
            Plan(new PlannedMod("test.mod", "1.0.0", PlannedModAction.Install)),
            database,
            _gameDirectory);

        Assert.False(result.Success);
        Assert.Contains("SHA-256 mismatch", result.Error!);
        Assert.False(Directory.Exists(System.IO.Path.Combine(_gameDirectory, "BepInEx", "plugins", "test.mod")));
    }

    [Fact]
    public async Task ZipSlipIsRejected()
    {
        string zipPath = System.IO.Path.Combine(_temp.Path, "slip.zip");
        using (var archive = new ZipArchive(File.Open(zipPath, FileMode.Create), ZipArchiveMode.Create))
        {
            WriteEntry(archive, "../evil.txt", "pwned");
            WriteEntry(archive, "manifest.json", "{}");
        }

        byte[] zip = File.ReadAllBytes(zipPath);
        ModDatabase database = Database(
            Mod("slip.mod", new DatabaseModVersion
            {
                Version = "1.0.0",
                Url = zipPath,
                Sha256 = Convert.ToHexStringLower(SHA256.HashData(zip)),
                Size = zip.Length,
            }));

        ModOperationResult result = await _service.InstallPlanAsync(
            Plan(new PlannedMod("slip.mod", "1.0.0", PlannedModAction.Install)),
            database,
            _gameDirectory);

        Assert.False(result.Success);
        Assert.Contains("traversal", result.Error!);
        Assert.False(File.Exists(System.IO.Path.Combine(_temp.Path, "evil.txt")));
        Assert.False(Directory.Exists(System.IO.Path.Combine(_gameDirectory, "BepInEx", ".cmm-staging")));
        Assert.False(Directory.Exists(System.IO.Path.Combine(_gameDirectory, "BepInEx", "plugins", "slip.mod")));
    }

    [Fact]
    public async Task UpgradeReplacesExistingInstall()
    {
        string zipV1 = await InstallMod("test.mod", "1.0.0");
        (_, string zipV2) = CreateModPackage("test.mod", "2.0.0", "dll-v2");
        ModDatabase database = Database(
            Mod("test.mod", VersionEntry("1.0.0", zipV1), VersionEntry("2.0.0", zipV2)));

        ModOperationResult result = await _service.InstallPlanAsync(
            Plan(new PlannedMod("test.mod", "2.0.0", PlannedModAction.Upgrade)),
            database,
            _gameDirectory);

        Assert.True(result.Success, result.Error);
        Assert.Equal("dll-v2", File.ReadAllText(PluginPath("test.mod", "plugins", "test.mod.dll")));
    }

    [Fact]
    public async Task UninstallRefusesWhenDependentsExist()
    {
        await InstallMod("dep.mod", "1.0.0");
        await InstallModWithDependency("main.mod", "1.0.0", "dep.mod");

        ModOperationResult result = await _service.UninstallAsync("dep.mod", _gameDirectory);

        Assert.False(result.Success);
        Assert.Equal(new[] { "main.mod" }, result.Dependents);

        ModOperationResult forced = await _service.UninstallAsync("dep.mod", _gameDirectory, force: true);

        Assert.True(forced.Success, forced.Error);
        Assert.False(Directory.Exists(System.IO.Path.Combine(_gameDirectory, "BepInEx", "plugins", "dep.mod")));
    }

    [Fact]
    public async Task DisableMovesModToPluginsDisabled()
    {
        await InstallMod("test.mod", "1.0.0");

        ModOperationResult result = await _service.SetEnabledAsync("test.mod", _gameDirectory, enabled: false);

        Assert.True(result.Success, result.Error);
        Assert.True(Directory.Exists(System.IO.Path.Combine(_gameDirectory, "BepInEx", "plugins-disabled", "test.mod")));
        Assert.False(Directory.Exists(System.IO.Path.Combine(_gameDirectory, "BepInEx", "plugins", "test.mod")));
        Assert.False(Assert.Single(await _scanner.ScanAsync(_gameDirectory)).IsEnabled);

        ModOperationResult reEnabled = await _service.SetEnabledAsync("test.mod", _gameDirectory, enabled: true);

        Assert.True(reEnabled.Success, reEnabled.Error);
        Assert.True(Directory.Exists(System.IO.Path.Combine(_gameDirectory, "BepInEx", "plugins", "test.mod")));
    }

    [Fact]
    public async Task DisablingADependencyWarns()
    {
        await InstallMod("dep.mod", "1.0.0");
        await InstallModWithDependency("main.mod", "1.0.0", "dep.mod");

        ModOperationResult result = await _service.SetEnabledAsync("dep.mod", _gameDirectory, enabled: false);

        Assert.True(result.Success, result.Error);
        Assert.Contains(result.Warnings, warning => warning.Contains("main.mod", StringComparison.Ordinal));
    }

    [Fact]
    public async Task LocalDllInstallCreatesUnindexedMod()
    {
        string dllPath = System.IO.Path.Combine(_temp.Path, "loose.dll");
        File.WriteAllText(dllPath, "dll-bytes");

        ModOperationResult result = await _service.InstallLocalFileAsync(dllPath, _gameDirectory);

        Assert.True(result.Success, result.Error);
        Assert.True(File.Exists(PluginPath("loose", "loose.dll")));

        InstalledMod mod = Assert.Single(await _scanner.ScanAsync(_gameDirectory));
        Assert.Equal("loose", mod.Id);
        Assert.True(mod.IsUnindexed);
    }

    [Fact]
    public async Task ScannerFlagsLooseDllAsUnindexed()
    {
        Directory.CreateDirectory(System.IO.Path.Combine(_gameDirectory, "BepInEx", "plugins"));
        File.WriteAllText(System.IO.Path.Combine(_gameDirectory, "BepInEx", "plugins", "loose.dll"), "x");

        InstalledMod mod = Assert.Single(await _scanner.ScanAsync(_gameDirectory));

        Assert.Equal("loose", mod.Id);
        Assert.True(mod.IsUnindexed);
        Assert.True(mod.IsFile);
    }

    [Fact]
    public async Task LocalZipInstallUsesManifestId()
    {
        (_, string zipPath) = CreateModPackage("zipped.mod", "1.0.0", "dll");

        ModOperationResult result = await _service.InstallLocalFileAsync(zipPath, _gameDirectory);

        Assert.True(result.Success, result.Error);
        Assert.True(Directory.Exists(System.IO.Path.Combine(_gameDirectory, "BepInEx", "plugins", "zipped.mod")));
    }

    [Fact]
    public async Task CheckForUpdatesFindsNewerVersion()
    {
        string zipV1 = await InstallMod("test.mod", "1.0.0");
        (_, string zipV2) = CreateModPackage("test.mod", "2.0.0", "dll-v2");
        ModDatabase database = Database(
            Mod("test.mod", VersionEntry("1.0.0", zipV1), VersionEntry("2.0.0", zipV2)));

        UpdateCheckResult check = await _service.CheckForUpdatesAsync(_gameDirectory, database);

        ModUpdate update = Assert.Single(check.Updates);
        Assert.Equal("test.mod", update.ModId);
        Assert.Equal("1.0.0", update.InstalledVersion);
        Assert.Equal("2.0.0", update.TargetVersion);
    }

    [Fact]
    public async Task CheckForUpdatesSkipsGameIncompatibleVersions()
    {
        string zipV1 = await InstallMod("test.mod", "1.0.0");
        (_, string zipV2) = CreateModPackage("test.mod", "2.0.0", "dll-v2");
        byte[] zipV2Bytes = File.ReadAllBytes(zipV2);
        ModDatabase database = Database(
            Mod("test.mod",
                VersionEntry("1.0.0", zipV1),
                new DatabaseModVersion
                {
                    Version = "2.0.0",
                    Url = zipV2,
                    Sha256 = Convert.ToHexStringLower(SHA256.HashData(zipV2Bytes)),
                    Size = zipV2Bytes.Length,
                    GameVersion = ">=99.0.0",
                }));

        UpdateCheckResult check = await _service.CheckForUpdatesAsync(_gameDirectory, database, gameVersion: "1.0.0");

        Assert.Empty(check.Updates);
    }

    [Fact]
    public async Task UpdateAllInstallsNewestVersions()
    {
        string zipV1 = await InstallMod("test.mod", "1.0.0");
        (_, string zipV2) = CreateModPackage("test.mod", "2.0.0", "dll-v2");
        ModDatabase database = Database(
            Mod("test.mod", VersionEntry("1.0.0", zipV1), VersionEntry("2.0.0", zipV2)));

        ModOperationResult result = await _service.UpdateAllAsync(_gameDirectory, database);

        Assert.True(result.Success, result.Error);
        Assert.Equal("2.0.0", Assert.Single(await _scanner.ScanAsync(_gameDirectory)).Version);
    }

    [Fact]
    public async Task UpdateAllUpgradesDisabledModInPlace()
    {
        string zipV1 = await InstallMod("test.mod", "1.0.0");
        ModOperationResult disabled = await _service.SetEnabledAsync("test.mod", _gameDirectory, enabled: false);
        Assert.True(disabled.Success, disabled.Error);

        (_, string zipV2) = CreateModPackage("test.mod", "2.0.0", "dll-v2");
        ModDatabase database = Database(
            Mod("test.mod", VersionEntry("1.0.0", zipV1), VersionEntry("2.0.0", zipV2)));

        ModOperationResult result = await _service.UpdateAllAsync(_gameDirectory, database);

        Assert.True(result.Success, result.Error);
        InstalledMod mod = Assert.Single(await _scanner.ScanAsync(_gameDirectory));
        Assert.Equal("2.0.0", mod.Version);
        Assert.False(mod.IsEnabled);
        Assert.True(Directory.Exists(System.IO.Path.Combine(_gameDirectory, "BepInEx", "plugins-disabled", "test.mod")));
        Assert.False(Directory.Exists(System.IO.Path.Combine(_gameDirectory, "BepInEx", "plugins", "test.mod")));
    }

    [Fact]
    public async Task CommitFailureRollsBackEarlierInstalls()
    {
        Directory.CreateDirectory(System.IO.Path.Combine(_gameDirectory, "BepInEx", "plugins"));
        File.WriteAllText(System.IO.Path.Combine(_gameDirectory, "BepInEx", "plugins", "blocked.mod"), "blocker");

        (_, string zipOk) = CreateModPackage("ok.mod", "1.0.0", "dll-ok");
        (_, string zipBlocked) = CreateModPackage("blocked.mod", "1.0.0", "dll-blocked");
        ModDatabase database = Database(
            Mod("ok.mod", VersionEntry("1.0.0", zipOk)),
            Mod("blocked.mod", VersionEntry("1.0.0", zipBlocked)));

        ModOperationResult result = await _service.InstallPlanAsync(
            Plan(
                new PlannedMod("ok.mod", "1.0.0", PlannedModAction.Install),
                new PlannedMod("blocked.mod", "1.0.0", PlannedModAction.Install)),
            database,
            _gameDirectory);

        Assert.False(result.Success);
        Assert.Contains("blocked.mod", result.Error!);
        Assert.Contains("ok.mod", result.RolledBackModIds);
        Assert.Empty(result.CompletedModIds);
        Assert.False(Directory.Exists(PluginPath("ok.mod")));
        Assert.True(File.Exists(PluginPath("blocked.mod")));
        Assert.False(Directory.Exists(System.IO.Path.Combine(_gameDirectory, "BepInEx", ".cmm-staging")));
    }

    private async Task<string> InstallMod(string modId, string version)
    {
        (_, string zipPath) = CreateModPackage(modId, version, "dll");
        ModDatabase database = DatabaseWithVersion(modId, version, zipPath);

        ModOperationResult result = await _service.InstallPlanAsync(
            Plan(new PlannedMod(modId, version, PlannedModAction.Install)),
            database,
            _gameDirectory);

        Assert.True(result.Success, result.Error);
        return zipPath;
    }

    private async Task InstallModWithDependency(string modId, string version, string dependencyId)
    {
        (_, string zipPath) = CreateModPackage(
            modId,
            version,
            "dll",
            new Dictionary<string, string> { [dependencyId] = "^1.0.0" });
        ModDatabase database = DatabaseWithVersion(modId, version, zipPath);

        ModOperationResult result = await _service.InstallPlanAsync(
            Plan(new PlannedMod(modId, version, PlannedModAction.Install)),
            database,
            _gameDirectory);

        Assert.True(result.Success, result.Error);
    }

    private (byte[] Zip, string Path) CreateModPackage(
        string modId,
        string version,
        string dllContent,
        IReadOnlyDictionary<string, string>? dependencies = null)
    {
        using MemoryStream stream = new();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            WriteEntry(archive, "manifest.json", ModDbJson.SerializeModManifest(new ModManifest
            {
                Id = modId,
                Name = modId,
                Author = "test",
                Version = version,
                Dependencies = dependencies ?? new Dictionary<string, string>(),
            }));
            WriteEntry(archive, "plugins/" + modId + ".dll", dllContent);
        }

        byte[] zip = stream.ToArray();
        string zipPath = System.IO.Path.Combine(_temp.Path, modId + "-" + version + ".zip");
        File.WriteAllBytes(zipPath, zip);
        return (zip, zipPath);
    }

    private static void WriteEntry(ZipArchive archive, string name, string content)
    {
        ZipArchiveEntry entry = archive.CreateEntry(name);
        using Stream stream = entry.Open();
        using StreamWriter writer = new(stream);
        writer.Write(content);
    }

    private ModDatabase DatabaseWithVersion(string modId, string version, string zipPath, string? sha256 = null)
    {
        byte[] zip = File.ReadAllBytes(zipPath);
        return Database(
            Mod(modId, new DatabaseModVersion
            {
                Version = version,
                Url = zipPath,
                Sha256 = sha256 ?? Convert.ToHexStringLower(SHA256.HashData(zip)),
                Size = zip.Length,
            }));
    }

    private DatabaseModVersion VersionEntry(string version, string zipPath)
    {
        byte[] zip = File.ReadAllBytes(zipPath);
        return new DatabaseModVersion
        {
            Version = version,
            Url = zipPath,
            Sha256 = Convert.ToHexStringLower(SHA256.HashData(zip)),
            Size = zip.Length,
        };
    }

    private string PluginPath(params string[] parts) =>
        System.IO.Path.Combine(new[] { _gameDirectory, "BepInEx", "plugins" }.Concat(parts).ToArray());

    private static ModDatabase Database(params DatabaseMod[] mods) => new() { Mods = mods };

    private static DatabaseMod Mod(string id, params DatabaseModVersion[] versions) => new()
    {
        Id = id,
        Name = id,
        Author = "test",
        Repo = "https://example.invalid/" + id,
        Versions = versions,
    };

    private static ResolutionPlan Plan(params PlannedMod[] operations) => new() { Operations = operations };
}
