namespace Manager.Theme;

public sealed record ThemeLoadResult(
    bool Success,
    bool UsedFallback,
    string? Reason,
    string? GameVersion,
    int LoadedImages = 0,
    int LoadedFonts = 0,
    IReadOnlyList<string>? MissingRoles = null);