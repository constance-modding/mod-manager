using Manager.App.Services;
using Manager.Core;

namespace Screenshots;

internal sealed class FakeGameLocator(string? gamePath, GameStore store) : IGameLocator
{
    public Task<IReadOnlyList<GameInstall>> FindAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<GameInstall>>(gamePath == null ? [] : [CreateInstall()]);

    public GameInstall? ValidateManualInstall(string path) =>
        gamePath != null &&
        string.Equals(Path.GetFullPath(path), Path.GetFullPath(gamePath), StringComparison.OrdinalIgnoreCase)
            ? CreateInstall()
            : null;

    private GameInstall CreateInstall() => new()
    {
        Path = gamePath!,
        Store = store,
        Platform = GamePlatform.WindowsNative,
    };
}

internal sealed class FakeReadmeService : IReadmeService
{
    public Task<string?> FetchAsync(string? repo, CancellationToken cancellationToken = default) =>
        Task.FromResult<string?>(
            $"This mod is maintained in the {repo ?? "unknown repository"} repository.\n\n" +
            "Features\n- Tunable gameplay values exposed in a config file.\n- Safe defaults matching the vanilla game.\n" +
            "- Compatible with other QoL mods.\n\n" +
            "Installation\nInstall it through the Constance Mod Manager: it downloads the latest release, " +
            "verifies the checksum and places the files in the BepInEx plugins folder.\n\n" +
            "Configuration\nAfter the first launch, edit BepInEx/config/<mod id>.cfg to tweak the values. " +
            "Restart the game for the changes to apply.");
}