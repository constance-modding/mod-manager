using System.Runtime.Versioning;
using System.Security;
using Microsoft.Win32;

namespace Manager.Core;

public enum RegistryHiveTarget
{
    HkCurrentUser,
    HkLocalMachine,
}

public interface IRegistryReader
{
    bool IsAvailable { get; }

    string? ReadString(RegistryHiveTarget hive, string subKeyPath, string valueName);

    IReadOnlyList<string> EnumerateSubKeyNames(RegistryHiveTarget hive, string subKeyPath);
}

public sealed class WindowsRegistryReader : IRegistryReader
{
    public bool IsAvailable => OperatingSystem.IsWindows();

    public string? ReadString(RegistryHiveTarget hive, string subKeyPath, string valueName)
    {
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        try
        {
            RegistryKey baseKey = OpenBaseKey(hive);
            using RegistryKey? key = baseKey.OpenSubKey(subKeyPath, writable: false);
            return key?.GetValue(valueName) as string;
        }
        catch (Exception ex) when (ex is SecurityException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    public IReadOnlyList<string> EnumerateSubKeyNames(RegistryHiveTarget hive, string subKeyPath)
    {
        if (!OperatingSystem.IsWindows())
        {
            return [];
        }

        try
        {
            RegistryKey baseKey = OpenBaseKey(hive);
            using RegistryKey? key = baseKey.OpenSubKey(subKeyPath, writable: false);
            return key?.GetSubKeyNames() ?? [];
        }
        catch (Exception ex) when (ex is SecurityException or UnauthorizedAccessException or ArgumentException)
        {
            return [];
        }
    }

    [SupportedOSPlatform("windows")]
    private static RegistryKey OpenBaseKey(RegistryHiveTarget hive) => hive switch
    {
        RegistryHiveTarget.HkCurrentUser => Registry.CurrentUser,
        RegistryHiveTarget.HkLocalMachine => Registry.LocalMachine,
        _ => throw new ArgumentOutOfRangeException(nameof(hive), hive, "Unknown registry hive."),
    };
}