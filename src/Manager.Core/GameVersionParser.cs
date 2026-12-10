using ModDb.Models;

namespace Manager.Core;

internal static class GameVersionParser
{
    public static bool TryParse(string? text, out SemVersion? version)
    {
        version = null;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        string trimmed = text.Trim();
        if (SemVersion.TryParse(trimmed, out version))
        {
            return true;
        }

        return TryParseFourPartNumeric(trimmed, out version);
    }

    private static bool TryParseFourPartNumeric(string text, out SemVersion? version)
    {
        version = null;
        string[] parts = text.Split('.');
        if (parts.Length != 4 ||
            !IsAllDigits(parts[0]) || !IsAllDigits(parts[1]) ||
            !IsAllDigits(parts[2]) || !IsAllDigits(parts[3]))
        {
            return false;
        }

        // Unity writes "1.1.3.11845"; the manager stores it as SemVer "1.1.3+11845" (leading zeros stripped).
        if (!int.TryParse(parts[0], out int major) ||
            !int.TryParse(parts[1], out int minor) ||
            !int.TryParse(parts[2], out int patch))
        {
            return false;
        }

        string build = parts[3].TrimStart('0');
        if (build.Length == 0)
        {
            build = "0";
        }

        string cleaned = major + "." + minor + "." + patch + "." + build;
        string? normalized = GameData.GameVersionInfo.Normalize(cleaned);
        return normalized != null && SemVersion.TryParse(normalized, out version);
    }

    private static bool IsAllDigits(string value)
    {
        if (value.Length == 0)
        {
            return false;
        }

        foreach (char character in value)
        {
            if (character < '0' || character > '9')
            {
                return false;
            }
        }

        return true;
    }
}