namespace Manager.Core.Tests;

public class GameVersionProviderTests : IDisposable
{
    private readonly TempDir _temp = new();
    private readonly GameVersionProvider _provider = new();

    public void Dispose() => _temp.Dispose();

    [Fact]
    public async Task ReadsVersionFile()
    {
        string game = CreateGameWithVersionFile("1.2.3", "6000.3.23f1");

        GameVersionInfo info = await _provider.GetVersionAsync(Install(game));

        Assert.True(info.IsKnown);
        Assert.Equal("1.2.3", info.GameVersion);
        Assert.Equal("6000.3.23f1", info.UnityVersion);
    }

    [Fact]
    public async Task FourPartGameVersionIsNormalized()
    {
        string game = CreateGameWithVersionFile("1.1.3.11845", "6000.3.23f1");

        GameVersionInfo info = await _provider.GetVersionAsync(Install(game));

        Assert.True(info.IsKnown);
        Assert.Equal("1.1.3+11845", info.GameVersion);
        Assert.Equal("1.1.3.11845", info.RawGameVersion);
    }

    [Fact]
    public async Task MissingFileIsUnknown()
    {
        string game = System.IO.Path.Combine(_temp.Path, "game");
        Directory.CreateDirectory(game);

        GameVersionInfo info = await _provider.GetVersionAsync(Install(game));

        Assert.False(info.IsKnown);
        Assert.Null(info.GameVersion);
    }

    [Fact]
    public async Task InvalidGameVersionIsUnknown()
    {
        string game = CreateGameWithVersionFile("not-a-version", null);

        GameVersionInfo info = await _provider.GetVersionAsync(Install(game));

        Assert.False(info.IsKnown);
    }

    [Fact]
    public async Task NullInstallIsUnknown()
    {
        GameVersionInfo info = await _provider.GetVersionAsync(null);

        Assert.False(info.IsKnown);
    }

    private string CreateGameWithVersionFile(string gameVersion, string? unityVersion)
    {
        string game = System.IO.Path.Combine(_temp.Path, "game-" + Guid.NewGuid().ToString("N"));
        string configDirectory = System.IO.Path.Combine(game, "BepInEx", "config", "constancekit");
        Directory.CreateDirectory(configDirectory);
        string unityJson = unityVersion == null ? "null" : "\"" + unityVersion + "\"";
        File.WriteAllText(
            System.IO.Path.Combine(configDirectory, "game.json"),
            "{ \"gameVersion\": \"" + gameVersion + "\", \"unityVersion\": " + unityJson + " }");
        return game;
    }

    private static GameInstall Install(string path) => new()
    {
        Path = path,
        Store = GameStore.Manual,
        Platform = GamePlatform.Unknown,
    };
}
