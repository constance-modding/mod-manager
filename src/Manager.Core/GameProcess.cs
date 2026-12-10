using System.ComponentModel;
using System.Diagnostics;

namespace Manager.Core;

public static class GameProcess
{
    public const string ProcessName = "CONSTANCE";

    public static bool IsRunning(string gameDirectory)
    {
        Process? process = FindProcess(gameDirectory);
        if (process == null)
        {
            return false;
        }

        process.Dispose();
        return true;
    }

    // The caller owns the returned process and must dispose it.
    public static Process? FindProcess(string gameDirectory)
    {
        Process[] processes;
        try
        {
            processes = Process.GetProcessesByName(ProcessName);
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception)
        {
            return null;
        }

        Process? match = null;
        foreach (Process process in processes)
        {
            if (match == null && MatchesGame(process, gameDirectory))
            {
                match = process;
            }
            else
            {
                process.Dispose();
            }
        }

        return match;
    }

    private static bool MatchesGame(Process process, string gameDirectory)
    {
        try
        {
            string? fileName = process.MainModule?.FileName;
            return fileName == null || SameDirectory(fileName, gameDirectory);
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or UnauthorizedAccessException)
        {
            // The main module is not readable (permissions, bitness); the process name alone is enough.
            return true;
        }
    }

    private static bool SameDirectory(string fileName, string gameDirectory)
    {
        try
        {
            string? fileDirectory = Path.GetDirectoryName(fileName);
            if (fileDirectory == null)
            {
                return false;
            }

            StringComparison comparison = OperatingSystem.IsWindows()
                ? StringComparison.OrdinalIgnoreCase
                : StringComparison.Ordinal;
            return string.Equals(
                Path.GetFullPath(fileDirectory),
                Path.GetFullPath(gameDirectory),
                comparison);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }
}