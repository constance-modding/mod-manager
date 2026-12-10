using Manager.Core.GameData;
using Manager.Theme;

namespace Manager.Core.Tests;

public class ThemeAssetCacheTests
{
    [GameFact]
    public async Task ExtractsMappedAssetsIntoTempCache()
    {
        using TempDir temp = new();
        GamePaths.PrepareTpk(temp.Path);

        ThemeMap map = ThemeMap.LoadFromEmbeddedResource();
        using UnityGameData gameData = UnityGameData.Open(
            GamePaths.GameDirectory, temp.Path, GamePaths.MapIncludeFilter(map));
        ThemeAssetCache cache = new(temp.Path, GamePaths.GameDirectory, map);

        ThemeExtractionResult result = await cache.ExtractAsync(gameData);

        Assert.True(result.Images.Count > 0);
        Assert.True(result.Fonts.Count > 0);
        Assert.True(File.Exists(Path.Combine(cache.ThemeDirectory, "metadata.json")));
        Assert.True(File.Exists(Path.Combine(cache.ThemeDirectory, "cache.key")));

        foreach (ThemeImageAsset asset in result.Images.Values)
        {
            Assert.True(File.Exists(asset.PngPath));
            Assert.True(asset.Width > 0);
            Assert.True(asset.Height > 0);
        }

        foreach (string fontPath in result.Fonts.Values)
        {
            Assert.True(File.Exists(fontPath));
        }
    }

    [GameFact]
    public async Task CachedExtractionRoundTrips()
    {
        using TempDir temp = new();
        GamePaths.PrepareTpk(temp.Path);

        ThemeMap map = ThemeMap.LoadFromEmbeddedResource();
        using UnityGameData gameData = UnityGameData.Open(
            GamePaths.GameDirectory, temp.Path, GamePaths.MapIncludeFilter(map));

        ThemeAssetCache first = new(temp.Path, GamePaths.GameDirectory, map);
        ThemeExtractionResult extracted = await first.ExtractAsync(gameData);

        ThemeAssetCache second = new(temp.Path, GamePaths.GameDirectory, map);
        ThemeExtractionResult? cached = second.TryLoadCached();

        Assert.NotNull(cached);
        Assert.Equal(extracted.ThemeDirectory, cached!.ThemeDirectory);
        Assert.Equal(extracted.Images.Count, cached.Images.Count);
        Assert.Equal(extracted.Fonts.Count, cached.Fonts.Count);
    }
}
