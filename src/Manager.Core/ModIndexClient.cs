using System.Globalization;
using System.Net;
using System.Text.Json;
using ModDb.Models;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Manager.Core;

public enum ModIndexSource
{
    Network,
    Cache,
}

public sealed record ModIndexLoadResult
{
    public ModDatabase? Database { get; init; }

    public ModIndexSource? Source { get; init; }

    public DateTimeOffset? LastUpdated { get; init; }

    public string? Error { get; init; }

    // Non-fatal note when a fallback copy was used (Success stays true).
    public string? Warning { get; init; }

    public bool SchemaUnsupported { get; init; }

    public bool IsLocal { get; init; }

    public bool Success => Database is not null;
}

public interface IModIndexClient
{
    ModDatabase? CachedDatabase { get; }

    ModIndexSource? Source { get; }

    DateTimeOffset? LastUpdated { get; }

    ModIndexLoadResult? Current { get; }

    Task<ModIndexLoadResult> LoadAsync(string databaseUrl, CancellationToken cancellationToken = default);
}

public sealed class ModIndexClient : IModIndexClient
{
    public const string DefaultDatabaseUrl = "https://constance-modding.github.io/mod-db/database.json";

    private const string CacheFileName = "database.json";
    private const string MetaFileName = "database.json.meta";

    private static readonly JsonSerializerOptions MetaSerializerOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
    };

    private readonly HttpClient _http;
    private readonly IAppPaths _paths;
    private readonly ILogger<ModIndexClient> _logger;
    private readonly SemaphoreSlim _loadLock = new(1, 1);
    private ModIndexLoadResult? _current;

    public ModIndexClient(HttpClient httpClient, IAppPaths paths, ILogger<ModIndexClient>? logger = null)
    {
        _http = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
        _paths = paths ?? throw new ArgumentNullException(nameof(paths));
        _logger = logger ?? NullLogger<ModIndexClient>.Instance;
    }

    public ModIndexLoadResult? Current => Volatile.Read(ref _current);

    public ModDatabase? CachedDatabase => Current?.Database;

    public ModIndexSource? Source => Current?.Source;

    public DateTimeOffset? LastUpdated => Current?.LastUpdated;

    public async Task<ModIndexLoadResult> LoadAsync(string databaseUrl, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(databaseUrl))
        {
            databaseUrl = DefaultDatabaseUrl;
        }

        await _loadLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await LoadCoreAsync(databaseUrl, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _loadLock.Release();
        }
    }

    private async Task<ModIndexLoadResult> LoadCoreAsync(string databaseUrl, CancellationToken cancellationToken)
    {
        if (PackageSource.IsLocal(databaseUrl))
        {
            return LoadLocal(databaseUrl);
        }

        string cachePath = Path.Combine(_paths.DatabaseCacheDirectory, CacheFileName);
        string metaPath = Path.Combine(_paths.DatabaseCacheDirectory, MetaFileName);

        ModDatabase? cached = TryReadCachedDatabase(cachePath);
        CacheMetadata? metadata = ReadMetadata(metaPath);
        if (metadata != null && !string.Equals(metadata.Url, databaseUrl, StringComparison.Ordinal))
        {
            metadata = null;
            cached = null;
        }

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, databaseUrl);
            // Conditional headers are only useful (and only safe) when the cached copy parsed.
            if (cached != null && metadata != null)
            {
                if (!string.IsNullOrEmpty(metadata.ETag))
                {
                    request.Headers.TryAddWithoutValidation("If-None-Match", metadata.ETag);
                }

                if (metadata.LastModified is DateTimeOffset lastModified)
                {
                    request.Headers.TryAddWithoutValidation(
                        "If-Modified-Since",
                        lastModified.ToUniversalTime().ToString("r", CultureInfo.InvariantCulture));
                }
            }

            using HttpResponseMessage response = await _http.SendAsync(request, cancellationToken).ConfigureAwait(false);

            if (response.StatusCode == HttpStatusCode.NotModified)
            {
                if (cached != null)
                {
                    ModIndexLoadResult result = new()
                    {
                        Database = cached,
                        Source = ModIndexSource.Cache,
                        LastUpdated = cached.GeneratedAt,
                    };
                    Publish(result);
                    return result;
                }

                using var resend = new HttpRequestMessage(HttpMethod.Get, databaseUrl);
                using HttpResponseMessage resendResponse =
                    await _http.SendAsync(resend, cancellationToken).ConfigureAwait(false);
                if (resendResponse.StatusCode == HttpStatusCode.NotModified)
                {
                    return FallbackToCache(cachePath, "The index reported no change but no cached copy was found.");
                }

                if (!resendResponse.IsSuccessStatusCode)
                {
                    return FallbackToCache(
                        cachePath,
                        $"The index responded with {(int)resendResponse.StatusCode} {resendResponse.ReasonPhrase}.");
                }

                return await HandleSuccessAsync(
                    resendResponse, cachePath, metaPath, databaseUrl, cancellationToken).ConfigureAwait(false);
            }

            if (!response.IsSuccessStatusCode)
            {
                return FallbackToCache(
                    cachePath,
                    $"The index responded with {(int)response.StatusCode} {response.ReasonPhrase}.");
            }

            return await HandleSuccessAsync(response, cachePath, metaPath, databaseUrl, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested &&
            ex is HttpRequestException or IOException or TaskCanceledException)
        {
            _logger.LogWarning(ex, "The index could not be reached; falling back to the cache.");
            return FallbackToCache(cachePath, $"The index could not be reached: {ex.Message}");
        }
    }

    private ModIndexLoadResult LoadLocal(string url)
    {
        string path = PackageSource.ResolveLocalPath(url);
        try
        {
            if (!File.Exists(path))
            {
                return LocalFailure($"The local database file was not found: {path}");
            }

            ModDatabase database = ModDbJson.DeserializeModDatabase(File.ReadAllText(path));
            if (!database.IsSchemaSupported)
            {
                return new ModIndexLoadResult
                {
                    Error = SchemaError(database.SchemaVersion),
                    SchemaUnsupported = true,
                    IsLocal = true,
                };
            }

            ModIndexLoadResult result = new()
            {
                Database = database,
                Source = ModIndexSource.Network,
                LastUpdated = database.GeneratedAt,
                IsLocal = true,
            };
            Publish(result);
            return result;
        }
        catch (Exception ex) when (ex is ModDbJsonException or IOException or UnauthorizedAccessException)
        {
            return LocalFailure($"The local database could not be read: {ex.Message}");
        }
    }

    private async Task<ModIndexLoadResult> HandleSuccessAsync(
        HttpResponseMessage response,
        string cachePath,
        string metaPath,
        string databaseUrl,
        CancellationToken cancellationToken)
    {
        string json = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        ModDatabase database;
        try
        {
            database = ModDbJson.DeserializeModDatabase(json);
        }
        catch (ModDbJsonException ex)
        {
            return FallbackToCache(cachePath, $"The index database could not be parsed: {ex.Message}");
        }

        if (!database.IsSchemaSupported)
        {
            ModIndexLoadResult fallback = FallbackToCache(cachePath, SchemaError(database.SchemaVersion));
            return fallback with { SchemaUnsupported = true };
        }

        await WriteCacheAsync(cachePath, metaPath, json, databaseUrl, response, cancellationToken)
            .ConfigureAwait(false);

        ModIndexLoadResult result = new()
        {
            Database = database,
            Source = ModIndexSource.Network,
            LastUpdated = database.GeneratedAt,
        };
        Publish(result);
        return result;
    }

    private ModIndexLoadResult FallbackToCache(string cachePath, string warning)
    {
        ModDatabase? cached = TryReadCachedDatabase(cachePath);
        if (cached == null)
        {
            return new ModIndexLoadResult { Error = warning };
        }

        ModIndexLoadResult result = new()
        {
            Database = cached,
            Source = ModIndexSource.Cache,
            LastUpdated = cached.GeneratedAt,
            Warning = warning,
        };
        Publish(result);
        return result;
    }

    private ModDatabase? TryReadCachedDatabase(string cachePath)
    {
        try
        {
            if (!File.Exists(cachePath))
            {
                return null;
            }

            ModDatabase database = ModDbJson.DeserializeModDatabase(File.ReadAllText(cachePath));
            return database.IsSchemaSupported ? database : null;
        }
        catch (Exception ex) when (ex is ModDbJsonException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private CacheMetadata? ReadMetadata(string metaPath)
    {
        try
        {
            if (!File.Exists(metaPath))
            {
                return null;
            }

            return JsonSerializer.Deserialize<CacheMetadata>(File.ReadAllText(metaPath), MetaSerializerOptions);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private async Task WriteCacheAsync(
        string cachePath,
        string metaPath,
        string json,
        string databaseUrl,
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        try
        {
            Directory.CreateDirectory(_paths.DatabaseCacheDirectory);
            await WriteAtomicAsync(cachePath, json, cancellationToken).ConfigureAwait(false);
            CacheMetadata metadata = new()
            {
                Url = databaseUrl,
                ETag = response.Headers.ETag?.ToString(),
                LastModified = response.Content.Headers.LastModified,
                FetchedAt = DateTimeOffset.UtcNow,
            };
            await WriteAtomicAsync(
                metaPath,
                JsonSerializer.Serialize(metadata, MetaSerializerOptions),
                cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "The index cache could not be updated.");
        }
    }

    private static async Task WriteAtomicAsync(string path, string content, CancellationToken cancellationToken)
    {
        string tempPath = path + ".tmp";
        await File.WriteAllTextAsync(tempPath, content, cancellationToken).ConfigureAwait(false);
        File.Move(tempPath, path, overwrite: true);
    }

    private void Publish(ModIndexLoadResult result)
    {
        if (result.Database != null)
        {
            Volatile.Write(ref _current, result);
        }
    }

    private static ModIndexLoadResult LocalFailure(string error) => new()
    {
        Error = error,
        IsLocal = true,
    };

    private static string SchemaError(int schemaVersion) =>
        $"Unsupported database schema version {schemaVersion}; supported versions are 1..{ModDatabase.CurrentSchemaVersion}.";

    private sealed record CacheMetadata
    {
        public string? Url { get; init; }

        public string? ETag { get; init; }

        public DateTimeOffset? LastModified { get; init; }

        public DateTimeOffset? FetchedAt { get; init; }
    }
}