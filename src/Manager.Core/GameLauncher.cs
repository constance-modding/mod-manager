using System.ComponentModel;
using System.Diagnostics;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Manager.Core;

public sealed record GameLaunchResult
{
    public bool Success { get; init; }

    public string? Error { get; init; }

    public bool CrashDetected { get; init; }

    public string? LogPath { get; init; }

    public string? CrashDetails { get; init; }
}

public interface IGameLauncher
{
    Task<GameLaunchResult> LaunchAsync(GameInstall install, CancellationToken cancellationToken = default);

    bool OpenLog(string gameDirectory);
}

public sealed class GameLauncher : IGameLauncher
{
    private const int CrashWatchMilliseconds = 10_000;
    private const int SteamLaunchWaitMilliseconds = 30_000;
    private const int SteamLaunchPollMilliseconds = 500;
    private const int MaxCrashDetailLines = 20;

    private readonly ILogger<GameLauncher> _logger;

    public GameLauncher(ILogger<GameLauncher>? logger = null)
    {
        _logger = logger ?? NullLogger<GameLauncher>.Instance;
    }

    public async Task<GameLaunchResult> LaunchAsync(GameInstall install, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(install);
        string logPath = Path.Combine(install.Path, "BepInEx", "LogOutput.log");

        if (install.Store == GameStore.Steam)
        {
            return await LaunchViaSteamAsync(install, logPath, cancellationToken).ConfigureAwait(false);
        }

        if (!OperatingSystem.IsWindows())
        {
            return new GameLaunchResult
            {
                Success = false,
                Error = "Only Steam installs can be launched on this platform; start the game from Steam.",
                LogPath = logPath,
            };
        }

        string exePath = Path.Combine(install.Path, GameLocator.GameExeName);
        if (!File.Exists(exePath))
        {
            return new GameLaunchResult
            {
                Success = false,
                Error = $"The game executable was not found: {exePath}",
                LogPath = logPath,
            };
        }

        DateTime launchUtc = DateTime.UtcNow;

        Process process;
        try
        {
            Process? started = Process.Start(new ProcessStartInfo(exePath)
            {
                WorkingDirectory = install.Path,
                UseShellExecute = false,
            });
            if (started == null)
            {
                return new GameLaunchResult
                {
                    Success = false,
                    Error = "The game process could not be started.",
                    LogPath = logPath,
                };
            }

            process = started;
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception)
        {
            return new GameLaunchResult
            {
                Success = false,
                Error = $"The game could not be started: {ex.Message}",
                LogPath = logPath,
            };
        }

        using (process)
        {
            using var timeout = new CancellationTokenSource(CrashWatchMilliseconds);
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);
            bool exited;
            try
            {
                await process.WaitForExitAsync(linked.Token).ConfigureAwait(false);
                exited = true;
            }
            catch (OperationCanceledException)
            {
                exited = false;
            }

            if (!exited)
            {
                return new GameLaunchResult { Success = true, LogPath = logPath };
            }

            return InspectQuickExit(process, logPath, launchUtc);
        }
    }

    public bool OpenLog(string gameDirectory)
    {
        if (string.IsNullOrWhiteSpace(gameDirectory))
        {
            return false;
        }

        string logPath = Path.Combine(gameDirectory, "BepInEx", "LogOutput.log");
        if (!File.Exists(logPath))
        {
            return false;
        }

        try
        {
            Process.Start(new ProcessStartInfo(logPath) { UseShellExecute = true });
            return true;
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception)
        {
            return false;
        }
    }

    private async Task<GameLaunchResult> LaunchViaSteamAsync(
        GameInstall install,
        string logPath,
        CancellationToken cancellationToken)
    {
        try
        {
            Process.Start(new ProcessStartInfo($"steam://rungameid/{GameLocator.SteamAppId}")
            {
                UseShellExecute = true,
            });
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception)
        {
            return new GameLaunchResult
            {
                Success = false,
                Error = $"Steam could not be started: {ex.Message}",
                LogPath = logPath,
            };
        }

        DateTime launchUtc = DateTime.UtcNow;
        Process? gameProcess;
        try
        {
            gameProcess = await WaitForGameProcessAsync(install.Path, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new GameLaunchResult { Success = true, LogPath = logPath };
        }

        if (gameProcess == null)
        {
            // Steam never showed a game process (update, launch error, or an exit faster than the poll).
            string? details = LogWasWrittenAfter(logPath, launchUtc) ? ReadCrashDetails(logPath) : null;
            return details == null
                ? new GameLaunchResult { Success = true, LogPath = logPath }
                : new GameLaunchResult { Success = true, CrashDetected = true, CrashDetails = details, LogPath = logPath };
        }

        using (gameProcess)
        {
            using var timeout = new CancellationTokenSource(CrashWatchMilliseconds);
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);
            try
            {
                await gameProcess.WaitForExitAsync(linked.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return new GameLaunchResult { Success = true, LogPath = logPath };
            }

            return InspectQuickExit(gameProcess, logPath, launchUtc);
        }
    }

    private static async Task<Process?> WaitForGameProcessAsync(string gameDirectory, CancellationToken cancellationToken)
    {
        DateTime deadline = DateTime.UtcNow.AddMilliseconds(SteamLaunchWaitMilliseconds);
        while (DateTime.UtcNow < deadline)
        {
            cancellationToken.ThrowIfCancellationRequested();

            Process? process = GameProcess.FindProcess(gameDirectory);
            if (process != null)
            {
                return process;
            }

            await Task.Delay(SteamLaunchPollMilliseconds, cancellationToken).ConfigureAwait(false);
        }

        return null;
    }

    private GameLaunchResult InspectQuickExit(Process process, string logPath, DateTime launchUtc)
    {
        int exitCode;
        try
        {
            exitCode = process.ExitCode;
        }
        catch (Exception ex) when (ex is InvalidOperationException)
        {
            exitCode = 0;
        }

        // BepInEx recreates the log on every launch, so a log written after launch is the new session's log.
        string? crashDetails = LogWasWrittenAfter(logPath, launchUtc) ? ReadCrashDetails(logPath) : null;
        if (crashDetails != null || exitCode != 0)
        {
            _logger.LogWarning("The game exited quickly with exit code {ExitCode} after launch.", exitCode);
            return new GameLaunchResult
            {
                Success = true,
                CrashDetected = true,
                CrashDetails = crashDetails,
                LogPath = logPath,
            };
        }

        return new GameLaunchResult { Success = true, LogPath = logPath };
    }

    private static bool LogWasWrittenAfter(string logPath, DateTime launchUtc)
    {
        try
        {
            return File.Exists(logPath) && File.GetLastWriteTimeUtc(logPath) >= launchUtc;
        }
        catch (IOException)
        {
            return false;
        }
    }

    private static string? ReadCrashDetails(string logPath)
    {
        try
        {
            if (!File.Exists(logPath))
            {
                return null;
            }

            using FileStream stream = new(logPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var reader = new StreamReader(stream);
            var errorLines = new List<string>();
            string? line;
            while ((line = reader.ReadLine()) != null)
            {
                if (line.Contains("[Error]", StringComparison.Ordinal) ||
                    line.Contains("Exception", StringComparison.Ordinal))
                {
                    errorLines.Add(line);
                    if (errorLines.Count >= MaxCrashDetailLines)
                    {
                        break;
                    }
                }
            }

            return errorLines.Count > 0 ? string.Join(Environment.NewLine, errorLines) : null;
        }
        catch (IOException)
        {
            return null;
        }
    }
}