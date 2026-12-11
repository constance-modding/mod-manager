using Manager.App.Services;
using Manager.App.ViewModels;
using Manager.Core;
using ModDb.Models;

namespace Manager.App.Tests;

internal sealed class FakeScanner(params InstalledMod[] mods) : IInstalledModScanner
{
    public Task<IReadOnlyList<InstalledMod>> ScanAsync(string gameDirectory, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<InstalledMod>>(mods);
}

internal sealed class FakeInstallService : IInstallService
{
    public List<(string Id, bool Enabled)> EnabledCalls { get; } = [];

    public Func<ResolutionPlan, ModOperationResult> InstallPlan { get; set; } = _ => new ModOperationResult { Success = true };

    public Task<ModOperationResult> SetEnabledAsync(string modId, string gameDirectory, bool enabled, CancellationToken cancellationToken = default)
    {
        EnabledCalls.Add((modId, enabled));
        return Task.FromResult(new ModOperationResult { Success = true });
    }

    public Task<ModOperationResult> InstallPlanAsync(ResolutionPlan plan, ModDatabase database, string gameDirectory, IProgress<ModOperationProgress>? progress = null, CancellationToken cancellationToken = default) =>
        Task.FromResult(InstallPlan(plan));

    public Task<ModOperationResult> InstallPlanAsync(ResolutionPlan plan, ModDatabase database, GameInstall install, IProgress<ModOperationProgress>? progress = null, CancellationToken cancellationToken = default) =>
        Task.FromResult(InstallPlan(plan));

    public Task<ModOperationResult> InstallModsAsync(IReadOnlyList<ModRequest> requests, GameInstall install, ModDatabase database, IProgress<ModOperationProgress>? progress = null, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task<ModOperationResult> InstallModsAsync(IReadOnlyList<ModRequest> requests, string gameDirectory, ModDatabase database, IProgress<ModOperationProgress>? progress = null, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task<ModOperationResult> UninstallAsync(string modId, string gameDirectory, bool force = false, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task<UpdateCheckResult> CheckForUpdatesAsync(string gameDirectory, ModDatabase database, string? gameVersion = null, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task<ModOperationResult> UpdateAllAsync(string gameDirectory, ModDatabase database, string? gameVersion = null, IProgress<ModOperationProgress>? progress = null, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task<ModOperationResult> InstallLocalFileAsync(string filePath, string gameDirectory, CancellationToken cancellationToken = default, ModDatabase? database = null) =>
        throw new NotSupportedException();
}

internal sealed class FakeDialogs : IDialogService
{
    public Avalonia.Controls.Window? Owner { get; set; }

    public string? PickedFolder { get; set; }

    public Task<bool> ConfirmAsync(string title, string message, string confirmText = "OK", string cancelText = "Cancel") =>
        Task.FromResult(true);

    public Task<bool> ShowInstallPlanAsync(InstallPlanDialogViewModel viewModel) => Task.FromResult(false);

    public Task<bool> ShowProgressAsync(string title, Func<IProgress<ModOperationProgress>, CancellationToken, Task<bool>> operation) =>
        operation(new Progress<ModOperationProgress>(), CancellationToken.None);

    public List<string> OpenedUrls { get; } = [];

    public Task ShowImageAsync(ImageViewerViewModel viewModel) => Task.CompletedTask;

    public Task<string?> PickFolderAsync() => Task.FromResult(PickedFolder);

    public Task SetClipboardAsync(string text) => Task.CompletedTask;

    public void OpenUrl(string url) => OpenedUrls.Add(url);

    public void OpenFolder(string path)
    {
    }
}
