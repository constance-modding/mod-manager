using ModDb.Models;

namespace Manager.Core;

// SemVer precedence ignores build metadata, but pinned database entries (e.g. BepInEx "5.4.23+6")
// need a deterministic newest-first order, so build metadata is compared as a tie-break.
internal static class VersionOrdering
{
    public static int Compare(SemVersion left, SemVersion right)
    {
        int comparison = left.CompareTo(right);
        return comparison != 0 ? comparison : CompareBuildMetadata(left.BuildMetadata, right.BuildMetadata);
    }

    private static int CompareBuildMetadata(string? left, string? right)
    {
        if (left is null || right is null)
        {
            // A version without build metadata sorts before one with it.
            return string.Compare(left, right, StringComparison.Ordinal);
        }

        string[] leftIds = left.Split('.');
        string[] rightIds = right.Split('.');
        int shared = Math.Min(leftIds.Length, rightIds.Length);
        for (int i = 0; i < shared; i++)
        {
            int comparison = CompareIdentifier(leftIds[i], rightIds[i]);
            if (comparison != 0)
            {
                return comparison;
            }
        }

        return leftIds.Length.CompareTo(rightIds.Length);
    }

    private static int CompareIdentifier(string left, string right)
    {
        if (IsAllDigits(left) && IsAllDigits(right))
        {
            // Numeric identifiers have no leading zeros, so length then ordinal order is numeric order.
            return left.Length != right.Length
                ? left.Length.CompareTo(right.Length)
                : string.CompareOrdinal(left, right);
        }

        return string.CompareOrdinal(left, right);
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