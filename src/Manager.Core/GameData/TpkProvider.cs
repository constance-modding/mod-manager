using System.IO.Compression;

namespace Manager.Core.GameData;

public static class TpkProvider
{
    public const string DownloadUrl =
        "https://nightly.link/AssetRipper/Tpk/workflows/type_tree_tpk/master/lz4_file.zip";

    public const string TpkFileName = "classdata.tpk";

    public static string? EnsureTpk(string cacheDirectory) =>
        EnsureTpkAsync(cacheDirectory).GetAwaiter().GetResult();

    public static async Task<string?> EnsureTpkAsync(
        string cacheDirectory,
        CancellationToken cancellationToken = default)
    {
        try
        {
            Directory.CreateDirectory(cacheDirectory);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }

        string tpkPath = Path.Combine(cacheDirectory, TpkFileName);
        if (File.Exists(tpkPath))
        {
            return tpkPath;
        }

        string zipPath = Path.Combine(cacheDirectory, "classdata-download.zip");
        string tempTpkPath = tpkPath + ".tmp";
        try
        {
            using var http = new HttpClient();
            http.Timeout = TimeSpan.FromMinutes(5);
            byte[] zipBytes = await http.GetByteArrayAsync(DownloadUrl, cancellationToken).ConfigureAwait(false);
            await File.WriteAllBytesAsync(zipPath, zipBytes, cancellationToken).ConfigureAwait(false);

            using var archive = ZipFile.OpenRead(zipPath);
            ZipArchiveEntry? tpkEntry = null;
            foreach (var entry in archive.Entries)
            {
                if (entry.FullName.EndsWith(".tpk", StringComparison.OrdinalIgnoreCase))
                {
                    tpkEntry = entry;
                    break;
                }
            }

            if (tpkEntry == null)
            {
                return null;
            }

            tpkEntry.ExtractToFile(tempTpkPath, overwrite: true);
            File.Move(tempTpkPath, tpkPath, overwrite: true);
            return tpkPath;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            TryDelete(tempTpkPath);
            return null;
        }
        finally
        {
            TryDelete(zipPath);
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (IOException)
        {
        }
    }
}