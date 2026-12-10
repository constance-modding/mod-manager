using System.IO.Compression;

namespace Manager.Core;

internal static class SafeZipExtractor
{
    private const long MaxTotalBytes = 1024L * 1024 * 1024;
    private const int MaxEntryCount = 20_000;
    private const long MaxEntryBytes = 10L * 1024 * 1024;
    private const int MaxCompressionRatio = 200;

    public static void Extract(string zipPath, string destinationDirectory, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(zipPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationDirectory);

        Directory.CreateDirectory(destinationDirectory);
        string rootFull = Path.GetFullPath(destinationDirectory);
        string rootPrefix = rootFull.EndsWith(Path.DirectorySeparatorChar)
            ? rootFull
            : rootFull + Path.DirectorySeparatorChar;
        StringComparison comparison = OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;

        using ZipArchive archive = ZipFile.OpenRead(zipPath);
        ValidateEntries(archive);
        foreach (ZipArchiveEntry entry in archive.Entries)
        {
            cancellationToken.ThrowIfCancellationRequested();

            string entryName = entry.FullName.Replace('\\', '/');
            if (entryName.Length == 0)
            {
                continue;
            }

            string targetPath = ResolveSafeTargetPath(rootFull, rootPrefix, entryName, comparison);
            if (entryName[entryName.Length - 1] == '/')
            {
                Directory.CreateDirectory(targetPath);
                continue;
            }

            string? parentDirectory = Path.GetDirectoryName(targetPath);
            if (parentDirectory != null)
            {
                Directory.CreateDirectory(parentDirectory);
            }

            entry.ExtractToFile(targetPath, overwrite: true);
        }
    }

    private static void ValidateEntries(ZipArchive archive)
    {
        int count = 0;
        long totalBytes = 0;
        foreach (ZipArchiveEntry entry in archive.Entries)
        {
            count++;
            if (count > MaxEntryCount)
            {
                throw new InvalidDataException($"The zip contains more than {MaxEntryCount} entries.");
            }

            if (entry.Length > MaxEntryBytes)
            {
                throw new InvalidDataException(
                    $"The zip entry '{entry.FullName}' exceeds the {MaxEntryBytes} byte size limit.");
            }

            if (entry.Length > 0 && entry.CompressedLength == 0)
            {
                throw new InvalidDataException($"The zip entry '{entry.FullName}' has an invalid compressed size.");
            }

            if (entry.CompressedLength > 0 && entry.Length / entry.CompressedLength > MaxCompressionRatio)
            {
                throw new InvalidDataException(
                    $"The zip entry '{entry.FullName}' has a compression ratio above {MaxCompressionRatio}:1.");
            }

            totalBytes += entry.Length;
            if (totalBytes > MaxTotalBytes)
            {
                throw new InvalidDataException($"The zip exceeds the {MaxTotalBytes} byte extraction limit.");
            }
        }
    }

    private static string ResolveSafeTargetPath(string rootFull, string rootPrefix, string entryName, StringComparison comparison)
    {
        if (entryName[0] == '/')
        {
            throw new InvalidDataException($"Zip entry '{entryName}' contains an absolute path.");
        }

        foreach (string segment in entryName.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            if (segment == "..")
            {
                throw new InvalidDataException($"Zip entry '{entryName}' attempts path traversal.");
            }

            if (segment.Contains(':'))
            {
                throw new InvalidDataException($"Zip entry '{entryName}' contains an invalid path segment.");
            }
        }

        string candidate;
        try
        {
            candidate = Path.GetFullPath(Path.Combine(rootFull, entryName));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            throw new InvalidDataException($"Zip entry '{entryName}' is not a valid path.", ex);
        }

        if (!candidate.StartsWith(rootPrefix, comparison))
        {
            throw new InvalidDataException($"Zip entry '{entryName}' attempts path traversal.");
        }

        return candidate;
    }
}