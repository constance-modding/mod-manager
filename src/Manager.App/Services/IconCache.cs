using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using Avalonia.Media.Imaging;
using Manager.Core;

namespace Manager.App.Services;

public sealed class IconCache
{
    private const long MaxIconBytes = 4 * 1024 * 1024;
    private const long MaxImageBytes = 16 * 1024 * 1024;
    private const int IconDecodeWidth = 64;
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(15);

    private static readonly string[] AllowedExtensions = [".png", ".jpg", ".jpeg", ".webp", ".gif", ".bmp"];

    private readonly HttpClient _httpClient;
    private readonly string _cacheDirectory;

    public IconCache(IAppPaths paths, HttpClient httpClient)
    {
        _httpClient = httpClient;
        _cacheDirectory = Path.Combine(paths.DataDirectory, "icons");
    }

    public async Task<Bitmap?> LoadAsync(string? urlOrPath, CancellationToken cancellationToken = default, bool databaseIsLocal = false, int? decodeWidth = IconDecodeWidth)
    {
        if (string.IsNullOrWhiteSpace(urlOrPath))
        {
            return null;
        }

        try
        {
            byte[] bytes = await GetBytesAsync(urlOrPath.Trim(), cancellationToken, databaseIsLocal, decodeWidth is null or > IconDecodeWidth ? MaxImageBytes : MaxIconBytes);
            if (bytes.Length == 0)
            {
                return null;
            }

            return await Task.Run(() =>
            {
                using var stream = new MemoryStream(bytes);
                return decodeWidth is int width
                    ? Bitmap.DecodeToWidth(stream, width, BitmapInterpolationMode.MediumQuality)
                    : new Bitmap(stream);
            }, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return null;
        }
    }

    private async Task<byte[]> GetBytesAsync(string urlOrPath, CancellationToken cancellationToken, bool databaseIsLocal, long maxBytes)
    {
        string? localPath = ResolveLocalPath(urlOrPath, databaseIsLocal);
        if (localPath != null)
        {
            return File.Exists(localPath)
                ? await File.ReadAllBytesAsync(localPath, cancellationToken)
                : [];
        }

        if (!Uri.TryCreate(urlOrPath, UriKind.Absolute, out Uri? uri))
        {
            return [];
        }

        Directory.CreateDirectory(_cacheDirectory);
        string cacheFile = Path.Combine(_cacheDirectory, CacheKeyName(urlOrPath));
        if (File.Exists(cacheFile))
        {
            try
            {
                return await File.ReadAllBytesAsync(cacheFile, cancellationToken);
            }
            catch (IOException)
            {
            }
        }

        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        linked.CancelAfter(RequestTimeout);
        using var response = await _httpClient.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, linked.Token);
        if (!response.IsSuccessStatusCode)
        {
            return [];
        }

        byte[] bytes = await ReadWithCapAsync(response, maxBytes, linked.Token);
        if (bytes.Length == 0)
        {
            return bytes;
        }

        string tempFile = cacheFile + ".tmp";
        try
        {
            await File.WriteAllBytesAsync(tempFile, bytes, linked.Token);
            File.Move(tempFile, cacheFile, overwrite: true);
        }
        catch (IOException)
        {
        }

        return bytes;
    }

    private static string? ResolveLocalPath(string urlOrPath, bool databaseIsLocal)
    {
        if (!databaseIsLocal)
        {
            return null;
        }

        if (Uri.TryCreate(urlOrPath, UriKind.Absolute, out Uri? uri))
        {
            return uri.Scheme == Uri.UriSchemeFile ? uri.LocalPath : null;
        }

        return urlOrPath;
    }

    private static string CacheKeyName(string url)
    {
        string extension = Path.GetExtension(url).ToLowerInvariant();
        if (!AllowedExtensions.Contains(extension))
        {
            extension = ".png";
        }

        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(url));
        return Convert.ToHexString(hash) + extension;
    }

    private static async Task<byte[]> ReadWithCapAsync(HttpResponseMessage response, long maxBytes, CancellationToken cancellationToken)
    {
        using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var buffer = new MemoryStream();
        byte[] chunk = new byte[81920];
        int read;
        while ((read = await stream.ReadAsync(chunk, cancellationToken)) > 0)
        {
            if (buffer.Length + read > maxBytes)
            {
                return [];
            }

            buffer.Write(chunk, 0, read);
        }

        return buffer.ToArray();
    }
}