using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Manager.Theme;

internal static class ThemeCacheKey
{
    private const string ConstanceAppId = "2313700";
    private static readonly Regex BuildIdRegex = new("\"buildid\"\\s+\"(\\d+)\"", RegexOptions.Compiled);

    public static string Compute(string gameDir, ThemeMap map, int extractorVersion)
    {
        var sb = new StringBuilder();
        sb.Append("extractor:").Append(extractorVersion);

        string? buildId = TryReadSteamBuildId(gameDir);
        sb.Append("|build:").Append(buildId ?? string.Empty);

        foreach ((string name, string fingerprint) in CollectFileFingerprints(gameDir, map))
        {
            sb.Append('|').Append(name).Append(':').Append(fingerprint);
        }

        sb.Append("|map:").Append(map.SourceJson ?? string.Empty);

        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString()))).Substring(0, 32);
    }

    private static string? TryReadSteamBuildId(string gameDir)
    {
        try
        {
            DirectoryInfo? dir = new(gameDir);
            DirectoryInfo? steamApps = dir?.Parent?.Parent;
            if (steamApps == null)
            {
                return null;
            }

            string manifest = Path.Combine(steamApps.FullName, $"appmanifest_{ConstanceAppId}.acf");
            if (!File.Exists(manifest))
            {
                return null;
            }

            Match match = BuildIdRegex.Match(File.ReadAllText(manifest));
            return match.Success ? match.Groups[1].Value : null;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return null;
        }
    }

    private static IEnumerable<(string Name, string Fingerprint)> CollectFileFingerprints(string gameDir, ThemeMap map)
    {
        string dataDir = ResolveDataDirectory(gameDir);
        var needed = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "data.unity3d" };
        foreach (ThemeRoleEntry entry in map.Roles.Values)
        {
            if (!string.IsNullOrEmpty(entry.Source))
            {
                needed.Add(entry.Source);
            }
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var results = new List<(string, string)>();
        foreach (string file in EnumerateFilesRecursive(dataDir))
        {
            string name = Path.GetFileName(file);
            if (!needed.Contains(name) || !seen.Add(name))
            {
                continue;
            }

            try
            {
                FileInfo info = new(file);
                results.Add((name, $"{info.Length}-{info.LastWriteTimeUtc.Ticks}"));
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
            }
        }

        return results;
    }

    private static string ResolveDataDirectory(string gameDir)
    {
        string constantData = Path.Combine(gameDir, "CONSTANCE_Data");
        if (Directory.Exists(constantData))
        {
            return constantData;
        }

        try
        {
            return Directory.GetDirectories(gameDir, "*_Data").FirstOrDefault() ?? gameDir;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return gameDir;
        }
    }

    private static IEnumerable<string> EnumerateFilesRecursive(string root)
    {
        var stack = new Stack<string>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            string dir = stack.Pop();
            try
            {
                foreach (DirectoryInfo sub in new DirectoryInfo(dir).GetDirectories())
                {
                    stack.Push(sub.FullName);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                continue;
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
}
