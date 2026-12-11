namespace Manager.Core.Tests;

public class SettingsStoreTests : IDisposable
{
    private readonly TempDir _temp = new();

    public void Dispose() => _temp.Dispose();

    [Fact]
    public void LoadReturnsDefaultsWhenMissing()
    {
        AppSettings settings = new SettingsStore(NewPaths()).Load();

        Assert.Null(settings.GamePath);
        Assert.Equal(ModIndexClient.DefaultDatabaseUrl, settings.DatabaseUrl);
        Assert.Null(settings.LastIndexCheckUtc);
    }

    [Fact]
    public async Task SaveAndLoadRoundTrips()
    {
        AppPaths paths = NewPaths();
        SettingsStore store = new(paths);
        AppSettings settings = new()
        {
            GamePath = System.IO.Path.Combine(_temp.Path, "game"),
            DatabaseUrl = "https://example.invalid/db.json",
            LastIndexCheckUtc = new DateTimeOffset(2026, 12, 10, 8, 30, 0, TimeSpan.Zero),
        };

        await store.SaveAsync(settings);
        AppSettings loaded = store.Load();

        Assert.Equal(settings.GamePath, loaded.GamePath);
        Assert.Equal(settings.DatabaseUrl, loaded.DatabaseUrl);
        Assert.Equal(settings.LastIndexCheckUtc, loaded.LastIndexCheckUtc);
    }

    [Fact]
    public void CorruptFileFallsBackToDefaults()
    {
        AppPaths paths = NewPaths();
        Directory.CreateDirectory(paths.DataDirectory);
        File.WriteAllText(paths.SettingsFilePath, "{ not json");

        AppSettings settings = new SettingsStore(paths).Load();

        Assert.Equal(ModIndexClient.DefaultDatabaseUrl, settings.DatabaseUrl);
    }

    [Fact]
    public void MetaUrlDefaultsWhenMissingOrNull()
    {
        Assert.Equal(ModMetaClient.DefaultMetaUrl, new SettingsStore(NewPaths()).Load().MetaUrl);

        AppPaths paths = NewPaths();
        Directory.CreateDirectory(paths.DataDirectory);
        File.WriteAllText(paths.SettingsFilePath, "{ \"MetaUrl\": null }");

        Assert.Equal(ModMetaClient.DefaultMetaUrl, new SettingsStore(paths).Load().MetaUrl);
    }

    [Fact]
    public async Task DefaultMetaUrlIsPersistedAsNull()
    {
        AppPaths paths = NewPaths();
        SettingsStore store = new(paths);

        await store.SaveAsync(new AppSettings { MetaUrl = ModMetaClient.DefaultMetaUrl });

        Assert.DoesNotContain("constance.itsthesky.net/api", File.ReadAllText(paths.SettingsFilePath));
        Assert.Equal(ModMetaClient.DefaultMetaUrl, store.Load().MetaUrl);
    }

    [Fact]
    public async Task EmptyMetaUrlMeansDisabledAndIsPreserved()
    {
        AppPaths paths = NewPaths();
        SettingsStore store = new(paths);

        await store.SaveAsync(new AppSettings { MetaUrl = string.Empty });

        Assert.Equal(string.Empty, store.Load().MetaUrl);
    }

    private AppPaths NewPaths() =>
        new(System.IO.Path.Combine(_temp.Path, "data-" + Guid.NewGuid().ToString("N")));
}
