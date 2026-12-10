using System.Security.Cryptography;

namespace Manager.Core;

internal static class PackageCache
{
    private const long MaxDownloadBytes = 512L * 1024 * 1024;

    public static async Task<string> EnsureCachedAsync(
        string sourceUrl,
        string expectedSha256,
        long expectedSize,
        HttpClient http,
        string cacheDirectory,
        bool allowLocal,
        IProgress<double>? downloadProgress,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceUrl);
        ArgumentException.ThrowIfNullOrWhiteSpace(expectedSha256);
        ArgumentNullException.ThrowIfNull(http);

        // A remote database must never point at a local probe or a UNC share (NTLM hash leak).
        if (PackageSource.IsUnc(sourceUrl))
        {
            throw new InvalidDataException($"UNC package paths are not allowed: '{sourceUrl}'.");
        }

        if (!allowLocal && !PackageSource.IsHttpUrl(sourceUrl))
        {
            throw new InvalidDataException(
                $"The package source '{sourceUrl}' is not an http(s) URL; " +
                "local packages are only allowed when the database itself is local.");
        }

        string expected = expectedSha256.Trim().ToLowerInvariant();
        Directory.CreateDirectory(cacheDirectory);
        string cachePath = Path.Combine(cacheDirectory, expected + ".zip");

        if (File.Exists(cachePath))
        {
            if (await VerifyFileAsync(cachePath, expected, expectedSize, cancellationToken).ConfigureAwait(false))
            {
                downloadProgress?.Report(1.0);
                return cachePath;
            }

            TryDeleteFile(cachePath);
        }

        string tempPath = cachePath + "." + Guid.NewGuid().ToString("N") + ".part";
        try
        {
            await DownloadAsync(
                sourceUrl,
                tempPath,
                http,
                expectedSize,
                downloadProgress,
                cancellationToken).ConfigureAwait(false);

            long size = new FileInfo(tempPath).Length;
            if (expectedSize > 0 && size != expectedSize)
            {
                throw new InvalidDataException(
                    $"Downloaded size mismatch for '{sourceUrl}': expected {expectedSize} bytes, got {size}.");
            }

            string actualSha256 = await ComputeSha256Async(tempPath, cancellationToken).ConfigureAwait(false);
            if (!string.Equals(actualSha256, expected, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException(
                    $"SHA-256 mismatch for '{sourceUrl}': expected {expected}, got {actualSha256}.");
            }

            File.Move(tempPath, cachePath, overwrite: true);
            return cachePath;
        }
        finally
        {
            TryDeleteFile(tempPath);
        }
    }

    private static async Task DownloadAsync(
        string sourceUrl,
        string targetPath,
        HttpClient http,
        long expectedSize,
        IProgress<double>? downloadProgress,
        CancellationToken cancellationToken)
    {
        if (PackageSource.IsLocal(sourceUrl))
        {
            string localPath = PackageSource.ResolveLocalPath(sourceUrl);
            if (!File.Exists(localPath))
            {
                throw new FileNotFoundException($"The local package file was not found: {localPath}", localPath);
            }

            File.Copy(localPath, targetPath, overwrite: true);
            downloadProgress?.Report(1.0);
            return;
        }

        using HttpResponseMessage response = await http.GetAsync(
            sourceUrl,
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();

        await using Stream input = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        await using FileStream output = File.Create(targetPath);
        byte[] buffer = new byte[81920];
        long total = 0;
        int lastPercent = -1;
        int read;
        while ((read = await input.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
        {
            total += read;
            if (total > MaxDownloadBytes)
            {
                throw new InvalidDataException(
                    $"The package at '{sourceUrl}' exceeds the {MaxDownloadBytes} byte download limit.");
            }

            if (downloadProgress != null && expectedSize > 0)
            {
                int percent = (int)(total * 100 / expectedSize);
                if (percent > lastPercent)
                {
                    lastPercent = percent;
                    downloadProgress.Report(Math.Min(1.0, total / (double)expectedSize));
                }
            }

            await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
        }

        downloadProgress?.Report(1.0);
    }

    private static async Task<bool> VerifyFileAsync(string path, string expectedSha256, long expectedSize, CancellationToken cancellationToken)
    {
        try
        {
            if (expectedSize > 0 && new FileInfo(path).Length != expectedSize)
            {
                return false;
            }

            string actualSha256 = await ComputeSha256Async(path, cancellationToken).ConfigureAwait(false);
            return string.Equals(actualSha256, expectedSha256, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException)
        {
            return false;
        }
    }

    private static async Task<string> ComputeSha256Async(string path, CancellationToken cancellationToken)
    {
        await using FileStream stream = File.OpenRead(path);
        byte[] hash = await SHA256.HashDataAsync(stream, cancellationToken).ConfigureAwait(false);
        return Convert.ToHexStringLower(hash);
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }
}
