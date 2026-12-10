using System.IO.Compression;
using System.Security.Cryptography;
using ModDb.Models;

namespace Manager.Core.Tests;

public class BepInExInstallerTests : IDisposable
{
    private readonly TempDir _temp = new();
    private readonly BepInExInstaller _installer;

    public BepInExInstallerTests()
    {
        _installer = new BepInExInstaller(
            new HttpClient(),
            new AppPaths(System.IO.Path.Combine(_temp.Path, "data")),
            allowLocalPackages: true);
    }

    public void Dispose() => _temp.Dispose();

    [Fact]
    public void PinnedBuildMetadataMatchesFileVersion()
    {
        BepInExStatus status = new() { IsInstalled = true, Version = "5.4.23.6" };

        Assert.True(_installer.IsVersionCurrent(status, Entry("5.4.23+6")));
    }

    [Fact]
    public void DifferentBuildNumberIsNotCurrent()
    {
        BepInExStatus status = new() { IsInstalled = true, Version = "5.4.23.5" };

        Assert.False(_installer.IsVersionCurrent(status, Entry("5.4.23+6")));
    }

    [Fact]
    public void OlderVersionIsNotCurrent()
    {
        BepInExStatus status = new() { IsInstalled = true, Version = "5.4.22.6" };

        Assert.False(_installer.IsVersionCurrent(status, Entry("5.4.23+6")));
    }

    [Fact]
    public void UnknownInstalledVersionIsNotCurrent()
    {
        BepInExStatus status = new() { IsInstalled = true, Version = null };

        Assert.False(_installer.IsVersionCurrent(status, Entry("5.4.23+6")));
    }

    [Fact]
    public void NotInstalledIsNotCurrent()
    {
        BepInExStatus status = new();

        Assert.False(_installer.IsVersionCurrent(status, Entry("5.4.23+6")));
    }

    [Fact]
    public void ProtonLaunchOptionIsSuggested()
    {
        Assert.Equal(
            "WINEDLLOVERRIDES=\"winhttp=n,b\" %command%",
            _installer.GetLaunchOptionHint(GamePlatform.LinuxProton));
        Assert.Null(_installer.GetLaunchOptionHint(GamePlatform.WindowsNative));
    }

    [Fact]
    public void DetectRequiresAllMarkers()
    {
        string game = System.IO.Path.Combine(_temp.Path, "game");
        Directory.CreateDirectory(System.IO.Path.Combine(game, "BepInEx", "core"));
        File.WriteAllText(System.IO.Path.Combine(game, "winhttp.dll"), "x");
        File.WriteAllText(System.IO.Path.Combine(game, "doorstop_config.ini"), "x");

        BepInExStatus partial = _installer.Detect(game);
        Assert.False(partial.IsInstalled);
        Assert.True(partial.HasWinhttpDll);
        Assert.True(partial.HasDoorstopConfig);

        File.WriteAllText(System.IO.Path.Combine(game, "BepInEx", "core", "BepInEx.dll"), "x");

        BepInExStatus full = _installer.Detect(game);
        Assert.True(full.IsInstalled);
        Assert.True(full.HasCoreAssembly);
    }

    [Fact]
    public async Task InstallOverExistingGamePreservesUserFiles()
    {
        string game = System.IO.Path.Combine(_temp.Path, "game");
        Directory.CreateDirectory(System.IO.Path.Combine(game, "BepInEx", "plugins", "other.mod"));
        File.WriteAllText(System.IO.Path.Combine(game, "BepInEx", "plugins", "other.mod", "manifest.json"), "{}");
        Directory.CreateDirectory(System.IO.Path.Combine(game, "BepInEx", "config"));
        File.WriteAllText(System.IO.Path.Combine(game, "BepInEx", "config", "a.cfg"), "cfg");

        (string zipPath, byte[] zip) = CreateFakeBepInExZip();
        DatabaseMod entry = new()
        {
            Id = "bepinex",
            Name = "BepInEx",
            Author = "BepInEx",
            Repo = "https://example.invalid/bepinex",
            Required = true,
            Pinned = true,
            Versions =
            [
                new DatabaseModVersion
                {
                    Version = "5.4.23+6",
                    Url = zipPath,
                    Sha256 = Convert.ToHexStringLower(SHA256.HashData(zip)),
                    Size = zip.Length,
                },
            ],
        };

        BepInExInstallResult result = await _installer.InstallAsync(game, entry);

        Assert.True(result.Success, result.Error);
        Assert.True(File.Exists(System.IO.Path.Combine(game, "winhttp.dll")));
        Assert.True(File.Exists(System.IO.Path.Combine(game, "doorstop_config.ini")));
        Assert.True(File.Exists(System.IO.Path.Combine(game, "BepInEx", "core", "BepInEx.dll")));
        Assert.True(File.Exists(System.IO.Path.Combine(game, "BepInEx", "plugins", "other.mod", "manifest.json")));
        Assert.Equal("cfg", File.ReadAllText(System.IO.Path.Combine(game, "BepInEx", "config", "a.cfg")));
        Assert.DoesNotContain(
            Directory.GetDirectories(game),
            directory => Path.GetFileName(directory).StartsWith(".bepinex-staging-", StringComparison.Ordinal) ||
                Path.GetFileName(directory).StartsWith(".cmm-bepinex-backup-", StringComparison.Ordinal));
    }

    private (string Path, byte[] Zip) CreateFakeBepInExZip()
    {
        using MemoryStream stream = new();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            WriteText(archive, "winhttp.dll", "winhttp");
            WriteText(archive, "doorstop_config.ini", "config");
            WriteText(archive, "BepInEx/core/BepInEx.dll", "core");
            WriteText(archive, "changelog.txt", "changes");
        }

        byte[] zip = stream.ToArray();
        string zipPath = System.IO.Path.Combine(_temp.Path, "bepinex.zip");
        File.WriteAllBytes(zipPath, zip);
        return (zipPath, zip);
    }

    private static void WriteText(ZipArchive archive, string name, string content)
    {
        ZipArchiveEntry entry = archive.CreateEntry(name);
        using Stream stream = entry.Open();
        using StreamWriter writer = new(stream);
        writer.Write(content);
    }

    private static DatabaseMod Entry(string version) => new()
    {
        Id = "bepinex",
        Name = "BepInEx",
        Author = "BepInEx",
        Repo = "https://example.invalid/bepinex",
        Required = true,
        Pinned = true,
        Versions =
        [
            new DatabaseModVersion
            {
                Version = version,
                Url = "https://example.invalid/bepinex.zip",
                Sha256 = new string('0', 64),
                Size = 1,
            },
        ],
    };
}
