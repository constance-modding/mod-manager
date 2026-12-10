using Manager.Core.GameData;
using Manager.Theme;

namespace Manager.Core.Tests;

[AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
public sealed class GameFactAttribute : FactAttribute
{
    public GameFactAttribute()
    {
        if (!Directory.Exists(GamePaths.GameDirectory))
        {
            Skip = "Constance game directory not found: " + GamePaths.GameDirectory;
        }
    }
}

internal static class GamePaths
{
    public static string GameDirectory =>
        Environment.GetEnvironmentVariable("CONSTANCE_GAME_DIR") is { Length: > 0 } overrideDir
            ? overrideDir
            : @"B:\SteamLibrary\steamapps\common\Constance";

    public static void PrepareTpk(string cacheDirectory)
    {
        string source = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "ConstanceModManager",
            TpkProvider.TpkFileName);
        if (File.Exists(source))
        {
            File.Copy(source, Path.Combine(cacheDirectory, TpkProvider.TpkFileName), overwrite: true);
        }
    }

    public static bool OnlyDataUnity3d(string fileName) =>
        fileName.Equals("data.unity3d", StringComparison.OrdinalIgnoreCase);

    public static Func<string, bool> MapIncludeFilter(ThemeMap map)
    {
        var sources = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "data.unity3d" };
        foreach (ThemeRoleEntry entry in map.Roles.Values)
        {
            if (!string.IsNullOrEmpty(entry.Source))
            {
                sources.Add(entry.Source);
            }
        }

        return fileName => sources.Contains(fileName);
    }
}
