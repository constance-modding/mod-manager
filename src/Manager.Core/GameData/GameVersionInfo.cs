namespace Manager.Core.GameData;

public sealed record GameVersionInfo
{
    public string? Raw { get; init; }

    public string? SemVer { get; init; }

    public static GameVersionInfo? FromRaw(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        return new GameVersionInfo { Raw = raw, SemVer = Normalize(raw) };
    }

    public static string? Normalize(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        string[] parts = raw.Split('.', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0)
        {
            return null;
        }

        int coreCount = Math.Min(3, parts.Length);
        string semver = string.Join(".", parts.AsSpan(0, coreCount).ToArray());
        if (parts.Length > 3)
        {
            semver += "+" + string.Join(".", parts[3..]);
        }

        return semver;
    }
}