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

    private AppPaths NewPaths() =>
        new(System.IO.Path.Combine(_temp.Path, "data-" + Guid.NewGuid().ToString("N")));
}
