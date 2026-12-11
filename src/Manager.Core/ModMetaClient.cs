using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using ModDb.Models;

namespace Manager.Core;

public interface IModMetaClient
{
    ModMetaIndex? Current { get; }

    bool IsLocal { get; }

    Task<ModMetaIndex?> LoadAsync(string? metaUrl, CancellationToken cancellationToken = default);
}

public sealed class ModMetaClient : IModMetaClient
{
    public const string DefaultMetaUrl = "https://constance.itsthesky.net/api/v1/meta.json";

    private const string CacheFileName = "meta.json";
    private const string MetaFileName = "meta.json.meta";
    private const long MaxResponseBytes = 16 * 1024 * 1024;
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(15);

    private static readonly JsonSerializerOptions MetaSerializerOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    private readonly HttpClient _http;
    private readonly IAppPaths _paths;
    private readonly ILogger<ModMetaClient> _logger;
    private readonly SemaphoreSlim _loadLock = new(1, 1);
    private ModMetaIndex? _current;
    private bool _isLocal;

    public ModMetaClient(HttpClient httpClient, IAppPaths paths, ILogger<ModMetaClient>? logger = null)
    {
        _http = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
        _paths = paths ?? throw new ArgumentNullException(nameof(paths));
        _logger = logger ?? NullLogger<ModMetaClient>.Instance;
    }

    public ModMetaIndex? Current => Volatile.Read(ref _current);

    public bool IsLocal => Volatile.Read(ref _isLocal);

    public async Task<ModMetaIndex?> LoadAsync(string? metaUrl, CancellationToken cancellationToken = default)
    {
        await _loadLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ModMetaIndex? result;
            bool local = false;
            if (string.IsNullOrWhiteSpace(metaUrl))
            {
                result = null;
            }
            else
            {
                string normalized = NormalizeUrl(metaUrl);
                if (PackageSource.IsLocal(normalized))
                {
                    local = true;
                    result = LoadLocal(normalized);
                }
                else
                {
                    result = await LoadRemoteAsync(normalized, cancellationToken).ConfigureAwait(false);
                    result = result == null ? null : ResolveRelativeUrls(result, normalized);
                }
            }

            Volatile.Write(ref _isLocal, local);
            Volatile.Write(ref _current, result);
            return result;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "The mod meta index could not be loaded.");
            return null;
        }
        finally
        {
            _loadLock.Release();
        }
    }

    private ModMetaIndex? LoadLocal(string url)
    {
        string path = PackageSource.ResolveLocalPath(url);
        try
        {
            return File.Exists(path) ? ParseSupported(File.ReadAllText(path)) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "The local mod meta file could not be read.");
            return null;
        }
    }

    private async Task<ModMetaIndex?> LoadRemoteAsync(string url, CancellationToken cancellationToken)
    {
        string cachePath = Path.Combine(_paths.DatabaseCacheDirectory, CacheFileName);
        string metaPath = Path.Combine(_paths.DatabaseCacheDirectory, MetaFileName);

        ModMetaIndex? cached = TryReadCache(cachePath);
        CacheMetadata? metadata = ReadMetadata(metaPath);
        if (metadata != null && !string.Equals(metadata.Url, url, StringComparison.Ordinal))
        {
            metadata = null;
            cached = null;
        }

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            if (cached != null && !string.IsNullOrEmpty(metadata?.ETag))
            {
                request.Headers.TryAddWithoutValidation("If-None-Match", metadata.ETag);
            }

            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            linked.CancelAfter(RequestTimeout);
            using HttpResponseMessage response = await _http.SendAsync(request, linked.Token).ConfigureAwait(false);

            if (response.StatusCode == HttpStatusCode.NotModified)
            {
                return cached;
            }

            if (!response.IsSuccessStatusCode)
            {
                _logger.LogWarning("The meta index responded with {Status}.", (int)response.StatusCode);
                return cached;
            }

            string? json = await ReadCappedAsync(response, linked.Token).ConfigureAwait(false);
            if (json == null)
            {
                _logger.LogWarning("The meta index response exceeds {Limit} bytes; ignored.", MaxResponseBytes);
                return cached;
            }

            ModMetaIndex? parsed = ParseSupported(json);
            if (parsed == null)
            {
                return cached;
            }

            await WriteCacheAsync(cachePath, metaPath, json, url, response, cancellationToken).ConfigureAwait(false);
            return parsed;
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested &&
            ex is HttpRequestException or IOException or TaskCanceledException)
        {
            _logger.LogWarning(ex, "The meta index could not be reached; using the cache if any.");
            return cached;
        }
    }

    private static async Task<string?> ReadCappedAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        if (response.Content.Headers.ContentLength > MaxResponseBytes)
        {
            return null;
        }

        await using Stream stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var buffer = new MemoryStream();
        byte[] chunk = new byte[81920];
        int read;
        while ((read = await stream.ReadAsync(chunk, cancellationToken).ConfigureAwait(false)) > 0)
        {
            if (buffer.Length + read > MaxResponseBytes)
            {
                return null;
            }

            buffer.Write(chunk, 0, read);
        }

        return System.Text.Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length);
    }

    public static string NormalizeUrl(string url)
    {
        string trimmed = url.Trim();
        if (trimmed.Length == 0 || PackageSource.IsHttpUrl(trimmed) || trimmed.StartsWith("file://", StringComparison.OrdinalIgnoreCase)
            || Path.IsPathRooted(trimmed) || PackageSource.IsUnc(trimmed) || File.Exists(trimmed))
        {
            return trimmed;
        }

        return LooksLikeHostUrl(trimmed) ? "https://" + trimmed : trimmed;
    }

    private static bool LooksLikeHostUrl(string value)
    {
        int slash = value.IndexOf('/');
        if (slash <= 0 || slash == value.Length - 1 || value.Contains(' ') || value.Contains('\\'))
        {
            return false;
        }

        string host = value[..slash];
        int colon = host.LastIndexOf(':');
        if (colon >= 0)
        {
            if (!int.TryParse(host.AsSpan(colon + 1), out _))
            {
                return false;
            }

            host = host[..colon];
        }

        return host.Contains('.') && Uri.CheckHostName(host) == UriHostNameType.Dns && !host.StartsWith('.') && !host.EndsWith('.');
    }

    // On Unix, "/path" parses as an absolute file:// URI, so only http(s) counts as already absolute.
    private static bool IsHttpUrl(string value) =>
        Uri.TryCreate(value, UriKind.Absolute, out Uri? uri) && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);

    private static ModMetaIndex ResolveRelativeUrls(ModMetaIndex index, string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out Uri? baseUri))
        {
            return index;
        }

        string Resolve(string value) =>
            string.IsNullOrWhiteSpace(value) || IsHttpUrl(value)
                ? value
                : Uri.TryCreate(baseUri, value, out Uri? resolved) ? resolved.AbsoluteUri : value;

        ModMetaImage? ResolveImage(ModMetaImage? image) =>
            image is null ? null : image with { Url = Resolve(image.Url), ThumbUrl = Resolve(image.ThumbUrl) };

        var mods = new Dictionary<string, ModMeta>(index.Mods.Count, StringComparer.Ordinal);
        foreach ((string key, ModMeta meta) in index.Mods)
        {
            mods[key] = meta with
            {
                PageUrl = Resolve(meta.PageUrl),
                Banner = ResolveImage(meta.Banner),
                Screenshots = meta.Screenshots.Select(s => ResolveImage(s)!).ToList(),
            };
        }

        return index with { Mods = mods };
    }

    private ModMetaIndex? ParseSupported(string json)
    {
        try
        {
            ModMetaIndex index = ModDbJson.DeserializeModMetaIndex(json);
            return index.IsSchemaSupported ? index : null;
        }
        catch (ModDbJsonException ex)
        {
            _logger.LogWarning(ex, "The meta index could not be parsed.");
            return null;
        }
    }

    private ModMetaIndex? TryReadCache(string cachePath)
    {
        try
        {
            return File.Exists(cachePath) ? ParseSupported(File.ReadAllText(cachePath)) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static CacheMetadata? ReadMetadata(string metaPath)
    {
        try
        {
            return File.Exists(metaPath)
                ? JsonSerializer.Deserialize<CacheMetadata>(File.ReadAllText(metaPath), MetaSerializerOptions)
                : null;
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
        string url,
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        try
        {
            Directory.CreateDirectory(_paths.DatabaseCacheDirectory);
            await WriteAtomicAsync(cachePath, json, cancellationToken).ConfigureAwait(false);
            CacheMetadata metadata = new() { Url = url, ETag = response.Headers.ETag?.ToString() };
            await WriteAtomicAsync(
                metaPath,
                JsonSerializer.Serialize(metadata, MetaSerializerOptions),
                cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "The meta index cache could not be updated.");
        }
    }

    private static async Task WriteAtomicAsync(string path, string content, CancellationToken cancellationToken)
    {
        string tempPath = path + ".tmp";
        await File.WriteAllTextAsync(tempPath, content, cancellationToken).ConfigureAwait(false);
        File.Move(tempPath, path, overwrite: true);
    }

    private sealed record CacheMetadata
    {
        public string? Url { get; init; }

        public string? ETag { get; init; }
    }
}
