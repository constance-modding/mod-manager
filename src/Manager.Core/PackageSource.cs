namespace Manager.Core;

internal static class PackageSource
{
    public static bool IsLocal(string url)
    {
        if (url.StartsWith("file://", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (IsHttpUrl(url))
        {
            return false;
        }

        return true;
    }

    public static bool IsHttpUrl(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out Uri? uri) &&
        (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);

    public static bool IsUnc(string url)
    {
        if (url.StartsWith(@"\\", StringComparison.Ordinal))
        {
            return true;
        }

        return Uri.TryCreate(url, UriKind.Absolute, out Uri? uri) && uri.IsUnc;
    }

    public static string ResolveLocalPath(string url)
    {
        if (url.StartsWith("file://", StringComparison.OrdinalIgnoreCase))
        {
            return new Uri(url).LocalPath;
        }

        return url;
    }

    public static bool IsValidSha256(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Trim().Length != 64)
        {
            return false;
        }

        foreach (char character in value)
        {
            if (!IsHexDigit(character))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsHexDigit(char character) =>
        (character >= '0' && character <= '9') ||
        (character >= 'a' && character <= 'f') ||
        (character >= 'A' && character <= 'F');
}
