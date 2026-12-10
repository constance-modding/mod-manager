using System.Text.Json;
using System.Text.Json.Serialization;
using Manager.Core.GameData;
using ModDb.Models;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Manager.Core;

public enum GameVersionSource
{
    None,
    ConstanceKit,
    GameData,
}

public sealed record GameVersionInfo
{
    public string? GameVersion { get; init; }

    public string? RawGameVersion { get; init; }

    public string? UnityVersion { get; init; }

    public string? SteamBuildId { get; init; }

    public GameVersionSource Source { get; init; }

    public bool IsKnown => !string.IsNullOrWhiteSpace(GameVersion);
}

public interface IGameVersionProvider
{
    Task<GameVersionInfo> GetVersionAsync(GameInstall? install, CancellationToken cancellationToken = default);
}

public sealed class GameVersionProvider : IGameVersionProvider
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    private static readonly JsonSerializerOptions CacheOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly IAppPaths? _paths;
    private readonly ILogger<GameVersionProvider> _logger;

    public GameVersionProvider(IAppPaths? paths = null, ILogger<GameVersionProvider>? logger = null)
    {
        _paths = paths;
        _logger = logger ?? NullLogger<GameVersionProvider>.Instance;
    }

    public Task<GameVersionInfo> GetVersionAsync(GameInstall? install, CancellationToken cancellationToken = default) =>
        Task.Run(() => install == null ? new GameVersionInfo() : Resolve(install, cancellationToken), cancellationToken);

    private GameVersionInfo Resolve(GameInstall install, CancellationToken cancellationToken)
    {
        try
        {
            GameVersionInfo? cached = LoadCache(install);
            if (cached != null)
            {
                return cached;
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "game-version cache could not be read.");
        }

        GameVersionInfo? kit = ReadFromConstanceKit(install.Path);
        GameVersionInfo info = kit is { IsKnown: true } && !IsStale(install.Path, kit)
            ? kit with { Source = GameVersionSource.ConstanceKit, SteamBuildId = install.SteamBuildId }
            : ReadFromGameData(install);

        SaveCache(install, info);
        return info;
    }

    private GameVersionInfo ReadFromGameData(GameInstall install)
    {
        string? raw = null;
        try
        {
            string cacheDirectory = _paths?.ThemeCacheDirectory ?? Path.Combine(Path.GetTempPath(), "ConstanceModManager-theme");
            using UnityGameData data = UnityGameData.Open(
                install.Path,
                cacheDirectory,
                static path => Path.GetFileName(path).Equals("data.unity3d", StringComparison.OrdinalIgnoreCase)
                    || Path.GetFileName(path).Equals("globalgamemanagers", StringComparison.OrdinalIgnoreCase),
                CancellationToken.None);
            raw = data.ApplicationVersion;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "The raw game version could not be read from the game bundles.");
            return new GameVersionInfo { SteamBuildId = install.SteamBuildId };
        }

        if (raw == null || !GameVersionParser.TryParse(raw, out SemVersion? version))
        {
            return new GameVersionInfo { SteamBuildId = install.SteamBuildId, RawGameVersion = raw };
        }

        return new GameVersionInfo
        {
            GameVersion = version!.ToString(),
            RawGameVersion = raw,
            Source = GameVersionSource.GameData,
            SteamBuildId = install.SteamBuildId,
        };
    }

    private static GameVersionInfo? ReadFromConstanceKit(string gameDirectory)
    {
        string path = Path.Combine(gameDirectory, "BepInEx", "config", "constancekit", "game.json");
        try
        {
            if (!File.Exists(path))
            {
                return null;
            }

            GameVersionFile? file = JsonSerializer.Deserialize<GameVersionFile>(File.ReadAllText(path), SerializerOptions);
            string? raw = file?.GameVersion;
            if (raw != null && GameVersionParser.TryParse(raw, out SemVersion? version))
            {
                return new GameVersionInfo
                {
                    GameVersion = version!.ToString(),
                    RawGameVersion = raw,
                    UnityVersion = file?.UnityVersion,
                };
            }

            return new GameVersionInfo { UnityVersion = file?.UnityVersion };
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static bool IsStale(string gameDirectory, GameVersionInfo kitInfo)
    {
        try
        {
            string dataFile = Path.Combine(GameFileScanner.ResolveDataDirectory(gameDirectory), "data.unity3d");
            if (!File.Exists(dataFile) || kitInfo.RawGameVersion == null)
            {
                return false;
            }

            return File.GetLastWriteTimeUtc(dataFile) > File.GetLastWriteTimeUtc(
                Path.Combine(gameDirectory, "BepInEx", "config", "constancekit", "game.json"));
        }
        catch (IOException)
        {
            return false;
        }
    }

    private string? CacheFilePath => _paths == null ? null : Path.Combine(_paths.DataDirectory, "cache", "game-version.json");

    private GameVersionInfo? LoadCache(GameInstall install)
    {
        string? path = CacheFilePath;
        if (path == null || !File.Exists(path))
        {
            return null;
        }

        CachedVersion? cached = JsonSerializer.Deserialize<CachedVersion>(File.ReadAllText(path), CacheOptions);
        if (cached == null || !MatchesKey(cached, install))
        {
            return null;
        }

        return new GameVersionInfo
        {
            GameVersion = cached.GameVersion,
            RawGameVersion = cached.RawGameVersion,
            UnityVersion = cached.UnityVersion,
            Source = cached.Source,
            SteamBuildId = install.SteamBuildId,
        };
    }

    private void SaveCache(GameInstall install, GameVersionInfo info)
    {
        string? path = CacheFilePath;
        if (path == null || !info.IsKnown)
        {
            return;
        }

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            string dataFile = Path.Combine(GameFileScanner.ResolveDataDirectory(install.Path), "data.unity3d");
            var cached = new CachedVersion
            {
                GameVersion = info.GameVersion,
                RawGameVersion = info.RawGameVersion,
                UnityVersion = info.UnityVersion,
                Source = info.Source,
                GameDirectory = install.Path,
                SteamBuildId = install.SteamBuildId,
                DataFileLength = File.Exists(dataFile) ? new FileInfo(dataFile).Length : 0,
                DataFileTicks = File.Exists(dataFile) ? File.GetLastWriteTimeUtc(dataFile).Ticks : 0,
            };

            string tempPath = path + ".tmp";
            File.WriteAllText(tempPath, JsonSerializer.Serialize(cached, CacheOptions));
            File.Move(tempPath, path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogDebug(ex, "game-version cache could not be written.");
        }
    }

    private static bool MatchesKey(CachedVersion cached, GameInstall install)
    {
        string dataFile = Path.Combine(GameFileScanner.ResolveDataDirectory(install.Path), "data.unity3d");
        long length = 0;
        long ticks = 0;
        try
        {
            if (File.Exists(dataFile))
            {
                length = new FileInfo(dataFile).Length;
                ticks = File.GetLastWriteTimeUtc(dataFile).Ticks;
            }
        }
        catch (IOException)
        {
        }

        return string.Equals(cached.GameDirectory, install.Path, StringComparison.OrdinalIgnoreCase)
            && string.Equals(cached.SteamBuildId, install.SteamBuildId, StringComparison.OrdinalIgnoreCase)
            && cached.DataFileLength == length
            && cached.DataFileTicks == ticks;
    }

    private sealed class CachedVersion
    {
        public string? GameVersion { get; init; }

        public string? RawGameVersion { get; init; }

        public string? UnityVersion { get; init; }

        public GameVersionSource Source { get; init; }

        public string? GameDirectory { get; init; }

        public string? SteamBuildId { get; init; }

        public long DataFileLength { get; init; }

        public long DataFileTicks { get; init; }
    }

    private sealed record GameVersionFile
    {
        [JsonPropertyName("gameVersion")]
        public string? GameVersion { get; init; }

        [JsonPropertyName("unityVersion")]
        public string? UnityVersion { get; init; }
    }
}