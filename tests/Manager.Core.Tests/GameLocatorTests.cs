namespace Manager.Core.Tests;

public class GameLocatorTests : IDisposable
{
    private const string GogGamesKey = @"SOFTWARE\WOW6432Node\GOG.com\Games";

    private readonly TempDir _temp = new();

    public void Dispose() => _temp.Dispose();

    [Fact]
    public async Task FindsSteamInstallViaRegistryAndVdf()
    {
        string steamRoot = System.IO.Path.Combine(_temp.Path, "steam");
        string libraryRoot = System.IO.Path.Combine(_temp.Path, "library");
        string gameDirectory = CreateGameDirectory(
            System.IO.Path.Combine(libraryRoot, "steamapps", "common", "Constance"));

        Directory.CreateDirectory(System.IO.Path.Combine(steamRoot, "steamapps"));
        File.WriteAllText(
            System.IO.Path.Combine(steamRoot, "steamapps", "libraryfolders.vdf"),
            "\"libraryfolders\"\n{\n\t\"0\"\n\t{\n\t\t\"path\"\t\t\"" + EscapeVdf(libraryRoot) + "\"\n\t}\n}");
        File.WriteAllText(
            System.IO.Path.Combine(libraryRoot, "steamapps", "appmanifest_2313700.acf"),
            "\"AppState\"\n{\n\t\"installdir\"\t\t\"Constance\"\n\t\"buildid\"\t\t\"12345678\"\n}");

        FakeRegistry registry = new();
        registry.Values[(RegistryHiveTarget.HkCurrentUser, @"Software\Valve\Steam", "SteamPath")] = steamRoot;

        GameLocator locator = new(registry);
        GameInstall install = Assert.Single(await locator.FindAsync());

        Assert.Equal(GameStore.Steam, install.Store);
        Assert.Equal("12345678", install.SteamBuildId);
        Assert.Equal(gameDirectory, install.Path);
    }

    [Fact]
    public async Task FindsSteamInstallFromVerbatimRealManifestFormat()
    {
        string steamRoot = System.IO.Path.Combine(_temp.Path, "steam");
        string libraryRoot = System.IO.Path.Combine(_temp.Path, "SteamLibrary");
        string gameDirectory = CreateGameDirectory(
            System.IO.Path.Combine(libraryRoot, "steamapps", "common", "Constance"));

        Directory.CreateDirectory(System.IO.Path.Combine(steamRoot, "steamapps"));
        File.WriteAllText(
            System.IO.Path.Combine(steamRoot, "steamapps", "libraryfolders.vdf"),
            VerbatimLibraryFolders.Replace("{LIBRARY}", EscapeVdf(libraryRoot)));
        File.WriteAllText(
            System.IO.Path.Combine(libraryRoot, "steamapps", "appmanifest_2313700.acf"),
            VerbatimAppManifest);

        FakeRegistry registry = new();
        registry.Values[(RegistryHiveTarget.HkCurrentUser, @"Software\Valve\Steam", "SteamPath")] = steamRoot;

        GameLocator locator = new(registry);
        GameInstall install = Assert.Single(await locator.FindAsync());

        Assert.Equal(GameStore.Steam, install.Store);
        Assert.Equal("25297435", install.SteamBuildId);
        Assert.Equal(gameDirectory, install.Path);
    }

    [Fact]
    public async Task FindsGogInstallViaRegistry()
    {
        string gameDirectory = CreateGameDirectory(System.IO.Path.Combine(_temp.Path, "gog", "Constance"));

        FakeRegistry registry = new();
        registry.SubKeys[(RegistryHiveTarget.HkLocalMachine, GogGamesKey)] = ["1234567890"];
        registry.Values[(RegistryHiveTarget.HkLocalMachine, GogGamesKey + @"\1234567890", "gameName")] = "Constance";
        registry.Values[(RegistryHiveTarget.HkLocalMachine, GogGamesKey + @"\1234567890", "EXE")] =
            System.IO.Path.Combine(gameDirectory, "CONSTANCE.exe");

        GameLocator locator = new(registry);
        GameInstall install = Assert.Single(await locator.FindAsync());

        Assert.Equal(GameStore.Gog, install.Store);
        Assert.Equal(gameDirectory, install.Path);
    }

    [Fact]
    public async Task ManifestPointingToMissingGameIsIgnored()
    {
        string steamRoot = System.IO.Path.Combine(_temp.Path, "steam");
        Directory.CreateDirectory(System.IO.Path.Combine(steamRoot, "steamapps"));
        File.WriteAllText(
            System.IO.Path.Combine(steamRoot, "steamapps", "appmanifest_2313700.acf"),
            "\"AppState\"\n{\n\t\"installdir\"\t\t\"Missing\"\n}");

        FakeRegistry registry = new();
        registry.Values[(RegistryHiveTarget.HkCurrentUser, @"Software\Valve\Steam", "SteamPath")] = steamRoot;

        GameLocator locator = new(registry);

        Assert.Empty(await locator.FindAsync());
    }

    [Fact]
    public async Task FindsSteamFolderWithoutManifest()
    {
        string steamRoot = System.IO.Path.Combine(_temp.Path, "steam");
        string gameDirectory = CreateGameDirectory(
            System.IO.Path.Combine(steamRoot, "steamapps", "common", "Constance"));

        FakeRegistry registry = new();
        registry.Values[(RegistryHiveTarget.HkCurrentUser, @"Software\Valve\Steam", "SteamPath")] = steamRoot;

        GameInstall install = Assert.Single(await new GameLocator(registry).FindAsync());

        Assert.Equal(GameStore.Steam, install.Store);
        Assert.Equal(gameDirectory, install.Path);
    }

    [Fact]
    public async Task FindsCommonLocationsAndSkipsDuplicates()
    {
        string gog = CreateGameDirectory(System.IO.Path.Combine(_temp.Path, "GOG Games", "Constance"));
        string other = CreateGameDirectory(System.IO.Path.Combine(_temp.Path, "Games", "Constance"));
        string[] locations = [gog, other, gog, System.IO.Path.Combine(_temp.Path, "missing")];

        IReadOnlyList<GameInstall> installs = await new GameLocator(new FakeRegistry(), locations).FindAsync();

        Assert.Equal(2, installs.Count);
        Assert.Equal(GameStore.Gog, installs[0].Store);
        Assert.Equal(GameStore.Manual, installs[1].Store);
    }

    [Fact]
    public void ManualValidationRequiresExeAndDataFolder()
    {
        string gameDirectory = CreateGameDirectory(System.IO.Path.Combine(_temp.Path, "manual"));

        GameLocator locator = new(new FakeRegistry());

        GameInstall? install = locator.ValidateManualInstall(gameDirectory);
        Assert.NotNull(install);
        Assert.Equal(GameStore.Manual, install!.Store);
        Assert.Null(locator.ValidateManualInstall(System.IO.Path.Combine(_temp.Path, "missing")));
    }

    private static string CreateGameDirectory(string path)
    {
        Directory.CreateDirectory(path);
        File.WriteAllText(System.IO.Path.Combine(path, "CONSTANCE.exe"), "exe");
        Directory.CreateDirectory(System.IO.Path.Combine(path, "CONSTANCE_Data"));
        return path;
    }

    // Verbatim copies of real Steam files (tab-indented, mixed-case keys, nested sub-objects).
    private const string VerbatimLibraryFolders = @"""libraryfolders""
{
	""0""
	{
		""path""		""C:\\Program Files (x86)\\Steam""
		""label""		""""
		""contentid""		""2600564136611246588""
		""totalsize""		""0""
		""update_clean_bytes_tally""		""2149161494""
		""time_last_update_verified""		""1796328739""
		""apps""
		{
			""228980""		""612471955""
			""2313700""		""18132481808""
		}
	}
	""1""
	{
		""path""		""{LIBRARY}""
		""label""		""""
		""contentid""		""6687759320534864247""
		""totalsize""		""2000364240896""
		""apps""
		{
			""2313700""		""1713284935""
		}
	}
}";

    private const string VerbatimAppManifest = @"""AppState""
{
	""appid""		""2313700""
	""universe""		""1""
	""LauncherPath""		""C:\\Program Files (x86)\\Steam\\steam.exe""
	""name""		""Constance""
	""StateFlags""		""4""
	""installdir""		""Constance""
	""lastupdated""		""1795872483""
	""SizeOnDisk""		""1713284935""
	""buildid""		""25297435""
	""DownloadType""		""1""
	""UpdateResult""		""0""
	""BytesToDownload""		""1468928112""
	""BytesDownloaded""		""1468928112""
	""TargetBuildID""		""25297435""
	""AutoUpdateBehavior""		""0""
	""AllowOtherDownloadsWhileRunning""		""0""
	""ScheduledAutoUpdate""		""0""
	""InstalledDepots""
	{
		""2313701""
		{
			""manifest""		""3207217434375334751""
			""size""		""1713284935""
		}
	}
	""UserConfig""
	{
		""language""		""english""
	}
	""MountedConfig""
	{
		""language""		""english""
	}
}";

    private static string EscapeVdf(string path) => path.Replace("\\", "\\\\");

    private sealed class FakeRegistry : IRegistryReader
    {
        public Dictionary<(RegistryHiveTarget Hive, string SubKeyPath, string ValueName), string> Values { get; } = new();

        public Dictionary<(RegistryHiveTarget Hive, string SubKeyPath), List<string>> SubKeys { get; } = new();

        public bool IsAvailable => true;

        public string? ReadString(RegistryHiveTarget hive, string subKeyPath, string valueName) =>
            Values.TryGetValue((hive, subKeyPath, valueName), out string? value) ? value : null;

        public IReadOnlyList<string> EnumerateSubKeyNames(RegistryHiveTarget hive, string subKeyPath) =>
            SubKeys.TryGetValue((hive, subKeyPath), out List<string>? names) ? names : [];
    }
}