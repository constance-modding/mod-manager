namespace Manager.Core.GameData;

internal static class GameFileScanner
{
    private static readonly byte[] UnityFsSignature = "UnityFS"u8.ToArray();

    public static string ResolveDataDirectory(string gameDirectory)
    {
        if (Directory.Exists(Path.Combine(gameDirectory, "CONSTANCE_Data")))
        {
            return Path.Combine(gameDirectory, "CONSTANCE_Data");
        }

        string? dataDir = Directory.GetDirectories(gameDirectory, "*_Data").FirstOrDefault();
        return dataDir ?? gameDirectory;
    }

    public static (List<string> Bundles, List<string> RawFiles) Scan(string dataDirectory)
    {
        var bundles = new List<string>();
        var rawFiles = new List<string>();

        foreach (string file in EnumerateCandidateFiles(dataDirectory))
        {
            if (IsUnityFsBundle(file))
            {
                bundles.Add(file);
            }
            else if (IsUnityRawSerializedFile(file))
            {
                rawFiles.Add(file);
            }
        }

        bundles.Sort(StringComparer.OrdinalIgnoreCase);
        rawFiles.Sort(StringComparer.OrdinalIgnoreCase);
        return (bundles, rawFiles);
    }

    private static IEnumerable<string> EnumerateCandidateFiles(string dataDirectory)
    {
        var stack = new Stack<string>();
        stack.Push(dataDirectory);
        while (stack.Count > 0)
        {
            string dir = stack.Pop();
            DirectoryInfo[] subDirs;
            try
            {
                subDirs = new DirectoryInfo(dir).GetDirectories();
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                continue;
            }

            foreach (DirectoryInfo sub in subDirs)
            {
                if (sub.Name.Equals("Managed", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                stack.Push(sub.FullName);
            }

            string[] files;
            try
            {
                files = Directory.GetFiles(dir);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                continue;
            }

            foreach (string file in files)
            {
                yield return file;
            }
        }
    }

    private static bool IsUnityFsBundle(string path)
    {
        try
        {
            using var fs = File.OpenRead(path);
            if (fs.Length < UnityFsSignature.Length)
            {
                return false;
            }

            byte[] header = new byte[UnityFsSignature.Length];
            fs.ReadExactly(header);
            return header.AsSpan().SequenceEqual(UnityFsSignature);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return false;
        }
    }

    private static bool IsUnityRawSerializedFile(string path)
    {
        try
        {
            var fileInfo = new FileInfo(path);
            if (fileInfo.Length < 48)
            {
                return false;
            }

            byte[] buf = new byte[48];
            using (var fs = File.OpenRead(path))
            {
                fs.ReadExactly(buf);
            }

            uint version = ReadBigEndianUInt32(buf, 8);
            if (version < 1 || version > 100)
            {
                return false;
            }

            long declaredFileSize = version >= 22 ? ReadBigEndianInt64(buf, 24) : ReadBigEndianUInt32(buf, 4);
            return declaredFileSize == fileInfo.Length;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return false;
        }
    }

    private static uint ReadBigEndianUInt32(byte[] buf, int offset) =>
        ((uint)buf[offset] << 24) | ((uint)buf[offset + 1] << 16) | ((uint)buf[offset + 2] << 8) | buf[offset + 3];

    private static long ReadBigEndianInt64(byte[] buf, int offset)
    {
        ulong value =
            ((ulong)buf[offset] << 56) | ((ulong)buf[offset + 1] << 48) | ((ulong)buf[offset + 2] << 40) |
            ((ulong)buf[offset + 3] << 32) | ((ulong)buf[offset + 4] << 24) | ((ulong)buf[offset + 5] << 16) |
            ((ulong)buf[offset + 6] << 8) | buf[offset + 7];
        return (long)value;
    }
}