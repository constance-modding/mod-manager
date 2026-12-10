using Manager.App.Services;
using Manager.Core;

namespace Screenshots;

internal sealed class FakeGameLocator(IReadOnlyList<GameInstall> installs) : IGameLocator
{
    public FakeGameLocator(string? gamePath, GameStore store)
        : this(gamePath == null ? [] : [Create(gamePath, store)])
    {
    }

    public static GameInstall Create(string path, GameStore store) => new()
    {
        Path = path,
        Store = store,
        Platform = GamePlatform.WindowsNative,
    };

    public Task<IReadOnlyList<GameInstall>> FindAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(installs);

    public GameInstall? ValidateManualInstall(string path) =>
        installs.FirstOrDefault(i =>
            string.Equals(Path.GetFullPath(i.Path), Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase));
}

internal class AlwaysSucceedsInstallService : System.Reflection.DispatchProxy
{
    public static IInstallService Create() => Create<IInstallService, AlwaysSucceedsInstallService>();

    protected override object? Invoke(System.Reflection.MethodInfo? targetMethod, object?[]? args) =>
        targetMethod?.Name == nameof(IInstallService.InstallPlanAsync)
            ? Task.FromResult(new ModOperationResult { Success = true })
            : throw new NotSupportedException();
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