using System.Text.Json;
using Manager.Core.GameData;

namespace Manager.Theme;

public sealed class ThemeAssetCache
{
    public const int ExtractorVersion = 1;

    private static readonly JsonSerializerOptions ManifestJsonOptions = new() { WriteIndented = true };

    private readonly string _cacheRoot;
    private readonly string _gameDir;
    private readonly ThemeMap _map;

    public ThemeAssetCache(string cacheRoot, string gameDir, ThemeMap map)
    {
        _cacheRoot = cacheRoot;
        _gameDir = gameDir;
        _map = map;
        string key = ThemeCacheKey.Compute(gameDir, map, ExtractorVersion);
        CacheKey = key;
        ThemeDirectory = Path.Combine(cacheRoot, "theme", key);
    }

    public string CacheKey { get; }

    public string ThemeDirectory { get; }

    public ThemeExtractionResult? TryLoadCached()
    {
        try
        {
            string keyPath = Path.Combine(ThemeDirectory, "cache.key");
            string manifestPath = Path.Combine(ThemeDirectory, "metadata.json");
            if (!File.Exists(keyPath) || !File.Exists(manifestPath))
            {
                return null;
            }

            if (!string.Equals(File.ReadAllText(keyPath), CacheKey, StringComparison.Ordinal))
            {
                return null;
            }

            ThemeCacheManifest? manifest = JsonSerializer.Deserialize<ThemeCacheManifest>(File.ReadAllText(manifestPath), ManifestJsonOptions);
            if (manifest == null || manifest.ExtractorVersion != ExtractorVersion)
            {
                return null;
            }

            var images = new Dictionary<string, ThemeImageAsset>(StringComparer.Ordinal);
            foreach ((string role, ThemeCachedImage image) in manifest.Images)
            {
                string pngPath = Path.Combine(ThemeDirectory, image.File);
                if (!File.Exists(pngPath))
                {
                    return null;
                }

                images[role] = new ThemeImageAsset(
                    pngPath,
                    image.Width,
                    image.Height,
                    new GameAssetBorder(image.Left, image.Bottom, image.Right, image.Top));
            }

            var fonts = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach ((string role, ThemeCachedFont font) in manifest.Fonts)
            {
                string fontPath = Path.Combine(ThemeDirectory, font.File);
                if (!File.Exists(fontPath))
                {
                    return null;
                }

                fonts[role] = fontPath;
            }

            return new ThemeExtractionResult(ThemeDirectory, images, fonts, manifest.GameVersion, manifest.UnityVersion);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return null;
        }
    }

    public async Task<ThemeExtractionResult> ExtractAsync(
        UnityGameData gameData,
        CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(ThemeDirectory);
        string? gameVersion = gameData.GameVersion?.SemVer ?? gameData.GameVersion?.Raw;
        string? unityVersion = string.IsNullOrEmpty(gameData.UnityVersion) ? null : gameData.UnityVersion;

        var images = new Dictionary<string, ThemeImageAsset>(StringComparer.Ordinal);
        var fonts = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach ((string role, ThemeRoleEntry entry) in _map.Roles)
        {
            cancellationToken.ThrowIfCancellationRequested();

            GameAssetInfo? info = Resolve(gameData, entry);
            if (info == null)
            {
                continue;
            }

            try
            {
                if (entry.AssetKind == ThemeAssetKind.Font)
                {
                    byte[]? data = gameData.ReadFontData(info);
                    if (data == null || data.Length == 0)
                    {
                        continue;
                    }

                    string fontFile = GameAssetNaming.SanitizeFileName(role) + GameAssetNaming.DetectFontExtension(data);
                    string fontPath = Path.Combine(ThemeDirectory, fontFile);
                    await WriteAtomicAsync(fontPath, data, cancellationToken);
                    fonts[role] = fontPath;
                    continue;
                }

                byte[]? png = entry.AssetKind == ThemeAssetKind.Sprite
                    ? gameData.ReadSpritePng(info)
                    : gameData.ReadTexturePng(info);
                if (png == null || png.Length == 0)
                {
                    continue;
                }

                string pngFile = GameAssetNaming.SanitizeFileName(role) + ".png";
                string pngPath = Path.Combine(ThemeDirectory, pngFile);
                await WriteAtomicAsync(pngPath, png, cancellationToken);

                (int width, int height) = ReadPngSize(png);
                GameAssetBorder border = ResolveBorder(entry, info);
                images[role] = new ThemeImageAsset(pngPath, width, height, border);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
            }
        }

        await WriteCacheMarkersAsync(images, fonts, gameVersion, unityVersion, cancellationToken);
        return new ThemeExtractionResult(ThemeDirectory, images, fonts, gameVersion, unityVersion);
    }

    public static GameAssetInfo? Resolve(UnityGameData gameData, ThemeRoleEntry entry)
    {
        GameAssetKind kind = ToGameAssetKind(entry.AssetKind);
        if (!string.IsNullOrEmpty(entry.Source) && entry.PathId is { } pathId)
        {
            GameAssetInfo? hinted = gameData.FindAsset(entry.Source, pathId, kind);
            if (hinted != null && string.Equals(hinted.Name, entry.Name, StringComparison.OrdinalIgnoreCase))
            {
                return hinted;
            }
        }

        return gameData.FindAssetByName(entry.Name, kind, entry.Source);
    }

    private static GameAssetKind ToGameAssetKind(ThemeAssetKind kind) => kind switch
    {
        ThemeAssetKind.Font => GameAssetKind.Font,
        ThemeAssetKind.Texture => GameAssetKind.Texture2D,
        _ => GameAssetKind.Sprite,
    };

    private static GameAssetBorder ResolveBorder(ThemeRoleEntry entry, GameAssetInfo info)
    {
        GameAssetBorder? assetBorder = info.Border;
        if (assetBorder.HasValue && !IsZero(assetBorder.Value))
        {
            return assetBorder.Value;
        }

        GameAssetBorder? overrideBorder = entry.GetBorder();
        if (overrideBorder.HasValue)
        {
            return overrideBorder.Value;
        }

        return assetBorder ?? new GameAssetBorder(0, 0, 0, 0);
    }

    private static bool IsZero(GameAssetBorder border) =>
        border.Left == 0 && border.Bottom == 0 && border.Right == 0 && border.Top == 0;

    private async Task WriteCacheMarkersAsync(
        Dictionary<string, ThemeImageAsset> images,
        Dictionary<string, string> fonts,
        string? gameVersion,
        string? unityVersion,
        CancellationToken cancellationToken)
    {
        await File.WriteAllTextAsync(Path.Combine(ThemeDirectory, "cache.key"), CacheKey, cancellationToken);

        var manifest = new ThemeCacheManifest(ExtractorVersion, new(StringComparer.Ordinal), new(StringComparer.Ordinal), gameVersion, unityVersion);
        foreach ((string role, ThemeImageAsset asset) in images)
        {
            manifest.Images[role] = new ThemeCachedImage(
                Path.GetFileName(asset.PngPath),
                asset.Width,
                asset.Height,
                asset.Border.Left,
                asset.Border.Bottom,
                asset.Border.Right,
                asset.Border.Top);
        }

        foreach ((string role, string fontPath) in fonts)
        {
            manifest.Fonts[role] = new ThemeCachedFont(Path.GetFileName(fontPath));
        }

        string json = JsonSerializer.Serialize(manifest, ManifestJsonOptions);
        await WriteAtomicTextAsync(Path.Combine(ThemeDirectory, "metadata.json"), json, cancellationToken);
    }

    private static async Task WriteAtomicAsync(string path, byte[] data, CancellationToken cancellationToken)
    {
        string temp = path + ".tmp";
        await File.WriteAllBytesAsync(temp, data, cancellationToken);
        File.Move(temp, path, overwrite: true);
    }

    private static async Task WriteAtomicTextAsync(string path, string text, CancellationToken cancellationToken)
    {
        string temp = path + ".tmp";
        await File.WriteAllTextAsync(temp, text, cancellationToken);
        File.Move(temp, path, overwrite: true);
    }

    private static (int Width, int Height) ReadPngSize(byte[] png)
    {
        if (png.Length >= 24 && png[1] == (byte)'P' && png[2] == (byte)'N' && png[3] == (byte)'G')
        {
            int width = ReadBigEndianUInt32(png, 16);
            int height = ReadBigEndianUInt32(png, 20);
            if (width > 0 && height > 0)
            {
                return (width, height);
            }
        }

        return (0, 0);
    }

    private static int ReadBigEndianUInt32(byte[] data, int offset) =>
        (data[offset] << 24) | (data[offset + 1] << 16) | (data[offset + 2] << 8) | data[offset + 3];
}

public sealed record ThemeImageAsset(string PngPath, int Width, int Height, GameAssetBorder Border);

public sealed record ThemeExtractionResult(
    string ThemeDirectory,
    IReadOnlyDictionary<string, ThemeImageAsset> Images,
    IReadOnlyDictionary<string, string> Fonts,
    string? GameVersion = null,
    string? UnityVersion = null);

public sealed record ThemeCacheManifest(
    int ExtractorVersion,
    Dictionary<string, ThemeCachedImage> Images,
    Dictionary<string, ThemeCachedFont> Fonts,
    string? GameVersion = null,
    string? UnityVersion = null);

public sealed record ThemeCachedImage(string File, int Width, int Height, float Left, float Bottom, float Right, float Top);

public sealed record ThemeCachedFont(string File);
